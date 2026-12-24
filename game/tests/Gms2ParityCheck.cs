using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Godot;
using Maple2.PacketLib.Tools;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Scripted scene check (res://tests/gms2_parity.tscn) verifying GMS2/KMS parity across dungeon reply modes, guild info
/// trophy counts, multi-node gathering, drop sounds and pet style, individual drop box item rank, weapon attack stat
/// names, set item special ability tooltips, per-level skill begin conditions, and buff CostumeSetId layer-4 overlays on
/// a live 3D AvatarView and CommonTooltip movie. Pass --parity-shots DIR to save PNG screenshots. Quits with 0 on pass.
/// </summary>
public partial class Gms2ParityCheck : Node3D
{
    string shotDir;
    int nextTipId = 8000;

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--parity-shots") shotDir = args[i + 1];
        GetTree().Root.Size = new Vector2I(1280, 720);

        var fails = new List<string>();
        try { await Run(fails); }
        catch (Exception e) { fails.Add(e.ToString()); }
        foreach (var f in fails) GD.PrintErr("gms2 parity: FAIL " + f);
        GD.Print($"gms2 parity: {(fails.Count == 0 ? "PASS" : $"FAIL ({fails.Count})")}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    async System.Threading.Tasks.Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    void SaveShot(string file, Image img = null)
    {
        if (string.IsNullOrEmpty(shotDir)) return;
        DirAccess.MakeDirRecursiveAbsolute(shotDir);
        (img ?? GetViewport().GetTexture()?.GetImage())?.SavePng(System.IO.Path.Combine(shotDir, file));
    }

    static string TooltipText(TooltipLayer layer)
    {
        var sb = new StringBuilder();
        Collect(layer.Movie, sb);
        if (layer.Items != null)        // the item tooltips drawn without the movie
            foreach (var t in layer.Items.Tips.Shown)
                foreach (var piece in t.Layout.Pieces)
                    if (!string.IsNullOrEmpty(piece.Text)) sb.AppendLine(piece.Text);
        return sb.ToString();

        static void Collect(Node n, StringBuilder into)
        {
            if (n is FieldText f && f.Node is { } t && GodotObject.IsInstanceValid(t))
                into.AppendLine(t.Text);
            for (int i = 0, count = n.GetChildCount(); i < count; i++)
                Collect(n.GetChild(i), into);
        }
    }

    async System.Threading.Tasks.Task<string> ShowItemTooltip(TooltipLayer layer, UiModel model, Item item, string shotName)
    {
        var tip = new ItemTooltip(model, 0x80) { Localize = k => k };
        if (!tip.FillCompare(null, item)) return "";
        var rect = new Dictionary<string, object> { ["x"] = 60.0, ["y"] = 40.0, ["width"] = 40.0, ["height"] = 40.0 };
        int tid = ++nextTipId;
        UiHost.Tooltips.Call("createTooltip", new object[] { tid, tip.Data, rect });
        await Frames(5);
        string text = TooltipText(layer);
        SaveShot(shotName);
        UiHost.Tooltips.Call("destroyTooltip", new object[] { tid });
        await Frames(2);
        return text;
    }

    async System.Threading.Tasks.Task Run(List<string> fails)
    {
        void Check(bool ok, string msg) { if (!ok) fails.Add(msg); }

        var packs = PackSet.Shared(Settings.DataDir);
        bool isGms2 = !packs.Exists("Xml", "table/statstringtable.xml");
        string tag = isGms2 ? "gms2" : "kms";
        var tables = GameTables.Shared(packs, "en");
        var model = new UiModel(tables);
        GD.Print($"gms2 parity: dataset={tag} dir={Settings.DataDir}");

        // 1. GMS2 RoomDungeonReply OnOpenDialog (0x0C) and OnError (0x13)
        {
            var rOpen = RoomDungeonReply.Read(new ByteReader(new byte[] { 0x0C }), ProtocolProfile.Gms2);
            Check(rOpen.Kind == RoomDungeonKind.OpenDialog, $"644 open dialog kind={rOpen.Kind}");
            var wErr = new ByteWriter();
            wErr.WriteByte(0x13);
            wErr.WriteInt(42);
            wErr.WriteInt(7);
            var rErr = RoomDungeonReply.Read(new ByteReader(wErr.Buffer.AsSpan(0, wErr.Length).ToArray()), ProtocolProfile.Gms2);
            Check(rErr.Kind == RoomDungeonKind.Error && rErr.Error == 42 && rErr.ErrorArg == 7, $"644 error={rErr}");
        }

        // 2. GMS2 GuildInfo own trophy count (F358) and PvpState
        {
            var w = new ByteWriter();
            w.WriteLong(7); w.WriteUnicodeString("Gd"); w.WriteUnicodeString("mark"); w.WriteByte(50);
            w.WriteUnicodeString("tag"); w.WriteUnicodeString("hello"); w.WriteLong(11); w.WriteLong(12); w.WriteUnicodeString("Ma"); w.WriteLong(1000);
            w.WriteByte(2); w.WriteInt(1000);
            for (int i = 0; i < 6; i++) w.WriteInt(i + 10);
            w.WriteInt(42);
            w.WriteByte(0); w.WriteInt(0); w.WriteInt(600); w.WriteInt(70); w.WriteBool(false); w.WriteInt(0);
            w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);
            w.WriteInt(1); w.WriteInt(1); w.WriteInt(0);
            w.WriteByte(0); w.WriteBool(false); w.WriteInt(0);
            w.WriteInt(0); w.WriteUnicodeString(""); w.WriteLong(0); w.WriteLong(0); for (int i = 0; i < 7; i++) w.WriteInt(0);
            var g = GuildInfo.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()), ProtocolProfile.Gms2);
            Check(g.PvpState == 2 && g.F358 == 42, $"616 guild pvp={g.PvpState} f358={g.F358}");
        }

        // 3. GMS2 single-name gathering start and per-node complete wire payloads
        {
            var ws = new ByteWriter();
            new InteractObjectStartRequest("ore-2").Write(ws, ProtocolProfile.Gms2);
            var rs = new ByteReader(ws.Buffer.AsSpan(0, ws.Length).ToArray());
            Check(rs.ReadByte() == 0x0b && rs.ReadString() == "ore-2" && rs.Available == 0, "618 gms2 start single-name wire");

            var wc = new ByteWriter();
            new InteractObjectCompleteRequest("ore-1").Write(wc, ProtocolProfile.Gms2);
            var rc = new ByteReader(wc.Buffer.AsSpan(0, wc.Length).ToArray());
            Check(rc.ReadByte() == 0x0c && rc.ReadString() == "ore-1" && rc.Available == 0, "619 gms2 complete single-name wire");
        }

        // 4. Item drop sounds and pet drop style (536)
        {
            var dropTable = new ItemDropTable(packs);
            var soundIds = dropTable.SoundIds();
            var meso = dropTable.Look(90000001, 1, 1, false)?.Style;
            var pet = dropTable.Style(ItemDropTable.PetStyle);
            Check(soundIds.Count > 0, $"536 soundIds empty on {tag}");
            Check(meso != null && meso.DropSoundId == "09100002" && meso.GetSoundId == "09200002", $"536 meso sounds={meso?.DropSoundId}/{meso?.GetSoundId}");
            Check(pet != null && pet.Scale == 1.5f && pet.BounceHeight == 0f && pet.BouncePeriod == 0f, $"536 pet style={pet?.Scale}/{pet?.BounceHeight}/{pet?.BouncePeriod}");
            GD.Print($"gms2 parity: 536 {tag} sounds={soundIds.Count} pet=({pet?.Scale},{pet?.BounceHeight},{pet?.BouncePeriod})");
        }

        // 5. Individual drop box item rank (1229)
        {
            var dropBoxes = new IndividualDropTable(packs);
            if (isGms2)
            {
                int ranked = 0;
                var list = new List<(ItemDropEntry Entry, bool ShowIconOnGachaUI)>();
                foreach (int boxId in dropBoxes.BoxIds)
                {
                    list.Clear();
                    dropBoxes.GetBoxItems(boxId, list);
                    foreach (var (e, _) in list) if (e.Rank > 0) ranked++;
                }
                Check(ranked > 10000, $"1229 gms2 ranked={ranked}");
                GD.Print($"gms2 parity: 1229 gms2 ranked={ranked}");
            }
            else
            {
                Check(dropBoxes.Has(20001001), "1229 kms box 20001001 missing");
            }
        }

        // 6 & 7. Weapon attack stat name (1255) & Set item special ability tooltips (1292) via real CommonTooltip SWF
        var layer = TooltipLayer.Ensure(this);
        Check(layer != null && UiHost.Tooltips != null, "tooltip layer unavailable");
        if (layer != null && UiHost.Tooltips != null)
        {
            string wapName = tables.StatName(27);
            Check(!string.IsNullOrEmpty(wapName) && !string.IsNullOrEmpty(tables.StatName(28)), $"1255 wap stat names empty on {tag}");
            var weapon = Item.Create(tables.Items, 15000001, 4);
            Check(weapon != null, "weapon 15000001 missing");
            if (weapon != null)
            {
                string tipText = await ShowItemTooltip(layer, model, weapon, $"{tag}_weapon_tooltip.png");
                Check(tipText.Contains(wapName, StringComparison.Ordinal), $"1255 weapon tooltip missing '{wapName}'");
                GD.Print($"gms2 parity: 1255 {tag} stat27='{wapName}' shown={tipText.Contains(wapName, StringComparison.Ordinal)}");
            }

            if (isGms2)
            {
                var bossSet = tables.SetItems.All.FirstOrDefault(s => !s.DisableTooltip && s.Parts.Values.Any(p => p.Specials.ContainsKey(12)) && s.ItemIds.Any(id => tables.Items.Get(id) != null));
                Check(bossSet != null, "1292 no gms2 boss-damage set");
                if (bossSet != null)
                {
                    string bossPrefix = FormatPrefix(tables.ItemOptions.SpecialValueText(12));
                    Check(!string.IsNullOrEmpty(bossPrefix), "1292 gms2 SpecialValueText(12) empty");
                    var bossItem = Item.Create(tables.Items, bossSet.ItemIds.First(id => tables.Items.Get(id) != null), 4);
                    string text = await ShowItemTooltip(layer, model, bossItem, $"{tag}_set_boss_tooltip.png");
                    Check(text.Contains(bossPrefix, StringComparison.Ordinal), $"1292 boss set {bossSet.Id} tooltip missing '{bossPrefix}'");
                    GD.Print($"gms2 parity: 1292 gms2 boss set {bossSet.Id} item {bossItem.ItemId} bossLine={text.Contains(bossPrefix, StringComparison.Ordinal)}");
                }
                var totalSet = tables.SetItems.All.FirstOrDefault(s => !s.DisableTooltip && s.Parts.Values.Any(p => p.Specials.ContainsKey(7)) && s.ItemIds.Any(id => tables.Items.Get(id) != null));
                Check(totalSet != null, "1292 no gms2 total-damage set");
                if (totalSet != null)
                {
                    string totalPrefix = FormatPrefix(tables.ItemOptions.SpecialValueText(7));
                    Check(!string.IsNullOrEmpty(totalPrefix), "1292 gms2 SpecialValueText(7) empty");
                    var totalItem = Item.Create(tables.Items, totalSet.ItemIds.First(id => tables.Items.Get(id) != null), 4);
                    string text = await ShowItemTooltip(layer, model, totalItem, $"{tag}_set_total_tooltip.png");
                    Check(text.Contains(totalPrefix, StringComparison.Ordinal), $"1292 total set {totalSet.Id} tooltip missing '{totalPrefix}'");
                    GD.Print($"gms2 parity: 1292 gms2 total set {totalSet.Id} item {totalItem.ItemId} totalLine={text.Contains(totalPrefix, StringComparison.Ordinal)}");
                }
            }
            else
            {
                var kmsSet = tables.SetItems.All.FirstOrDefault(s => !s.DisableTooltip && s.Parts.Count > 0 && s.ItemIds.Any(id => tables.Items.Get(id) != null));
                Check(kmsSet != null, "1292 no kms set");
                if (kmsSet != null)
                {
                    var kmsItem = Item.Create(tables.Items, kmsSet.ItemIds.First(id => tables.Items.Get(id) != null), 4);
                    string text = await ShowItemTooltip(layer, model, kmsItem, $"{tag}_set_tooltip.png");
                    Check(text.Length > 0, "1292 kms set tooltip empty");
                }
            }
        }

        // 8. Per-level skill beginCondition allowBattleRidingState (1437)
        if (isGms2)
        {
            var skills = tables.Skills.Skills;
            var w = new SlotWorld { Field = new SlotField { Id = 2000001 }, IsBattleRiding = true, Level = 99, Hp = 100, Sp = 1000, Ep = 1000 };
            var s304 = skills.GetSkillData(50101304);
            var s315 = skills.GetSkillData(50101315);
            Check(s304 != null && CastGate.Why(w, s304.GetLevelData(1), true) == 0x19 && CastGate.Why(w, s304.GetLevelData(3), true) != 0x19 && CastGate.Why(w, s304.GetLevelData(4), true) == 0x19, "1437 skill 50101304 per-level riding gate");
            Check(s315 != null && CastGate.Why(w, s315.GetLevelData(1), true) != 0x19 && CastGate.Why(w, s315.GetLevelData(2), true) == 0x19, "1437 skill 50101315 per-level riding gate");
            GD.Print("gms2 parity: 1437 gms2 50101304 & 50101315 per-level battle riding gates ok");
        }

        // 9. CostumeSetId layer-4 overlay on a live 3D AvatarView (1410)
        {
            var costumeMgr = new CostumeManager();
            var male = tables.CostumeSets.GetSet(10000001, 0);
            Check(male != null, $"1410 costume set 10000001 missing on {tag}");
            var control = new AvatarControl(new AvatarRotateLimit(0, 360), 0, 0, AvatarControl.PlayerStartZ);
            var skin = new SkinColor(new Rgba(0xC8, 0xD2, 0xE6, 0xFF), new Rgba(0xC8, 0xD2, 0xE6, 0xFF));
            var (starterItems, _) = Look.StarterLook.Build(packs, 0, 10, new Dictionary<string, int>(), 0);
            for (int i = 0; i < starterItems.Count; i++) if (starterItems[i].Uid == 0) starterItems[i].Uid = 3001 + i;
            int starterCl = starterItems.FirstOrDefault(i => i.Slot == EquipSlot.CL)?.Id ?? 0;
            var look = new CharacterLook(7, "costume", 0, 10, starterItems, skin);
            var view = AvatarView.Create(packs, Settings.NifXml, new Vector2I(512, 512), control,
                dress: worn => CostumeManager.With(worn, costumeMgr.Items).ToList(), other: look);
            Check(view != null, "1410 AvatarView.Create failed");
            if (view != null && male != null)
            {
                AddChild(view);
                await Frames(4);
                Check(view.BuiltItemIn(EquipSlot.CL) == starterCl, $"1410 before CL={view.BuiltItemIn(EquipSlot.CL)} expected {starterCl}");
                SaveShot($"{tag}_costume_before.png", view.Image?.GetImage());

                var body = new CostumeTestBody(costumeMgr, 0, tables.CostumeSets, id => tables.Items.Get(id) != null, () => view.Refresh());
                var buffs = new AdditionalBuffList((id, lv) => tables.Additional.GetLevel(id, lv)) { Body = body };
                buffs.Add(new BuffPacket(BuffPacket.Add, 7, 1, 7, 0, new BuffState(0, 10000, 70000124, 1, 1, 1), 0));
                await Frames(4);
                Check(costumeMgr.ActiveSetId == 10000001u, $"1410 active set={costumeMgr.ActiveSetId}");
                Check(view.BuiltItemIn(EquipSlot.CL) == 11400751 && view.BuiltItemIn(EquipSlot.PA) == 11500658 && view.BuiltItemIn(EquipSlot.SH) == 11700860,
                    $"1410 after CL={view.BuiltItemIn(EquipSlot.CL)} PA={view.BuiltItemIn(EquipSlot.PA)} SH={view.BuiltItemIn(EquipSlot.SH)}");
                SaveShot($"{tag}_costume_after.png", view.Image?.GetImage());

                buffs.Remove(1, 7);
                await Frames(4);
                Check(costumeMgr.ActiveSetId == 0u && view.BuiltItemIn(EquipSlot.CL) == starterCl,
                    $"1410 removed active={costumeMgr.ActiveSetId} CL={view.BuiltItemIn(EquipSlot.CL)}");
                GD.Print($"gms2 parity: 1410 {tag} before CL={starterCl} -> buff 70000124 CL=11400751 PA=11500658 SH=11700860 -> removed CL={view.BuiltItemIn(EquipSlot.CL)}");
                view.QueueFree();
            }

            // LiveSession own-PC costume lifecycle: early buff before BindPlayer redresses at bind, and DropOwnPc clears ownCostume
            var ls = new LiveSession { Name = "ParityLiveSession" };
            AddChild(ls);
            ls.SetProcess(false);
            ls.Me.User = new UserBlock { Name = "costume", CharacterId = 7, Gender = 0, JobCode = 10 };
            ls.Me.Equips = starterItems;
            var ownBuffs = new AdditionalBuffList(tables.Additional.GetLevel) { Body = ls.OwnBuffBody };
            ls.OwnBuffList = ownBuffs;
            ownBuffs.Apply(new BuffPacket(BuffPacket.Add, 7, 1, 7, 0, new BuffState(0, 10000, 70000124, 1, 1, 1), 0));

            const System.Reflection.BindingFlags Priv = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var ownCostumeField = typeof(LiveSession).GetField("ownCostume", Priv);
            var ownCostume = (CostumeManager)ownCostumeField?.GetValue(ls);
            Check(ownCostume != null && ownCostume.ActiveSetId == 10000001u && ownCostume.Items.Count > 0, "1410 early ownCostume not populated before bind");

            var (visual, _, _, _) = Look.PlayerLook.Build(ModelBuilder.Ui(packs, Settings.NifXml), packs, other: look);
            var ownPlayer = new Player { Name = "ParityOwnPlayer", Visual = visual };
            ownPlayer.AddChild(visual);
            AddChild(ownPlayer);
            ownPlayer.SetProcess(false);
            ownPlayer.SetPhysicsProcess(false);
            Check(Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.CL) == starterCl, $"1410 pre-bind CL={Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.CL)}");

            typeof(LiveSession).GetMethod("BindPlayer", Priv)?.Invoke(ls, new object[] { ownPlayer });
            Check(Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.CL) == 11400751
                && Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.PA) == 11500658
                && Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.SH) == 11700860,
                $"1410 BindPlayer did not redress early ownCostume (CL={Look.PlayerLook.BuiltItem(ownPlayer, EquipSlot.CL)})");

            typeof(LiveSession).GetMethod("DropOwnPc", Priv)?.Invoke(ls, new object[] { false });
            Check(ownCostume != null && ownCostume.ActiveSetId == 0u && ownCostume.Items.Count == 0,
                $"1410 DropOwnPc left ownCostume active={ownCostume?.ActiveSetId} items={ownCostume?.Items.Count}");

            ownPlayer.QueueFree();
            ls.QueueFree();
            GD.Print($"gms2 parity: 1410 {tag} LiveSession BindPlayer + DropOwnPc lifecycle ok");
        }
    }

    static string FormatPrefix(string fmt)
    {
        if (string.IsNullOrEmpty(fmt)) return "";
        int i = fmt.IndexOf('{');
        return (i > 0 ? fmt[..i] : fmt).Trim();
    }

    sealed class CostumeTestBody : IBuffBody
    {
        readonly CostumeManager mgr;
        readonly int gender;
        readonly CostumeSetTable table;
        readonly Func<int, bool> exists;
        readonly Action onChange;
        public CostumeTestBody(CostumeManager mgr, int gender, CostumeSetTable table, Func<int, bool> exists, Action onChange)
        {
            this.mgr = mgr; this.gender = gender; this.table = table; this.exists = exists; this.onChange = onChange;
        }
        public bool IsPc => true;
        public bool IsLocalPlayer => true;
        public bool IsDead => false;
        public bool HiddenFromLocal => false;
        public void SetShadow(bool on) { }
        public void SetHideReason3(bool on) { }
        public void SetAlpha(float alpha) { }
        public void SetListHidden(bool hidden) { }
        public void SetScale(float multiplier, float dt) { }
        public void ApplyCostumeSet(uint costumeSetId) { if (mgr.Apply(costumeSetId, gender, table, exists)) onChange(); }
        public void RemoveCostumeSet(uint costumeSetId) { if (mgr.Remove(costumeSetId)) onChange(); }
        public void ClearCostumeSet() { if (mgr.Clear()) onChange(); }
    }
}
