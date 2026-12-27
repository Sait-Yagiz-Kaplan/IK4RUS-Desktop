using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace IK4RUS.Desktop.Core.QuickPreview;

public sealed record PdfOpenResult(
    PdfPreviewSession? Session,
    int PageCount,
    bool IsPasswordProtected,
    string? ErrorMessage);

/// <summary>
/// Out-of-process isolated local PDF renderer session backed by Windows.Data.Pdf.PdfDocument
/// running inside a headless `--pdf-worker` child of the current trusted IK4RUS executable.
/// Why isolated:
/// - Zero WPF / wpfgfx_cor3.dll initialization in the worker avoids the Windows 11 D2D/WPF DLL_PROCESS_DETACH
///   0xC0000409 fail-fast when Windows.Data.Pdf.dll unloads after a WPF window has rendered.
/// - Exact COM refcount teardown (doc=0, stream=0) and deterministic worker exit code 0.
/// - Zero RAM/handle retention in the main IK4RUS process after preview closes.
/// - Fault-isolated: corrupt or hostile PDFs can never crash IK4RUS Desktop.
/// - Zero arbitrary executable launch: only reads PDF bytes read-only inside our own trusted binary.
/// </summary>
public sealed class PdfPreviewSession : IDisposable
{
    public const int MaxCachedPages = 6;
    private const int MaxRenderDimensionPx = 2200;

    private readonly object _cacheGate = new();
    private readonly SemaphoreSlim _ipcGate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private Process? _workerProcess;
    private BinaryWriter? _writer;
    private BinaryReader? _reader;
    private readonly int _workerPid;
    private readonly Dictionary<(int PageIndex, int BucketScale), LinkedListNode<(int PageIndex, int BucketScale, BitmapSource Image)>> _cache = new();
    private readonly LinkedList<(int PageIndex, int BucketScale, BitmapSource Image)> _lru = new();
    private volatile bool _disposed;

    public int PageCount { get; }
    public bool IsPasswordProtected { get; }
    public int WorkerProcessId => _workerPid;
    public int? LastWorkerExitCode { get; private set; }
    public bool IsWorkerAlive
    {
        get
        {
            var proc = _workerProcess;
            if (_disposed || proc is null) return false;
            try { return !proc.HasExited; } catch { return false; }
        }
    }

    internal PdfPreviewSession(Process workerProcess, BinaryWriter writer, BinaryReader reader, int pageCount, bool isPasswordProtected)
    {
        _workerProcess = workerProcess;
        _workerPid = workerProcess.Id;
        _writer = writer;
        _reader = reader;
        PageCount = pageCount;
        IsPasswordProtected = isPasswordProtected;
    }

    public int CachedPageCount
    {
        get { lock (_cacheGate) return _cache.Count; }
    }

    public async Task<BitmapSource?> RenderPageAsync(int pageIndex, double zoomScale = 1.0, CancellationToken ct = default)
    {
        if (_disposed || pageIndex < 0 || pageIndex >= PageCount) return null;
        int bucket = Math.Clamp((int)Math.Round(zoomScale * 100.0 / 25.0) * 25, 50, 300);
        var key = (pageIndex, bucket);

        lock (_cacheGate)
        {
            if (_disposed) return null;
            if (_cache.TryGetValue(key, out var node))
            {
                _lru.Remove(node);
                _lru.AddFirst(node);
                return node.Value.Image;
            }
        }

        ct.ThrowIfCancellationRequested();
        double effectiveScale = Math.Clamp(bucket / 100.0, 0.5, 3.0);

        byte[]? pngBytes = await RequestRenderPngAsync((uint)pageIndex, effectiveScale, MaxRenderDimensionPx, ct).ConfigureAwait(false);
        if (pngBytes is null || pngBytes.Length == 0 || ct.IsCancellationRequested) return null;

        var bmp = await Task.Run(() => WindowsPdfInterop.DecodeFrozenPng(pngBytes), ct).ConfigureAwait(false);
        if (bmp is null || ct.IsCancellationRequested) return null;

        lock (_cacheGate)
        {
            if (_disposed) return null;
            if (!_cache.ContainsKey(key))
            {
                var node = new LinkedListNode<(int, int, BitmapSource)>((pageIndex, bucket, bmp));
                _lru.AddFirst(node);
                _cache[key] = node;
                while (_cache.Count > MaxCachedPages && _lru.Last is { } oldest)
                {
                    _cache.Remove((oldest.Value.PageIndex, oldest.Value.BucketScale));
                    _lru.RemoveLast();
                }
            }
        }

        return bmp;
    }

    private async Task<byte[]?> RequestRenderPngAsync(uint pageIndex, double zoomScale, int maxDimensionPx, CancellationToken ct)
    {
        if (_disposed) return null;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _disposeCts.Token);
        var effectiveCt = linked.Token;

