using Ms2.Avm2;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;

namespace Ms2.Ui.Shop;

/// <summary>
/// The merat preview's music player (uimeratmarketdialog.cpp). InitAvatars (:2671-2682) takes <c>m_charView.m_musicControl</c>'s
/// m_play (m_5b0), m_goStart (m_5c0), m_time (m_5d0), m_slider (m_spSlider) and m_playEff (m_5f0) and hooks m_play's click to
/// OnModelCheck, m_goStart's to OnModelRefresh and the slider's valueChange to OnModelReset. OnLoadComplete's LoadSampleScore
/// (:4978) reads the premium shop sample chord (m_630) and its length (m_62c); SetMusicInfo gives the slider its maximum of a
/// product's length (a UGC score's m_n20, a premium instrument's m_62c). The play button previews the score (a score item) or
/// the instrument category's default octave and the sample (an instrument item) through the instrument manager from the
/// slider's second; vfunc_15 (:964-970) moves the time text and the slider until the end, then winds back (Refresh7710).
/// </summary>
public sealed partial class MeratMarketDialogController
{
    /// <summary>The instrument manager (GetInstrumentManager); null = no preview (StartMusicPreview fails).</summary>
    public Func<InstrumentManager> Instruments = () => null;
    /// <summary>GetTickCountMs2: the client's ms clock.</summary>
    public Func<int> Clock = () => Environment.TickCount;
    /// <summary>CUIService::IsDialogOpen(0x4eec): the play instrument dialog is open.</summary>
    public Func<bool> PlayInstrumentOpen = () => false;

    /// <summary>m_620: a preview plays.</summary>
    public bool MusicPlaying { get; private set; }
    /// <summary>m_62c: the premium shop sample's length in ms (LoadSampleScore); 0 without it.</summary>
    public int SampleLength { get; private set; }
    /// <summary>m_630: the premium shop sample chord (spaces, line breaks and tabs removed); "" without it.</summary>
    public string SampleChord { get; private set; } = "";

    /// <summary>m_624 / m_628: the tick the preview's second 0 fell on and the tick it ends.</summary>
    int musicStart, musicEnd;
    /// <summary>m_spItemData: the item SetPreviewItem holds (the shown product's item, or a package's shown item).</summary>
    ItemData previewItemData;
    object musicPlay, musicGoStart, musicTime, musicSlider, musicPlayEff;
    /// <summary>The (minutes, seconds) m_time last showed: SetModelTime writes the same text again each frame otherwise.</summary>
    int shownMusicSecond = -1;

    /// <summary>InitAvatars' music control part (:2671-2682).</summary>
    void HookMusicControl()
    {
        musicPlay = musicGoStart = musicTime = musicSlider = musicPlayEff = null;
        if (Host?.Entity == null || Host.Child("m_charView") is not { } view || Rt.IsNullish(view)) return;
        var music = Host.Get(view, "m_musicControl");
        if (Rt.IsNullish(music)) return;
        musicPlay = Child(music, "m_play");
        musicGoStart = Child(music, "m_goStart");
        musicTime = Child(music, "m_time");
        musicSlider = Child(music, "m_slider");
        musicPlayEff = Child(music, "m_playEff");
        if (musicPlay != null)
            Host.Invoke(musicPlay, "addEventListener", "buttonClick",
                (Func<object[], object>)(_ => { Host.RT.Guard("merat music play", OnModelCheck); return null; }), false, 0, false);
        if (musicGoStart != null)
            Host.Invoke(musicGoStart, "addEventListener", "buttonClick",
                (Func<object[], object>)(_ => { Host.RT.Guard("merat music start", OnModelRefresh); return null; }), false, 0, false);
        if (musicSlider != null)
            Host.Invoke(musicSlider, "addEventListener", "valueChange",
                (Func<object[], object>)(_ => { Host.RT.Guard("merat music slider", OnModelReset); return null; }), false, 0, false);

        object Child(object parent, string name) => Host.Get(parent, name) is { } o && !Rt.IsNullish(o) ? o : null;
    }

