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
    // Only the iPhone's audio is controlled, never the PC's master volume. Windows plays a connected
    // A2DP source in one of two ways, depending on the Windows build:
    //   1. as a *recording* endpoint played through the speakers ("Listen to this device"), or
    //   2. as an audio *session* on the output device (a line in the Windows volume mixer).
    // Both have their own volume, mute and level meter. We look for (1) first, then (2).

    // PKEY_Device_ContainerId: shared by the Bluetooth device and its audio endpoints.
    private static readonly PropertyKey ContainerIdKey = new(new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"), 2);

    private sealed class PhoneTarget
    {
        public AudioEndpointVolume? Endpoint { get; init; }
        public SimpleAudioVolume? Session { get; init; }
        public AudioMeterInformation? Meter { get; init; }
        public string Description { get; init; } = "";
    }

    private Func<IReadOnlyList<(Guid? ContainerId, string Name)>>? _connectedPhones;
    private PhoneTarget? _target;
    private DateTime _targetTime;
    private DateTime _lastNotFoundLog;
    private string _lastTargetDescription = "";

    /// <summary>Tells this class which phones are currently streaming (called on every lookup).</summary>
    public void SetPhoneSource(Func<IReadOnlyList<(Guid? ContainerId, string Name)>> connectedPhones) =>
        _connectedPhones = connectedPhones;

    /// <summary>Forget the cached target (e.g. after a phone connects or disconnects).</summary>
    public void ResetPhoneEndpoint() => _target = null;

    private PhoneTarget? Target()
    {
        if (_target is not null && (DateTime.UtcNow - _targetTime).TotalSeconds < 2) return _target;
        _targetTime = DateTime.UtcNow;
        _target = FindTarget();
        if (_target is not null && _target.Description != _lastTargetDescription)
        {
            _lastTargetDescription = _target.Description;
            Log.Info($"iPhone audio: using {_target.Description}");
        }
        return _target;
    }

    private PhoneTarget? FindTarget()
    {
        var phones = _connectedPhones?.Invoke() ?? Array.Empty<(Guid?, string)>();
        if (phones.Count == 0) return null;
        return FindRecordingEndpoint(phones) ?? FindSession(phones);
    }

    private PhoneTarget? FindRecordingEndpoint(IReadOnlyList<(Guid? ContainerId, string Name)> phones)
    {
        List<MMDevice> captures;
        try { captures = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).ToList(); }
        catch (Exception ex) { Log.Error("Could not list recording endpoints", ex); return null; }

        foreach (var device in captures)
        {
            string name;
            try { name = device.FriendlyName; } catch { continue; }
            var container = ContainerIdOf(device);
            var match = (container is not null && phones.Any(p => p.ContainerId == container))
                || phones.Any(p => !string.IsNullOrWhiteSpace(p.Name) && name.Contains(p.Name, StringComparison.OrdinalIgnoreCase));
            if (!match) continue;
            try
            {
                return new PhoneTarget
                {
                    Endpoint = device.AudioEndpointVolume,
                    Meter = device.AudioMeterInformation,
                    Description = $"recording endpoint '{name}'",
                };
            }
            catch (Exception ex)
            {
                Log.Error($"Recording endpoint '{name}' unusable", ex);
            }
        }
        return null;
    }

    private PhoneTarget? FindSession(IReadOnlyList<(Guid? ContainerId, string Name)> phones)
    {
        MMDevice output;
        SessionCollection sessions;
        try
        {
            output = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            output.AudioSessionManager.RefreshSessions();
            sessions = output.AudioSessionManager.Sessions;
        }
        catch (Exception ex)
        {
            Log.Error("Could not list audio sessions", ex);
            return null;
        }

        AudioSessionControl? best = null;
        var bestScore = 0;
        var bestDescription = "";
        var seen = new List<string>();

        for (var i = 0; i < sessions.Count; i++)
        {
            try
            {
                var session = sessions[i];
                if (session.IsSystemSoundsSession) continue;
                var pid = (int)session.GetProcessID;
                if (pid == Environment.ProcessId) continue;

                var process = ProcessName(pid);
                var display = session.DisplayName ?? "";
                var text = $"{display} {session.IconPath} {session.GetSessionIdentifier}";
                seen.Add($"[{process}#{pid} '{display}' {session.State}]");

                var score = 0;
                if (phones.Any(p => !string.IsNullOrWhiteSpace(p.Name) && text.Contains(p.Name, StringComparison.OrdinalIgnoreCase)))
                    score = 4;
                else if (ContainsAny(text, "bluetooth", "bthavctp", "bthaudio", "a2dp", "bthenum"))
                    score = 3;
                else if (ContainsAny(process, "audiodg", "svchost", "bthavctp", "bluetooth"))
                    score = session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive ? 2 : 1;

                if (score > bestScore)
                {
                    best = session;
                    bestScore = score;
                    bestDescription = $"session {process}#{pid} '{display}' (match score {score})";
                }
            }
            catch
            {
                // Session went away while we looked at it.
            }
        }

        if (best is not null)
        {
            try
            {
                return new PhoneTarget
                {
                    Session = best.SimpleAudioVolume,
                    Meter = best.AudioMeterInformation,
                    Description = bestDescription,
                };
            }
            catch (Exception ex)
            {
                Log.Error("Matched session unusable", ex);
            }
        }

        if ((DateTime.UtcNow - _lastNotFoundLog).TotalSeconds > 30)
        {
            _lastNotFoundLog = DateTime.UtcNow;
            Log.Info($"iPhone audio not found. Sessions on '{SafeName(output)}': {(seen.Count == 0 ? "none" : string.Join(" ", seen))}");
        }
        return null;
    }

    private static bool ContainsAny(string text, params string[] words) =>
        words.Any(w => text.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static string ProcessName(int pid)
    {
        if (pid == 0) return "system";
        try { return System.Diagnostics.Process.GetProcessById(pid).ProcessName; }
        catch { return "?"; }
    }

    private static string SafeName(MMDevice device)
    {
        try { return device.FriendlyName; } catch { return "?"; }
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

    /// <summary>Live peak level (0-1) of the iPhone's audio, for the visualiser. 0 when not found.</summary>
    public float Peak
    {
        get
        {
            try { return Target()?.Meter?.MasterPeakValue ?? 0; }
            catch { _target = null; return 0; }
        }
    }

    /// <summary>The iPhone's volume on this PC, 0-100, or null when it can't be found.</summary>
    public int? Volume
    {
        get
        {
            try
            {
                var t = Target();
                if (t?.Endpoint is { } e) return (int)Math.Round(e.MasterVolumeLevelScalar * 100);
                if (t?.Session is { } s) return (int)Math.Round(s.Volume * 100);
            }
            catch
            {
                _target = null;
            }
            return null;
        }
        set
        {
            if (value is null) return;
            var level = Math.Clamp(value.Value, 0, 100) / 100f;
            try
            {
                var t = Target();
                if (t?.Endpoint is { } e) e.MasterVolumeLevelScalar = level;
                else if (t?.Session is { } s) s.Volume = level;
            }
            catch (Exception ex)
            {
                _target = null;
                Log.Error("Could not set iPhone volume", ex);
            }
        }
    }

    /// <summary>Mutes only the iPhone's audio.</summary>
    public bool Muted
    {
        get
        {
            try
            {
                var t = Target();
                return t?.Endpoint?.Mute ?? t?.Session?.Mute ?? false;
            }
            catch
            {
                return false;
            }
        }
        set
        {
            try
            {
                var t = Target();
                if (t?.Endpoint is { } e) e.Mute = value;
                else if (t?.Session is { } s) s.Mute = value;
            }
            catch (Exception ex)
            {
                _target = null;
                Log.Error("Could not change iPhone mute", ex);
            }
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
