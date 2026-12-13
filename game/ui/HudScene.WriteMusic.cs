using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2Godot.Ui;

/// <summary>
/// UIWriteMusicDialog (0x4eed, <see cref="WriteMusicDialogController"/>): the score editor. A score item's use (invenslot.cpp:800-850) opens it
/// for a blank score (BeginWriteWithItem) or asks the server for the text of a written one (ViewScore); the manager's ScoreMade, ComposeResult
/// and ScoreTextShown answers reach <see cref="WriteMusicSession"/>.
/// The blocked action 0x10 shows its box (FUN_140a30ad0, invenslot.cpp:827) after the pre-listening check.
/// STILL-OPEN: the account content shutdown flag (content 5) check of the use.
/// </summary>
public partial class HudScene
{
    /// <summary>The blocked action of a score's use (invenslot.cpp:827).</summary>
    const int WriteMusicAction = 0x10;
    WriteMusicSession writeMusic;
    WriteMusicDialogController writeMusicDialog;
    MovieDialog writeMusicMovie;

    bool WriteMusicOpen => writeMusicDialog != null && !writeMusicDialog.IsClosed;

    WriteMusicSession EnsureWriteMusic(Ms2Godot.Net.LiveSession live)
    {
        if (writeMusic != null) return writeMusic;
        var mgr = EnsureInstrumentManager(live);
        var tables = hudModel.Tables;
        writeMusic = new WriteMusicSession
        {
            LocalName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            Notice = text => SystemNoticeText(text),
            Common = key => tables.Common(key) ?? "",
            CommonById = id => tables.Common(id) ?? "",
            ItemName = it => ItemTooltip.FormatName(tables, it),
            TextColor = tables.Items.TextColor,
        };
        writeMusic.Attach(mgr);
        writeMusic.OpenDialog = () => OpenWriteMusicDialog(live, mgr);
        return writeMusic;
    }

    /// <summary>The score item's use: the checks of invenslot.cpp:800-850, then the dialog or the viewer.</summary>
    void OpenMusicScoreItem(Item item)
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) { GD.Print("write music: needs the live session"); return; }
        var mgr = EnsureInstrumentManager(live);
        var session = EnsureWriteMusic(live);
        if (!mgr.FeatureEnabled(10)) return;
        if (InstrumentOpen) { mgr.Notice("s_play_instrument_cant_while_play_instrument"); return; }
        if (mgr.HasOtherFlags(1)) { mgr.Notice("s_play_instrument_cant_while_pre_listening"); return; }
        if (live.Blocks.BlockedBox(WriteMusicAction)) return;
        if (item.Record is not { HasMusic: true } r) return;
        if (string.IsNullOrEmpty(r.MusicWriter))
        {
            // invenslot.cpp:836-839: OpenDialog(0x4eed) then BeginWriteWithItem, the movie loading after both; a refused begin (a score
            // being viewed) still opens the dialog. The load here is synchronous, so the item is set first.
            session.BeginWriteWithItem(item);
            if (!WriteMusicOpen) session.OpenDialog();
        }
        else session.ViewScore(item);
    }

    void OpenWriteMusicDialog(Ms2Godot.Net.LiveSession live, InstrumentManager mgr)
    {
        if (WriteMusicOpen) return;
        CloseWriteMusic();
        var t = hudModel.Tables;
        var checker = CommunityChecker();
        WriteMusicDialogController c = null;
        c = new WriteMusicDialogController
        {
            Session = writeMusic, Table = t.Instruments,
            CheckTitle = title => checker.CheckMusicTitle(title, out var msg) != 0 ? msg ?? "" : null,
            ClipboardSet = SystemClipboard.Instance.SetText,                  // GFxManager SetClipboardText (:541)
            // ExpandUrlPrefix is not ported: the constant goes out as given (a plain address is unchanged by it); the KMS data's
            // "maview:/News/..." needs the launcher's maview address (SetMaviewUrl), which this client has none of, so it opens nothing
            WebPageUrl = t.WriteMusicDetailWebPage ?? "",
            OpenUrl = WebBrowser.OpenExternal,                                 // FUN_1418fe1c0
            StoryBookId = t.WriteMusicStoryBookId,
            OpenBook = id => CartoonBookState.OpenBook(id, 0x22, c.EntityLayer, CartoonOpen ? cartoon : null, OpenCartoon),
            CloseStoryBook = id => { if (CartoonOpen && CartoonBookState.BookId == id) cartoon.Close(); },
            PickSavePath = done => PickMusicFile(true, done),
            PickLoadPath = done => PickMusicFile(false, done),
        };
        c.Unloaded += () => { writeMusicMovie?.Host.Unload(); writeMusicMovie?.QueueFree(); writeMusicMovie = null; };
        writeMusicDialog = c;
        writeMusicMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(writeMusicMovie);
    }

    /// <summary>OnClickSaveFile / ImportMmlFile (uiwritemusicdialog.cpp:1050-1059, :1148-1152): ./Custom/Music made when missing, then
    /// the save or open dialog there for "ms2mml Files (*.ms2mml)".</summary>
    void PickMusicFile(bool save, Action<string> done)
    {
        const string dir = "./Custom/Music";
        System.IO.Directory.CreateDirectory(Ms2Godot.Net.UgcFileService.Global(dir, true));
        Ms2Godot.Net.UgcFileService.PickFile(this, dir, "*.ms2mml ; ms2mml Files", save, done);
    }

    void CloseWriteMusic()
    {
        if (WriteMusicOpen) writeMusicDialog.Close();
        if (writeMusicMovie != null) { writeMusicMovie.Host.Unload(); writeMusicMovie.QueueFree(); writeMusicMovie = null; }
    }

    /// <summary>UIWriteMusicDialog::vfunc_72, per frame while the dialog lives.</summary>
    void WriteMusicTick()
    {
        if (WriteMusicOpen) writeMusicDialog.Update();
    }

    internal bool WriteMusicIsOpen => WriteMusicOpen;
}