    /// <summary>LoadSampleScore (@0x1413077f0, :4978): with feature 0xac, the chord of CommonResource
    /// MUSIC_SCORE_PREMIUM_SHOP_SAMPLE's <c>&lt;ms2&gt;&lt;harmony chord&gt;</c> and its length (ParseLine from now, first line).</summary>
    void LoadSampleScore()
    {
        if (!Feature(0xac)) return;
        SampleChord = Model?.Tables.PremiumShopSampleChord ?? "";
        SampleLength = SampleChord.Length == 0 ? 0 : (int)MmlScore.EndOfLine(SampleChord, 0, 0, 0, true);
    }

    /// <summary>SetMusicInfo's slider part (:5340-5344, :5366-5370): the maximum is the length in seconds, at least 1.</summary>
    void SetMusicSliderMaximum(int seconds)
    {
        if (musicSlider != null) Host.Set(musicSlider, "maximum", (double)Math.Max(1, seconds));
    }

    /// <summary>OnModelCheck (@0x141306ed0): a selected play button starts the preview (then ApplyPreviewChanges' music part,
    /// ApplyMusicPose), else stops it. ApplyPreviewChanges' instrument branch re-applies the preview model, which ShowPreviewSlot has
    /// already applied here.</summary>
    void OnModelCheck()
    {
        if (Host?.Entity == null || musicPlay == null) return;
        if (Rt.ToBoolean(Host.Get(musicPlay, "selected")))
        {
            MusicPlaying = StartMusicPreview();
            if (MusicPlaying) ApplyMusicPose();
            else StopMusicPreview(false);
        }
        else StopMusicPreview(false);
    }

    /// <summary>OnModelRefresh (@0x141306fa0): the go-to-start button.</summary>
    void OnModelRefresh()
    {
        if (Host?.Entity == null) return;
        RefreshMusic(false);
    }

    /// <summary>OnModelReset (@0x141306ff0): moving the slider stops the preview and shows the slider's second.</summary>
    void OnModelReset()
    {
        if (Host?.Entity == null || musicSlider == null) return;
        StopMusicPreview(false);
        shownMusicSecond = -1;   // the dragged slider may sit inside the shown second: SetModelTime re-aligns it (:6823-6828)
        SetModelTime((int)(float)(Rt.ToNumber(Host.Get(musicSlider, "value")) * 1000f));
    }

    /// <summary>SetMusicPlayTime (@0x141307080).</summary>
    void SetMusicPlayTime(int start, int length)
    {
        musicStart = Clock() - start;
        musicEnd = musicStart + length;
    }

    /// <summary>
    /// StartMusicPreview (@0x1413070d0): needs a score or instrument item; refused with a notice while the play instrument
    /// dialog is open (s_play_instrument_cant_while_play_instrument) or another instrument manager flag than the shop's is set
    /// (s_play_instrument_cant_while_pre_listening). From the slider's second, a score item previews its score (the product's
    /// music: CreateProductItem's score m_str30 and category m_n1c), an instrument the default octave of its category and the
    /// sample chord. The play effect shows and plays for a score, stops for an instrument.
    /// </summary>
    bool StartMusicPreview()
    {
        var d = previewItemData;
        if (d == null || !d.IsScoreItem && d.Type != 0x17) return false;
        if (PlayInstrumentOpen())
        {
            Notice(CommonKey("s_play_instrument_cant_while_play_instrument"));
            return false;
        }
        var mgr = Instruments();
        if (mgr == null) return false;
        if (mgr.HasOtherFlags(2))
        {
            Notice(CommonKey("s_play_instrument_cant_while_pre_listening"));
            return false;
        }
        int start = musicSlider == null ? 0 : (int)(float)(Rt.ToNumber(Host.Get(musicSlider, "value")) * 1000f);
        bool playing, score;
        int length;
        if (d.IsScoreItem)
        {
            if (SelectedProduct?.Ugc?.Music is not { } m) return false;
            playing = mgr.PreviewScore(m.Mml ?? "", m.Instrument, start, out length);
            score = true;
        }
        else
        {
            if (Model?.Tables.Instruments.CategoryOfInstrument(d.InstrumentId) is not { } cat) return false;
            playing = mgr.PreviewScore(cat.DefaultOctave + SampleChord, cat.Id, start, out length);
            score = false;
        }
        if (!playing) return false;
        SetMusicPlayTime(start, length);
        if (musicPlayEff != null)
        {
            Host.SetVisible(musicPlayEff, score);
            if (score) Host.Invoke(musicPlayEff, "gotoAndPlay", 1);
            else Host.Invoke(musicPlayEff, "stop");
        }
        return true;
    }

