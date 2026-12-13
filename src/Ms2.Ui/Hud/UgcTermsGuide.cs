using System;

namespace Ms2.Ui.Hud;

/// <summary>
/// The UGC terms box's answer, FUN_141900c80 (@0x141900c80, uicommon.cpp:1416), which every terms box answer runs first: the game
/// menu design entry (UIGameMenuDialog::FUN_14193d8a0, uigamemenudialog.cpp:2258), the house mark (UIHouseMarkEntity::OnTermsResult,
/// uihousemark.cpp:577), the character create page (uicharactercreateselectdialog.cpp:500) and the merat market
/// (uimeratmarketdialog.cpp:4771); UIMessageBox::FUN_1419fb630 (uimessagebox.cpp:1266) is the same body. Button 2 opens the
/// UGCInfoStoryBookID story book, button 3 the UGCInfoDetailViewPage address in the external browser after its prefix is
/// expanded; both keep the box open. Any other answer closes the story book when it shows that book, and closes the box.
/// </summary>
public sealed class UgcTermsGuide
{
    /// <summary>ClientConstants UGCInfoStoryBookID (+0xd358).</summary>
    public int StoryBookId;
    /// <summary>ClientConstants UGCInfoDetailViewPage (+0xd2f8).</summary>
    public string DetailViewPage = "";
    /// <summary>CWebBrowserService::ExpandUrlPrefix.</summary>
    public Func<string, string> ExpandUrlPrefix = url => url;
    /// <summary>FUN_1418fe1c0 (uicommon.cpp:705): the external browser.</summary>
    public Action<string> OpenExternal = _ => { };
    /// <summary>FindCartoonDialog(0x4e87)->OpenBook(id, 0x22, 0).</summary>
    public Action<int> OpenBook = _ => { };
    /// <summary>The cartoon dialog 0x4e87 closes when it is shown with this book (vfunc_55 == 0 and GetBookId == id).</summary>
    public Action<int> CloseBookIfShown = _ => { };

    /// <summary>FUN_141900c80: true when the box closes.</summary>
    public bool Answer(int button)
    {
        if (button == 2) { OpenBook(StoryBookId); return false; }
        if (button == 3) { OpenExternal(ExpandUrlPrefix(DetailViewPage) ?? ""); return false; }
        CloseBookIfShown(StoryBookId);
        return true;
    }
}
