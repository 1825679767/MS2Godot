using Ms2.Avm2;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMicroGameRps (client/ms2/uimicrogamerps.cpp, UI id 0x4f60, type name "MicroGameRps", movie uimicrogamerps): the rock paper
/// scissors card pick with its countdown bar. A HUD part (UIHeadUpDisplay's, not a dialog); the ctor sets m_nCard = -1. PopUp
/// @0x140e66330 places the dialog and calls the movie's popUp, Hide @0x140e663b0 its hide. The movie's three buttons call
/// onSelectCard(card), the bar's end onSelectTimeUp (the pick goes out, a random one when none was made, GetRandomRange(3, 0)), and
/// a progress step onRandChat (the own player's random chat line while the round runs).
/// onRandChat ends in the own PC state's FUN_140b877c0 (the owner's <see cref="RandChat"/>).
/// The place (FUN_140e664a0, from PopUp and from vfunc_15 while the own PC is in state 0x3c) is the stage centre plus the action
/// tooltip's two Client::Constants offsets, the Y one less 0x32.
/// </summary>
public sealed class MicroGameRpsController : UiController
{
    public const int UiId = 0x4f60;
    public const string Name = "MicroGameRps";

    public override string Movie => "uimicrogamerps";
    public override string TypeName => Name;
    protected override string EntityMethod => "popUp";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.ActionGuide;   // m_2c = 9 (uimicrogamerps.cpp:870)

    /// <summary>The micro game send (SendOp 0xA8).</summary>
    public Action<MicrogameSend> Send = _ => { };
    /// <summary>GetRandomRange(3, 0).</summary>
    public Func<int> RandomCard = () => Random.Shared.Next(3);
    /// <summary>OnRandChat: the own PC state's FUN_140b877c0 (a random play line to chat 0x17).</summary>
    public Action RandChat = () => { };

    /// <summary>m_nCard: the picked card, -1 for none.</summary>
    public int Card { get; private set; } = -1;
    public bool Shown { get; private set; }
    /// <summary>The card the last time-up sent.</summary>
    public int LastSent { get; private set; } = -1;

    /// <summary>The Client::Constants offsets FUN_140e664a0 adds to the stage centre (+0xc768 / +0xc7c0, the action tooltip's
    /// <see cref="ActionTooltipController.OffsetXKey"/> and <see cref="ActionTooltipController.OffsetYKey"/>).</summary>
    public int OffsetX = ActionTooltipController.DefaultOffsetX, OffsetY = ActionTooltipController.DefaultOffsetY;
    /// <summary>FUN_140e664a0's Y: the second offset less 0x32.</summary>
    public const int RaiseY = 0x32;
    /// <summary>The entity's last place (SetPositionInt).</summary>
    public (int X, int Y) Place { get; private set; }
    bool placed;

    /// <summary>The place of both pick dialogs (FUN_140e664a0, UIMicroGameCoupleDance::UpdatePosition @0x140e648d0): the stage's half
    /// size plus the two offsets, each sum cut to an int.</summary>
    internal static (int X, int Y) PlaceOf(UiHost host, int offsetX, int offsetY) =>
        ((int)((float)host.Player.StageW * 0.5f + offsetX), (int)((float)host.Player.StageH * 0.5f + (offsetY - RaiseY)));

    /// <summary>PopUp @0x140e66330 (the round's start): no card yet, placed, the movie's popUp.</summary>
    public void PopUp()
    {
        Card = -1;
        Shown = true;
        if (Host?.Entity == null) return;
        PlaceEntity();
        Host.Invoke(Host.Entity, "popUp");
    }

    /// <summary>vfunc_15 @0x140e66110 while the own PC is in state 0x3c (the owner hides the dialog otherwise): placed again.</summary>
    public void Process()
    {
        if (Shown) PlaceEntity();
    }

    /// <summary>FUN_140e664a0: the stage's half size plus the two offsets, SetPositionInt.</summary>
    void PlaceEntity()
    {
        if (Host?.Entity == null) return;
        var (x, y) = PlaceOf(Host, OffsetX, OffsetY);
        if (placed && Place == (x, y)) return;
        placed = true;
        Place = (x, y);
        Host.Set(Host.Entity, "x", (double)x);
        Host.Set(Host.Entity, "y", (double)y);
    }

    /// <summary>UIHeadUpDisplay::vfunc_3 (@0x140e66180, uimicrogamerps.cpp:906): the host unloads the movie.</summary>
    public Action UnloadMovie;

    /// <summary>Hide @0x140e663b0.</summary>
    public void Hide()
    {
        if (!Shown) return;
        Shown = false;
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "hide");
    }

    /// <summary>vfunc_3 (@0x140e66180, uimicrogamerps.cpp:906-910): Hide and unload on field leave (uiservice.cpp:893).</summary>
    public void Unload()
    {
        Hide();
        UnloadMovie?.Invoke();
    }

    /// <summary>OnLoadComplete: a pop up that came before the movie is applied.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        placed = false;     // another movie
        if (!Shown || Host?.Entity == null) return;
        PlaceEntity();
        Host.Invoke(Host.Entity, "popUp");
    }

    /// <summary>vfunc_28 @0x140e66080: onSelectCard, onSelectTimeUp, onRandChat.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        if (string.Equals(name, "onSelectCard", StringComparison.OrdinalIgnoreCase))
        {
            if (args is { Length: > 0 }) Card = Rt.ToInt32(args[0]);
            return true;
        }
        if (string.Equals(name, "onSelectTimeUp", StringComparison.OrdinalIgnoreCase))
        {
            SendPick();
            return true;
        }
        if (string.Equals(name, "onRandChat", StringComparison.OrdinalIgnoreCase))
        {
            RandChat();
            return true;
        }
        return false;
    }

    /// <summary>SendMicrogame: sub 7 and the card; a round without a pick sends a random one.</summary>
    void SendPick()
    {
        if (Card == -1) Card = RandomCard();
        LastSent = Card;
        Send(new RpsPlayCard(Card));
    }
}
