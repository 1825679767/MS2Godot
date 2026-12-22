using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The survey window, UISurveyDialog (0x4f1a, movie uisurveydialog) as <see cref="SurveyDialogController"/> over the HUD's
/// <see cref="SurveyState"/>. Only the HomeAction kind 5 packet opens it (sub type 4); every sub type writes its chat lines
/// (<see cref="SurveyState.OnPacket"/>), open or not.
/// </summary>
public partial class HudScene
{
    SurveyState survey;
    SurveyDialogController surveyDialog;
    MovieDialog surveyMovie;
    Action unwatchSurvey;

    bool SurveyOpen => surveyDialog != null && !surveyDialog.IsClosed;
    /// <summary>Whether the window is up (the live run's check).</summary>
    public bool SurveyOpenScripted => SurveyOpen;
    /// <summary>The survey state, for checks.</summary>
    public SurveyState SurveyData => survey;

    void WatchSurvey()
    {
        UnwatchSurvey();
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        survey = new SurveyState
        {
            Common = id => hudModel?.Tables.Common(id),
            Chat = (text, kind) => ChatLog.AddSystemLine(text ?? "", kind),
            ShownName = name => hudModel.ShownName(name),
            OwnCharacterId = () => live.CharacterId,
            IsOpen = () => SurveyOpen,
            Open = OpenSurvey,
            Close = () => surveyDialog?.Close(),
            Send = live.SendSurveyVote,
        };
        System.Action<Ms2.Net.Packets.SurveyMessage> on = m => survey.OnPacket(m);
        live.SurveyReceived += on;
        unwatchSurvey = () =>
        {
            live.SurveyReceived -= on;
            FreeMovie(ref surveyMovie);
            surveyDialog = null;
            survey = null;
        };
    }

    void UnwatchSurvey()
    {
        unwatchSurvey?.Invoke();
        unwatchSurvey = null;
    }

    /// <summary>FUN_141924680: opens the dialog; the movie reads the survey on load.</summary>
    void OpenSurvey()
    {
        if (survey == null || SurveyOpen) return;
        if (surveyMovie != null) { surveyMovie.Host.Unload(); surveyMovie.QueueFree(); surveyMovie = null; }
        var c = new SurveyDialogController(survey);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (surveyMovie == m) surveyMovie = null;
        };
        surveyDialog = c; surveyMovie = m;
        GD.Print($"survey: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>Scripted runs: the window's state, for the log.</summary>
    public string SurveyText() => $"{(SurveyOpen ? "open" : "closed")} load={surveyMovie?.Loaded} id={survey?.Id} answers={survey?.Answers.Count} title={survey?.Title}";
}
