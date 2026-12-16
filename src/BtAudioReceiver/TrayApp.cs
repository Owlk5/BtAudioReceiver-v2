using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BtAudioReceiver;

/// <summary>The tray icon and its menu. Everything here runs on the UI thread.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const string AppName = "Bluetooth Audio Receiver";

    private readonly Settings _settings;
    private readonly ConnectionManager _manager;
    private readonly AudioOutput _audio = new();
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu;
    private readonly System.Windows.Forms.Timer _healthTimer;
    private readonly TrackBar _volumeSlider;
    private readonly ToolStripControlHost _volumeHost;
    private readonly SynchronizationContext _ui;
    private readonly MainWindow _form;
    private bool _syncingVolume;
    private bool _toldAboutTray;

    public TrayApp()
    {
        _menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        _menu.Items.Add("Loading..."); // A menu with no items refuses to open.
        _menu.Opening += (_, e) => { RebuildMenu(); e.Cancel = false; };

        if (SynchronizationContext.Current is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var ui = SynchronizationContext.Current!;
        _ui = ui;

        _volumeSlider = new TrackBar
        {
            Minimum = 0,
            Maximum = 100,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Size = new Size(200, 30),
            SmallChange = 2,
            LargeChange = 10,
        };
        _volumeSlider.ValueChanged += (_, _) => { if (!_syncingVolume) _audio.Volume = _volumeSlider.Value; };
        _volumeHost = new ToolStripControlHost(_volumeSlider) { AutoSize = false, Size = new Size(210, 32) };

        _settings = Settings.Load();
        _manager = new ConnectionManager(_settings, ui);
        _manager.Changed += UpdateTray;
        _manager.StreamingChanged += OnStreamingChanged;
        _audio.SetPhoneSource(() => _manager.Phones
            .Where(p => p.State == PhoneState.Connected)
            .Select(p => (p.ContainerId, p.Name))
            .ToList());

        _tray = new NotifyIcon
        {
            Icon = TrayIcons.For(TrayState.Off),
            Text = AppName,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        // Left click opens the window; right click opens the menu.
        _tray.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) _form!.ShowAndActivate(); };

        _form = new MainWindow(_manager, _audio, _settings, SwitchOutputAsync, CurrentStatus, ExitApp);
        _form.HiddenToTray += () =>
        {
            if (_toldAboutTray) return;
            _toldAboutTray = true;
            Notify("Still running", "The receiver keeps working in the tray. Click the speaker icon near the clock to open it again.");
        };

        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        _healthTimer = new System.Windows.Forms.Timer { Interval = 15_000 };
        _healthTimer.Tick += async (_, _) => await _manager.ReconcileAsync();
        _healthTimer.Start();

        _manager.Start();
        _ = _manager.ReconcileAsync();
        UpdateTray();

        // Started by Windows at sign-in: stay in the tray. Started by the user: show the window.
        if (!Environment.GetCommandLineArgs().Contains("--startup", StringComparer.OrdinalIgnoreCase))
            _form.ShowAndActivate();
        else if (_settings.AllowedDeviceIds.Count == 0)
            Notify("Set up your iPhone", "Click the speaker icon near the clock to set up your iPhone.");
    }

    // ------------------------------------------------------------------ tray state

    private (string Text, TrayState State) CurrentStatus()
    {
        var phones = _manager.Phones;
        if (_manager.BluetoothOff) return ("Bluetooth is off", TrayState.Problem);
        if (!_manager.ReceiverOn) return ("Receiver is off", TrayState.Off);
        if (phones.FirstOrDefault(p => p.State == PhoneState.Connected) is { } playing)
            return ($"Connected: {playing.Name}", TrayState.Playing);
        if (phones.Any(p => p.State == PhoneState.Connecting)) return ("Connecting...", TrayState.Ready);
        if (phones.Any(p => _manager.IsAllowed(p) && p.State == PhoneState.Ready))
            return ("Ready. Pick this PC as the audio output on your iPhone", TrayState.Ready);
        if (!phones.Any(_manager.IsAllowed)) return ("Not set up. Allow your iPhone", TrayState.Off);
        if (phones.Any(p => _manager.IsAllowed(p) && p.LastError is not null)) return ("Problem: see menu", TrayState.Problem);
        return ("Waiting for Bluetooth...", TrayState.Off);
    }

    private void UpdateTray()
    {
        var (text, state) = CurrentStatus();
        _tray.Icon = TrayIcons.For(state);
        var tip = $"{AppName}\n{text}";
        _tray.Text = tip.Length > 63 ? tip[..63] : tip; // Windows limit for tray tooltips.
        if (_menu.Visible) RebuildMenu();
        _form.RequestRefresh();
    }

    private void OnStreamingChanged(Phone phone, bool streaming)
    {
        _audio.ResetPhoneEndpoint();
        if (streaming) Notify("Connected", $"{phone.Name} is playing through this PC.");
        else Notify("Disconnected", $"{phone.Name} stopped playing through this PC.");
    }

    private void Notify(string title, string text)
    {
        if (_settings.ShowNotifications) _tray.ShowBalloonTip(3000, title, text, ToolTipIcon.Info);
    }

    // ------------------------------------------------------------------ menu

    private void RebuildMenu()
    {
        _menu.SuspendLayout();
        foreach (var item in _menu.Items.Cast<ToolStripItem>().Where(i => i != _volumeHost).ToList()) item.Dispose();
        _menu.Items.Clear();

        var open = new ToolStripMenuItem("Open Bluetooth Audio Receiver", null, (_, _) => _form.ShowAndActivate());
        open.Font = new Font(_menu.Font, FontStyle.Bold);
        _menu.Items.Add(open);
        _menu.Items.Add(new ToolStripSeparator());

        var (status, _) = CurrentStatus();
        var header = new ToolStripMenuItem(status) { Enabled = false };
        _menu.Items.Add(header);
        _menu.Items.Add(new ToolStripMenuItem($"iPhone sees this PC as: {System.Net.Dns.GetHostName()}") { Enabled = false });
        _menu.Items.Add(new ToolStripSeparator());

        AddPhoneItems();
        _menu.Items.Add(new ToolStripMenuItem("Pair a new iPhone...", null, (_, _) => OpenUri("ms-settings:bluetooth")));
        _menu.Items.Add(new ToolStripSeparator());

        AddOutputItems();
        _menu.Items.Add(new ToolStripSeparator());

        var receiverOn = new ToolStripMenuItem("Receiver on") { Checked = _manager.ReceiverOn, CheckOnClick = true };
        receiverOn.Click += async (_, _) => await _manager.SetReceiverOnAsync(receiverOn.Checked);
        _menu.Items.Add(receiverOn);
        _menu.Items.Add(BuildSettingsMenu());
        _menu.Items.Add(new ToolStripMenuItem("Open log file", null, (_, _) => OpenUri(Log.FilePath)));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitApp()));

        _menu.ResumeLayout();
    }

    private void AddPhoneItems()
    {
        var phones = _manager.Phones
            .OrderByDescending(_manager.IsAllowed)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        if (phones.Count == 0)
        {
            _menu.Items.Add(new ToolStripMenuItem("No paired iPhone found") { Enabled = false });
            return;
        }

        foreach (var phone in phones)
        {
            var p = phone; // Capture for the handlers below.
            if (!_manager.IsAllowed(p))
            {
                var item = new ToolStripMenuItem($"{p.Name} (paired, not allowed)");
                item.DropDownItems.Add(new ToolStripMenuItem("Allow and connect", null, async (_, _) => await _manager.AllowAsync(p)));
                _menu.Items.Add(item);
                continue;
            }

            var label = p.State switch
            {
                PhoneState.Connected => "connected",
                PhoneState.Connecting => "connecting...",
                PhoneState.Ready => "ready",
                _ => "off",
            };
            var phoneItem = new ToolStripMenuItem($"{p.Name}: {label}") { Checked = p.State == PhoneState.Connected };

            if (p.State == PhoneState.Connected)
                phoneItem.DropDownItems.Add(new ToolStripMenuItem("Disconnect", null, async (_, _) => await _manager.DisconnectAsync(p)));
            else
                phoneItem.DropDownItems.Add(new ToolStripMenuItem("Connect", null, async (_, _) => await _manager.ConnectAsync(p))
                {
                    Enabled = _manager.ReceiverOn && p.State != PhoneState.Connecting,
                });

            if (p.LastError is { } error)
                phoneItem.DropDownItems.Add(new ToolStripMenuItem(error) { Enabled = false });

            phoneItem.DropDownItems.Add(new ToolStripSeparator());
            phoneItem.DropDownItems.Add(new ToolStripMenuItem("Stop allowing this device", null, (_, _) => _manager.Disallow(p)));
            _menu.Items.Add(phoneItem);
        }
    }

    private void AddOutputItems()
    {
        var outputMenu = new ToolStripMenuItem("Output device");
        var defaultId = _audio.DefaultOutputId;
        var outputs = _audio.GetOutputs();
        if (outputs.Count == 0)
            outputMenu.DropDownItems.Add(new ToolStripMenuItem("No output devices") { Enabled = false });

        foreach (var output in outputs)
        {
            var o = output;
            outputMenu.DropDownItems.Add(new ToolStripMenuItem(o.Name, null, async (_, _) => await SwitchOutputAsync(o.Id))
            {
                Checked = o.Id == defaultId,
            });
        }
        outputMenu.DropDownItems.Add(new ToolStripSeparator());
        outputMenu.DropDownItems.Add(new ToolStripMenuItem("Windows sound settings...", null, (_, _) => OpenUri("ms-settings:sound")));
        _menu.Items.Add(outputMenu);

        var volume = _audio.Volume;
        _syncingVolume = true;
        _volumeSlider.Value = volume ?? 0;
        _syncingVolume = false;
        _volumeSlider.Enabled = volume is not null;
        _menu.Items.Add(new ToolStripMenuItem(volume is null ? "iPhone volume (connect first)" : $"iPhone volume ({volume}%)") { Enabled = false });
        _menu.Items.Add(_volumeHost);

        var mute = new ToolStripMenuItem("Mute iPhone") { Checked = _audio.Muted, CheckOnClick = true, Enabled = volume is not null };
        mute.Click += (_, _) => _audio.Muted = mute.Checked;
        _menu.Items.Add(mute);
    }

    private ToolStripMenuItem BuildSettingsMenu()
    {
        var menu = new ToolStripMenuItem("Settings");

        var startup = new ToolStripMenuItem("Start with Windows") { Checked = StartupRegistration.IsEnabled, CheckOnClick = true };
        startup.Click += (_, _) => StartupRegistration.Set(startup.Checked);
        menu.DropDownItems.Add(startup);

        menu.DropDownItems.Add(Toggle("Connect automatically at start and after sleep",
            () => _settings.AutoConnect, v => _settings.AutoConnect = v));
        menu.DropDownItems.Add(Toggle("Reconnect if the connection drops",
            () => _settings.AutoReconnect, v => _settings.AutoReconnect = v));
        menu.DropDownItems.Add(Toggle("Reconnect after switching output device",
            () => _settings.ReconnectAfterOutputSwitch, v => _settings.ReconnectAfterOutputSwitch = v));
        menu.DropDownItems.Add(Toggle("Show notifications",
            () => _settings.ShowNotifications, v => _settings.ShowNotifications = v));
        return menu;
    }

    private ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set)
    {
        var item = new ToolStripMenuItem(text) { Checked = get(), CheckOnClick = true };
        item.Click += (_, _) => { set(item.Checked); _settings.Save(); };
        return item;
    }

    // ------------------------------------------------------------------ actions

    private async Task SwitchOutputAsync(string deviceId)
    {
        if (deviceId == _audio.DefaultOutputId) return;
        if (!_audio.SetDefaultOutput(deviceId))
        {
            Notify("Could not switch output", "Use Windows sound settings to choose the output device.");
            return;
        }
        if (_settings.ReconnectAfterOutputSwitch) await _manager.ReopenActiveAsync();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        // SystemEvents may raise this on another thread; hop back to the UI thread.
        _ui.Post(async _ =>
        {
            try { await _manager.RecoverAfterResumeAsync(); }
            catch (Exception ex) { Log.Error("Resume handling failed", ex); }
        }, null);
    }

    internal static void OpenUri(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Error($"Could not open {target}", ex); }
    }

    private void ExitApp()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _healthTimer.Stop();
        _manager.Dispose();
        _form.AllowClose = true;
        _form.Close();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }
}
