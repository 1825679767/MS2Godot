using System.Text.RegularExpressions;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The cut scene movie pane over a usm (needs the game data): UICutSceneMovie::Play (@0x14190fef0, uicutscenemovie.cpp:377-389)
/// plays a usm in the pane's own movie (PlayUsm :392-404), and OnLoadComplete (:118-139) shows the skip window (m_exit) unless the
/// path is the intro story. The key prompts and the system text layers are hidden at the same time (FUN_141adb7b0 :1789-1794), the pane's
/// layer (0x21) is not among them.</summary>
[NonParallelizable]
[DataFixture]
public class CutSceneMovieUsmPaneTests
{
    static readonly Regex UsmMovie = new(@"<action\s+name=""PlaySceneMovie""[^>]*?fileName=[""'](?<f>[^""']*\.usm)[""']", RegexOptions.IgnoreCase);

    /// <summary>A member of the pane's movie (m_exit, m_bg: set in its script, not named in the display list).</summary>
    static AsDisplayObject Child(CutSceneMovieController c, string name) => c.Host.Child(name) as AsDisplayObject;

    [Test]
    [GameData]
    public void AUsmShowsTheSkipWindowOverTheVideoAndNoBlackBackdrop()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/Common_Opening.usm", 5));
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        Assert.That(Child(c, "m_exit")?.IsVisible, Is.True, "ShowSkipButton (:540-557) at OnLoadComplete");
        Assert.That(Child(c, "m_bg")?.IsVisible, Is.False, "the picture is the HUD's video: a black backdrop would cover it");
        Assert.That(state.AskExitOnEsc(), Is.True, "Esc asks the skip box while the window shows (vfunc_13 :246-254)");
        Assert.That(sent, Is.Empty, "nothing is sent before the answer");
    }

    [Test]
    [GameData]
    public void TheIntroStoryHasNoSkipWindowAtLoad()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("Common/MS2IntroStory.usm", 5));
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(Child(c, "m_exit")?.IsVisible ?? false, Is.False, "OnLoadComplete skips ShowSkipButton for m_bIntroStory (:118-139)");
        Assert.That(state.AskExitOnEsc(), Is.False);
    }

    /// <summary>vfunc_15 (@0x14190f600, uicutscenemovie.cpp:256-267): the intro story's button shows once the video has run for
    /// TutorialIntroSkipTime of the constants table; from then on Esc asks the skip box, whose yes stops the movie with nothing sent
    /// (it is a field enter's movie, without a cut scene id).</summary>
    [Test]
    [GameData]
    public void TheIntroStorysSkipWindowComesWithTheVideosTime()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        float at = FeatureElements.Constants(packs).Float(CutSceneMovie.IntroSkipTimeKey, CutSceneMovie.DefaultIntroSkipTime);
        TestContext.Out.WriteLine($"{CutSceneMovie.IntroSkipTimeKey} = {at}");
        Assert.That(at, Is.GreaterThan(0f).And.LessThan(CutSceneMovie.DefaultIntroSkipTime), "the table shortens the compiled time");
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.PlayDefaultScene("Common/MS2IntroStory.usm"));
        c.IntroSkipTime = at;
        c.Play(state.Path);
        void Run(double time) { for (int i = 0; i < 5; i++) { c.VideoTime(time); p.Tick(); } }
        Run(0);
        Run(at - 0.05);
        Assert.That(Child(c, "m_exit")?.IsVisible ?? false, Is.False, "before its time");
        Assert.That(state.ExitShown, Is.False);
        Assert.That(state.AskExitOnEsc(), Is.False);
        Run(at);
        Assert.That(Child(c, "m_exit")?.IsVisible, Is.True, "at its time");
        Assert.That(state.ExitShown, Is.True);
        Assert.That(state.AskExitOnEsc(), Is.True, "Esc asks once the button shows");
        state.Exit();
        Assert.That(state.IsPlaying, Is.False, "no cut scene id: the skip stops the movie at once");
        Assert.That(sent, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void AStoppedIntroStoryShowsNoSkipWindow()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, _) = CutSceneMovieSwfTests.Pane(src, packs, s => s.PlayDefaultScene("Common/MS2IntroStory.usm"));
        c.Play(state.Path);
        state.Stop();
        c.Stop();
        c.VideoTime(60);
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(Child(c, "m_exit")?.IsVisible ?? false, Is.False);
        Assert.That(state.ExitShown, Is.False);
    }

    [Test]
    [GameData]
    public void TheSkipWindowShowsWhileTheGuideAndTheSystemTextLayersAreHidden()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var layers = new MovieLayers();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => { s.Layers = layers; s.Start("common/Common_Opening.usm", 5); });
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(layers.IsVisible(CommonDepth.GuideEvent), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.SystemText), Is.False);
        Assert.That(layers.IsVisible(CommonDepth.Cutscene), Is.True, "the pane's own layer is not hidden");
        Assert.That(Child(c, "m_exit")?.IsVisible, Is.True);
    }

    /// <summary>The usm player's subtitle goes to the pane's VideoPlayer the way the client's NetStream does (SendSubtitle @0x140025990 runs the
    /// client object's onSubtitle with the cue's text): the VideoPlayer puts the movie string table's caption into its m_subtitle field, and an
    /// empty text (a cue's end) clears it. The GMS2 opening movie's cues are keys of the usm subtitle table (the data set's english captions).</summary>
    [Test]
    [GameData]
    public void ASubtitleCueFillsThePanesSubtitleField()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/Common_Opening.usm", 5));
        var table = Ms2.Formats.World.GameStrings.FlashTable(packs, "en", LobbyFeatures.LocaleOf(packs));
        p.Translate = k => table.TryGetValue(k, out var t) ? t : null;
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        var player = c.Host.Child("m_videoPlayer");
        var field = c.Host.Get(player, "m_subtitle") as AsTextField;
        Assert.That(field, Is.Not.Null, "the pane gives its VideoPlayer the subtitle text field");
        Assert.That(c.Subtitle("Common_Opening_caption1"), Is.True);
        string shown = field.text;
        TestContext.Out.WriteLine("caption 1: " + shown);
        Assert.That(shown, Is.Not.Empty);
        Assert.That(table.TryGetValue("Common_Opening_caption1", out var caption1), Is.True, "the usm subtitle keys are in the string table");
        Assert.That(shown, Does.Contain(caption1.Trim()), "the key is turned into the caption by the string table");
        Assert.That(c.Subtitle("Common_Opening_caption2"), Is.True);
        Assert.That(field.text, Is.Not.EqualTo(shown), "the next cue replaces the text");
        Assert.That(c.Subtitle(""), Is.True);
        Assert.That(field.text, Is.Empty, "a cue's end clears the text");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The subtitle spans the stage: UICutSceneMovie::OnLoadInit (@0x14190f400, uicutscenemovie.cpp:232-238) hands setStageSize the
    /// stage's size (FUN_1422c1500 / FUN_1422c1530 are GetStageWidth / GetStageHeight of the movie's stage, asdisplayobject.cpp:566-578),
    /// and the movie's setStageSize makes its subtitle clip's field that wide, at 0.8 of the stage's height. The video player's own
    /// size (its authored box) made the field a narrow column at the left, the caption broken over two lines.</summary>
    [Test]
    [GameData]
    public void TheSubtitleFieldSpansTheStage()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/KiliansTruth.usm", 5));
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        var field = c.Host.Get(c.Host.Child("m_videoPlayer"), "m_subtitle") as AsTextField;
        Assert.That(field, Is.Not.Null);
        var clip = c.Host.Get(c.Host.Entity, "m_subtitle");
        TestContext.Out.WriteLine($"stage {p.StageW}x{p.StageH}: field width {Rt.ToNumber(c.Host.Get(field, "width"))}, clip at {Rt.ToNumber(c.Host.Get(clip, "x"))},{Rt.ToNumber(c.Host.Get(clip, "y"))}");
        Assert.That(Rt.ToNumber(c.Host.Get(field, "width")), Is.EqualTo(p.StageW).Within(1), "the field is as wide as the stage");
        Assert.That(Rt.ToNumber(c.Host.Get(clip, "x")), Is.EqualTo(0).Within(0.5));
        Assert.That(Rt.ToNumber(c.Host.Get(clip, "y")), Is.EqualTo(p.StageH * 0.8).Within(1));
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>A cue whose key the loaded string tables lack shows nothing, not the key (a deviation from the client, which shows the key:
    /// the GMS2 tables have no KiliansTruth_caption keys, so its trigger movie showed raw keys over the picture). A translated cue still shows.
    /// Both translator shapes: one that answers a missing key with null, and the game's (UiAssets.Str), which answers it with the key itself.</summary>
    [Test]
    [GameData]
    public void ASubtitleCueWithoutATranslationShowsNothing([Values(false, true)] bool missingIsKey)
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/KiliansTruth.usm", 5));
        var table = new Dictionary<string, string> { ["KiliansTruth_caption1"] = "first line" };
        p.Translate = k => table.TryGetValue(k, out var t) ? t : missingIsKey ? k : null;
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        var field = c.Host.Get(c.Host.Child("m_videoPlayer"), "m_subtitle") as AsTextField;
        Assert.That(field, Is.Not.Null);
        Assert.That(c.Subtitle("KiliansTruth_caption1"), Is.True);
        Assert.That(field.text, Does.Contain("first line"), "a key the table has shows its caption");
        Assert.That(c.Subtitle("KiliansTruth_caption2"), Is.True);
        Assert.That(field.text, Is.Empty, "a key the table lacks clears the field instead of showing the key");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Whole list: every usm cue key of the data (the kr string folder's usmSubtitleText.xml, else the en one's) on each language folder the data has, put
    /// through the game's translator (UiAssets.Str: a key the table lacks comes back as the key, as the client's FontTranslator::Translate
    /// @0x1422f9d10 leaves it). Each cue shows its caption or nothing, never the key: a translator that answers a missing key with the
    /// key itself still counts as a missing caption. The caption is checked where the view draws it too (FieldTextSource.Html): the
    /// VideoPlayer sets the key as htmlText, and a key without the "$" of the korFlash keys was drawn as set, the raw key over the movie
    /// while the field's text held the caption (GitHub issue #227).</summary>
    [Test]
    [GameData]
    public void EveryUsmCueShowsItsCaptionOrNothingOnEachLanguage()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        string locale = LobbyFeatures.LocaleOf(packs);
        var files = packs.List("Xml").Where(n => n.StartsWith("string/", StringComparison.OrdinalIgnoreCase) && n.EndsWith("/usmsubtitletext.xml", StringComparison.OrdinalIgnoreCase)).ToList();
        // the cue keys of the movies: the kr folder's list (the client's folder), else the en one; another folder's list names its own
        // movie variants (KiliansTruth_cn_caption*), which no movie of this data cues
        var cueFile = files.FirstOrDefault(f => f.StartsWith("string/kr/", StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault(f => f.StartsWith("string/en/", StringComparison.OrdinalIgnoreCase))
            ?? files.FirstOrDefault(f => f.StartsWith("string/cn/", StringComparison.OrdinalIgnoreCase));
        Assert.That(cueFile, Is.Not.Null, "a usmSubtitleText.xml in the kr or en string folder");
        var cues = new SortedSet<string>(Ms2.Formats.World.GameStrings.FlashKeys(packs.Read("Xml", cueFile), locale, "name").Keys.Where(k => k.Length > 0), StringComparer.Ordinal);
        var languages = files.Select(f => f.Split('/')[1].ToLowerInvariant()).Distinct().OrderBy(l => l, StringComparer.Ordinal).ToList();
        Assert.That(cues, Is.Not.Empty);
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/KiliansTruth.usm", 5));
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        var field = c.Host.Get(c.Host.Child("m_videoPlayer"), "m_subtitle") as AsTextField;
        Assert.That(field, Is.Not.Null);
        var bad = new List<string>();
        foreach (var language in languages)
        {
            var table = Ms2.Formats.World.GameStrings.FlashTable(packs, language, locale);
            p.Translate = k => table.TryGetValue(k, out var t) ? t : k;
            int shown = 0, blank = 0, drawnKey = 0;
            foreach (var key in cues)
            {
                Assert.That(c.Subtitle(key), Is.True);
                string text = field.text;
                // what the view draws (FieldTextSource.Html, As3View): the caption's document, not the key the VideoPlayer set as htmlText
                string drawn = FieldTextSource.Html(field) ?? text;
                if (table.TryGetValue(key, out var want) && want.Trim().Length > 0 && want != key)
                {
                    // the caption is set as htmlText: each CR or LF of it ends a paragraph, which the field's text reads as CR (StyledText::AppendString)
                    if (!text.Contains(want.Trim().Replace('\n', '\r'))) bad.Add($"{language} {key}: [{text}] want [{want}]");
                    else if (drawn.Contains(key, StringComparison.Ordinal)) { bad.Add($"{language} {key}: drawn from [{drawn}]"); drawnKey++; }
                    else shown++;
                }
                else if (text.Length == 0) blank++;
                else bad.Add($"{language} {key}: [{text}] for a cue the table lacks");
                c.Subtitle("");
            }
            TestContext.Out.WriteLine($"{language}: {cues.Count} cue keys, {shown} captions, {blank} without one, {drawnKey} drawn as the key");
        }
        TestContext.Out.WriteLine(string.Join("\n", bad.Take(20)));
        Assert.That(bad, Is.Empty);
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>The HUD frees a pane per movie and the state lives on: after the first movie's pane is gone, the next movie's Esc
    /// does not read the freed pane's m_exit (gone, so never visible) but its own pane's, or the state's ExitShown without one
    /// (vfunc_13 :246-254 reads the pane's own m_exit).</summary>
    [Test]
    [GameData]
    public void AFreedPaneNoLongerAnswersTheNextMoviesEsc()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start("common/Common_Opening.usm", 5));
        c.Play(state.Path);
        for (int i = 0; i < 10; i++) p.Tick();
        Assert.That(state.AskExitOnEsc(), Is.True, "the first movie's own pane shows the skip window");
        state.Stop();
        c.Host.Unload();
        c.Detach();
        try
        {
            state.Start("common/Common_Opening.usm", 6);
            Assert.That(state.AskExitOnEsc(), Is.True, "the freed pane's m_exit no longer answers for the next movie");
        }
        finally { state.Stop(); }
    }

    /// <summary>Whole list: every usm the trigger scripts play shows the skip window, except the intro story.</summary>
    [Test]
    [GameData]
    public void EveryTriggerUsmMovieShowsTheSkipWindow()
    {
        var (packs, src) = CutSceneMovieSwfTests.Open();
        var paths = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "Common/MS2IntroStory.usm" };
        foreach (var n in packs.List("Xml").Where(n => n.StartsWith("trigger/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml")))
        {
            var text = System.Text.Encoding.UTF8.GetString(packs.Read("Xml", n));
            if (!text.Contains(".usm", StringComparison.OrdinalIgnoreCase)) continue;
            foreach (Match m in UsmMovie.Matches(text)) paths.Add(m.Groups["f"].Value);
        }
        Assert.That(paths.Count, Is.GreaterThan(1));
        var bad = new List<string>();
        foreach (var path in paths)
        {
            var (c, state, rt, p, sent) = CutSceneMovieSwfTests.Pane(src, packs, s => s.Start(path, 9));
            c.Play(state.Path);
            for (int i = 0; i < 10; i++) p.Tick();
            bool shown = Child(c, "m_exit")?.IsVisible == true;
            bool backdrop = Child(c, "m_bg")?.IsVisible == true;
            if (shown == CutSceneMovie.IsIntroStory(path) || backdrop || rt.Errors.Count > 0) bad.Add($"{path}: skip window {shown}, backdrop {backdrop}, errors {rt.Errors.Count}");
        }
        TestContext.Out.WriteLine($"{paths.Count} usm movies");
        Assert.That(bad, Is.Empty);
    }
}
