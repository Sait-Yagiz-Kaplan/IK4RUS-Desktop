using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.Capture;

/// <summary>
/// Local offline Windows OCR capability bridge using documented WinRT Windows.Media.Ocr.OcrEngine
/// via pure combase.dll activation (zero cloud calls, zero external NuGet dependencies).
/// Honestly reports Unavailable when Windows OCR language packs are not installed or runtime cannot activate.
/// </summary>
public sealed class LocalOcrService
{
    private const string OcrEngineClassName = "Windows.Media.Ocr.OcrEngine";
    private const string SoftwareBitmapClassName = "Windows.Graphics.Imaging.SoftwareBitmap";
    private const string BufferClassName = "Windows.Storage.Streams.Buffer";

    // IOcrEngineStatics: {5BFFA85A-3384-3540-9940-699120D428A8}
    private static readonly Guid IidOcrEngineStatics = new("5BFFA85A-3384-3540-9940-699120D428A8");
    // ISoftwareBitmapStatics: {DF0385DB-672F-4A9D-806E-C2442F343E86}
    private static readonly Guid IidSoftwareBitmapStatics = new("DF0385DB-672F-4A9D-806E-C2442F343E86");
    private static readonly Guid IidBufferFactory = new("71AF914D-C10F-484B-BC50-14BC623B3A27");
    private static readonly Guid IidBufferByteAccess = new("905A0FEF-BC53-11DF-8C49-001E4FC686DA");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IidClosable = new("30D5A829-7FA4-4026-83BB-D75BAE4EA99E");

    public static (bool Supported, string Diagnostic) ProbeAvailability()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            return (false, "Windows.Media.Ocr requires Windows 10 1809+.");

