using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMicroGameCoupleDance (client/ms2/uimicrogamecoupledance.cpp, UI id 0x4f70, type name "MicroGameCoupleDance", movie
/// uimicrogamecoupledance): the dance pick of the couple dance micro game, three dance buttons and a countdown bar. A HUD part.
/// Mode 0 is the micro game (Show @0x140e641d0 → FUN_140e64270: three of the event's dances, popUp(d0, d1, d2, 7)); mode 1 is the
/// arcade variant (FUN_140e64590: dances 1, 2, 3, popUp(d0, d1, d2, time)). onSelectDance(dance) → SelectDance (mode 0) or
/// SendPlayArcade (mode 1); onSelectTimeUp → SendDanceSelection (mode 0) or nothing (mode 1, FUN_140e64e70 is empty);
/// onRandChat is the movie's progress step (the client's vfunc_28 does not handle it).
/// Mode 1 is shown and hidden by PlayArcade mode 7 (OnCoupleEvent @0x140e647c0); its pick is the PlayArcade send (byte 0xb and the
/// code 2, 1, 3 for the dance slot 0, 1, 2; SendPlayArcade @0x140e64a90) the owner wires to <see cref="PlayArcade"/>.
/// STILL-OPEN: the dance list's shuffle
/// (FUN_140e64270) builds its vector with the event's dance count of leading zeros and then pushes 0..n-1, which is read here as the
/// plain 0..n-1 shuffle. The place (UpdatePosition @0x140e648d0, from Show and from vfunc_15 while the dialog need not hide) is the
/// rock paper scissors dialog's: the stage centre plus the action tooltip's two Client::Constants offsets, the Y one less 0x32.
/// </summary>
public sealed class MicroGameCoupleDanceController : UiController
{
    public const int UiId = 0x4f70;
    public const string Name = "MicroGameCoupleDance";
    /// <summary>The countdown the mode 0 popUp gets (FUN_140e64270).</summary>
    public const int MicroGameSeconds = 7;

    public override string Movie => "uimicrogamecoupledance";
    public override string TypeName => Name;
    protected override string EntityMethod => "popUp";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.ActionGuide;   // m_2c = 9 (uimicrogamecoupledance.cpp:880)

    /// <summary>The micro game send (SendOp 0xA8).</summary>
    public Action<MicrogameSend> Send = _ => { };
    /// <summary>SendPlayArcade @0x140e64a90 (mode 1): the arcade code.</summary>
    public Action<int> PlayArcade = _ => { };
    /// <summary>The running event's id and dance count, and the own player's round (the state's GetRound); null without a context.</summary>
    public Func<(int EventId, int DanceCount)?> Context = () => null;
    /// <summary>The own player is in the couple dance state (0x45) and its round.</summary>
    public Func<int?> Round = () => null;
    /// <summary>GetRandomRange(n, 0).</summary>
    public Func<int, int> Random = n => System.Random.Shared.Next(n);

    readonly int[] dances = { -1, -1, -1 };   // m_dances
    int previous;                              // m_previous
    /// <summary>m_mode.</summary>
    public int Mode { get; private set; }
    /// <summary>m_selected: the picked dance, -1 for none.</summary>
    public int Selected { get; private set; } = -1;
    public bool Shown { get; private set; }
    public IReadOnlyList<int> Dances => dances;
    /// <summary>The dance of the last time-up send (mode 0).</summary>
    public int LastSent { get; private set; } = -1;
    int seconds;    // the arcade popUp's countdown, for a movie that loads after the show

    /// <summary>The Client::Constants offsets +0xc768 / +0xc7c0 (<see cref="MicroGameRpsController.OffsetX"/>).</summary>
    public int OffsetX = ActionTooltipController.DefaultOffsetX, OffsetY = ActionTooltipController.DefaultOffsetY;
    /// <summary>The entity's last place (SetPositionInt).</summary>
    public (int X, int Y) Place { get; private set; }
    bool placed;

    /// <summary>vfunc_15 @0x140e63f70 while the dialog need not hide (the owner hides it otherwise): placed again.</summary>
    public void Process()
    {
        if (Shown) PlaceEntity();
    }

    /// <summary>UpdatePosition @0x140e648d0.</summary>
    void PlaceEntity()
    {
        if (Host?.Entity == null) return;
        var (x, y) = MicroGameRpsController.PlaceOf(Host, OffsetX, OffsetY);
        if (placed && Place == (x, y)) return;
        placed = true;
        Place = (x, y);
        Host.Set(Host.Entity, "x", (double)x);
        Host.Set(Host.Entity, "y", (double)y);
    }

    /// <summary>Show @0x140e641d0.</summary>
    public void Show(int mode, int time)
    {
        Shown = true;
        PlaceEntity();
        Mode = mode;
        seconds = time;
        if (mode == 0) ShowMicroGame();
        else ShowArcade(time);
    }

    /// <summary>FUN_140e64270 (mode 0): a shuffle of the event's dances, the first three shown; the dance of the last round stays among
    /// them (put in a random slot when the shuffle dropped it).</summary>
    void ShowMicroGame()
    {
        int n = Context()?.DanceCount ?? 0;
        var all = new List<int>();
        for (int i = 0; i < n; i++) all.Add(i);
        for (int i = all.Count - 1; i > 0; i--) { int j = Random(i + 1); (all[i], all[j]) = (all[j], all[i]); }
        for (int i = 0; i < 3; i++) dances[i] = i < all.Count ? all[i] : -1;
        if (n > 0 && Array.IndexOf(dances, previous) < 0) dances[Random(3)] = previous;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "popUp", dances[0], dances[1], dances[2], MicroGameSeconds);
        previous = 0;
    }

    /// <summary>SetPrevious (StateMicroGameCoupleDance's PlayStage: the stage's dance before the show): that dance is among the next
    /// three shown.</summary>
    public void SetPrevious(int dance) => previous = dance;

    /// <summary>FUN_140e64590 (mode 1): the dances 1, 2, 3.</summary>
    void ShowArcade(int time)
    {
        dances[0] = 1; dances[1] = 2; dances[2] = 3;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "popUp", dances[0], dances[1], dances[2], time);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 (@0x140e63fe0, uimicrogamecoupledance.cpp:899): the host unloads the movie.</summary>
    public Action UnloadMovie;

    /// <summary>Hide @0x140e646e0: only while shown (FUN_141986d30), the movie's hide, the dances and the pick cleared.</summary>
    public void Hide()
    {
        if (!Shown) return;
        Shown = false;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "hide");
        for (int i = 0; i < 3; i++) dances[i] = -1;
        Selected = -1;
    }

    /// <summary>vfunc_3 (@0x140e63fe0, uimicrogamecoupledance.cpp:899): Hide and unload on field leave (uiservice.cpp:894).</summary>
    public void Unload()
    {
        Hide();
        UnloadMovie?.Invoke();
    }

    /// <summary>OnLoadComplete: a popUp that came before the movie is applied again.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        placed = false;     // another movie
        if (!Shown || Host?.Entity == null) return;
        PlaceEntity();
        Host.Invoke(Host.Entity, "popUp", dances[0], dances[1], dances[2], Mode == 0 ? MicroGameSeconds : seconds);
    }

    /// <summary>SelectDance: the pick is kept only when it is one of the three shown.</summary>
    public void SelectDance(int dance)
    {
        if (Array.IndexOf(dances, dance) >= 0) Selected = dance;
    }

    /// <summary>SendDanceSelection @0x140e64c00: needs the event; a pick out of range is replaced by a random one of the three (the
    /// movie's selectBtnByDanceIndex shows it) before the state check; then, only in state 0x45, sub 0x15 + the event id + the round +
    /// the dance.</summary>
    public void SendDanceSelection()
    {
        var ctx = Context();
        if (ctx == null) return;
        if (Selected < 0 || Selected >= ctx.Value.DanceCount)
        {
            Selected = dances[Random(3)];
            if (Host?.Entity != null) Host.Invoke(Host.Entity, "selectBtnByDanceIndex", Selected);
        }
        if (Round() is not { } round) return;
        LastSent = Selected;
        Send(new DanceSelect(ctx.Value.EventId, (byte)round, (short)Selected));
    }

    /// <summary>vfunc_28 @0x140e64060.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "onSelectDance", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 })
            {
                int dance = Rt.ToInt32(args[0]);
                if (Mode == 0) SelectDance(dance);
                else SendPlayArcade(dance);
            }
            return true;
        }
        if (string.Equals(name, "onSelectTimeUp", StringComparison.OrdinalIgnoreCase))
        {
            if (Mode == 0) SendDanceSelection();
            return true;
        }
        if (string.Equals(name, "onRandChat", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>SendPlayArcade @0x140e64a90: the dance's slot among the three shown (none: nothing), then its arcade code.</summary>
    void SendPlayArcade(int dance)
    {
        int slot = Array.IndexOf(dances, dance);
        if (slot < 0) return;
        UiSound.Play(ArcadeClickSound);            // uimicrogamecoupledance.cpp:1001
        PlayArcade(ArcadeCode(slot));
    }

    public const string ArcadeClickSound = "System_PinkBeans_Arcade_Click_01";

    /// <summary>SendPlayArcade's code: 2 for the dance slot 0, 1 for slot 1, 3 for slot 2.</summary>
    public static int ArcadeCode(int slot) => slot switch { 0 => 2, 1 => 1, _ => 3 };
}
