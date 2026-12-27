using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

namespace IK4RUS.Desktop.Core.Services;

public enum ServiceLifecycleState
{
    Uninitialized,
    Running,
    Paused,
    Stopped,
    Faulted,
    Disposed
}

public sealed record ServiceHealthSnapshot(
    string ServiceId,
    ServiceLifecycleState State,
    int ActiveSubscribers,
    long FaultCount,
    string? LastError,
    DateTime? LastActivityUtc);

/// <summary>
/// Common lifecycle contract for all centralized IK4RUS V1.0 services.
/// Supports lazy initialization, subscription-driven auto-start/auto-stop, pause/resume
/// (e.g. Gaming profile or Screen-Off), fault accounting, and deterministic disposal.
/// </summary>
public interface IIk4rusService : IDisposable
{
    string ServiceId { get; }
    ServiceLifecycleState State { get; }
    int ActiveSubscriberCount { get; }
    long FaultCount { get; }
    string? LastError { get; }

    void Start();
    void Stop();
    void Pause();
    void Resume();
    ServiceHealthSnapshot GetHealthSnapshot();
}

/// <summary>
/// Idempotent disposal token returned by event-driven service subscriptions.
/// </summary>
public sealed class SubscriptionToken(Action onDispose) : IDisposable
{
    private Action? _onDispose = onDispose;

    public void Dispose()
    {
        var act = Interlocked.Exchange(ref _onDispose, null);
        act?.Invoke();
    }
}

/// <summary>
/// Per-module and per-widget fault isolation boundary.
/// Guarantees that an unhandled exception inside any single widget, subscriber, or
/// background module never brings down sibling subscribers or IK4RUS Desktop itself.
/// </summary>
public static class FaultIsolator
{
    public static event Action<string, Exception>? FaultCaptured;

    public static bool RunSafe(string moduleId, Action action, Action<string, Exception>? onFault = null)
    {
        try
        {
            action();
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex)
        {
            try { onFault?.Invoke(moduleId, ex); } catch { }
            try { FaultCaptured?.Invoke(moduleId, ex); } catch { }
            return false;
        }
    }

    public static T? RunSafe<T>(string moduleId, Func<T> func, T? fallback = default, Action<string, Exception>? onFault = null)
    {
        try
        {
            return func();
        }
        catch (OperationCanceledException)
        {
            return fallback;
        }
        catch (Exception ex)
        {
            try { onFault?.Invoke(moduleId, ex); } catch { }
            try { FaultCaptured?.Invoke(moduleId, ex); } catch { }
            return fallback;
        }
    }

    public static async Task<bool> RunSafeAsync(string moduleId, Func<Task> action, Action<string, Exception>? onFault = null)
    {
        try
        {
            await action().ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
        catch (Exception ex)
        {
            try { onFault?.Invoke(moduleId, ex); } catch { }
            try { FaultCaptured?.Invoke(moduleId, ex); } catch { }
            return false;
        }
    }

    /// <summary>
    /// Fans out an event payload to all registered subscribers independently so one throwing
    /// subscriber cannot block or crash the remaining subscribers.
    /// </summary>
    public static int DispatchToSubscribers<T>(
        IEnumerable<KeyValuePair<string, Action<T>>> subscribers,
        T payload,
        Action<string, Exception>? onSubscriberFault = null)
    {
        int failures = 0;
        foreach (var kv in subscribers)
        {
            if (!RunSafe(kv.Key, () => kv.Value(payload), onSubscriberFault))
                failures++;
        }
        return failures;
    }
}

/// <summary>
/// Thread-safe bounded LRU cache with optional per-entry TTL.
/// Used across centralized services (Weather, Photo Frame, Calendar, Icons) to enforce
/// hard memory limits and deterministic eviction.
/// </summary>
public sealed class BoundedLruCache<TKey, TValue> where TKey : notnull
{
    private readonly record struct Entry(TKey Key, TValue Value, DateTime ExpiresUtc);

    private readonly object _gate = new();
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<Entry>> _map;
    private readonly LinkedList<Entry> _lru = new();

    public BoundedLruCache(int capacity, IEqualityComparer<TKey>? comparer = null)
    {
        _capacity = Math.Max(1, capacity);
        _map = new Dictionary<TKey, LinkedListNode<Entry>>(_capacity, comparer);
    }

    public int Capacity => _capacity;

    public int Count
    {
        get { lock (_gate) return _map.Count; }
    }

    public bool TryGet(TKey key, out TValue value)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                if (node.Value.ExpiresUtc < DateTime.UtcNow)
                {
                    _map.Remove(key);
                    _lru.Remove(node);
                    value = default!;
                    return false;
                }
                _lru.Remove(node);
                _lru.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
            value = default!;
            return false;
        }
    }

    public void Set(TKey key, TValue value, TimeSpan? ttl = null)
    {
        DateTime expires = ttl.HasValue ? DateTime.UtcNow.Add(ttl.Value) : DateTime.MaxValue;
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var existing))
            {
                existing.Value = new Entry(key, value, expires);
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return;
            }

            var node = new LinkedListNode<Entry>(new Entry(key, value, expires));
            _lru.AddFirst(node);
            _map[key] = node;

            while (_map.Count > _capacity && _lru.Last is { } oldest)
            {
                _map.Remove(oldest.Value.Key);
                _lru.RemoveLast();
            }
        }
    }

    public bool Remove(TKey key)
    {
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var node))
            {
                _map.Remove(key);
                _lru.Remove(node);
                return true;
            }
            return false;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _map.Clear();
            _lru.Clear();
        }
    }
}

