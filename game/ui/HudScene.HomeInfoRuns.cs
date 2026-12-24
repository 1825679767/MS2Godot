using System;
using System.Collections.Generic;
using System.Linq;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The live run's reach into the home info dialogs (LiveSession.HomeInfoRuns.cs): the movie's callbacks as its buttons
/// call them, the edit dialog's inputs and confirm, and the budget box's answer through the message box's own OnClick.</summary>
public partial class HudScene
{
    internal bool HomeInfoIsOpen => HomeInfoOpen;
    internal bool HomeInfoEditIsOpen => HomeInfoEditOpen;
    internal bool VisitorsBookIsOpen => VisitorsBookOpen;

    internal (long Meso, long Merat) HomeInfoWallet =>
        hudModel.HasLocalPlayer ? (hudModel.Player.Mesos, hudModel.Player.Merats + hudModel.Player.RedMerat) : (0, 0);

    internal string HomeInfoState
    {
        get
        {
            var m = liveHome?.CubeMap;
            var cd = liveHome?.HomeCooldowns;
            long now = liveHome?.ServerTime ?? 0;
            var w = HomeInfoWallet;
            return $"open {HomeInfoOpen} loaded {homeInfoMovie?.Loaded} owner {m?.Owner} own account {liveHome?.OwnAccountId} name '{m?.Name}' " +
                   $"notice '{(HomeInfoOpen ? homeInfo.NoticeText() : m?.Message)}' score {m?.CurrentArchitectScore}/{m?.ArchitectScore} " +
                   $"balance {m?.BalanceMeso}/{m?.BalanceMerat} wallet {w.Meso}/{w.Merat} helpers [{string.Join(" ", m?.Helpers ?? Array.Empty<long>())}] " +
                   $"rows [{(HomeInfoOpen ? string.Join(" ", homeInfo.HelperRows()) : "")}] " +
                   $"bank left {cd?.BankRemainingMs(now)} ms doctor left {cd?.DoctorRemainingMs(now)} ms " +
                   $"plot {m?.PlotGroup}/{m?.PlotMap} address '{HomeInfoAddressNow}'";
        }
    }

    /// <summary>The home info dialog's address line as GetAddressText builds it (<see cref="Ms2.Ui.AddressTable.HomeInfoAddress"/>).</summary>
    internal string HomeInfoAddressNow => liveHome == null ? "" :
        Ms2.Ui.AddressTable.HomeInfoAddress(hudModel.HasLocalPlayer, liveHome.Home, liveHome.CubeMap, liveHome.UgcMaps(), id => hudModel.Tables.MapName(id), ApartmentTexts);

    /// <summary>The home menu's design save (<paramref name="blueprint"/> false) or blueprint save entry as its button calls it;
    /// false when the menu is not open.</summary>
    internal bool HomeMenuSaveScripted(bool blueprint)
    {
        if (!HomeMenuOpen) return false;
        if (blueprint) homeMenu.OnBlueprintSave(); else homeMenu.OnDesignSave();
        return true;
    }

    internal bool HomeMenuIsOpen => HomeMenuOpen;

    internal string HomeSaveSlotState => HomeSaveSlotOpen ? $"open mode {homeSaveSlot.SaveMode} loaded {homeSaveSlotMovie?.Loaded}" : "closed";

    internal void HomeSaveSlotCloseScripted() { if (HomeSaveSlotOpen) homeSaveSlot.Close(); }

    internal bool HomeInfoOpenScripted()
    {
        if (!HomeInfoOpen) OpenHomeInfo();
        return HomeInfoOpen;
    }

    internal void HomeInfoCloseScripted()
    {
        if (HomeInfoEditOpen) homeInfoEdit.Close();
        if (VisitorsBookOpen) visitorsBook.Close();
        if (HomeInfoOpen) homeInfo.Close();
    }

    /// <summary>The movie's ExternalInterface call <paramref name="name"/> on the open dialog; false when it is not open.</summary>
    internal bool HomeInfoCallScripted(string name, params object[] args) => HomeInfoOpen && homeInfo.OnCallback(name, args);

    /// <summary>Types <paramref name="name"/> and <paramref name="notice"/> into the open edit dialog and presses its confirm.</summary>
    internal bool HomeInfoEditConfirmScripted(string name, string notice)
    {
        if (!HomeInfoEditOpen || homeInfoEdit.Host?.Entity == null) return false;
        var h = homeInfoEdit.Host;
        if (h.Child("m_homeName") is { } n) h.Set(n, "text", name);
        if (h.Child("m_homeNotice") is { } t) h.Set(t, "text", notice);
        return homeInfoEdit.OnCallback("OnConfirm", Array.Empty<object>());
    }

    /// <summary>The open message box's first button with <paramref name="clickTag"/> as the movie's tag (the budget box's input
    /// "meso:merat"); <paramref name="extra"/> picks the box by its tag, null takes any. False without such a box.</summary>
    internal bool MessageBoxClickScripted(int button, string clickTag, string extra = null)
    {
        if (MessageBoxQueue.Layer is not { } layer || layer.CurrentBox is not { } box) return false;
        if (extra != null && box.Extra != extra) return false;
        return layer.OnCallback("OnClick", new object[] { (double)button, (double)box.Id, clickTag ?? box.Extra });
    }

    internal bool HomePasswordIsOpen => HomePasswordOpen;
    internal bool MaidDialogIsOpen => MaidDialogOpen;

    /// <summary>The movie's ExternalInterface call <paramref name="name"/> on the open password dialog; false when it is not open.</summary>
    internal bool HomePasswordCallScripted(string name, params object[] args) => HomePasswordOpen && homePassword.OnCallback(name, args);

    internal void HomePasswordCloseScripted() { if (HomePasswordOpen) homePassword.Close(); }

