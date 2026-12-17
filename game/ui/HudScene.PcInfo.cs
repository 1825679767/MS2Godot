using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The other player's character window: UIPCInfoDialog (UI id 0x4ec8, uipcinfodialog.cpp), the same movie and type name as
/// the own window ("MyInfoDialog", uipcinfodialog.h:27), run by <see cref="MyInfoController"/> with
/// <see cref="MyInfoController.PcInfoDialog"/>. The popup menu's View Character sends the request (SendOp 0x1E); the answer
/// (RecvOp 0x78) goes to the request state, which the client keeps in the dialog object between opens
/// (<see cref="PcInfoRequests"/>), and opens the window or refreshes the loaded one. The 3D paper doll
/// (UIAvatarPC, uipcinfodialog.cpp:275, 332-371, 447-469, vfunc_25 :1809) is built once from the record's equips, active
/// layer-2 outfits and unpacked skin colours (<see cref="Ms2Godot.Net.CharacterLook.FromPcInfo"/>) and freed on close
/// (vfunc_67 :490). The record's gems are worn on the doll (uipcinfodialog.cpp:436-446): its transparency gem's slots stay
/// off the look (<see cref="PcInfoGemHidden"/>). MyPC's ride with m_nHidePCInfo > 1 closes 0x4ec8 with the other info
/// windows (mypc.cpp:3311, HudScene.Ride's CloseOnRide).
/// </summary>
public partial class HudScene
{
    readonly PcInfoRequests pcInfoRequests = new() { TickMs = () => (uint)Time.GetTicksMsec() };
    MyInfoController pcInfo;
    MovieDialog pcInfoMovie;                    // from open until OnEndClose
    AvatarView pcInfoView;                      // remote UIAvatarPC render target, from first lookup until close/refresh
    Action unwatchPcInfo;

    bool PcInfoOpen => pcInfo is { IsClosed: false };

    void FreePcInfoView()
    {
        if (pcInfoView == null) return;
        pcInfoView.QueueFree();
        pcInfoView = null;
    }

    /// <summary>The answer's subscribers: the session's 0x78 to the request state, and its outcomes to the window.</summary>
    void WatchPcInfo()
    {
        Action open = OpenPcInfo;
        Action refresh = () => { if (!PcInfoOpen) return; FreePcInfoView(); pcInfo.ShowRecord(); };
        Action<int> box = id => MessageBoxQueue.ShowCommon(id, 0, null, "");    // FUN_140d73bc0(0x26, 0, 0, "")
        pcInfoRequests.Open += open; pcInfoRequests.Refresh += refresh; pcInfoRequests.CommonBox += box;
        var live = Ms2Godot.Net.LiveSession.Instance;
        // FUN_14132c330 (uipcinfodialog.cpp:313): FormatBuddy with the buddy list (FindByAccount) and the ugc map rows
        pcInfoRequests.FormatBuddy = live == null ? null : i => AddressTable.FormatBuddy(live.Buddies.FindByAccount(i.CharacterId),
            live.UgcMaps(), id => hudModel.Tables.MapName(id), i.HomeMapId, i.HomeGroup, i.HomeName);
        // vfunc_79: vfunc_55 == 1 (closed) opens; FUN_1422dc430 (m_54, the movie loaded) refreshes
        Action<CharacterInfoAnswer> answered = a => pcInfoRequests.OnAnswer(a, pcInfo == null || pcInfo.IsClosed,
                                                                           PcInfoOpen && pcInfo.Host?.Entity != null);
        if (live != null) live.CharacterInfoReceived += answered;
        unwatchPcInfo = () =>
        {
            pcInfoRequests.Open -= open; pcInfoRequests.Refresh -= refresh; pcInfoRequests.CommonBox -= box;
            if (live != null) live.CharacterInfoReceived -= answered;
        };
    }