        IntPtr hClass = IntPtr.Zero;
        IntPtr statics = IntPtr.Zero;
        IntPtr engine = IntPtr.Zero;
        try
        {
            _ = RoInitialize(1);
            if (WindowsCreateString(OcrEngineClassName, OcrEngineClassName.Length, out hClass) < 0)
                return (false, "Unable to allocate WinRT class HSTRING.");

            Guid iid = IidOcrEngineStatics;
            int hr = RoGetActivationFactory(hClass, ref iid, out statics);
            if (hr < 0 || statics == IntPtr.Zero)
                return (false, $"Windows.Media.Ocr activation unavailable (HR=0x{hr:X8}).");

            // IOcrEngineStatics vtable: 6=MaxImageDimension, 7=AvailableRecognizerLanguages, 8=IsLanguageSupported, 9=TryCreateFromLanguage, 10=TryCreateFromUserProfileLanguages
            hr = GetSlot<FnOutPtr>(statics, 10)(statics, out engine);
            if (hr < 0 || engine == IntPtr.Zero)
                return (false, "Windows OCR language pack not installed for current user profile (Settings -> Time & Language -> Language).");

            return (true, "Local Windows.Media.Ocr engine ready (offline).");
        }
        catch (Exception ex)
        {
            return (false, $"Windows OCR probe error: {ex.Message}");
        }
        finally
        {
            SafeRelease(engine);
            SafeRelease(statics);
            if (hClass != IntPtr.Zero) WindowsDeleteString(hClass);
        }
    }

    public async Task<OcrExtractionResult> RecognizeAsync(BitmapSource image, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(image);
        var bgra = CaptureEditorEngine.EnsureFrozenBgra32(image);
        int w = bgra.PixelWidth;
        int h = bgra.PixelHeight;
        int stride = w * 4;
        byte[] bytes = new byte[stride * h];
        bgra.CopyPixels(bytes, stride, 0);

        return await Task.Run(() => RecognizeBgraSync(bytes, w, h, ct), ct);
    }

    private static OcrExtractionResult RecognizeBgraSync(byte[] bgraBytes, int width, int height, CancellationToken ct)
    {
        if (width <= 0 || height <= 0 || bgraBytes.Length < width * height * 4)
            return new OcrExtractionResult(false, false, "", "", "Invalid bitmap dimensions.");

        IntPtr hOcrClass = IntPtr.Zero, ocrStatics = IntPtr.Zero, ocrEngine = IntPtr.Zero;
        IntPtr hBufClass = IntPtr.Zero, bufFactory = IntPtr.Zero, ibuf = IntPtr.Zero, byteAccess = IntPtr.Zero;
        IntPtr hBmpClass = IntPtr.Zero, bmpStatics = IntPtr.Zero, softBmp = IntPtr.Zero;
        IntPtr asyncOp = IntPtr.Zero, asyncInfo = IntPtr.Zero, ocrResult = IntPtr.Zero;
        try
        {
            _ = RoInitialize(1);

            // 1. Create OcrEngine from user profile languages
            if (WindowsCreateString(OcrEngineClassName, OcrEngineClassName.Length, out hOcrClass) < 0)
                return new OcrExtractionResult(false, false, "", "", "Failed to create WinRT HSTRING.");
            Guid iidOcr = IidOcrEngineStatics;
            int hr = RoGetActivationFactory(hOcrClass, ref iidOcr, out ocrStatics);
            if (hr < 0 || ocrStatics == IntPtr.Zero)
                return new OcrExtractionResult(false, false, "", "", $"Windows.Media.Ocr unavailable (HR=0x{hr:X8}).");

            hr = GetSlot<FnOutPtr>(ocrStatics, 10)(ocrStatics, out ocrEngine);
            if (hr < 0 || ocrEngine == IntPtr.Zero)
                return new OcrExtractionResult(false, false, "", "", "No installed Windows OCR language pack found.");

            // 2. Allocate Windows.Storage.Streams.Buffer & copy BGRA bytes
            if (WindowsCreateString(BufferClassName, BufferClassName.Length, out hBufClass) < 0)
                return new OcrExtractionResult(true, false, "", "", "Buffer class string failed.");
            Guid iidBuf = IidBufferFactory;
            hr = RoGetActivationFactory(hBufClass, ref iidBuf, out bufFactory);
            if (hr < 0 || bufFactory == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"IBufferFactory failed (HR=0x{hr:X8}).");

            hr = GetSlot<FnUInt32OutPtr>(bufFactory, 6)(bufFactory, (uint)bgraBytes.Length, out ibuf);
            if (hr < 0 || ibuf == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"Buffer.Create failed (HR=0x{hr:X8}).");

            // IBuffer::put_Length is slot 8
            GetSlot<FnSetUInt32>(ibuf, 8)(ibuf, (uint)bgraBytes.Length);

            Guid iidByteAcc = IidBufferByteAccess;
            hr = Marshal.QueryInterface(ibuf, ref iidByteAcc, out byteAccess);
            if (hr < 0 || byteAccess == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"IBufferByteAccess QI failed (HR=0x{hr:X8}).");

            hr = GetSlot<FnOutPtr>(byteAccess, 3)(byteAccess, out IntPtr rawBufPtr);
            if (hr < 0 || rawBufPtr == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"IBufferByteAccess.Buffer failed (HR=0x{hr:X8}).");
            Marshal.Copy(bgraBytes, 0, rawBufPtr, bgraBytes.Length);

            // 3. SoftwareBitmap.CreateCopyFromBuffer(ibuf, BitmapPixelFormat.Bgra8 = 87, width, height)
            if (WindowsCreateString(SoftwareBitmapClassName, SoftwareBitmapClassName.Length, out hBmpClass) < 0)
                return new OcrExtractionResult(true, false, "", "", "SoftwareBitmap class string failed.");
            Guid iidBmp = IidSoftwareBitmapStatics;
            hr = RoGetActivationFactory(hBmpClass, ref iidBmp, out bmpStatics);
            if (hr < 0 || bmpStatics == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"ISoftwareBitmapStatics failed (HR=0x{hr:X8}).");

            // ISoftwareBitmapStatics: 6=Copy, 7=Convert, 8=ConvertWithAlpha, 9=CreateCopyFromBuffer(buf, format, w, h)
            hr = GetSlot<FnCreateCopyFromBuffer>(bmpStatics, 9)(bmpStatics, ibuf, 87 /* Bgra8 */, width, height, out softBmp);
            if (hr < 0 || softBmp == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"SoftwareBitmap.CreateCopyFromBuffer failed (HR=0x{hr:X8}).");

            // 4. IOcrEngine::RecognizeAsync(softBmp) is slot 6
            hr = GetSlot<FnPtrOutPtr>(ocrEngine, 6)(ocrEngine, softBmp, out asyncOp);
            if (hr < 0 || asyncOp == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"OcrEngine.RecognizeAsync failed (HR=0x{hr:X8}).");

            Guid iidAi = IidAsyncInfo;
            hr = Marshal.QueryInterface(asyncOp, ref iidAi, out asyncInfo);
            if (hr < 0 || asyncInfo == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", "IAsyncInfo QI failed.");

            // Poll IAsyncInfo::get_Status (slot 7): 0=Started, 1=Completed, 2=Canceled, 3=Error
            int waitedMs = 0;
            int status = 0;
            while (waitedMs < 4000)
            {
                ct.ThrowIfCancellationRequested();
                GetSlot<FnOutInt32>(asyncInfo, 7)(asyncInfo, out status);
                if (status != 0) break;
                Thread.Sleep(15);
                waitedMs += 15;
            }
            if (status != 1)
                return new OcrExtractionResult(true, false, "", "", $"OCR async did not complete cleanly (status={status}).");

            // IAsyncOperation<OcrResult>::GetResults is slot 8
            hr = GetSlot<FnOutPtr>(asyncOp, 8)(asyncOp, out ocrResult);
            if (hr < 0 || ocrResult == IntPtr.Zero)
                return new OcrExtractionResult(true, false, "", "", $"OcrResult GetResults failed (HR=0x{hr:X8}).");

            // IOcrResult: 6=Lines, 7=TextAngle, 8=Text
            hr = GetSlot<FnOutPtr>(ocrResult, 8)(ocrResult, out IntPtr hText);
            string extracted = ReadAndDeleteHString(hText);
            return new OcrExtractionResult(true, true, extracted.Trim(), "user-profile",
                string.IsNullOrWhiteSpace(extracted) ? "OCR completed (no text detected)." : $"OCR extracted {extracted.Length} chars.");
        }
        catch (OperationCanceledException)
        {
            return new OcrExtractionResult(true, false, "", "", "OCR canceled.");
        }
        catch (Exception ex)
        {
            return new OcrExtractionResult(false, false, "", "", $"Local OCR error: {ex.Message}");
        }
        finally
        {
            SafeRelease(ocrResult);
            SafeRelease(asyncInfo);
            TryCloseAndRelease(asyncOp);
            TryCloseAndRelease(softBmp);
            SafeRelease(bmpStatics);
            SafeRelease(byteAccess);
            SafeRelease(ibuf);
            SafeRelease(bufFactory);
            SafeRelease(ocrEngine);
            SafeRelease(ocrStatics);
            if (hBmpClass != IntPtr.Zero) WindowsDeleteString(hBmpClass);
            if (hBufClass != IntPtr.Zero) WindowsDeleteString(hBufClass);
            if (hOcrClass != IntPtr.Zero) WindowsDeleteString(hOcrClass);
        }
    }

    private static T GetSlot<T>(IntPtr ptr, int slot) where T : Delegate
    {
        IntPtr vt = Marshal.ReadIntPtr(ptr);
        return Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(vt, slot * IntPtr.Size));
    }

    private static void SafeRelease(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero) { try { Marshal.Release(ptr); } catch { } }
    }

    private static void TryCloseAndRelease(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return;
        IntPtr closable = IntPtr.Zero;
        try
        {
            Guid iid = IidClosable;
            if (Marshal.QueryInterface(ptr, ref iid, out closable) == 0 && closable != IntPtr.Zero)
                GetSlot<FnVoid>(closable, 6)(closable);
        }
        catch { }
        finally
        {
            SafeRelease(closable);
            SafeRelease(ptr);
        }
    }

    private static string ReadAndDeleteHString(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero) return string.Empty;
        try
        {
            IntPtr buf = WindowsGetStringRawBuffer(hstring, out uint len);
            return (buf == IntPtr.Zero || len == 0) ? string.Empty : (Marshal.PtrToStringUni(buf, (int)len) ?? string.Empty);
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnVoid(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnOutPtr(IntPtr self, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnOutInt32(IntPtr self, out int result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnSetUInt32(IntPtr self, uint val);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnUInt32OutPtr(IntPtr self, uint arg, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnPtrOutPtr(IntPtr self, IntPtr arg, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FnCreateCopyFromBuffer(IntPtr self, IntPtr buffer, int pixelFormat, int width, int height, out IntPtr result);

    [DllImport("combase.dll", ExactSpelling = true)] private static extern int RoInitialize(int initType);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll", ExactSpelling = true)] private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
}
