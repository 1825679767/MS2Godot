using System.Numerics;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// <see cref="FunctionCubes"/>: CFunctionCubeService (functioncubeobject.cpp:2383-2720) over the placed cubes of
/// <see cref="CubeCellMap"/>, with the FunctionCube packets as both servers' FunctionCubePacket writers build them (an
/// InteractCube record is unicode id, i32 state, then the nurturing pet fields for a nest; then u8, 0 Add or 1 Update).
/// </summary>
[DataFixture]
public class FunctionCubesTests
{
    static ObjectData Obj(string attrs, string inner = "") =>
        ObjectData.Parse(XDocument.Parse($"<ms2><FunctionCube {attrs}>{inner}</FunctionCube></ms2>"), 1);

    // a kfm switch: Idle_A still, Dead_A on, the move into on is On_A; the move into off has no sequence
    static readonly ObjectData Switch = Obj("UseKfm=\"1\" ControlType=\"Switch\" StateChangeAction=\"ActionKey\" DefaultState=\"0\" " +
        "ZeroSeq=\"Idle_A\" FirstSeq=\"Dead_A\" FirstIngSeq=\"On_A\" ZeroEffect=\"snd0\" FirstIngEffect=\"snd4\"");
    static readonly ObjectData Bank = Obj("UseKfm=\"1\" ControlType=\"FunctionUI\" UseUiFunction=\"bank\" StateChangeAction=\"ActionKey\" DefaultState=\"0\"");
    static readonly ObjectData Chair = Obj("ControlType=\"Ride\" StateChangeAction=\"ActionKey\"", "<firstPCAnimation firstAnimation=\"Sit_A\"/>");
    static readonly ObjectData Web = Obj("ControlType=\"OpenWeb\" StateChangeAction=\"ActionKey\"", "<openWeb webURL=\"http://x\" opentype=\"0\"/>");
    static readonly ObjectData Nest = Obj("ControlType=\"Nurturing\"");

    const int Key = 0x010203;
    static readonly Vector3 At = new(3 * 150, 2 * 150, 1 * 150);

    static FunctionCubes.Cube Place(FunctionCubes t, ObjectData o, int subtype = 5, int key = Key) =>
        t.Place(key, subtype, o, 50100001, 0, At);

    static byte[] Bytes(Action<ByteWriter> write)
    {
        var w = new ByteWriter();
        write(w);
        return w.Buffer.AsSpan(0, w.Length).ToArray();
    }

    // FunctionCubePacket.WriteFunctionCube / SendCubes (both servers): mode, [count], id, state, [nest], u8
    static FunctionCubeReply Reply(ProtocolProfile profile, FunctionCubes t, Action<ByteWriter> write) =>
        FunctionCubeReply.Read(new ByteReader(Bytes(write)), profile, t.IsNurturing, t.Has);

    static FunctionCubeReply Update(FunctionCubes t, string id, int state, byte addOrUpdate, ProtocolProfile profile = null) =>
        Reply(profile ?? ProtocolProfile.Kms2525, t, w => { w.WriteByte(3); w.WriteUnicodeString(id); w.WriteInt(state); w.WriteByte(addOrUpdate); });

    static void Set(FunctionCubes t, FunctionCubeReply r) => t.Apply(r, 0);

    // FunctionCubePacket.UseFurniture: mode (KMS 6, GMS2 5), i64 character, unicode id, bool InUse
    static FunctionCubeReply Use(FunctionCubes t, long owner, string id, bool inUse, ProtocolProfile profile = null)
    {
        profile ??= ProtocolProfile.Kms2525;
        return Reply(profile, t, w => { w.WriteByte((byte)(profile.IsGms2 ? 5 : 6)); w.WriteLong(owner); w.WriteUnicodeString(id); w.WriteBool(inUse); });
    }

    [TestCase(3, 1)] [TestCase(4, 2)] [TestCase(5, 4)] [TestCase(6, 4)] [TestCase(7, 4)] [TestCase(1, 0)] [TestCase(8, 0)]
    public void TheObjectCodeIsTheSubtypes(int subtype, int code) => Assert.That(FunctionCubes.ObjCodeOf(subtype), Is.EqualTo(code));

    [Test]
    public void APlacedCubeIsNamedByObjectCodeAndCellAndStartsInItsDefaultState()
    {
        var t = new FunctionCubes();
        var c = Place(t, Switch);
        Assert.That(c.Id, Is.EqualTo($"4_{Key}"));
        Assert.That(t.Find($"4_{Key}"), Is.SameAs(c));
        Assert.That((c.Kind, c.State, c.Sequence, c.Sound, c.Usable), Is.EqualTo((3, 0, "Idle_A", "snd0", true)));
        Assert.That(t.PendingCount, Is.EqualTo(0), "the pending twin is taken over");
    }

    [Test]
    public void AnObjectWithoutAFunctionCubeMakesNoCube()
    {
        var t = new FunctionCubes();
        Assert.That(t.Place(Key, 5, ObjectData.Parse(XDocument.Parse("<ms2/>"), 1), 1, 0, At), Is.Null);
        Assert.That(t.Place(Key, 5, null, 1, 0, At), Is.Null);
        Assert.That(t.Count, Is.EqualTo(0));
    }

    [Test]
    public void ANifCubePlaysNoSequenceButItsSound()
    {
        var o = Obj("UseKfm=\"0\" ControlType=\"Switch\" ZeroSeq=\"Idle_A\" ZeroEffect=\"snd0\"");
        var c = Place(new FunctionCubes(), o);
        Assert.That((c.Sequence, c.Sound), Is.EqualTo(("", "snd0")));
    }

    [Test]
    public void AFlaggedRecordPlaysTheMoveAndItsEndSettles()
    {
        var t = new FunctionCubes();
        var c = Place(t, Switch);
        Set(t, Update(t, c.Id, 1, 1));                                   // the server's Update after a use: InUse, flag 1
        Assert.That((c.State, c.Sequence, c.Sound), Is.EqualTo((4, "On_A", "snd4")));
        FunctionCubes.EndOfSequence(c);
        Assert.That((c.State, c.Sequence), Is.EqualTo((1, "Dead_A")));
        Set(t, Update(t, c.Id, 0, 1));                                   // the move into 0 has no sequence: straight to 0
        Assert.That((c.State, c.Sequence), Is.EqualTo((0, "Idle_A")));
        Set(t, Update(t, c.Id, 1, 0));                                   // an Add record (flag 0): the still state
        Assert.That((c.State, c.Sequence), Is.EqualTo((1, "Dead_A")));
    }

