using System;
using System.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>The live harness step grammar (HarnessSteps): which steps run among the field moves, and how the place, sysshop,
/// displayimage and trigger steps parse and build their packet.</summary>
public class HarnessStepsTests
{
    [TestCase("combat:interact:10000464")]
    [TestCase("interact:10000464")]
    [TestCase("place:100 200 300")]
    [TestCase("sysshop:9")]
    [TestCase("displayimage:<a name=\"x\"/>")]
    [TestCase("trigger:camera:first:1")]
    [TestCase("labx:trade:Someone")]
    [TestCase("chanx:other:kept")]
    [TestCase("reactable:5")]
    [TestCase("telescope:1")]
    [TestCase("learningauto:off")]
    [TestCase("skipscene")]
    [TestCase("mobs:30:2")]
    [TestCase("skipscene:4:6")]
    [TestCase("equip:15400293:1:--limit-break 80")]
    [TestCase("trigger:summary:20003314:show")]
    [TestCase("dismantle:20000680")]
    [TestCase("guidesummary:gone")]
    [TestCase("breakrun:break:3")]
    [TestCase("feel:rope:on")]
    [TestCase("feel:void:off")]
    public void ObjectStepsRunAmongMoves(string step) => Assert.That(HarnessSteps.RunsAmongMoves(step), Is.True);

    [TestCase("warp:2000062")]
    [TestCase("dungeon:23048003")]
    [TestCase("portal:any")]
    [TestCase("chat:/kill all")]
    [TestCase("~5")]
    [TestCase("mark:a")]
    [TestCase("equip:15400293")]
    [TestCase("equip:15400293:5")]
    [TestCase("feel:-2250:0:2850:-2250:0:2:300:-")]      // the moves' own feel step: a run with a jump
    public void FieldMovesAreNotCombatSteps(string step) => Assert.That(HarnessSteps.RunsAmongMoves(step), Is.False);

    [Test]
    public void CombatListIsUnwrapped()
    {
        Assert.That(HarnessSteps.CombatSteps("combat:interact:1,keys:2"), Is.EqualTo("interact:1,keys:2"));
        Assert.That(HarnessSteps.CombatSteps("interact:1"), Is.EqualTo("interact:1"));
    }

    [Test]
    public void PlaceMakesTheForcedCoordLine()
    {
        Assert.That(HarnessSteps.PlaceLine("100 200 300.5"), Is.EqualTo("/coord 100 200 300.5 --force"));
        Assert.That(HarnessSteps.PlaceLine("100,200,300"), Is.EqualTo("/coord 100 200 300 --force"));
        Assert.That(HarnessSteps.PlaceLine("~ ~ ~+500"), Is.EqualTo("/coord ~ ~ ~+500 --force"));
        Assert.That(HarnessSteps.PlaceLine("-75 0 12"), Is.EqualTo("/coord -75 0 12 --force"));
        Assert.That(HarnessSteps.PlaceLine("1 2"), Is.Null);
        Assert.That(HarnessSteps.PlaceLine("a b c"), Is.Null);
        Assert.That(HarnessSteps.PlaceLine("1 2 3 4"), Is.Null);
        Assert.That(HarnessSteps.PlaceLine("1 2 3; /quit"), Is.Null);
    }

    [Test]
    public void PlacePointIsAbsoluteOnly()
    {
        Assert.That(HarnessSteps.PlacePoint("1.5 -2 3"), Is.EqualTo((1.5f, -2f, 3f)));
        Assert.That(HarnessSteps.PlacePoint("~ 2 3"), Is.Null);
        Assert.That(HarnessSteps.PlacePoint("x y z"), Is.Null);
    }

    [Test]
    public void SysShopTabAndClose()
    {
        Assert.That(HarnessSteps.SysShop("9"), Is.EqualTo((9, false)));
        Assert.That(HarnessSteps.SysShop("9:close"), Is.EqualTo((9, true)));
        Assert.That(HarnessSteps.SysShop("x"), Is.Null);
        Assert.That(HarnessSteps.SysShop("-1"), Is.Null);
        Assert.That(HarnessSteps.SysShop("9:open"), Is.Null);
    }

