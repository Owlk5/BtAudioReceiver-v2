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

    private AudioEndpointVolume? DefaultVolume()
    {
        try { return _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).AudioEndpointVolume; }
        catch { return null; }
    }

    private MMDevice? _meterDevice;
    private DateTime _meterDeviceTime;

    /// <summary>
    /// Current peak level (0-1) of everything playing on the default output device. Polled ~30 times
    /// a second by the window's visualiser; the device lookup is cached for a second to keep it cheap.
    /// </summary>
    public float Peak
    {
        get
        {
            try
            {
                if (_meterDevice is null || (DateTime.UtcNow - _meterDeviceTime).TotalSeconds > 1)
                {
                    _meterDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    _meterDeviceTime = DateTime.UtcNow;
                }
                return _meterDevice.AudioMeterInformation.MasterPeakValue;
            }
            catch
            {
                _meterDevice = null;
                return 0;
            }
        }
    }

    /// <summary>Master volume of the default output device, 0-100, or null if there is no device.</summary>
    public int? Volume
    {
        get => DefaultVolume() is { } v ? (int)Math.Round(v.MasterVolumeLevelScalar * 100) : null;
        set
        {
            if (value is null || DefaultVolume() is not { } v) return;
            try { v.MasterVolumeLevelScalar = Math.Clamp(value.Value, 0, 100) / 100f; }
            catch (Exception ex) { Log.Error("Could not set volume", ex); }
        }
    }

    public bool Muted
    {
        get => DefaultVolume()?.Mute ?? false;
        set
        {
            if (DefaultVolume() is not { } v) return;
            try { v.Mute = value; }
            catch (Exception ex) { Log.Error("Could not change mute", ex); }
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