    sealed class SoundLog : ICubeSounds
    {
        public readonly List<string> Calls = new();
        int next;
        public int Play(string effect, Vector3 at) { Calls.Add($"play {effect} {at}"); return ++next; }
        public void Stop(int handle) => Calls.Add($"stop {handle}");
    }

    /// <summary>vfunc_11 (@0x141226950, functioncubeobject.cpp:656-670): each state change stops the kept sound and plays the
    /// state's sound at the cube, kept; a state with no sound plays none; the cube's removal (the dtor, :425-428) stops it.</summary>
    [Test]
    public void AStateChangeStopsTheKeptSoundAndPlaysTheStatesAtTheCube()
    {
        var log = new SoundLog();
        var t = new FunctionCubes { Sounds = log };
        var c = Place(t, Switch);                                        // the default state 0: snd0
        Set(t, Update(t, c.Id, 1, 1));                                   // the move into 1: snd4
        FunctionCubes.EndOfSequence(c);                                  // the still state 1: no sound
        Set(t, Update(t, c.Id, 0, 0));                                   // state 0 again: snd0
        Assert.That(t.Remove(c.Id), Is.True);
        Assert.That(log.Calls, Is.EqualTo(new[]
        {
            $"play snd0 {At}", "stop 1", $"play snd4 {At}", "stop 2", $"play snd0 {At}", "stop 3",
        }));
        Assert.That(c.SoundHandle, Is.EqualTo(0));
    }

    /// <summary>The client's cube plays its state's sound when it is made (vfunc_11); a cube placed before the field's
    /// effect layer is bound plays it at the bind, and a bind that replaces the service stops the old one's kept sound
    /// through the old service before the new one plays.</summary>
    [Test]
    public void ACubePlacedBeforeTheBindPlaysItsStateSoundAtTheBind()
    {
        var t = new FunctionCubes();
        var c = Place(t, Switch);                                        // the default state 0: snd0, nothing bound yet
        Assert.That(c.SoundHandle, Is.EqualTo(0));
        var first = new SoundLog();
        t.Sounds = first;
        Assert.That(first.Calls, Is.EqualTo(new[] { $"play snd0 {At}" }));
        Assert.That(c.SoundHandle, Is.EqualTo(1));
        t.Sounds = first;                                                // the same service again: nothing replays
        Assert.That(first.Calls, Has.Count.EqualTo(1));
        var second = new SoundLog();
        t.Sounds = second;
        Assert.That(first.Calls, Is.EqualTo(new[] { $"play snd0 {At}", "stop 1" }));
        Assert.That(second.Calls, Is.EqualTo(new[] { $"play snd0 {At}" }));
        t.Sounds = null;
        Assert.That(second.Calls, Is.EqualTo(new[] { $"play snd0 {At}", "stop 1" }));
        Assert.That(c.SoundHandle, Is.EqualTo(0));
    }

