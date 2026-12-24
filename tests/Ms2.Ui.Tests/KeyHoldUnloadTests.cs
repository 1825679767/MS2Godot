using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// A window that goes without its close gives its keys back. The client's layer counts (uicommon.cpp:1540-1682) are never cleared
/// by a map change, and each dialog gives its own layer back in its hide, so one forgotten layer keeps the pc still for good.
/// </summary>
[NonParallelizable]   // KeyInput.Shared and InputBlock.OwnStateFlags are process-wide
[DataFixture]
public class KeyHoldUnloadTests
{
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    KeyInputLayers saved;

    [SetUp] public void SetUp() { saved = KeyInput.Shared; KeyInput.Shared = new KeyInputLayers(); }
    [TearDown] public void TearDown() => KeyInput.Shared = saved;

    static (bool, bool, bool) Held => (KeyInput.Shared.MoveHeld, KeyInput.Shared.SkillBlocked, KeyInput.Shared.AttackHeld);

    sealed class Window : UiController
    {
        public readonly KeyLayerHold Keys = new(KeyLayerHold.MoveAndAttack, 0x1234);
        protected override KeyLayerHold KeyHold => Keys;
        public override string Movie => "test";
        protected override string EntityMethod => "test";
    }

    static UiHost Host(UiController c) => new(new Player(new Runtime(), new JsonObject { ["movie"] = "test" }), c, new UiModel(null));

