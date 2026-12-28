using IK4RUS.Desktop.Core.Windows;
using static IK4RUS.Desktop.Core.Windows.LayoutMemory;

var memory = new LayoutMemory();
var left = new Entry(new Identity(1, 42, "Editor", "editor"), "left", new Area(-1920, 300, 1600, 960));
var right = left with { Device = "right", Bounds = new Area(200, 100, 900, 600) };
var screens = new Dictionary<string, Area> {
    ["left"] = new(-1280, 0, 1280, 720), ["right"] = new(0, 0, 1920, 1080)
};
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
memory.Save(1, [left]);
memory.Save(2, [right]);
memory.Save(1, []);
Check(memory.Count(1) == 1 && memory.Count(3) == 0, "empty save preserves slot");
Check(memory.Plan(2, [right], screens).Length == 0, "unchanged");
Check(memory.Plan(1, [], screens).Length == 0, "closed window");
Check(memory.Plan(1, [right with { Id = right.Id with { Pid = 99 } }], screens).Length == 0, "reused handle");
Check(memory.Plan(1, [right], new Dictionary<string, Area>()).Length == 0, "missing monitor");
var moves = memory.Plan(1, [right], screens);
Check(moves.Single().After.Bounds == new Area(-1280, 0, 1280, 720), "negative origin and smaller display");
memory.RememberChanges(1, moves);
var undo = memory.Plan(0, [moves.Single().After], screens);
Check(undo.Single().After == right, "undo restores prior bounds");
memory.RememberChanges(0, []);
Check(memory.Count(0) == 1, "failed undo retained");
memory.RememberChanges(0, undo);
Check(memory.Count(0) == 0, "successful undo consumed");
