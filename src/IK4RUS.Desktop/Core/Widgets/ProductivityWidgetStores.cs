using System.IO;
using IK4RUS.Desktop.Core.Services;

namespace IK4RUS.Desktop.Core.Widgets;

// ==================== WIDGET 12 — TASKS (SUBTASKS, PRIORITY, DAILY, FOCUS LINK) ====================

public enum TaskPriorityLevel
{
    Low = 0,
    Normal = 1,
    High = 2,
    Urgent = 3
}

public sealed class SubTaskItem
{
    public string Id { get; set; } = "sub-" + Guid.NewGuid().ToString("N")[..6];
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
}

public sealed class TaskItemModel
{
    public string Id { get; set; } = "tsk-" + Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = string.Empty;
    public bool IsCompleted { get; set; }
    public TaskPriorityLevel Priority { get; set; } = TaskPriorityLevel.Normal;
    public DateTime? DueDateLocal { get; set; }
    public string Category { get; set; } = "Genel";
    public List<string> Tags { get; set; } = [];
    public int SortOrder { get; set; }
    public bool IsDaily { get; set; }
    public List<SubTaskItem> SubTasks { get; set; } = [];
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public double SubTaskProgress =>
        SubTasks.Count == 0 ? (IsCompleted ? 1.0 : 0.0) : (double)SubTasks.Count(s => s.IsCompleted) / SubTasks.Count;
}

