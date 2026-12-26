using Ms2.Ui.Hud;
using NUnit.Framework;
using static Ms2.Ui.HomeReturn;

namespace Ms2.Ui.Tests;

/// <summary>The game menu's home entry (UIGameMenuDialog @0x14193b750, uigamemenudialog.cpp:1830-1880, and FUN_14193e9c0 :2463-2491)
/// and UISystemMenuDialog::LeaveHome (@0x141b13b30), branch by branch.</summary>
public class HomeReturnTests
{
    /// <summary>A pc in a field it may return home from, with a home on a plot.</summary>
    static readonly Facts Out = new(HasPlayer: true, CraftHoldsLift: false, Dead: false, StateAllowsReturn: true, FieldIsHome: false,
        PlotMode: 0, OwnerIsSelf: false, FieldHomeReturnable: true, HasHomeInfo: true, HasNoHome: false, PlotId: 5,
        HomeInfoUp: false, HomeMenuUp: false, ModelHouseClosed: true);

    /// <summary>The same pc in its own home.</summary>
    static readonly Facts Own = Out with { FieldIsHome = true, OwnerIsSelf = true, FieldHomeReturnable = false };

    [Test]
    public void TheHomeEntryIsBoundToTheReturnFlow()
    {
        var home = GameMenuTable.Defs.First(d => d.Id == 22);
        Assert.That(home.Name, Is.EqualTo("home"));
        Assert.That(home.Action, Is.EqualTo("FUN_14193b750"));
        Assert.That(GameMenuBindings.StateOf(home), Is.EqualTo(GameMenuBindings.State.Bound), "the home entry's click runs the return flow");
        Assert.That(GameMenuBindings.NotPorted.ContainsKey(22), Is.False);
    }

    [Test]
    public void AReturnableFieldAsksBeforeSendingTheHomeRequest()
    {
        Assert.That(GoHome(Out), Is.EqualTo(new Answer(Step.ConfirmGoHome)));
        Assert.That(ConfirmGoHome, Is.EqualTo(0x875));
    }

    [Test]
    public void NoPlayerOrNoHomeInfoDoesNothing()
    {
        Assert.That(GoHome(Out with { HasPlayer = false }).Step, Is.EqualTo(Step.Nothing));
        Assert.That(GoHome(Out with { HasHomeInfo = false }).Step, Is.EqualTo(Step.Nothing));
    }

    [Test]
    public void ALiftDeathOrABusyStateShowsTheInvalidStateNotice()
    {
        Assert.That(GoHome(Out with { CraftHoldsLift = true }), Is.EqualTo(new Answer(Step.Notice, 0x86e)));
        Assert.That(GoHome(Out with { Dead = true }), Is.EqualTo(new Answer(Step.Notice, 0x86e)));
        Assert.That(GoHome(Out with { StateAllowsReturn = false }), Is.EqualTo(new Answer(Step.Notice, 0x86e)));
        Assert.That(GoHome(Out with { CraftHoldsLift = true, HasPlayer = false }).Step, Is.EqualTo(Step.Nothing), "the player check is first");
    }

    [Test]
    public void TheStatesTheReturnMayStartFromAreTheCallStates()
    {
        foreach (int state in new[] { 1, 0xb, 0xf, 0x21, 0x3a })
            Assert.That(OwnPcState.CanEnterCall(ReturnState, state, 7), Is.True, $"state 0x{state:x}");
        foreach (int state in new[] { 0, 2, 0x20, 0x25, 0x27 })
            Assert.That(OwnPcState.CanEnterCall(ReturnState, state, 0), Is.False, $"state 0x{state:x}");
    }

    [Test]
    public void AFieldThatForbidsTheReturnShowsTheForbiddenNotice()
    {
        Assert.That(GoHome(Out with { FieldHomeReturnable = false }), Is.EqualTo(new Answer(Step.Notice, 0x86f)));
    }

    [Test]
    public void AnotherAccountsHomeAllowsTheReturnWhateverTheField()
    {
        var visit = Out with { FieldIsHome = true, FieldHomeReturnable = false };
        Assert.That(GoHome(visit).Step, Is.EqualTo(Step.ConfirmGoHome));
        Assert.That(GoHome(visit with { PlotMode = 1 }), Is.EqualTo(new Answer(Step.Notice, 0x86f)), "f330 1 takes the field's flag");
    }

