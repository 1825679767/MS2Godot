using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Wire;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the streamer mode tests share: a movie with a model whose mode can be switched, three player names no data file has, and
/// the search for them in everything a movie draws.</summary>
static class StreamerRig
{
    public const string Own = "Ownelda", First = "Zephyrine", Second = "Quillonde";
    static readonly string[] Hidden = { Own, First, Second };

    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    public static PackSet Packs() => packs ??= TestData.Packs(DataSets.Dir());

    public static UiHost Load(UiController c, UiModel m, long budget = 60_000_000, int ticks = 10, Func<string, string> translate = null)
    {
        src ??= TestData.Movies(Packs());
        var (rt, p) = src.Open(c.Movie, r => r.Budget = budget, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        p.Translate = translate ?? (k => k.TrimStart('$'));
        var h = new UiHost(p, c, m) { ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        Tick(h, ticks);
        loaded = (c, h, m);
        return h;
    }

    /// <summary>The window <see cref="Load"/> opened last.</summary>
    static (UiController Controller, UiHost Host, UiModel Model) loaded;

    static List<string> RealTexts()
    {
        if (loaded.Host == null) return new();
        Tick(loaded.Host);
        return Texts(loaded.Host.Entity).Where(Real).OrderBy(t => t, StringComparer.Ordinal).ToList();
    }

    static void Switch(bool on)
    {
        loaded.Model.StreamerMode = () => on;
        loaded.Controller.OnStreamerModeChanged();
    }

    public static void Tick(UiHost h, int n = 10) { for (int i = 0; i < n; i++) h.Player.Tick(); }

    public static UiModel Model(bool on)
    {
        var m = HudTests.Model();
        m.HasLocalPlayer = true;
        m.Player.Name = Own;
        m.StreamerMode = () => on;
        return m;
    }

    public static string Hex(IOutPacket p)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        p.Write(w);
        return $"{p.Op} {Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray())}";
    }

    public static IEnumerable<string> Texts(object o)
    {
        if (o is AsTextField tf && !string.IsNullOrEmpty(tf.Text)) yield return tf.Text;
        if (o is AsContainer c)
            foreach (var child in c.Children.ToList())
                foreach (string t in Texts(child)) yield return t;
    }

    public static bool Real(string text) => text != null && Hidden.Any(text.Contains);

    public static List<string> Fields(UiHost h, object rows, params string[] fields)
    {
        int n = Rt.ToInt32(h.Get(rows, "length"));
        return Enumerable.Range(0, n).SelectMany(i => { var row = h.Invoke(rows, "requestItemAt", i); return fields.Select(f => Rt.ToString(h.Get(row, f))); }).ToList();
    }

    /// <summary>One window run twice, with the mode off and on. <paramref name="run"/> gives what was drawn and what was answered. Off: the
    /// real names are drawn (<paramref name="names"/> at least). On: none is, and every answer is the same as with the mode off. The window left open is then switched off, which draws the names the mode off drew, and on again.</summary>
    public static void OffAndOn(string what, Func<bool, (List<string> Drawn, List<string> Answers)> run, params string[] names) => Run(what, run, true, names);

    /// <summary><see cref="OffAndOn"/> for lines that go away by themselves: a switch leaves the ones on screen as they are.</summary>
    public static void OffAndOnPassing(string what, Func<bool, (List<string> Drawn, List<string> Answers)> run, params string[] names) => Run(what, run, false, names);

    static void Run(string what, Func<bool, (List<string> Drawn, List<string> Answers)> run, bool redrawn, string[] names)
    {
        loaded = default;
        var off = run(false);
        var open = redrawn ? RealTexts() : new();
        var on = run(true);
        on.Drawn = on.Drawn.ToList();   // a window that goes on writing into it
        List<string> switchedOff = open, switchedOn = new();
        if (open.Count != 0)
        {
            Switch(false);
            switchedOff = RealTexts();
            Switch(true);
            switchedOn = RealTexts();
        }
        Assert.Multiple(() =>
        {
            foreach (string n in names) Assert.That(off.Drawn, Has.Some.Contains(n), $"{what}: the mode off draws {n}");
            Assert.That(on.Drawn.Where(Real), Is.Empty, what + ": a real name drawn in streamer mode");
            Assert.That(on.Drawn, Has.Count.EqualTo(off.Drawn.Count), what + ": the same texts in both modes");
            Assert.That(on.Answers, Is.EqualTo(off.Answers), what + ": the answers");
            Assert.That(switchedOff, Is.EqualTo(open), what + ": the open window with the mode switched off");
            Assert.That(switchedOn, Is.Empty, what + ": a real name in the open window with the mode switched on");
        });
    }
}