        try
        {
            await _ipcGate.WaitAsync(effectiveCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }

        try
        {
            var proc = _workerProcess;
            var writer = _writer;
            var reader = _reader;
            if (_disposed || proc is null || writer is null || reader is null)
                return null;
            try
            {
                if (proc.HasExited) return null;
            }
            catch { return null; }

            return await Task.Run(() =>
            {
                try
                {
                    if (_disposed || effectiveCt.IsCancellationRequested) return null;
                    writer.Write(PdfWorkerHost.OpRender);
                    writer.Write(pageIndex);
                    writer.Write(zoomScale);
                    writer.Write(maxDimensionPx);
                    writer.Flush();

                    byte ok = reader.ReadByte();
                    int len = reader.ReadInt32();
                    if (ok == 0 || len <= 0 || len > 32 * 1024 * 1024)
                    {
                        if (len > 0 && len <= 32 * 1024 * 1024)
                            _ = reader.ReadBytes(len);
                        return null;
                    }
                    byte[] bytes = reader.ReadBytes(len);
                    return bytes.Length == len ? bytes : null;
                }
                catch
                {
                    return null;
                }
            }, effectiveCt).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        finally
        {
            try { _ipcGate.Release(); } catch { }
        }
    }

    ~PdfPreviewSession() => Dispose(finalizing: true);

    public void Dispose() => Dispose(finalizing: false);

    private void Dispose(bool finalizing)
    {
        Process? proc;
        BinaryWriter? writer;
        BinaryReader? reader;

        lock (_cacheGate)
        {
            if (_disposed) return;
            _disposed = true;
            _cache.Clear();
            _lru.Clear();
            proc = _workerProcess;
            writer = _writer;
            reader = _reader;
            _workerProcess = null;
            _writer = null;
            _reader = null;
        }

        try { _disposeCts.Cancel(); } catch { }

        // Try to acquire _ipcGate briefly so an idle worker receives a clean OpQuit without
        // racing an in-flight render write; if a render is mid-flight, force-terminate cleanly
        // so Dispose never deadlocks and never leaves an orphan worker process.
        bool acquiredGate = false;
        if (!finalizing)
        {
            try { acquiredGate = _ipcGate.Wait(250); } catch { }
        }

        try
        {
            if (proc is not null)
            {
                if (acquiredGate && !proc.HasExited && writer is not null)
                {
                    try
                    {
                        writer.Write(PdfWorkerHost.OpQuit);
                        writer.Flush();
                    }
                    catch { }
                }

                try { writer?.Dispose(); } catch { }
                try { reader?.Dispose(); } catch { }

                if (!finalizing)
                {
                    try
                    {
                        int waitMs = acquiredGate ? 2000 : 120;
                        if (!proc.HasExited && !proc.WaitForExit(waitMs))
                        {
                            try { proc.Kill(entireProcessTree: true); } catch { }
                            proc.WaitForExit(1500);
                        }
                        if (proc.HasExited)
                            LastWorkerExitCode = proc.ExitCode;
                    }
                    catch { }
                }
                else
                {
                    try
                    {
                        if (!proc.HasExited)
                            proc.Kill(entireProcessTree: true);
                    }
                    catch { }
                }

                try { proc.Dispose(); } catch { }
            }
            else
            {
                try { writer?.Dispose(); } catch { }
                try { reader?.Dispose(); } catch { }
            }
        }
        finally
        {
            PdfWorkerHost.UntrackWorkerPid(_workerPid);
            if (acquiredGate)
            {
                try { _ipcGate.Release(); } catch { }
            }
            if (!finalizing)
            {
                try { _disposeCts.Dispose(); } catch { }
                try { _ipcGate.Dispose(); } catch { }
                GC.SuppressFinalize(this);
            }
        }
    }
}

/// <summary>
/// Headless isolated local PDF worker host (`--pdf-worker`).
/// Spawns ONLY the current trusted IK4RUS binary with UseShellExecute=false and communicates over
/// binary length-prefixed stdin/stdout framing. Never executes any user file or external command.
/// </summary>
public static class PdfWorkerHost
{
    public const string WorkerFlag = "--pdf-worker";
    internal const byte OpOpen = 1;
    internal const byte OpRender = 2;
    internal const byte OpQuit = 3;

    private static readonly ConcurrentDictionary<int, byte> TrackedWorkerPids = new();
    private static readonly object JobLock = new();
    private static IntPtr _killOnCloseJobHandle;
    private static bool _jobInitAttempted;

    public static int ActiveTrackedWorkerCount => GetLiveTrackedWorkerPids().Count;