    [Test]
    public void TheOwnHomeLeavesThroughTheHomeInfoOrTogglesTheMode()
    {
        Assert.That(GoHome(Own), Is.EqualTo(new Answer(Step.Notice, 0x870)), "home info closed: the same place notice");
        Assert.That(GoHome(Own with { HomeInfoUp = true }).Step, Is.EqualTo(Step.LeaveHome));
        Assert.That(GoHome(Own with { PlotMode = 2, HomeInfoUp = true }).Step, Is.EqualTo(Step.LeaveHome));
        Assert.That(GoHome(Own with { PlotMode = 1, HomeMenuUp = true }).Step, Is.EqualTo(Step.ToggleDesignMode));
        Assert.That(GoHome(Own with { PlotMode = 3, HomeMenuUp = true }).Step, Is.EqualTo(Step.ToggleBlueprintMode));
        Assert.That(GoHome(Own with { PlotMode = 1, HomeInfoUp = true }), Is.EqualTo(new Answer(Step.Notice, 0x86f)),
            "f330 1 needs the home menu; the notice is the plain one since f330 is 1");
        Assert.That(GoHome(Own with { PlotMode = 4, HomeInfoUp = true, HomeMenuUp = true }), Is.EqualTo(new Answer(Step.Notice, 0x870)));
    }

    [Test]
    public void NoHomeOpensTheModelHouseOnceAndNoPlotShowsTheIndoorNotice()
    {
        Assert.That(GoHome(Out with { HasNoHome = true }).Step, Is.EqualTo(Step.OpenModelHouse));
        Assert.That(GoHome(Out with { HasNoHome = true, ModelHouseClosed = false }).Step, Is.EqualTo(Step.Nothing));
        Assert.That(GoHome(Out with { PlotId = 0 }), Is.EqualTo(new Answer(Step.Notice, 0x878)));
    }

    [Test]
    public void LeaveHomeAsksByTheHomeMode()
    {
        Assert.That(LeaveHome(false, false, 0, false, 0), Is.Null);
        Assert.That(LeaveHome(false, true, 2, true, 7), Is.EqualTo(new Leave(0x877, null, 0, 3, false, false)));
        Assert.That(LeaveHome(false, true, 1, false, 7), Is.EqualTo(new Leave(0, null, 0, 3, true, false)), "no changes: mode 3 at once");
        Assert.That(LeaveHome(false, true, 3, false, 0), Is.EqualTo(new Leave(0, null, 0, 3, true, false)));
        Assert.That(LeaveHome(false, true, 1, true, 0), Is.EqualTo(new Leave(0, "s_home_info_exit_messagebox_save", 0, 3, false, true)));
        Assert.That(LeaveHome(false, true, 3, true, 0), Is.EqualTo(new Leave(0, "s_home_info_exit_blueprint_messagebox_save", 0, 3, false, true)));
        Assert.That(LeaveHome(false, true, 0, true, 2000062), Is.EqualTo(new Leave(0x876, null, 2000062, 3, false, false)), "a return map: its name");
        Assert.That(LeaveHome(false, true, 0, false, 0), Is.EqualTo(new Leave(0x877, null, 0, 1, false, false)), "else RequestMoveField 1");
    }

    [Test]
    public void LeaveHomeOnGlobalDataNamesThePlaceAndNeverSendsModeOne()
    {
        // 0x140e66b40: both questions carry the return map's name and send mode 3, also without a return map
        foreach (int map in new[] { 0, 2000062 })
        {
            Assert.That(LeaveHome(true, true, 0, true, map), Is.EqualTo(new Leave(0x876, null, map, 3, false, false)), $"no mode, map {map}");
            Assert.That(LeaveHome(true, true, 2, false, map), Is.EqualTo(new Leave(0x877, null, map, 3, false, false)), $"mode 2, map {map}");
            foreach (int mode in new[] { 1, 3 })
            foreach (bool changed in new[] { false, true })
                Assert.That(LeaveHome(true, true, mode, changed, map), Is.EqualTo(LeaveHome(false, true, mode, changed, map)), $"mode {mode}: the same on both");
        }
        Assert.That(LeaveHome(true, false, 0, false, 5), Is.Null, "no player");
    }

