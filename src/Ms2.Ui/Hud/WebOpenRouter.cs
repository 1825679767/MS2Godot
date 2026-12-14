using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// CSceneStateGame::OnWebOpen (@0x141733140, scenestategame.cpp:3743): the server's WebOpen packet (u8 type, unicode address).
/// The address is expanded first (CWebBrowserService::ExpandUrlPrefix). Type 1 hands the raw address to the ranking dialog
/// 0x4f24 (SelectCategoryByUrl, then OpenDialog) when feature 0x3f (InGameRank) is on and the dialog is there, otherwise the
/// web browser 0x4e6a navigates to the expanded address when feature 0x3b (Maview) is on. Type 0 stores the expanded address
/// on the world service (FUN_141bd9950: m_a60), whose next tick (WorldService::OnTick, worldservice_1.cpp:9905) opens it in
/// the external browser (FUN_1418fe1c0) and empties it, so of two addresses in one tick the last one opens. Type 2 navigates
/// the web browser 0x4e6a when feature 0x5c (AdventureBar) is on. Any other type does nothing.
/// </summary>
public sealed class WebOpenRouter
{
    /// <summary>The features OnWebOpen checks: InGameRank (0x3f), Maview (0x3b), AdventureBar (0x5c).</summary>
    public const int RankingFeature = 0x3f, MaviewFeature = 0x3b, AdventureBarFeature = 0x5c;

    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>CWebBrowserService::ExpandUrlPrefix.</summary>
    public Func<string, string> ExpandUrlPrefix = url => url;
    /// <summary>FUN_140b2d030(0x4f24) found the ranking dialog: SelectCategoryByUrl(raw address) and OpenDialog(0x4f24); false
    /// when there is no dialog.</summary>
    public Func<string, bool> OpenRankingByUrl = _ => false;
    /// <summary>FindWebBrowser(0x4e6a)->Navigate(expanded address, true).</summary>
    public Action<string> Navigate = _ => { };
    /// <summary>FUN_1418fe1c0 (uicommon.cpp:705): the external browser.</summary>
    public Action<string> OpenExternal = _ => { };
    /// <summary>Asks for one <see cref="Tick"/> on the next frame (the world service's tick).</summary>
    public Action ScheduleTick = () => { };

    /// <summary>WorldService m_a60: the address the next tick opens externally; empty when none.</summary>
    public string PendingExternal { get; private set; } = "";

    /// <summary>OnWebOpen.</summary>
    public void Handle(int type, string url)
    {
        url ??= "";
        string target = ExpandUrlPrefix(url) ?? "";
        if (type == 1)
        {
            if (FeatureEnabled(RankingFeature) && OpenRankingByUrl(url)) return;
            if (FeatureEnabled(MaviewFeature)) Navigate(target);
        }
        else if (type == 0)
        {
            PendingExternal = target;
            ScheduleTick();
        }
        else if (type == 2)
        {
            if (FeatureEnabled(AdventureBarFeature)) Navigate(target);
        }
    }

    /// <summary>WorldService::OnTick's m_a60 step: a stored address opens in the external browser and is emptied.</summary>
    public void Tick()
    {
        if (PendingExternal.Length == 0) return;
        string url = PendingExternal;
        PendingExternal = "";
        OpenExternal(url);
    }
}
