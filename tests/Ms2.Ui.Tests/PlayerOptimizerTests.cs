using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// COptimizer's hiding of the other players (<see cref="PlayerOptimizer"/>): the optimalHide option's flags (FUN_14125ef90),
/// PC::vfunc_24's hide, the boss suppressors and the nearest-players selection (UpdateSelectedPlayers), over every value of the
/// option.
/// </summary>
public class PlayerOptimizerTests
{
    sealed class World : PlayerOptimizer.IWorld
    {
        public bool Loaded { get; set; } = true;
        public bool LocalInParty { get; set; }
        public readonly List<PlayerOptimizer.Pc> Pcs = new();
        public readonly Dictionary<int, (bool Hidden, bool Model)> Last = new();
        public int Calls;
        public void Players(PlayerOptimizer.PcList into)
        {
            into.Clear();
            foreach (var pc in Pcs) into.Add(pc);
        }
        public void Applied(int id, bool hidden, bool model)
        {
            Last[id] = (hidden, model);
            Calls++;
        }
        public void Add(int id, float distance, bool party = false, bool guild = false) => Pcs.Add(new(id, CharacterId(id), distance, party, guild));
        public static long CharacterId(int id) => 1L << 40 | (uint)id;
        public void Move(int id, float distance)
        {
            for (int i = 0; i < Pcs.Count; i++)
                if (Pcs[i].Id == id) Pcs[i] = Pcs[i] with { Distance = distance };
        }
    }

    static (World W, PlayerOptimizer O) Make()
    {
        var w = new World();
        w.Add(1, 500f);
        w.Add(2, 100f, party: true);
        w.Add(3, 300f, guild: true);
        w.Add(4, 200f);
        return (w, new PlayerOptimizer(w));
    }

    static int[] HiddenIds(PlayerOptimizer o, World w) => w.Pcs.Where(p => o.Hidden(p.Id)).Select(p => p.Id).OrderBy(x => x).ToArray();

    /// <summary>
    /// Every optimalHide (0, 1, 2) with every show flag and both hideBossBattle values, without a custom count: the flags and
    /// mode FUN_14125ef90 gives, and each PC's hide as PC::vfunc_24 sets it (a party member kept only with the local player
    /// in a party is UpdateSelectedPlayers' rule, not vfunc_24's; vfunc_24 keeps one with flag 2 always).
    /// </summary>
    [Test]
    public void TheOptionsFlagsHideTheOtherPlayers()
    {
        foreach (int optimalHide in new[] { 0, 1, 2 })
            for (int bits = 0; bits < 16; bits++)
            {
                bool party = (bits & 1) != 0, guild = (bits & 2) != 0, custom = (bits & 4) != 0, boss = (bits & 8) != 0;
                string what = $"optimalHide {optimalHide} party {party} guild {guild} custom {custom} boss {boss}";
                var (w, o) = Make();
                o.Configure(optimalHide, party, guild, custom, 0, boss);
                int flags = optimalHide == 0 ? 0 : 1 | (party ? 2 : 0) | (guild ? 4 : 0) | (custom ? 8 : 0);
                Assert.That((o.Flags, o.Mode, o.Enabled, o.Limit), Is.EqualTo((flags, optimalHide == 1 ? 1 : 0, boss, 0)), what);

                var want = new List<int>();
                if (flags != 0 && !boss)
                    foreach (var p in w.Pcs)
                        if (!(party && p.Party) && !(guild && p.Guild)) want.Add(p.Id);
                Assert.That(HiddenIds(o, w), Is.EqualTo(want.OrderBy(x => x).ToArray()), what);
                foreach (var p in w.Pcs)
                {
                    Assert.That(w.Last[p.Id].Model, Is.EqualTo(optimalHide != 1), $"{what}: mode 0 hides the model too");
                    Assert.That(o.OptimalHidden(p.Id), Is.EqualTo(flags != 0 && want.Contains(p.Id)), $"{what}: FUN_14161ce60 of {p.Id}");
                }
                Assert.That(o.OptimalHidden(99), Is.False, $"{what}: an object that is no PC");
            }
    }

