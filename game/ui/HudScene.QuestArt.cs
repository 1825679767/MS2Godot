using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

// The quest journal's own art (Native.QuestCanvas), and which window opens over its controller.
public partial class HudScene
{
    Native.NativeWindowArt questArt;     // kept from the first open for the next ones
    System.Threading.Tasks.Task<Native.NativeWindowArt> questArtStarted;
    bool questArtBroken;                 // the player's UI packs lack a part of the native window

    /// <summary>Starts to lay the pictures out on a worker, at the session's first open: not at the field load, whose memory they would
    /// add to for players who never open the journal or have the original one. The journal for fingers has its own pictures.</summary>
    void PrepareQuestArt()
    {
        if (questArt == null && questArtStarted == null && !Settings.OriginalInventory && !questArtBroken && assets != null && !QuestPhoneChosen)
            questArtStarted = Native.NativeWindowArt.Start(assets, Native.QuestCanvas.Movie, Native.QuestCanvas.Ask);
    }

    /// <summary>The window's art; null when the movie's window is to open, because the player chose it or because their UI packs
    /// (own or damaged ones) lack something the native window draws.</summary>
    Native.NativeWindowArt QuestArt()
    {
        if (Settings.OriginalInventory || questArtBroken) return null;
        try { questArt ??= Native.NativeWindowArt.Finish(questArtStarted, assets, Native.QuestCanvas.Movie, Native.QuestCanvas.Ask); }
        catch (Exception e) { RefuseQuestArt(e.Message); }
        questArtStarted = null;
        if (questArt?.Pictures.Broken is { } what) RefuseQuestArt(what);
        return questArt;
    }

    void RefuseQuestArt(string what)
    {
        GD.PushWarning($"quest journal: the original window opens, the UI packs lack a part of the new one ({what})");
        questArt?.EndReads();
        questArt = null;
        questArtBroken = true;
    }

    /// <summary>The window over the quest journal's controller: the one the player chose, read at each open. It opens anew when the
    /// native one turns out to lack a part.</summary>
    MovieDialog OpenQuestMovie(QuestDialogController c)
    {
        // the controller stays for every open, and a window closed in this very frame lets go of it only with its nodes: the movie
        // must not find that one in the place of its own clip
        c.Native = null;
        if (OpenQuestPhone(c) is { } phone) return phone;
        var art = QuestArt();
        var native = art == null ? null : new QuestWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(new Native.QuestCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseQuestArt(what);
                if (questLog == m && IsInsideTree()) OpenQuestLog();
            }));
        return m;
    }

    /// <summary>Enter while the native journal's search field has the focus ends the typing; it would open the chat else.</summary>
    bool QuestSearchEnterKey(InputEvent e) =>
        e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter } && !UiFocus.IsTyping
        && questLog != null && questLogSide is { IsClosed: false } side && ViewShown(questLog) && side.EnterKey(AnyChatInputActive());

    bool questPhoneBroken;               // the journal for fingers lacked a picture: the desktop's window opens instead

    bool QuestPhoneChosen => !questPhoneBroken && PhoneUi.Chosen(GetWindow());

    /// <summary>The journal laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog OpenQuestPhone(QuestDialogController c)
    {
        if (!QuestPhoneChosen) return null;
        if (PhoneUi.For(assets, GetWindow(), PhoneQuestWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneQuestHost(c, new PhoneQuestWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        if (m.View == null) return m;
        m.View.ShowNative(new Native.PhoneQuestCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"quest journal: the desktop's window opens, the phone's lacks a picture ({what})");
            questPhoneBroken = true;
            if (questLog == m && IsInsideTree()) OpenQuestLog();
        }));
        return m;
    }

    /// <summary>The journal for fingers while it is open.</summary>
    PhoneQuestWindow PhoneQuests =>
        questLog != null && questLogSide is { IsClosed: false } && questLog.View?.Native is Native.PhoneQuestCanvas c ? c.Window : null;

    /// <summary>Lays the open journal for fingers out for the screen as it is now, on the lists and the quest that it shows.</summary>
    void RelayoutPhoneQuests()
    {
        if (PhoneQuests is not { } open) return;
        var quests = open.Quests;
        (questLogSide.OpenTab, questLogSide.OpenSubTab) = (quests.Tab, quests.SubTab);
        int row = quests.SelectedId, shown = (int)quests.Id;
        var search = open.Search;
        DropQuestLog();
        PrepareQuestArt();
        ShowQuestLog();
        // not as the quest to open on: that one chooses its own lists
        if (row != 0) questLogSide.ScrollToQuest(row);
        if (shown != 0 && shown != questLogSide.GetSelectedID()) questLogSide.SelectQuest(shown);      // its chapter is closed
        if (PhoneQuests is { } again) again.Search = search;
    }

    /// <summary>A point of the native quest journal (its own coordinates) on its stage.</summary>
    static (double X, double Y) QuestPoint(MovieDialog log, double x, double y) =>
        log.Host.Entity is Ms2.Avm2.Flash.AsDisplayObject e ? (e.x + x, e.y + y) : (x, y);
}
