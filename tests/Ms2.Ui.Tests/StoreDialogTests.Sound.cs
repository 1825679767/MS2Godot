using Ms2.Avm2.Flash;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The sounds of the bank's own parts: the native window asks for what the movie asks for, at the same mouse step.</summary>
public partial class StoreDialogTests
{
    /// <summary>A bank of 72 slots with twelve items of different names, at rest; with a letter typed into its field.</summary>
    static PressGestures.Side SoundSide(bool native, string typed = null) => SoundSide(native, typed, out _);

    static PressGestures.Side SoundSide(bool native, string typed, out StoreWindow window)
    {
        var side = HostSide(native, typed, out var n);
        window = n?.Window;
        return side;
    }

    static PressGestures.Side HostSide(bool native, string typed, out StoreWindowHost host)
    {
        var w = Rig(5000);
        int[] ids = ItemsWithNames(w.Model, 12);
        w.Book.Apply(new StorageMessage.Extend(36));
        for (int i = 0; i < ids.Length; i++) w.Book.Apply(new StorageMessage.Add(0, Item(ids[i], 1 + i, (short)i)));
        StoreWindowHost n = null;
        UiHost h;
        if (native) (h, n) = LoadNative(w.C, w.Model); else h = Load(w.C, w.Model);
        host = n;
        var p = h.Player;
        double now = 60000;
        p.Clock = () => now;
        void Wait(int ticks) { for (int i = 0; i < ticks; i++) { now += 1000.0 / 60; p.Tick(); w.C.Process(); if (n?.Running == true) n.Advance(1 / 60.0); } }
        Wait(40);
        if (typed != null)
        {
            var (x, y) = On(h, StoreWindow.SearchX + 100, StoreWindow.SearchY + 15);
            p.MouseMove(x, y); Wait(2); p.MouseButton(true); Wait(2); p.MouseButton(false); Wait(2);
            p.TypeText(typed);
            Wait(4);
        }
        return new(p, (AsDisplayObject)h.Entity, () => Wait(2), h, Wait);
    }

    static int[] ItemsWithNames(UiModel m, int n)
    {
        var ids = Enumerable.Range(0, 400).SelectMany(i => new[] { 20000001 + i, 30000001 + i }).Where(i => !string.IsNullOrEmpty(m.Tables.ItemName(i)))
            .DistinctBy(i => m.Tables.ItemName(i)).ToArray();
        if (DataSets.Name == "cms2")
        {
            // Chinese names share few characters: three of four items have the most common one, as English names have an "e"
            char common = ids.SelectMany(i => m.Tables.ItemName(i).Where(char.IsLetter).Distinct()).GroupBy(l => l).MaxBy(g => g.Count()).Key;
            var with = ids.Where(i => m.Tables.ItemName(i).Contains(common)).Take(n - n / 4).ToArray();
            ids = with.Concat(ids.Where(i => !m.Tables.ItemName(i).Contains(common))).ToArray();
        }
        ids = ids.Take(n).ToArray();
        Assert.That(ids, Has.Length.EqualTo(n));
        return ids;
    }

    /// <summary>The letter that most of the bank's items have in their names.</summary>
    static string CommonLetter()
    {
        var m = NewModel();
        var names = ItemsWithNames(m, 12).Select(i => m.Tables.ItemName(i)).ToArray();
        return (DataSets.Name == "cms2" ? names.SelectMany(n => n).Where(char.IsLetter).Distinct() : "abcdefghijklmnopqrstuvwxyz").Select(l => l.ToString()).MaxBy(l => names.Count(s => s.Contains(l, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>One place for each part, and for the slots the first two with an item and one without.</summary>
    static List<(string What, double X, double Y)> SoundPlaces(StoreWindow w, bool list)
    {
        var all = PressGestures.Places(w.HitTest, 0, 0, StoreWindow.Width, w.Height);
        bool First(StoreHit h) => !all.Any(o => o.Hit.Part == h.Part && o.Hit.Index < h.Index);
        return all.Where(p => p.Hit.Part != StorePart.None && p.Hit.Part >= StorePart.Candidate == list
                && (p.Hit.Part == StorePart.Button || (p.Hit.Part == StorePart.Slot ? p.Hit.Index is 0 or 1 or 30 : First(p.Hit))))
            .OrderBy(p => (int)p.Hit.Part).ThenBy(p => p.Hit.Index).Select(p => ($"{p.Hit.Part} {p.Hit.Index}", p.X, p.Y)).ToList();
    }

    [Test, GameData, NonParallelizable]
    public void TheNativeBankSoundsLikeTheMovie()
    {
        Packs();
        SoundSide(true, null, out var window);
        var places = SoundPlaces(window, false);
        // the arrow at the end it can still leave comes last, twice, so that the other one has a way to go
        places.Add(places.Single(p => p.What.StartsWith("ScrollDown")));
        places.Add(places.Single(p => p.What.StartsWith("ScrollUp")));
        var own = PressGestures.CompareClicks(n => SoundSide(n), places, 200, StoreWindow.ButtonY - 12, w => w.StartsWith("Close"));
        foreach (var part in new[] { "Button 0", "Button 1", "Button 2", "Button 3", "ScrollDown 0", "Thumb 0", "SearchGo 0" })
            Assert.That(own, Has.Some.StartsWith($"{part}: over [] down [{UiSound.ButtonClick}"), part);
        foreach (var part in new[] { "ScrollUp 0", "Track 0", "Slot 30", "Count 0" })
            Assert.That(own, Does.Contain($"{part}: over [] down [] up []"), part);
    }

    [Test, GameData, NonParallelizable]
    public void TheNamesUnderTheBanksFieldSoundLikeTheMovies()
    {
        Packs();
        string letter = CommonLetter();
        SoundSide(true, letter, out var window);
        Assert.That(window.Candidates, Has.Count.GreaterThan(5));
        var own = PressGestures.CompareClicks(n => SoundSide(n, letter), SoundPlaces(window, true), 200, StoreWindow.ButtonY - 12, _ => true);
        foreach (var part in new[] { "Candidate 0", "CandidateDown 0", "CandidateThumb 0" })
            Assert.That(own, Has.Some.StartsWith($"{part}: over [] down [{UiSound.ButtonClick}"), part);
    }

    [Test, GameData, NonParallelizable]
    public void EveryWayToPressTheNativeBankSoundsLikeTheMovie()
    {
        Packs();
        SoundSide(true, null, out var window);
        var parts = SoundPlaces(window, false).Where(p => p.What is "Close 0" or "Button 1" or "Slot 0" or "ScrollUp 0" or "ScrollDown 0" or "Thumb 0" or "SearchGo 0").ToList();
        Assert.That(parts, Has.Count.EqualTo(7));
        PressGestures.Compare(n => SoundSide(n), parts, 200, StoreWindow.ButtonY - 12);
    }

    [Test, GameData, NonParallelizable]
    public void EveryPlaceOfTheNativeBankSoundsLikeTheMovie()
    {
        Packs();
        SoundSide(true, null, out var w);
        PressGestures.ComparePresses(() => SoundSide(false), w, PressGestures.Grid(1, 1, StoreWindow.Width, w.Height, 3),
            (x, y) => w.HitTest(x, y).ToString(), (x, y) => PressGestures.AtAnEdge(w.HitTest, x, y));
    }
}
