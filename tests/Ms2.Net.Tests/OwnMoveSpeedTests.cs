using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The own pc's move speed (PC::vfunc_95, pc.cpp:2589-2595, over PCBase::vfunc_95 / vfunc_96, pcbase.cpp:2238-2274): the state's
/// base speed times CalcMsiR of the current movement speed (stat 0xe), or CalcRmsiR of the mount speed (0x20) for the ridee, and
/// on water times 1 + GetAbilityRate(3) (equipment.cpp:691). The own stat rows come from the own FieldAddUser (PC::vfunc_90's
/// 0x23 block, pc.cpp:1644-1660) and the PlayerStat packets.
/// </summary>
public class OwnMoveSpeedTests {
    static long[] Row(long move, long mount) {
        var row = new long[MoveSpeedRate.StatCount];
        row[MoveSpeedRate.MovementSpeedStat] = move; row[MoveSpeedRate.MountSpeedStat] = mount;
        return row;
    }

    [Test] public void BeforeAnyStatRowTheRateIsOne() {
        var s = new OwnMoveSpeed();
        Assert.That((s.PcRate, s.RideeRate, s.Speed(350, false, false, 0)), Is.EqualTo((1f, 1f, 350f)));
    }

    [Test] public void TheMovementSpeedStatScalesTheBaseSpeed() {
        var s = new OwnMoveSpeed();
        s.Apply(Row(125, 100));
        Assert.That(s.Speed(350, false, false, 0), Is.EqualTo(437.5f));     // run
        Assert.That(s.Speed(120, false, false, 0), Is.EqualTo(150f));       // walk
        s.Apply(Row(80, 100));
        Assert.That(s.Speed(350, false, false, 0), Is.EqualTo(280f));
    }

    [Test] public void TheRateIsClippedLikeCalcMsiR() {
        var s = new OwnMoveSpeed();
        s.Apply(Row(1, 1000));
        Assert.That((s.PcRate, s.RideeRate), Is.EqualTo((0.07f, 1.7f)));
        s.Apply(Row(400, 3));
        Assert.That((s.PcRate, s.RideeRate), Is.EqualTo((1.7f, 0.07f)));
    }

    [Test] public void MountedTheRideeRateMovesAndTheMovementSpeedDoesNot() {
        var s = new OwnMoveSpeed();
        s.Apply(Row(150, 120));
        Assert.That(s.Speed(500, true, false, 0), Is.EqualTo(600f));
        // the ridee's vfunc_95 is PCBase's: no ability term even on water
        Assert.That(s.Speed(500, true, true, 0.5f), Is.EqualTo(600f));
    }

    [Test] public void TheJumpHeightStatIsAHundredthOfTheJumpAndNeverBelowZero() {
        var s = new OwnMoveSpeed();
        Assert.That(s.JumpRate, Is.EqualTo(1f), "no stat row yet");
        foreach (var (stat, rate) in new[] { (100L, 1f), (130L, 1.3f), (500L, 5f), (0L, 0f), (-20L, 0f) }) {
            var row = Row(100, 100);
            row[MoveSpeedRate.JumpHeightStat] = stat;
            s.Apply(row);
            Assert.That(s.JumpRate, Is.EqualTo(rate), $"{stat}");
        }
        s.Reset();
        Assert.That(s.JumpRate, Is.EqualTo(1f), "after the session's reset");
    }

    [Test] public void OnWaterTheSwimSpeedAbilityAdds() {
        var s = new OwnMoveSpeed();
        s.Apply(Row(100, 100));
        Assert.That(s.Speed(350, false, true, 0.2f), Is.EqualTo((float)(350.0 * 1.2f + 0.000001)));
        Assert.That(s.Speed(350, false, false, 0.2f), Is.EqualTo(350f));     // off water the ability does not apply
    }

    [Test] public void TheOwnFieldAddUserSetsTheMoveStats() {
        var me = new MyCharacter();
        var u = new FieldAddUser { ObjectId = 7, User = new UserBlock { Name = "a" } };
        for (int i = 0; i < 3; i++) u.Stats[i] = (500, 100 + i, 110 + i, 120 + i, 130 + i);
        me.Apply(u);
        long[][] rows = { me.Stats0, me.Stats1, me.Stats2 };
        for (int i = 0; i < 3; i++) {
            Assert.That(rows[i][PlayerStat.Health], Is.EqualTo(500), "health " + i);
            Assert.That(rows[i][PcStat.AttackSpeed], Is.EqualTo(100 + i), "attack speed " + i);
            Assert.That(rows[i][PcStat.MovementSpeed], Is.EqualTo(110 + i), "movement speed " + i);
            Assert.That(rows[i][PcStat.MountSpeed], Is.EqualTo(120 + i), "mount speed " + i);
            Assert.That(rows[i][PcStat.JumpHeight], Is.EqualTo(130 + i), "jump height " + i);
        }
        var s = new OwnMoveSpeed();
        s.Apply(me.Stats2);
        Assert.That((s.PcRate, s.RideeRate), Is.EqualTo((1.12f, 1.22f)));
    }

