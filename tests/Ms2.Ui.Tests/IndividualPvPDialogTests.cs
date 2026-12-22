using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Maple2.PacketLib.Tools;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>UIIndividualPvPDialog (uiindividualpvpdialog.cpp, 0x4ed1) on its movie (needs MS2_DATA): the arena buttons, the picked
/// arena's texts, banner and reward slots for every arena row, the register / unregister / join sends and every refusal, the
/// button state and the last page setting.</summary>
[DataFixture]
public class IndividualPvPDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static void Setup()
    {
        var d = DataSets.Dir();
        packs ??= TestData.Packs(d);
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.TryGetValue(file, out var t) ? t : null;
        public void Write(string file, string text) => Files[file] = text;
    }

    sealed class Env
    {
        public IndividualPvPDialogController C;
        public Runtime Run;
        public UiModel Model;
        public readonly List<IOutPacket> Sent = new();
        public readonly List<MessageBoxData> Boxes = new();
        public bool HasPc = true, Buff, Dead;
        public int Level = 60;
        public int? Field = 2000001;
        public object Child(string name) => C.Host.Child(name);
        public object Get(object o, string member) => C.Host.Get(o, member);
        public bool Visible(string name) => Ms2.Avm2.Rt.ToBoolean(Get(Child(name), "visible"));
    }

    static Env Open(PvpManager pvp = null, MemoryFolder folder = null)
    {
        Setup();
        var t = tables;
        var e = new Env();
        var c = new IndividualPvPDialogController(pvp)
        {
            Common = id => t.Common(id),
            Send = e.Sent.Add,
            ShowBox = e.Boxes.Add,
            HasOwnPc = () => e.HasPc,
            HasPenaltyBuff = () => e.Buff,
            OwnLevel = () => e.Level,
            OwnDead = () => e.HasPc ? e.Dead : null,
            FieldId = () => e.Field,
        };
        e.C = c;
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        e.Run = rt;
        e.Model = new UiModel(t);
        var h = new UiHost(p, c, e.Model) { Folder = folder, ClientStageW = 1920, ClientStageH = 1080 };
        Assert.That(h.Load(), Is.True, c.Movie + " load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 3; i++) p.Tick();
        return e;
    }

    static byte[] Bytes(IOutPacket p) { var w = new ByteWriter(); p.Write(w); return w.Buffer.AsSpan(0, w.Length).ToArray(); }

    static PvpManager Manager(int state, int selection)
    {
        var m = new PvpManager(new PvpRankingList());
        m.SetPvPState(state, selection);
        return m;
    }

    /// <summary>The open (OnLoadComplete @0x1412ca0f0) on each data set: three arena buttons named from the arena strings, the first
    /// arena shown (its name, banner and reward slots), arena 2 disabled with the renovation label, only register visible.</summary>
    [Test, GameData]
    public void TheOpenNamesTheArenasAndShowsTheFirst()
    {
        var e = Open();
        var c = e.C;
        Assert.That(e.Run.Errors, Is.Empty);
        Assert.That(c.ArenaButtons, Is.EqualTo(new[] { 1, 2, 3 }));
        var arenas = tables.IndividualArenas;
        Assert.That(arenas.Loaded, Is.True, "individualarena.xml loads");
        foreach (int i in c.ArenaButtons)
            Assert.That(e.Get(e.Child("m_arena" + i), "label"), Is.EqualTo(tables.IndividualArenaTexts[arenas.Get(i).NameId]).And.Not.Empty, "arena " + i);
        Assert.That(c.Selected, Is.EqualTo(1));
        Assert.That(e.Get(e.Child("m_arenaName"), "text"), Is.EqualTo(tables.IndividualArenaTexts[arenas.Get(1).NameId]));
        Assert.That(c.BannerPath, Is.EqualTo(arenas.Get(1).BannerPath).And.Not.Empty);
        Assert.That(Rt.ToBoolean(e.Get(e.Child("m_arena1"), "selected")), Is.True);
        Assert.That(Rt.ToBoolean(e.Get(e.Child("m_arena2"), "enabled")), Is.False);
        Assert.That(e.Get(e.Child("m_arena2"), "label2"), Is.EqualTo(IndividualPvPDialogController.RenovationLabel));
        Assert.That(e.Visible("m_registPVP"), Is.True);
        Assert.That(e.Visible("m_unregistPVP") || e.Visible("m_joinPVP"), Is.False);
    }

    /// <summary>The whole list on each data set: every IndividualArena row has its name and detail strings, a banner, a field and
    /// reward items the item table makes (an id of 0 binds ""); every row but 2 picked shows its texts, banner and reward slots (BindRewardIcon); arena 2
    /// is never picked (SelectArena returns).</summary>
    [Test, GameData]
    public void EveryArenaRowShowsItsTextsBannerAndRewards()
    {
        var e = Open();
        var c = e.C;
        var arenas = tables.IndividualArenas;
        var rows = arenas.Rows.ToList();
        int shown = 0, rewards = 0, noReward = 0;
        Assert.That(rows.Select(r => r.ArenaType), Is.EqualTo(new[] { 1, 2, 3 }));
        foreach (var row in rows)
        {
            Assert.That(tables.IndividualArenaTexts.GetValueOrDefault(row.NameId), Is.Not.Empty, $"arena {row.ArenaType} name");
            Assert.That(tables.IndividualArenaTexts.GetValueOrDefault(row.DetailId), Is.Not.Empty, $"arena {row.ArenaType} detail");
            Assert.That(row.BannerPath, Is.Not.Empty, $"arena {row.ArenaType} banner");
            Assert.That(row.FieldId, Is.Not.Zero, $"arena {row.ArenaType} field");
            foreach (uint item in new[] { row.RewardItemId1, row.RewardItemId2 })
            {
                if (item == 0) { noReward++; continue; }
                Assert.That(Item.Create(tables.Items, (int)item, 1), Is.Not.Null, $"arena {row.ArenaType} reward {item}");
                rewards++;
            }
            int before = c.Selected;
            c.OnClickArena(row.ArenaType);
            Assert.That(e.Run.Errors, Is.Empty);
            if (row.ArenaType == 2) { Assert.That(c.Selected, Is.EqualTo(before), "arena 2 is never shown"); continue; }
            Assert.That(c.Selected, Is.EqualTo(row.ArenaType));
            Assert.That(e.Get(e.Child("m_arenaName"), "text"), Is.EqualTo(tables.IndividualArenaTexts[row.NameId]));
            Assert.That(c.BannerPath, Is.EqualTo(row.BannerPath));
            string Key(uint id) => id == 0 ? "" : "IndividualPvPDialog_" + id;      // BindRewardIcon: "" for an item CItem cannot make
            Assert.That(c.RewardBindings, Is.EqualTo((Key(row.RewardItemId1), Key(row.RewardItemId2))));
            foreach (var key in new[] { Key(row.RewardItemId1), Key(row.RewardItemId2) }.Where(k => k != ""))
                Assert.That(e.Model.ItemSlots.ContainsKey(key), Is.True, key);
            shown++;
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {rows.Count} arena rows, {shown} shown (arena 2 never), {rewards} reward items made, {noReward} empty reward ids");
        c.Close();
        Assert.That(e.Model.ItemSlots.Keys.Where(k => k.StartsWith("IndividualPvPDialog_")), Is.Empty, "the close releases the slots");
    }

    /// <summary>FUN_1412cb4e0: each refusal shows its box and sends nothing; with none, Pvp 9 with the shown arena (u8 9, i32).</summary>
    [Test, GameData]
    public void TheRegisterRefusesOrSendsTheShownArena()
    {
        var e = Open(Manager(1, 3));
        e.C.OnRegister();
        Assert.That(e.Boxes.Single().Msg, Is.EqualTo(tables.Common(IndividualPvPDialogController.RegisteredBox)).And.Not.Empty);

        e = Open();
        e.HasPc = false;
        e.C.OnRegister();
        Assert.That(e.Boxes, Is.Empty, "no own PC: nothing");
        e.HasPc = true; e.Buff = true;
        e.C.OnRegister();
        Assert.That(e.Boxes.Single().Msg, Is.EqualTo(tables.Common(IndividualPvPDialogController.PenaltyBuffBox)).And.Not.Empty);
        e.Boxes.Clear(); e.Buff = false; e.Level = 49;
        e.C.OnRegister();
        Assert.That(e.Boxes.Single().Msg, Is.EqualTo(tables.Common(IndividualPvPDialogController.LevelBox)).And.Not.Empty);
        Assert.That(e.Sent, Is.Empty);

        e.Boxes.Clear(); e.Level = 50;
        e.C.OnClickArena(3);
        e.C.OnRegister();
        Assert.That(e.Boxes, Is.Empty);
        Assert.That(Bytes(e.Sent.Single()), Is.EqualTo(new byte[] { 9, 3, 0, 0, 0 }));
        Assert.That(e.Sent.Single().Op, Is.EqualTo(Outbound.Pvp));
    }

    /// <summary>SendPVPMode10: only while registered (state 1), Pvp 10 (u8 only).</summary>
    [Test, GameData]
    public void TheUnregisterSendsOnlyWhileRegistered()
    {
        foreach (int state in new[] { 0, 2 })
        {
            var e = Open(Manager(state, 1));
            e.C.OnUnregister();
            Assert.That(e.Sent, Is.Empty, "state " + state);
        }
        var r = Open(Manager(1, 1));
        r.C.OnUnregister();
        Assert.That(Bytes(r.Sent.Single()), Is.EqualTo(new byte[] { 10 }));
    }

    /// <summary>CPVPManager::SendCancelRequest (the join button): only while matched (state 2); no own PC or no row of the selection:
    /// nothing; dead: the box of 0x42e; in the arena's field already: 0x42f; else Pvp 0x0b (u8 only).</summary>
    [Test, GameData]
    public void TheJoinRefusesOrSendsTheJoin()
    {
        var idle = Open(Manager(1, 1));
        idle.C.OnJoin();
        Assert.That(idle.Sent.Count + idle.Boxes.Count, Is.Zero, "registered, not matched");

        var noRow = Open(Manager(2, 9));
        noRow.C.OnJoin();
        Assert.That(noRow.Sent.Count + noRow.Boxes.Count, Is.Zero, "no arena row");

        var e = Open(Manager(2, 1));
        e.HasPc = false;
        e.C.OnJoin();
        Assert.That(e.Sent.Count + e.Boxes.Count, Is.Zero, "no own PC");
        e.HasPc = true; e.Dead = true;
        e.C.OnJoin();
        Assert.That(e.Boxes.Single().Msg, Is.EqualTo(tables.Common(PvpManager.DeadJoinBox)).And.Not.Empty);
        e.Boxes.Clear(); e.Dead = false; e.Field = (int)tables.IndividualArenas.Get(1).FieldId;
        e.C.OnJoin();
        Assert.That(e.Boxes.Single().Msg, Is.EqualTo(tables.Common(PvpManager.InArenaFieldBox)).And.Not.Empty);
        Assert.That(e.Sent, Is.Empty);
        e.Boxes.Clear(); e.Field = null;
        e.C.OnJoin();
        Assert.That(e.Boxes, Is.Empty);
        Assert.That(Bytes(e.Sent.Single()), Is.EqualTo(new byte[] { 0x0b }));
    }

    /// <summary>FUN_1412cacc0 and Refresh: the shown arena's state picks the one visible button (register for another arena); while
    /// registered the selection's m_effect plays "play" after a refresh and stops at "show" after a button update; otherwise every
    /// effect stops at "hide".</summary>
    [Test, GameData]
    public void TheButtonsFollowTheStateOfTheShownArena()
    {
        var pvp = Manager(0, 0);
        var e = Open(pvp);
        (bool R, bool U, bool J) Buttons() => (e.Visible("m_registPVP"), e.Visible("m_unregistPVP"), e.Visible("m_joinPVP"));
        object Effect(int i) => e.C.Host.Child("m_effect", e.Child("m_arena" + i));
        Assert.That(Effect(1), Is.Not.Null, "m_arena1.m_effect");
        pvp.SetPvPState(1, 1); e.C.Refresh();
        Assert.That(Buttons(), Is.EqualTo((false, true, false)));
        Assert.That(e.Get(Effect(1), "currentLabel"), Is.EqualTo("play"), "registered: the selection's effect plays");
        Assert.That(e.Get(Effect(3), "currentLabel"), Is.EqualTo("hide"));
        e.C.UpdateButtons();
        Assert.That(e.Get(Effect(1), "currentLabel"), Is.EqualTo("show"), "UpdateArenaEffect(false) stops at show");
        pvp.SetPvPState(2, 1); e.C.Refresh();
        Assert.That(Buttons(), Is.EqualTo((false, false, true)));
        Assert.That(e.Get(Effect(1), "currentLabel"), Is.EqualTo("hide"), "matched: every effect hidden");
        pvp.SetPvPState(1, 3); e.C.Refresh();
        Assert.That(Buttons(), Is.EqualTo((true, false, false)), "another arena registered: register");
        e.C.OnClickArena(3);
        Assert.That(Buttons(), Is.EqualTo((false, true, false)));
        Assert.That(e.Run.Errors, Is.Empty);
    }

    /// <summary>vfunc_53 / vfunc_54: the shown arena is saved as Convenience/lastPage and the next open shows it; a saved 2 shows the
    /// first arena.</summary>
    [Test, GameData]
    public void TheLastPageIsSavedAndShownOnTheNextOpen()
    {
        var folder = new MemoryFolder();
        var e = Open(folder: folder);
        e.C.OnClickArena(3);
        e.C.SaveTransform();
        Assert.That(folder.Files["IndividualPvPDialog.xml"], Does.Contain("lastPage=\"3\""));
        var next = Open(folder: folder);
        Assert.That(next.C.Selected, Is.EqualTo(3));
        folder.Files["IndividualPvPDialog.xml"] = folder.Files["IndividualPvPDialog.xml"].Replace("lastPage=\"3\"", "lastPage=\"2\"");
        Assert.That(Open(folder: folder).C.Selected, Is.EqualTo(1));
    }

    /// <summary>The file replaced while the dialog is up (a settings import): the imported page stays until another arena is picked.</summary>
    [Test, GameData]
    public void AnImportedLastPageIsNotOverwrittenByTheOpenDialog()
    {
        var folder = new MemoryFolder();
        var e = Open(folder: folder);
        e.C.SaveTransform();
        folder.Files["IndividualPvPDialog.xml"] = folder.Files["IndividualPvPDialog.xml"].Replace("lastPage=\"1\"", "lastPage=\"3\"");
        e.C.ReloadAfterImport();
        e.C.SaveTransform();
        Assert.That(folder.Files["IndividualPvPDialog.xml"], Does.Contain("lastPage=\"3\""), "the page of the replaced file");
        e.C.OnClickArena(3);
        e.C.SaveTransform();
        e.C.OnClickArena(1);
        e.C.SaveTransform();
        Assert.That(folder.Files["IndividualPvPDialog.xml"], Does.Contain("lastPage=\"1\""), "the player's own pick after it");
    }

    /// <summary>The wait labels (UpdateWaitTimeLabels) after Pvp 12: arena 2 keeps the renovation label.</summary>
    [Test, GameData]
    public void TheWaitLabelsSkipArenaTwo()
    {
        var pvp = Manager(0, 0);
        pvp.ReadValues(new[] { new PvpPair(1, 0), new PvpPair(2, 60000), new PvpPair(3, 11 * 60000) });
        var e = Open(pvp);
        Assert.That(e.Get(e.Child("m_arena1"), "label2"), Is.EqualTo(tables.Common(0x425)));
        Assert.That(e.Get(e.Child("m_arena3"), "label2"), Is.EqualTo(tables.Common(0x427)));
        Assert.That(e.Get(e.Child("m_arena2"), "label2"), Is.EqualTo(IndividualPvPDialogController.RenovationLabel));
    }
}
