namespace IK4RUS.Desktop.Core.Windows;

internal sealed class LayoutMemory
{
    internal readonly record struct Identity(nint Handle, uint Pid, string Class, string App);
    internal readonly record struct Area(int X, int Y, int Width, int Height);
    internal sealed record Entry(Identity Id, string Device, Area Bounds);
    internal sealed record Move(Entry Before, Entry After);

    private readonly Dictionary<int, Entry[]> _slots = new();
    private Entry[] _undo = [];
    internal int Count(int slot) => Read(slot).Length;
    private Entry[] Read(int slot) => slot == 0 ? _undo : _slots.GetValueOrDefault(slot) ?? [];

    internal void Save(int slot, IEnumerable<Entry> current)
    {
        if (slot is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(slot));
        var entries = current.ToArray();
        if (entries.Length > 0) _slots[slot] = entries;
    }

    internal Move[] Plan(int slot, IEnumerable<Entry> current, IReadOnlyDictionary<string, Area> screens)
    {
        var live = current.ToDictionary(e => e.Id);
        var moves = new List<Move>();
        foreach (var saved in Read(slot))
        {
            if (!live.TryGetValue(saved.Id, out var before) ||
                !screens.TryGetValue(saved.Device, out var work) ||
                work.Width <= 0 || work.Height <= 0) continue;
            var b = saved.Bounds;
            if (b.Width <= 0 || b.Height <= 0) continue;
            int w = Math.Min(b.Width, work.Width), h = Math.Min(b.Height, work.Height);
            var target = new Area(Math.Clamp(b.X, work.X, work.X + work.Width - w),
                                  Math.Clamp(b.Y, work.Y, work.Y + work.Height - h), w, h);
            if (before.Bounds != target) moves.Add(new(before, saved with { Bounds = target }));
        }
        return moves.ToArray();
    }

    internal void RememberChanges(int slot, IReadOnlyList<Move> changed)
    {
        if (slot == 0)
        {
            var restored = changed.Select(m => m.Before.Id).ToHashSet();
            _undo = _undo.Where(e => !restored.Contains(e.Id)).ToArray();
        }
        else if (changed.Count > 0)
            _undo = changed.Select(m => m.Before).ToArray();
    }
}
