using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Guide;
using Ms2.Ui.Hud;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scripted headless/Xvnc check (res://tests/quest_bundle.tscn) covering all 4 Quests bundle items on KMS and GMS2:
/// 1) IDs 672, 673: QuestDialogController hosts type-2 item condition slots and job-filtered reward + guild coin slots
///    in uiquestdialog (optionally capturing a PNG shot via --shot &lt;path&gt; under Xvnc);
/// 2) XC-3: QuestUserFindAction (key 7) polls user_find (0x11f) quests within InteractionDistance and sends Quest mode 0x1c;
/// 3) ID 63: LivePortals.ResolvePose finds server-added runtime portals for summon-portal triggers and mode-3/mode-1 updates;
/// 4) ID 374: QuestNavigationFinders.NearestNpc measures 3D distance from the mount when riding.
/// </summary>
public partial class QuestBundleCheck : Node
{
    sealed class SimpleQuestState : IQuestState
    {
        public readonly List<Ms2.Quest.QuestRecord> List = new();
        public IReadOnlyList<Ms2.Quest.QuestRecord> Records => List;
        public Ms2.Quest.QuestRecord Get(int questId) => List.FirstOrDefault(r => r.Id == questId);
        public bool CanStart(int questId) => false;
        public int PlayerLevel => 50;
        public long CharacterId => 1001;
        public bool NpcFieldOpen(int npcId, int fieldId) => false;
    }

    sealed class MemoryFolder : ICharacterFolder
    {
        public string Read(string file) => null;
        public void Write(string file, string text) { }
    }

    readonly List<string> fails = new();
    string shotPath;
    bool beforeShotMode;
    MovieDialog dialog;
    QuestDialogController controller;
    UiModel model;
    int pickedQuestId;
    int waitFrames;
    bool finishScheduled;

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--shot" && i + 1 < args.Length) shotPath = args[++i];
            else if (args[i] == "--before-shot") beforeShotMode = true;
        }

        try
        {
            if (!beforeShotMode) RunNonVisualChecks();
            StartQuestDialogCheck();
        }
        catch (Exception e)
        {
            fails.Add("threw " + e);
            Finish();
        }
    }

    public override void _Process(double delta)
    {
        if (finishScheduled || dialog == null) return;
        if (--waitFrames > 0) return;
        finishScheduled = true;
        try
        {
            if (!string.IsNullOrEmpty(shotPath))
            {
                var img = GetViewport().GetTexture()?.GetImage();
                Check(img != null, "viewport image missing for --shot");
                if (img != null)
                {
                    var err = img.SavePng(shotPath);
                    Check(err == Error.Ok, $"SavePng failed: {err}");
                    GD.Print($"quest_bundle: saved shot to {shotPath} ({img.GetWidth()}x{img.GetHeight()})");
                }
            }
            if (!beforeShotMode)
            {
                // Verify ClearOpened on RefreshDetail, and on direct UiHost.Unload() without Close()
                controller.RefreshDetail();
                Check(!model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)),
                    "RefreshDetail must clear QuestDialog_ item slots");
                controller.SelectQuest(pickedQuestId);
                Check(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)),
                    "re-select before unload check must host QuestDialog_ item slots");
                dialog.Host.Unload();
                Check(!model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_", StringComparison.Ordinal)),
                    "direct UiHost.Unload() without Close() must clear QuestDialog_ item slots");
            }
            else
            {
                controller.Close();
            }
        }
        catch (Exception e)
        {
            fails.Add("threw in _Process: " + e);
        }
        Finish();
    }

    void Finish()
    {
        foreach (var f in fails) GD.Print("quest_bundle FAIL: " + f);
        GD.Print(fails.Count == 0 ? "quest_bundle OK" : $"quest_bundle {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void StartQuestDialogCheck()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        string locale = LobbyFeatures.LocaleOf(packs);
        var lang = GameOptions.StringLanguage;
        var quests = QuestTable.Load(packs, new[] { lang, "en", "kr" }, locale, f => LobbyFeatures.IsEnabled(packs, f));
        var tables = GameTables.Shared(packs, lang);

        // Prefer a quest with BOTH a type-2 item condition and at least one choice reward matching job 10
        QuestData best = null, type2Only = null, rewardOnly = null, guildCoin = null;
        foreach (var q in quests.Quests)
        {
            bool hasType2 = q.Conditions.Any(c => c.Type == 2 && tables.Items.Get((int)c.Code.FirstValue) != null);
            bool hasReward = q.Complete.ChoiceRewards.Any(r => r.ItemId != 0 && tables.Items.Get(r.ItemId) is { } d && d.IsJobRecommended(10));
            if (hasType2 && hasReward && best == null) best = q;
            if (hasType2 && type2Only == null) type2Only = q;
            if (hasReward && rewardOnly == null) rewardOnly = q;
            if (q.Complete.GuildCoin > 0 && guildCoin == null) guildCoin = q;
        }
        var picked = best ?? type2Only ?? rewardOnly;
        Check(picked != null, "no quest with type-2 condition or choice reward in dataset");
        Check(type2Only != null, "no quest with type-2 item condition in dataset");
        Check(rewardOnly != null, "no quest with job-10 choice reward in dataset");
        Check(guildCoin != null, "no quest with guild coin reward in dataset");
        if (picked == null) { Finish(); return; }

        var state = new SimpleQuestState();
        foreach (var q in new[] { picked, type2Only, rewardOnly, guildCoin }.Where(x => x != null).Distinct())
            state.List.Add(new Ms2.Quest.QuestRecord(q.Id, 1, 0, 0, 0, false, false));

        var assets = new UiAssets(packs);
        model = new UiModel(tables) { HasLocalPlayer = true };
        model.Player.JobGroup = 10;
        var log = new QuestLog(quests, state);
        controller = new QuestDialogController
        {
            Log = log,
            OpenTab = log.TabOfQuest(picked.Id) is >= 0 and < 4 ? log.TabOfQuest(picked.Id) : 0,
            OpenSubTab = 1,
        };
        dialog = new MovieDialog(assets, controller, model, new Vector2I(1280, 720));
        AddChild(dialog);
        Check(dialog.Loaded, "uiquestdialog failed to load");
        if (!dialog.Loaded) { Finish(); return; }
        dialog.Step(8);

        if (beforeShotMode)
        {
            pickedQuestId = picked.Id;
        controller.SelectQuest(picked.Id);
            dialog.Step(10);
            waitFrames = 8;
            return;
        }
        // Verify guild coin quest slots first
        if (guildCoin != null)
        {
            controller.SelectQuest(guildCoin.Id);
            Check(model.ItemSlots.Values.Any(s => s.Item?.ItemId == QuestDetail.GuildCoinItemId),
                $"guild coin quest {guildCoin.Id} did not host guild coin slot 0x1c9c6dd");
        }

        // Verify type-2 condition quest slots
        if (type2Only != null)
        {
            controller.SelectQuest(type2Only.Id);
            Check(model.ItemSlots.Keys.Any(k => k.StartsWith("QuestDialog_summary", StringComparison.Ordinal)),
                $"type-2 quest {type2Only.Id} did not host QuestDialog_summary* slot");
        }

        // Select our showcase quest (ideally having BOTH type-2 condition icon AND choice reward icons)
        pickedQuestId = picked.Id;
        controller.SelectQuest(picked.Id);
        dialog.Step(10);
        int summarySlots = model.ItemSlots.Keys.Count(k => k.StartsWith("QuestDialog_summary", StringComparison.Ordinal));
        int rewardSlots = model.ItemSlots.Keys.Count(k => k.StartsWith("QuestDialog_reward", StringComparison.Ordinal));
        GD.Print($"quest_bundle: locale={locale} quest={picked.Id} summarySlots={summarySlots} rewardSlots={rewardSlots}");
        if (best != null)
        {
            Check(summarySlots > 0, $"quest {picked.Id} expected summary item slots");
            Check(rewardSlots > 0, $"quest {picked.Id} expected reward item slots");
        }
        else
        {
            Check(summarySlots + rewardSlots > 0, $"quest {picked.Id} expected at least one item slot");
        }
        foreach (var kv in model.ItemSlots)
            if (kv.Key.StartsWith("QuestDialog_", StringComparison.Ordinal))
                Check(controller.GetBinding(kv.Key) != null, $"GetBinding({kv.Key}) returned null");

        waitFrames = string.IsNullOrEmpty(shotPath) ? 2 : 8;
    }

    void RunNonVisualChecks()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        float interactionDist = World.FieldContents.Constants(packs).Float("InteractionDistance", 0f);
        Check(interactionDist > 0f, $"InteractionDistance constant should be > 0, got {interactionDist}");

        // XC-3: QuestUserFindAction (key 7) + LiveSession.ActionKeyCode mapping + mode 0x1c packet
        var live = new LiveSession();
        AddChild(live);
        Check(live.ActionKeyCode(ActionKeyTarget.QuestUserFind) == QuestUserFindAction.ActionKey,
            "LiveSession.ActionKeyCode(QuestUserFind) must return 7");

        var ufTable = new QuestTable("KR", _ => true);
        ufTable.AddQuests(XDocument.Parse(@"<ms2><quest id=""70099""><basic chapterID=""1"" questType=""2"" standardLevel=""10"" /><condition type=""user_find"" target=""dict:{jobId:30, level:10 60}"" value=""1"" /></quest></ms2>"));
        ufTable.BuildIndexes();
        var ufState = new SimpleQuestState();
        ufState.List.Add(new Ms2.Quest.QuestRecord(70099, 1, 0, 0, 0, false, false));
        var cands = new List<UserFindCandidate>
        {
            new() { CharacterId = 5555, Name = "WizardPc", Position = new System.Numerics.Vector3(interactionDist, 0, 0), Hp = 100, JobGroup = 30, Level = 35 },
        };
        var uf = new QuestUserFindAction();
        Check(uf.Poll(0, 1001, 0, System.Numerics.Vector3.Zero, interactionDist, ufTable, ufState, cands),
            "QuestUserFindAction.Poll must succeed at InteractionDistance");
        var req = uf.Use(id => id == 5555);
        Check(req != null && req.Op == Outbound.Quest && req.QuestId == 70099 && req.CharacterId == 5555,
            "QuestUserFindAction.Use must produce QuestUserFindRequest");
        var bw = new ByteWriter();
        req.Write(bw);
        var br = new ByteReader(bw.Buffer.AsSpan(0, bw.Length).ToArray());
        Check(br.ReadByte() == 0x1c && br.ReadInt() == 70099 && br.ReadLong() == 5555 && br.Available == 0,
            "QuestUserFindRequest wire bytes must be mode 0x1c + i32 quest + i64 char");
        // Failed poll (out of range / teleport away) must clear stale target so Use() returns null
        Check(!uf.Poll(0, 1001, 0, System.Numerics.Vector3.Zero, interactionDist - 0.5f, ufTable, ufState, cands),
            "QuestUserFindAction.Poll must reject beyond InteractionDistance");
        Check(uf.TargetCharacterId == 0 && uf.QuestId == 0 && uf.Use(id => id == 5555) == null,
            "failed QuestUserFindAction.Poll must clear stale target");
        // LiveSession session reset must leave user_find state clean
        live.ResetSessionCaches();
        Check(!live.UserFindPolled, "ResetSessionCaches must leave UserFindPolled false");
        // CollectShownEquipIds collects both gear and outfit-2 layers without filtering
        var equipIds = new List<int>();
        QuestUserFindAction.CollectShownEquipIds(equipIds,
            new[] { new EquipItem { Id = 11500001, Slot = EquipSlot.CL } },
            new[] { new EquipItem { Id = 12000003, Slot = EquipSlot.CP } });
        Check(equipIds.Count == 2 && equipIds[0] == 11500001 && equipIds[1] == 12000003,
            "CollectShownEquipIds must include both gear and outfit2 items");
        string ufCaption = QuestUserFindAction.Caption(70099, "WizardPc", tables.Common);
        GD.Print($"quest_bundle: user_find range={interactionDist}, captionPresent={!string.IsNullOrEmpty(ufCaption)}");
        live.QueueFree();

        // ID 63: runtime-spawned portal lookup in LivePortals + GuideQuests summon portal trigger
        var portals = new LivePortals(2000001, null, null, null);
        portals.Attach(Array.Empty<FieldEntity>());
        portals.Apply(new FieldPortalMessage
        {
            Mode = 0, Id = 88, Type = 4, Visible = true, Enabled = true,
            Position = new System.Numerics.Vector3(100, 200, 300),
            Rotation = new System.Numerics.Vector3(0, 0, 45),
            Dimension = new System.Numerics.Vector3(200, 200, 250),
        });
        var pose = LivePortals.ResolvePose(portals, 88);
        Check(pose.HasValue && pose.Value.Position == new Vec3(100, 200, 300),
            "LivePortals.ResolvePose must find runtime-spawned portal");
        var guide = new GuideManager(new GuideWorld());
        guide.Load(new GuideTable());
        GuideQuests.OnQuest(guide, new QuestMessage.SummonPortal(2000001, 88, 1000), null, false,
            id => LivePortals.ResolvePose(portals, id) != null);
        Check(guide.CheckTrigger(GuideTrigger.QuestSummonPortal, 0, null),
            "GuideQuests must fire QuestSummonPortal trigger for runtime portal");

        // ID 374: QuestNavigationFinders.NearestNpc measures from mount when riding
        var npcs = new List<(int NpcId, Vec3 Position, bool Dead)>
        {
            (11000001, new Vec3(0, 0, 0), false),
            (11000001, new Vec3(1000, 0, 0), false),
        };
        var ids = new HashSet<int> { 11000001 };
        var footHit = QuestNavigationFinders.NearestNpc(npcs, ids, new Vec3(100, 0, 0), mountPos: null);
        var mountHit = QuestNavigationFinders.NearestNpc(npcs, ids, new Vec3(100, 0, 0), mountPos: new Vec3(900, 0, 0));
        Check(footHit.HasValue && footHit.Value.X == 0 && mountHit.HasValue && mountHit.Value.X == 1000,
            "QuestNavigationFinders.NearestNpc must measure from mount position when riding");
    }
}
