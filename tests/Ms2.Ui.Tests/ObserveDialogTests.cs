using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The local player's spectate (MyPC::StartObserving / StopObserving, mypc.cpp:3678-3729): the order of its steps, the
/// switch to another member and the party roles it sets.</summary>
public class PartyObservingTests
{
    static PartyBook Book()
    {
        var book = new PartyBook();
        PartyUser U(long id, string name) => new() { AccountId = id + 100, CharacterId = id, Name = name, Level = 50, Job = 100, Hp = 100, MaxHp = 100 };
        book.Apply(new PartyInfo(false, 1, 2, new[]
        {
            new PartyInfoMember(false, U(2, "Own")), new PartyInfoMember(false, U(3, "Archer")), new PartyInfoMember(false, U(4, "Priest")),
        }, false, 0), 2, true);
        return book;
    }

    static (PartyObserving, List<string>) Make(PartyBook book)
    {
        var log = new List<string>();
        var o = new PartyObserving
        {
            Party = book,
            OpenDialog = () => log.Add("open"),
            CloseDialog = () => log.Add("close"),
            SetCameraTarget = (t, snap) => log.Add($"camera {t?.Name ?? "own"} {(snap ? 1 : 0)}"),
            ClearCameraTarget = () => log.Add("camera none"),
            DamageEffectShown = shown => log.Add(shown ? "damage shown" : "damage hidden"),
        };
        book.MemberUpdated += (m, f) => log.Add($"role {m.User.Name} {m.ObserveRole}");
        return (o, log);
    }

    [Test]
    public void StartingRunsTheClientsStepsInOrder()
    {
        // StartObserving (:3678-3702): SetTarget(target, 0), the damage effect hidden, OpenDialog, SetPlayerName, SetLeaderByName, m_pObserved
        var book = Book();
        var (o, log) = Make(book);
        o.Start(new ObservedPc(77, "Archer"));
        Assert.That(log, Is.EqualTo(new[] { "camera Archer 0", "damage hidden", "open", "role Archer 2" }));
        Assert.That(o.Observed, Is.EqualTo(new ObservedPc(77, "Archer")));
        Assert.That(o.Dialog.Name, Is.EqualTo("Archer"));
        Assert.That(book.ObservedName, Is.EqualTo("Archer"));
    }

    [Test]
    public void ANullTargetDoesNothing()
    {
        var (o, log) = Make(Book());
        o.Start(null);
        Assert.That(log, Is.Empty);
        Assert.That(o.Observed, Is.Null);
    }

    [Test]
    public void ClickingAnotherMemberSwitchesTheTargetAndTheIcons()
    {
        // a second StartObserving: the open dialog stays (OpenDialog opens only a closed one), the roles swap (SetLeaderByName)
        var book = Book();
        var (o, log) = Make(book);
        o.Start(new ObservedPc(77, "Archer"));
        log.Clear();
        o.Start(new ObservedPc(78, "Priest"));
        Assert.That(log, Is.EqualTo(new[] { "camera Priest 0", "damage hidden", "open", "role Archer 1", "role Priest 2" }));
        Assert.That(o.Observed?.Name, Is.EqualTo("Priest"));
        Assert.That(o.Dialog.Name, Is.EqualTo("Priest"));
    }

    [Test]
    public void StoppingRunsTheClientsStepsInOrder()
    {
        // StopObserving (:3705-3729): m_pObserved 0, SetTarget(this, 1), the damage effect shown, SetPlayerName(""), CloseDialog, ClearLeaderName
        var book = Book();
        var (o, log) = Make(book);
        o.Start(new ObservedPc(77, "Archer"));
        log.Clear();
        o.Stop();
        Assert.That(log, Is.EqualTo(new[] { "camera own 1", "damage shown", "close", "role Archer 1" }));
        Assert.That(o.Observed, Is.Null);
        Assert.That(o.Dialog.Name, Is.EqualTo(""));
        Assert.That(book.ObservedName, Is.EqualTo(""));
    }

    [Test]
    public void AHiddenWatchedPcTakesTheCameraTargetAwayUntilItIsShown()
    {
        // mypc.cpp:2982-2988: hidden with a target -> SetTarget(0, 0); shown without one -> SetTarget(watched, 0); each once
        var (o, log) = Make(Book());
        o.Tick(true);
        Assert.That(log, Is.Empty, "nothing is watched");
        o.Start(new ObservedPc(77, "Archer"));
        log.Clear();
        o.Tick(false);
        Assert.That(log, Is.Empty, "shown, with the target");
        o.Tick(true);
        o.Tick(true);
        Assert.That(log, Is.EqualTo(new[] { "camera none" }));
        Assert.That(o.CameraHasTarget, Is.False);
        o.Tick(false);
        o.Tick(false);
        Assert.That(log, Is.EqualTo(new[] { "camera none", "camera Archer 0" }));
        o.Tick(true);
        log.Clear();
        o.Stop();
        Assert.That(log[0], Is.EqualTo("camera own 1"), "the stop puts the own pc back");
        Assert.That(o.CameraHasTarget, Is.True);
        log.Clear();
        o.Tick(true);
        Assert.That(log, Is.Empty, "stopped");
    }

