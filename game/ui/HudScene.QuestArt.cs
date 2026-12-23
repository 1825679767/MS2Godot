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

    /// <summary>Lays the pictures out on a worker once the first field is up, not at the key press.</summary>
    void PrepareQuestArt()
    {
        if (!Settings.OriginalInventory && !questArtBroken && assets != null)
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
        if (OpenQuestPhone(c) is { } phone) return phone;
        questPhone = null;
        var art = QuestArt();
        var native = art == null ? null : new QuestWindowHost(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (m.View != null && native != null)
            m.View.ShowNative(questCanvas = new Native.QuestCanvas(native, assets, art, m.View.ResolveImage, what =>
            {
                RefuseQuestArt(what);
                if (questLog == m && IsInsideTree()) OpenQuestLog();
            }));
        return m;
    }

    PhoneQuestHost questPhone;     // of the journal for fingers, while that is the one open
    PhoneSet questSet;                   // what it is made of
    bool questPhoneBroken;               // it lacked a picture: the desktop's window opens instead

    /// <summary>The journal laid out for fingers; null when it is not chosen or the player's UI packs lack a part of it.</summary>
    MovieDialog OpenQuestPhone(QuestDialogController c)
    {
        if (Settings.OriginalInventory || questPhoneBroken || !PhoneUi.Chosen(GetWindow())) return null;
        if (PhoneUi.For(assets, GetWindow(), PhoneQuestWindow.LayoutWidth) is not { } set) return null;
        var host = new PhoneQuestHost(c, new PhoneQuestWindow(set.Kit()));
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        if (m.View == null) return m;
        (questPhone, questSet) = (host, set);
        m.View.ShowNative(new Native.PhoneQuestCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"quest journal: the desktop's window opens, the phone's lacks a picture ({what})");
            questPhoneBroken = true;
            if (questLog == m) OpenQuestLog();
        }));
        return m;
    }

    Native.QuestCanvas questCanvas;      // of the native journal opened last

    /// <summary>A point of the native quest journal (its own coordinates) on its stage.</summary>
    static (double X, double Y) QuestPoint(MovieDialog log, double x, double y) =>
        log.Host.Entity is Ms2.Avm2.Flash.AsDisplayObject e ? (e.x + x, e.y + y) : (x, y);
}
