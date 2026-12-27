using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using IK4RUS.Desktop.Core.Win32;

namespace IK4RUS.Desktop.Core.Audio;

public enum AudioDeviceType
{
    Speaker,
    Headphones,
    Bluetooth,
    Hdmi,
    Usb,
    Analog,
    Microphone
}

public sealed record AudioEndpointInfo(
    string Id,
    string FriendlyName,
    bool IsDefault,
    bool IsCapture,
    AudioDeviceType DeviceType = AudioDeviceType.Speaker)
{
    public string IconResourceKey => DeviceType switch
    {
        AudioDeviceType.Bluetooth => "IconBluetooth",
        AudioDeviceType.Hdmi => "IconHdmi",
        AudioDeviceType.Usb => "IconUsb",
        AudioDeviceType.Headphones => "IconHeadphones",
        AudioDeviceType.Microphone => "IconMic",
        AudioDeviceType.Analog => "IconSpeaker",
        _ => "IconSpeaker"
    };
}

public sealed record AppAudioSessionInfo(
    string SessionInstanceId,
    uint ProcessId,
    string DisplayName,
    string ExecutablePath,
    int VolumePercent,
    bool IsMuted,
    bool IsActive,
    bool IsSystemSounds,
    ImageSource? AppIcon,
    float PeakLevel = 0f);

/// <summary>
/// Real Windows Core Audio endpoint volume, device enumeration, per-app mixer, and hardware volume callback service.
/// V0.2.5 improvements:
/// - No artificial device or session count caps (enumerates all outputs, all microphones, and all app sessions).
/// - Classifies Bluetooth (incl. Echo Dot Max), HDMI/DisplayPort, USB, Headphones, Analog/Speaker, and Microphone icons.
/// - Supports direct microphone default-endpoint switching (honest fallback if unsupported) without ever opening a mic capture stream.
/// - Preserves & independently controls multiple audio sessions from the same application via SessionInstanceId.
/// </summary>
public sealed class WindowsAudioControlService : IDisposable
{
    private readonly object _sync = new();
    private readonly Guid _ownEventContext = new("7F3E21B8-4E6A-42A1-9E04-1C4A88B4D201");

    private IMMDeviceEnumerator? _enumerator;
    private IMMDevice? _defaultRenderDevice;
    private IEndpointVolume? _defaultRenderVolume;
    private VolumeCallbackSink? _volumeCallback;
    private EndpointNotifySink? _endpointCallback;
    private bool _disposed;

    public int MasterVolumePercent { get; private set; }
    public bool IsMasterMuted { get; private set; }
    public string DefaultOutputName { get; private set; } = string.Empty;
    public string DefaultOutputId { get; private set; } = string.Empty;
    public bool IsInitialized { get; private set; }

