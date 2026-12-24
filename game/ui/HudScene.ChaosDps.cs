using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The chaos damage meter, UIChaosDPSDialog (0x4f23, movie uichaosdpsdialog), over the session's battle record manager (group 2).
/// It opens from the options' Apply while the chaos meter is on and the player is in a party (CGameOptionInterface::vfunc_10,
/// gameoptionstruct.cpp:376-384), from the game scene's open list under the same two conditions at every field entry (uiservice.cpp:751-754),
/// and from the party manager's party info of 2+ members and member join (partymanager.cpp:1012, 1138); its own
/// frame update closes it when the saved option, the party or feature 0xbe stops holding (@0x140e06630); the party book's member
/// removal drops a row (partymanager.cpp:962-965, RemoveMemberAt); its onNotice text goes to the party chat (CommandChat kind 7).
/// </summary>
public partial class HudScene
{
    ChaosDpsController chaosDps;
    MovieDialog chaosDpsMovie;
    Action unwatchChaosDps;

    bool ChaosDpsOpen => chaosDps != null && !chaosDps.IsClosed && !chaosDps.Closing;

    /// <summary>IsChaosDamageMeterOn (@0x14125bba0 family): the switch and the allowed flag of the saved interface option.</summary>
    static bool ChaosMeterOn() => GameOptions.Current.InterfaceOption is { EnableChaosDamageMeter: true, ChaosDamageMeterAllowed: true };

    /// <summary>The game scene's open list (uiservice.cpp:751-754): the meter on and in a party, with opt-in saved state.</summary>
    void ChaosDpsOnEntry()
    {
        AllowDamageMeters();
        if (partyBook?.IsInParty != true) return;
        if (Settings.RememberUtilityPanels
            && UtilityPanelState.ReadOpen(CharacterFolder.ForChosen(), "ChaosDPSDialog") is bool savedOpen)
        {
            bool allowed = GameOptions.Current.InterfaceOption is { ChaosDamageMeterAllowed: true };
            if (savedOpen && allowed)
            {
                if (GameOptions.Current.InterfaceOption is { } o) o.EnableChaosDamageMeter = true;
                if (ChaosDpsOpen) chaosDps.RestartAtFieldEntry();
                else OpenChaosDps();
            }
            return;
        }
        if (ChaosMeterOn())
        {
            if (ChaosDpsOpen) chaosDps.RestartAtFieldEntry();   // the client loads the dialog anew here: OnLoadComplete starts the group
            else OpenChaosDps();
        }
    }

    /// <summary>The party manager's OpenDialog(0x4f23) (<see cref="PartyBook.ChaosMeterAsked"/>: a party info of 2+ members, a member join)
    /// under IsChaosDamageMeterOn.</summary>
    void ChaosDpsOnPartyOpen()
    {
        if (Settings.RememberUtilityPanels
            && UtilityPanelState.ReadOpen(CharacterFolder.ForChosen(), "ChaosDPSDialog") is bool savedOpen)
        {
            bool allowed = GameOptions.Current.InterfaceOption is { ChaosDamageMeterAllowed: true };
            if (savedOpen && allowed)
            {
                if (GameOptions.Current.InterfaceOption is { } o) o.EnableChaosDamageMeter = true;
                OpenChaosDps();
            }
            return;
        }
        if (ChaosMeterOn()) OpenChaosDps();
    }

    /// <summary>The options' Apply (gameoptionstruct.cpp:376-384): OpenDialog(0x4f23) while the meter is on and in a party; CloseDialog when it is off.</summary>
    void ShowChaosDps(bool on)
    {
        if (SettingsBackupHost.Applying) return;       // MetersAfterImport
        // a field that does not allow the meter says nothing about the player's own choice
        if (Settings.RememberUtilityPanels && GameOptions.Current.InterfaceOption is not { ChaosDamageMeterAllowed: false })
            UtilityPanelState.WriteOpen(CharacterFolder.ForChosen(), "ChaosDPSDialog", on);
        if (on) { if (partyBook?.IsInParty == true) OpenChaosDps(); }
        else if (ChaosDpsOpen) chaosDps.CloseKeepingTheGroup();
    }

    /// <summary>OpenDialog(0x4f23); its OnLoadComplete starts the chaos group and ranks the members.</summary>
    void OpenChaosDps()
    {
        if (ChaosDpsOpen || uiRoot == null || partyBook == null || !partyBook.IsInParty) return;
        if (GuideRefusesOpen("ChaosDPSDialog")) return;
        if (Ms2Godot.Net.LiveSession.Instance is not { } live) return;
        if (chaosDpsMovie != null) { chaosDpsMovie.Host.Unload(); chaosDpsMovie.QueueFree(); chaosDpsMovie = null; }
        WatchChaosDps();
        menuModel ??= NewModel();
        var c = new ChaosDpsController(partyBook, live.BattleRecords)
        {
            SelfCharacterId = () => live.CharacterId,
            MeterOn = ChaosMeterOn,
            FeatureEnabled = () => hudModel.IsFeatureEnabled(0xbe),
            ClearMeterOption = () => { if (GameOptions.Current.InterfaceOption is { } o) o.EnableChaosDamageMeter = false; },
            PartyChat = text => ChatLog.SendUserChat(new UserChatRequest(7, text, "", 0)),
            RememberState = Settings.RememberUtilityPanels,
        };
        if (live.GameSession is { } gs) c.ServerNow = () => gs.ServerTime;
        var m = new MovieDialog(assets, c, menuModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (chaosDpsMovie == m) chaosDpsMovie = null;
        };
        chaosDps = c; chaosDpsMovie = m;
        GD.Print($"chaos dps: load={m.Loaded}");
        uiRoot.AddChild(m);
    }

    /// <summary>The party book's RemoveMemberAt (partymanager.cpp:962-965) drops a row on removal; Opened rebuilds the
    /// ranking in place when PartyInfo refreshes the roster. CPartyManager::OnPartyInfo (:1106-1139) never closes
    /// 0x4f23 (only 0x4e45 UIPartyDialog), so PartyBook.Closed must not close ChaosDps and reset its selected Mode;
    /// real party exit closes it via TickChaosDps -> ShouldClose. Wired here so HudScene._ExitTree() unsubscribes
    /// both on field change and logout (uiservice.cpp:1496).</summary>
    void WatchChaosDps()
    {
        if (partyBook == null || unwatchChaosDps != null) return;
        var book = partyBook;
        Action<PartyMember> removed = _ => { if (ChaosDpsOpen) chaosDps.RemoveMemberIfUnderLimit(); };
        Action opened = () => { if (ChaosDpsOpen) chaosDps.RebuildRanking(); };
        book.MemberRemoved += removed;
        book.Opened += opened;
        unwatchChaosDps = () => { book.MemberRemoved -= removed; book.Opened -= opened; };
    }

    /// <summary>UIChaosDPSDialog::vfunc_72 each frame while it is open.</summary>
    void TickChaosDps()
    {
        if (ChaosDpsOpen) chaosDps.Update(Time.GetTicksMsec());
    }

    /// <summary>Live runs: the options' Apply with the chaos meter set to <paramref name="on"/>; true while it is open.</summary>
    public bool ChaosDpsShowScripted(bool on)
    {
        if (GameOptions.Current.InterfaceOption is { } o) o.EnableChaosDamageMeter = on;
        ShowChaosDps(on);
        return ChaosDpsOpen;
    }
}
