using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace BtAudioReceiver;

/// <summary>
/// Output-device list, default-device switching and volume.
///
/// Windows plays Bluetooth A2DP-sink audio on the *default* output device; AudioPlaybackConnection
/// has no way to pick an endpoint. So "choosing the output device" here means changing the Windows
/// default playback device, which uses the undocumented IPolicyConfig interface (the same one the
/// Windows sound settings use). It has been stable since Windows 7, but Microsoft does not promise it.
/// </summary>
internal sealed class AudioOutput
{
    private readonly MMDeviceEnumerator _enumerator = new();

    public sealed record Output(string Id, string Name);

    public IReadOnlyList<Output> GetOutputs()
    {
        var list = new List<Output>();
        try
        {
            foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                list.Add(new Output(device.ID, device.FriendlyName));
        }
        catch (Exception ex)
        {
            Log.Error("Could not list output devices", ex);
        }
        return list;
    }

    public string? DefaultOutputId
    {
        get
        {
            try { return _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; }
            catch { return null; } // No active output device at all.
        }
    }

    public bool SetDefaultOutput(string deviceId)
    {
        object? instance = null;
        try
        {
            instance = new PolicyConfigClient();
            var policy = (IPolicyConfig)instance;
            // 0 = eConsole, 1 = eMultimedia. Leave eCommunications (calls) alone.
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, 0));
            Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(deviceId, 1));
            Log.Info($"Default output set to {deviceId}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not switch the default output device", ex);
            return false;
        }
        finally
        {
            if (instance is not null) Marshal.ReleaseComObject(instance);
        }
    }

    // ------------------------------------------------------------------ iPhone volume
    //
    // Windows exposes a connected A2DP source (the iPhone) as a *recording* endpoint and plays it
    // through the default output ("Listen to this device"). That endpoint has its own volume and
    // mute, so changing them affects only the iPhone's audio, not the rest of the PC.

    // PKEY_Device_ContainerId: shared by the Bluetooth device and its audio endpoints.
    private static readonly PropertyKey ContainerIdKey = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    private Func<IReadOnlyList<(Guid? ContainerId, string Name)>>? _connectedPhones;
    private MMDevice? _phoneDevice;
    private DateTime _phoneDeviceTime;
    private DateTime _lastNotFoundLog;

    /// <summary>Tells this class which phones are currently streaming (called on every lookup).</summary>
    public void SetPhoneSource(Func<IReadOnlyList<(Guid? ContainerId, string Name)>> connectedPhones) =>
        _connectedPhones = connectedPhones;

    /// <summary>Forget the cached endpoint (e.g. after a phone connects or disconnects).</summary>
    public void ResetPhoneEndpoint() => _phoneDevice = null;

    private MMDevice? PhoneEndpoint()
    {
        if (_phoneDevice is not null && (DateTime.UtcNow - _phoneDeviceTime).TotalSeconds < 2)
            return _phoneDevice;
        _phoneDevice = FindPhoneEndpoint();
        _phoneDeviceTime = DateTime.UtcNow;
        return _phoneDevice;
    }

    private MMDevice? FindPhoneEndpoint()
    {
        var phones = _connectedPhones?.Invoke() ?? Array.Empty<(Guid?, string)>();
        if (phones.Count == 0) return null;

        List<MMDevice> captures;
        try { captures = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList(); }
        catch (Exception ex) { Log.Error("Could not list recording endpoints", ex); return null; }

        // 1. Same device container as the paired iPhone (exact match).
        foreach (var device in captures)
        {
            var container = ContainerIdOf(device);
            if (container is not null && phones.Any(p => p.ContainerId == container)) return device;
        }

        // 2. Fallback: the endpoint name contains the iPhone's name.
        foreach (var device in captures)
        {
            string name;
            try { name = device.FriendlyName; } catch { continue; }
            if (phones.Any(p => !string.IsNullOrWhiteSpace(p.Name) && name.Contains(p.Name, StringComparison.OrdinalIgnoreCase)))
                return device;
        }

        if ((DateTime.UtcNow - _lastNotFoundLog).TotalSeconds > 30)
        {
            _lastNotFoundLog = DateTime.UtcNow;
            var names = string.Join(" | ", captures.Select(d => { try { return d.FriendlyName; } catch { return "?"; } }));
            Log.Info($"iPhone audio endpoint not found. Recording endpoints: {names}");
        }
        return null;
    }

    private static Guid? ContainerIdOf(MMDevice device)
    {
        try
        {
            var props = device.Properties;
            if (!props.Contains(ContainerIdKey)) return null;
            return props[ContainerIdKey].Value is Guid g ? g : null;
        }
        catch
        {
            return null;
        }
    }

    private AudioEndpointVolume? PhoneVolume()
    {
        try { return PhoneEndpoint()?.AudioEndpointVolume; }
        catch { _phoneDevice = null; return null; }
    }

    /// <summary>Live peak level (0-1) of the iPhone's audio, for the visualiser. 0 when not connected.</summary>
    public float Peak
    {
        get
        {
            try { return PhoneEndpoint()?.AudioMeterInformation.MasterPeakValue ?? 0; }
            catch { _phoneDevice = null; return 0; }
        }
    }

    /// <summary>The iPhone's volume on this PC, 0-100, or null when no iPhone is connected.</summary>
    public int? Volume
    {
        get => PhoneVolume() is { } v ? (int)Math.Round(v.MasterVolumeLevelScalar * 100) : null;
        set
        {
            if (value is null || PhoneVolume() is not { } v) return;
            try { v.MasterVolumeLevelScalar = Math.Clamp(value.Value, 0, 100) / 100f; }
            catch (Exception ex) { Log.Error("Could not set iPhone volume", ex); }
        }
    }

    /// <summary>Mutes only the iPhone's audio.</summary>
    public bool Muted
    {
        get
        {
            try { return PhoneVolume()?.Mute ?? false; }
            catch { return false; }
        }
        set
        {
            if (PhoneVolume() is not { } v) return;
            try { v.Mute = value; }
            catch (Exception ex) { Log.Error("Could not change iPhone mute", ex); }
        }
    }

    // ---- Undocumented Core Audio policy interface (Windows 7+). Only SetDefaultEndpoint is used;
    //      the other slots are declared with placeholder signatures to keep the vtable order. ----

    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(IntPtr deviceId, IntPtr format);
        [PreserveSig] int GetDeviceFormat(IntPtr deviceId, int useDefault, IntPtr format);
        [PreserveSig] int ResetDeviceFormat(IntPtr deviceId);
        [PreserveSig] int SetDeviceFormat(IntPtr deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(IntPtr deviceId, int useDefault, IntPtr defaultPeriod, IntPtr minimumPeriod);
        [PreserveSig] int SetProcessingPeriod(IntPtr deviceId, IntPtr period);
        [PreserveSig] int GetShareMode(IntPtr deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode(IntPtr deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue(IntPtr deviceId, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
        [PreserveSig] int SetEndpointVisibility(IntPtr deviceId, int visible);
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient
    {
    }
}
