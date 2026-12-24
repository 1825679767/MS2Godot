using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>The quest tracker's native drawing (<see cref="Native.QuestGuideCanvas"/>) in place of its whole movie, and when the
/// movie is shown instead: with the option "Original windows", or when the player's UI packs lack a part.</summary>
public partial class HudScene
{
    Native.NativeWindowArt questGuideArt;
    Task<Native.NativeWindowArt> questGuideArtStarted;
    bool questGuideArtBroken;
    Ms2.Ui.UiModel questGuideModel;

    /// <summary>The tracker's pictures are flattened on a worker, beside the other parts': it is made with the HUD and shows the
    /// character's quests in the first frame.</summary>
    void PrepareQuestGuideArt()
    {
        if (!Settings.OriginalInventory && !questGuideArtBroken && questGuideArt == null && assets != null)
            questGuideArtStarted ??= Native.NativeWindowArt.StartPart(assets, Native.QuestGuideCanvas.Movie, Native.QuestGuideCanvas.Ask);
    }

    /// <summary>The tracker's pictures, null when the movie is shown.</summary>
    Native.NativeWindowArt QuestGuideArt()
    {
        if (Settings.OriginalInventory || questGuideArtBroken) return null;
        try { questGuideArt ??= Native.NativeWindowArt.Finish(questGuideArtStarted, assets, Native.QuestGuideCanvas.Movie, Native.QuestGuideCanvas.Ask); }
        catch (Exception e) { RefuseQuestGuideArt(e.Message); }
        questGuideArtStarted = null;
        if (questGuideArt?.Pictures.Broken is { } what) RefuseQuestGuideArt(what);
        return questGuideArt;
    }

    void RefuseQuestGuideArt(string what)
    {
        GD.PushWarning($"quest tracker: the original tracker is shown, the UI packs lack a part of the new ones ({what})");
        questGuideArt?.EndReads();
        questGuideArt = null;
        questGuideArtBroken = true;
    }

    /// <summary>The dialog of the tracker's window: without a movie, or the movie.</summary>
    MovieDialog NewQuestGuideWindow(QuestGuideController c)
    {
        var window = ScreenMode.PixelSize(GetWindow());
        if (QuestGuideArt() == null) return new MovieDialog(assets, c, questGuideModel, window);
        var dialog = new MovieDialog(assets, c, questGuideModel, window, native: NativeQuestGuide.NewHost(c));
        var view = dialog.View;
        view.AddNative(c.Part.Root, () => new Native.QuestGuideCanvas(c.Part, assets, questGuideArt, view.ResolveImage, what =>
        {
            RefuseQuestGuideArt(what);
            if (IsInsideTree()) ShowQuestGuide();
        }));
        return dialog;
    }

    /// <summary>Gives the open tracker to the canvas or back to the movie, by the option.</summary>
    void ShowQuestGuide()
    {
        if (!IsInstanceValid(questGuide) || questGuideSide.IsClosed) return;
        if (QuestGuideArt() != null == (questGuideSide.PartHost != null)) return;
        questGuideSide.SavePageIndex(persist: false);
        questGuide = questGuide.ReplacedBy(() => NewQuestGuideWindow(questGuideSide));
    }
}