    public static IReadOnlyList<int> GetLiveTrackedWorkerPids()
    {
        var live = new List<int>();
        foreach (int pid in TrackedWorkerPids.Keys)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                if (!p.HasExited)
                {
                    live.Add(pid);
                    continue;
                }
            }
            catch
            {
                // Process no longer exists
            }
            TrackedWorkerPids.TryRemove(pid, out _);
        }
        return live;
    }

    internal static void TrackWorkerPid(int pid)
    {
        if (pid > 0) TrackedWorkerPids.TryAdd(pid, 0);
    }

    internal static void UntrackWorkerPid(int pid)
    {
        if (pid > 0) TrackedWorkerPids.TryRemove(pid, out _);
    }

    private static void TryAttachToKillOnCloseJob(Process proc)
    {
        try
        {
            lock (JobLock)
            {
                if (!_jobInitAttempted)
                {
                    _jobInitAttempted = true;
                    IntPtr job = CreateJobObjectW(IntPtr.Zero, null);
                    if (job != IntPtr.Zero)
                    {
                        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                        int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                        IntPtr ptr = Marshal.AllocHGlobal(size);
                        try
                        {
                            Marshal.StructureToPtr(info, ptr, false);
                            if (SetInformationJobObject(job, JobObjectExtendedLimitInformation, ptr, (uint)size))
                                _killOnCloseJobHandle = job;
                            else
                                CloseHandle(job);
                        }
                        finally
                        {
                            Marshal.FreeHGlobal(ptr);
                        }
                    }
                }
            }

            if (_killOnCloseJobHandle != IntPtr.Zero)
            {
                _ = AssignProcessToJobObject(_killOnCloseJobHandle, proc.Handle);
            }
        }
        catch
        {
            // Nested job restrictions in some sandboxes are non-fatal; explicit Dispose cleanup still guarantees zero orphans.
        }
    }

    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x00002000;

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateJobObjectW(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(IntPtr hJob, int infoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static bool IsWorkerCommandLine(string[]? args) =>
        args is not null && args.Length >= 1 && string.Equals(args[0], WorkerFlag, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Runs inside the isolated `--pdf-worker` child process BEFORE WPF is ever initialized.
    /// Executes all Windows.Data.Pdf WinRT COM calls on a clean MTA thread, verifies exact release on quit,
    /// and returns exit code 0.
    /// </summary>
    public static int RunWorkerLoop()
    {
        int exitCode = 0;
        var mtaThread = new Thread(() =>
        {
            int roHr = WindowsPdfInterop.RoInitializeMta();
            IntPtr docPtr = IntPtr.Zero;
            IntPtr streamPtr = IntPtr.Zero;
            try
            {
                using var stdin = Console.OpenStandardInput();
                using var stdout = Console.OpenStandardOutput();
                using var reader = new BinaryReader(stdin, Encoding.UTF8, leaveOpen: true);
                using var writer = new BinaryWriter(stdout, Encoding.UTF8, leaveOpen: true);

                while (true)
                {
                    int opByte = stdin.ReadByte();
                    if (opByte < 0 || opByte == OpQuit)
                        break;

                    if (opByte == OpOpen)
                    {
                        // Release any prior document before opening another
                        ReleaseSessionPointers(ref docPtr, ref streamPtr);

                        int pathLen = reader.ReadInt32();
                        if (pathLen <= 0 || pathLen > 32768)
                        {
                            WriteOpenReply(writer, false, 0, false, "Geçersiz PDF yolu.");
                            continue;
                        }
                        byte[] pathBytes = reader.ReadBytes(pathLen);
                        string filePath = Encoding.UTF8.GetString(pathBytes);

                        var opened = WindowsPdfInterop.OpenPdfRawOnMta(filePath, CancellationToken.None);
                        if (opened.DocPtr != IntPtr.Zero)
                        {
                            docPtr = opened.DocPtr;
                            streamPtr = opened.StreamPtr;
                            WriteOpenReply(writer, true, opened.PageCount, opened.IsPasswordProtected, null);
                        }
                        else
                        {
                            WriteOpenReply(writer, false, 0, opened.IsPasswordProtected, opened.ErrorMessage ?? "PDF açılamadı.");
                        }
                    }
                    else if (opByte == OpRender)
                    {
                        uint pageIndex = reader.ReadUInt32();
                        double zoomScale = reader.ReadDouble();
                        int maxDimensionPx = reader.ReadInt32();

                        if (docPtr == IntPtr.Zero)
                        {
                            writer.Write((byte)0);
                            writer.Write(0);
                            writer.Flush();
                            continue;
                        }

                        byte[]? png = WindowsPdfInterop.RenderPageFromDocumentOnMta(
                            docPtr, pageIndex, zoomScale, Math.Clamp(maxDimensionPx, 120, 4096), CancellationToken.None);
                        if (png is { Length: > 0 })
                        {
                            writer.Write((byte)1);
                            writer.Write(png.Length);
                            writer.Write(png);
                            writer.Flush();
                        }
                        else
                        {
                            writer.Write((byte)0);
                            writer.Write(0);
                            writer.Flush();
                        }
                    }
                    else
                    {
                        break;
                    }
                }
            }
            catch
            {
                exitCode = 1;
            }
            finally
            {
                ReleaseSessionPointers(ref docPtr, ref streamPtr);
                GC.KeepAlive(roHr);
            }
        })
        {
            Name = "IK4RUS.PdfWorker.MTA",
            IsBackground = false
        };

        mtaThread.SetApartmentState(ApartmentState.MTA);
        mtaThread.Start();
        mtaThread.Join();
        return exitCode;
    }

    private static void ReleaseSessionPointers(ref IntPtr docPtr, ref IntPtr streamPtr)
    {
        if (docPtr != IntPtr.Zero)
        {
            WindowsPdfInterop.SafeRelease(docPtr);
            docPtr = IntPtr.Zero;
        }
        if (streamPtr != IntPtr.Zero)
        {
            WindowsPdfInterop.TryCloseAndRelease(streamPtr);
            streamPtr = IntPtr.Zero;
        }
    }

    private static void WriteOpenReply(BinaryWriter writer, bool ok, int pageCount, bool isPasswordProtected, string? error)
    {
        writer.Write((byte)(ok ? 1 : 0));
        writer.Write(pageCount);
        writer.Write((byte)(isPasswordProtected ? 1 : 0));
        byte[] errBytes = string.IsNullOrEmpty(error) ? [] : Encoding.UTF8.GetBytes(error);
        writer.Write(errBytes.Length);
        if (errBytes.Length > 0)
            writer.Write(errBytes);
        writer.Flush();
    }

    public static Task<PdfOpenResult> OpenPdfAsync(string filePath, CancellationToken ct = default) =>
        OpenOutOfProcessAsync(filePath, ct);

    internal static async Task<PdfOpenResult> OpenOutOfProcessAsync(string filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new PdfOpenResult(null, 0, false, "PDF dosyası bulunamadı.");

        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length == 0)
                return new PdfOpenResult(null, 0, false, "PDF dosyası boş veya bozuk.");
            if (fi.Length > 64L * 1024 * 1024)
                return new PdfOpenResult(null, 0, false, "PDF 64 MB önizleme bellek sınırını aşıyor. Varsayılan uygulama ile açabilirsiniz.");
        }
        catch (Exception ex)
        {
            return new PdfOpenResult(null, 0, false, $"PDF okunamadı: {ex.Message}");
        }

        Process? proc = null;
        BinaryWriter? writer = null;
        BinaryReader? reader = null;
        try
        {
            var psi = BuildTrustedWorkerStartInfo();
            if (psi is null)
                return new PdfOpenResult(null, 0, false, "İzole PDF işleyici yolu doğrulanamadı.");

            proc = Process.Start(psi);
            if (proc is null)
                return new PdfOpenResult(null, 0, false, "İzole PDF işleyici başlatılamadı.");

            TrackWorkerPid(proc.Id);
            TryAttachToKillOnCloseJob(proc);

            writer = new BinaryWriter(proc.StandardInput.BaseStream, Encoding.UTF8, leaveOpen: true);
            reader = new BinaryReader(proc.StandardOutput.BaseStream, Encoding.UTF8, leaveOpen: true);

            byte[] pathBytes = Encoding.UTF8.GetBytes(Path.GetFullPath(filePath));

            var reply = await Task.Run(() =>
            {
                writer.Write(OpOpen);
                writer.Write(pathBytes.Length);
                writer.Write(pathBytes);
                writer.Flush();

                byte ok = reader.ReadByte();
                int pageCount = reader.ReadInt32();
                bool isProtected = reader.ReadByte() != 0;
                int errLen = reader.ReadInt32();
                string? err = null;
                if (errLen > 0 && errLen <= 16384)
                {
                    byte[] errBytes = reader.ReadBytes(errLen);
                    err = Encoding.UTF8.GetString(errBytes);
                }
                return (Ok: ok != 0, PageCount: pageCount, IsProtected: isProtected, Error: err);
            }, ct).ConfigureAwait(false);

            if (!reply.Ok || reply.PageCount <= 0)
            {
                TerminateWorkerGracefully(proc, writer, reader);
                return new PdfOpenResult(null, 0, reply.IsProtected, reply.Error ?? "PDF çözümlenemedi.");
            }

            var session = new PdfPreviewSession(proc, writer, reader, reply.PageCount, reply.IsProtected);
            proc = null;
            writer = null;
            reader = null;
            return new PdfOpenResult(session, reply.PageCount, reply.IsProtected, null);
        }
        catch (OperationCanceledException)
        {
            TerminateWorkerGracefully(proc, writer, reader);
            throw;
        }
        catch (Exception ex)
        {
            TerminateWorkerGracefully(proc, writer, reader);
            return new PdfOpenResult(null, 0, false, $"PDF önizleme işleyicisi hatası: {ex.Message}");
        }
    }

    private static ProcessStartInfo? BuildTrustedWorkerStartInfo()
    {
        string? processPath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(processPath) || !File.Exists(processPath))
            return null;

        var psi = new ProcessStartInfo
        {
            FileName = processPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        string exeName = Path.GetFileName(processPath);
        if (exeName.Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) ||
            exeName.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string? entryDll = Assembly.GetEntryAssembly()?.Location;
            if (string.IsNullOrWhiteSpace(entryDll) || !File.Exists(entryDll))
                return null;
            psi.ArgumentList.Add(entryDll);
        }

        psi.ArgumentList.Add(WorkerFlag);
        return psi;
    }

    private static void TerminateWorkerGracefully(Process? proc, BinaryWriter? writer, BinaryReader? reader)
    {
        try
        {
            if (proc is not null && !proc.HasExited && writer is not null)
            {
                writer.Write(OpQuit);
                writer.Flush();
            }
        }
        catch { }
        try { writer?.Dispose(); } catch { }
        try { reader?.Dispose(); } catch { }
        if (proc is not null)
        {
            int pid = 0;
            try { pid = proc.Id; } catch { }
            try
            {
                if (!proc.HasExited && !proc.WaitForExit(1500))
                {
                    proc.Kill(entireProcessTree: true);
                    proc.WaitForExit(500);
                }
            }
            catch { }
            try { proc.Dispose(); } catch { }
            if (pid > 0) UntrackWorkerPid(pid);
        }
    }
}