public sealed record AtomicLoadResult<T>(
    T? Value,
    bool LoadedFromPrimary,
    bool RecoveredFromBackup,
    string? QuarantinedCorruptPath,
    string? Error);

/// <summary>
/// Crash-safe atomic JSON file persistence with flush-to-disk, `.bak` backup retention,
/// corrupt-file quarantine, and automatic backup recovery.
/// </summary>
public static class AtomicJsonStore
{
    public const int DefaultMaxFileBytes = 8 * 1024 * 1024; // 8 MiB safety ceiling

    public static readonly JsonSerializerOptions DefaultOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static bool SaveAtomic<T>(string filePath, T value, JsonSerializerOptions? options = null)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        try
        {
            string fullPath = Path.GetFullPath(filePath);
            string? dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            string tempPath = fullPath + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
            string bakPath = fullPath + ".bak";
            string json = JsonSerializer.Serialize(value, options ?? DefaultOptions);

            // Write to unique temp file and flush OS file buffers to disk before atomic swap
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var sw = new StreamWriter(fs, System.Text.Encoding.UTF8))
            {
                sw.Write(json);
                sw.Flush();
                fs.Flush(flushToDisk: true);
            }

            // Preserve last known-good file as .bak before replacing primary
            if (File.Exists(fullPath))
            {
                try { File.Copy(fullPath, bakPath, overwrite: true); } catch { }
            }

            File.Move(tempPath, fullPath, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static AtomicLoadResult<T> LoadWithRecovery<T>(
        string filePath,
        JsonSerializerOptions? options = null,
        int maxBytes = DefaultMaxFileBytes) where T : class
    {
        var opts = options ?? DefaultOptions;
        string fullPath = Path.GetFullPath(filePath);
        string bakPath = fullPath + ".bak";

        // 1. Try primary file
        if (File.Exists(fullPath))
        {
            if (TryReadJson<T>(fullPath, opts, maxBytes, out var primaryVal, out string? primaryErr) && primaryVal is not null)
            {
                return new AtomicLoadResult<T>(primaryVal, LoadedFromPrimary: true, RecoveredFromBackup: false, null, null);
            }

            // Primary exists but is corrupt — quarantine it so user data is never silently lost
            string? quarantined = QuarantineCorruptFile(fullPath);

            // 2. Attempt automatic recovery from .bak
            if (File.Exists(bakPath) &&
                TryReadJson<T>(bakPath, opts, maxBytes, out var bakVal, out _) &&
                bakVal is not null)
            {
                SaveAtomic(fullPath, bakVal, opts);
                return new AtomicLoadResult<T>(bakVal, LoadedFromPrimary: false, RecoveredFromBackup: true, quarantined, primaryErr);
            }

            return new AtomicLoadResult<T>(null, LoadedFromPrimary: false, RecoveredFromBackup: false, quarantined, primaryErr);
        }

        // 3. Primary missing — check if a valid .bak exists
        if (File.Exists(bakPath) &&
            TryReadJson<T>(bakPath, opts, maxBytes, out var recovered, out _) &&
            recovered is not null)
        {
            SaveAtomic(fullPath, recovered, opts);
            return new AtomicLoadResult<T>(recovered, LoadedFromPrimary: false, RecoveredFromBackup: true, null, "Primary missing; recovered from .bak");
        }

        return new AtomicLoadResult<T>(null, LoadedFromPrimary: false, RecoveredFromBackup: false, null, null);
    }

    private static bool TryReadJson<T>(string path, JsonSerializerOptions options, int maxBytes, out T? value, out string? error) where T : class
    {
        value = null;
        error = null;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length == 0)
            {
                error = "Empty JSON file";
                return false;
            }
            if (fi.Length > maxBytes)
            {
                error = $"JSON file exceeds safety limit ({fi.Length} > {maxBytes} bytes)";
                return false;
            }
            string json = File.ReadAllText(path);
            value = JsonSerializer.Deserialize<T>(json, options);
            if (value is null)
            {
                error = "Deserialized null";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string? QuarantineCorruptFile(string fullPath)
    {
        try
        {
            string dir = Path.GetDirectoryName(fullPath) ?? AppContext.BaseDirectory;
            string name = Path.GetFileNameWithoutExtension(fullPath);
            string ext = Path.GetExtension(fullPath);
            string quarantine = Path.Combine(dir, $"{name}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}{ext}");
            File.Copy(fullPath, quarantine, overwrite: true);
            return quarantine;
        }
        catch
        {
            return null;
        }
    }
}