    /// <summary>
    /// CUIService::OpenDialog(0x4ec8): the window over the answer's record (m_spInfo). Nothing is sent from it: the window's
    /// buttons are only logged.
    /// </summary>
    void OpenPcInfo()
    {
        if (GuideRefusesOpen("MyInfoDialog")) return;
        FreePcInfoView();
        if (pcInfoMovie != null) { pcInfoMovie.Host.Unload(); pcInfoMovie.QueueFree(); pcInfoMovie = null; }
        if (pcInfoRequests.Info == null) return;
        var live = Ms2Godot.Net.LiveSession.Instance;
        Func<long> now = () => live?.GameSession?.ServerTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var c = new MyInfoController
        {
            PcInfoDialog = true, Requests = pcInfoRequests, Record = () => pcInfoRequests.Info, ServerTime = now,
            ActionKeyDown = ActionKeyDown,
            IsPreviewHudOn = () => itemPreviewHudOn,
            PreviewItem = item => OpenItemPreview(item, 0),
            LocalPlayerDead = () => Ms2Godot.Net.LiveSession.Instance?.Me.Dead ?? false,
            Shield = () => ownBuffs?.TotalShieldValue() ?? 0,   // BuildShieldRow reads the local player's shield here too
            RotateLimit = avatarLimit ??= Ms2.Ui.Hud.AvatarRotateLimit.FromConstants(assets.Packs),
        };
        c.SystemNotice += SystemNotice;
        c.ToggleDialog += id => GD.Print($"character info: dialog 0x{id:x} is not in this HUD");
        c.OpenDialog += id => GD.Print($"character info: dialog 0x{id:x} is not in this HUD");
        c.Button += name => GD.Print($"character info: {name} is not sent (display only)");
        // GetProfileImagePath (@0x141336c90): FUN_141028be0(id, picture, 1)
        c.ProfileImagePath = pc => Ms2Godot.Net.ProfileImageService.Images.Path(pc.CharacterId, pc.Picture, true);
        BindBoxAnswers();
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        string avatar = "img://" + m.Host.Id + ":avatar/";
        AvatarView view = null;
        m.View.ImageLookup = url =>
        {
            if (!url.StartsWith(avatar, StringComparison.OrdinalIgnoreCase) || c.Avatar == null || c.IsClosed) return null;
            if (view != null && (!IsInstanceValid(view) || view.IsQueuedForDeletion())) view = null;
            if (view == null && AvatarView.SizeOf(url) is { } size
                && Ms2Godot.Net.CharacterLook.FromPcInfo(c.Info, PcInfoGemHidden(c.Info)) is { } look
                && (view = AvatarView.Create(assets.Packs, Settings.NifXml, size, c.Avatar, other: look)) != null)
            {
                pcInfoView = view;
                AddChild(view);
            }
            return view?.Image;
        };
        c.Unloaded += () =>
        {
            if (view != null)
            {
                if (IsInstanceValid(view)) view.QueueFree();
                if (pcInfoView == view) pcInfoView = null;
                view = null;
            }
            m.Host.Unload();
            m.QueueFree();
            if (pcInfoMovie == m) pcInfoMovie = null;
        };
        pcInfo = c; pcInfoMovie = m;
        uiRoot.AddChild(m);
    }

    /// <summary>
    /// The slots the record's transparency gem hides on the doll (<see cref="GemEquip.TransparentSlotsOf"/>): each gem is worn
    /// on the AvatarPC (uipcinfodialog.cpp:436-446), whose CanUseItem is the record avatar's (<see cref="PcItemUse.RecordAvatar"/>,
    /// with the field PC of the record's character when there is one) and the field's gemSystem decides.
    /// </summary>
    IReadOnlyCollection<EquipSlot> PcInfoGemHidden(PcInfo info)
    {
        if (info?.Gems is not { Count: > 0 } gems) return null;
        var live = Ms2Godot.Net.LiveSession.Active ? Ms2Godot.Net.LiveSession.Instance : null;
        Func<long> now = live != null ? () => live.ServerTime : null;
        PcItemUse.Pc fieldPc = null;
        if (live != null && info.CharacterId != 0)
        {
            if (info.CharacterId == live.CharacterId) fieldPc = live.OwnItemUsePc();
            else
                foreach (var p in live.FieldPcs)
                    if (p.CharacterId == info.CharacterId)
                    {
                        fieldPc = new PcItemUse.Pc { PcBangGrade = p.PcBangGrade, PremiumTime = p.PremiumTime };
                        if (now != null) fieldPc.ServerTime = now;
                        break;
                    }
        }
        var avatar = PcItemUse.RecordAvatar(info.CharacterId, fieldPc, now);
        var items = hudModel.Tables.Items;
        bool gemSystem;
        try { gemSystem = FieldData.FindByXBlock(assets.Packs, xblock)?.GemSystem ?? true; }
        catch (Exception ex) { GD.PushWarning("field data: " + ex.Message); gemSystem = true; }
        return GemEquip.TransparentSlotsOf(gems, g => PcItemUse.CanUseItem(g, items?.Get(g.Id), avatar), gemSystem);
    }
}