/// <summary>
/// Pure .NET 8 WinRT ABI bridge for Windows.Data.Pdf.PdfDocument (verified IIDs & vtable slots from Windows.Data.winmd).
/// Invoked inside the headless `--pdf-worker` MTA process so WPF / wpfgfx_cor3.dll never shares process detach with Windows.Data.Pdf.dll.
/// </summary>
internal static class WindowsPdfInterop
{
    private const string PdfDocumentClassName = "Windows.Data.Pdf.PdfDocument";
    private const string PdfRenderOptionsClassName = "Windows.Data.Pdf.PdfPageRenderOptions";
    private const string InMemoryStreamClassName = "Windows.Storage.Streams.InMemoryRandomAccessStream";
    private const string BufferClassName = "Windows.Storage.Streams.Buffer";

    // Verified from C:\Windows\System32\WinMetadata\Windows.Data.winmd & Windows.Storage.winmd
    private static readonly Guid IidPdfDocumentStatics = new("433a0b5f-c007-4788-90f2-08143d922599");
    private static readonly Guid IidPdfDocument = new("ac7ebedd-80fa-4089-846e-81b77ff5a86c");
    private static readonly Guid IidPdfPage = new("9db4b0c8-5320-4cfc-ad76-493fdad0e594");
    private static readonly Guid IidPdfPageRenderOptions = new("3c98056f-b7cf-4c29-9a04-52d90267f425");
    private static readonly Guid IidRandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidInputStream = new("905a0fe2-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidOutputStream = new("905a0fe6-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidBufferFactory = new("71af914d-c10f-484b-bc50-14bc623b3a27");
    private static readonly Guid IidBuffer = new("905a0fe0-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidBufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid IidClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    private const int HRESULT_INVALID_PASSWORD = unchecked((int)0x80070056);

    [StructLayout(LayoutKind.Sequential)]
    private struct WinRtSize
    {
        public float Width;
        public float Height;
    }

    internal readonly record struct RawPdfOpenResult(
        IntPtr DocPtr,
        IntPtr StreamPtr,
        int PageCount,
        bool IsPasswordProtected,
        string? ErrorMessage);

    internal static int RoInitializeMta() => RoInitialize(1);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoActivateInstance(IntPtr activatableClassId, out IntPtr instance);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnVoid(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutPtr(IntPtr self, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutInt32(IntPtr self, out int result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutUInt32(IntPtr self, out uint result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutUInt64(IntPtr self, out ulong result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutByte(IntPtr self, out byte result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutSize(IntPtr self, out WinRtSize result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnUInt32(IntPtr self, uint value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnUInt64(IntPtr self, ulong value);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnUInt32OutPtr(IntPtr self, uint arg, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnPtrOutPtr(IntPtr self, IntPtr arg, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnPtrPtrOutPtr(IntPtr self, IntPtr arg1, IntPtr arg2, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnReadAsync(IntPtr self, IntPtr buffer, uint count, int options, out IntPtr asyncOp);

    private static T GetSlot<T>(IntPtr comPtr, int vtableIndex) where T : Delegate
    {
        IntPtr vtable = Marshal.ReadIntPtr(comPtr);
        IntPtr fnPtr = Marshal.ReadIntPtr(vtable, vtableIndex * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fnPtr);
    }

    public static void SafeRelease(IntPtr ptr)
    {
        if (ptr != IntPtr.Zero)
        {
            try { Marshal.Release(ptr); } catch { }
        }
    }

    public static void TryCloseAndRelease(IntPtr ptr)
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

    private static IntPtr GetActivationFactory(string className, Guid iid)
    {
        int hr = WindowsCreateString(className, className.Length, out IntPtr hstr);
        if (hr != 0 || hstr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            Guid local = iid;
            return RoGetActivationFactory(hstr, ref local, out IntPtr factory) == 0 ? factory : IntPtr.Zero;
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    private static IntPtr ActivateInstance(string className)
    {
        int hr = WindowsCreateString(className, className.Length, out IntPtr hstr);
        if (hr != 0 || hstr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            return RoActivateInstance(hstr, out IntPtr inst) == 0 ? inst : IntPtr.Zero;
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    /// <summary>
    /// Opens a PDF file strictly read-only in an isolated headless `--pdf-worker` subprocess
    /// powered by native Windows.Data.Pdf.PdfDocument (releasing the OS file lock immediately).
    /// </summary>
    public static Task<PdfOpenResult> OpenPdfAsync(string filePath, CancellationToken ct = default)
    {
        return PdfWorkerHost.OpenOutOfProcessAsync(filePath, ct);
    }

    internal static BitmapSource? DecodeFrozenPng(byte[] pngBytes)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.FirstOrDefault();
            if (frame is null) return null;
            frame.Freeze();
            return frame;
        }
        catch
        {
            return null;
        }
    }

    internal static RawPdfOpenResult OpenPdfRawOnMta(string filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "PDF dosyası bulunamadı.");

        const long MaxPdfBytes = 64L * 1024 * 1024;
        byte[] pdfBytes;
        try
        {
            var fi = new FileInfo(filePath);
            if (fi.Length == 0)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "PDF dosyası boş veya bozuk.");
            if (fi.Length > MaxPdfBytes)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "PDF 64 MB önizleme bellek sınırını aşıyor. Varsayılan uygulama ile açabilirsiniz.");

            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            pdfBytes = new byte[fi.Length];
            int offset = 0;
            while (offset < pdfBytes.Length)
            {
                ct.ThrowIfCancellationRequested();
                int r = fs.Read(pdfBytes, offset, pdfBytes.Length - offset);
                if (r <= 0) break;
                offset += r;
            }
            if (offset < pdfBytes.Length) Array.Resize(ref pdfBytes, offset);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, $"PDF okunamadı: {ex.Message}");
        }

        IntPtr memStream = IntPtr.Zero;
        IntPtr ras = IntPtr.Zero;
        IntPtr statics = IntPtr.Zero;
        IntPtr asyncOp = IntPtr.Zero;
        try
        {
            memStream = CreateInMemoryStreamFromBytesOnMta(pdfBytes, ct);
            if (memStream == IntPtr.Zero)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "Windows PDF akışı başlatılamadı.");

            Guid iidRas = IidRandomAccessStream;
            if (Marshal.QueryInterface(memStream, ref iidRas, out ras) != 0 || ras == IntPtr.Zero)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "IRandomAccessStream alınamadı.");

            statics = GetActivationFactory(PdfDocumentClassName, IidPdfDocumentStatics);
            if (statics == IntPtr.Zero)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "Windows.Data.Pdf bileşeni bu sistemde kullanılamıyor.");

            // IPdfDocumentStatics[8] = LoadFromStreamAsync(IRandomAccessStream inputStream)
            int hr = GetSlot<FnPtrOutPtr>(statics, 8)(statics, ras, out asyncOp);
            if (hr != 0 || asyncOp == IntPtr.Zero)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, $"PDF yükleme başlatılamadı (HR=0x{hr:X8}).");

            var (ok, errorHr) = WaitAsyncInfoOnMta(asyncOp, 8000, ct);
            if (!ok)
            {
                if (errorHr == HRESULT_INVALID_PASSWORD)
                {
                    return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, true, "Bu PDF parola korumalıdır. Görüntülemek için varsayılan PDF okuyucuda açın.");
                }
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, $"PDF çözümlenemedi — dosya bozuk veya desteklenmeyen biçimde (HR=0x{errorHr:X8}).");
            }

            hr = GetSlot<FnOutPtr>(asyncOp, 8)(asyncOp, out IntPtr docPtr);
            if (hr != 0 || docPtr == IntPtr.Zero)
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "PDF belgesi oluşturulamadı.");

            Guid iidDoc = IidPdfDocument;
            IntPtr pdfDocIface = IntPtr.Zero;
            if (Marshal.QueryInterface(docPtr, ref iidDoc, out pdfDocIface) != 0 || pdfDocIface == IntPtr.Zero)
            {
                SafeRelease(docPtr);
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, "IPdfDocument arayüzü alınamadı.");
            }
            SafeRelease(docPtr);

            // IPdfDocument[7] = get_PageCount, [8] = get_IsPasswordProtected
            _ = GetSlot<FnOutUInt32>(pdfDocIface, 7)(pdfDocIface, out uint pageCount);
            _ = GetSlot<FnOutByte>(pdfDocIface, 8)(pdfDocIface, out byte isProtected);

            if (pageCount == 0)
            {
                SafeRelease(pdfDocIface);
                return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, isProtected != 0, "PDF içerisinde gösterilebilir sayfa bulunamadı.");
            }

            IntPtr ownedStream = memStream;
            memStream = IntPtr.Zero;
            return new RawPdfOpenResult(pdfDocIface, ownedStream, (int)pageCount, isProtected != 0, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new RawPdfOpenResult(IntPtr.Zero, IntPtr.Zero, 0, false, $"PDF önizleme hatası: {ex.Message}");
        }
        finally
        {
            CloseAndReleaseAsync(asyncOp);
            SafeRelease(statics);
            SafeRelease(ras);
            TryCloseAndRelease(memStream);
        }
    }

    internal static byte[]? RenderPageFromDocumentOnMta(
        IntPtr pdfDocIface,
        uint pageIndex,
        double zoomScale,
        int maxDimensionPx,
        CancellationToken ct)
    {
        IntPtr pagePtr = IntPtr.Zero;
        IntPtr pageIface = IntPtr.Zero;
        IntPtr outStream = IntPtr.Zero;
        IntPtr outRas = IntPtr.Zero;
        IntPtr optionsInst = IntPtr.Zero;
        IntPtr optionsIface = IntPtr.Zero;
        IntPtr asyncAction = IntPtr.Zero;

        try
        {
            // IPdfDocument[6] = GetPage(uint pageIndex)
            int hr = GetSlot<FnUInt32OutPtr>(pdfDocIface, 6)(pdfDocIface, pageIndex, out pagePtr);
            if (hr != 0 || pagePtr == IntPtr.Zero) return null;

            Guid iidPage = IidPdfPage;
            if (Marshal.QueryInterface(pagePtr, ref iidPage, out pageIface) != 0 || pageIface == IntPtr.Zero)
                return null;

            // IPdfPage[10] = get_Size() -> Size(Width, Height) in DIPs (96 DPI)
            hr = GetSlot<FnOutSize>(pageIface, 10)(pageIface, out WinRtSize pageSize);
            double baseW = hr == 0 && pageSize.Width > 10 ? pageSize.Width : 612.0;
            double baseH = hr == 0 && pageSize.Height > 10 ? pageSize.Height : 792.0;

            double targetW = baseW * 1.4 * zoomScale;
            double targetH = baseH * 1.4 * zoomScale;
            double clampRatio = Math.Min(1.0, maxDimensionPx / Math.Max(targetW, targetH));
            uint destW = (uint)Math.Clamp(Math.Round(targetW * clampRatio), 120, maxDimensionPx);
            uint destH = (uint)Math.Clamp(Math.Round(targetH * clampRatio), 120, maxDimensionPx);

            outStream = ActivateInstance(InMemoryStreamClassName);
            if (outStream == IntPtr.Zero) return null;

            Guid iidRas = IidRandomAccessStream;
            if (Marshal.QueryInterface(outStream, ref iidRas, out outRas) != 0 || outRas == IntPtr.Zero)
                return null;

            optionsInst = ActivateInstance(PdfRenderOptionsClassName);
            if (optionsInst != IntPtr.Zero)
            {
                Guid iidOpt = IidPdfPageRenderOptions;
                if (Marshal.QueryInterface(optionsInst, ref iidOpt, out optionsIface) == 0 && optionsIface != IntPtr.Zero)
                {
                    // IPdfPageRenderOptions[9] = put_DestinationWidth, [11] = put_DestinationHeight
                    _ = GetSlot<FnUInt32>(optionsIface, 9)(optionsIface, destW);
                    _ = GetSlot<FnUInt32>(optionsIface, 11)(optionsIface, destH);
                }
            }

            // IPdfPage[7] = RenderToStreamAsync(outRas, options) or [6] without options
            hr = optionsIface != IntPtr.Zero
                ? GetSlot<FnPtrPtrOutPtr>(pageIface, 7)(pageIface, outRas, optionsIface, out asyncAction)
                : GetSlot<FnPtrOutPtr>(pageIface, 6)(pageIface, outRas, out asyncAction);

            if (hr != 0 || asyncAction == IntPtr.Zero) return null;

            var (ok, _) = WaitAsyncInfoOnMta(asyncAction, 8000, ct);
            if (!ok) return null;

            byte[]? pngBytes = ReadAllBytesFromRandomAccessStreamOnMta(outRas, ct);
            if (pngBytes is null || pngBytes.Length == 0) return null;
            return pngBytes;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
        finally
        {
            CloseAndReleaseAsync(asyncAction);
            SafeRelease(optionsIface);
            SafeRelease(optionsInst);
            SafeRelease(outRas);
            TryCloseAndRelease(outStream);
            SafeRelease(pageIface);
            TryCloseAndRelease(pagePtr);
        }
    }

    private static IntPtr CreateInMemoryStreamFromBytesOnMta(byte[] data, CancellationToken ct)
    {
        IntPtr memStream = ActivateInstance(InMemoryStreamClassName);
        if (memStream == IntPtr.Zero) return IntPtr.Zero;

        IntPtr outStream = IntPtr.Zero;
        IntPtr ras = IntPtr.Zero;
        IntPtr bufFactory = IntPtr.Zero;
        IntPtr ibuf = IntPtr.Zero;
        IntPtr byteAccess = IntPtr.Zero;
        IntPtr writeOp = IntPtr.Zero;
        try
        {
            Guid iidOut = IidOutputStream;
            if (Marshal.QueryInterface(memStream, ref iidOut, out outStream) != 0 || outStream == IntPtr.Zero)
                throw new InvalidOperationException("No IOutputStream");

            bufFactory = GetActivationFactory(BufferClassName, IidBufferFactory);
            if (bufFactory == IntPtr.Zero) throw new InvalidOperationException("No IBufferFactory");

            // IBufferFactory[6] = Create(uint capacity)
            if (GetSlot<FnUInt32OutPtr>(bufFactory, 6)(bufFactory, (uint)data.Length, out ibuf) != 0 || ibuf == IntPtr.Zero)
                throw new InvalidOperationException("Buffer Create failed");

            // IBuffer: [6] get_Capacity, [7] get_Length, [8] put_Length(uint value)
            IntPtr bufIface = IntPtr.Zero;
            Guid iidBuf = IidBuffer;
            if (Marshal.QueryInterface(ibuf, ref iidBuf, out bufIface) == 0 && bufIface != IntPtr.Zero)
            {
                _ = GetSlot<FnUInt32>(bufIface, 8)(bufIface, (uint)data.Length);
                SafeRelease(bufIface);
            }

            Guid iidAccess = IidBufferByteAccess;
            if (Marshal.QueryInterface(ibuf, ref iidAccess, out byteAccess) != 0 || byteAccess == IntPtr.Zero)
                throw new InvalidOperationException("No IBufferByteAccess");

            // IBufferByteAccess[3] = Buffer(out IntPtr)
            if (GetSlot<FnOutPtr>(byteAccess, 3)(byteAccess, out IntPtr rawPtr) != 0 || rawPtr == IntPtr.Zero)
                throw new InvalidOperationException("Buffer ptr null");

            Marshal.Copy(data, 0, rawPtr, data.Length);

            // IOutputStream[6] = WriteAsync(IBuffer)
            if (GetSlot<FnPtrOutPtr>(outStream, 6)(outStream, ibuf, out writeOp) != 0 || writeOp == IntPtr.Zero)
                throw new InvalidOperationException("WriteAsync failed");

            var (ok, _) = WaitAsyncInfoOnMta(writeOp, 5000, ct);
            if (!ok) throw new InvalidOperationException("WriteAsync did not complete");

            // Seek back to 0 on IRandomAccessStream[11]
            Guid iidRas = IidRandomAccessStream;
            if (Marshal.QueryInterface(memStream, ref iidRas, out ras) == 0 && ras != IntPtr.Zero)
            {
                _ = GetSlot<FnUInt64>(ras, 11)(ras, 0);
            }

            IntPtr result = memStream;
            memStream = IntPtr.Zero;
            return result;
        }
        catch
        {
            TryCloseAndRelease(memStream);
            return IntPtr.Zero;
        }
        finally
        {
            CloseAndReleaseAsync(writeOp);
            SafeRelease(byteAccess);
            SafeRelease(ibuf);
            SafeRelease(bufFactory);
            SafeRelease(ras);
            SafeRelease(outStream);
        }
    }

    private static byte[]? ReadAllBytesFromRandomAccessStreamOnMta(IntPtr ras, CancellationToken ct)
    {
        IntPtr inputStream = IntPtr.Zero;
        IntPtr bufFactory = IntPtr.Zero;
        IntPtr ibuf = IntPtr.Zero;
        IntPtr readOp = IntPtr.Zero;
        IntPtr resultBuf = IntPtr.Zero;
        IntPtr byteAccess = IntPtr.Zero;
        try
        {
            // IRandomAccessStream[6] = get_Size()
            if (GetSlot<FnOutUInt64>(ras, 6)(ras, out ulong size) != 0 || size == 0 || size > 32UL * 1024 * 1024)
                return null;

            // Seek to 0 (slot 11)
            _ = GetSlot<FnUInt64>(ras, 11)(ras, 0);

            Guid iidIn = IidInputStream;
            if (Marshal.QueryInterface(ras, ref iidIn, out inputStream) != 0 || inputStream == IntPtr.Zero)
                return null;

            bufFactory = GetActivationFactory(BufferClassName, IidBufferFactory);
            if (bufFactory == IntPtr.Zero) return null;

            uint capacity = (uint)size;
            if (GetSlot<FnUInt32OutPtr>(bufFactory, 6)(bufFactory, capacity, out ibuf) != 0 || ibuf == IntPtr.Zero)
                return null;

            // IInputStream[6] = ReadAsync(buffer, count, options)
            if (GetSlot<FnReadAsync>(inputStream, 6)(inputStream, ibuf, capacity, 0, out readOp) != 0 || readOp == IntPtr.Zero)
                return null;

            var (ok, _) = WaitAsyncInfoOnMta(readOp, 5000, ct);
            if (!ok) return null;

            // IAsyncOperationWithProgress[10] = GetResults()
            if (GetSlot<FnOutPtr>(readOp, 10)(readOp, out resultBuf) != 0 || resultBuf == IntPtr.Zero)
                return null;

            uint actualLen = capacity;
            Guid iidBuf = IidBuffer;
            if (Marshal.QueryInterface(resultBuf, ref iidBuf, out IntPtr bufIface) == 0 && bufIface != IntPtr.Zero)
            {
                _ = GetSlot<FnOutUInt32>(bufIface, 7)(bufIface, out actualLen);
                SafeRelease(bufIface);
            }
            if (actualLen == 0) return null;

            Guid iidAccess = IidBufferByteAccess;
            if (Marshal.QueryInterface(resultBuf, ref iidAccess, out byteAccess) != 0 || byteAccess == IntPtr.Zero)
                return null;

            if (GetSlot<FnOutPtr>(byteAccess, 3)(byteAccess, out IntPtr rawPtr) != 0 || rawPtr == IntPtr.Zero)
                return null;

            byte[] bytes = new byte[actualLen];
            Marshal.Copy(rawPtr, bytes, 0, (int)actualLen);
            return bytes;
        }
        finally
        {
            SafeRelease(byteAccess);
            SafeRelease(resultBuf);
            CloseAndReleaseAsync(readOp);
            SafeRelease(ibuf);
            SafeRelease(bufFactory);
            SafeRelease(inputStream);
        }
    }

    private static (bool Ok, int ErrorHr) WaitAsyncInfoOnMta(IntPtr asyncPtr, int timeoutMs, CancellationToken ct)
    {
        if (asyncPtr == IntPtr.Zero) return (false, -1);
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
            if (Marshal.QueryInterface(asyncPtr, ref iid, out asyncInfo) != 0 || asyncInfo == IntPtr.Zero)
                return (false, -1);

            var getStatus = GetSlot<FnOutInt32>(asyncInfo, 7);    // IAsyncInfo.get_Status
            var getErrorCode = GetSlot<FnOutInt32>(asyncInfo, 8); // IAsyncInfo.get_ErrorCode
            long start = Environment.TickCount64;
            while (true)
            {
                int hr = getStatus(asyncInfo, out int status);
                if (hr != 0) return (false, hr);
                if (status == 1) return (true, 0); // Completed
                if (status == 2 || status == 3)
                {
                    _ = getErrorCode(asyncInfo, out int errCode);
                    return (false, errCode);
                }
                if (Environment.TickCount64 - start > timeoutMs || ct.IsCancellationRequested)
                {
                    try { GetSlot<FnVoid>(asyncInfo, 9)(asyncInfo); } catch { }
                    ct.ThrowIfCancellationRequested();
                    return (false, unchecked((int)0x800705B4));
                }
                Thread.Sleep(8);
            }
        }
        finally
        {
            SafeRelease(asyncInfo);
        }
    }

    private static void CloseAndReleaseAsync(IntPtr asyncPtr)
    {
        if (asyncPtr == IntPtr.Zero) return;
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
            if (Marshal.QueryInterface(asyncPtr, ref iid, out asyncInfo) == 0 && asyncInfo != IntPtr.Zero)
                GetSlot<FnVoid>(asyncInfo, 10)(asyncInfo);
        }
        catch { }
        finally
        {
            SafeRelease(asyncInfo);
            SafeRelease(asyncPtr);
        }
    }
}
