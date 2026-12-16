using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Media.Audio;

namespace BtAudioReceiver;

internal enum PhoneState
{
    /// <summary>No AudioPlaybackConnection exists: the phone cannot stream to this PC.</summary>
    Off,
    /// <summary>Sink enabled: the iPhone can pick this PC as its audio output, or the PC can call Connect.</summary>
    Ready,
    Connecting,
    Connected,
}

internal sealed class Phone
{
    public required string Id { get; init; }
    public string Name { get; set; } = "";
    /// <summary>Windows "container" of the physical device; its audio endpoint shares this ID.</summary>
    public Guid? ContainerId { get; set; }
    public PhoneState State { get; set; }
    public string? LastError { get; set; }
    public AudioPlaybackConnection? Connection { get; set; }
    public bool UserDisconnected { get; set; }
    public int RetryCount { get; set; }
}

/// <summary>
/// Wraps Windows' Bluetooth A2DP sink (Windows.Media.Audio.AudioPlaybackConnection).
/// Windows' own Bluetooth stack receives and decodes the audio and plays it on the default output
/// device; this class only decides which paired phones are allowed and when to connect.
///
/// Threading: every public method and every state change runs on the UI thread. WinRT events are
/// marshalled there with <see cref="Post"/>, so no locking is needed.
/// </summary>
internal sealed class ConnectionManager : IDisposable
{
    private const string ContainerIdProperty = "System.Devices.ContainerId";

    private readonly Settings _settings;
    private readonly SynchronizationContext _ui;
    private readonly Dictionary<string, Phone> _phones = new();
    private readonly HashSet<string> _autoConnectDone = new();
    private DeviceWatcher? _watcher;
    private bool _disposed;

    public ConnectionManager(Settings settings, SynchronizationContext ui)
    {
        _settings = settings;
        _ui = ui;
    }

    /// <summary>Raised after any state change (on the UI thread).</summary>
    public event Action? Changed;

    /// <summary>Raised when a phone starts (true) or stops (false) streaming.</summary>
    public event Action<Phone, bool>? StreamingChanged;

    public IReadOnlyCollection<Phone> Phones => _phones.Values;

    public bool ReceiverOn { get; private set; } = true;

    public bool BluetoothOff { get; private set; }

    public bool IsAllowed(Phone p) => _settings.AllowedDeviceIds.Contains(p.Id);

    // ------------------------------------------------------------------ lifecycle

    public void Start() => StartWatcher();

    private void StartWatcher()
    {
        StopWatcher();
        // Matches paired Bluetooth devices that can send A2DP audio (phones, tablets, PCs).
        var watcher = DeviceInformation.CreateWatcher(AudioPlaybackConnection.GetDeviceSelector(),
            new[] { ContainerIdProperty });
        watcher.Added += (_, info) => Post(() => OnAdded(info));
        watcher.Updated += (_, update) => Post(() => OnUpdated(update));
        watcher.Removed += (_, update) => Post(() => OnRemoved(update.Id));
        watcher.EnumerationCompleted += (_, _) => Post(() => Log.Info($"Paired audio sources found: {_phones.Count}"));
        watcher.Stopped += (_, _) => Post(() => Log.Info("Device watcher stopped"));
        _watcher = watcher;
        watcher.Start();
        Log.Info("Device watcher started");
    }