    /// <summary>
    /// hideBossBattle: nobody hidden until a boss adds its suppressor (CNpc::vfunc_10, AddSuppressor -> SetSuppressed through
    /// the field's <see cref="OptimizerUpdate"/>), all hidden while one is left, shown again with the last gone
    /// (RemoveSuppressor); a class 3/4 boss turns the update off until then; without hideBossBattle the suppressors change nothing.
    /// </summary>
    [Test]
    public void TheBossSuppressorsHideOnlyInTheBossBattle()
    {
        var (w, o) = Make();
        var u = new OptimizerUpdate { SuppressedChanged = o.SetSuppressed };
        o.Configure(2, false, false, false, 0, true);
        Assert.That(HiddenIds(o, w), Is.Empty);
        u.BossAdded(1001, 3);
        u.BossAdded(1002, 5);
        Assert.That((o.Suppressed, u.Enabled), Is.EqualTo((true, false)));
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        u.BossRemoved(1001);
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 1, 2, 3, 4 }), "one boss left");
        Assert.That(u.Enabled, Is.False, "the update comes back with the last suppressor only");
        u.BossRemoved(1002);
        Assert.That((o.Suppressed, u.Enabled), Is.EqualTo((false, true)));
        Assert.That(HiddenIds(o, w), Is.Empty);
        u.BossRemoved(1002);
        Assert.That(o.Suppressed, Is.False, "a second removal does nothing");

        var (w2, o2) = Make();
        var u2 = new OptimizerUpdate { SuppressedChanged = o2.SetSuppressed };
        o2.Configure(2, false, false, false, 0, false);
        Assert.That(HiddenIds(o2, w2), Is.EqualTo(new[] { 1, 2, 3, 4 }));
        u2.BossAdded(1001, 5);
        u2.BossRemoved(1001);
        Assert.That(HiddenIds(o2, w2), Is.EqualTo(new[] { 1, 2, 3, 4 }), "not enabled: always hidden");
    }

    /// <summary>
    /// showCustom with a count: the nearest PCs past the party (the local player in one) and guild members are shown, the
    /// rest hidden; every 0.05 s the selection follows the distances; the limit 0 hides them all (ApplyModeToAllPlayers);
    /// a PC added is shown when selected; one removed leaves the selection.
    /// </summary>
    [Test]
    public void TheCustomCountShowsTheNearestPlayers()
    {
        var (w, o) = Make();
        w.LocalInParty = true;
        o.Configure(2, true, false, true, 2, false);
        Assert.That((o.Flags, o.Limit), Is.EqualTo((1 | 2 | 8, 2)));
        Assert.That(o.Selected.OrderBy(x => x), Is.EqualTo(new[] { 2, 4 }), "the party member, then the nearest (200)");
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 1, 3 }));

        w.Move(1, 50f);
        o.Update(0.04f);
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 1, 3 }), "no update before 0.05 s");
        o.Update(0.02f);
        Assert.That(o.Selected.OrderBy(x => x), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 3, 4 }), "the selection follows the distance");

        w.LocalInParty = false;
        w.Pcs[1] = w.Pcs[1] with { Distance = 600f, Party = false };
        o.Update(0.06f);
        Assert.That(o.Selected.OrderBy(x => x), Is.EqualTo(new[] { 1, 4 }), "out of the party the old member is one of the others");
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 2, 3 }));

        w.Add(5, 10f);
        o.PlayerAdded(w.Pcs[^1]);
        Assert.That(o.Hidden(5), Is.True, "not selected yet");
        o.Update(0.06f);
        Assert.That(o.Selected.OrderBy(x => x), Is.EqualTo(new[] { 1, 5 }));
        w.Pcs.RemoveAt(w.Pcs.Count - 1);
        o.RemovePlayer(5);
        Assert.That(o.Selected, Is.EqualTo(new[] { 1 }));
        Assert.That(o.Hidden(5), Is.False, "its hide goes with it");

        o.Configure(2, true, false, true, 0, false);
        Assert.That(o.Selected, Is.Empty);
        Assert.That(HiddenIds(o, w), Is.EqualTo(new[] { 1, 2, 3, 4 }), "limit 0: the flags for all (ApplyModeToAllPlayers)");
    }

    /// <summary>
    /// The equal distances keep the world's order (std::list::sort is stable); hideBossBattle stops the selection's update
    /// outside a boss battle; the guild member is kept with flag 4 without the party rule.
    /// </summary>
    [Test]
    public void TheSelectionIsStableAndWaitsOutsideTheBossBattle()
    {
        var w = new World();
        for (int i = 1; i <= 5; i++) w.Add(i, 100f, guild: i == 5);
        var o = new PlayerOptimizer(w);
        o.Configure(2, false, true, true, 3, false);
        Assert.That(o.Selected.OrderBy(x => x), Is.EqualTo(new[] { 1, 2, 5 }));

        var (w2, o2) = Make();
        o2.Configure(2, false, false, true, 1, true);
        int calls = w2.Calls;
        w2.Move(1, 1f);
        o2.Update(1f);
        Assert.That(w2.Calls, Is.EqualTo(calls), "enabled and not suppressed: no update");
        o2.SetSuppressed(true);
        o2.Update(0.06f);
        Assert.That(o2.Selected, Is.EqualTo(new[] { 1 }));
        Assert.That(HiddenIds(o2, w2), Is.EqualTo(new[] { 2, 3, 4 }));
    }

    /// <summary>
    /// The preloaded players (AddPreloadPlayer, flags other than 0 and 1) take the flags at the next update; none are kept
    /// with flags 1; nothing happens without a loaded world.
    /// </summary>
    [Test]
    public void ThePreloadedPlayersTakeTheFlagsAtTheNextUpdate()
    {
        var (w, o) = Make();
        o.Configure(2, true, false, false, 0, false);
        w.Move(2, 50f);
        int calls = w.Calls;
        o.AddPreloadPlayer(World.CharacterId(2));
        Assert.That(w.Calls, Is.EqualTo(calls));
        o.Update(0.01f);
        Assert.That(w.Calls, Is.EqualTo(calls + 1), "the preloaded one only");
        o.Update(0.01f);
        Assert.That(w.Calls, Is.EqualTo(calls + 1), "once");

        var (w1, o1) = Make();
        o1.Configure(2, false, false, false, 0, false);
        calls = w1.Calls;
        o1.AddPreloadPlayer(World.CharacterId(2));
        o1.Update(0.01f);
        Assert.That(w1.Calls, Is.EqualTo(calls), "flags 1: no preload");

        var (w0, o0) = Make();
        w0.Loaded = false;
        o0.Configure(2, false, false, false, 0, false);
        Assert.That((w0.Calls, o0.OptimalHidden(1)), Is.EqualTo((0, false)));
    }

    /// <summary>The selection's update allocates nothing once its lists have grown (<see cref="Alloc.Least(Action)"/>: a
    /// window's JIT compile is not the update's).</summary>
    [Test]
    public void TheUpdateAllocatesNothing()
    {
        var w = new World();
        for (int i = 1; i <= 40; i++) w.Add(i, i * 10f);
        var o = new PlayerOptimizer(w);
        o.Configure(2, false, false, true, 10, false);
        int n = 0;
        // a first run outside the windows: Update's compiles and tier-ups (spread over two windows when other tests run in
        // parallel) happen here, and the windows read only the calls
        for (int i = 0; i < 1000; i++, n++)
        {
            w.Move(1 + n % 40, (n * 37) % 400);
            o.Update(0.06f);
        }
        Assert.That(Alloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++, n++)
            {
                w.Move(1 + n % 40, (n * 37) % 400);
                o.Update(0.06f);
            }
        }), Is.Zero);
    }
}
