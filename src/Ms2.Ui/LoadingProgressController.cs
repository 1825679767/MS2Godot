namespace Ms2.Ui;

/// <summary>
/// UILoadingProgress (ms2/client/ms2/uiloadingprogress.cpp): the loading screen's C++ side. UILoadingProgressLobby, the
/// lobby's loading screen, is the same movie (vfunc_7 "LoadingProgress", uiloadingprogress.cpp:356-366) with showFrame
/// always false (vfunc_52). It is a UISwfEntity, not a UIDialog: OnLoadComplete only makes its background texture.
/// </summary>
public sealed class LoadingProgressController : UiController
{
    public override string Movie => "uiloadingprogress";
    protected override string EntityMethod => "startProgress";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.ClearScreen;   // m_2c = 0x29 (uiloadingprogress.cpp:63)
    public override int MovieGroup => PostDisplayGroup;          // m_28 = 3 (uiloadingprogress.cpp:64)
    public override bool FullViewportOverlay => true;

    /// <summary>Client constant key and compiled-in default (clientconstants.h:455 +0x6e28, unit_1402ab440_constantsblocks.cpp:1050).</summary>
    public const string KeyboardGuideShowLevelKey = "KeyboardGuideShowLevel";
    public const uint DefaultKeyboardGuideShowLevel = 90000060u;

    /// <summary>
    /// UILoadingProgress::StartProgress (@0x1419dfa60, uiloadingprogress.cpp:89-95):
    /// showGuide is 0 when GetLocalPlayer() is null (first entry from character select), otherwise
    /// (uint)playerLevel &lt; ClientConstants.KeyboardGuideShowLevel (+0x6e28).
    /// <paramref name="touchPlays"/>: the player plays with the touch controls, which the client does not have. The guide's pictures are the
    /// keyboard's, the mouse's and the pads' only (GetInputDeviceName), so it does not show then.
    /// </summary>
    public static bool ShouldShowGuide(bool hasLocalPlayer, int playerLevel, Ms2.Formats.World.ClientConstants constants, bool touchPlays = false)
    {
        if (touchPlays || !hasLocalPlayer || playerLevel < 0) return false;
        uint limit = constants?.UInt(KeyboardGuideShowLevelKey, DefaultKeyboardGuideShowLevel) ?? DefaultKeyboardGuideShowLevel;
        return (uint)playerLevel < limit;
    }

    /// <summary>Scaled progress total across static field build (0..70%) and contents build (70..99%) to completion (100%).</summary>
    public const int ProgressScaleTotal = 1000;
    public const int StaticProgressWeight = 700;
    public const int ContentsProgressWeight = 290;

    /// <summary>Maps static entity placement progress (0..total) into 0..700 of <see cref="ProgressScaleTotal"/>.</summary>
    public static int StaticProgress(int count, int total)
    {
        if (total <= 0 || count <= 0) return 0;
        if (count >= total) return StaticProgressWeight;
        return (int)((long)count * StaticProgressWeight / total);
    }

    /// <summary>Maps time-sliced field contents setup (props, actors, NPCs, presence) into 700..990 of <see cref="ProgressScaleTotal"/>.</summary>
    public static int ContentsProgress(int count, int total)
    {
        if (total <= 0) return StaticProgressWeight + ContentsProgressWeight;
        if (count <= 0) return StaticProgressWeight;
        if (count >= total) return StaticProgressWeight + ContentsProgressWeight;
        return StaticProgressWeight + (int)((long)count * ContentsProgressWeight / total);
    }

    /// <summary>Maximum time step (seconds) applied per rendered frame during the loading screen's 500 ms reveal fade-out,
    /// preventing a heavy final load/settle frame delta from snapping the cover halfway transparent on frame 1.</summary>
    public const double MaxRevealStepSeconds = 1.0 / 30.0;

