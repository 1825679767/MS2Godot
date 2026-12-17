using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless/display check (res://tests/inventory_bundle_wiring.tscn, KMS and GMS2 data) for the inventory &amp; item-use
/// bundle in a real HudScene with LiveSession:
/// 1. ItemSlotSources.GemstoneLevel, LapenshardLevel and QuestMark are wired and emit "enchant", "questBeginAble" /
///    "questProgress"; flag 0x80 emits "slotHint" (ASSlot::SetSlotHintString).
/// 2. ItemLockDialog docks beside an open inventory (vfunc_43), switches tabs refreshing inventory seals (OnChangeTab),
///    runs Tick (vfunc_15), and opens inventory via openWindowPos when opened with inventory closed (vfunc_66).
/// 3. ItemExtractionScrollDialog sets inventory ButtonMode 4 and seals 0-tries items while leaving 1-try items unsealed.
/// 4. ItemUse mode 4 notifyDlg ("TimeRunEventDialog") opens TimeRunEventDialog; mode 6 BeautyRequested has a live HUD subscriber.
/// 5. ItemBook.CountById, InventoryCount.CanUse (PC bang, VIP, wedding, score, skin layer 2) and InventoryView.StackRoom
///    (UGC cube texture owner match) are wired through LiveSession.
/// 6. Weapon min/max attack stat names (0x1b/0x1c) are non-empty on both KMS and GMS2.
/// Optional --shot-dir DIR captures PNG screenshots of the visual inventory/lock/timerun states.
/// Quits with 0 when all pass, else 1.
/// </summary>
public partial class InventoryBundleWiringCheck : Node
{
    public override void _Ready()
    {
        GetTree().Root.Size = new Vector2I(1280, 720);
        var session = new LiveSession();
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new InventoryBundleWiringDriver(session));
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

public partial class InventoryBundleWiringDriver : Node
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    readonly LiveSession session;
    Ms2.Net.TcpTransport fakeGame;
    readonly ulong startMs = Time.GetTicksMsec();
    readonly List<string> fails = new();
    string shotDir;
    HudScene hud;
    int wait;
    bool started;

    public InventoryBundleWiringDriver(LiveSession s)
    {
        session = s;
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == "--shot-dir") shotDir = args[i + 1];
    }

    void Check(bool ok, string what)
    {
        if (!ok) { fails.Add(what); GD.Print("inventory_bundle FAIL: " + what); }
    }

    void Finish(bool ok, string summary)
    {
        typeof(LiveSession).GetField("game", Private)?.SetValue(session, null);
        fakeGame?.Dispose();
        fakeGame = null;
        typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
        if (!session.IsInsideTree()) session.Free();
        GD.Print("inventory_bundle: " + (ok ? "OK " : "FAIL ") + summary);
        GetTree().Quit(ok ? 0 : 1);
        SetProcess(false);
    }

    async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    async Task<bool> Until(Func<bool> cond, int maxFrames)
    {
        for (int i = 0; i < maxFrames && !cond(); i++) await Frames(1);
        return cond();
    }

    T Field<T>(string name) where T : class => typeof(HudScene).GetField(name, Private)?.GetValue(hud) as T;
    bool IsOpen(string field) => Field<UiController>(field) is { IsClosed: false };

    void Shot(string file)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        GetViewport().GetTexture().GetImage()?.SavePng(Path.Combine(shotDir, file));
    }

    static Dictionary<string, object> BuildSlot(UiModel model, Item item, int flags)
    {
        var list = new List<(string, object)>();
        ItemSlot.Build(list, item, true, flags, model, model.ItemSlotSources);
        var map = new Dictionary<string, object>();
        foreach (var (k, v) in list) map[k] = v;
        return map;
    }

    async Task Run()
    {
        var model = Field<UiModel>("hudModel");
        var assets = Field<UiAssets>("assets");
        if (model == null || assets == null) { Finish(false, "hudModel or assets missing"); return; }
        var tables = model.Tables;
        var src = model.ItemSlotSources;

        // Wire LiveSession.Items, GameSession, and InventoryView as in live play (LiveSession.cs:2523-2528)
        session.Me.User ??= new UserBlock();
        fakeGame = new Ms2.Net.TcpTransport();
        var fakeChannel = (Ms2.Net.Wire.MapleChannel)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Ms2.Net.Wire.MapleChannel));
        typeof(Ms2.Net.Wire.MapleChannel).GetField("profile", Private)!.SetValue(fakeChannel, Ms2.Net.ProtocolProfile.Default);
        var fakeSession = new Ms2.Net.ClientSession(fakeChannel);
        typeof(Ms2.Net.TcpTransport).GetField("session", Private)!.SetValue(fakeGame, fakeSession);
        typeof(LiveSession).GetField("game", Private)!.SetValue(session, fakeGame);
        const BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
        var kinds = (ItemKinds)typeof(LiveSession).GetMethod("Kinds", PrivateStatic)!.Invoke(null, null);
        var baseSlots = (Func<int, int>)typeof(LiveSession).GetMethod("BaseSlotTable", PrivateStatic)!.Invoke(null, null);
        session.Items.TabOf = id => kinds.TabOf(id);
        session.Items.BaseSlots ??= baseSlots;
        session.Items.MaxStackOf = id => kinds.SlotMax(id);
        session.Items.HasCubeTextureMesh = id => kinds.HasCubeTextureMesh(id);
        session.Items.CanUseItem = session.CanUseOwnItem;
        if (session.Inventory == null)
        {
            var inv = new InventoryView(session.Items)
            {
                ServerTime = () => session.ServerTime,
                CharacterId = () => session.CharacterId,
                CanUseItem = session.CanUseOwnItem,
            };
            typeof(LiveSession).GetProperty("Inventory")!.SetValue(session, inv);
        }

        // ---- 1. ItemSlotSources: GemstoneLevel, LapenshardLevel, QuestMark, and flag 0x80 slotHint ----------------
        Check(src?.GemstoneLevel != null, "ItemSlotSources.GemstoneLevel is null");
        Check(src?.LapenshardLevel != null, "ItemSlotSources.LapenshardLevel is null");
        Check(src?.QuestMark != null, "ItemSlotSources.QuestMark is null");

        int gemId = 0, gemLevel = 0;
        foreach (int id in tables.GemstoneUpgrades.ItemIds)
        {
            int lv = tables.GemstoneUpgrades.Level(id);
            if (lv > 0 && tables.Items.Get(id) is { IsGemstone: true }) { gemId = id; gemLevel = lv; break; }
        }
        Check(gemId != 0, "no gemstone with level > 0 in data");
        if (gemId != 0)
        {
            var gemSlot = BuildSlot(model, Item.Create(tables.Items, gemId, 0), 0x11);
            Check(gemSlot.TryGetValue("enchant", out var gVal) && Equals(gVal, (ushort)gemLevel), $"gemstone {gemId} enchant mismatch (expected {gemLevel})");
        }

        int lapenId = 0, lapenLevel = 0;
        foreach (int id in tables.Lapenshards.ItemIds())
        {
            int lv = tables.Lapenshards.Level(id);
            if (lv > 0 && tables.Items.Get(id) is { IsLapenshard: true }) { lapenId = id; lapenLevel = lv; break; }
        }
        Check(lapenId != 0, "no lapenshard with level > 0 in data");
        if (lapenId != 0)
        {
            var lapenSlot = BuildSlot(model, Item.Create(tables.Items, lapenId, 0), 0x11);
            Check(lapenSlot.TryGetValue("enchant", out var lVal) && Equals(lVal, (ushort)lapenLevel), $"lapenshard {lapenId} enchant mismatch (expected {lapenLevel})");
        }

        // Find a real item linked to an unlocked quest without schedule/job restrictions
        var quests = World.NpcTalk.ClientQuests(assets.Packs);
        int itemExistType = Ms2.Quest.ConditionTypes.FromName("item_exist");
        int questItemId = 0, questId = 0;
        foreach (var qd in quests.Quests)
        {
            if (qd == null || qd.Locking || qd.Schedule.Length != 0 || qd.Require.Job.Length != 0) continue;
            foreach (var cond in qd.Conditions)
            {
                if (cond.Type != itemExistType || cond.Code.Ids.Count == 0) continue;
                int iid = (int)cond.Code.Ids[0];
                if (iid > 0 && tables.Items.Get(iid) != null && session.Items.TabOf(iid) >= 0)
                {
                    questItemId = iid;
                    questId = (int)qd.Id;
                    break;
                }
            }
            if (questItemId != 0) break;
        }
        Check(questItemId != 0, "no quest-linked item found in data");
        if (questItemId != 0)
        {
            var qItem = Item.Create(tables.Items, questItemId, 0);
            var beginSlot = BuildSlot(model, qItem, 0x4011);
            Check(beginSlot.TryGetValue("questBeginAble", out var bVal) && Equals(bVal, 1), $"quest item {questItemId} questBeginAble missing");
            session.Quests.Apply(new QuestMessage.Load(new[] { new QuestRecord { Id = questId, State = 1 } }));
            var progSlot = BuildSlot(model, qItem, 0x4011);
            Check(progSlot.TryGetValue("questProgress", out var pVal) && Equals(pVal, 1), $"quest item {questItemId} questProgress missing");
        }

        var weapon = Item.Create(tables.Items, 13100313, 0);
        Check(weapon != null, "weapon 13100313 missing");
        if (weapon != null)
        {
            var hintSlot = BuildSlot(model, weapon, 0x11 | 0x80);
            Check(hintSlot.TryGetValue("slotHint", out var hVal) && hVal is string hs && hs.Length > 0, "flag 0x80 slotHint empty for weapon");
        }

        // ---- 6. Stat names 0x1b (wapmin) and 0x1c (wapmax) non-empty on KMS and GMS2 ------------------------------
        string wapMin = tables.StatName(0x1b), wapMax = tables.StatName(0x1c);
        Check(!string.IsNullOrEmpty(wapMin) && !string.IsNullOrEmpty(wapMax), $"stat names empty: wapmin='{wapMin}', wapmax='{wapMax}'");
        if (weapon != null)
        {
            var tip = new ItemTooltip(model, 0x20);
            Check(tip.Fill(weapon), "weapon tooltip Fill failed");
        }

        // ---- Put real items into session.Items so Inventory renders them visually ----------------------------------
        var byTab = new Dictionary<int, List<EquipItem>>();
        void AddBagItem(EquipItem item)
        {
            int tab = session.Items.TabOf(item.Id);
            if (tab < 0) return;
            if (!byTab.TryGetValue(tab, out var list)) byTab[tab] = list = new List<EquipItem>();
            item.InventorySlot = (short)list.Count;
            list.Add(item);
        }
        if (gemId != 0) AddBagItem(new EquipItem { Id = gemId, Uid = 910001, Amount = 1, Rarity = Math.Max(1, tables.Items.Get(gemId).Rank) });
        if (lapenId != 0) AddBagItem(new EquipItem { Id = lapenId, Uid = 910002, Amount = 1, Rarity = Math.Max(1, tables.Items.Get(lapenId).Rank) });
        if (questItemId != 0) AddBagItem(new EquipItem { Id = questItemId, Uid = 910003, Amount = 1, Rarity = Math.Max(1, tables.Items.Get(questItemId).Rank) });
        if (weapon != null) AddBagItem(new EquipItem { Id = 13100313, Uid = 910004, Amount = 1, Rarity = 1, GlamorForges = 0 });
        if (weapon != null) AddBagItem(new EquipItem { Id = 13100313, Uid = 910005, Amount = 1, Rarity = 1, GlamorForges = 1 });
        foreach (var (tab, list) in byTab) session.Items.Apply(new ItemMessage.LoadTab(tab, list));

        // Open inventory and shoot the visual slot badges
        typeof(HudScene).GetMethod("ToggleInventory", Private)!.Invoke(hud, null);
        Check(await Until(() => IsOpen("inventory"), 300), "inventory did not open");
        var inventory = Field<InventoryController>("inventory");
        if (inventory != null)
        {
            if (gemId != 0) { inventory.ShowTab(session.Items.TabOf(gemId)); await Frames(12); Shot("01_gemstone_slot.png"); }
            if (lapenId != 0) { inventory.ShowTab(session.Items.TabOf(lapenId)); await Frames(12); Shot("02_lapenshard_slot.png"); }
            if (questItemId != 0) { inventory.ShowTab(session.Items.TabOf(questItemId)); await Frames(12); Shot("03_quest_slot.png"); }
        }
        // Detach stub TcpTransport before ItemLockDialog / ExtractionScroll so their packet sends no-op cleanly offline
        typeof(LiveSession).GetField("game", Private)?.SetValue(session, null);

        // ---- 2. ItemLockDialog: dock left of open inventory, tab refresh, Tick, and openWindowPos ------------------
        typeof(HudScene).GetMethod("ToggleItemLock", Private)!.Invoke(hud, null);
        Check(await Until(() => IsOpen("itemLock"), 300), "item lock did not open");
        var itemLock = Field<ItemLockDialogController>("itemLock");
        if (itemLock != null && inventory != null)
        {
            await Frames(12);
            double invX = Ms2.Avm2.Rt.ToNumber(inventory.Host?.Get(inventory.Host.Entity, "x"));
            double lockX = Ms2.Avm2.Rt.ToNumber(itemLock.Host?.Get(itemLock.Host.Entity, "x"));
            Check(lockX < invX, $"item lock did not dock left of inventory (lockX={lockX}, invX={invX})");
            Shot("04_item_lock_docked.png");
            itemLock.OnCallback("onChangeTab", new object[] { 1 });
            Check(session.LockBook.Mode == 1, "item lock tab change did not update LockBook.Mode");
            itemLock.Tick();
            // Close both, then open ItemLock with inventory closed -> InventoryWindowPos must open inventory beside it
            itemLock.Close();
            inventory.Close();
            await Frames(20);
            typeof(HudScene).GetMethod("ToggleItemLock", Private)!.Invoke(hud, null);
            Check(await Until(() => IsOpen("itemLock") && IsOpen("inventory"), 300), "opening item lock with closed inventory did not auto-open inventory");
            Field<ItemLockDialogController>("itemLock")?.Close();
            await Frames(15);
        }

        // ---- 3. ItemExtractionScrollDialog mode 4 seal -------------------------------------------------------------
        inventory = Field<InventoryController>("inventory");
        if (inventory != null && weapon != null)
        {
            var scrollItem = Item.Create(new ItemData { Id = 20300327, Rank = 1 }, 1);
            scrollItem.Uid = 910099;
            typeof(HudScene).GetMethod("OpenItemExtractionScroll", Private)!.Invoke(hud, new object[] { scrollItem });
            Check(await Until(() => hud.ItemExtractionScrollOpenScripted(), 300), "extraction scroll dialog did not open");
            await Frames(8);
            Check(inventory.ButtonMode == 4, $"inventory ButtonMode was {inventory.ButtonMode}, expected 4");
            var sealedZero = inventory.Sealed(InventoryController.ToItem(new EquipItem { Id = 13100313, Uid = 910004, Amount = 1, Rarity = 1, GlamorForges = 0 }, tables.Items));
            var unsealedOne = inventory.Sealed(InventoryController.ToItem(new EquipItem { Id = 13100313, Uid = 910005, Amount = 1, Rarity = 1, GlamorForges = 1 }, tables.Items));
            Check(sealedZero, "mode 4 extraction did not seal 0-tries item");
            Check(!unsealedOne, "mode 4 extraction sealed 1-try item");
            hud.ItemExtractionScrollCloseScripted();
            inventory.Close();
            await Frames(15);
        }

        // ---- 4. ItemUse mode 4 notifyDlg ("TimeRunEventDialog") + mode 6 BeautyRequested subscriber ----------------
        var ev = new TimeRunEvent(9001, 0, 100, Array.Empty<TimeRunQuest>(), default, Array.Empty<(int, GuildStorageItem)>());
        session.TimeRuns.Apply(new GameEventMessage(0, Array.Empty<ShutdownInteractObjectEvent>(), Array.Empty<int>(), false) { EventContexts = new object[] { ev } });
        // Find a real notifyDlg == "TimeRunEventDialog" item (present in GMS2, e.g. 20301039); on KMS raise ItemNotifyDialog directly
        int notifyItemId = tables.Items.Get(20301039) is { NotifyDlg: "TimeRunEventDialog" } ? 20301039 : 0;
        if (notifyItemId != 0)
            typeof(LiveSession).GetMethod("ItemUseNotify", Private)!.Invoke(session, new object[] { notifyItemId });
        else
            ((Action<string>)typeof(LiveSession).GetField("ItemNotifyDialog", Private)!.GetValue(session))?.Invoke("TimeRunEventDialog");
        Check(await Until(() => hud.TimeRunOpenScripted, 300), "ItemUse mode 4 notifyDlg did not open TimeRunEventDialog");
        await Frames(12);
        Shot("05_timerun_notify.png");
        var beautySubs = typeof(LiveSession).GetField("BeautyRequested", Private)?.GetValue(session) as Delegate;
        Check(beautySubs != null && beautySubs.GetInvocationList().Length > 0, "LiveSession.BeautyRequested has no HUD subscriber");

        // ---- 5. CountById / InventoryCount.CanUse / StackRoom UGC cube texture -------------------------------------
        int pcBangId = 0, vipId = 0, weddingId = 0, scoreId = 0, cubeId = 0;
        foreach (int id in CandidateIds(assets.Packs))
        {
            var d = tables.Items.Get(id);
            if (d == null) continue;
            if (cubeId == 0 && d.HasCubeTextureMesh && d.SlotMax > 1 && session.Items.TabOf(id) >= 0) cubeId = id;
            if (scoreId == 0 && d.IsScoreItem && session.Items.TabOf(id) >= 0) scoreId = id;
            if (d.IsPetItem || d.HasMaidId) continue;
            int flags = (d.PCBang ? 1 : 0) + (d.Vip ? 1 : 0) + (d.Wedding ? 1 : 0);
            if (flags == 1 && session.Items.TabOf(id) >= 0)
            {
                if (d.PCBang && pcBangId == 0) pcBangId = id;
                else if (d.Vip && vipId == 0) vipId = id;
                else if (d.Wedding && weddingId == 0) weddingId = id;
            }
            if (pcBangId != 0 && vipId != 0 && weddingId != 0 && scoreId != 0 && cubeId != 0) break;
        }
        Check(pcBangId != 0 && vipId != 0 && weddingId != 0 && scoreId != 0, $"missing test item ids: pcBang={pcBangId}, vip={vipId}, wedding={weddingId}, score={scoreId}");
        var checkItems = new List<EquipItem>();
        short nextCheckSlot = 10;
        if (pcBangId != 0) checkItems.Add(new EquipItem { Id = pcBangId, Uid = 920001, Amount = 3, Rarity = 1, InventorySlot = nextCheckSlot++ });
        if (vipId != 0) checkItems.Add(new EquipItem { Id = vipId, Uid = 920002, Amount = 4, Rarity = 1, InventorySlot = nextCheckSlot++ });
        if (weddingId != 0) checkItems.Add(new EquipItem { Id = weddingId, Uid = 920003, Amount = 5, Rarity = 1, InventorySlot = nextCheckSlot++ });
        if (scoreId != 0) checkItems.Add(new EquipItem { Id = scoreId, Uid = 920004, Amount = 1, Rarity = 1, RemainUses = 0, InventorySlot = nextCheckSlot++ });
        if (weapon != null) checkItems.Add(new EquipItem { Id = 13100313, Uid = 920005, Amount = 1, Rarity = 1, Variant = 2, InventorySlot = nextCheckSlot++ });
        foreach (var it in checkItems) session.Items.Apply(new ItemMessage.Add(it));

        if (pcBangId != 0)
        {
            session.Me.User.PcBangGrade = 0;
            Check(session.Items.CountById(pcBangId, 0) == 0, "CountById counted PC bang item without grade");
            Check(InventoryCount.ById(session.Inventory, tables.Items, pcBangId, 0) == 0, "InventoryCount counted PC bang item without grade");
            session.Me.User.PcBangGrade = 1;
            Check(session.Items.CountById(pcBangId, 0) == 3, "CountById missed PC bang item with grade");
            Check(InventoryCount.ById(session.Inventory, tables.Items, pcBangId, 0) == 3, "InventoryCount missed PC bang item with grade");
        }
        if (vipId != 0)
        {
            session.Me.PremiumTime = 0;
            Check(session.Items.CountById(vipId, 0) == 0, "CountById counted VIP item without VIP");
            session.Me.PremiumTime = session.ServerTime + 86_400;
            Check(session.Items.CountById(vipId, 0) == 4, "CountById missed VIP item with VIP");
        }
        if (weddingId != 0)
        {
            Check(session.Items.CountById(weddingId, 0) == 0, "CountById counted wedding item without wedding");
            session.Wedding.OnPacket(new WeddingPacket(0) { Proxy = new WeddingProxyState(0, 3, 0, 0, default, default, 0, "", "", "", "", Array.Empty<WeddingLogEntry>()) });
            Check(session.Items.CountById(weddingId, 0) == 5, "CountById missed wedding item during wedding");
        }
        if (scoreId != 0)
        {
            Check(session.Items.CountById(scoreId, 0) == 0, "CountById counted 0-uses score item");
            session.Items.Apply(new ItemMessage.Update(920004, new EquipItem { Id = scoreId, Uid = 920004, Amount = 1, Rarity = 1, RemainUses = 2 }));
            Check(session.Items.CountById(scoreId, 0) == 1, "CountById missed 2-uses score item");
        }
        if (weapon != null)
        {
            bool codiFeature = model.IsFeatureEnabled(0x8e);
            session.Me.CodiStart = 0; session.Me.CodiEnd = 0;
            bool usableZero = session.CanUseOwnItem(new EquipItem { Id = 13100313, Uid = 920005, Amount = 1, Rarity = 1, Variant = 2 });
            Check(usableZero == !codiFeature, $"layer 2 item with CodiStart=0 expected {!codiFeature} (feature 0x8e={codiFeature}), got {usableZero}");
            session.Me.CodiStart = 1; session.Me.CodiEnd = session.ServerTime + 3600;
            Check(session.CanUseOwnItem(new EquipItem { Id = 13100313, Uid = 920005, Amount = 1, Rarity = 1, Variant = 2 }), "layer 2 item refused while codi active");
        }
        if (cubeId != 0)
        {
            int cubeTab = session.Items.TabOf(cubeId);
            int slotMax = (int)tables.Items.Get(cubeId).SlotMax;
            session.Items.Apply(new ItemMessage.Reset(cubeTab));
            session.Items.Apply(new ItemMessage.LoadTab(cubeTab, new[]
            {
                new EquipItem { Id = cubeId, Uid = 930001, Amount = 1, Rarity = 1, InventorySlot = 0, Ugc = new UgcLook { Uid = 777 } },
            }));
            long sameOwnerRoom = session.Inventory.StackRoom(cubeTab, new EquipItem { Id = cubeId, Amount = 1, Rarity = 1, Ugc = new UgcLook { Uid = 777 } });
            long diffOwnerRoom = session.Inventory.StackRoom(cubeTab, new EquipItem { Id = cubeId, Amount = 1, Rarity = 1, Ugc = new UgcLook { Uid = 888 } });
            Check(sameOwnerRoom - diffOwnerRoom == slotMax - 1, $"StackRoom UGC cube match wrong: same={sameOwnerRoom}, diff={diffOwnerRoom}, slotMax={slotMax}");
        }

        string msg = $"gem={gemId}(L{gemLevel}) lapen={lapenId}(L{lapenLevel}) questItem={questItemId} notifyItem={notifyItemId} wap='{wapMin}'/'{wapMax}' cube={cubeId}";
        if (fails.Count > 0) Finish(false, $"{fails.Count} failure(s): " + string.Join("; ", fails));
        else Finish(true, msg);
    }

    static IEnumerable<int> CandidateIds(Ms2.Formats.Pack.PackSet packs)
    {
        var perItem = Ms2.Formats.World.PerItemFiles.Index(packs);
        if (perItem.Count > 0)
        {
            var ids = new List<int>(perItem.Keys);
            ids.Sort();
            foreach (int id in ids) yield return id;
            yield break;
        }
        var perFile = new System.Text.RegularExpressions.Regex(@"^itemdata/(\d+)\.xml$");
        foreach (var entry in packs.List("Xml"))
        {
            if (!perFile.IsMatch(entry)) continue;
            foreach (var e in Ms2.Formats.Text.PackXml.Parse(packs.Read("Xml", entry)).Root.Elements("item"))
                if (int.TryParse((string)e.Attribute("id"), out int id)) yield return id;
        }
    }

    async Task RunOrFail()
    {
        try { await Run(); }
        catch (Exception e)
        {
            var x = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
            Finish(false, "threw " + x.GetType().Name + ": " + x.Message + "\n" + x.StackTrace);
        }
    }

    public override void _Process(double delta)
    {
        if (Time.GetTicksMsec() - startMs > 300_000) { Finish(false, "timed out"); return; }
        if (started || GetTree().CurrentScene is not HudScene h || !Ms2Godot.Field.LoadComplete) return;
        if (++wait < 30) return;
        hud = h;
        started = true;
        _ = RunOrFail();
    }
}