    [Test]
    public void DisplayImageTakesXmlWithEscapedSeparators()
    {
        var d = HarnessSteps.DisplayImage("<r name=\"Guild\" rank=\"3\" score=\"1%2C000\"/>");
        Assert.That(d, Is.Not.Null);
        Assert.That(d.Value.Name, Is.EqualTo(""));
        Assert.That(d.Value.Xml, Is.EqualTo("<r name=\"Guild\" rank=\"3\" score=\"1,000\"/>"));
        var named = HarnessSteps.DisplayImage("Flag01=<r name=\"G\"/>");
        Assert.That(named!.Value.Name, Is.EqualTo("Flag01"));
        Assert.That(named.Value.Xml, Is.EqualTo("<r name=\"G\"/>"));
        Assert.That(HarnessSteps.DisplayImage("no xml here"), Is.Null);
        Assert.That(HarnessSteps.DisplayImage(" "), Is.Null);
        Assert.That(HarnessSteps.DisplayImage("junk<r/>"), Is.Null);
    }

    [Test]
    public void DisplayImageNameCanPickTheDisplayType()
    {
        Assert.That(HarnessSteps.DisplayType("type1"), Is.EqualTo(1));
        Assert.That(HarnessSteps.DisplayType("type5"), Is.EqualTo(5));
        Assert.That(HarnessSteps.DisplayType("type6"), Is.Null);
        Assert.That(HarnessSteps.DisplayType("type"), Is.Null);
        Assert.That(HarnessSteps.DisplayType("Flag01"), Is.Null);
        Assert.That(HarnessSteps.DisplayImage("type1=<r name=\"G\"/>")!.Value.Name, Is.EqualTo("type1"));
    }

    [Test]
    public void EquipStepItemLineCarriesTheOptions()
    {
        Assert.That(HarnessSteps.ItemLine(15400293, ""), Is.EqualTo("/item 15400293"));
        Assert.That(HarnessSteps.ItemLine(15400293, "--limit-break 30"), Is.EqualTo("/item 15400293 --limit-break 30"));
        Assert.That(HarnessSteps.ItemLine(1, " --enchant 15 "), Is.EqualTo("/item 1 --enchant 15"));
    }

    static TriggerObjectKind? KindOf(int id) => id switch { 7 => TriggerObjectKind.Camera, 8 => TriggerObjectKind.Actor, _ => null };

    [Test]
    public void CameraTriggerBodyReadsBackThroughTheClientReader()
    {
        var body = HarnessSteps.TriggerBody("camera:7:1", _ => 0);
        var events = TriggerObjects.Read(new ByteReader(body), KindOf, out byte type);
        Assert.That(type, Is.EqualTo(TriggerObjects.Update));
        Assert.That(events, Has.Count.EqualTo(1));
        Assert.That((events[0].Id, events[0].Kind, events[0].Known, events[0].Flag), Is.EqualTo((7, TriggerObjectKind.Camera, true, (byte)1)));
        var off = TriggerObjects.Read(new ByteReader(HarnessSteps.TriggerBody("camera:7:0", _ => 0)), KindOf, out _);
        Assert.That(off[0].Flag, Is.EqualTo((byte)0));
    }

    /// <summary>The summary kind is a Ui packet (KMS type 9, GMS2 wire 8) the client reader takes back: show carries the text id
    /// (the id when none is named) and the duration, hide only the id.</summary>
    [Test]
    public void GuideSummaryBodyReadsBackThroughTheUiReader()
    {
        var r = new ByteReader(HarnessSteps.TriggerBody("summary:20003314:show", _ => 0));
        Assert.That(r.ReadByte(), Is.EqualTo(TriggerObjects.Ui));
        var show = TriggerObjects.ReadUi(r);
        Assert.That((show.Sub, show.Id, show.Value, show.Duration), Is.EqualTo((TriggerObjects.UiShowSummary, 20003314, 20003314, 0)));
        var timed = TriggerObjects.ReadUi(new ByteReader(HarnessSteps.TriggerBody("summary:5:show:6:3000", _ => 0)[1..]));
        Assert.That((timed.Id, timed.Value, timed.Duration), Is.EqualTo((5, 6, 3000)));
        r = new ByteReader(HarnessSteps.TriggerBody("summary:5:hide", _ => 0));
        Assert.That(r.ReadByte(), Is.EqualTo(TriggerObjects.Ui));
        var hide = TriggerObjects.ReadUi(r);
        Assert.That((hide.Sub, hide.Id, r.Available), Is.EqualTo((TriggerObjects.UiHideSummary, 5, 0)));
        byte wire = HarnessSteps.TriggerBody("summary:5:show", _ => 0, gms2: true)[0];
        Assert.That(TriggerObjects.ClientType(wire, ProtocolProfile.Gms2), Is.EqualTo(TriggerObjects.Ui));
    }

