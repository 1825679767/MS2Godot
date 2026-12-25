using Godot;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The game menu's home entry (UIGameMenuDialog @0x14193b750, uigamemenudialog.cpp:1830-1880) and UISystemMenuDialog::LeaveHome
/// (@0x141b13b30), which the system menu's leave button, the home info panel's leave button and the home entry in the own home run.
/// The decisions are <see cref="HomeReturn"/>; this shows the notices and boxes and sends the packets.
/// </summary>
public partial class HudScene
{
    /// <summary>The home entry's click (@0x14193b750).</summary>
    void HomeReturnMenu()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        var facts = live.HomeReturnFacts(id => HomeOptionHost.FieldIsHome(assets.Packs, id), HomeInfoOpen, HomeMenuOpen, !ModelHouseOpen);
        var answer = HomeReturn.GoHome(facts);
        if (Net.LiveSession.LiveCheck) GD.Print($"live: home entry: {answer.Step}{(answer.Notice != 0 ? $" notice 0x{answer.Notice:x}" : "")}");
        switch (answer.Step)
        {
            case HomeReturn.Step.Notice: SystemNoticeText(MessageBoxData.Common(answer.Notice)); break;   // FUN_141275260(id, 1, 0)
            case HomeReturn.Step.LeaveHome: LeaveFromHomeInfo(); break;   // UIHomeInfoDialog::FUN_1412c7600
            case HomeReturn.Step.ToggleDesignMode: homeMenu?.ToggleDesignMode(); break;
            case HomeReturn.Step.ToggleBlueprintMode: homeMenu?.ToggleBlueprintMode(); break;
            case HomeReturn.Step.OpenModelHouse: OpenModelHouse(0); break;   // OpenDialog(0x4f3f): the dialog's plot stays 0
            case HomeReturn.Step.ConfirmGoHome:
            {
                // FUN_140d73e40(1, 0x875): a type 1 box of the common string; FUN_14193d9e0 (:2283-2291): button 0 sends RequestHome(0)
                var box = MessageBoxQueue.CreateWithCallback(MessageBoxData.Common(HomeReturn.ConfirmGoHome), 1, (result, _) =>
                {
                    if (Net.LiveSession.Instance is not { } l) return false;
                    if (result == 0) l.SendHomeWarp(0);
                    return true;
                });
                MessageBoxQueue.Show(box);
                break;
            }
        }
    }

    /// <summary>The live run's click on the game menu entry <paramref name="id"/>, as its button's OnClick dispatches it.</summary>
    internal bool GameMenuEntryScripted(int id)
    {
        foreach (var def in GameMenuTable.Defs)
            if (def.Id == id) { GameMenuAction(def); return true; }
        return false;
    }

    /// <summary>The live run's leave home (the home info panel's leave button).</summary>
    internal void LeaveHomeScripted() => LeaveFromHomeInfo();

    /// <summary>UISystemMenuDialog::LeaveHome (@0x141b13b30; global client 0x140e66b40); the box answers are FUN_141b14510 (button 0: SendRequestMoveFieldMode3)
    /// and the last box's lambda (button 0: RequestMoveField u8 1).</summary>
    void LeaveHome()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        AskToLeaveHome(live, HomeReturn.LeaveHome(LobbyFeatures.RegionOf(assets.Packs) == 2, hudModel.HasLocalPlayer,
            live.CubeMap.PlotMode, live.CubeMap.DesignChanged, live.HomeReturnMap));
    }

    /// <summary>UIHomeInfoDialog's leave (@0x1412c7600; global client 0x140a07cf0): <see cref="HomeReturn.LeaveFromHomeInfo"/>.</summary>
    void LeaveFromHomeInfo()
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        AskToLeaveHome(live, HomeReturn.LeaveFromHomeInfo(LobbyFeatures.RegionOf(assets.Packs) == 2, hudModel.HasLocalPlayer,
            live.CubeMap.PlotMode, live.CubeMap.DesignChanged, live.HomeReturnMap));
    }

    void AskToLeaveHome(Net.LiveSession live, HomeReturn.Leave? leave)
    {
        if (leave is not { } l) return;
        if (Net.LiveSession.LiveCheck) GD.Print($"live: leave home: box 0x{l.TextId:x}{(l.Key != null ? " " + l.Key : "")} direct {l.Direct} sends mode {l.Send}");
        if (l.Direct) { live.SendRequestMoveFieldMode(3); return; }
        string text = HomeReturn.BoxText(l, MessageBoxData.Common, MessageBoxData.CommonByKey, id => hudModel.Tables?.MapName(id));
        var box = MessageBoxQueue.Create(1, text, null, "");
        if (l.EnterOff) box.EnterAllowed = false;   // FUN_141a024a0(0)
        box.SetButtonPreset(1);
        byte mode = l.Send;
        box.Callback = (result, _) =>
        {
            if (Net.LiveSession.Instance is not { } s) return false;
            if (mode == 3 && !hudModel.HasLocalPlayer) return false;   // FUN_141b14510: no local player, false
            if (result != 0) return true;
            if (mode == 3) s.SendRequestMoveFieldMode(3);
            else s.SendTalk(new Ms2.Net.Packets.RequestMoveFieldLeave());
            return true;
        };
        MessageBoxQueue.Show(box);
    }
}