    [TestCase(true)]
    [TestCase(false)]
    public void AMovieThatGoesWithoutACloseGivesTheKeysBack(bool unload)
    {
        var c = new Window();
        var h = Host(c);
        c.Keys.Take();
        Assert.That(Held, Is.EqualTo((true, false, true)));
        if (unload) h.Unload(); else h.Release();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    [Test]
    public void TheOldMovieOfAWindowThatHasANewOneLeavesTheKeysAlone()
    {
        var c = new Window();
        var old = Host(c);
        var now = Host(c);
        Assert.That(c.Host, Is.SameAs(now));
        c.Keys.Take();
        old.Unload();
        old.Release();
        Assert.That(Held, Is.EqualTo((true, false, true)));
        now.Unload();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    /// <summary>A window opened again before the old one closed: both have the same type id, and so the same member of the layer's set.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void AnOldWindowThatClosesLateLeavesTheNewOnesKeys(bool unload)
    {
        Window a = new(), b = new();
        var old = Host(a);
        var now = Host(b);
        a.Keys.Take();
        b.Keys.Take();
        if (unload) old.Unload(); else a.Keys.Give();
        Assert.That((Held, a.Keys.Held, b.Keys.Held), Is.EqualTo(((true, false, true), false, true)));
        a.Keys.Give();
        Assert.That(Held, Is.EqualTo((true, false, true)), "a second give-back frees nothing");
        now.Unload();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    /// <summary>The replaced window may never be told that it closed: the keys go back with the new one, whole.</summary>
    [Test]
    public void AWindowThatReplacesAnotherGivesItsKeysBackToo()
    {
        KeyLayerHold old = new(7, 0x1234), now = new(1, 0x1234), other = new(7, 0x4321);
        old.Take();
        now.Take();
        Assert.That((Held, old.Held, now.Held), Is.EqualTo(((true, true, true), false, true)));
        now.Give();
        Assert.That(Held, Is.EqualTo((false, false, false)));
        now.Take();
        other.Take();
        now.Give();
        Assert.That(Held, Is.EqualTo((true, true, true)), "another id's layer is its own");
        other.Give();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    [Test]
    public void AHoldTakesItsKeysAgainAfterEverythingWasGivenBack()
    {
        var hold = new KeyLayerHold(KeyLayerHold.MoveAndAttack, 0x1234);
        hold.Take();
        KeyInput.ReleaseAll();
        Assert.That((Held, hold.Held), Is.EqualTo(((false, false, false), false)));
        hold.Take();
        Assert.That(Held, Is.EqualTo((true, false, true)));
        hold.Give();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    [Test]
    public void AModalDialogOpenedAgainStaysTheModalOneWhenTheOldGoes()
    {
        var t = typeof(BillDialogController);
        var old = (ModalDialogController)RuntimeHelpers.GetUninitializedObject(t);
        var now = (ModalDialogController)RuntimeHelpers.GetUninitializedObject(t);
        old.SetEntityVisible(true);
        now.SetEntityVisible(true);
        old.GiveKeys();
        Assert.That((Held, ModalDialogController.IsModalDialogShown), Is.EqualTo(((true, false, true), true)));
        now.GiveKeys();
        Assert.That((Held, ModalDialogController.IsModalDialogShown), Is.EqualTo(((false, false, false), false)));
    }

    [Test]
    public void EveryControllerWithAKeyHoldGivesItBackWithItsMovie()
    {
        var seen = new List<string>();
        foreach (var t in typeof(UiController).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(UiController).IsAssignableFrom(t)))
        {
            var holds = new List<FieldInfo>();
            for (var b = t; b != null && b != typeof(UiController); b = b.BaseType)
                holds.AddRange(b.GetFields(Fields | BindingFlags.DeclaredOnly).Where(f => f.FieldType == typeof(KeyLayerHold)));
            if (holds.Count == 0) continue;
            var c = (UiController)RuntimeHelpers.GetUninitializedObject(t);
            int layer = 1;
            foreach (var f in holds) { var hold = new KeyLayerHold(7, layer++); f.SetValue(c, hold); hold.Take(); }
            c.GiveKeys();
            Assert.That(Held, Is.EqualTo((false, false, false)), t.Name + ": KeyHold is not its hold");
            c.GiveKeys();
            seen.Add(t.Name);
        }
        TestContext.WriteLine(string.Join(", ", seen));
        Assert.That(seen.Count, Is.GreaterThanOrEqualTo(14));
    }

    [Test]
    public void EveryModalDialogGivesItsKeysBackWithItsMovie()
    {
        foreach (var t in typeof(UiController).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(ModalDialogController).IsAssignableFrom(t)))
        {
            var c = (ModalDialogController)RuntimeHelpers.GetUninitializedObject(t);
            c.SetEntityVisible(true);
            Assert.That(Held, Is.EqualTo((true, false, true)), t.Name);
            c.GiveKeys();
            Assert.That((Held, ModalDialogController.IsModalDialogShown), Is.EqualTo(((false, false, false), false)), t.Name);
        }
    }

    [Test, GameData]
    public void OptionsWhoseMovieGoesInAKeyEditGiveTheMoveKeysBack()
    {
        var (h, _) = GameOptionTests.Load(0);
        KeyInput.Move(false, GameOptionController.KeyEditLayer);   // a key cell waits for its key (FUN_141901390(0, 0x4ef3))
        h.Unload();
        Assert.That(Held, Is.EqualTo((false, false, false)));
    }

    /// <summary>A layer taken with a bare call has no owner that gives it back. These have their own: the windows through
    /// <see cref="UiController.GiveKeys"/>, the cut scene and the cinematic through their stop.</summary>
    static readonly string[] BareCallers =
    {
        "GameOptionController.cs", "GameOptionHost.cs", "MessageBoxController.cs", "CutSceneMovie.cs", "CutSceneCinematic.cs",
    };

    [Test]
    public void NoOtherCodeTakesALayerWithoutAHold()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "game"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "repo root with game/ not found");
        var call = new Regex(@"KeyInput\.(Shared\.)?(Move|Skill|Attack|MoveAndSkill|MoveAndAttack|Channels)\(");
        var found = new[] { "game/ui", "game/scripts", "game/net", "src/Ms2.Ui" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(dir!.FullName, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains("/obj/") && !f.Contains("/bin/"))
            .Where(f => File.ReadLines(f).Any(l => call.IsMatch(l) && !l.TrimStart().StartsWith("//")))
            .Select(Path.GetFileName).Where(f => f is not ("KeyLayerHold.cs" or "KeyInputLayers.cs")).Distinct().ToList();
        Assert.That(found.Except(BareCallers), Is.Empty, "take the keys with a KeyLayerHold and name it in KeyHold");
    }
}