    [Test]
    public void TheWatchedPcsDestructionStopsItByTheExactName()
    {
        // ~PC (pc.cpp:769-776): StopObserving when the dialog's name equals the gone pc's name, case kept; an empty name never
        var (o, log) = Make(Book());
        o.PcDestroyed("");
        Assert.That(log, Is.Empty, "nothing watched: the empty name matches nothing");
        o.Start(new ObservedPc(77, "Archer"));
        log.Clear();
        o.PcDestroyed("Priest");
        o.PcDestroyed("archer");
        Assert.That((log.Count, o.Observed?.Name), Is.EqualTo((0, "Archer")), "another pc, or the name in another case");
        o.PcDestroyed("Archer");
        Assert.That(log, Is.EqualTo(new[] { "camera own 1", "damage shown", "close", "role Archer 1" }));
        Assert.That(o.Observed, Is.Null);
    }

    [Test]
    public void ADisbandKeepsTheSpectateGoing()
    {
        // no StopObserving in ClearParty (partymanager.cpp:425-435): only the party's observed name goes
        var book = Book();
        var (o, log) = Make(book);
        o.Start(new ObservedPc(77, "Archer"));
        log.Clear();
        book.ClearPartyAndRecruitment();
        Assert.That((o.Observed?.Name, o.Dialog.Name, book.ObservedName), Is.EqualTo(("Archer", "Archer", "")));
        Assert.That(log, Does.Not.Contain("close"));
        o.Stop();
        Assert.That(o.Observed, Is.Null, "the later stop still runs");
    }
}

/// <summary>UIObserveDialog (uiobservedialog.cpp) on its movie (needs the game data): the name it shows, the keys it holds and
/// its Esc.</summary>
[NonParallelizable]   // KeyInput.Shared is process-wide
[DataFixture]
public class ObserveDialogTests
{
    static PackSet packs { get => packsBySet.Value; set => packsBySet.Value = value; }
    static readonly PerDataSet<PackSet> packsBySet = new();
    static MovieSource src { get => srcBySet.Value; set => srcBySet.Value = value; }
    static readonly PerDataSet<MovieSource> srcBySet = new();
    static GameTables tables { get => tablesBySet.Value; set => tablesBySet.Value = value; }
    static readonly PerDataSet<GameTables> tablesBySet = new();

    static (UiHost, ObserveDialogController) Load(ObserveDialogController c)
    {
        packs ??= TestData.Packs(DataSets.Dir());
        src ??= TestData.Movies(packs);
        tables ??= GameTables.Shared(packs, "en");
        var (rt, p) = src.Open(c.Movie, r => r.Budget = 20_000_000, c.Libraries);
        p.StageW = 1920; p.StageH = 1080;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors) + " missing: " + string.Join("; ", rt.Missing.Keys));
        for (int i = 0; i < 5; i++) p.Tick();
        Assert.That(rt.Errors, Is.Empty);
        return (h, c);
    }

    static string Shown(UiHost h) => Rt.ToString(h.Get(h.Entity, "m_targetName"));

    [Test]
    public void TheClientsTypeNameAndUiIdAreTheDialogs()
    {
        var c = new ObserveDialogController();
        Assert.That((c.Movie, c.TypeName, ObserveDialogController.UiId, c.KeysWhileTextFocused), Is.EqualTo(("uiobservedialog", "ObserveDialog", 0x4e8a, true)));
    }

    [Test, GameData]
    public void TheLoadShowsTheKeptNameAndHoldsMoveAndSkill()
    {
        // OnLoadComplete (:57-62): initData(m_strName, m_bCenterCamera), vfunc_47(0)
        var state = new ObserveDialogState();
        state.SetPlayerName("Archer");          // set while the movie is not loaded: kept
        var (h, c) = Load(new ObserveDialogController { State = state });
        Assert.That(Shown(h), Is.EqualTo("Archer"));
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.SkillBlocked, KeyInput.Shared.AttackHeld), Is.EqualTo((true, true, false)));
        Assert.That(KeyInput.WheelHeld, Is.False, "the one who watches can zoom");
        state.SetPlayerName("Priest");          // SetPlayerName (:102): ChangePlayerName on the loaded movie
        Assert.That(Shown(h), Is.EqualTo("Priest"));
        c.Close();                              // vfunc_67 (:90-94): the keys given back
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.SkillBlocked), Is.EqualTo((false, false)));
    }

    [Test, GameData]
    public void AMovieThatGoesWithoutACloseGivesTheKeysBack()
    {
        var (h, _) = Load(new ObserveDialogController());
        Assert.That(KeyInput.Shared.MoveHeld, Is.True);
        h.Unload();                             // a field change frees the movie; no vfunc_67 ran
        Assert.That((KeyInput.Shared.MoveHeld, KeyInput.Shared.SkillBlocked), Is.EqualTo((false, false)));
    }

    [Test, GameData]
    public void EscStopsTheSpectate()
    {
        // vfunc_13 (:67-79): Esc runs StopObserving and takes the key
        var observing = new PartyObserving();
        var c = new ObserveDialogController { State = observing.Dialog, StopObserving = observing.Stop };
        bool closed = false;
        observing.CloseDialog = () => { closed = true; c.Close(); };
        Load(c);
        observing.Start(new ObservedPc(77, "Archer"));
        Assert.That(c.EscapeKey(), Is.True);
        Assert.That((closed, observing.Observed, observing.Dialog.Name), Is.EqualTo((true, (ObservedPc)null, "")));
        Assert.That(KeyInput.Shared.MoveHeld, Is.False);
    }
}