    [Test]
    public void TheHomeInfoLeaveIsTheSystemMenusOnKoreanData()
    {
        foreach (bool player in new[] { false, true })
        foreach (int mode in new[] { 0, 1, 2, 3 })
        foreach (bool changed in new[] { false, true })
        foreach (int map in new[] { 0, 2000062 })
            Assert.That(LeaveFromHomeInfo(false, player, mode, changed, map), Is.EqualTo(LeaveHome(false, player, mode, changed, map)));
    }

    [Test]
    public void TheHomeInfoLeaveOnGlobalDataAlwaysAsksAndSendsModeThree()
    {
        // 0x140a07cf0: no mode 1, no save question and no leave without a box
        foreach (int mode in new[] { 0, 1, 2, 3 })
        foreach (bool changed in new[] { false, true })
        foreach (int map in new[] { 0, 2000062 })
            Assert.That(LeaveFromHomeInfo(true, true, mode, changed, map),
                Is.EqualTo(new Leave(mode == 2 ? 0x877 : 0x876, null, map, 3, false, false)), $"mode {mode} changed {changed} map {map}");
    }

    [Test]
    public void TheLeaveBoxNamesThePlace()
    {
        string Text(Leave l, string last = "back?") => BoxText(l, id => id == 0x876 ? "back to {0}?" : last, key => key, id => "map " + id);
        Assert.That(Text(new Leave(0x876, null, 5, 3, false, false)), Is.EqualTo("back to map 5?"));
        Assert.That(Text(new Leave(0x876, null, 0, 3, false, false)), Is.EqualTo("back to ?"), "no place: the empty name, never the raw mark");
        Assert.That(Text(new Leave(0x877, null, 0, 1, false, false)), Is.EqualTo("back?"));
        Assert.That(Text(new Leave(0x877, null, 5, 3, false, false), "off to {0}?"), Is.EqualTo("off to map 5?"));
        Assert.That(Text(new Leave(0x877, null, 0, 3, false, false), "off to {0}?"), Is.EqualTo("off to ?"), "the second text's mark neither");
        Assert.That(Text(new Leave(0, "k", 0, 3, false, true)), Is.EqualTo("k"));
    }

    [Test]
    public void TheHomeTextsAreTheReturnableStrings()
    {
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(InvalidState), Is.EqualTo("s_home_returnable_invalid_state"));
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(Forbidden), Is.EqualTo("s_home_returnable_forbidden"));
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(ForbiddenSamePlace), Is.EqualTo("s_home_returnable_forbidden_to_sameplace"));
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(ConfirmPlace), Is.EqualTo("s_home_returnable_confirm_place"));
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(ConfirmLastPlace), Is.EqualTo("s_home_returnable_confirm_last_place"));
        Assert.That(Ms2.Formats.Text.CommonStringIds.Key(WithoutIndoor), Is.EqualTo("s_home_returnable_without_indoor"));
    }

    [Test]
    public void TheKickOutBoxIsTheClientsAndOnlyButtonZeroLeaves()
    {
        // ResponseCube 0x1a (scenestategame.cpp:10338-10354) and MyPC::OnMessage "userOutNotice" (mypc.cpp:969-978)
        int leaves = 0;
        var box = KickOutBox("out", () => leaves++);
        Assert.That((box.Type, box.Msg, box.Extra), Is.EqualTo((0, "out", "userOutNotice")));
        Assert.That((box.NoInputBlock, box.Modaless, box.EnterAllowed), Is.EqualTo((true, true, false)));
        Assert.That(box.Btn0, Is.EqualTo(MessageBoxData.Common(0xb12)));
        Assert.That(box.InvokeCallback(1, null), Is.True, "any answer closes the box (FUN_14151f200)");
        Assert.That(leaves, Is.EqualTo(0));
        Assert.That(box.InvokeCallback(0, null), Is.True);
        Assert.That(leaves, Is.EqualTo(1), "button 0 sends RequestMoveField u8 1");
    }
}
