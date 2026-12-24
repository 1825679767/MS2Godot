using System.Globalization;
using System.Reflection;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>A quick slot without its movie against the running movie's slot: both hear the same calls in a random order and show the
/// same after every tick.</summary>
public partial class HudTests
{
    sealed class SlotPair
    {
        readonly UiHost host;
        readonly AsContainer movie;
        readonly AsContainer icons;
        readonly (object Fn, object Scope) tell;
        public readonly NativeSlot Native = new(null);
        public readonly List<string> Wrong = new();
        readonly List<string> done = new();

        public SlotPair(UiHost bar)
        {
            host = bar;
            movie = (AsContainer)((MainPlayerInfoController)bar.Controller).SlotObject(3);
            // the setter the movie bound its slot's data with
            var all = (System.Collections.IDictionary)typeof(UiHost).GetField("bindings", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bar)!;
            tell = ((IEnumerable<(object Fn, object Scope)>)all[MainPlayerInfoController.SlotBag + ".3"]!).Single();
            icons = (AsContainer)Child(movie, "m_iconLayer");
        }

        static AsDisplayObject Child(object of, string name) => (of as AsContainer)?.Children.FirstOrDefault(x => x.InstanceName == name);

        public void Say(string what, Action<UiHost, AsDisplayObject> movieDoes, Action<NativeSlot> nativeDoes)
        {
            done.Add(what);
            movieDoes(host, movie);
            nativeDoes(Native);
        }

        public void Show(string what, List<(string, object)> members) =>
            Say(what, (h, _) => ((AsFunction)tell.Fn).Call(tell.Scope, [h.Obj(members.ToArray())]), s => s.Show(new(members)));

        static bool HasCover(AsContainer of, string name) =>
            of.Children.Any(x => x.InstanceName == name && x.visible || x is AsContainer c && c.visible && HasCover(c, name));

        List<string> MovieState()
        {
            var lines = new List<string>
            {
                "lock " + HasCover(icons, "export_slot_lock"),
                "icon " + Rt.ToNumber(host.Get(host.Get(movie, "contentCanvas"), "scaleX")).ToString("0.00", CultureInfo.InvariantCulture),
                "key " + ((AsTextField)Child(Child(movie, "m_shortcutKey"), "textField")).Text,
            };
            var recharge = Child(movie, "m_recharge");
            lines.Add("uses " + (recharge.visible ? ((AsTextField)Child(recharge, "textField")).Text : "none"));
            int ready = ((AsMovieClip)Child(movie, "m_skillReady")).Frame;
            lines.Add("ready " + (ready is > 0 and < NativeSlot.ReadyLast ? ready : 0));
            int flash = ((AsMovieClip)Child(recharge, "m_chargeCompleteEffect")).Frame;
            lines.Add("flash " + (recharge.visible && flash is > 0 and < NativeSlot.FlashLast ? flash : 0));
            var disc = (AsMovieClip)Child(movie, "m_cooldown");
            bool runs = disc.visible && disc.Frame > 0;
            lines.Add("clock " + (runs ? disc.Frame : 0));
            lines.Add("element " + (Element(movie) ?? "none"));
            lines.Add("time " + (runs ? ((AsTextField)Child(disc, "textField")).Text : ""));
            return lines;
        }

        static readonly string[] ElementNames = { "export_effect_icon_element_none", "export_effect_icon_element_fire", "export_effect_icon_element_ice",
            "export_effect_icon_element_thunder", "export_effect_icon_element_holy", "export_effect_icon_element_dark", "export_effect_icon_element_poison" };

        static string Element(AsContainer of)
        {
            foreach (var x in of.Children)
                if (x.InstanceName?.StartsWith("export_effect_icon_element_", StringComparison.Ordinal) == true) return x.InstanceName;
                else if (x is AsContainer c && Element(c) is { } found) return found;
            return null;
        }

        List<string> NativeState(string movieTime)
        {
            var s = Native;
            var lines = new List<string>
            {
                "lock " + (s.Gray && !string.IsNullOrEmpty(s.Look.Icon)),
                "icon " + s.IconScale.ToString("0.00", CultureInfo.InvariantCulture),
                "key " + s.Key,
                "uses " + (s.Recharge < 0 ? "none" : s.Recharge),
                "ready " + (s.ReadyMs >= 0 && s.ReadyFrame < NativeSlot.ReadyLast ? s.ReadyFrame : 0),
                "flash " + (s.FlashMs >= 0 && s.FlashFrame < NativeSlot.FlashLast ? s.FlashFrame : 0),
            };
            bool runs = s.Remain > 0 && s.Recharge < 1;
            lines.Add("clock " + (runs ? BagWindow.CooldownStep(s.Remain, s.Total) : 0));
            lines.Add("element " + (s.Element is { } e ? ElementNames[e] : "none"));
            // the movie writes the time every tenth of a second
            string text = runs ? s.Look.CooldownText(s.Remain) : "", soon = runs ? s.Look.CooldownText(s.Remain + 0.13f) : "";
            lines.Add("time " + (movieTime == soon ? soon : text));
            return lines;
        }

        // The movie hears of an element a tick later, and looks at its clock every tenth of a second.
        const int Late = 7;

