using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using NUnit.Framework;
using System.Text.Json.Nodes;

namespace Ms2.Ui.Tests;

/// <summary>The login scene's movie (uiscenelogin) run by its own ActionScript with UISceneLogin's C++ side (needs MS2_DATA).</summary>
[DataFixture]
public class SceneLoginTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();

    static PackSet Packs()
    {
        if (packs == null)
        {
            var d = DataSets.Dir();
            packs = TestData.Packs(d);
            src = TestData.Movies(packs);
        }
        return packs;
    }

    static (UiHost, SceneLoginController, Player, Runtime) Load(bool background, Action<SceneLoginController> setup = null)
    {
        var model = new UiModel(GameTables.Shared(Packs(), "en"));
        var c = new SceneLoginController();
        setup?.Invoke(c);
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        p.Translate = k => k.TrimStart('$');
        var h = new UiHost(p, c, model);
        c.Enter();
        if (background) c.BackgroundLoaded();
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        c.SceneShown();
        for (int i = 0; i < 5; i++) { c.Tick(); p.Tick(); }
        foreach (var e in rt.Errors) TestContext.WriteLine("  error: " + e);
        return (h, c, p, rt);
    }

    [Test]
    [GameData]
    public void TheTitleShowsOnceTheBackgroundHasLoadedAndTheLoginDialogOpensAtFullProgress()
    {
        var (h, c, _, rt) = Load(true);
        Assert.That(c.Progress, Is.EqualTo(0xffff));
        Assert.That(c.Shown, Is.True);
        Assert.That(h.Get(h.Entity, "m_title"), Is.Not.Null, "the logo (logo_ani) is made by show()");
        int opened = 0;
        c.OpenLoginDialogs += () => opened++;
        c.Tick();
        Assert.That(opened, Is.EqualTo(0), "the dialogs open once");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// The age rating marks: export_use_grade (component_v1) places the class "grade" of the locale's CommonImage. On KR
    /// (kr/commonimage.gfx symbol id 67, class "grade") its timeline places two 99x117 sub-images of the CommonImage_I atlas;
    /// on GMS2 (na/commonimage.gfx symbol id 72, class "grade") its timeline has 0 children (no Korean GRAC age rating marks).
    /// </summary>
    [Test]
    [GameData]
    public void TheGradeMarksAreBitmapsOfTheCommonImageAtlas()
    {
        var (h, _, _, _) = Load(true);
        var grade = (AsContainer)h.Get(h.Entity, "m_grade");
        Assert.That(grade.numChildren, Is.EqualTo(1), "export_use_grade places the CommonImage grade symbol");
        var bitmaps = new List<AsBitmap>();
        void Walk(AsDisplayObject d)
        {
            if (d is AsBitmap b) bitmaps.Add(b);
            if (d is AsContainer dc) for (int i = 0; i < dc.numChildren; i++) Walk(dc.getChildAt(i));
        }
        Walk(grade);
        // kr/commonimage.gfx class "grade" places 2 GRAC rating sub-images; na/commonimage.gfx class "grade" has children: []
        Assert.That(bitmaps, Has.Count.EqualTo(UiDataRows.IsKr(Packs()) ? 2 : 0));
        foreach (var b in bitmaps)
        {
            // the image resource the Bitmap stands for: a DefineSubImage of the CommonImage_I atlas
            var scope = b.bitmapData.ImageScope;
            Assert.That(scope, Is.Not.Null);
            var sub = (scope.Layout["subImages"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(o => J.Iv(o["id"]) == b.bitmapData.ImageId);
            Assert.That(sub, Is.Not.Null, "the id is a sub-image of the scope");
            var file = (string)(scope.Layout["images"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(o => J.Iv(o["id"]) == J.Iv(sub["image"]))?["file"];
            Assert.That(file, Does.StartWith("CommonImage_I").IgnoreCase);
            Assert.That((b.bitmapData.width, b.bitmapData.height), Is.EqualTo((99, 117)));
        }
    }

    [Test]
    [GameData]
    public void WithoutTheBackgroundTheProgressStopsShort()
    {
        var (h, c, _, _) = Load(false);
        Assert.That(c.Progress, Is.EqualTo(0x7fff));
        Assert.That(c.Shown, Is.False);
        Assert.That(h.Get(h.Entity, "m_title"), Is.Null);
    }

    /// <summary>
    /// The launcher ticket's start is the Nexon platform's (UISceneLogin::vfunc_49 / vfunc_15, uiscenelogin.cpp:169-220): the
    /// progress starts at 0, so the background's endShowTitle is what fills it; at full progress no login dialog opens and,
    /// not connected, the movie hides and its OnEndPopdown is the connect (:481-486).
    /// </summary>
    [Test]
    [GameData]
    public void TheTicketStartOpensNoLoginDialogAndHidesTheMovieToConnect()
    {
        int opened = 0, ended = 0;
        var (h, c, p, rt) = Load(true, s =>
        {
            s.Passport = true;
            s.OpenLoginDialogs += () => opened++;
            s.EndPopdown += () => ended++;
        });
        Assert.That(c.Progress & 0x4000, Is.EqualTo(0), "the title bit waits for the background's endShowTitle");
        Assert.That(c.Shown, Is.False);
        c.BackgroundEvent("showTitle");
        c.BackgroundEvent("endShowTitle");
        for (int i = 0; i < 120 && ended == 0; i++) { c.Tick(); p.Tick(); }
        Assert.That(c.Progress, Is.EqualTo(0xffff));
        Assert.That(c.Shown, Is.True);
        Assert.That(opened, Is.EqualTo(0), "no login dialog on the ticket's start");
        Assert.That(ended, Is.EqualTo(1), "the hidden movie's OnEndPopdown, the connect");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>Ours: a language switch builds the scene again after a refused ticket. The used ticket is not sent a second time:
    /// the movie stays up with its buttons, as the refused connect left it.</summary>
    [Test]
    [GameData]
    public void AUsedTicketIsNotSentAgainByARebuiltScene()
    {
        int opened = 0, ended = 0;
        SceneLoginController first = null;
        var (_, c, p, _) = Load(true, s => { s.Passport = true; s.EndPopdown += () => ended++; });
        first = c;
        first.BackgroundEvent("endShowTitle");
        for (int i = 0; i < 120 && ended == 0; i++) { first.Tick(); p.Tick(); }
        Assert.That((ended, first.PassportTried), Is.EqualTo((1, true)), "the first scene connects with the ticket");

        var (_, again, p2, rt) = Load(true, s =>
        {
            s.Passport = true;
            s.PassportTried = first.PassportTried;
            s.OpenLoginDialogs += () => opened++;
            s.EndPopdown += () => ended++;
        });
        for (int i = 0; i < 120; i++) { again.Tick(); p2.Tick(); }
        Assert.That(again.Shown, Is.True, "no wait for a title that does not come");
        Assert.That(ended, Is.EqualTo(1), "no second connect");
        Assert.That(opened, Is.EqualTo(0));
        Assert.That(rt.Errors, Is.Empty);
    }

    [Test]
    [GameData]
    public void TheTicketStartAlreadyConnectedLeavesTheMovieUp()
    {
        int opened = 0, ended = 0;
        var (_, c, p, rt) = Load(true, s =>
        {
            s.Passport = true;
            s.Connected = () => true;
            s.OpenLoginDialogs += () => opened++;
            s.EndPopdown += () => ended++;
        });
        c.BackgroundEvent("endShowTitle");
        for (int i = 0; i < 120; i++) { c.Tick(); p.Tick(); }
        Assert.That(c.Shown, Is.True);
        Assert.That(opened, Is.EqualTo(0));
        Assert.That(ended, Is.EqualTo(0), "connected: FUN_141acf420 is not run");
        Assert.That(rt.Errors, Is.Empty);
    }

    /// <summary>
    /// IsRegionListUsed (uiscenelogin.cpp:443-456) over its inputs: the Nexon platform's vfunc_0, else the country. The
    /// platforms this client makes (Nexon Korea, vfunc_0 0; Tencent, country 3) all give false, and the scene's default is
    /// the same.
    /// </summary>
    [Test]
    public void TheRegionListIsUsedForPlatformKind1OrCountry2Only()
    {
        Assert.That(SceneLoginController.IsRegionListUsed(true, 1, 0), Is.True);
        Assert.That(SceneLoginController.IsRegionListUsed(true, 0, 2), Is.False, "on the Nexon platform the country is not read");
        for (int country = 0; country < 4; country++)
            Assert.That(SceneLoginController.IsRegionListUsed(false, 1, country), Is.EqualTo(country == 2));
        Assert.That(SceneLoginController.IsRegionListUsed(true, 0, 0), Is.False, "the Nexon Korea platform");
        Assert.That(SceneLoginController.IsRegionListUsed(false, 0, 3), Is.False, "the Tencent platform");
        Assert.That(new SceneLoginController().RegionListUsed, Is.False);
    }

    /// <summary>
    /// With the region list used, the scene's branches go to it (uiscenelogin.cpp:311-338, :412-418, :482-487): the id start
    /// opens it before the login dialog, the ticket start opens it instead of hiding the movie, a failed connect pops it up,
    /// and the movie's popdown end does not connect.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    [GameData]
    public void AUsedRegionListTakesTheScenesBranches(bool passport)
    {
        var order = new List<string>();
        var (h, c, p, rt) = Load(true, s =>
        {
            s.Passport = passport;
            s.RegionListUsed = true;
            s.OpenRegionList += () => order.Add("region");
            s.PopupRegionList += () => order.Add("popup");
            s.OpenLoginDialogs += () => order.Add("login");
            s.EndPopdown += () => order.Add("connect");
        });
        if (passport) c.BackgroundEvent("endShowTitle");
        for (int i = 0; i < 120; i++) { c.Tick(); p.Tick(); }
        Assert.That(c.Shown, Is.True);
        Assert.That(order, Is.EqualTo(passport ? new[] { "region" } : new[] { "region", "login" }));
        order.Clear();
        c.OnCallback("OnEndPopdown", Array.Empty<object>());
        c.FailConnect();
        Assert.That(order, Is.EqualTo(new[] { "popup" }));
        Assert.That(rt.Errors, Is.Empty);
    }
}