    internal void MaidDialogCloseScripted() => CloseMaidDialog();

    internal bool HomeOptionIsOpen => HomeOptionOpen;
    internal bool HomeResizeIsOpen => HomeResizeOpen;

    internal bool HomeOptionOpenScripted()
    {
        if (!HomeOptionOpen) OpenHomeOption();
        return HomeOptionOpen;
    }

    /// <summary>The movie's "apply" with the open type, the password and the rows setData gave it unchanged; false when the dialog
    /// is not open or has no rows yet.</summary>
    internal bool HomeOptionApplyScripted(int openType, string password)
    {
        if (!HomeOptionOpen || homeOption.Members() is not { } members) return false;
        var args = new List<object> { openType, password };
        foreach (var (key, value) in members) if (key != "opentype") args.Add(value);
        return homeOption.OnCallback("apply", args.ToArray());
    }

    internal void HomeOptionCloseScripted() { if (HomeOptionOpen) homeOption.Close(); }

    internal string MessageBoxNow => MessageBoxQueue.Layer?.CurrentBox is { } b ? $"type {b.Type} tag '{b.Extra}' text '{b.Msg}'" : "none";

    internal bool HousingPointIsOpen => HousingPointOpen;
    internal bool CubeNoticeIsOpen => CubeNoticeOpen;
    internal bool UgcPortalIsOpen => UgcPortalOpen;
    internal bool UgcCameraIsOpen => UgcCameraOpen;
    internal bool RealEstateIsOpen => RealEstateOpen;
    internal int HouseMarkCount => houseMark?.Marks.Count ?? 0;

    /// <summary>The distance the scripted notice gets: read from 675 units, so the popup shows at the home's entry.</summary>
    internal const byte CubeNoticeScriptedDistance = 5;

    /// <summary>Types <paramref name="text"/> into the open notice cube dialog and presses its apply (the movie's OnApply reads
    /// the text and the distance slider); false when it is not open.</summary>
    internal bool CubeNoticeApplyScripted(string text)
    {
        if (!CubeNoticeOpen || cubeNotice.Host?.Entity == null) return false;
        var h = cubeNotice.Host;
        if (h.Child("m_textMessage") is { } t) h.Set(t, "text", text);
        if (h.Child("m_sliderDistance") is { } s) h.Set(s, "value", (double)CubeNoticeScriptedDistance);
        return cubeNotice.OnCallback("OnApply", Array.Empty<object>());
    }

    /// <summary>Types <paramref name="name"/> into the open portal dialog and presses its apply; false when it is not open.</summary>
    internal bool UgcPortalApplyScripted(string name)
    {
        if (!UgcPortalOpen || ugcPortal.Host?.Entity == null) return false;
        var h = ugcPortal.Host;
        if (h.Child("m_textName") is { } t) h.Set(t, "text", name);
        return ugcPortal.OnCallback("OnApply", Array.Empty<object>());
    }

    /// <summary>The key row's toggle of the UGC camera.</summary>
    internal void UgcCameraToggleScripted() => ToggleUgcCamera();

    /// <summary>The movie's shutter with the stage rect; false when the camera is not open.</summary>
    internal bool UgcCameraShutterScripted(float x, float y, float w, float h) =>
        UgcCameraOpen && ugcCamera.OnCallback("OnSnapShot", new object[] { (double)x, (double)y, (double)w, (double)h });

    internal (int State, string Path) UgcCameraShot => UgcCameraOpen ? (ugcCamera.State, ugcCamera.SavedPath) : (-1, "");

    /// <summary>The first sale sign mark's button click (the plot window's toggle); false without a mark.</summary>
    internal bool HouseMarkClickScripted()
    {
        if (houseMark == null || houseMark.Marks.Count == 0) return false;
        houseMark.Click(houseMark.Marks.Values.First());
        return true;
    }

    /// <summary>The first sale sign mark showing the sale icon (IconType 0) whose plot group asks no trophy: its button click;
    /// the group, or 0 without such a mark.</summary>
    internal int HouseMarkBuyClickScripted()
    {
        if (houseMark == null || Net.LiveSession.Instance is not { FieldId: int f } live) return 0;
        var maps = live.UgcMaps();
        foreach (var m in houseMark.Marks.Values)
        {
            if (m.IconType != 0 || maps?.GroupOf(f, m.Group) is not { TrophyId: 0 }) continue;
            houseMark.Click(m);
            return m.Group;
        }
        return 0;
    }

    /// <summary>The plot window's (0x4e76) movie callback as its buttons call it; false when the window is not open.</summary>
    internal bool RealEstateCallScripted(string name) => RealEstateOpen && realEstate.OnCallback(name, Array.Empty<object>());

    /// <summary>The game menu's OnContract (the plot window on the own plot).</summary>
    internal void RealEstateOwnOpenScripted() { if (!RealEstateOpen) OnGameMenuContract(); }

    internal bool RealEstateSellIsOpen => RealEstateSellOpen;

    /// <summary>The forfeit window's (0x4e82) movie callback as its buttons call it; false when the window is not open.</summary>
    internal bool RealEstateSellCallScripted(string name) => RealEstateSellOpen && realEstateSell.OnCallback(name, Array.Empty<object>());

    /// <summary>The own character's name, the forfeit window's confirm text.</summary>
    internal string PlayerNameNow => hudModel.HasLocalPlayer ? hudModel.Player.Name ?? "" : "";

    internal void HomeConfigCloseScripted()
    {
        if (RealEstateSellOpen) realEstateSell.Close();
        if (CubeNoticeOpen) cubeNotice.Close();
        if (UgcPortalOpen) ugcPortal.Close();
        if (RealEstateOpen) realEstate.Close();
    }
}