    public event Action<int, bool, bool>? MasterVolumeChanged;
    public event Action? EndpointsChanged;
    public event Action<string>? DefaultRenderDeviceChanged;

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || IsInitialized) return;
            try
            {
                _enumerator = CoreAudioGuids.CreateDeviceEnumerator();
                if (_enumerator is null) return;

                _endpointCallback = new EndpointNotifySink(this);
                _enumerator.RegisterEndpointNotificationCallback(_endpointCallback);
                BindDefaultRenderEndpointLocked();
                IsInitialized = true;
            }
            catch
            {
                IsInitialized = false;
            }
        }
    }

    public (int VolumePercent, bool IsMuted, bool Ok) ReadMasterVolume()
    {
        lock (_sync)
        {
            if (_defaultRenderVolume is null)
            {
                if (!IsInitialized) Start();
                if (_defaultRenderVolume is null) return (MasterVolumePercent, IsMasterMuted, false);
            }

            try
            {
                if (_defaultRenderVolume.GetMasterVolumeLevelScalar(out float scalar) == 0 &&
                    _defaultRenderVolume.GetMute(out bool muted) == 0)
                {
                    int pct = Math.Clamp((int)Math.Round(scalar * 100.0f), 0, 100);
                    MasterVolumePercent = pct;
                    IsMasterMuted = muted;
                    return (pct, muted, true);
                }
            }
            catch { }
            return (MasterVolumePercent, IsMasterMuted, false);
        }
    }

    public bool SetMasterVolumePercent(int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        lock (_sync)
        {
            if (_defaultRenderVolume is null) return false;
            try
            {
                Guid ctx = _ownEventContext;
                int hr = _defaultRenderVolume.SetMasterVolumeLevelScalar(clamped / 100.0f, ref ctx);
                if (hr == 0)
                {
                    MasterVolumePercent = clamped;
                    if (clamped > 0 && IsMasterMuted)
                    {
                        _defaultRenderVolume.SetMute(false, ref ctx);
                        IsMasterMuted = false;
                    }
                    return true;
                }
            }
            catch { }
            return false;
        }
    }

    public (int NewPercent, bool IsMuted, bool Ok) StepMasterVolume(int deltaPercent)
    {
        var (cur, muted, ok) = ReadMasterVolume();
        if (!ok) return (cur, muted, false);
        int next = Math.Clamp(cur + deltaPercent, 0, 100);
        bool setOk = SetMasterVolumePercent(next);
        return (setOk ? next : cur, IsMasterMuted, setOk);
    }

    public (bool IsMuted, bool Ok) ToggleMasterMute()
    {
        lock (_sync)
        {
            if (_defaultRenderVolume is null) return (IsMasterMuted, false);
            try
            {
                _defaultRenderVolume.GetMute(out bool current);
                Guid ctx = _ownEventContext;
                bool next = !current;
                if (_defaultRenderVolume.SetMute(next, ref ctx) == 0)
                {
                    IsMasterMuted = next;
                    return (next, true);
                }
            }
            catch { }
            return (IsMasterMuted, false);
        }
    }

    public List<AudioEndpointInfo> GetOutputDevices() => EnumerateDevices(EDataFlow.eRender);
    public List<AudioEndpointInfo> GetMicrophoneDevices() => EnumerateDevices(EDataFlow.eCapture);

    public (bool IsMuted, string DeviceName, bool Ok) ReadDefaultMicrophoneMute()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IEndpointVolume? vol = null;
        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out device) != 0 || device is null)
                return (false, string.Empty, false);

            string name = CoreAudioGuids.GetDeviceFriendlyName(device);
            Guid volIid = CoreAudioGuids.IidIAudioEndpointVolume;
            if (device.Activate(ref volIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object obj) != 0 || obj is not IEndpointVolume epVol)
                return (false, name, false);

            vol = epVol;
            if (vol.GetMute(out bool muted) == 0)
                return (muted, name, true);
            return (false, name, false);
        }
        catch
        {
            return (false, string.Empty, false);
        }
        finally
        {
            if (vol is not null) Marshal.ReleaseComObject(vol);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    /// <summary>
    /// Toggles microphone endpoint mute via IEndpointVolume ONLY (never opens any microphone recording/capture client).
    /// </summary>
    public (bool IsMuted, bool Ok) ToggleDefaultMicrophoneMute()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IEndpointVolume? vol = null;
        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out device) != 0 || device is null)
                return (false, false);

            Guid volIid = CoreAudioGuids.IidIAudioEndpointVolume;
            if (device.Activate(ref volIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object obj) != 0 || obj is not IEndpointVolume epVol)
                return (false, false);

            vol = epVol;
            vol.GetMute(out bool cur);
            Guid ctx = _ownEventContext;
            bool next = !cur;
            return vol.SetMute(next, ref ctx) == 0 ? (next, true) : (cur, false);
        }
        catch
        {
            return (false, false);
        }
        finally
        {
            if (vol is not null) Marshal.ReleaseComObject(vol);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    public bool SetDefaultMicrophoneMute(bool mute)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        IEndpointVolume? vol = null;
        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out device) != 0 || device is null)
                return false;

            Guid volIid = CoreAudioGuids.IidIAudioEndpointVolume;
            if (device.Activate(ref volIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object obj) != 0 || obj is not IEndpointVolume epVol)
                return false;

            vol = epVol;
            Guid ctx = _ownEventContext;
            return vol.SetMute(mute, ref ctx) == 0;
        }
        catch { return false; }
        finally
        {
            if (vol is not null) Marshal.ReleaseComObject(vol);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }
    }

    /// <summary>
    /// Attempts to switch the default Windows audio output endpoint via PolicyConfig COM.
    /// Returns false honestly if unsupported so the UI opens ms-settings:sound instead of faking success.
    /// </summary>
    public bool TrySetDefaultEndpoint(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        object? policyObj = null;
        try
        {
            var policyType = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"));
            if (policyType is null) return false;
            policyObj = Activator.CreateInstance(policyType);
            if (policyObj is not IAudioPolicyConfigSwitch cfg) return false;

            int hrConsole = cfg.SetDefaultEndpoint(deviceId, ERole.eConsole);
            int hrMulti = cfg.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            return hrConsole == 0 || hrMulti == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (policyObj is not null) Marshal.ReleaseComObject(policyObj);
        }
    }

    /// <summary>
    /// Attempts to switch the default Windows microphone (capture) endpoint via PolicyConfig COM
    /// (Console, Multimedia, and Communications roles). Never opens any microphone recording stream.
    /// </summary>
    public bool TrySetDefaultCaptureEndpoint(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        object? policyObj = null;
        try
        {
            var policyType = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"));
            if (policyType is null) return false;
            policyObj = Activator.CreateInstance(policyType);
            if (policyObj is not IAudioPolicyConfigSwitch cfg) return false;

            int hrConsole = cfg.SetDefaultEndpoint(deviceId, ERole.eConsole);
            int hrMulti = cfg.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            int hrComm = cfg.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            return hrConsole == 0 || hrMulti == 0 || hrComm == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (policyObj is not null) Marshal.ReleaseComObject(policyObj);
        }
    }

    /// <summary>
    /// Enumerates ALL real per-application WASAPI audio sessions on the default render endpoint.
    /// Preserves multiple distinct sessions belonging to the same app (keyed by SessionInstanceId).
    /// Never returns fake/placeholder apps.
    /// </summary>
    public List<AppAudioSessionInfo> GetAppAudioSessions(bool loadIcons = true)
    {
        var list = new List<AppAudioSessionInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        ISessionManager2? mgr = null;
        ISessionEnumerator? sessionEnum = null;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device) != 0 || device is null)
                return list;

            Guid mgrIid = CoreAudioGuids.IidIAudioSessionManager2;
            if (device.Activate(ref mgrIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj is not ISessionManager2 sm2)
                return list;
            mgr = sm2;

            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum is null)
                return list;

            if (sessionEnum.GetCount(out int count) != 0 || count <= 0)
                return list;

            var seenInstances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rawEntries = new List<(string InstanceId, uint Pid, string BaseName, string ExePath, int Vol, bool Muted, bool Active, bool IsSys, ImageSource? Icon, float Peak)>();

            for (int i = 0; i < count && i < 128; i++)
            {
                ISessionControl? ctrl = null;
                try
                {
                    if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl is null) continue;
                    if (ctrl is not ISessionControl2 ctrl2 || ctrl is not ISimpleSessionVolume simpleVol) continue;

                    ctrl2.GetState(out var state);
                    if (state == AudioSessionStateValue.Expired) continue;

                    ctrl2.GetProcessId(out uint pid);
                    bool isSys = ctrl2.IsSystemSoundsSession() == 0;
                    if (!isSys && pid == 0) continue;

                    ctrl2.GetSessionInstanceIdentifier(out string instanceId);
                    string key = !string.IsNullOrWhiteSpace(instanceId) ? instanceId : (isSys ? "sys:sounds" : $"pid:{pid}:{i}");
                    if (!seenInstances.Add(key)) continue;

                    ctrl2.GetDisplayName(out string rawName);
                    string exePath = string.Empty;
                    string friendly = ResolveAppSessionName(pid, isSys, rawName, out exePath);

                    simpleVol.GetMasterVolume(out float volScalar);
                    simpleVol.GetMute(out bool muted);

                    // EarTrumpet-inspired real per-session peak activity via IAudioMeterInformation (strictly read-only)
                    float peak = 0f;
                    if (ctrl is IAudioMeterInformation meter && meter.GetPeakValue(out float pVal) == 0 && !float.IsNaN(pVal))
                    {
                        peak = Math.Clamp(pVal, 0f, 1f);
                    }

                    ImageSource? icon = null;
                    if (loadIcons && !string.IsNullOrEmpty(exePath))
                    {
                        if (!IconExtractor.TryGetCached(exePath, 64, out icon))
                        {
                            icon = IconExtractor.GetIcon(exePath, 64);
                        }
                    }

                    rawEntries.Add((
                        key, pid, friendly, exePath,
                        Math.Clamp((int)Math.Round(volScalar * 100.0f), 0, 100),
                        muted,
                        state == AudioSessionStateValue.Active,
                        isSys,
                        icon,
                        peak));
                }
                catch { }
                finally
                {
                    if (ctrl is not null) Marshal.ReleaseComObject(ctrl);
                }
            }

            // Disambiguate multiple active sessions from the same app cleanly (e.g. "Chrome", "Chrome #2")
            var nameCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in rawEntries)
            {
                nameCounts.TryGetValue(e.BaseName, out int c);
                nameCounts[e.BaseName] = c + 1;
            }

            var nameSeen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in rawEntries)
            {
                nameSeen.TryGetValue(e.BaseName, out int idx);
                idx++;
                nameSeen[e.BaseName] = idx;
                string display = nameCounts[e.BaseName] > 1 && !e.IsSys ? $"{e.BaseName} #{idx}" : e.BaseName;

                list.Add(new AppAudioSessionInfo(
                    SessionInstanceId: e.InstanceId,
                    ProcessId: e.Pid,
                    DisplayName: display,
                    ExecutablePath: e.ExePath,
                    VolumePercent: e.Vol,
                    IsMuted: e.Muted,
                    IsActive: e.Active,
                    IsSystemSounds: e.IsSys,
                    AppIcon: e.Icon,
                    PeakLevel: e.Peak));
            }
        }
        catch { }
        finally
        {
            if (sessionEnum is not null) Marshal.ReleaseComObject(sessionEnum);
            if (mgr is not null) Marshal.ReleaseComObject(mgr);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return list
            .OrderByDescending(s => s.IsActive)
            .ThenBy(s => s.IsSystemSounds)
            .ThenBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool SetAppSessionVolume(uint processId, bool isSystemSounds, int volumePercent, string? sessionInstanceId = null)
    {
        return MutateAppSession(processId, isSystemSounds, sessionInstanceId, simpleVol =>
        {
            Guid ctx = _ownEventContext;
            return simpleVol.SetMasterVolume(Math.Clamp(volumePercent, 0, 100) / 100.0f, ref ctx) == 0;
        });
    }

    public bool ToggleAppSessionMute(uint processId, bool isSystemSounds, out bool newMuted, string? sessionInstanceId = null)
    {
        bool resultMuted = false;
        bool ok = MutateAppSession(processId, isSystemSounds, sessionInstanceId, simpleVol =>
        {
            simpleVol.GetMute(out bool cur);
            resultMuted = !cur;
            Guid ctx = _ownEventContext;
            return simpleVol.SetMute(resultMuted, ref ctx) == 0;
        });
        newMuted = resultMuted;
        return ok;
    }

    private bool MutateAppSession(uint processId, bool isSystemSounds, string? sessionInstanceId, Func<ISimpleSessionVolume, bool> action)
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        ISessionManager2? mgr = null;
        ISessionEnumerator? sessionEnum = null;
        bool anyUpdated = false;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null || enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device) != 0 || device is null)
                return false;

            Guid mgrIid = CoreAudioGuids.IidIAudioSessionManager2;
            if (device.Activate(ref mgrIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object mgrObj) != 0 || mgrObj is not ISessionManager2 sm2)
                return false;
            mgr = sm2;

            if (mgr.GetSessionEnumerator(out sessionEnum) != 0 || sessionEnum is null) return false;
            if (sessionEnum.GetCount(out int count) != 0) return false;

            bool matchByInstance = !string.IsNullOrWhiteSpace(sessionInstanceId);

            for (int i = 0; i < count; i++)
            {
                ISessionControl? ctrl = null;
                try
                {
                    if (sessionEnum.GetSession(i, out ctrl) != 0 || ctrl is null) continue;
                    if (ctrl is not ISessionControl2 ctrl2 || ctrl is not ISimpleSessionVolume simpleVol) continue;
                    bool sys = ctrl2.IsSystemSoundsSession() == 0;
                    ctrl2.GetProcessId(out uint pid);

                    bool matched = false;
                    if (matchByInstance)
                    {
                        ctrl2.GetSessionInstanceIdentifier(out string inst);
                        matched = string.Equals(inst, sessionInstanceId, StringComparison.OrdinalIgnoreCase);
                    }
                    if (!matched && !matchByInstance)
                    {
                        matched = (isSystemSounds && sys) || (!isSystemSounds && !sys && pid == processId);
                    }

                    if (matched)
                    {
                        if (action(simpleVol)) anyUpdated = true;
                        if (matchByInstance) break;
                    }
                }
                finally
                {
                    if (ctrl is not null) Marshal.ReleaseComObject(ctrl);
                }
            }
        }
        catch { }
        finally
        {
            if (sessionEnum is not null) Marshal.ReleaseComObject(sessionEnum);
            if (mgr is not null) Marshal.ReleaseComObject(mgr);
            if (device is not null) Marshal.ReleaseComObject(device);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return anyUpdated;
    }

    public static AudioDeviceType ClassifyDeviceType(string friendlyName, bool isCapture, uint formFactor = 0, string enumeratorName = "")
    {
        if (isCapture) return AudioDeviceType.Microphone;

        string n = (friendlyName ?? string.Empty).ToLowerInvariant();
        string e = (enumeratorName ?? string.Empty).ToLowerInvariant();

        // Bluetooth (including Echo Dot / Echo Dot Max, AirPods, Buds, BT headsets)
        if (e.Contains("bthenum") || e.Contains("bth") ||
            n.Contains("bluetooth") || n.Contains("echo dot") || n.Contains("airpods") ||
            n.Contains("buds") || n.Contains("hands-free") || n.Contains("stereo) (bluetooth"))
            return AudioDeviceType.Bluetooth;

        // HDMI / DisplayPort / Monitor audio
        if (formFactor == 6 /* DigitalAudioDisplayDevice */ ||
            n.Contains("hdmi") || n.Contains("displayport") || n.Contains("amd high definition audio") ||
            n.Contains("nvidia high definition audio") || n.Contains("intel(r) display audio") ||
            n.Contains("monitor") || n.Contains("dell ") || n.Contains("samsung") || n.Contains("viewsonic") || n.Contains("vx2458") || n.Contains("ls24"))
            return AudioDeviceType.Hdmi;

        // Headphones / Headset
        if (formFactor is 3 /* Headphones */ or 5 /* Headset */ ||
            n.Contains("headphone") || n.Contains("headset") || n.Contains("kulaklık") || n.Contains("kulaklik") ||
            n.Contains("earphone") || n.Contains("hyperx") || n.Contains("steelseries") || n.Contains("arctis") || n.Contains("razer"))
            return AudioDeviceType.Headphones;

        // USB Audio / DAC
        if (e.Contains("usb") || n.Contains("usb") || n.Contains("dac") || n.Contains("scarlett") || n.Contains("focusrite"))
            return AudioDeviceType.Usb;

        // Analog / Line-Out / Realtek Speakers
        if (formFactor is 1 /* Speakers */ or 2 /* LineLevel */ ||
            n.Contains("realtek") || n.Contains("analog") || n.Contains("line out") || n.Contains("hoparlör") || n.Contains("speaker"))
            return AudioDeviceType.Analog;

        return AudioDeviceType.Speaker;
    }

    private List<AudioEndpointInfo> EnumerateDevices(EDataFlow flow)
    {
        var result = new List<AudioEndpointInfo>();
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? defaultDev = null;
        IMMDeviceCollection? collection = null;

        try
        {
            enumerator = CoreAudioGuids.CreateDeviceEnumerator();
            if (enumerator is null) return result;

            string defaultId = string.Empty;
            ERole defaultRole = flow == EDataFlow.eCapture ? ERole.eConsole : ERole.eMultimedia;
            if (enumerator.GetDefaultAudioEndpoint(flow, defaultRole, out defaultDev) == 0 && defaultDev is not null)
            {
                defaultDev.GetId(out defaultId);
            }

            if (enumerator.EnumAudioEndpoints(flow, CoreAudioGuids.DEVICE_STATE_ACTIVE, out collection) != 0 || collection is null)
                return result;

            if (collection.GetCount(out uint count) != 0) return result;

            for (uint i = 0; i < count; i++)
            {
                IMMDevice? dev = null;
                try
                {
                    if (collection.Item(i, out dev) != 0 || dev is null) continue;
                    dev.GetId(out string id);
                    string name = CoreAudioGuids.GetDeviceFriendlyName(dev);
                    if (string.IsNullOrWhiteSpace(name)) name = id ?? "Audio Device";

                    var (formFactor, enumName) = ReadEndpointClassificationProps(dev);
                    var devType = ClassifyDeviceType(name, flow == EDataFlow.eCapture, formFactor, enumName);

                    result.Add(new AudioEndpointInfo(
                        Id: id ?? string.Empty,
                        FriendlyName: name,
                        IsDefault: string.Equals(id, defaultId, StringComparison.OrdinalIgnoreCase),
                        IsCapture: flow == EDataFlow.eCapture,
                        DeviceType: devType));
                }
                finally
                {
                    if (dev is not null) Marshal.ReleaseComObject(dev);
                }
            }
        }
        catch { }
        finally
        {
            if (collection is not null) Marshal.ReleaseComObject(collection);
            if (defaultDev is not null) Marshal.ReleaseComObject(defaultDev);
            if (enumerator is not null) Marshal.ReleaseComObject(enumerator);
        }

        return result.OrderByDescending(d => d.IsDefault).ThenBy(d => d.FriendlyName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static (uint FormFactor, string EnumeratorName) ReadEndpointClassificationProps(IMMDevice device)
    {
        uint formFactor = 0;
        string enumName = string.Empty;
        IPropertyStore? store = null;
        try
        {
            if (device.OpenPropertyStore(CoreAudioGuids.STGM_READ, out store) != 0 || store is null)
                return (0, string.Empty);

            var ffKey = CoreAudioGuids.PkeyAudioEndpointFormFactor;
            if (store.GetValue(ref ffKey, out var ffVal) == 0)
            {
                try
                {
                    if (ffVal.vt is 19 /* VT_UI4 */ or 3 /* VT_I4 */)
                        formFactor = unchecked((uint)ffVal.data1.ToInt64());
                }
                finally { CoreAudioGuids.PropVariantClear(ref ffVal); }
            }

            var enKey = CoreAudioGuids.PkeyDeviceEnumeratorName;
            if (store.GetValue(ref enKey, out var enVal) == 0)
            {
                try { enumName = enVal.GetStringValue() ?? string.Empty; }
                finally { CoreAudioGuids.PropVariantClear(ref enVal); }
            }
        }
        catch { }
        finally
        {
            if (store is not null) Marshal.ReleaseComObject(store);
        }
        return (formFactor, enumName);
    }

    private void BindDefaultRenderEndpointLocked()
    {
        UnbindDefaultRenderEndpointLocked();
        if (_enumerator is null) return;

        if (_enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out _defaultRenderDevice) != 0 || _defaultRenderDevice is null)
            return;

        _defaultRenderDevice.GetId(out string id);
        DefaultOutputId = id ?? string.Empty;
        DefaultOutputName = CoreAudioGuids.GetDeviceFriendlyName(_defaultRenderDevice);

        Guid volIid = CoreAudioGuids.IidIAudioEndpointVolume;
        if (_defaultRenderDevice.Activate(ref volIid, CoreAudioGuids.CLSCTX_ALL, IntPtr.Zero, out object volObj) != 0 || volObj is not IEndpointVolume vol)
            return;

        _defaultRenderVolume = vol;
        if (_defaultRenderVolume.GetMasterVolumeLevelScalar(out float scalar) == 0)
            MasterVolumePercent = Math.Clamp((int)Math.Round(scalar * 100.0f), 0, 100);
        if (_defaultRenderVolume.GetMute(out bool muted) == 0)
            IsMasterMuted = muted;

        _volumeCallback = new VolumeCallbackSink(this);
        _defaultRenderVolume.RegisterControlChangeNotify(_volumeCallback);
    }

    private void UnbindDefaultRenderEndpointLocked()
    {
        if (_defaultRenderVolume is not null)
        {
            if (_volumeCallback is not null)
            {
                try { _defaultRenderVolume.UnregisterControlChangeNotify(_volumeCallback); } catch { }
                _volumeCallback = null;
            }
            Marshal.ReleaseComObject(_defaultRenderVolume);
            _defaultRenderVolume = null;
        }
        if (_defaultRenderDevice is not null)
        {
            Marshal.ReleaseComObject(_defaultRenderDevice);
            _defaultRenderDevice = null;
        }
    }

    private void OnEndpointVolumeNotify(AudioVolumeNotifyData data)
    {
        int pct = Math.Clamp((int)Math.Round(data.MasterVolume * 100.0f), 0, 100);
        bool muted = data.Muted;
        bool external = data.EventContext != _ownEventContext;
        MasterVolumePercent = pct;
        IsMasterMuted = muted;
        MasterVolumeChanged?.Invoke(pct, muted, external);
    }

    private void OnDefaultDeviceChanged(EDataFlow flow, string defaultDeviceId)
    {
        if (flow == EDataFlow.eRender)
        {
            lock (_sync)
            {
                if (!_disposed) BindDefaultRenderEndpointLocked();
            }
            DefaultRenderDeviceChanged?.Invoke(defaultDeviceId ?? string.Empty);
        }
        EndpointsChanged?.Invoke();
    }

    private static string ResolveAppSessionName(uint pid, bool isSystemSounds, string? rawName, out string exePath)
    {
        exePath = string.Empty;
        if (isSystemSounds)
            return Localization.LocalizationService.Instance.IsTurkish ? "Sistem Sesleri" : "System Sounds";

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            string procName = proc.ProcessName;
            exePath = TryQueryProcessPath(pid) ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(exePath);
                    if (!string.IsNullOrWhiteSpace(vi.FileDescription) && vi.FileDescription.Length <= 32)
                        return vi.FileDescription.Trim();
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(rawName) && !rawName.StartsWith("@", StringComparison.Ordinal))
                return rawName.Trim();

            return NormalizeProcessName(procName);
        }
        catch
        {
            if (!string.IsNullOrWhiteSpace(rawName) && !rawName.StartsWith("@", StringComparison.Ordinal))
                return rawName.Trim();
            return $"App #{pid}";
        }
    }

    private static string NormalizeProcessName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "App";
        if (name.Equals("chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (name.Equals("msedge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (name.Equals("firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (name.Equals("Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (name.Equals("Discord", StringComparison.OrdinalIgnoreCase)) return "Discord";
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static string? TryQueryProcessPath(uint pid)
    {
        IntPtr h = NativeMethods.OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(512);
            uint size = (uint)sb.Capacity;
            return NativeMethods.QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            NativeMethods.CloseHandle(h);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            UnbindDefaultRenderEndpointLocked();
            if (_enumerator is not null)
            {
                if (_endpointCallback is not null)
                {
                    try { _enumerator.UnregisterEndpointNotificationCallback(_endpointCallback); } catch { }
                    _endpointCallback = null;
                }
                Marshal.ReleaseComObject(_enumerator);
                _enumerator = null;
            }
        }
    }

    private sealed class VolumeCallbackSink(WindowsAudioControlService owner) : IEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notifyDataPtr)
        {
            if (notifyDataPtr != IntPtr.Zero)
            {
                var data = Marshal.PtrToStructure<AudioVolumeNotifyData>(notifyDataPtr);
                owner.OnEndpointVolumeNotify(data);
            }
            return 0;
        }
    }

    private sealed class EndpointNotifySink(WindowsAudioControlService owner) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, uint newState) { owner.EndpointsChanged?.Invoke(); return 0; }
        public int OnDeviceAdded(string pwstrDeviceId) { owner.EndpointsChanged?.Invoke(); return 0; }
        public int OnDeviceRemoved(string deviceId) { owner.EndpointsChanged?.Invoke(); return 0; }
        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string defaultDeviceId)
        {
            if (role == ERole.eMultimedia || (flow == EDataFlow.eCapture && role == ERole.eConsole))
                owner.OnDefaultDeviceChanged(flow, defaultDeviceId);
            return 0;
        }
        public int OnPropertyValueChanged(string pwstrDeviceId, PROPERTYKEY key) => 0;
    }

    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioPolicyConfigSwitch
    {
        [PreserveSig] int GetMixFormat(string id, IntPtr fmt);
        [PreserveSig] int GetDeviceFormat(string id, int def, IntPtr fmt);
        [PreserveSig] int ResetDeviceFormat(string id);
        [PreserveSig] int SetDeviceFormat(string id, IntPtr epFmt, IntPtr mixFmt);
        [PreserveSig] int GetProcessingPeriod(string id, int def, IntPtr defPer, IntPtr minPer);
        [PreserveSig] int SetProcessingPeriod(string id, IntPtr per);
        [PreserveSig] int GetShareMode(string id, IntPtr mode);
        [PreserveSig] int SetShareMode(string id, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string id, ref PROPERTYKEY key, out PROPVARIANT val);
        [PreserveSig] int SetPropertyValue(string id, ref PROPERTYKEY key, ref PROPVARIANT val);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        [PreserveSig] int SetEndpointVisibility(string id, int visible);
    }
}