    [Test] public void SpeedAllocatesNothing() {
        var s = new OwnMoveSpeed();
        var row = Row(125, 110);
        float sum = 0;
        for (int i = 0; i < 100; i++) { s.Apply(row); sum += s.Speed(350, (i & 1) == 0, (i & 2) == 0, 0.1f); }
        long bytes = Alloc.Least(() => { for (int i = 0; i < 100000; i++) { s.Apply(row); sum += s.Speed(350, (i & 1) == 0, (i & 2) == 0, 0.1f); } });
        Assert.That(bytes, Is.Zero, $"{bytes} bytes (sum {sum})");
    }

    // ---- the session logs: the own sync records' measured speed against the own movement speed stat -------------------

    [TestCase("kms2"), TestCase("gms2")]
    public void RecordedRunAndSwimSpeedFollowTheMovementSpeedStat(string set) {
        var profile = set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        ushort statOp = (ushort)(set == "gms2" ? 0x2F : 0x2E);
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        string dir = Path.Combine(root, set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {set}-sniffs folder");
        var run = new SortedDictionary<long, List<float>>();
        var swim = new SortedDictionary<long, List<float>>();
        int files = 0;
        var unread = new UnreadFiles();
        foreach (var path in Directory.GetFiles(dir, "*.msb").OrderBy(p => p)) {
            var f = MsbFile.Read(path);
            if (set == "kms2" && f.Build < 2520) continue;
            files++;
            // the Stat packets of the other players and the npcs have a shorter list form: only those of the object ServerEnter names
            // are the own pc's
            long stat = -1; int last = -1, self = 0; (Vector3S Pos, int Tick)? prev = null;
            foreach (var p in f.Packets) {
                if (p.ServerToClient) {
                    if (p.Opcode == 0x15) {
                        try { self = ServerEnter.Read(new ByteReader(p.Data), profile).ObjectId; stat = -1; }
                        catch (Exception e) { unread.Add($"{Path.GetFileName(path)} server enter", e); }
                    }
                    if (p.Opcode != statOp || self == 0 || BitConverter.ToInt32(p.Data, 0) != self) continue;
                    try {
                        var st = PlayerStat.Read(new ByteReader(p.Data));
                        if (st.Values.TryGetValue(PcStat.MovementSpeed, out var v)) stat = v[2];
                    } catch (Exception e) { unread.Add($"{Path.GetFileName(path)} stat", e); }
                    continue;
                }
                if (p.Opcode != 0x12) continue;
                UserSyncOut u;
                try { u = UserSyncOut.Read(new ByteReader(p.Data), profile); } catch (Exception e) { unread.Add($"{Path.GetFileName(path)} user sync", e); continue; }
                foreach (var (rec, tick) in u.Records) {
                    if (stat > 0 && prev is { } q && rec.State == last && tick > q.Tick && tick - q.Tick <= 1000
                        && rec.State is RemotePcStates.StateWalk or RemotePcStates.StateSwim) {
                        float dx = rec.Position.X - q.Pos.X, dy = rec.Position.Y - q.Pos.Y;
                        float sp = MathF.Sqrt(dx * dx + dy * dy) / ((tick - q.Tick) / 1000f);
                        var into = rec.State == RemotePcStates.StateWalk ? run : swim;
                        if (sp > 200) { if (!into.TryGetValue(stat, out var l)) into[stat] = l = new(); l.Add(sp); }
                    }
                    last = rec.State; prev = (rec.Position, tick);
                }
            }
        }
        string Line(SortedDictionary<long, List<float>> d) => string.Join("; ", d.Select(kv => {
            kv.Value.Sort();
            return $"stat {kv.Key}: n {kv.Value.Count} median {kv.Value[kv.Value.Count / 2]:0} p90 {kv.Value[kv.Value.Count * 9 / 10]:0} expected {350 * MoveSpeedRate.Pc(kv.Key):0}";
        }));
        TestContext.Out.WriteLine($"{set}: {files} session logs; run {Line(run)}");
        TestContext.Out.WriteLine($"{set}: swim {Line(swim)}");
        Assert.That(files, Is.GreaterThan(0));
        unread.Check();
        // every movement speed with 100+ run steps: the median run step is StateWalk's run speed (350) times CalcMsiR of the stat,
        // the 1.7 clip included (GMS2 stats 250 and 400)
        int checkedRows = 0;
        foreach (var (stat, l) in run) {
            if (l.Count < 100) continue;
            checkedRows++;
            Assert.That(l[l.Count / 2], Is.EqualTo(350 * MoveSpeedRate.Pc(stat)).Within(5).Percent, $"{set} run at movement speed {stat}");
        }
        Assert.That(checkedRows, Is.GreaterThan(set == "gms2" ? 10 : 4));
        // the KMS swims are at stat 100 and StateSwim's 350; the GMS2 swim base is not the KMS one (median 439 at stat 100)
        if (set == "kms2") Assert.That(swim[100][swim[100].Count / 2], Is.EqualTo(350f).Within(5).Percent);
    }
}
