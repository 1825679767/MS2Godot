using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using NUnit.Framework;

namespace Ms2.Avm2.Tests;

/// <summary>
/// The kept lookup answers (<see cref="TraitTable.Find"/>) seen from a script: two movies run the same steps, one with the
/// answers kept and one that drops them before every read, and every read must give the same in both. The steps are the ones
/// a window's shared code makes: a search of the display list by name (numChildren, getChildAt, name, the recursion), plain,
/// missing and dynamic properties, while children are added, renamed and removed, dynamic properties are added and deleted,
/// and globals are defined late.
/// </summary>
public class KeptLookupRuntimeTests
{
    static readonly string[] Labels = { "root", "slot", "icon", "count", "x", "visible", "note", "extra", "gone", "numChildren" };
    // one Name object per name, as a movie's constant pool gives them
    static readonly Name NumChildren = Name.Public("numChildren"), GetChildAt = Name.Public("getChildAt"), NameOf = Name.Public("name");
    static readonly Name[] Props = Labels.Select(l => Name.Public(l)).ToArray();

    sealed class World
    {
        public readonly Runtime Rt = new();
        public readonly List<AsContainer> Objects = new();
        readonly bool keep;
        public World(bool keep)
        {
            this.keep = keep;
            var layout = new JsonObject
            {
                ["movie"] = "t", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
                ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
            };
            var p = new Player(Rt, layout);
            Runtime.Current = Rt;
            Assert.That(p.Start(), Is.True);
            Add("flash.display.Sprite", null, "root");
        }

        public void Add(string cls, AsContainer to, string name)
        {
            Runtime.Current = Rt;
            var o = (AsContainer)Rt.GetClass(cls).Construct();
            Rt.SetProperty(o, NameOf, name);
            to?.addChild(o);
            Objects.Add(o);
        }

        void Before()
        {
            Runtime.Current = Rt;
            if (keep) return;
            foreach (var o in Objects) { o.Traits.Forget(); o.Class.InstanceTraits.Forget(); o.Class.Traits.Forget(); }
            Rt.ObjectClass.InstanceTraits.Forget();
        }

        /// <summary>What a read gives, in a form two movies can be compared by: an object is its place in the list.</summary>
        public string Try(Func<World, object> f)
        {
            Before();
            try { return Show(f(this)); }
            catch (Exception e) { return e.GetType().Name + ": " + e.Message; }
        }

        string Show(object v) => v switch
        {
            null => "null",
            AsContainer d when Objects.IndexOf(d) is >= 0 and var i => "#" + i,
            AsObject o => o.GetType().Name,
            _ => v.GetType().Name + " " + v,
        };

        /// <summary>The movies' own search: the first child by that name, each child's subtree before the next child.</summary>
        public object Search(object at, string name)
        {
            Before();
            int n = System.Convert.ToInt32(Rt.GetProperty(at, NumChildren));
            for (int i = 0; i < n; i++)
            {
                Before();
                var kid = Rt.CallProperty1(at, GetChildAt, i);
                if ((string)Rt.GetProperty(kid, NameOf) == name) return kid;
                if (Search(kid, name) is { } found) return found;
            }
            return null;
        }
    }

    [Test]
    public void EveryReadIsTheSameWithAndWithoutKeptAnswers()
    {
        var with = new World(true); var without = new World(false);
        var rnd = new Random(7);
        int hits = 0, misses = 0;

        void Both(Action<World> step) { step(with); step(without); }
        string Same(Func<World, object> read, string what)
        {
            string a = with.Try(read), b = without.Try(read);
            if (a != b) Assert.Fail($"{what}: kept {a}, plain {b}");
            return a;
        }

        for (int step = 0; step < 4000; step++)
        {
            int at = rnd.Next(with.Objects.Count), to = rnd.Next(with.Objects.Count);
            string label = Labels[rnd.Next(Labels.Length)];
            var prop = Props[rnd.Next(Props.Length)];
            switch (rnd.Next(9))
            {
                case 0 when with.Objects.Count < 60:
                    string cls = rnd.Next(2) == 0 ? "flash.display.MovieClip" : "flash.display.Sprite";
                    Both(w => w.Add(cls, w.Objects[at], label));
                    break;
                case 1: Same(w => { w.Rt.SetProperty(w.Objects[at], NameOf, label); return null; }, "rename"); break;
                case 2: Same(w => w.Objects[at].parent is AsContainer p ? p.removeChild(w.Objects[at]) : null, "remove"); break;
                case 3: Same(w => w.Objects[to].parent == null && to != 0 && at < to ? w.Objects[at].addChild(w.Objects[to]) : null, "put back"); break;
                case 4: Same(w => { w.Rt.SetProperty(w.Objects[at], prop, step); return null; }, "set " + prop.Local); break;
                case 5: Same(w => w.Rt.DeleteProperty(w.Objects[at], prop), "delete " + prop.Local); break;
                case 6 when step % 40 == 0: Both(w => w.Rt.DefineGlobal(label, step)); break;
            }
            Same(w => w.Rt.GetProperty(w.Objects[at], prop), "get " + prop.Local);
            Same(w => w.Rt.HasProperty(w.Objects[at], prop), "has " + prop.Local);
            Same(w => w.Rt.GetGlobal(label), "global " + label);
            if (Same(w => w.Search(w.Objects[0], label), "search " + label) == "null") misses++; else hits++;
        }
        Assert.That(hits, Is.GreaterThan(500));
        Assert.That(misses, Is.GreaterThan(100));
    }

    [Test]
    public void ADeletedDynamicPropertyIsGone()
    {
        var w = new World(true);
        w.Add("flash.display.MovieClip", w.Objects[0], "slot");
        var o = w.Objects[1];
        var note = Name.Public("note");
        for (int round = 0; round < 3; round++)
        {
            for (int i = 0; i < 40; i++) Assert.That(w.Rt.GetProperty(o, note), Is.SameAs(Rt.Undef));
            w.Rt.SetProperty(o, note, "here");
            for (int i = 0; i < 40; i++) Assert.That(w.Rt.GetProperty(o, note), Is.EqualTo("here"));
            Assert.That(w.Rt.DeleteProperty(o, note), Is.True);
        }
        Assert.That(w.Rt.HasProperty(o, note), Is.False);
    }

    [Test]
    public void ARenamedOrRemovedChildIsNotFoundByItsOldName()
    {
        var w = new World(true);
        var root = w.Objects[0];
        w.Add("flash.display.Sprite", root, "a");
        w.Add("flash.display.Sprite", w.Objects[1], "b");
        for (int i = 0; i < 40; i++) Assert.That(w.Search(root, "b"), Is.SameAs(w.Objects[2]));
        w.Rt.SetProperty(w.Objects[2], NameOf, "c");
        Assert.That(w.Search(root, "b"), Is.Null);
        Assert.That(w.Search(root, "c"), Is.SameAs(w.Objects[2]));
        w.Objects[1].removeChild(w.Objects[2]);
        Assert.That(w.Search(root, "c"), Is.Null);
    }
}