    /// <summary>
    /// The whole list: every object of MS2_DATA and MS2_GMS2_DATA with a function cube, each of its six state sounds
    /// (ZeroEffect ... SecondIngEffect) is an effect file the effect table reads, with a soundEvent part (what vfunc_11
    /// plays) unless the file is empty (UGC_Test/Sound_Computer_operate.xml is an empty ms2 node: nothing plays, in the client
    /// too). Prints the counts.
    /// </summary>
    [Test, GameData]
    public void EveryFunctionCubeStateSoundIsASoundEffect()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var effects = EffectTable.For(packs);
        int objects = 0, sounds = 0, empty = 0;
        var files = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var bad = new List<string>();
        foreach (var n in packs.List("Xml"))
        {
            if (!n.StartsWith("object/", StringComparison.Ordinal) || Regex.Match(n, @"^object/(\d+)\.xml$") is not { Success: true } m) continue;
            var o = ObjectData.Load(packs, uint.Parse(m.Groups[1].Value));
            if (o == null || !o.Cube.Enabled) continue;
            objects++;
            for (int i = 0; i < 6; i++)
            {
                string fx = o.Cube.Effects[i];
                if (fx == "") continue;
                sounds++;
                files.Add(fx);
                var parts = effects.Get(fx);
                if (parts == null) bad.Add($"{o.Id} state {i}: {fx} not read");
                else if (parts.Count == 0) empty++;
                else if (!parts.Any(p => p.Type == "soundEvent")) bad.Add($"{o.Id} state {i}: {fx} has no soundEvent part");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: {objects} function cube objects, {sounds} state sounds ({empty} of an empty effect), {files.Count} effect files");
        Assert.That(sounds, Is.GreaterThan(0));
        Assert.That(bad, Is.Empty);
    }

    [Test]
    public void AStateOutsideTheSixIsRefused()
    {
        var t = new FunctionCubes();
        var c = Place(t, Switch);
        Set(t, Update(t, c.Id, 7, 0));
        Assert.That(c.State, Is.EqualTo(0));
    }

    [Test]
    public void TheCubeListSwitchesEveryKnownCubeAndSkipsTheRest()
    {
        var t = new FunctionCubes();
        var a = Place(t, Switch);
        var b = Place(t, Switch, key: 0x010204);
        var m = Reply(ProtocolProfile.Kms2525, t, w =>
        {
            w.WriteByte(2); w.WriteInt(3);
            foreach (var (id, s) in new[] { (a.Id, 1), ("4_999", 1), (b.Id, 2) }) { w.WriteUnicodeString(id); w.WriteInt(s); w.WriteByte(0); }
        });
        t.Apply(m, 1);
        Assert.That((a.State, b.State), Is.EqualTo((1, 2)));
    }

    [Test]
    public void ANestsRecordIsReadWithItsPetFieldsByTheTablesKind()
    {
        var t = new FunctionCubes();
        var n = Place(t, Nest);
        var s = Place(t, Switch, key: 0x010204);
        var m = Reply(ProtocolProfile.Kms2525, t, w =>
        {
            w.WriteByte(2); w.WriteInt(2);
            w.WriteUnicodeString(n.Id); w.WriteInt(0);
            w.WriteLong(1700000000); w.WriteLong(5); w.WriteShort(2); w.WriteShort(3); w.WriteShort(0); w.WriteLong(9);   // the pet
            w.WriteByte(0);
            w.WriteUnicodeString(s.Id); w.WriteInt(1); w.WriteByte(0);
        });
        Assert.That(m.States[0].Nurture, Is.EqualTo(new FunctionCubeNurture(1700000000, 5, 2, 3, 0, 9)));
        Assert.That(m.States[1].Nurture, Is.Null);
        t.Apply(m, 1);
        Assert.That(s.State, Is.EqualTo(1));
    }

    // a nest whose row has three growth marks and an npc per level
    static readonly ObjectData Nursery = Obj("ControlType=\"Nurturing\"",
        "<nurturing pluralNpcID=\"11,12,13\" requiredGrowth=\"100,200,300\" nurturingQuestTag=\"Tag\"/>");

    // FunctionCubePacket mode 3 on both servers: id, state, the nest's fields, u8
    static FunctionCubeReply NestRecord(FunctionCubes t, ProtocolProfile profile, string id, long growth, short level, long c0) =>
        Reply(profile, t, w =>
        {
            w.WriteByte(3); w.WriteUnicodeString(id); w.WriteInt(0);
            w.WriteLong(1700000000); w.WriteLong(growth); w.WriteShort(level); w.WriteShort(3); w.WriteShort(0); w.WriteLong(c0);
            w.WriteByte(1);
        });

    sealed class PetLog
    {
        public readonly List<string> Events = new();
        public PetLog(FunctionCubes t)
        {
            t.PetAdded += (_, p) => Events.Add($"add {p.NpcId}");
            t.PetRemoved += (_, p) => Events.Add($"remove {p.NpcId}");
            t.NurtureChanged += (c, p) => Events.Add($"set {p.NpcId} {c.Nurture.Growth}/{c.Nurture.MaxGrowth}");
        }
    }

    /// <summary>vfunc_2 → SpawnPet: the nest's pet is the level 1 npc with the first two marks and the row's quest tag; the
    /// largest mark is the maximum.</summary>
    [Test]
    public void ANestSpawnsItsLevelOnePetWithTheGrowthMarks()
    {
        var t = new FunctionCubes();
        var log = new PetLog(t);
        var n = Place(t, Nursery);
        var pet = n.Nurture.Pet;
        Assert.That(pet, Is.Not.Null);
        Assert.That((pet.NpcId, pet.GaugeA, pet.GaugeB, pet.QuestTag), Is.EqualTo((11, 100, 200, "Tag")));
        Assert.That((n.Nurture.Level, n.Nurture.MaxGrowth), Is.EqualTo(((ushort)1, 300L)));
        Assert.That(log.Events, Is.EqualTo(new[] { "add 11" }));
    }

    /// <summary>SpawnPet needs three marks: a row with two makes no pet, and its records only store the fields.</summary>
    [Test]
    public void ANestWithFewerThanThreeMarksHasNoPet()
    {
        var t = new FunctionCubes();
        var log = new PetLog(t);
        var n = Place(t, Obj("ControlType=\"Nurturing\"", "<nurturing pluralNpcID=\"11,12\" requiredGrowth=\"100,200\"/>"));
        Set(t, NestRecord(t, ProtocolProfile.Kms2525, n.Id, 150, 2, 4));
        Assert.That(n.Nurture.Pet, Is.Null);
        Assert.That((n.Nurture.Growth, n.Nurture.Level), Is.EqualTo((150L, (ushort)2)));
        Assert.That(log.Events, Is.Empty);
    }

    // the KMS fork's nest reply (FunctionCube 0x0B fed or played, 0x0C the bar, 0x0E the records): i64 owner, unicode id, then
    // MyPC::ReadDailyRecords: i64 mark time, i32 count x i64, i32 count x i64
    static FunctionCubeReply NestDone(FunctionCubes t, byte mode, long owner, string id, long[] eaten, long[] played) =>
        FunctionCubeReply.Read(new ByteReader(Bytes(w =>
        {
            w.WriteByte(mode); w.WriteLong(owner); w.WriteUnicodeString(id);
            w.WriteLong(1700000000);
            w.WriteInt(eaten.Length); foreach (var e in eaten) w.WriteLong(e);
            w.WriteInt(played.Length); foreach (var e in played) w.WriteLong(e);
        })), ProtocolProfile.Kms2525, t.IsNurturing, t.Has, (o, i) => FunctionCubes.OwnNurture(t, o, i, 7));

    /// <summary>FUN_14122f270 cases 0xb/0xc/0xe and FUN_14122c460: the own pc's nest reads the day's records; 0x0B sets the bar
    /// again and says the pet ate (own home, with the fed count of NurturingEatMaxCount, or without a count when it is 0) or
    /// played (another's home, the played count of NurturingPlayMaxCount); 0x0C only sets the bar; 0x0E only the records.
    /// Another pc's reply or a cube that is no nest leaves the records unread.</summary>
    [Test]
    public void TheNestsDoneReplyReadsTheDailyRecordsAndSaysWhatThePetDid()
    {
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        var s = Place(t, Switch, key: 0x010204);
        var log = new PetLog(t);
        var r = NestDone(t, 0x0B, 7, n.Id, new[] { 1L, 2L }, new[] { 3L });
        Assert.That((r.Kind, r.Records.MarkTime, r.Records.Eaten, r.Records.Played),
            Is.EqualTo((FunctionCubeKind.NurtureDone, 1700000000L, new[] { 1L, 2L }, new[] { 3L })));
        Assert.That(t.NurtureDone(n.Id, 0, true, 2, 1, 6, 2),
            Is.EqualTo(new FunctionCubes.NurtureNotice("s_msg_nurturing_eat_success", 11, true, 2, 6)));
        Assert.That(t.NurtureDone(n.Id, 0, true, 2, 1, 0, 2),
            Is.EqualTo(new FunctionCubes.NurtureNotice("s_msg_nurturing_eat_success_nocount", 11, false, 0, 0)));
        Assert.That(t.NurtureDone(n.Id, 0, false, 2, 1, 6, 2),
            Is.EqualTo(new FunctionCubes.NurtureNotice("s_msg_nurturing_play_success", 11, true, 1, 2)));
        Assert.That(t.NurtureDone(n.Id, 1, true, 2, 1, 6, 2), Is.Null, "0x0C: the bar only");
        Assert.That(log.Events, Is.EqualTo(new[] { "set 11 0/300", "set 11 0/300", "set 11 0/300", "set 11 0/300" }));
        Assert.That(t.NurtureDone(s.Id, 0, true, 2, 1, 6, 2), Is.Null, "no nest, no pet");
        Assert.That(NestDone(t, 0x0C, 7, n.Id, new long[0], new long[0]).Kind, Is.EqualTo(FunctionCubeKind.NurtureUpdate));
        Assert.That(NestDone(t, 0x0E, 7, n.Id, new[] { 5L }, new long[0]).Records.Eaten, Is.EqualTo(new[] { 5L }));
        var other = NestDone(t, 0x0B, 8, n.Id, new[] { 1L }, new long[0]);
        Assert.That((other.Kind, other.Owner, other.CubeId, other.Records), Is.EqualTo((FunctionCubeKind.NurtureDone, 8L, n.Id, (FunctionCubeDailyRecords)null)));
        Assert.That(NestDone(t, 0x0B, 7, s.Id, new[] { 1L }, new long[0]).Records, Is.Null, "the switch is no nest");
    }

    /// <summary>vfunc_1 on a record: another level swaps the pet (ChangePetLevel), then the fields go to the pet and its bar;
    /// the same level keeps the pet. Both servers send the nest's record in mode 3.</summary>
    [TestCase("kms")]
    [TestCase("gms2")]
    public void ANestsRecordSwapsThePetOnAnotherLevelAndSetsItsBar(string server)
    {
        var profile = server == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        var first = n.Nurture.Pet;
        var log = new PetLog(t);
        Set(t, NestRecord(t, profile, n.Id, 120, 1, 7));
        Assert.That(n.Nurture.Pet, Is.SameAs(first));
        Assert.That(first.C0, Is.EqualTo(7));
        Set(t, NestRecord(t, profile, n.Id, 230, 2, 8));
        Assert.That(log.Events, Is.EqualTo(new[] { "set 11 120/300", "remove 11", "add 12", "set 12 230/300" }));
        Assert.That(n.Nurture.Pet.ObjectId, Is.Not.EqualTo(first.ObjectId), "a new object id");
        Assert.That((n.Nurture.Level, n.Nurture.MaxLevel, n.Nurture.C0), Is.EqualTo(((ushort)2, (ushort)3, 8L)));
    }

    /// <summary>ReadCubeState (functioncubeobject.cpp:2603-2625): a record whose id has no cube and no pending twin is read up to
    /// its id and dropped, the rest of the packet unread. The server sends a placed nest's record (FunctionCubePacket mode 3, its
    /// pet fields included) before the place reply makes the cube; that record is lost, the nest keeps its level 1 pet. Before,
    /// the record was read as a base one and threw on the pet fields' 30 bytes.</summary>
    [TestCase("kms")]
    [TestCase("gms2")]
    public void ANestsRecordBeforeItsCubeIsDroppedAsTheClientDoes(string server)
    {
        var profile = server == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        var t = new FunctionCubes();
        var log = new PetLog(t);
        var m = NestRecord(t, profile, "4_129271", 230, 2, 8);
        Assert.That(m.Kind, Is.EqualTo(FunctionCubeKind.State));
        Assert.That(m.States, Is.Empty);
        Set(t, m);
        var n = Place(t, Nursery);
        Assert.That((n.Nurture.Level, n.Nurture.Growth, n.Nurture.Pet.NpcId), Is.EqualTo(((ushort)1, 0L, 11)));
        Assert.That(log.Events, Is.EqualTo(new[] { "add 11" }));
    }

    /// <summary>Without the field's cube map no service holds the id, so the client drops a mode 3 record after its id
    /// (functioncubeobject.cpp:2603-2625). The session passes an id check that knows no cube; with none the nest's pet fields
    /// were left unread and the record threw.</summary>
    [TestCase("kms")]
    [TestCase("gms2")]
    public void ANestRecordWithoutACubeMapIsDropped(string server)
    {
        var profile = server == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        byte[] Record() => Bytes(w =>
        {
            w.WriteByte(3); w.WriteUnicodeString("4_129271"); w.WriteInt(0);
            w.WriteLong(1700000000); w.WriteLong(230); w.WriteShort(2); w.WriteShort(3); w.WriteShort(0); w.WriteLong(8);
            w.WriteByte(1);
        });
        var m = FunctionCubeReply.Read(new ByteReader(Record()), profile, null, _ => false);
        Assert.That(m.Kind, Is.EqualTo(FunctionCubeKind.State));
        Assert.That(m.States, Is.Empty);
        Assert.That(() => FunctionCubeReply.Read(new ByteReader(Record()), profile, null, null), Throws.Exception);
    }

    /// <summary>The nest's dtor removes its pet.</summary>
    [Test]
    public void ARemovedNestRemovesItsPet()
    {
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        var log = new PetLog(t);
        Assert.That(t.Remove(5, Key), Is.True);
        Assert.That(log.Events, Is.EqualTo(new[] { "remove 11" }));
        Assert.That(n.Nurture.Pet, Is.Null);
    }

    /// <summary>CreateCube places the nest's entity at the cube's rotation (its pet faces as it); FUN_1410c2840's turn of the
    /// cell reaches the nest through FUN_141232330 (by m_nArg, the cell key) and vfunc_5 turns the pet. Before, the cube kept
    /// no rotation and the pet faced 0.</summary>
    [Test]
    public void TheCubeMapsRotationTurnsTheNestsPet()
    {
        var map = new CubeCellMap { InstallObjectOf = id => id == 50100001 ? (5, Nursery) : id == 50100002 ? (5, Switch) : null };
        var turned = new List<(int, float)>();
        map.Functions.Turned += c => turned.Add((c.CellKey, c.Rotation));
        Assert.That(map.Place(Key, new CubeItemInfo { ItemId = 50100001 }, _ => true, 90), Is.True);
        var n = map.Functions.Find($"4_{Key}");
        Assert.That((n.CellKey, n.Rotation, n.Nurture.Pet != null), Is.EqualTo((Key, 90f, true)));
        Assert.That(map.Rotate(Key, 180), Is.True);
        Assert.That(n.Rotation, Is.EqualTo(180f));
        Assert.That(turned, Is.EqualTo(new[] { (Key, 180f) }));
        // another function cube's turn (vfunc_5 does nothing) and a key without a cube
        Assert.That(map.Place(0x010204, new CubeItemInfo { ItemId = 50100002 }, _ => true), Is.True);
        Assert.That(map.Rotate(0x010204, 270), Is.True);
        Assert.That(map.Functions.Turn(0x7f7f7f, 90), Is.False);
        Assert.That(turned, Has.Count.EqualTo(1));
    }

    [Test]
    public void TheBankOpensItsStoreOnlyInTheSecondState()
    {
        var t = new FunctionCubes();
        var c = Place(t, Bank);
        // both servers' use: the cube goes to InUse (1) with flag 1 (state 4), then the use reply
        Set(t, Update(t, c.Id, 1, 1));
        Assert.That(t.Apply(Use(t, 7, c.Id, true), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None), "state 4: OpenSubKindDialog does nothing");
        Set(t, Update(t, c.Id, 2, 1));
        var r = t.Apply(Use(t, 7, c.Id, true), 7);
        Assert.That((r.Action, r.Dialog, r.Cube), Is.EqualTo((FunctionCubes.UseAction.OpenDialog, 4, c)));
        Assert.That(t.Apply(Use(t, 8, c.Id, true), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None), "another pc's use");
        Assert.That(t.Apply(Use(t, 7, c.Id, false), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None), "no flag");
        Assert.That(t.Apply(Use(t, 7, c.Id, true), 7, hasOwnPc: false).Action, Is.EqualTo(FunctionCubes.UseAction.None), "no own pc");
    }

    [Test]
    public void TheGms2UseReplyIsModeFive()
    {
        var t = new FunctionCubes();
        var c = Place(t, Bank);
        Set(t, Update(t, c.Id, 2, 0, ProtocolProfile.Gms2));
        Assert.That(t.Apply(Use(t, 7, c.Id, true, ProtocolProfile.Gms2), 7).Action, Is.EqualTo(FunctionCubes.UseAction.OpenDialog));
    }

    [Test]
    public void AFurnitureIsTakenIntoUseAndLeftByItsOwnPcOnly()
    {
        var t = new FunctionCubes();
        var c = Place(t, Chair);
        Assert.That(c.HasModel, Is.True);
        Assert.That(t.Apply(Use(t, 7, c.Id, true), 7).Action, Is.EqualTo(FunctionCubes.UseAction.UseFurniture));
        Assert.That(t.Apply(Use(t, 7, c.Id, false), 7, inFurniture: true).Action, Is.EqualTo(FunctionCubes.UseAction.LeaveFurniture));
        Assert.That(t.Apply(Use(t, 7, c.Id, false), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None), "not in the furniture state");
        Assert.That(t.Apply(Use(t, 8, c.Id, true), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None), "another pc");
    }

    [Test]
    public void AWebCubeOpensItsLinkForAnyone()
    {
        var t = new FunctionCubes();
        var c = Place(t, Web);
        Assert.That(t.Apply(Use(t, 8, c.Id, false), 7).Action, Is.EqualTo(FunctionCubes.UseAction.OpenWeb));
    }

    [Test]
    public void OnlyKindThreeAnswersAUse()
    {
        var t = new FunctionCubes();
        var c = Place(t, Obj("ControlType=\"PVP\" StateChangeAction=\"ActionKey\"", "<firstPCAnimation firstAnimation=\"Sit_A\"/>"));
        Assert.That(c.Usable, Is.True);
        Assert.That(t.Apply(Use(t, 7, c.Id, true), 7).Action, Is.EqualTo(FunctionCubes.UseAction.None));
    }

    [Test]
    public void TheNearestUsableCubeIsWithinRange()
    {
        var t = new FunctionCubes();
        Place(t, Switch, key: 0);
        var near = t.Place(1, 5, Switch, 1, 0, new Vector3(150, 0, 0));
        t.Place(2, 5, Obj("ControlType=\"Switch\" StateChangeAction=\"Attack\""), 1, 0, new Vector3(100, 0, 0));   // not by the key
        Assert.That(t.NearestUsable(new Vector3(140, 0, 0), 200), Is.SameAs(near));
        Assert.That(t.NearestUsable(new Vector3(1000, 0, 0), 200), Is.Null);
    }

    [Test]
    public void TheCubeMapPlacesAndRemovesTheFunctionCubeWithItsCell()
    {
        var map = new CubeCellMap { InstallObjectOf = id => id == 50100001 ? (5, Switch) : null };
        Assert.That(map.Place(Key, new CubeItemInfo { ItemId = 50100001 }, _ => true), Is.True);
        Assert.That(map.Place(0x010204, new CubeItemInfo { ItemId = 50100002 }, _ => true), Is.True);
        Assert.That(map.Functions.All.Select(c => c.Id), Is.EqualTo(new[] { $"4_{Key}" }));
        Assert.That(map.Functions.Find($"4_{Key}").Position, Is.EqualTo(At));
        Assert.That(map.RemoveCube(Key), Is.True);
        Assert.That(map.Functions.Count, Is.EqualTo(0));
    }

    [Test]
    public void TheUseRequestIsModeFiveCountAndRecordOnKmsAndModeFourOnGms2()
    {
        var req = new FunctionCubeUseRequest("4_66051");
        var kms = Bytes(w => req.Write(w, ProtocolProfile.Kms2525));
        var gms2 = Bytes(w => req.Write(w, ProtocolProfile.Gms2));
        string id = "0700" + string.Concat("4_66051".Select(ch => $"{(int)ch:X2}00"));
        Assert.That(Convert.ToHexString(kms), Is.EqualTo("05" + "01000000" + id + "01"));
        Assert.That(Convert.ToHexString(gms2), Is.EqualTo("04" + id + "01"));
        Assert.That(req.Op, Is.EqualTo(Outbound.FunctionCube));
    }

    /// <summary>StateHomemade's start (mode 4, statehomemade.cpp:350-362) and end (mode 5, :367-386): i32 count, then per cube its
    /// unicode id and the count byte 1.</summary>
    [Test]
    public void TheHomemadeRequestsListEveryCube()
    {
        string Id(string s) => $"{s.Length:X2}00" + string.Concat(s.Select(ch => $"{(int)ch:X2}00"));
        var begin = new FunctionCubeHomemadeRequest(FunctionCubeHomemadeRequest.Begin, new[] { "4_1", "4_22" });
        Assert.That(Convert.ToHexString(Bytes(begin.Write)), Is.EqualTo("04" + "02000000" + Id("4_1") + "01" + Id("4_22") + "01"));
        var end = new FunctionCubeHomemadeRequest(FunctionCubeHomemadeRequest.End, Array.Empty<string>());
        Assert.That(Convert.ToHexString(Bytes(end.Write)), Is.EqualTo("05" + "00000000"));
        Assert.That(begin.Op, Is.EqualTo(Outbound.FunctionCube));
        Assert.That(begin, Is.EqualTo(new FunctionCubeHomemadeRequest(4, new List<string> { "4_1", "4_22" })));
    }

    /// <summary>
    /// Every item of MS2_DATA and MS2_GMS2_DATA with an install object that has a function cube, placed in a cube map: its
    /// cube is made under "objCode_cell" with the object's kind and a state in 0-5; a kind 3 cube with a sub-kind answers
    /// its own use reply with its dialog in state 2 and with nothing after the servers' InUse update (state 4); a furniture
    /// cube with the furniture use; then the cell's removal takes the cube away. No item installs a camera cube (the FPS camera
    /// mode 10 has no player entry). Prints the counts by kind.
    /// </summary>
    [Test, GameData]
    public void EveryInstallItemsFunctionCubeIsPlacedSwitchedAndRemoved()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var items = new ItemDataTable(packs);
        var objects = new Dictionary<int, ObjectData>();
        ObjectData ObjectOf(int code) => objects.TryGetValue(code, out var o) ? o : objects[code] = ObjectData.Load(packs, (uint)code);
        var ids = new SortedSet<int>();
        var names = packs.List("Xml").ToList();
        var idAttr = new Regex("<item id=\"(\\d+)\"", RegexOptions.Compiled);
        foreach (var n in names.Where(n => n.StartsWith("itemdata/", StringComparison.Ordinal)))
            foreach (Match m in idAttr.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n))))
                ids.Add(int.Parse(m.Groups[1].Value));
        foreach (var n in names.Where(n => n.StartsWith("item/", StringComparison.Ordinal)))
            if (Regex.Match(n, @"/(\d+)\.xml$") is { Success: true } m) ids.Add(int.Parse(m.Groups[1].Value));
        Assert.That(ids, Is.Not.Empty);

        var kinds = new SortedDictionary<int, int>();
        var bad = new List<string>();
        int placed = 0, dialogs = 0, furniture = 0, codes4 = 0;
        int key = 0;
        foreach (int id in ids)
        {
            var d = items.Get(id);
            if (d == null || d.InstallObjCode == 0) continue;
            var o = ObjectOf(d.InstallObjCode);
            if (o == null || !o.Cube.Enabled) continue;
            // UpdateCameraEffect's modes 9-14 (camera mode 10 is the FPS one a PC's skill direction reads, stateskill.cpp:1335)
            if (o.Cube.Camera != 0) bad.Add($"{id}: installs camera cube {d.InstallObjCode} ({o.Cube.Camera})");
            var map = new CubeCellMap { InstallObjectOf = i => i == id ? (d.Subtype, o) : null };
            key = (key + 1) & 0xffff;
            if (!map.Place(key, new CubeItemInfo { ItemId = id }, _ => true)) { bad.Add($"{id}: not placed"); continue; }
            var c = map.Functions.All.SingleOrDefault();
            if (c == null) { bad.Add($"{id}: no function cube"); continue; }
            placed++;
            int code = FunctionCubes.ObjCodeOf(d.Subtype);
            if (code == 4) codes4++;
            if (c.Id != $"{code}_{key}") bad.Add($"{id}: id {c.Id}");
            if (c.Kind != o.Cube.ControlType) bad.Add($"{id}: kind {c.Kind}");
            if (c.State is < 0 or > 5) bad.Add($"{id}: state {c.State}");
            kinds[c.Kind] = kinds.GetValueOrDefault(c.Kind) + 1;
            var t = map.Functions;
            if (c.Kind == 3 && c.SubKind is 1 or 4 or 5 or 6 or 7)
            {
                Set(t, Update(t, c.Id, 1, 1));
                if (t.Apply(Use(t, 7, c.Id, true), 7).Action != FunctionCubes.UseAction.None) bad.Add($"{id}: dialog in state {c.State}");
                Set(t, Update(t, c.Id, 2, 0));
                var r = t.Apply(Use(t, 7, c.Id, true), 7);
                if (r.Action != FunctionCubes.UseAction.OpenDialog || r.Dialog != c.SubKind) bad.Add($"{id}: {r.Action} {r.Dialog} in state 2");
                else dialogs++;
            }
            else if (c.Kind == 3 && c.SubKind == 0 && c.HasModel)
            {
                if (t.Apply(Use(t, 7, c.Id, true), 7).Action != FunctionCubes.UseAction.UseFurniture) bad.Add($"{id}: furniture");
                else furniture++;
            }
            if (!map.RemoveCube(key) || map.Functions.Count != 0) bad.Add($"{id}: not removed");
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {placed} install items with a function cube ({codes4} of object code 4), " +
            $"{dialogs} dialog cubes, {furniture} furniture, kinds " + string.Join(" ", kinds.Select(k => $"{k.Key}:{k.Value}")));
        Assert.That(bad, Is.Empty);
        Assert.That(placed, Is.GreaterThan(300));
        Assert.That(dialogs, Is.GreaterThan(0), "the bank and trigger tool items");
        Assert.That(furniture, Is.GreaterThan(0));
    }
    // a switch whose box is solid off and in its second state and open on (ZeroPhysics 1, FirstPhysics 0, SecondPhysics 1)
    static readonly ObjectData Gate = Obj("UseKfm=\"1\" ControlType=\"Switch\" StateChangeAction=\"ActionKey\" DefaultState=\"0\" " +
        "ZeroSeq=\"Closed_A\" FirstSeq=\"Opened_A\" FirstIngSeq=\"Open_A\" ZeroPhysics=\"1\" FirstPhysics=\"0\" SecondPhysics=\"1\"");

    /// <summary>FUN_141227cd0 (@0x141227cd0, functioncubeobject.cpp:988-1001) from FUN_141226c20's !bFlag tail: a still state
    /// puts the generated box in group 9 when the state's physics is set, else 5; a move with a sequence writes nothing until
    /// its end settles it; the made cube's first state (vfunc_12(state, true)) writes nothing.</summary>
    [Test]
    public void AStillStatePutsTheGeneratedBoxInItsPhysicsGroup()
    {
        var t = new FunctionCubes();
        var c = Place(t, Gate);
        Assert.That(c.CollisionGroup, Is.Zero, "the made cube keeps its box's own group");
        Set(t, Update(t, c.Id, 1, 0));
        Assert.That(c.CollisionGroup, Is.EqualTo(5), "FirstPhysics 0: no query takes it");
        Set(t, Update(t, c.Id, 0, 0));
        Assert.That(c.CollisionGroup, Is.EqualTo(9));
        t.Apply(new FunctionCubeState(c.Id, 1, true));
        Assert.That((c.State, c.CollisionGroup), Is.EqualTo((4, 9)), "the move into on plays Open_A and writes nothing");
        Assert.That(t.CompleteMoveSequence(c.Id), Is.True);
        Assert.That((c.State, c.CollisionGroup), Is.EqualTo((1, 5)), "its end settles in state 1");
        t.Apply(new FunctionCubeState(c.Id, 2, true));
        Assert.That((c.State, c.CollisionGroup), Is.EqualTo((2, 9)), "a move without a sequence goes straight to its still state");
        Assert.That(FunctionCubes.CollisionGroupOf(Gate.Cube, 3), Is.Zero);
        Assert.That(FunctionCubes.CollisionGroupOf(null, 0), Is.Zero);
        Assert.That(t.AtCell(Key), Is.SameAs(c));
        Assert.That(t.AtCell(Key + 1), Is.Null);
    }

    /// <summary>
    /// The whole list: every install item with a function cube placed through the cube map, then each still state: the group
    /// is 9 or 5 by the object's ZeroPhysics / FirstPhysics / SecondPhysics. Prints how many install generatePhysX and how many
    /// of those change their box per state.
    /// </summary>
    [Test, GameData]
    public void EveryInstallItemsStatesPutItsBoxInThePhysicsGroup()
    {
        using var packs = new PackSet(RcGap.Data(DataSets.Var));
        var items = new ItemDataTable(packs);
        var objects = new Dictionary<int, ObjectData>();
        ObjectData ObjectOf(int code) => objects.TryGetValue(code, out var o) ? o : objects[code] = ObjectData.Load(packs, (uint)code);
        var ids = new SortedSet<int>();
        var idAttr = new Regex("<item id=\"(\\d+)\"", RegexOptions.Compiled);
        foreach (var n in packs.List("Xml"))
        {
            if (n.StartsWith("itemdata/", StringComparison.Ordinal))
                foreach (Match m in idAttr.Matches(System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n))))
                    ids.Add(int.Parse(m.Groups[1].Value));
            else if (n.StartsWith("item/", StringComparison.Ordinal) && Regex.Match(n, @"/(\d+)\.xml$") is { Success: true } f)
                ids.Add(int.Parse(f.Groups[1].Value));
        }
        var bad = new List<string>();
        int cubes = 0, generated = 0, changing = 0, off = 0, key = 0;
        var sample = new List<int>();
        foreach (int id in ids)
        {
            var d = items.Get(id);
            if (d == null || d.InstallObjCode == 0) continue;
            var o = ObjectOf(d.InstallObjCode);
            if (o == null || !o.Cube.Enabled) continue;
            var map = new CubeCellMap { InstallObjectOf = i => i == id ? (d.Subtype, o) : null };
            key = (key + 1) & 0xffff;
            if (!map.Place(key, new CubeItemInfo { ItemId = id }, _ => true) || map.Functions.AtCell(key) is not { } c) { bad.Add($"{id}: not placed"); continue; }
            cubes++;
            if (c.CollisionGroup != 0) bad.Add($"{id}: made cube wrote group {c.CollisionGroup}");
            var ph = o.Cube.Physics;
            bool differs = ph[0] != ph[1] || ph[1] != ph[2];
            if (d.InstallGeneratePhysX != 0)
            {
                generated++;
                if (differs) { changing++; if (sample.Count < 8) sample.Add(id); }
            }
            for (int s = 0; s < 3; s++)
            {
                map.Functions.Apply(new FunctionCubeState(c.Id, s, false));
                int want = ph[s] != 0 ? 9 : 5;
                if (want == 5) off++;
                if (c.State != s || c.CollisionGroup != want) bad.Add($"{id}: state {s} group {c.CollisionGroup}, physics {ph[s]}");
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {cubes} install items with a function cube, {generated} generate their box, " +
            $"{changing} of those change it per state ({off} still states out of collision over all), e.g. {string.Join(" ", sample)}");
        Assert.That(bad, Is.Empty);
        Assert.That(cubes, Is.GreaterThan(300));
    }

    // FunctionCubePacket.NurturingError (KMS mode 0x0D, GMS2 12): i64 owner, unicode id, i32 error
    static FunctionCubeReply NestError(FunctionCubes t, long owner, string id, int error, ProtocolProfile profile = null)
    {
        profile ??= ProtocolProfile.Kms2525;
        return Reply(profile, t, w => { w.WriteByte((byte)(profile.IsGms2 ? 12 : 0x0D)); w.WriteLong(owner); w.WriteUnicodeString(id); w.WriteInt(error); });
    }

    /// <summary>CNurturingCubeObject::vfunc_3 (@0x14122b870): coming nearer than the constant sets m_bNear and m_bNotice; the
    /// 0x0D error notice (ShowErrorNotice → ShowNoticeOnce) shows once and clears it; walking away and back sets it again.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void ANestErrorShowsOncePerApproach(bool gms2)
    {
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        var far = At + new Vector3(400, 0, 0);
        var near = At + new Vector3(200, 0, 0);
        var m = NestError(t, 7, n.Id, 2, gms2 ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525);
        Assert.That((m.Kind, m.Owner, m.CubeId, m.Error), Is.EqualTo((FunctionCubeKind.NurtureError, 7L, n.Id, 2)));
        t.TickNests(far, 300);
        Assert.That(t.NurtureError(n.Id, m.Error), Is.Null, "never near: no notice");
        t.TickNests(near, 300);
        Assert.That((n.Nurture.Near, n.Nurture.Notice), Is.EqualTo((true, true)));
        Assert.That(t.NurtureError(n.Id, m.Error),
            Is.EqualTo(new FunctionCubes.NurtureNotice("s_error_nurturing_eat_maxcount", 11, false, 0, 0)), "the level 1 npc names the pet");
        Assert.That(t.NurtureError(n.Id, 3), Is.Null, "once per approach");
        t.TickNests(near, 300);
        Assert.That(t.NurtureError(n.Id, 3), Is.Null, "staying near does not set it again");
        t.TickNests(far, 300);
        Assert.That((n.Nurture.Near, n.Nurture.Notice), Is.EqualTo((false, false)));
        t.TickNests(near, 300);
        Assert.That(t.NurtureError(n.Id, 1),
            Is.EqualTo(new FunctionCubes.NurtureNotice("s_error_nurturing_invalid_item", 0, false, 0, 0, Named: false)), "error 1 is the string as it is");
    }

    /// <summary>ShowErrorNotice's cases: 3 and 4 name the pet; an unknown error shows nothing and keeps m_bNotice; a cube that is
    /// not a nest, or no cube, shows nothing.</summary>
    [Test]
    public void ANestErrorKeysAndOthers()
    {
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        var b = Place(t, Bank, key: Key + 1);
        t.TickNests(At, 300);
        Assert.That(t.NurtureError(n.Id, 9), Is.Null);
        Assert.That(t.NurtureError(b.Id, 2), Is.Null);
        Assert.That(t.NurtureError("nope", 2), Is.Null);
        Assert.That(t.NurtureError(n.Id, 4)?.Key, Is.EqualTo("s_error_nurturing_invalid_play"), "the unknown error kept the flag");
        t.TickNests(At + new Vector3(1000, 0, 0), 300);
        t.TickNests(At, 300);
        Assert.That(t.NurtureError(n.Id, 3)?.Key, Is.EqualTo("s_error_nurturing_play_maxcount"));
    }

    /// <summary>A removed nest leaves the near check; a nest placed again under the same id is the one checked.</summary>
    [Test]
    public void ARemovedNestIsNotTicked()
    {
        var t = new FunctionCubes();
        var n = Place(t, Nursery);
        Assert.That(t.Remove(n.Id), Is.True);
        t.TickNests(At, 300);
        Assert.That(n.Nurture.Near, Is.False);
        var again = Place(t, Nursery);
        t.TickNests(At, 300);
        Assert.That((again.Nurture.Near, n.Nurture.Near), Is.EqualTo((true, false)));
    }

    /// <summary>The per-frame near check allocates nothing.</summary>
    [Test]
    public void TheNestTickAllocatesNothing()
    {
        var t = new FunctionCubes();
        for (int i = 0; i < 8; i++) Place(t, Nursery, key: Key + i);
        Place(t, Bank, key: Key + 100);
        t.TickNests(At, 300);
        long bytes = Alloc.Least(() =>
        {
            for (int i = 0; i < 100; i++) t.TickNests(i % 2 == 0 ? At : At + new Vector3(1000, 0, 0), 300);
        });
        Assert.That(bytes, Is.EqualTo(0));
    }
    /// <summary>OpenSubKindDialog case 5 → OpenCubeSubScene (@0x141228200): a BeautyMirror cube's use opens the beauty scene with
    /// "setCubeID"; no dialog is asked, so its OnExit goes back to the field and the leaving sends FunctionCube mode 7 with the id.</summary>
    [Test]
    public void ABeautyMirrorOpensTheSceneAndItsLeavingClosesTheCube()
    {
        var t = new FunctionCubes();
        var c = Place(t, Obj("UseKfm=\"1\" ControlType=\"FunctionUI\" UseUiFunction=\"BeautyMirror\" StateChangeAction=\"ActionKey\" DefaultState=\"0\""));
        Set(t, Update(t, c.Id, 2, 1));
        var r = t.Apply(Use(t, 7, c.Id, true), 7);
        Assert.That((r.Action, r.Dialog), Is.EqualTo((FunctionCubes.UseAction.OpenDialog, 5)));
        var scene = new Ms2.Ui.Hud.BeautyShopScene();
        var sent = new List<FunctionCubeStoreCloseRequest>();
        scene.Send = sent.Add;
        scene.LeaveToField = scene.Leave;
        scene.DialogExit = () => Assert.Fail("no dialog was asked");
        scene.EnterFromCube(r.Cube.Id);
        Assert.That((scene.CubeId, scene.OpensDialog), Is.EqualTo((c.Id, 0)));
        scene.OnExit();
        Assert.That(sent, Is.EqualTo(new[] { new FunctionCubeStoreCloseRequest(c.Id) }));
    }

    /// <summary>Leaving the field in a mirror's scene (vfunc_52 @0x141ac8310 / vfunc_56 @0x141ac78f0, uiscenegame.cpp:481-485,
    /// 300-309) runs vfunc_49 without the Exit button: the cube closes once, and the hud teardown takes that path.</summary>
    [Test]
    public void LeavingTheFieldInAMirrorSceneClosesTheCubeOnce()
    {
        var scene = new Ms2.Ui.Hud.BeautyShopScene();
        var sent = new List<FunctionCubeStoreCloseRequest>();
        scene.Send = sent.Add;
        scene.EnterFromCube("4_100_200_300");
        scene.Leave();
        scene.Leave();
        Assert.That(sent, Is.EqualTo(new[] { new FunctionCubeStoreCloseRequest("4_100_200_300") }));
        Assert.That(scene.CubeId, Is.Empty);

        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "MS2Godot.sln"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null);
        string beauty = File.ReadAllText(Path.Combine(dir!.FullName, "game", "ui", "HudScene.Beauty.cs"));
        var m = Regex.Match(beauty, @"unwatchBeauty = \(\) =>\s*\{(?<body>.*?)\n        \};", RegexOptions.Singleline);
        Assert.That(m.Success, Is.True);
        Assert.That(m.Groups["body"].Value, Does.Contain("beautyScene.Leave()"), "the hud teardown closes a cube's scene");
    }
}
