using Ms2.Avm2;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Quest;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// Snapshot of world state checked by UIItemBillBoardDialog::CanInstallBillboard (@0x140c323f0, uiitembillboarddialog.cpp:367-513).
/// </summary>
public sealed class BillboardInstallEnv
{
    public const float MinSpacing = 230f;
    public const int FieldSubSceneId = 0x620001d;
    public const int IdleStateId = 1;
    /// <summary>The entity models checked within 230 units (uiitembillboarddialog.cpp:492-496, data_rdata_game.cpp:157-161), each the
    /// net hash of its model name: 0x85359406 the taxi station, 0xc7f9dd65 the ugc banner (WorldService::FUN_141bd0420, MouseInteract.UgcBannerMixin),
    /// 0x012cd8b5 the portal (worldservice_1.cpp:10506), 0x032767dd the liftable (:6775) and 0xd3b04f05 the breakable (:6760).</summary>
    public static readonly (uint Tag, string Model)[] RestrictedEntityModels =
    {
        (0x85359406u, "MS2TaxiStation"), (0xc7f9dd65u, MouseInteract.UgcBannerMixin), (0x012cd8b5u, "Portal"),
        (0x032767ddu, "MS2Liftable"), (0xd3b04f05u, "MS2Breakable"),
    };

    /// <summary>The <see cref="CubeAtCell"/> lookup over the field's cube cells: a cube's m_nState == 1 is CubeType Ground
    /// (FUN_1408a01e0, CubeCellMap.MapTraits) and its m_nCount is its CubeSalableGroup (cubemapinformationservice_3.cpp:4036-4045),
    /// so only a salable plot cube refuses; plain ground with walls or props above it does not.</summary>
    public static Func<(int X, int Y, int Z), (bool Exists, bool GroundSolid, int SalableGroup)> CubeLookup(CubeCellMap cells) =>
        cells == null ? null : cell => cells.TryCubeAtCell(cell, out var t) ? (true, t.Kind == 1, t.Group) : (false, false, 0);

    /// <summary>The positions of the field entities of a <see cref="RestrictedEntityModels"/> model (WorldService::FUN_141bcfd30 looks them up by tag).</summary>
    public static List<System.Numerics.Vector3> RestrictedPositionsOf(IEnumerable<Ms2.Formats.World.FieldEntity> entities)
    {
        var list = new List<System.Numerics.Vector3>();
        if (entities == null) return list;
        foreach (var e in entities)
            foreach (var (_, model) in RestrictedEntityModels)
                if (string.Equals(e.ModelName, model, StringComparison.OrdinalIgnoreCase) || e.HasMixin(model))
                {
                    var p = e.Position;
                    list.Add(new System.Numerics.Vector3((float)p.X, (float)p.Y, (float)p.Z));
                    break;
                }
        return list;
    }

    public bool HasLocalPlayer;
    public bool HasFieldData;
    /// <summary>FUN_1409313b0 (unit_14092f420_accountsessionstate.cpp:989): 0 ok, 1 max level too low, 2 adventure level too low, else both
    /// (<see cref="SpammerBlock"/>).</summary>
    public int SpammerBlockError;
    public int MinSpammerLevel;
    public int MinSpammerAdventureLevel;

