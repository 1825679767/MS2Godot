using Ms2.Avm2.Flash;
using Ms2.Formats.Model;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

public partial class HudTests
{
    /// <summary>What each press on a minimap asks to be heard, by the mouse going down and up.</summary>
    static List<string> MinimapSounds(bool native)
    {
        var got = new List<string>();
        var lines = new List<string>();
        UiSound.Requested = (n, a) => { if (n != "button_over") got.Add(n + (a.Length > 0 ? "|" + a : "")); };   // parallel-ok: the one test that calls this is [NonParallelizable], and it is cleared here
        try
        {
            void Many(MinimapController c, UiModel m) => (c.ReportVisible, m.Field.Channels) = (true, Enumerable.Range(1, 25).ToArray());
            // the places are asked of ours: the movie's parts stand at the same ones
            var (r, guide) = (new MapRig(native, Many), new MapRig(true, Many));
            string Take() { string t = string.Join(",", got.Distinct()); got.Clear(); return t; }
            void Both(Action<MapRig> step) { step(guide); got.Clear(); step(r); }
            void Press(string what, Func<NativeMinimap, object> part)
            {
                var n = guide.C.Native;
                var (list, at) = (n.Channels, part(n));
                var of = at switch
                {
                    ScrollPart.Up => new RectD(list.X, list.Y, list.Width, list.Arrow),
                    ScrollPart.Down => new RectD(list.X, list.Y + list.Arrow + list.Track, list.Width, list.Arrow),
                    ScrollPart.Thumb => new RectD(list.X, list.ThumbY, list.Width, list.ThumbHeight),
                    RectD place => place,
                    _ => n.PlaceOf(at),
                };
                Assert.That(of.W * of.H, Is.GreaterThan(0), what);
                Both(g => { g.Move(of.X + of.W / 2, of.Y + of.H / 2); g.Run(30); g.Move(of.X + of.W / 2 + 1, of.Y + of.H / 2); g.Run(3); });
                string over = Take();
                Both(g => { g.H.Player.MouseButton(true); g.Run(2); });
                string down = Take();
                Both(g => { g.H.Player.MouseButton(false); g.Run(30); });
                Assert.That(r.Saved(), Is.EqualTo(guide.Saved()), what + ": both were pressed");
                lines.Add($"{what}: over [{over}] down [{down}] up [{Take()}]");
            }
            Both(g => g.Run(1));
            Take();
            Press("panel", _ => NativeMinimap.Panel);
            Press("map", _ => NativeMinimap.Map);
            Press("report", _ => NativeMinimap.Report);
            Press("world", _ => NativeMinimap.World);
            string before = r.Saved();
            Both(g => { g.Move(100, 200); g.Run(30); g.Move(g.Wide - 20, 200); g.Run(30); });   // the zoom buttons come with the mouse on the map
            Press("zoom in", _ => NativeMinimap.ZoomIn);
            Assert.That(r.Saved(), Is.Not.EqualTo(before), "the map is larger");
            Press("zoom out", _ => NativeMinimap.ZoomOut);
            Press("map slider", _ => NativeMinimap.MapSlider);
            Press("back slider", _ => NativeMinimap.BackSlider);
            Press("map slider's thumb", n => n.ThumbOf(NativeMinimap.MapSlider));
            Press("back slider's thumb", n => n.ThumbOf(NativeMinimap.BackSlider));
            Press("grip", _ => NativeMinimap.Resize);
            Press("more players", _ => NativeMinimap.MorePlayers);
            Press("a player", n => n.Players[0]);
            Press("a mark", n => n.LayerMarks.SelectMany(l => l).First(m => m.Visible && m.UserFunction != null));
            Press("icons", _ => NativeMinimap.Search);
            Press("an icon row", n => n.IconRows[1]);
            Press("icons again", _ => NativeMinimap.Search);
            Press("channel", _ => NativeMinimap.Channel);
            Press("list arrow down", _ => ScrollPart.Down);
            Press("list arrow up", _ => ScrollPart.Up);
            Press("list thumb", _ => ScrollPart.Thumb);
            Press("channel again", _ => NativeMinimap.Channel);
            Press("channel, once more", _ => NativeMinimap.Channel);
            Press("a channel", n => n.ChannelRows[1]);
            Press("minimize", _ => NativeMinimap.MinMax);
            Press("open", _ => NativeMinimap.MinMax);
            Press("field name", _ => NativeMinimap.FieldName);   // last: a press here that moves nothing leaves the movie's zoom buttons without a mouse
            return lines;
        }
        finally { UiSound.Requested = null; }   // parallel-ok: the one test that calls this is [NonParallelizable], and it is cleared here
    }

    [Test, GameData, NonParallelizable]   // sets UiSound.Requested
    public void TheNativeMinimapSoundsLikeTheMovie()
    {
        var (movie, own) = (MinimapSounds(false), MinimapSounds(true));
        foreach (var (m, n) in movie.Zip(own)) TestContext.Out.WriteLine(m == n ? "same: " + m : $"movie: {m} ours: {n}");
        Assert.That(own, Is.EqualTo(movie));
        Assert.That(own.Single(l => l.StartsWith("minimize:")), Does.Contain("[button_click]"));
    }
}