    /// <summary>StopMusicPreview (@0x141307600): stops a playing preview, unselects the play button, hides and stops the play
    /// effect; ApplyPreviewChanges when asked or on a kind 5 preview.</summary>
    void StopMusicPreview(bool apply)
    {
        if (MusicPlaying) Instruments()?.StopPreview();
        MusicPlaying = false;
        if (musicPlay != null) Host.Set(musicPlay, "selected", Rt.Box(false));
        if (musicPlayEff != null)
        {
            Host.SetVisible(musicPlayEff, false);
            Host.Invoke(musicPlayEff, "stop");
        }
        if (apply || PreviewKind == 5) ApplyMusicPose();
    }

    /// <summary>Refresh7710 (@0x141307710): back to second 0 ("00:00") and StopMusicPreview.</summary>
    void RefreshMusic(bool apply)
    {
        musicStart = musicEnd = 0;
        if (musicSlider != null) Host.Set(musicSlider, "position", 0.0);
        if (musicTime != null) Host.Set(musicTime, "text", "00:00");
        shownMusicSecond = 0;
        StopMusicPreview(apply);
    }

    /// <summary>SetModelTime (@0x141310e50): m_time "mm:ss" of <paramref name="ms"/> (FUN_141b706a0) and the slider at its
    /// second when it is elsewhere. A second already shown is not written again: only the tick calls it then, and the tick is the
    /// one moving the slider; a drag (OnModelReset) forgets the shown second first.</summary>
    void SetModelTime(int ms)
    {
        if (musicTime == null) return;
        uint t = unchecked((uint)ms);
        int minutes = (int)(t / 1000 / 60), seconds = (int)(t / 1000 % 60);
        int total = minutes * 60 + seconds;
        if (total == shownMusicSecond) return;
        shownMusicSecond = total;
        Host.Set(musicTime, "text", minutes.ToString("00") + ":" + seconds.ToString("00"));
        if (musicSlider != null && Rt.ToNumber(Host.Get(musicSlider, "position")) != total)
            Host.Set(musicSlider, "position", (double)total);
    }

    /// <summary>vfunc_15's music part (:964-970): a playing preview moves the time until its end, then winds back.</summary>
    void TickMusic()
    {
        if (!MusicPlaying) return;
        uint now = unchecked((uint)Clock());
        if (now < unchecked((uint)musicEnd)) SetModelTime(unchecked((int)(now - (uint)musicStart)));
        else RefreshMusic(false);
    }

    /// <summary>ApplyPreviewChanges' music part (@0x141310a60, :6752-6760): a score item's player avatar takes pose 3
    /// (Emotion_MusicStart_A) while the preview plays, else 0.</summary>
    void ApplyMusicPose()
    {
        if (Host?.Entity == null || ModelIndex is not (0 or 1) || previewItemData is not { IsScoreItem: true }) return;
        int pose = MusicPlaying ? 3 : 0;
        AvatarPose = pose;
        AvatarPoseChanged?.Invoke(pose);
    }

    /// <summary>SetPreviewItem's flag (:2725-2728): the instrument manager holds flag 2 while an instrument (feature 0xac) or a
    /// score item is previewed.</summary>
    void SetPreviewItemFlag(ItemData d)
    {
        previewItemData = d;
        if (Instruments() is not { } mgr) return;
        if (d != null && (Feature(0xac) && d.Type == 0x17 || d.IsScoreItem)) mgr.AddFlags(2);
        else mgr.RemoveFlags(2);
    }

    /// <summary>The close's music part (:1208-1210, :1222): wound back, the sample cleared, flag 2 dropped.</summary>
    void CloseMusic()
    {
        RefreshMusic(false);
        SampleLength = 0;
        SampleChord = "";
        previewItemData = null;
        Instruments()?.RemoveFlags(2);
        musicPlay = musicGoStart = musicTime = musicSlider = musicPlayEff = null;
        shownMusicSecond = -1;
    }
}