    /// <summary>
    /// FUN_1409313b0 (@0x1409313b0, unit_14092f420_accountsessionstate.cpp:989-1000): the higher of the account's highest character
    /// level (DAT_143ab2944, <see cref="CharacterListController.HighestLevel"/>) and the player's level, both as u16, under the
    /// server's minimum level (DAT_143ab2964) gives 1; else the player's adventure level under the minimum adventure level
    /// (DAT_143ab2970, unsigned) gives 2; else 0.
    /// </summary>
    public static int SpammerBlock(int highestCharacterLevel, int level, int adventureLevel, int minLevel, int minAdventureLevel)
    {
        if (Math.Max((ushort)highestCharacterLevel, (ushort)level) < (ushort)minLevel) return 1;
        if ((uint)adventureLevel < (uint)minAdventureLevel) return 2;
        return 0;
    }
    /// <summary>FUN_140930b10() || !FUN_140930b70() || the field data's massiveEventField == 1 (uiitembillboarddialog.cpp:385-386):
    /// the field enter's field type != 0, its instance type != 0, or a massive event field.</summary>
    public bool FieldDisallowsBillboard;
    /// <summary>PCBase::GetCurStateId() (must be 1 = idle).</summary>
    public int PlayerStateId = IdleStateId;
    /// <summary>GFxSceneService::GetSubSceneId() (must be 0x620001d = field).</summary>
    public int SubSceneId = FieldSubSceneId;
    /// <summary>CShutdownEventBillboard active: FUN_1407d1d00 (uiitembillboarddialog.cpp:398) = its id set is not empty.
    /// GameEventShutdownBillboard::OnStart inserts the event id (FUN_1407d1c30, gameevent.cpp:5777) and its vfunc_6 erases it
    /// (FUN_1407d1ca0, :5781; shutdowneventvalue.cpp:307-330), so it is set while one such event is held: <see cref="ShutdownFrom"/>.</summary>
    public bool BillboardShutdown;
    /// <summary>Whether a held game event of type ShutdownBillboard keeps <see cref="BillboardShutdown"/> set.</summary>
    public static bool ShutdownFrom(GameEventStates events) => events != null && events.IsEnabled("ShutdownBillboard");
    /// <summary>Local player position in client MS2 coordinates.</summary>
    public System.Numerics.Vector3 PlayerPos;
    /// <summary>Positions of field interact objects (WorldService::GetInteractObjects).</summary>
    public IEnumerable<System.Numerics.Vector3> InteractPositions;
    /// <summary>True when any portal box contains the snapped cell center (WorldService::FUN_141bc2c90).</summary>
    public Func<System.Numerics.Vector3, bool> HasPortalAt;
    /// <summary>Positions of living, visible friendly NPCs (friendly == 2, state != 2).</summary>
    public IEnumerable<System.Numerics.Vector3> FriendlyNpcPositions;
    /// <summary>Cube lookup at cell (x, y, z): Exists, GroundSolid (m_nState == 1), SalableGroup (the cube's +0x50, CubeSalableGroup 0x85ef19e7,
    /// cubemapinformationservice_3.cpp:4036-4045). Null skips cube check.</summary>
    public Func<(int X, int Y, int Z), (bool Exists, bool GroundSolid, int SalableGroup)> CubeAtCell;
    /// <summary>Positions of entities carrying any of <see cref="RestrictedEntityModels"/> (WorldService::FUN_141bcfd30), built by <see cref="RestrictedPositionsOf"/>.</summary>
    public IEnumerable<System.Numerics.Vector3> RestrictedEntityPositions;
}

/// <summary>
/// UIItemBillBoardDialog (client/ms2/uiitembillboarddialog.cpp, 0x140c308c0-0x140c34050; "ItemBillBoardDialog", UI id 0x4f4f, movie
/// uiitembillboarddialog). One window with two faces: the install form (m_advertiserMovie: a title, a description and a home check, opened
/// by the item function InstallBillBoard, <see cref="OpenInstall"/>) and the customer's card of an installed billboard
/// (m_customerMovie: title, description, owner name, job line, the creation time and the home and remove buttons, opened by the server's
/// PlayerHost mode 6, <see cref="OnPacket"/>). The ctor registers the handler of recv PlayerHost (0x105) for as long as the dialog object
/// lives, not for as long as it is open, so a mode 6 opens it from nothing and a mode 7 shows its result notice.
/// The movie calls nothing but the five shared callbacks: the buttons take click handlers (ASButton::AddClickHandler).
/// </summary>
public sealed class ItemBillboardDialogController : UiController
{
    public const int UiId = 0x4f4f;
    /// <summary>The title and description limits of the install click (FUN_140c33840: more than 15 and 100 characters send nothing).</summary>
    public const int MaxTitle = 0xf, MaxDescription = 0x64;
    /// <summary>The GM level from which the remove button is enabled (DAT_143ab2914 >= 0x32).</summary>
    public const int RemoveGmLevel = 0x32;

    public override string Movie => "uiitembillboarddialog";
    /// <summary>Unused: the movie class adds no public method (only the compiler's component setup), see <see cref="FindEntity"/>.</summary>
    protected override string EntityMethod => "";
    const string EntityClass = "scaleform.ms2.controls.dialog.Item.ItemBillBoardDialog";

    public override AsObject FindEntity()
    {
        static bool Is(AsClass k) { for (; k != null; k = k.Super) if (k.Name == EntityClass) return true; return false; }
        static Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }
    /// <summary>GetTypeName (@0x140c30bd0).</summary>
    public override string TypeName => "ItemBillBoardDialog";