    [Test]
    public void FirstIdIsResolvedByTheCaller()
    {
        string asked = null;
        var body = HarnessSteps.TriggerBody("camera:first:1", k => { asked = k; return 7; });
        Assert.That(asked, Is.EqualTo("camera"));
        Assert.That(TriggerObjects.Read(new ByteReader(body), KindOf)[0].Id, Is.EqualTo(7));
    }

    [Test]
    public void ActorTriggerBodyCarriesShowAndAnimation()
    {
        var body = HarnessSteps.TriggerBody("actor:8:1:Open_A", _ => 0);
        var e = TriggerObjects.Read(new ByteReader(body), KindOf)[0];
        Assert.That((e.Id, e.Kind, e.Show, e.Text), Is.EqualTo((8, TriggerObjectKind.Actor, true, "Open_A")));
        var hidden = TriggerObjects.Read(new ByteReader(HarnessSteps.TriggerBody("actor:8:0", _ => 0)), KindOf)[0];
        Assert.That((hidden.Show, hidden.Text), Is.EqualTo((false, "")));
    }

    [Test]
    public void CameraListBodyIsTheType5Packet()
    {
        var body = HarnessSteps.TriggerBody("cameras:7;9:1", _ => 0);
        var r = new ByteReader(body);
        Assert.That(r.ReadByte(), Is.EqualTo(TriggerObjects.CameraObjects));
        var (ids, end) = TriggerObjects.ReadCameraObjects(r);
        Assert.That(ids, Is.EqualTo(new[] { 7, 9 }));
        Assert.That(end, Is.True);
    }

    [TestCase("camera:7:off", (byte)0)]
    [TestCase("camera:7:on", (byte)1)]
    [TestCase("camera:7:0", (byte)0)]
    public void CameraTriggerOnOffWords(string step, byte flag) =>
        Assert.That(TriggerObjects.Read(new ByteReader(HarnessSteps.TriggerBody(step, _ => 0)), KindOf)[0].Flag, Is.EqualTo(flag));

    [Test]
    public void ActorHideWordHides()
    {
        Assert.That(TriggerObjects.Read(new ByteReader(HarnessSteps.TriggerBody("actor:8:hide", _ => 0)), KindOf)[0].Show, Is.False);
        Assert.That(TriggerObjects.Read(new ByteReader(HarnessSteps.TriggerBody("actor:8:show", _ => 0)), KindOf)[0].Show, Is.True);
        var (_, end) = TriggerObjects.ReadCameraObjects(SkipType(HarnessSteps.TriggerBody("cameras:7:end", _ => 0)));
        Assert.That(end, Is.True);
    }

    static ByteReader SkipType(byte[] body) { var r = new ByteReader(body); r.ReadByte(); return r; }

    [Test]
    public void EscapesAndRelativePartsParse()
    {
        Assert.That(HarnessSteps.Decode("a%7Cb%2Cc%25d"), Is.EqualTo("a|b,c%d"));
        Assert.That(HarnessSteps.Decode("%252C"), Is.EqualTo("%2C"));
        Assert.That(HarnessSteps.PlaceLine("~5 ~-2.5 ~"), Is.EqualTo("/coord ~5 ~-2.5 ~ --force"));
        Assert.That(HarnessSteps.PlaceLine("~x 0 0"), Is.Null);
        Assert.That(HarnessSteps.PlacePoint("~5 0 0"), Is.Null);
    }