        static bool Same(string a, string b)
        {
            if (a == b) return true;
            int space = a.IndexOf(' ');
            if (!double.TryParse(a.AsSpan(space + 1), CultureInfo.InvariantCulture, out double x) || !double.TryParse(b.AsSpan(space + 1), CultureInfo.InvariantCulture, out double y)) return false;
            return a[..space] switch
            {
                "icon" => Math.Abs(x - y) < 0.05,
                "ready" => Light(x, y, NativeSlot.ReadyFirst, NativeSlot.ReadyLast),
                "flash" => Light(x, y, NativeSlot.FlashFirst, NativeSlot.FlashLast),
                "clock" => Math.Abs(x - y) <= 2 || Math.Min(x, y) == 0 && Math.Max(x, y) >= BagWindow.CooldownSteps - 1,
                _ => false,
            };
            static bool Light(double x, double y, int first, int last) =>
                Math.Min(x, y) == 0 ? Math.Max(x, y) <= first + Late || Math.Max(x, y) >= last - Late - 1 : Math.Abs(x - y) <= Late;
        }

        readonly Dictionary<string, int> wrongFor = new();

        public void Tick(int n)
        {
            string found = null;
            for (int i = 1; i <= n; i++)
            {
                host.Player.Tick();
                Native.Step(1000 / 60.0);
                var said = MovieState();
                foreach (var (a, b) in said.Zip(NativeState(said[^1]["time ".Length..])))
                {
                    string what = a[..a.IndexOf(' ')];
                    int ticks = wrongFor[what] = Same(a, b) ? 0 : wrongFor.GetValueOrDefault(what) + 1;
                    if (ticks == Late + 1) found ??= $"after [{string.Join("; ", done.TakeLast(5))}] tick {i}: movie {a} / native {b}";
                }
            }
            if (found != null) Wrong.Add(found);
        }
    }

    [Test, GameData]
    public void ASlotShowsWhatTheMoviesSlotShows([Values(1, 2, 3, 4)] int seed)
    {
        var pair = new SlotPair(Load(new MainPlayerInfoController { Send = _ => { } }, SlotModel()));
        var r = new Random(seed);
        string[] icons = { "a.png", "b.png", "c.png", "" }, keys = { "1", "Q", "Shift+F12", "" };
        var (icon, gray, key, count, recharge) = ("a.png", false, "1", 0, -1);
        (float Remain, float Total) time = (0, 5);
        List<(string, object)> Members()
        {
            var d = new List<(string, object)> { ("itemGrade", 0), ("iconPath", icon), ("grayColor", gray ? 1 : 0), ("itemCount", count), ("shortcutKey", key) };
            if (recharge >= 0) d.Add(("rechargeRemainCount", recharge));
            d.Add(("totalTime", (double)time.Total));
            d.Add(("remainTime", (double)time.Remain));
            foreach (string unit in new[] { "Sec", "Min", "Hour", "Day" }) d.Add(($"cooldown{unit}Str", unit));
            return d;
        }
        // the movie takes a lock from an element's call only with another icon, which is not repeated here: the slot shows what is true
        void Other(int of)
        {
            string was = icon;
            icon = icons[r.Next(of)];
            if (icon != was) gray = r.Next(2) == 0;
        }
        pair.Show("first", Members());
        pair.Tick(60);
        for (int step = 0; step < 150; step++)
        {
            int least = 1;                                                      // a step that comes as the last one's light or shrink ends may find it over in one only
            bool again = false;
            switch (r.Next(11))
            {
                case 0: icon = icons[r.Next(icons.Length)]; least = 15; pair.Show("icon '" + icon + "'", Members()); break;
                case 1: gray = !gray; pair.Show("gray " + gray, Members()); break;
                case 2: key = keys[r.Next(keys.Length)]; pair.Show("key " + key, Members()); break;
                case 3: recharge = r.Next(-1, 4); pair.Show("uses " + recharge, Members()); break;
                case 4: count = r.Next(0, 120); pair.Show("count " + count, Members()); break;
                case 5:
                    time.Total = r.Next(5) == 0 ? 0 : r.Next(1, 20);
                    time.Remain = r.Next(2) == 0 ? 0 : (float)(r.NextDouble() * time.Total);
                    pair.Show($"time {time.Remain:0.00} of {time.Total}", Members());
                    if (time.Total > 0) break;
                    pair.Tick(40);
                    time = (0, 5);
                    break;
                case 6:
                    float total = r.Next(1, 20), remain = r.Next(6) == 0 ? 0 : (float)(r.NextDouble() * total);
                    pair.Say($"cooldown {remain:0.00} of {total}", (h, o) => h.Invoke(o, "onCooldownStart", (double)remain, (double)total), s => s.StartCooldown(remain, total));
                    break;
                case 7: pair.Say("cooldown ends", (h, o) => h.Invoke(o, "onCooldownEnd"), s => s.EndCooldown());
                    least = 8;                                                  // data in the meantime takes the movie's light away before it is seen
                    break;
                case 9:
                    Other(3);
                    (again, least) = (true, 15);
                    uint element = (uint)r.Next(7);
                    pair.Say($"element {element} '{icon}' gray {gray}", (h, o) => h.Invoke(o, "setElementEffectV2", (double)element, icon, gray, true), s => s.SetElement(element, icon, gray));
                    break;
                case 10:
                    Other(3);
                    (again, least) = (true, 15);
                    pair.Say($"no element '{icon}' gray {gray}", (h, o) => h.Invoke(o, "clearElementEffectV2", icon, gray, true), s => s.ClearElement(icon, gray));
                    break;
                case 8: pair.Say("click", (h, o) => h.Invoke(o, "startIconTween"), s => s.TweenIcon()); least = 15; break;
            }
            pair.Tick(r.Next(least, 50));
            if (!again) continue;
            // the movie read its old data again for the other icon, with the cooldown that had
            pair.Show("the same", Members());
            pair.Tick(r.Next(1, 20));
        }
        Assert.That(pair.Wrong, Is.Empty, "\n" + string.Join("\n", pair.Wrong));
    }
}