    /// <summary>SendOp::ItemBillboard and RequestItemUse through FUN_140710590.</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>FUN_1412751b0(text, 0x11): the banner line.</summary>
    public Action<string> Banner = _ => { };
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>The yes / no box (FUN_140d73f20 and FUN_140d73c60).</summary>
    public Action<MessageBoxData> ShowBox = MessageBoxQueue.Show;
    /// <summary>CanInstallBillboard (@0x140c323f0): shows its own notice and says no; the host's part, see the class text.</summary>
    public Func<bool> CanInstall = () => true;
    /// <summary>CBanTextChecker::CheckBillboardTitle / CheckBillboardDescription: the message, null when the text passes.</summary>
    public Func<string, string> CheckTitle = _ => null, CheckDescription = _ => null;
    /// <summary>FUN_1418fd6c0(home id): opens the owner's home.</summary>
    public Action<long> OpenHome = _ => { };
    /// <summary>FUN_141028be0(first id, first name, 1, ""): the owner's profile image path given to the movie's setProfile.</summary>
    public Func<long, string, string> ProfilePath = (_, _) => "";
    /// <summary>DAT_143ab2914: the local player's GM level.</summary>
    public Func<int> GmLevel = () => 0;
    /// <summary>g_143ab2a90.FindItemByUid: the bag item, null when it is gone.</summary>
    public Func<long, Item> FindItem = _ => null;
    /// <summary>Unk_Inventory::FUN_140a63880 (inventory.cpp:1403): the item's use with the argument (InventoryController.FunctionUse).</summary>
    public Func<Item, string, bool> RequestUse = (_, _) => false;
    /// <summary>The local time of a unix second (CMsTime), year to minute.</summary>
    public Func<long, DateTime> LocalTime = t => MsTime.LocalTm(t);
    /// <summary>The job name of the card's value; null = CStringTable(6, JobTable::GetSubJob1(value)) from the tables
    /// (uiitembillboarddialog.cpp:265: the value is a job group, the name is its first sub job's).</summary>
    public Func<int, string> JobName;
    /// <summary>The card the open call asked for (m_info).</summary>
    public BillboardInfo Info { get; private set; } = BillboardInfo.Empty;
    /// <summary>UIItemBillBoardDialog::GetBillboardOwner (interactobject.cpp:1677): owner id while showing a customer card, else 0.</summary>
    public long ActiveBillboardOwner => !IsClosed && !Installing && customer != null ? Info.Owner : 0;
    /// <summary>m_bInstall: the install form is up.</summary>
    public bool Installing { get; private set; }
    /// <summary>m_nItemUid: the billboard item the form installs.</summary>
    public long ItemUid { get; private set; }
    /// <summary>The last install click's string "title'description'home" (the box's second argument).</summary>
    public string LastInstallInfo { get; private set; } = "";

    object advertiser, customer, homeButton, removeButton, installButton;

    /// <summary>The string table. The client's dialog object lives with the scene and its packet handler (OnBillboardPacket mode 7) reads the
    /// global string table, so the install result, which comes after the install form closed, is shown by a dialog that never loaded.</summary>
    public GameTables Tables;

    string Common(string key) => (Tables ?? Model?.Tables)?.Common(key) ?? "";
    string Common(int id) => (Tables ?? Model?.Tables)?.Common(id) ?? "";
    string CardJobName(int value) => JobName != null ? JobName(value)
        : (Tables ?? Model?.Tables) is { } t ? t.JobNameOrEmpty(t.Skills.Jobs.GetSubJob1(value)) : "";

