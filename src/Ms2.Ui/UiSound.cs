namespace Ms2.Ui;

/// <summary>
/// The UI's system sounds: CEffectService::PlaySystemSound @0x1411a5a60 (effectservice.cpp:1395) as every UI path reaches it.
/// <list type="bullet">
/// <item>The movies' MS2DataModel.playSound static, which NotifySwfEntity::playSound @0x142303260 (notifyswfentity.cpp:60)
/// hands to GFxManager::InvokeSoundCallback @0x1422b0610 (gfxmanager.cpp:880), the callback CEffectService sets to
/// PlaySystemSound (SetSoundCallback, effectservice.cpp:2260). Every CLIK Button (and so every check box, radio button, tab,
/// drop-down row and list row) calls it from setState through its sound map (button_click, button_over).</item>
/// <item>An entity's "playSystemSound" user data (GameEntity.playSystemSound), UIObject vfunc_45 / vfunc_50
/// (uiobject.cpp:115, :257).</item>
/// <item>UIDialog's open and close sounds (vfunc_65, uidialog.cpp:587; FUN_141924190, :382).</item>
/// <item>The controllers' own PlaySystemSound calls (the message box's, the system notices').</item>
/// </list>
/// The game sets <see cref="Player"/> to its system sound player once; without one nothing plays (tests and tools).
/// </summary>
public static class UiSound
{
    /// <summary>The game's PlaySystemSound (name, arg): true when a sound plays. Null: nothing plays.</summary>
    public static Func<string, string, bool> Player;

    /// <summary>Every request (name, arg) in order before it plays, for tests and the live check's log. Null: none kept.</summary>
    public static Action<string, string> Requested;

    /// <summary>What every CLIK Button asks for when it is pressed (its button_over row names no sound).</summary>
    public const string ButtonClick = "button_click";

    /// <summary>
    /// The system sound keys the HUD's own frame plays: any dialog's open and close (<see cref="UiController.OpenSound"/>,
    /// uidialog.cpp:75), every CLIK Button's click (button_click; skillslot.cpp:276; its button_over row names no sound), the message box's
    /// (<see cref="Hud.MessageBoxData.SoundName"/>; uimessageboxdata.cpp:53-54), the quest updates' (<see cref="Hud.QuestSounds"/>),
    /// the talk dialog's next key (<see cref="Hud.TalkCinematicController.NextKeySound"/>), a whisper's (<see cref="Hud.MessengerBrowser.WhisperSound"/>),
    /// a new mail's (<see cref="MailBook.ReceiveSound"/>), the found taxi's (<see cref="TaxiFoundOpen.Sound"/>) and the low health voice
    /// (<see cref="Hud.LowHpVoice.DangerSound"/>), whose first play falls into a fight. The game decodes their
    /// waves ahead at each field open so their first play does not decode in its frame; the rest of the table
    /// (about 260-290 short rows, 22-31 MB of PCM) stays decoded at its first play.
    /// </summary>
    public static readonly string[] HudKeys =
    {
        UiController.OpenSound, UiController.CloseSound, ButtonClick,
        Hud.MessageBoxData.SoundName(3), Hud.MessageBoxData.SoundName(2),
        Hud.QuestSounds.Accept, Hud.QuestSounds.Progressed, Hud.QuestSounds.Completed, Hud.QuestSounds.Reward,
        Hud.TalkCinematicController.NextKeySound, Hud.MessengerBrowser.WhisperSound,
        MailBook.ReceiveSound, TaxiFoundOpen.Sound, Hud.LowHpVoice.DangerSound,
    };

    /// <summary>The id of the dialog whose open or close sound is being requested (null for every other request), for the
    /// live check's log.</summary>
    public static string Dialog { get; private set; }

    /// <summary>A dialog's open or close sound (UIDialog's PlaySystemSound of m_c8 / m_d0), with the dialog named for the log.</summary>
    internal static void PlayDialog(string name, string dialog)
    {
        Dialog = dialog;
        try { Play(name); }
        finally { Dialog = null; }
    }

    /// <summary>
    /// PlaySystemSound(name, arg). An empty name sends nothing, as NotifySwfEntity::playSound skips it
    /// (notifyswfentity.cpp:67); the row lookup, the gender and job sound, the cool time and the category are the player's.
    /// </summary>
    public static bool Play(string name, string arg = "")
    {
        if (string.IsNullOrEmpty(name)) return false;
        arg ??= "";
        Requested?.Invoke(name, arg);
        return Player?.Invoke(name, arg) ?? false;
    }

    /// <summary>PlaySystemSound(name, ""), as the controllers' sound hooks take it (one delegate, made once).</summary>
    public static readonly Action<string> PlayName = name => Play(name);
}