    [Test]
    public void BadTriggerStepsParseToNull()
    {
        Assert.That(HarnessSteps.TriggerBody("camera:7", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("camera:7:maybe", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("camera:99999999999:1", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("cameras:7;99999999999:end", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("camera", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("door:1:1", _ => 0), Is.Null);
        Assert.That(HarnessSteps.TriggerBody("camera:x:1", _ => 0), Is.Null);
    }

    [Test]
    public void KillStepParsesAnIdAnyOrBoss()
    {
        var K = HarnessSteps.KillPick.Id;
        Assert.That(HarnessSteps.Kill("kill:24000409"), Is.EqualTo(new HarnessSteps.KillStep(K, 24000409, 1)));
        Assert.That(HarnessSteps.Kill("kill:24000409:3"), Is.EqualTo(new HarnessSteps.KillStep(K, 24000409, 3)));
        // any attackable npc: the step used to throw on "any" before its try and ended the run in silence
        Assert.That(HarnessSteps.Kill("kill:any"), Is.EqualTo(new HarnessSteps.KillStep(HarnessSteps.KillPick.Any, 0, 1)));
        Assert.That(HarnessSteps.Kill("kill:any:2"), Is.EqualTo(new HarnessSteps.KillStep(HarnessSteps.KillPick.Any, 0, 2)));
        Assert.That(HarnessSteps.Kill("kill:boss"), Is.EqualTo(new HarnessSteps.KillStep(HarnessSteps.KillPick.Boss, 0, 1)));
        Assert.That(HarnessSteps.Kill("kill:boss:2"), Is.EqualTo(new HarnessSteps.KillStep(HarnessSteps.KillPick.Boss, 0, 2)));
        Assert.That(HarnessSteps.Kill("kill:1:0"), Is.Null);
        Assert.That(HarnessSteps.Kill("kill:0"), Is.Null);
        Assert.That(HarnessSteps.Kill("kill:-5"), Is.Null);
        Assert.That(HarnessSteps.Kill("kill:x"), Is.Null);
        Assert.That(HarnessSteps.Kill("kill:"), Is.Null);
        Assert.That(HarnessSteps.Kill("kill:1:2:3"), Is.Null);
        Assert.That(HarnessSteps.Kill("killcount:3"), Is.Null);
    }

    [Test]
    public void TameStepParsesTheItemThePetAndTheUses()
    {
        Assert.That(HarnessSteps.Tame("tame:63000000"), Is.EqualTo(new HarnessSteps.TameStep(63000000, 0, false, 12)));
        Assert.That(HarnessSteps.Tame("tame:63000000:any"), Is.EqualTo(new HarnessSteps.TameStep(63000000, 0, false, 12)));
        Assert.That(HarnessSteps.Tame("tame:63100000:tamed:3"), Is.EqualTo(new HarnessSteps.TameStep(63100000, 0, true, 3)));
        Assert.That(HarnessSteps.Tame("tame:63000000:61000002"), Is.EqualTo(new HarnessSteps.TameStep(63000000, 61000002, false, 12)));
        Assert.That(HarnessSteps.Tame("tame:63000000:any:20"), Is.EqualTo(new HarnessSteps.TameStep(63000000, 0, false, 20)));
        Assert.That(HarnessSteps.Tame("tame:"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:0"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:x"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:63000000:0"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:63000000:wild"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:63000000:any:0"), Is.Null);
        Assert.That(HarnessSteps.Tame("tame:63000000:any:1:2"), Is.Null);
        Assert.That(HarnessSteps.Tame("tamex:63000000"), Is.Null);
    }

    sealed record FieldPet(int Row, int Owner, bool AtMax, float Dist);

    static FieldPet TamePick(string step, params FieldPet[] npcs) =>
        HarnessSteps.TameTarget(HarnessSteps.Tame(step).Value, npcs, n => n.Row, n => n.Owner, n => n.AtMax, n => n.Dist);

    [Test]
    public void TameTargetIsTheNearestWildPetOfTheStep()
    {
        var npc = new FieldPet(21000001, -1, false, 1);       // an npc, not a pet
        var owned = new FieldPet(61000002, 1234, false, 2);   // a summoned pet with its owner
        var pacified = new FieldPet(61000002, 0, true, 3);    // fed to the maximum: the trap's pet, never the candy's
        var far = new FieldPet(61000002, 0, false, 50);
        var near = new FieldPet(61000002, 0, false, 10);
        var other = new FieldPet(61000005, 0, false, 5);
        Assert.That(TamePick("tame:63000000:61000002", npc, owned, pacified, far, near, other), Is.SameAs(near));
        Assert.That(TamePick("tame:63000000", npc, owned, pacified, far, near, other), Is.SameAs(other));
        Assert.That(TamePick("tame:63100000:tamed", npc, owned, pacified, far, near, other), Is.SameAs(pacified));
        Assert.That(TamePick("tame:63100000:tamed", far, near), Is.Null);
        Assert.That(TamePick("tame:63000000", npc, owned), Is.Null);
        Assert.That(TamePick("tame:63000000:61000009", far, near), Is.Null);
    }

    [Test]
    public void TrapStandoffIsPastThePetsTrapArea()
    {
        // the pet at (0, 0), the player 8 away along x: the thrower goes back along x to the area (150) plus the margin
        var (x, z) = HarnessSteps.TrapStandoff(0, 0, 8, 0, 150, 100);
        Assert.That(x, Is.EqualTo(250).Within(1e-3));
        Assert.That(z, Is.EqualTo(0).Within(1e-3));
        // past the area from a diagonal, whatever the side
        (x, z) = HarnessSteps.TrapStandoff(100, 100, 97, 96, 300, 50);
        Assert.That(MathF.Sqrt((x - 100) * (x - 100) + (z - 100) * (z - 100)), Is.EqualTo(350).Within(1e-3));
        Assert.That(x < 100 && z < 100, Is.True);
        // on the pet's spot: still past the area
        (x, z) = HarnessSteps.TrapStandoff(5, 5, 5, 5, 150, 100);
        Assert.That(MathF.Sqrt((x - 5) * (x - 5) + (z - 5) * (z - 5)), Is.EqualTo(250).Within(1e-3));
    }

    sealed record Npc(int Row, bool Attackable, bool Boss, float Dist);

    static Npc Pick(string step, params Npc[] npcs) =>
        HarnessSteps.KillTarget(HarnessSteps.Kill(step).Value, npcs, n => n.Row, n => n.Attackable, n => n.Boss, n => n.Dist);

    [Test]
    public void KillAnyTakesTheNearestNonBossBeforeABoss()
    {
        var boss = new Npc(23500005, true, true, 100);
        var far = new Npc(23000001, true, false, 900);
        var near = new Npc(23000002, true, false, 400);
        var talk = new Npc(11000001, false, false, 10);
        // the boss stands nearest, but a first fight goes to a wave mob: the nearest attackable non-boss
        Assert.That(Pick("kill:any", boss, far, near, talk), Is.SameAs(near));
        Assert.That(Pick("kill:any", near, far, boss), Is.SameAs(near));
        // only the boss is left: any takes it
        Assert.That(Pick("kill:any", talk, boss), Is.SameAs(boss));
        // nothing attackable: none
        Assert.That(Pick("kill:any", talk), Is.Null);
    }

    [Test]
    public void KillBossAndKillIdStillReachTheBoss()
    {
        var boss = new Npc(23500005, true, true, 900);
        var boss2 = new Npc(23500006, true, true, 300);
        var mob = new Npc(23000002, true, false, 100);
        var talk = new Npc(11000001, false, false, 10);
        Assert.That(Pick("kill:boss", mob, boss, boss2, talk), Is.SameAs(boss2));
        Assert.That(Pick("kill:boss", mob, talk), Is.Null);
        Assert.That(Pick("kill:23500005", mob, boss, boss2), Is.SameAs(boss));
        // an id names the row, attackable or not (a talk npc of that id is still the one asked for)
        Assert.That(Pick("kill:11000001", mob, talk), Is.SameAs(talk));
    }

    [Test]
    public void BoxAllStepParses()
    {
        Assert.That(HarnessSteps.BoxAll("box:all"), Is.EqualTo(4));
        Assert.That(HarnessSteps.BoxAll("box:all:10"), Is.EqualTo(10));
        Assert.That(HarnessSteps.BoxAll("box:all:0"), Is.Null);
        Assert.That(HarnessSteps.BoxAll("box:all:x"), Is.Null);
        Assert.That(HarnessSteps.BoxAll("box:all:1:2"), Is.Null);
        Assert.That(HarnessSteps.BoxAll("box:allx"), Is.Null);
        Assert.That(HarnessSteps.BoxAll("box:3"), Is.Null);
    }

    [TestCase("mobsx")]
    [TestCase("skipscenes")]
    public void ALongerWordIsNoMovesStep(string step) => Assert.That(HarnessSteps.RunsAmongMoves(step), Is.False);

    [Test]
    public void SkipSceneStepParses()
    {
        Assert.That(HarnessSteps.SkipScene("skipscene"), Is.EqualTo((12, 8)));
        Assert.That(HarnessSteps.SkipScene("skipscene:3"), Is.EqualTo((3, 8)));
        Assert.That(HarnessSteps.SkipScene("skipscene:3:20"), Is.EqualTo((3, 20)));
        Assert.That(HarnessSteps.SkipScene("skipscene:0"), Is.Null);
        Assert.That(HarnessSteps.SkipScene("skipscene:x"), Is.Null);
        Assert.That(HarnessSteps.SkipScene("skipscene:1:2:3"), Is.Null);
        Assert.That(HarnessSteps.SkipScene("skipsceneX"), Is.Null);
        Assert.That(HarnessSteps.SkipScene("esc:1"), Is.Null);
    }

    static HarnessSteps.KillFacts Facts(bool died = false, bool field = false, bool pcDead = false, int presses = 20, int casts = 20, int disabled = 0,
        int invuln = 0, int far = 0, int numbers = 0, long hp0 = 1000, long hp1 = 1000, bool timeout = false) =>
        new(died, field, pcDead, presses, casts, disabled, invuln, far, numbers, hp0, hp1, timeout);

    [Test]
    public void KillWhyNamesTheCauseOfAnAliveTarget()
    {
        Assert.That(HarnessSteps.KillWhy(Facts(died: true)), Is.EqualTo("died"));
        Assert.That(HarnessSteps.KillWhy(Facts(field: true)), Does.Contain("field changed"));
        Assert.That(HarnessSteps.KillWhy(Facts(pcDead: true)), Does.Contain("pc disabled"));
        Assert.That(HarnessSteps.KillWhy(Facts(casts: 0, disabled: 5)), Does.Contain("pc disabled: stunned, knocked down or dead for 5 of 20"));
        Assert.That(HarnessSteps.KillWhy(Facts(casts: 0)), Does.Contain("no cast went out"));
        Assert.That(HarnessSteps.KillWhy(Facts(invuln: 12)), Does.Contain("boss invulnerable").And.Contain("12 of them"));
        Assert.That(HarnessSteps.KillWhy(Facts(far: 8)), Does.Contain("out of reach"));
        Assert.That(HarnessSteps.KillWhy(Facts()), Does.Contain("no damage number"));
        Assert.That(HarnessSteps.KillWhy(Facts(numbers: 30, hp0: 1000, hp1: 1000)), Does.Contain("hp did not fall"));
        Assert.That(HarnessSteps.KillWhy(Facts(numbers: 30, hp0: 1000, hp1: 400)), Does.Contain("press limit").And.Contain("hp 1000 to 400"));
        Assert.That(HarnessSteps.KillWhy(Facts(numbers: 30, hp0: 1000, hp1: 400, timeout: true)), Does.Contain("time limit"));
    }

    [Test]
    public void KillWhyPutsThePcBeforeTheTarget()
    {
        // a stunned pc whose target is also invulnerable is the pc's cause first: nothing was cast at all
        Assert.That(HarnessSteps.KillWhy(Facts(casts: 0, disabled: 3, invuln: 3)), Does.StartWith("pc disabled"));
    }

    [Test]
    public void MobsStepParses()
    {
        Assert.That(HarnessSteps.Mobs("mobs"), Is.EqualTo((20, 1)));
        Assert.That(HarnessSteps.Mobs("mobs:45"), Is.EqualTo((45, 1)));
        Assert.That(HarnessSteps.Mobs("mobs:45:3"), Is.EqualTo((45, 3)));
        Assert.That(HarnessSteps.Mobs("mobs:x"), Is.Null);
        Assert.That(HarnessSteps.Mobs("mobs:1:2:3"), Is.Null);
        Assert.That(HarnessSteps.Mobs("mobsx"), Is.Null);
        Assert.That(HarnessSteps.Mobs("mobloot:1"), Is.Null);
    }
}
