using System.Runtime.InteropServices;

namespace IK4RUS.Desktop.Core.Media;

/// <summary>
/// Pure .NET 8 safe WinRT ABI bridge for Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.
/// Uses documented Windows combase.dll activation & exact Windows.Media.winmd vtable slots with deterministic
/// COM reference release (zero external NuGet dependencies, zero API keys, zero browser extensions).
/// </summary>
internal static class WinRtGsmtcInterop
{
    private const string SessionManagerClassName = "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager";
    private const string BufferClassName = "Windows.Storage.Streams.Buffer";

    private static readonly Guid IidSessionManagerStatics = new("2050c4ee-11a0-57de-aed7-c97c70338245");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid IidBufferFactory = new("71af914d-c10f-484b-bc50-14bc623b3a27");
    private static readonly Guid IidBufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidRandomAccessStream = new("905a0fe1-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid IidClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    // --- combase.dll WinRT Runtime APIs ---
    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoInitialize(int initType);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("combase.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll", ExactSpelling = true)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    // --- COM Vtable Delegates ---
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutPtr(IntPtr self, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutInt32(IntPtr self, out int result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutUInt32(IntPtr self, out uint result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutUInt64(IntPtr self, out ulong result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutInt64(IntPtr self, out long result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnOutByte(IntPtr self, out byte result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnVoid(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnUInt32OutPtr(IntPtr self, uint arg, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnUInt64OutPtr(IntPtr self, ulong arg, out IntPtr result);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int FnInt64OutPtr(IntPtr self, long arg, out IntPtr result);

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

    private static void TryCloseAndRelease(IntPtr ptr)
    {
        if (ptr == IntPtr.Zero) return;
        IntPtr closable = IntPtr.Zero;
        try
        {
            Guid iid = IidClosable;
            if (Marshal.QueryInterface(ptr, ref iid, out closable) == 0 && closable != IntPtr.Zero)
            {
                GetSlot<FnVoid>(closable, 6)(closable); // IClosable.Close
            }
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
            if (buf == IntPtr.Zero || len == 0) return string.Empty;
            return Marshal.PtrToStringUni(buf, (int)len) ?? string.Empty;
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    private static IntPtr GetActivationFactory(string className, Guid iid)
    {
        // Ensure MTA WinRT apartment on current worker thread (ignore RPC_E_CHANGED_MODE if already STA/MTA)
        _ = RoInitialize(1);

        int hr = WindowsCreateString(className, className.Length, out IntPtr hstr);
        if (hr != 0 || hstr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            Guid localIid = iid;
            hr = RoGetActivationFactory(hstr, ref localIid, out IntPtr factory);
            return hr == 0 ? factory : IntPtr.Zero;
        }
        finally
        {
            WindowsDeleteString(hstr);
        }
    }

    private static async Task<bool> WaitAsyncInfoAsync(IntPtr asyncPtr, int timeoutMs, CancellationToken ct)
    {
        if (asyncPtr == IntPtr.Zero) return false;
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
            if (Marshal.QueryInterface(asyncPtr, ref iid, out asyncInfo) != 0 || asyncInfo == IntPtr.Zero)
                return false;

            var getStatus = GetSlot<FnOutInt32>(asyncInfo, 7); // IAsyncInfo.get_Status
            var start = Environment.TickCount64;
            while (true)
            {
                int hr = getStatus(asyncInfo, out int status);
                if (hr != 0) return false;
                if (status == 1) return true;  // AsyncStatus.Completed (leave open so caller can invoke GetResults!)
                if (status == 2 || status == 3) return false; // Canceled / Error
                if (Environment.TickCount64 - start > timeoutMs || ct.IsCancellationRequested)
                {
                    try { GetSlot<FnVoid>(asyncInfo, 9)(asyncInfo); } catch { } // Cancel
                    return false;
                }
                await Task.Delay(12, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(asyncInfo);
        }
    }

    private static void CloseAsyncInfo(IntPtr asyncPtr)
    {
        if (asyncPtr == IntPtr.Zero) return;
        IntPtr asyncInfo = IntPtr.Zero;
        try
        {
            Guid iid = IidAsyncInfo;
            if (Marshal.QueryInterface(asyncPtr, ref iid, out asyncInfo) == 0 && asyncInfo != IntPtr.Zero)
            {
                GetSlot<FnVoid>(asyncInfo, 10)(asyncInfo); // IAsyncInfo.Close AFTER GetResults
            }
        }
        catch { }
        finally
        {
            SafeRelease(asyncInfo);
        }
    }

    private static async Task<IntPtr> AwaitAsyncOperationPtrAsync(IntPtr asyncOpPtr, int timeoutMs = 2500, CancellationToken ct = default)
    {
        if (asyncOpPtr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            if (!await WaitAsyncInfoAsync(asyncOpPtr, timeoutMs, ct).ConfigureAwait(false))
                return IntPtr.Zero;

            int hr = GetSlot<FnOutPtr>(asyncOpPtr, 8)(asyncOpPtr, out IntPtr result); // IAsyncOperation<T>.GetResults
            return hr == 0 ? result : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            CloseAsyncInfo(asyncOpPtr);
            SafeRelease(asyncOpPtr);
        }
    }

    private static async Task<bool> AwaitAsyncOperationBoolAsync(IntPtr asyncOpPtr, int timeoutMs = 2000, CancellationToken ct = default)
    {
        if (asyncOpPtr == IntPtr.Zero) return false;
        try
        {
            if (!await WaitAsyncInfoAsync(asyncOpPtr, timeoutMs, ct).ConfigureAwait(false))
                return false;

            int hr = GetSlot<FnOutByte>(asyncOpPtr, 8)(asyncOpPtr, out byte result); // IAsyncOperation<bool>.GetResults
            return hr == 0 && result != 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            CloseAsyncInfo(asyncOpPtr);
            SafeRelease(asyncOpPtr);
        }
    }

    private static async Task<IntPtr> AwaitAsyncOpWithProgressPtrAsync(IntPtr asyncOpPtr, int timeoutMs = 2500, CancellationToken ct = default)
    {
        if (asyncOpPtr == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            if (!await WaitAsyncInfoAsync(asyncOpPtr, timeoutMs, ct).ConfigureAwait(false))
                return IntPtr.Zero;

            // IAsyncOperationWithProgress<T,P>: [6] put_Progress, [7] get_Progress, [8] put_Completed, [9] get_Completed, [10] GetResults
            int hr = GetSlot<FnOutPtr>(asyncOpPtr, 10)(asyncOpPtr, out IntPtr result);
            return hr == 0 ? result : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            CloseAsyncInfo(asyncOpPtr);
            SafeRelease(asyncOpPtr);
        }
    }

    /// <summary>
    /// Requests the live Windows GlobalSystemMediaTransportControlsSessionManager.
    /// Caller MUST release returned pointer via SafeRelease.
    /// </summary>
    public static async Task<IntPtr> RequestSessionManagerAsync(CancellationToken ct = default)
    {
        IntPtr factory = GetActivationFactory(SessionManagerClassName, IidSessionManagerStatics);
        if (factory == IntPtr.Zero) return IntPtr.Zero;
        try
        {
            // [6] RequestAsync()
            int hr = GetSlot<FnOutPtr>(factory, 6)(factory, out IntPtr asyncOp);
            if (hr != 0 || asyncOp == IntPtr.Zero) return IntPtr.Zero;
            return await AwaitAsyncOperationPtrAsync(asyncOp, 3000, ct).ConfigureAwait(false);
        }
        catch
        {
            return IntPtr.Zero;
        }
        finally
        {
            SafeRelease(factory);
        }
    }

    public sealed record RawSessionData(
        int Index,
        string SessionKey,
        string RawAppId,
        string Title,
        string Artist,
        string AlbumTitle,
        MediaPlaybackState PlaybackState,
        TimeSpan Position,
        TimeSpan Duration,
        DateTime LastUpdatedUtc,
        bool CanPlay,
        bool CanPause,
        bool CanTogglePlayPause,
        bool CanNext,
        bool CanPrevious,
        bool CanSeek,
        bool IsCurrentSystemSession,
        IntPtr ThumbnailRefPtr); // Caller takes ownership & must SafeRelease!

    /// <summary>
    /// Reads all active Windows GSMTC sessions in a strictly read-only manner.
    /// Never modifies playback state or user media sessions.
    /// </summary>
    public static async Task<List<RawSessionData>> ReadAllSessionsAsync(IntPtr managerPtr, CancellationToken ct = default)
    {
        var results = new List<RawSessionData>();
        if (managerPtr == IntPtr.Zero) return results;

        IntPtr currentSessionPtr = IntPtr.Zero;
        string currentSessionAppId = string.Empty;
        IntPtr vectorViewPtr = IntPtr.Zero;

        try
        {
            // [6] GetCurrentSession()
            if (GetSlot<FnOutPtr>(managerPtr, 6)(managerPtr, out currentSessionPtr) == 0 && currentSessionPtr != IntPtr.Zero)
            {
                currentSessionAppId = GetSessionAppId(currentSessionPtr);
            }

            // [7] GetSessions() -> IVectorView<GlobalSystemMediaTransportControlsSession>
            if (GetSlot<FnOutPtr>(managerPtr, 7)(managerPtr, out vectorViewPtr) != 0 || vectorViewPtr == IntPtr.Zero)
                return results;

            // IVectorView<T>: [6] GetAt(uint), [7] get_Size()
            if (GetSlot<FnOutUInt32>(vectorViewPtr, 7)(vectorViewPtr, out uint count) != 0 || count == 0)
                return results;

            var seenPerApp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (uint i = 0; i < count && i < 16; i++)
            {
                if (ct.IsCancellationRequested) break;
                IntPtr sessionPtr = IntPtr.Zero;
                try
                {
                    if (GetSlot<FnUInt32OutPtr>(vectorViewPtr, 6)(vectorViewPtr, i, out sessionPtr) != 0 || sessionPtr == IntPtr.Zero)
                        continue;

                    string appId = GetSessionAppId(sessionPtr);
                    seenPerApp.TryGetValue(appId, out int dup);
                    seenPerApp[appId] = dup + 1;
                    string sessionKey = dup == 0 ? appId : $"{appId}#{dup}";

                    bool isCurrent = !string.IsNullOrEmpty(currentSessionAppId) &&
                                     string.Equals(appId, currentSessionAppId, StringComparison.OrdinalIgnoreCase) &&
                                     dup == 0;

                    var playback = ReadPlaybackInfo(sessionPtr);
                    var timeline = ReadTimeline(sessionPtr);
                    var media = await ReadMediaPropertiesAsync(sessionPtr, ct).ConfigureAwait(false);

                    results.Add(new RawSessionData(
                        Index: (int)i,
                        SessionKey: sessionKey,
                        RawAppId: appId,
                        Title: media.Title,
                        Artist: media.Artist,
                        AlbumTitle: media.AlbumTitle,
                        PlaybackState: playback.State,
                        Position: timeline.Position,
                        Duration: timeline.Duration,
                        LastUpdatedUtc: timeline.LastUpdatedUtc,
                        CanPlay: playback.CanPlay,
                        CanPause: playback.CanPause,
                        CanTogglePlayPause: playback.CanTogglePlayPause,
                        CanNext: playback.CanNext,
                        CanPrevious: playback.CanPrevious,
                        CanSeek: playback.CanSeek,
                        IsCurrentSystemSession: isCurrent,
                        ThumbnailRefPtr: media.ThumbnailRefPtr));
                }
                finally
                {
                    SafeRelease(sessionPtr);
                }
            }
        }
        catch
        {
            // Return whatever sessions succeeded cleanly
        }
        finally
        {
            SafeRelease(vectorViewPtr);
            SafeRelease(currentSessionPtr);
        }

        return results;
    }

    public static async Task<byte[]?> ReadThumbnailBytesAsync(IntPtr thumbnailRefPtr, CancellationToken ct = default)
    {
        if (thumbnailRefPtr == IntPtr.Zero) return null;

        IntPtr streamWithContentType = IntPtr.Zero;
        IntPtr randomStream = IntPtr.Zero;
        IntPtr inputStream = IntPtr.Zero;
        IntPtr bufferFactory = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;
        IntPtr resultBuffer = IntPtr.Zero;
        IntPtr byteAccess = IntPtr.Zero;

        try
        {
            // IRandomAccessStreamReference [6] OpenReadAsync()
            if (GetSlot<FnOutPtr>(thumbnailRefPtr, 6)(thumbnailRefPtr, out IntPtr openAsync) != 0 || openAsync == IntPtr.Zero)
                return null;

            streamWithContentType = await AwaitAsyncOperationPtrAsync(openAsync, 2500, ct).ConfigureAwait(false);
            if (streamWithContentType == IntPtr.Zero) return null;

            Guid rasIid = IidRandomAccessStream;
            if (Marshal.QueryInterface(streamWithContentType, ref rasIid, out randomStream) != 0 || randomStream == IntPtr.Zero)
                return null;

            // IRandomAccessStream [6] get_Size(), [8] GetInputStreamAt(0)
            if (GetSlot<FnOutUInt64>(randomStream, 6)(randomStream, out ulong size) != 0 || size == 0)
                return null;

            // Safety cap: album art thumbnails should never exceed 6 MiB
            uint readCap = (uint)Math.Min(size, 6UL * 1024 * 1024);

            if (GetSlot<FnUInt64OutPtr>(randomStream, 8)(randomStream, 0, out inputStream) != 0 || inputStream == IntPtr.Zero)
                return null;

            bufferFactory = GetActivationFactory(BufferClassName, IidBufferFactory);
            if (bufferFactory == IntPtr.Zero) return null;

            // IBufferFactory [6] Create(uint capacity)
            if (GetSlot<FnUInt32OutPtr>(bufferFactory, 6)(bufferFactory, readCap, out buffer) != 0 || buffer == IntPtr.Zero)
                return null;

            // IInputStream [6] ReadAsync(IBuffer, uint count, InputStreamOptions.None=0)
            if (GetSlot<FnReadAsync>(inputStream, 6)(inputStream, buffer, readCap, 0, out IntPtr readOp) != 0 || readOp == IntPtr.Zero)
                return null;

            resultBuffer = await AwaitAsyncOpWithProgressPtrAsync(readOp, 2500, ct).ConfigureAwait(false);
            if (resultBuffer == IntPtr.Zero) return null;

            // IBuffer [7] get_Length()
            if (GetSlot<FnOutUInt32>(resultBuffer, 7)(resultBuffer, out uint actualLen) != 0 || actualLen == 0)
                return null;

            Guid bbaIid = IidBufferByteAccess;
            if (Marshal.QueryInterface(resultBuffer, ref bbaIid, out byteAccess) != 0 || byteAccess == IntPtr.Zero)
                return null;

            // IBufferByteAccess (inherits IUnknown only) [3] Buffer(out IntPtr)
            if (GetSlot<FnOutPtr>(byteAccess, 3)(byteAccess, out IntPtr rawBytesPtr) != 0 || rawBytesPtr == IntPtr.Zero)
                return null;

            byte[] data = new byte[actualLen];
            Marshal.Copy(rawBytesPtr, data, 0, (int)actualLen);
            return data;
        }
        catch
        {
            return null;
        }
        finally
        {
            SafeRelease(byteAccess);
            SafeRelease(resultBuffer);
            SafeRelease(buffer);
            SafeRelease(bufferFactory);
            SafeRelease(inputStream);
            SafeRelease(randomStream);
            TryCloseAndRelease(streamWithContentType);
        }
    }

    public static async Task<bool> ExecuteSessionCommandAsync(IntPtr managerPtr, string sessionKey, MediaCommand command, TimeSpan? seekPosition = null, CancellationToken ct = default)
    {
        if (managerPtr == IntPtr.Zero || string.IsNullOrEmpty(sessionKey)) return false;

        IntPtr vectorViewPtr = IntPtr.Zero;
        try
        {
            if (GetSlot<FnOutPtr>(managerPtr, 7)(managerPtr, out vectorViewPtr) != 0 || vectorViewPtr == IntPtr.Zero)
                return false;

            if (GetSlot<FnOutUInt32>(vectorViewPtr, 7)(vectorViewPtr, out uint count) != 0 || count == 0)
                return false;

            var seenPerApp = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            for (uint i = 0; i < count && i < 16; i++)
            {
                IntPtr sessionPtr = IntPtr.Zero;
                try
                {
                    if (GetSlot<FnUInt32OutPtr>(vectorViewPtr, 6)(vectorViewPtr, i, out sessionPtr) != 0 || sessionPtr == IntPtr.Zero)
                        continue;

                    string appId = GetSessionAppId(sessionPtr);
                    seenPerApp.TryGetValue(appId, out int dup);
                    seenPerApp[appId] = dup + 1;
                    string key = dup == 0 ? appId : $"{appId}#{dup}";

                    if (!string.Equals(key, sessionKey, StringComparison.OrdinalIgnoreCase))
                        continue;

                    IntPtr asyncOp = IntPtr.Zero;
                    int hr = command switch
                    {
                        MediaCommand.Play => GetSlot<FnOutPtr>(sessionPtr, 10)(sessionPtr, out asyncOp),
                        MediaCommand.Pause => GetSlot<FnOutPtr>(sessionPtr, 11)(sessionPtr, out asyncOp),
                        MediaCommand.Next => GetSlot<FnOutPtr>(sessionPtr, 16)(sessionPtr, out asyncOp),
                        MediaCommand.Previous => GetSlot<FnOutPtr>(sessionPtr, 17)(sessionPtr, out asyncOp),
                        MediaCommand.TogglePlayPause => GetSlot<FnOutPtr>(sessionPtr, 20)(sessionPtr, out asyncOp),
                        MediaCommand.Seek when seekPosition.HasValue =>
                            GetSlot<FnInt64OutPtr>(sessionPtr, 24)(
                                sessionPtr,
                                ReadTimelineStartTicks(sessionPtr) + Math.Max(0L, seekPosition.Value.Ticks),
                                out asyncOp),
                        _ => -1
                    };

                    if (hr != 0 || asyncOp == IntPtr.Zero) return false;
                    return await AwaitAsyncOperationBoolAsync(asyncOp, 2000, ct).ConfigureAwait(false);
                }
                finally
                {
                    SafeRelease(sessionPtr);
                }
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            SafeRelease(vectorViewPtr);
        }

        return false;
    }

    private static string GetSessionAppId(IntPtr sessionPtr)
    {
        // [6] get_SourceAppUserModelId()
        int hr = GetSlot<FnOutPtr>(sessionPtr, 6)(sessionPtr, out IntPtr hstr);
        return hr == 0 ? ReadAndDeleteHString(hstr) : string.Empty;
    }

    private static (MediaPlaybackState State, bool CanPlay, bool CanPause, bool CanTogglePlayPause, bool CanNext, bool CanPrevious, bool CanSeek) ReadPlaybackInfo(IntPtr sessionPtr)
    {
        IntPtr infoPtr = IntPtr.Zero;
        IntPtr controlsPtr = IntPtr.Zero;
        try
        {
            // [9] GetPlaybackInfo()
            if (GetSlot<FnOutPtr>(sessionPtr, 9)(sessionPtr, out infoPtr) != 0 || infoPtr == IntPtr.Zero)
                return (MediaPlaybackState.Closed, false, false, false, false, false, false);

            // [7] get_PlaybackStatus()
            GetSlot<FnOutInt32>(infoPtr, 7)(infoPtr, out int rawStatus);
            var state = Enum.IsDefined(typeof(MediaPlaybackState), rawStatus)
                ? (MediaPlaybackState)rawStatus
                : MediaPlaybackState.Closed;

            // [6] get_Controls()
            bool canPlay = false, canPause = false, canToggle = false, canNext = false, canPrev = false, canSeek = false;
            if (GetSlot<FnOutPtr>(infoPtr, 6)(infoPtr, out controlsPtr) == 0 && controlsPtr != IntPtr.Zero)
            {
                if (GetSlot<FnOutByte>(controlsPtr, 6)(controlsPtr, out byte b) == 0) canPlay = b != 0;
                if (GetSlot<FnOutByte>(controlsPtr, 7)(controlsPtr, out b) == 0) canPause = b != 0;
                if (GetSlot<FnOutByte>(controlsPtr, 12)(controlsPtr, out b) == 0) canNext = b != 0;
                if (GetSlot<FnOutByte>(controlsPtr, 13)(controlsPtr, out b) == 0) canPrev = b != 0;
                if (GetSlot<FnOutByte>(controlsPtr, 16)(controlsPtr, out b) == 0) canToggle = b != 0;
                if (GetSlot<FnOutByte>(controlsPtr, 20)(controlsPtr, out b) == 0) canSeek = b != 0;
            }

            return (state, canPlay, canPause, canToggle, canNext, canPrev, canSeek);
        }
        catch
        {
            return (MediaPlaybackState.Closed, false, false, false, false, false, false);
        }
        finally
        {
            SafeRelease(controlsPtr);
            SafeRelease(infoPtr);
        }
    }

    private static long ReadTimelineStartTicks(IntPtr sessionPtr)
    {
        IntPtr tlPtr = IntPtr.Zero;
        try
        {
            if (GetSlot<FnOutPtr>(sessionPtr, 8)(sessionPtr, out tlPtr) != 0 || tlPtr == IntPtr.Zero)
                return 0L;
            GetSlot<FnOutInt64>(tlPtr, 6)(tlPtr, out long startTicks);
            return Math.Max(0L, startTicks);
        }
        catch { return 0L; }
        finally { SafeRelease(tlPtr); }
    }

    private static (TimeSpan Position, TimeSpan Duration, DateTime LastUpdatedUtc) ReadTimeline(IntPtr sessionPtr)
    {
        IntPtr tlPtr = IntPtr.Zero;
        try
        {
            // [8] GetTimelineProperties()
            if (GetSlot<FnOutPtr>(sessionPtr, 8)(sessionPtr, out tlPtr) != 0 || tlPtr == IntPtr.Zero)
                return (TimeSpan.Zero, TimeSpan.Zero, DateTime.MinValue);

            // [6] StartTime, [7] EndTime, [10] Position, [11] LastUpdatedTime (Windows FILETIME 100ns ticks since 1601)
            GetSlot<FnOutInt64>(tlPtr, 6)(tlPtr, out long startTicks);
            GetSlot<FnOutInt64>(tlPtr, 7)(tlPtr, out long endTicks);
            GetSlot<FnOutInt64>(tlPtr, 10)(tlPtr, out long posTicks);
            GetSlot<FnOutInt64>(tlPtr, 11)(tlPtr, out long updatedFileTime);

            long durationTicks = Math.Max(0L, endTicks - startTicks);
            long adjustedPosTicks = Math.Max(0L, posTicks - startTicks);

            DateTime updatedUtc = DateTime.UtcNow;
            if (updatedFileTime > 0)
            {
                try { updatedUtc = DateTime.FromFileTimeUtc(updatedFileTime); } catch { }
            }

            return (TimeSpan.FromTicks(adjustedPosTicks), TimeSpan.FromTicks(durationTicks), updatedUtc);
        }
        catch
        {
            return (TimeSpan.Zero, TimeSpan.Zero, DateTime.MinValue);
        }
        finally
        {
            SafeRelease(tlPtr);
        }
    }

    private static async Task<(string Title, string Artist, string AlbumTitle, IntPtr ThumbnailRefPtr)> ReadMediaPropertiesAsync(IntPtr sessionPtr, CancellationToken ct)
    {
        IntPtr propsPtr = IntPtr.Zero;
        try
        {
            // [7] TryGetMediaPropertiesAsync()
            if (GetSlot<FnOutPtr>(sessionPtr, 7)(sessionPtr, out IntPtr asyncOp) != 0 || asyncOp == IntPtr.Zero)
                return (string.Empty, string.Empty, string.Empty, IntPtr.Zero);

            propsPtr = await AwaitAsyncOperationPtrAsync(asyncOp, 2000, ct).ConfigureAwait(false);
            if (propsPtr == IntPtr.Zero)
                return (string.Empty, string.Empty, string.Empty, IntPtr.Zero);

            string title = GetSlot<FnOutPtr>(propsPtr, 6)(propsPtr, out IntPtr hTitle) == 0 ? ReadAndDeleteHString(hTitle) : string.Empty;
            string artist = GetSlot<FnOutPtr>(propsPtr, 9)(propsPtr, out IntPtr hArtist) == 0 ? ReadAndDeleteHString(hArtist) : string.Empty;
            string album = GetSlot<FnOutPtr>(propsPtr, 10)(propsPtr, out IntPtr hAlbum) == 0 ? ReadAndDeleteHString(hAlbum) : string.Empty;
            if (string.IsNullOrWhiteSpace(artist))
            {
                artist = GetSlot<FnOutPtr>(propsPtr, 8)(propsPtr, out IntPtr hAlbumArtist) == 0 ? ReadAndDeleteHString(hAlbumArtist) : string.Empty;
            }

            // [15] get_Thumbnail() -> IRandomAccessStreamReference (caller owns ref)
            GetSlot<FnOutPtr>(propsPtr, 15)(propsPtr, out IntPtr thumbRef);

            return (title.Trim(), artist.Trim(), album.Trim(), thumbRef);
        }
        catch
        {
            return (string.Empty, string.Empty, string.Empty, IntPtr.Zero);
        }
        finally
        {
            SafeRelease(propsPtr);
        }
    }
}

public enum MediaCommand
{
    Play,
    Pause,
    TogglePlayPause,
    Next,
    Previous,
    Seek
}