    /// <summary>Clamps a frame delta to <paramref name="maxDeltaSeconds"/> when positive (defaults to <see cref="MaxRevealStepSeconds"/>).</summary>
    public static double ClampRevealDelta(double deltaSeconds, double maxDeltaSeconds = MaxRevealStepSeconds) =>
        deltaSeconds <= 0 ? 0 : (maxDeltaSeconds > 0 && deltaSeconds > maxDeltaSeconds) ? maxDeltaSeconds : deltaSeconds;

    /// <summary>vfunc_28 "OnFadeInComplete" (uiloadingprogress.cpp:201-209): the scene service goes on (GFxSceneService::FUN_1422ba110).</summary>
    public event Action FadeInComplete;

    /// <summary>The members StartProgress puts on the object it sends (uiloadingprogress.cpp:97-109).</summary>
    public sealed class StartInfo
    {
        /// <summary>GetLoadingImagePath: the target map's loading picture, "" for none (the movie then asks for the screenshot).</summary>
        public string FilePath = "";
        /// <summary>GetMaskImagePath: the m_strBgMask of the field being left (GetMapId, the last StopProgress's map).</summary>
        public string MaskPath = "";
        /// <summary>CLoadingDescriptionTable::GetRandomTip.</summary>
        public string Tip = "";
        /// <summary>GetFadeOutFlag(WorldService) (WorldService+0x2a8); the movie does nothing when it is 0.</summary>
        public int UseFadeOut = 1;
        /// <summary>The local player's level is below the guide limit constant.</summary>
        public int ShowGuide;
        /// <summary>GetInputDeviceName.</summary>
        public string ShowGuideType = "keyboard";
        /// <summary>FUN_1419e0630: a map id was given to StartProgress (a channel move).</summary>
        public int ShowMove;
        /// <summary>vfunc_52: false on scenes 0x6200009 / 0x6200085 and always for the lobby's screen.</summary>
        public bool ShowFrame = true;
    }

    /// <summary>The last object a StartProgress sent (scene checks).</summary>
    public static StartInfo LastStarted { get; private set; }

    /// <summary>StartProgress (uiloadingprogress.cpp:85-111): startProgress(obj).</summary>
    public void StartProgress(StartInfo s)
    {
        LastStarted = s;
        Host.Invoke("startProgress", Host.Obj(
            ("filePath", s.FilePath ?? ""), ("maskPath", s.MaskPath ?? ""), ("tip", s.Tip ?? ""), ("useFadeOut", s.UseFadeOut),
            ("showGuide", s.ShowGuide), ("showGuideType", s.ShowGuideType ?? ""), ("showMove", s.ShowMove), ("showFrame", s.ShowFrame)));
    }

    /// <summary>
    /// StopProgress (uiloadingprogress.cpp:115-122): SetModifier1(0), the key handler's loading lock that StartProgress set,
    /// then stopProgress(GetFadeOutFlag). The field takes input from here, as the fade starts, not when it has ended
    /// (<see cref="FieldMoveCover"/>); the 500 ms fade only shows the field.
    /// </summary>
    public void StopProgress(int useFadeOut)
    {
        FieldMoveCover.Lower();
        Host.Invoke("stopProgress", useFadeOut);
    }

    /// <summary>SetProgress (uiloadingprogress.cpp:140-146): progress(message, count, total).</summary>
    public void SetProgress(string message, int count, int total) => Host.Invoke(Host.Entity, "progress", message ?? "", count, total);

    /// <summary>SetMoveChannelMessage (uiloadingprogress.cpp:149-155).</summary>
    public void SetMoveChannelMessage(string message) => Host.Invoke(Host.Entity, "setMoveChannelMessage", message ?? "");

    /// <summary>vfunc_2(map, message) (uiloadingprogress.cpp:170-176): loadFail(message).</summary>
    public void LoadFail(string message) => Host.Invoke(Host.Entity, "loadFail", message ?? "");

    public override bool OnCallback(string name, object[] args)
    {
        if (!string.Equals(name, "OnFadeInComplete", StringComparison.OrdinalIgnoreCase)) return false;
        FadeInComplete?.Invoke();
        return true;
    }
}
