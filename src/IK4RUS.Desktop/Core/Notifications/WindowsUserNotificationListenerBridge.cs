using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Notifications;

public enum WindowsNotificationBridgeState
{
    DisabledOptIn,
    UnavailableUnpackaged,
    PermissionNotRequested,
    Allowed,
    ConsentDenied,
    UnsupportedOs,
    Error
}

public sealed record WindowsNotificationBridgeStatus(
    WindowsNotificationBridgeState State,
    bool HasPackageIdentity,
    string? PackageFullName,
    bool IsConsentGranted,
    string DiagnosticTr,
    string DiagnosticEn);

public interface IWindowsNotificationBridge
{
    WindowsNotificationBridgeStatus ProbeStatus(bool userOptedIn);
    Task<WindowsNotificationBridgeStatus> RequestConsentAsync(bool userOptedIn, CancellationToken ct = default);
}

/// <summary>
/// Strictly opt-in, consent-based official Windows UserNotificationListener bridge.
/// - NEVER intercepts, hooks, or bypasses Windows Notification Center.
/// - Checks real MSIX / Sparse Package identity via kernel32!GetCurrentPackageFullName first.
///   Per Microsoft Learn docs, Windows.UI.Notifications.Management.UserNotificationListener requires
///   package identity + userNotificationListener capability + explicit user consent via RequestAccessAsync().
/// - Unpackaged Win32 builds honestly report UnavailableUnpackaged (LIVE_TEST_PENDING / requires MSIX or sparse package)
///   and link users to official ms-settings:notifications instead of faking access.
/// - When packaged identity IS present and user explicitly opts in & requests consent, activates the documented
///   WinRT static factory via combase.dll without external dependencies.
/// </summary>
public sealed class WindowsUserNotificationListenerBridge : IWindowsNotificationBridge
{
    private const int AppModelErrorNoPackage = 15700;
    private const int ErrorInsufficientBuffer = 122;

    private const string ListenerClassName = "Windows.UI.Notifications.Management.UserNotificationListener";
    // IUserNotificationListenerStatics: {FF6123CF-4386-4AA3-B73D-B804E5B63B23}
    private static readonly Guid IidUserNotificationListenerStatics = new("FF6123CF-4386-4AA3-B73D-B804E5B63B23");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");

    private WindowsNotificationBridgeStatus? _lastStatus;

    public static (bool HasPackageIdentity, string? PackageFullName, int Win32Error) CheckPackageIdentity()
    {
        try
        {
            uint length = 0;
            int rc = GetCurrentPackageFullName(ref length, IntPtr.Zero);
            if (rc == AppModelErrorNoPackage)
                return (false, null, rc);

            if (rc == ErrorInsufficientBuffer && length > 0 && length <= 512)
            {
                IntPtr buffer = Marshal.AllocHGlobal((int)length * 2);
                try
                {
                    rc = GetCurrentPackageFullName(ref length, buffer);
                    if (rc == 0)
                    {
                        string? name = Marshal.PtrToStringUni(buffer);
                        return (!string.IsNullOrWhiteSpace(name), name, 0);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            return (false, null, rc);
        }
        catch
        {
            return (false, null, -1);
        }
    }

    public WindowsNotificationBridgeStatus ProbeStatus(bool userOptedIn)
    {
        var (hasPkg, pkgName, _) = CheckPackageIdentity();

        if (!userOptedIn)
        {
            _lastStatus = new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.DisabledOptIn,
                hasPkg,
                pkgName,
                IsConsentGranted: false,
                DiagnosticTr: hasPkg
                    ? "Windows bildirim köprüsü kapalı (isteğe bağlı, izin gerektirir)."
                    : "Windows bildirim köprüsü kapalı · Paketsiz Win32 EXE (MSIX/Sparse Package kimliği yok).",
                DiagnosticEn: hasPkg
                    ? "Windows notification bridge disabled (opt-in; requires explicit consent)."
                    : "Windows notification bridge disabled · Unpackaged Win32 EXE (no MSIX/Sparse Package identity).");
            return _lastStatus;
        }

        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
        {
            _lastStatus = new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.UnsupportedOs,
                hasPkg,
                pkgName,
                IsConsentGranted: false,
                DiagnosticTr: "Bu Windows sürümü UserNotificationListener API'sini desteklemiyor.",
                DiagnosticEn: "This Windows version does not support UserNotificationListener.");
            return _lastStatus;
        }

        if (!hasPkg)
        {
            _lastStatus = new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.UnavailableUnpackaged,
                HasPackageIdentity: false,
                PackageFullName: null,
                IsConsentGranted: false,
                DiagnosticTr: "Resmi WinRT UserNotificationListener, MSIX veya Sparse Package kimliği + kullanıcı izni gerektirir. Yerel IK4RUS Bildirim Merkezi tam aktiftir.",
                DiagnosticEn: "Official WinRT UserNotificationListener requires MSIX or Sparse Package identity + explicit consent. Local IK4RUS Notification Hub is fully active.");
            return _lastStatus;
        }

        // Packaged identity present: inspect current access status without prompting or reading personal notifications
        var (ok, accessStatus, hr) = TryGetListenerAccessStatusReadOnly();
        if (!ok)
        {
            _lastStatus = new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.Error,
                HasPackageIdentity: true,
                PackageFullName: pkgName,
                IsConsentGranted: false,
                DiagnosticTr: $"WinRT UserNotificationListener sorgulanamadı (HRESULT 0x{hr:X8}).",
                DiagnosticEn: $"WinRT UserNotificationListener probe failed (HRESULT 0x{hr:X8}).");
            return _lastStatus;
        }

