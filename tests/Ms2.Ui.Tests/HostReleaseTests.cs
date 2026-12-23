using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The client keeps a dialog object across its close (CUIService's m_mapDlg) while OnEndClose unloads its swf
/// (uidialog.cpp:893, UISwfEntity::Unload, uiswfentity.cpp:241-248, m_30 = 0); the next open loads a fresh one
/// (vfunc_65, uidialog.cpp:563). A host released after its unload so keeps its controller and model but no part of the
/// movie: the player and its runtime can be collected while the controller is held, and the movie calls a kept
/// controller still makes do nothing, as a call on an empty GFx value does.
/// </summary>
[TestFixture]
public class HostReleaseTests
{
    sealed class Dlg : UiController
    {
        public int Unloads;
        public Dlg() => MarkOpen();
        public override string Movie => "test";
        protected override string EntityMethod => "test";
        protected override bool TweenEnabled => false;
        public override void SaveTransform() { }
        protected internal override void OnUnload() => Unloads++;
    }

    // the movie's objects stay in this frame: the test keeps only the host, the controller and weak references
    [MethodImpl(MethodImplOptions.NoInlining)]
    static (UiHost host, Dlg c, WeakReference player, WeakReference rt) Rig()
    {
        var rt = new Runtime();
        var p = new Player(rt, new JsonObject
        {
            ["movie"] = "test", ["stage"] = new JsonObject { ["width"] = 800, ["height"] = 600 },
            ["symbols"] = new JsonObject(), ["root"] = new JsonObject { ["frames"] = 1 },
        });
        var c = new Dlg();
        var h = new UiHost(p, c, new UiModel(GameTables.Empty));
        var o = h.Obj(("a", 1));
        h.Entity = o;
        Assert.That(h.Get(o, "a"), Is.EqualTo(1), "a loaded host reads the movie");
        h.Cursor = CursorDelegate.Listen(p);   // as Start does for a dialog; it holds the player
        return (h, c, new WeakReference(p), new WeakReference(rt));
    }

    static void Collect()
    {
        for (int i = 0; i < 3; i++) { GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
    }

    [Test]
    public void AReleasedHostKeepsItsControllerButNotTheMovie()
    {
        var (h, c, player, rt) = Rig();
        h.Unload();
        h.Release();
        Collect();
        Assert.That(c.Host, Is.SameAs(h), "the kept controller keeps its host");
        Assert.That((h.Player, h.RT, h.Entity, h.Cursor), Is.EqualTo(((Player)null, (Runtime)null, (AsObject)null, (CursorDelegate)null)));
        Assert.That(player.IsAlive, Is.False, "the closed movie's player is collected");
        Assert.That(rt.IsAlive, Is.False, "and its runtime");
        h.Release();   // a second release does nothing
    }

    [Test]
    public void TheMovieCallsOfAReleasedHostDoNothing()
    {
        var (h, _, _, _) = Rig();
        h.Unload();
        h.Release();
        var target = new AsObject(null);
        Assert.Multiple(() =>
        {
            Assert.That(h.Invoke("x", 1), Is.Null);
            Assert.That(h.Invoke(target, "x", 1), Is.Null);
            Assert.That(h.Has(target, "x"), Is.False);
            Assert.That(h.Get(target, "x"), Is.Null);
            Assert.That(h.Child("x", target), Is.Null);
            Assert.That(() => h.Set(target, "x", 1), Throws.Nothing);
            Assert.That(() => h.SetVisible(target, false), Throws.Nothing);
            Assert.That(() => h.Align(target, 0, 0, 0, 10, 10), Throws.Nothing);
            Assert.That(h.FindNamed("x"), Is.Null);
            Assert.That(h.SetChildText("x", "t"), Is.False);
            Assert.That(() => h.Push("x"), Throws.Nothing);
            Assert.That(() => h.DestroyOwnedTooltips(), Throws.Nothing);
            Assert.That(h.Obj(("a", 1)), Is.Not.Null, "a value object with no movie class");
            Assert.That(h.ToAs(new[] { 1, 2 }), Is.InstanceOf<AsArray>());
            Assert.That(h.ToAs(new Func<object[], object>(_ => null)), Is.Null, "no movie: no function");
        });
    }

    [Test]
    public void AnUnloadAfterTheReleaseDoesNothing()
    {
        var (h, c, _, _) = Rig();
        h.Unload();
        h.Release();
        Assert.That(() => h.Unload(), Throws.Nothing, "a handler that unloads a dialog another route already freed");
        Assert.That(c.Unloads, Is.EqualTo(1), "the unload hook ran once");
    }

    [Test]
    public void AMovieReleasedWithoutAnUnloadRunsTheHookOnceOnItsLaterUnload()
    {
        var (h, c, _, _) = Rig();
        h.Release();   // freed without a close (a scene change)
        Assert.That(() => h.Unload(), Throws.Nothing);
        Assert.That((c.Unloads, h.Entity), Is.EqualTo((1, (AsObject)null)), "the hook ran once and the entity is gone");
        h.Unload();
        Assert.That(c.Unloads, Is.EqualTo(1), "once per load");
    }
}
