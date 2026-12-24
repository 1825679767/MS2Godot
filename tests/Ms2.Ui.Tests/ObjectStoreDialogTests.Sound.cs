using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the bank cube's store: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class ObjectStoreDialogTests
{
    static PressGestures.Side SoundSide(bool native, out StoreWindow window)
    {
        var side = HostSide(native, out var n);
        window = n?.Window;
        return side;
    }

    static PressGestures.Side HostSide(bool native, out StoreWindowHost host)
    {
        var r = Open(DataSets.Var, native: native);
        r.Book.Apply(new StorageMessage.Begin(0, 0));
        int id = new[] { 20000001, 20000002, 30000001 }.First(i => !string.IsNullOrEmpty(r.Tables.ItemName(i)));
        r.Book.Apply(new StorageMessage.Add(0, new EquipItem { Id = id, Uid = 5, InventorySlot = 0, Amount = 1 }));
        host = r.Window;
        var p = r.H.Player;
        double now = 60000;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); r.C.Process(); if (r.Window?.Running == true) r.Window.Advance(1 / 60.0); } }
        Wait(40);
        return new(p, (AsDisplayObject)r.H.Entity, () => Wait(2), r.H, Wait);
    }

    [Test, GameData, NonParallelizable]
    public void TheNativeCubeStoreSoundsLikeTheMovie()
    {
        SoundSide(true, out var window);
        var places = PressGestures.Places(window.HitTest, 0, 0, StoreWindow.Width, window.Height)
            .Where(p => p.Hit.Part != StorePart.None && (p.Hit.Part != StorePart.Slot || p.Hit.Index < 2))
            .OrderBy(p => (int)p.Hit.Part).ThenBy(p => p.Hit.Index).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
        PressGestures.CompareClicks(n => SoundSide(n, out _), places, 200, 100, w => w.StartsWith("Close"));
        PressGestures.Compare(n => SoundSide(n, out _), places.Where(p => p.Item1 is "Close 0" or "Slot 0").ToList(), 200, 100);
    }

    [Test, GameData, NonParallelizable]
    public void EveryPlaceOfTheNativeCubeStoreSoundsLikeTheMovie()
    {
        SoundSide(true, out var w);
        PressGestures.ComparePresses(() => SoundSide(false, out _), w, PressGestures.Grid(1, 1, StoreWindow.Width, w.Height, 3),
            (x, y) => w.HitTest(x, y).ToString(), (x, y) => PressGestures.AtAnEdge(w.HitTest, x, y));
    }

    /// <summary>The grip lights up and clicks, but the original's window keeps its size when it is dragged, so ours has none to give.</summary>
    [Test, GameData, NonParallelizable]
    public void DraggingTheGripLeavesTheMoviesWindowAsItIs()
    {
        var s = SoundSide(false, out _);
        SoundSide(true, out var w);
        double x = w.GripPlace.X + StoreWindow.GripSize - 8, y = w.GripPlace.Y + StoreWindow.GripSize - 8;
        Assert.That(w.HitTest(x, y).Part, Is.EqualTo(StorePart.Grip));
        void To(double px, double py) { var (a, b) = s.E.LocalToGlobal(px, py); s.P.MouseMove(a, b); s.Step(); }
        To(x, y);
        var over = s.P.MouseTarget(s.E.LocalToGlobal(x, y).Item1, s.E.LocalToGlobal(x, y).Item2);
        var before = (s.E.GetBounds(s.E), over.GetBounds(s.E));
        s.P.MouseButton(true); s.Step();
        To(x + 40, y + 60); To(x + 80, y + 120);
        s.P.MouseButton(false); s.Step();
        To(x, y);
        Assert.That((s.E.GetBounds(s.E), over.GetBounds(s.E)), Is.EqualTo(before));
    }
}