    /// <summary>
    /// OnLoadComplete (@0x140c30c20): UIDialog's, the close button and drag bar, m_content with its two movies (without them the dialog
    /// closes). The install face shows the advertiser movie with its title and takes the install click; the card face shows the customer
    /// movie, binds the home and remove buttons (remove enabled from GM level 50, home enabled while the billboard's home is on) and
    /// fills m_title, m_desc, m_name, m_charInfo and m_createTime and calls setProfile.
    /// </summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindDragBar();   // BindDragBar("m_dragBar")
        BindCloseButton("m_close");
        if (Host.Child("m_content") is not { } content) { Close(); return; }
        advertiser = Host.Child("advertiserMovie", content);
        customer = Host.Child("customerMovie", content);
        if (advertiser == null || customer == null) { Close(); return; }
        if (Installing)
        {
            Host.SetVisible(advertiser, true);
            Host.SetVisible(customer, false);
            SetText(Host.Entity, "m_title", Common("s_special_item_billboard_title_advertiser"));
            installButton = Host.Child("m_installButton", advertiser);
            if (installButton != null) Click(installButton, OnInstallClick);
            // Deliberate fix: the client never formats m_textLengthText at load (OnLoadComplete, uiitembillboarddialog.cpp:226-233, does not
            // touch it; the movie's ItemBillBoardDialog.onInputContent only runs on m_descInput's Event.CHANGE, and the empty start text fires
            // none, since TextField::SetTextValue (sfr_gfx_03f.cpp:601) notifies a translated text only), so the form showed the raw
            // "Character Count {0} / {1}" until the first key. One CHANGE on the input runs the movie's own handler (the handler itself is
            // not public), which formats the empty count.
            if (Host.Child("m_descInput", advertiser) is { } desc && Host.RT.GetClass("flash.events.Event") is { } evt)
                Host.Invoke(desc, "dispatchEvent", Host.RT.Construct(evt, new object[] { "change" }));
            return;
        }
        Host.SetVisible(advertiser, false);
        Host.SetVisible(customer, true);
        SetText(Host.Entity, "m_title", Common("s_special_item_billboard_title_customer"));
        homeButton = Host.Child("m_homeButton", customer);
        if (homeButton != null) Click(homeButton, () => OpenHome(Info.SecondId));
        removeButton = Host.Child("m_removeButton", customer);
        if (removeButton != null)
        {
            Click(removeButton, SendRemove);
            Host.SetVisible(removeButton, GmLevel() >= RemoveGmLevel);
        }
        SetHomeEnabled(Info.Enabled);
        long hours = (Info.End - Info.Start) / 60 / 60;
        var t = LocalTime(Info.Start);
        string charInfo = ClientFormat.Format(Common(2), Info.Type, CardJobName(Info.Value));
        string created = ClientFormat.Format(Common("s_special_item_billboard_createTime"), t.Year, t.Month, t.Day, t.Hour, t.Minute, hours);
        SetText(customer, "m_title", Info.Title);
        SetText(customer, "m_desc", Info.Text);
        SetText(customer, "m_name", ShownName(Info.SecondName));
        SetText(customer, "m_charInfo", charInfo);
        SetText(customer, "m_createTime", created);
        Host.Invoke(Host.Entity, "setProfile", ProfilePath(Info.FirstId, Info.FirstName));
    }

    /// <summary>Streamer mode switched: the owner's name again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (IsClosed || Host?.Entity == null) return;
        if (!Installing && customer != null) SetText(customer, "m_name", ShownName(Info.SecondName));
    }

    /// <summary>The home button's enabled state and the m_homeIcon's "enable" / "disable" frame.</summary>
    void SetHomeEnabled(bool on)
    {
        if (homeButton != null) Host.Set(homeButton, "enabled", on);
        if (Host.Child("m_homeIcon", customer) is { } icon) Host.Invoke(icon, "gotoAndStop", on ? "enable" : "disable");
    }

    void SetText(object parent, string name, string text)
    {
        if (Host.Child(name, parent) is { } f) Host.Set(f, "text", text ?? "");
    }

    /// <summary>BindCloseButton (uidialog.cpp:977): the child's click runs the close.</summary>
    void BindCloseButton(string name)
    {
        if (Host.Child(name) is not { } b) { Host.RT.NoteMissing("item billboard dialog: " + name); return; }
        Click(b, Close);
    }

    void Click(object button, Action a)
    {
        Func<object[], object> f = _ => { Host.RT.Guard("item billboard click", a); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", f, false, 0, false);   // ASButton::AddClickHandler
    }

    /// <summary>vfunc_67 (@0x140c31fd0): UIDialog's, the movies forgotten (ClearMovieClips), the form off.</summary>
    public override void Close()
    {
        base.Close();
        advertiser = customer = homeButton = removeButton = installButton = null;
        Installing = false;
        ItemUid = 0;
    }

    /// <summary>FUN_140c32360 (@0x140c32360): the install form for a billboard item. An open form of the same item stays, an open other one closes first.</summary>
    /// <returns>false when the form was already open for the item (nothing to load).</returns>
    public bool OpenInstall(long itemUid)
    {
        if (!IsClosed && Host?.Entity != null)
        {
            if (ItemUid == itemUid) return false;
            Close();
        }
        Installing = true;
        Info = BillboardInfo.Empty;
        ItemUid = itemUid;
        return true;
    }

    /// <summary>
    /// OnBillboardPacket (@0x140c32020): mode 6 opens the card of the given billboard (an open dialog closes first, FUN_140c32300), mode 7
    /// shows the install result as a banner. Returns true when the dialog has to be opened (loaded) for a card.
    /// </summary>
    public bool OnPacket(ItemBillboardMessage m)
    {
        switch (m)
        {
            case ItemBillboardMessage.Info i:
                if (Host?.Entity != null && !IsClosed) Close();
                Installing = false;
                ItemUid = 0;
                Info = i.Billboard;
                return true;
            case ItemBillboardMessage.InstallResult r:
                Banner(Common(ResultKey(r.Result)));
                return false;
            default:
                return false;
        }
    }

    /// <summary>The common string of the install result (0 ok, 2 the account limit, 3 the field limit, else a failure).</summary>
    public static string ResultKey(int result) => result switch
    {
        0 => "s_special_item_billboard_install_sucess",
        2 => "s_special_item_billboard_install_fail_max_account",
        3 => "s_special_item_billboard_install_fail_max_field",
        _ => "s_special_item_billboard_install_fail",
    };

    /// <summary>FUN_140c33fd0 (SendItemBillboard): the GM remove button removes the owner's billboard (mode 8), from GM level 50.</summary>
    public void SendRemove()
    {
        if (GmLevel() < RemoveGmLevel) return;
        Send(ItemBillboardRequest.GmRemove(Info.Owner));
    }

    /// <summary>
    /// FUN_140c33840 (@0x140c33840), the install button: the install checks, then the typed title, description and home check with ' made `;
    /// an empty title or description shows common 0x8b3 (1); a title past 15 or a description past 100 characters does nothing; the ban text
    /// checks show their message; else the confirm box s_special_item_billboard_install_info.
    /// </summary>
    public void OnInstallClick()
    {
        if (advertiser == null || !CanInstall()) return;
        object title = Host.Child("m_titleInput", advertiser), desc = Host.Child("m_descInput", advertiser), check = Host.Child("m_homeEnableCheckBox", advertiser);
        if (title == null || desc == null || check == null) return;
        string t = (Rt.ToString(Host.Get(title, "text")) ?? "").Replace('\'', '`');
        string d = (Rt.ToString(Host.Get(desc, "text")) ?? "").Replace('\'', '`');
        bool home = Rt.ToBoolean(Host.Get(check, "selected"));
        TryInstall(t, d, home);
    }

    /// <summary>The install click's checks on the read texts (<see cref="OnInstallClick"/>).</summary>
    public bool TryInstall(string title, string description, bool home)
    {
        if (title.Length < 1 || description.Length < 1) { Notice(ClientFormat.Format(Common(0x8b3), 1)); return false; }
        if (title.Length > MaxTitle || description.Length > MaxDescription) return false;
        if ((CheckTitle(title) ?? CheckDescription(description)) is { } bad) { Notice(bad); return false; }
        // StringFormat(L"{0}'{1}'{2}", title, description, home): the bool is written as an int by the exe's formatter (fmt/format.h:118)
        LastInstallInfo = title + "'" + description + "'" + (home ? "1" : "0");
        var box = MessageBoxQueue.Create(1, Common("s_special_item_billboard_install_info"), null, "");
        box.ItemUid = ItemUid;
        box.Args.Add(LastInstallInfo);
        box.Callback = OnInstallBox;
        ShowBox(box);
        return true;
    }

    /// <summary>FUN_140c34050 (@0x140c34050, uiitembillboarddialog.cpp:583-595): yes finds the box's item in the bag (FindItemByUid; gone: nothing,
    /// the form stays), uses it with the info string through the inventory (Unk_Inventory::FUN_140a63880, <see cref="RequestUse"/>) and closes.</summary>
    bool OnInstallBox(int result, MessageBoxData data)
    {
        if (result != 0) return true;
        if (FindItem(data.ItemUid) is not { } item) return true;
        RequestUse(item, data.Args.Count > 0 ? data.Args[0] : "");
        Close();
        return true;
    }

    /// <summary>
    /// UIItemBillBoardDialog::CanInstallBillboard (@0x140c323f0, uiitembillboarddialog.cpp:367-513):
    /// checks player/field, spammer level &amp; adventure level, field kind, idle state &amp; field sub-scene, shutdown event,
    /// 230-unit clearance from interact objects, portal box containment, 230-unit clearance from friendly NPC cell centers,
    /// ground cube (z-1) solidity and 3x3 neighborhood occupancy, and 230-unit clearance from restricted entities.
    /// Shows the client's system notice and returns false on the first failed gate.
    /// </summary>
    public static bool CanInstallBillboard(BillboardInstallEnv env, GameTables tables, Action<string> notice)
    {
        if (env == null || !env.HasLocalPlayer || !env.HasFieldData) return false;
        string Key(string k) => tables?.Common(k) ?? k;
        bool Fail(string text) { notice?.Invoke(text); return false; }

        if (env.SpammerBlockError != 0)
        {
            if (env.SpammerBlockError == 1)
                return Fail(ClientFormat.Format(Key("s_common_block_for_spamer_not_enough_max_level"), env.MinSpammerLevel));
            if (env.SpammerBlockError == 2)
                return Fail(ClientFormat.Format(Key("s_common_block_for_spamer_not_enough_adventure_level"), env.MinSpammerAdventureLevel));
            return Fail(Key("s_common_block_for_spamer_level_and_adventure_level"));
        }
        if (env.FieldDisallowsBillboard)
            return Fail(Key("s_msg_item_install_bill_board_cant_install"));
        if (env.PlayerStateId != BillboardInstallEnv.IdleStateId || env.SubSceneId != BillboardInstallEnv.FieldSubSceneId)
            return Fail(Key("s_msg_item_install_bill_board_invalid_state"));
        if (env.BillboardShutdown)
            return Fail(Key("s_banner_billboard_shutdown"));

        // Snap player position to cube cell center (FUN_1408a14c0 -> FUN_1408a03c0 -> FUN_1408a0400 -> FUN_1408a15b0)
        var cell = CubeCell.Of(env.PlayerPos);
        var center = new System.Numerics.Vector3(cell.X * CubeCell.Size, cell.Y * CubeCell.Size, cell.Z * CubeCell.Size);

        if (env.InteractPositions != null)
        {
            foreach (var pos in env.InteractPositions)
                if (System.Numerics.Vector3.Distance(pos, center) < BillboardInstallEnv.MinSpacing)
                    return Fail(Key("s_msg_item_install_bill_board_cant_install"));
        }
        if (env.HasPortalAt != null && env.HasPortalAt(center))
            return Fail(Key("s_msg_item_install_bill_board_cant_install"));

        if (env.FriendlyNpcPositions != null)
        {
            foreach (var npcPos in env.FriendlyNpcPositions)
            {
                var nc = CubeCell.Of(npcPos);
                var npcCenter = new System.Numerics.Vector3(nc.X * CubeCell.Size, nc.Y * CubeCell.Size, nc.Z * CubeCell.Size);
                if (System.Numerics.Vector3.Distance(npcCenter, center) < BillboardInstallEnv.MinSpacing)
                    return Fail(Key("s_msg_item_install_bill_board_cant_install"));
            }
        }

        if (env.CubeAtCell != null)
        {
            var below = env.CubeAtCell((cell.X, cell.Y, cell.Z - 1));
            if (!below.Exists || !below.GroundSolid)
                return Fail(Key("s_msg_item_install_bill_board_cant_install"));
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    var nb = env.CubeAtCell((cell.X + dx, cell.Y + dy, cell.Z - 1));
                    if (nb.Exists && nb.SalableGroup != 0)   // m_nCount (:483): a salable plot cube
                        return Fail(Key("s_msg_item_install_bill_board_cant_install"));
                }
        }

        if (env.RestrictedEntityPositions != null)
        {
            foreach (var entPos in env.RestrictedEntityPositions)
                if (System.Numerics.Vector3.Distance(entPos, center) < BillboardInstallEnv.MinSpacing)
                    return Fail(Key("s_msg_item_install_bill_board_cant_install"));
        }

        return true;
    }
}
