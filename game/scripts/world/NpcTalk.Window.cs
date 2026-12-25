using System;
using System.Linq;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.World;

// The talk window the player chose: the native one (TalkWindow, drawn by TalkCanvas; on a phone TalkPhoneWindow, drawn by
// TalkPhoneCanvas) or the original's movie.
public sealed partial class NpcTalk
{
    // kept over the fields' talks, with the assets they were made from
    static UiAssets artAssets;
    static NativeWindowArt talkArt;
    static System.Threading.Tasks.Task<NativeWindowArt> talkArtStarted;
    static bool talkArtBroken;        // the player's UI packs lack a part of the native window

    /// <summary>Lays the native window's pictures out on a worker, not at the first talk. Asked for once a field is up; does nothing
    /// when that is done or the player chose the original windows.</summary>
    public static void PrepareArt(UiAssets assets)
    {
        if (Settings.OriginalInventory || assets == null) return;
        if (!ReferenceEquals(artAssets, assets)) (artAssets, talkArt, talkArtStarted, talkArtBroken) = (assets, null, null, false);
        if (talkArt == null && talkArtStarted == null && !talkArtBroken) talkArtStarted = NativeWindowArt.Start(assets, TalkCanvas.Movie, TalkCanvas.Ask);
    }

    /// <summary>The window's art; null when the movie's window is to open, because the player chose it, because the screen reader is
    /// on (it reads the fields and buttons of a movie) or because their UI packs (own or damaged ones) lack something the native
    /// window draws.</summary>
    NativeWindowArt TalkArt()
    {
        if (Settings.OriginalInventory || Settings.ScreenReader) return null;
        if (artAssets == null || artAssets.Packs != packs) PrepareArt(ui);
        if (talkArtBroken) return null;
        try { talkArt ??= NativeWindowArt.Finish(talkArtStarted, artAssets, TalkCanvas.Movie, TalkCanvas.Ask); }
        catch (Exception e) { RefuseTalkArt(e.Message); }
        talkArtStarted = null;
        if (talkArt?.Pictures.Broken is { } what) RefuseTalkArt(what);
        return talkArt;
    }

    static void RefuseTalkArt(string what)
    {
        GD.PushWarning($"npc talk: the original window opens, the UI packs lack a part of the new one ({what})");
        talkArt?.EndReads();
        talkArt = null;
        talkArtBroken = true;
    }

    /// <summary>The window over the talk's controller, the kind read at each talk.</summary>
    MovieDialog TalkDialog(UiModel model, Vector2 size)
    {
        if (TalkArt() is not { } art) return new MovieDialog(ui, side, model, size);
        if (PhoneUi.Chosen(GetWindow()) && PhoneUi.For(artAssets, GetWindow(), TalkPhoneWindow.ReferenceWidth) is { } phone)
        {
            var host = new TalkPhoneHost(side, new TalkPhoneWindow(phone.Kit()));
            var p = new MovieDialog(artAssets, side, model, size, native: host);
            p.View?.ShowNative(new TalkPhoneCanvas(host, artAssets, phone.Art, art, phone.Ink, p.View.ResolveImage, what => { RefuseTalkArt(what); OpenAgain(p); }));
            return p;
        }
        var native = new TalkWindowHost(side);
        var m = new MovieDialog(artAssets, side, model, size, native: native);
        m.View?.ShowNative(new TalkCanvas(native, artAssets, art, m.View.ResolveImage, what => { RefuseTalkArt(what); OpenAgain(m); }));
        return m;
    }

    MovieDialog openAgain;      // waits for the server's answer

    /// <summary>The native window turned out to lack a part when it was drawn, or the phone's is for another screen: the talk goes on, at its page, in a new one. A request
    /// that is out is waited for: the new window would not know of it, and its page would be answered twice.</summary>
    void OpenAgain(MovieDialog asked)
    {
        openAgain = null;
        if (asked != window || side is not { Talking: true }) return;
        if (side.Waiting) { openAgain = asked; return; }
        side.GiveRewardBack();
        var (npc, set, quests) = (talking, side.ButtonSet, side.QuestIds.ToList());
        var kept = (script, page, packetNpc, specialNpc, withoutNpc);
        keepTalkingAfterTeardown = true;
        Teardown();
        (script, page, packetNpc, specialNpc, withoutNpc) = kept;
        sameTalk = true;
        try { OpenWindow(npc, set, quests); }
        finally { sameTalk = false; }
    }

    bool sameTalk;              // the window opens for a talk that goes on: the npc greets nobody again
    double phoneScreenWait;
    const double PhoneScreenSeconds = 0.5;

    /// <summary>The phone's window is laid out for one screen: with another size or other safe edges it opens anew, at its page.</summary>
    void WatchPhoneScreen(double delta)
    {
        if (window == null || (phoneScreenWait -= delta) > 0) return;
        phoneScreenWait = PhoneScreenSeconds;
        if (side?.Native is TalkPhoneWindow open && PhoneUi.ScreenOf(GetWindow()).Layout != open.M.Screen.Layout) OpenAgain(window);
    }
}