    private void StopWatcher()
    {
        if (_watcher is null) return;
        try
        {
            if (_watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                _watcher.Stop();
        }
        catch (Exception ex)
        {
            Log.Error("Stopping device watcher failed", ex);
        }
        _watcher = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopWatcher();
        foreach (var p in _phones.Values) Teardown(p);
    }

    // ------------------------------------------------------------------ device watcher events

    private async void OnAdded(DeviceInformation info)
    {
        if (!_phones.TryGetValue(info.Id, out var phone))
        {
            phone = new Phone { Id = info.Id };
            _phones[info.Id] = phone;
        }
        phone.Name = string.IsNullOrWhiteSpace(info.Name) ? "Unnamed device" : info.Name;
        if (info.Properties.TryGetValue(ContainerIdProperty, out var container) && container is Guid containerId)
            phone.ContainerId = containerId;
        Log.Info($"Paired audio source: {phone.Name} (allowed: {IsAllowed(phone)})");
        Raise();

        if (!ReceiverOn || !IsAllowed(phone)) return;
        await EnableAsync(phone);

        if (_settings.AutoConnect && _autoConnectDone.Add(phone.Id))
            await ConnectAsync(phone);
    }

    private void OnUpdated(DeviceInformationUpdate update)
    {
        if (_phones.ContainsKey(update.Id)) Raise();
    }

    private void OnRemoved(string id)
    {
        if (!_phones.Remove(id, out var phone)) return;
        Log.Info($"Device unpaired: {phone.Name}");
        Teardown(phone);
        Raise();
    }

    // ------------------------------------------------------------------ connection control

    /// <summary>Creates the AudioPlaybackConnection and enables the sink, so the iPhone may connect.</summary>
    private async Task EnableAsync(Phone p)
    {
        if (p.Connection is not null || _disposed) return;
        try
        {
            var connection = AudioPlaybackConnection.TryCreateFromId(p.Id);
            if (connection is null)
            {
                p.LastError = "Windows could not create an audio connection for this device.";
                Log.Error($"TryCreateFromId returned null for {p.Name}");
                Raise();
                return;
            }

            connection.StateChanged += (sender, _) => Post(() => OnConnectionStateChanged(p, sender));
            p.Connection = connection;
            await connection.StartAsync();

            p.State = connection.State == AudioPlaybackConnectionState.Opened ? PhoneState.Connected : PhoneState.Ready;
            p.LastError = null;
            Log.Info($"Receiver enabled for {p.Name}");
        }
        catch (Exception ex)
        {
            Log.Error($"Enabling the receiver for {p.Name} failed", ex);
            Teardown(p);
            p.LastError = $"Could not enable the receiver: {ex.Message}";
        }
        Raise();
    }

    /// <summary>Asks the phone to start streaming to this PC (PC-initiated connect).</summary>
    public async Task ConnectAsync(Phone p)
    {
        if (!ReceiverOn || !IsAllowed(p) || p.State is PhoneState.Connecting or PhoneState.Connected) return;
        if (p.Connection is null) await EnableAsync(p);
        var connection = p.Connection;
        if (connection is null) return;

        p.UserDisconnected = false;
        p.State = PhoneState.Connecting;
        Raise();
        Log.Info($"Connecting to {p.Name}...");

        try
        {
            var result = await connection.OpenAsync();
            if (!ReferenceEquals(connection, p.Connection)) return; // Torn down while we waited.

            switch (result.Status)
            {
                case AudioPlaybackConnectionOpenResultStatus.Success:
                    p.LastError = null;
                    p.RetryCount = 0;
                    break;
                case AudioPlaybackConnectionOpenResultStatus.RequestTimedOut:
                    p.LastError = "The iPhone did not answer. Check that its Bluetooth is on and it is nearby.";
                    break;
                case AudioPlaybackConnectionOpenResultStatus.DeniedBySystem:
                    p.LastError = "Windows denied the connection. Close other apps that use this phone as a Bluetooth audio source.";
                    break;
                default:
                    p.LastError = $"Connection failed: {result.ExtendedError?.Message ?? "unknown error"}";
                    break;
            }
            Log.Info($"Open {p.Name}: {result.Status}");
        }
        catch (Exception ex)
        {
            Log.Error($"Connecting to {p.Name} failed", ex);
            p.LastError = $"Connection failed: {ex.Message}";
        }

        var opened = p.Connection?.State == AudioPlaybackConnectionState.Opened;
        var wasConnected = p.State == PhoneState.Connected;
        p.State = p.Connection is null ? PhoneState.Off : opened ? PhoneState.Connected : PhoneState.Ready;
        if (opened && !wasConnected) StreamingChanged?.Invoke(p, true);
        Raise();
    }

    /// <summary>Ends the stream. The sink is re-enabled shortly after, so the iPhone can pick this PC again later.</summary>
    public async Task DisconnectAsync(Phone p)
    {
        p.UserDisconnected = true;
        var wasConnected = p.State == PhoneState.Connected;
        Teardown(p);
        if (wasConnected) StreamingChanged?.Invoke(p, false);
        Raise();
        Log.Info($"Disconnected {p.Name} (user)");

        await Task.Delay(1500);
        if (ReceiverOn && IsAllowed(p) && _phones.ContainsKey(p.Id)) await EnableAsync(p);
    }

    private void OnConnectionStateChanged(Phone p, AudioPlaybackConnection sender)
    {
        if (!ReferenceEquals(sender, p.Connection)) return; // Event from an old connection.

        var opened = sender.State == AudioPlaybackConnectionState.Opened;
        var wasConnected = p.State == PhoneState.Connected;
        Log.Info($"{p.Name}: connection {(opened ? "opened" : "closed")}");

        if (opened)
        {
            p.State = PhoneState.Connected;
            p.LastError = null;
            p.RetryCount = 0;
            if (!wasConnected) StreamingChanged?.Invoke(p, true);
        }
        else
        {
            if (p.State != PhoneState.Connecting) p.State = PhoneState.Ready;
            if (wasConnected)
            {
                StreamingChanged?.Invoke(p, false);
                MaybeAutoReconnect(p);
            }
        }
        Raise();
    }

    private async void MaybeAutoReconnect(Phone p)
    {
        if (!_settings.AutoReconnect || p.UserDisconnected || !ReceiverOn || p.RetryCount >= 3) return;
        p.RetryCount++;
        var delay = TimeSpan.FromSeconds(3 * p.RetryCount);
        Log.Info($"Auto-reconnect to {p.Name} in {delay.TotalSeconds:0}s (attempt {p.RetryCount}/3)");
        await Task.Delay(delay);
        if (p.State == PhoneState.Ready && !p.UserDisconnected) await ConnectAsync(p);
    }

    private static void Teardown(Phone p)
    {
        var connection = p.Connection;
        p.Connection = null;
        p.State = PhoneState.Off;
        if (connection is null) return;
        try { connection.Dispose(); } // Closes the stream and disables the sink for this device.
        catch (Exception ex) { Log.Error($"Closing connection to {p.Name} failed", ex); }
    }

    // ------------------------------------------------------------------ user actions

    public async Task AllowAsync(Phone p)
    {
        if (!_settings.AllowedDeviceIds.Contains(p.Id))
        {
            _settings.AllowedDeviceIds.Add(p.Id);
            _settings.Save();
            Log.Info($"Allowed {p.Name}");
        }
        await ConnectAsync(p);
    }

    public void Disallow(Phone p)
    {
        var wasConnected = p.State == PhoneState.Connected;
        _settings.AllowedDeviceIds.Remove(p.Id);
        _settings.Save();
        Teardown(p);
        p.LastError = null;
        if (wasConnected) StreamingChanged?.Invoke(p, false);
        Log.Info($"No longer allowed: {p.Name}");
        Raise();
    }

    public async Task SetReceiverOnAsync(bool on)
    {
        ReceiverOn = on;
        Log.Info($"Receiver {(on ? "on" : "off")}");
        if (!on)
        {
            foreach (var p in _phones.Values)
            {
                var wasConnected = p.State == PhoneState.Connected;
                Teardown(p);
                if (wasConnected) StreamingChanged?.Invoke(p, false);
            }
            Raise();
            return;
        }
        foreach (var p in AllowedPhones()) await EnableAsync(p);
        Raise();
    }

    /// <summary>After the Windows default output changes, re-open active streams so they follow it.</summary>
    public async Task ReopenActiveAsync()
    {
        foreach (var p in _phones.Values.Where(x => x.State == PhoneState.Connected).ToList())
        {
            Log.Info($"Re-opening {p.Name} on the new output device");
            Teardown(p);
            Raise();
            await Task.Delay(800);
            await EnableAsync(p);
            await ConnectAsync(p);
        }
    }

    /// <summary>Called when the PC wakes up: the Bluetooth stack has usually been reset, so rebuild everything.</summary>
    public async Task RecoverAfterResumeAsync()
    {
        Log.Info("Resumed from sleep: rebuilding connections");
        foreach (var p in _phones.Values) Teardown(p);
        Raise();

        await Task.Delay(TimeSpan.FromSeconds(4)); // Give the Bluetooth radio time to come back.
        StartWatcher(); // Re-fires Added for every paired device.
        if (!ReceiverOn) return;

        foreach (var p in AllowedPhones())
        {
            await EnableAsync(p);
            if (_settings.AutoConnect) await ConnectAsync(p);
        }
    }

    /// <summary>Periodic health check: Bluetooth radio state, a dead watcher, sinks that should be enabled.</summary>
    public async Task ReconcileAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            var bt = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            var off = bt is null || bt.State != RadioState.On;
            if (off != BluetoothOff)
            {
                BluetoothOff = off;
                Log.Info(off ? "Bluetooth is off or missing" : "Bluetooth is on");
                if (!off) StartWatcher(); // Radio came back: re-enumerate.
                Raise();
            }
        }
        catch (Exception ex)
        {
            Log.Error("Reading Bluetooth radio state failed", ex);
        }

        if (_watcher is null || _watcher.Status is DeviceWatcherStatus.Aborted or DeviceWatcherStatus.Stopped)
        {
            Log.Info("Device watcher not running; restarting");
            StartWatcher();
        }

        if (!ReceiverOn || BluetoothOff) return;
        foreach (var p in AllowedPhones().Where(x => x.Connection is null))
            await EnableAsync(p);
    }

    // ------------------------------------------------------------------ helpers

    private List<Phone> AllowedPhones() => _phones.Values.Where(IsAllowed).ToList();

    private void Post(Action action) => _ui.Post(_ =>
    {
        if (_disposed) return;
        try { action(); }
        catch (Exception ex) { Log.Error("Event handler failed", ex); }
    }, null);

    private void Raise() => Changed?.Invoke();
}