        _lastStatus = accessStatus switch
        {
            1 => new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.Allowed,
                true, pkgName, true,
                "İzin verildi (UserNotificationListener · paketli kimlik doğrulandı).",
                "Allowed (UserNotificationListener · package identity verified)."),
            2 => new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.ConsentDenied,
                true, pkgName, false,
                "Kullanıcı Windows bildirim erişimini reddetti (Windows Ayarları'ndan değiştirilebilir).",
                "Windows notification access denied by user (manageable in Windows Settings)."),
            _ => new WindowsNotificationBridgeStatus(
                WindowsNotificationBridgeState.PermissionNotRequested,
                true, pkgName, false,
                "Paketli kimlik mevcut · İzin henüz istenmedi (açık kullanıcı onayı bekleniyor).",
                "Package identity present · Consent not yet requested (explicit user approval required).")
        };
        return _lastStatus;
    }

    public Task<WindowsNotificationBridgeStatus> RequestConsentAsync(bool userOptedIn, CancellationToken ct = default)
    {
        if (!userOptedIn)
            return Task.FromResult(ProbeStatus(false));

        var (hasPkg, pkgName, _) = CheckPackageIdentity();
        if (!hasPkg)
            return Task.FromResult(ProbeStatus(true));

        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var (ok, accessStatus, hr) = TryRequestListenerConsent(ct);
            if (!ok)
            {
                return new WindowsNotificationBridgeStatus(
                    WindowsNotificationBridgeState.Error,
                    true, pkgName, false,
                    $"WinRT izin isteği tamamlanamadı (HRESULT 0x{hr:X8}).",
                    $"WinRT consent request failed (HRESULT 0x{hr:X8}).");
            }
            return accessStatus switch
            {
                1 => new WindowsNotificationBridgeStatus(
                    WindowsNotificationBridgeState.Allowed,
                    true, pkgName, true,
                    "Kullanıcı onayı verildi (UserNotificationListener aktif).",
                    "User consent granted (UserNotificationListener active)."),
                2 => new WindowsNotificationBridgeStatus(
                    WindowsNotificationBridgeState.ConsentDenied,
                    true, pkgName, false,
                    "Kullanıcı onayı reddedildi. Windows Bildirim Ayarları'ndan değiştirebilirsiniz.",
                    "User consent denied. You can adjust this in Windows Notification Settings."),
                _ => new WindowsNotificationBridgeStatus(
                    WindowsNotificationBridgeState.PermissionNotRequested,
                    true, pkgName, false,
                    "Bildirim erişim durumu belirlenemedi (Unspecified).",
                    "Notification access status remains unspecified.")
            };
        }, ct);
    }

    // Pure combase.dll WinRT ABI interop for IUserNotificationListenerStatics.get_Current (slot 6)
    // and IUserNotificationListener.GetAccessStatus (slot 7) / RequestAccessAsync (slot 6).
    private static (bool Ok, int AccessStatus, int HResult) TryGetListenerAccessStatusReadOnly()
    {
        IntPtr hstr = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr listener = IntPtr.Zero;
        try
        {
            _ = RoInitialize(1);
            int hr = WindowsCreateString(ListenerClassName, ListenerClassName.Length, out hstr);
            if (hr != 0) return (false, 0, hr);

            Guid iidStatics = IidUserNotificationListenerStatics;
            hr = RoGetActivationFactory(hstr, ref iidStatics, out factory);
            if (hr != 0 || factory == IntPtr.Zero) return (false, 0, hr);

            // IUserNotificationListenerStatics::get_Current -> vtable slot 6
            hr = GetSlot<FnOutPtr>(factory, 6)(factory, out listener);
            if (hr != 0 || listener == IntPtr.Zero) return (false, 0, hr);

            // IUserNotificationListener::GetAccessStatus -> vtable slot 7
            hr = GetSlot<FnOutInt32>(listener, 7)(listener, out int access);
            return (hr == 0, access, hr);
        }
        catch (Exception ex)
        {
            return (false, 0, ex.HResult);
        }
        finally
        {
            SafeRelease(listener);
            SafeRelease(factory);
            if (hstr != IntPtr.Zero) WindowsDeleteString(hstr);
        }
    }

    private static (bool Ok, int AccessStatus, int HResult) TryRequestListenerConsent(CancellationToken ct)
    {
        IntPtr hstr = IntPtr.Zero;
        IntPtr factory = IntPtr.Zero;
        IntPtr listener = IntPtr.Zero;
        IntPtr asyncOp = IntPtr.Zero;
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            _ = RoInitialize(1);
            int hr = WindowsCreateString(ListenerClassName, ListenerClassName.Length, out hstr);
            if (hr != 0) return (false, 0, hr);

            Guid iidStatics = IidUserNotificationListenerStatics;
            hr = RoGetActivationFactory(hstr, ref iidStatics, out factory);
            if (hr != 0 || factory == IntPtr.Zero) return (false, 0, hr);

            hr = GetSlot<FnOutPtr>(factory, 6)(factory, out listener);
            if (hr != 0 || listener == IntPtr.Zero) return (false, 0, hr);

            // IUserNotificationListener::RequestAccessAsync -> vtable slot 6
            hr = GetSlot<FnOutPtr>(listener, 6)(listener, out asyncOp);
            if (hr != 0 || asyncOp == IntPtr.Zero) return (false, 0, hr);

            Guid iidInfo = IidAsyncInfo;
            hr = Marshal.QueryInterface(asyncOp, ref iidInfo, out asyncInfo);
            if (hr != 0 || asyncInfo == IntPtr.Zero) return (false, 0, hr);

            var getStatus = GetSlot<FnOutInt32>(asyncInfo, 7); // IAsyncInfo::get_Status
            int waitedMs = 0;
            int asyncStatus = 0;
            while (waitedMs < 15000 && !ct.IsCancellationRequested)
            {
                hr = getStatus(asyncInfo, out asyncStatus);
                if (hr != 0 || asyncStatus != 0) break; // 0 = Started, 1 = Completed
                Thread.Sleep(40);
                waitedMs += 40;
            }

            if (asyncStatus != 1) return (false, 0, hr);

            // IAsyncOperation<UserNotificationListenerAccessStatus>::GetResults -> vtable slot 8
            hr = GetSlot<FnOutInt32>(asyncOp, 8)(asyncOp, out int resultStatus);
            return (hr == 0, resultStatus, hr);
        }
        catch (Exception ex)
        {
            return (false, 0, ex.HResult);
        }
        finally
        {
            SafeRelease(asyncInfo);
            SafeRelease(asyncOp);
            SafeRelease(listener);
            SafeRelease(factory);
            if (hstr != IntPtr.Zero) WindowsDeleteString(hstr);
        }
    }

    private static T GetSlot<T>(IntPtr comPtr, int vtableIndex) where T : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, vtableIndex * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
    }

    private static void SafeRelease(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            try { Marshal.Release(ptr); } catch { }
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutPtr(IntPtr self, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutInt32(IntPtr self, out int result);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int GetCurrentPackageFullName(ref uint packageFullNameLength, IntPtr packageFullName);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);
}