public sealed class TaskListService
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<TaskItemModel> _tasks = [];

    public event Action? TasksChanged;

    public TaskListService(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "widget_tasks.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<TaskItemModel>>(_path);
        if (loaded.Value is not null) _tasks.AddRange(loaded.Value);
    }

    public TaskItemModel AddOrUpdate(TaskItemModel task)
    {
        if (string.IsNullOrWhiteSpace(task.Id)) task.Id = "tsk-" + Guid.NewGuid().ToString("N")[..8];
        task.SubTasks ??= [];
        task.Tags ??= [];
        lock (_gate)
        {
            int idx = _tasks.FindIndex(t => t.Id.Equals(task.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _tasks[idx] = task;
            else
            {
                if (task.SortOrder == 0 && _tasks.Count > 0)
                    task.SortOrder = _tasks.Max(t => t.SortOrder) + 1;
                _tasks.Add(task);
            }
            AtomicJsonStore.SaveAtomic(_path, _tasks);
        }
        TasksChanged?.Invoke();
        return task;
    }

    public bool ReorderTask(string draggedTaskId, string targetTaskId)
    {
        if (string.IsNullOrWhiteSpace(draggedTaskId) || string.IsNullOrWhiteSpace(targetTaskId) ||
            draggedTaskId.Equals(targetTaskId, StringComparison.OrdinalIgnoreCase))
            return false;

        lock (_gate)
        {
            var ordered = _tasks.OrderBy(t => t.IsCompleted).ThenBy(t => t.SortOrder).ThenByDescending(t => t.Priority).ToList();
            int fromIdx = ordered.FindIndex(t => t.Id.Equals(draggedTaskId, StringComparison.OrdinalIgnoreCase));
            int toIdx = ordered.FindIndex(t => t.Id.Equals(targetTaskId, StringComparison.OrdinalIgnoreCase));
            if (fromIdx < 0 || toIdx < 0) return false;

            var item = ordered[fromIdx];
            ordered.RemoveAt(fromIdx);
            ordered.Insert(toIdx, item);
            for (int i = 0; i < ordered.Count; i++)
                ordered[i].SortOrder = i + 1;
            AtomicJsonStore.SaveAtomic(_path, _tasks);
        }
        TasksChanged?.Invoke();
        return true;
    }

    public IReadOnlyList<string> GetAllTags()
    {
        lock (_gate)
        {
            return _tasks.SelectMany(t => t.Tags ?? [])
                .Where(tag => !string.IsNullOrWhiteSpace(tag))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(tag => tag, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }

    public bool ToggleCompleted(string taskId)
    {
        lock (_gate)
        {
            var t = _tasks.FirstOrDefault(x => x.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
            if (t is null) return false;
            t.IsCompleted = !t.IsCompleted;
            AtomicJsonStore.SaveAtomic(_path, _tasks);
        }
        TasksChanged?.Invoke();
        return true;
    }

    public bool ToggleSubTask(string taskId, string subTaskId)
    {
        lock (_gate)
        {
            var t = _tasks.FirstOrDefault(x => x.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase));
            var sub = t?.SubTasks.FirstOrDefault(s => s.Id.Equals(subTaskId, StringComparison.OrdinalIgnoreCase));
            if (sub is null) return false;
            sub.IsCompleted = !sub.IsCompleted;
            AtomicJsonStore.SaveAtomic(_path, _tasks);
        }
        TasksChanged?.Invoke();
        return true;
    }

    public bool Delete(string taskId)
    {
        bool ok;
        lock (_gate)
        {
            ok = _tasks.RemoveAll(t => t.Id.Equals(taskId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) AtomicJsonStore.SaveAtomic(_path, _tasks);
        }
        if (ok) TasksChanged?.Invoke();
        return ok;
    }

    public IReadOnlyList<TaskItemModel> Query(
        bool hideCompleted = false,
        string? category = null,
        bool dailyOnly = false,
        string? tag = null,
        TaskPriorityLevel? minPriority = null)
    {
        lock (_gate)
        {
            IEnumerable<TaskItemModel> q = _tasks;
            if (hideCompleted) q = q.Where(t => !t.IsCompleted);
            if (dailyOnly) q = q.Where(t => t.IsDaily);
            if (!string.IsNullOrWhiteSpace(category))
                q = q.Where(t => t.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(tag))
                q = q.Where(t => (t.Tags ?? []).Any(x => x.Equals(tag.Trim(), StringComparison.OrdinalIgnoreCase)));
            if (minPriority.HasValue)
                q = q.Where(t => t.Priority >= minPriority.Value);

            bool hasManualOrder = _tasks.Any(t => t.SortOrder > 0);
            return hasManualOrder
                ? q.OrderBy(t => t.IsCompleted)
                    .ThenBy(t => t.SortOrder == 0 ? int.MaxValue : t.SortOrder)
                    .ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.DueDateLocal ?? DateTime.MaxValue)
                    .ToList()
                : q.OrderBy(t => t.IsCompleted)
                    .ThenByDescending(t => t.Priority)
                    .ThenBy(t => t.DueDateLocal ?? DateTime.MaxValue)
                    .ToList();
        }
    }
}

// ==================== WIDGET 13 — STICKY NOTES (LOCAL AUTO-SAVE + SAFE MARKDOWN) ====================

public enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    BulletItem,
    CheckItem
}

public sealed record ParsedMarkdownBlock(MarkdownBlockKind Kind, string Text, bool IsChecked = false);

public sealed class StickyNoteModel
{
    public string Id { get; set; } = "note-" + Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "Not";
    public string MarkdownBody { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#1E2620";
    public string FontFamily { get; set; } = "Inter";
    public bool IsPinned { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class StickyNotesService
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly List<StickyNoteModel> _notes = [];

    public event Action? NotesChanged;

    public StickyNotesService(string dataDirectory)
    {
        _path = Path.Combine(dataDirectory, "widget_sticky_notes.json");
        var loaded = AtomicJsonStore.LoadWithRecovery<List<StickyNoteModel>>(_path);
        if (loaded.Value is not null) _notes.AddRange(loaded.Value);
    }

    public StickyNoteModel SaveNote(StickyNoteModel note)
    {
        if (string.IsNullOrWhiteSpace(note.Id)) note.Id = "note-" + Guid.NewGuid().ToString("N")[..8];
        note.UpdatedUtc = DateTime.UtcNow;
        lock (_gate)
        {
            int idx = _notes.FindIndex(n => n.Id.Equals(note.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _notes[idx] = note;
            else _notes.Add(note);
            AtomicJsonStore.SaveAtomic(_path, _notes);
        }
        NotesChanged?.Invoke();
        return note;
    }

    public bool DeleteNote(string id)
    {
        bool ok;
        lock (_gate)
        {
            ok = _notes.RemoveAll(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (ok) AtomicJsonStore.SaveAtomic(_path, _notes);
        }
        if (ok) NotesChanged?.Invoke();
        return ok;
    }

    public IReadOnlyList<StickyNoteModel> GetAllNotes()
    {
        lock (_gate) return _notes.OrderByDescending(n => n.IsPinned).ThenByDescending(n => n.UpdatedUtc).ToList();
    }

    /// <summary>
    /// Safe data-only Markdown block parser (headings, bullets, checkboxes, inline stripping) — zero script/HTML execution.
    /// </summary>
    public static IReadOnlyList<ParsedMarkdownBlock> ParseBasicMarkdown(string? markdown)
    {
        var blocks = new List<ParsedMarkdownBlock>();
        if (string.IsNullOrWhiteSpace(markdown)) return blocks;

        foreach (string raw in markdown.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.StartsWith("# ", StringComparison.Ordinal) || line.StartsWith("## ", StringComparison.Ordinal))
                blocks.Add(new ParsedMarkdownBlock(MarkdownBlockKind.Heading, line.TrimStart('#', ' ')));
            else if (line.StartsWith("- [x] ", StringComparison.OrdinalIgnoreCase))
                blocks.Add(new ParsedMarkdownBlock(MarkdownBlockKind.CheckItem, line[6..].Trim(), IsChecked: true));
            else if (line.StartsWith("- [ ] ", StringComparison.Ordinal))
                blocks.Add(new ParsedMarkdownBlock(MarkdownBlockKind.CheckItem, line[6..].Trim(), IsChecked: false));
            else if (line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("* ", StringComparison.Ordinal))
                blocks.Add(new ParsedMarkdownBlock(MarkdownBlockKind.BulletItem, line[2..].Trim()));
            else
                blocks.Add(new ParsedMarkdownBlock(MarkdownBlockKind.Paragraph, line));
        }
        return blocks;
    }
}
