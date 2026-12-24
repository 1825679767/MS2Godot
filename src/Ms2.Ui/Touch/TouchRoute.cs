namespace Ms2.Ui.Touch;

/// <summary>Whose a finger is, decided once where it lands.</summary>
public enum TouchOwner : byte
{
    None,
    /// <summary>The touch controls': a button, the stick, the camera, a tap on the field.</summary>
    Controls,
    /// <summary>A window's or a HUD piece's: it acts as the mouse there.</summary>
    Ui,
    /// <summary>On a HUD piece where the stick may start: a drag is the stick, a tap is the piece's click.</summary>
    Either,
    /// <summary>On the chat's lines: a drag scrolls them, a tap is a click there.</summary>
    Scroll,
    /// <summary>The action key's of a game that is played with that key alone: held while the finger is down, wherever it is.</summary>
    Action,
    /// <summary>On a piece the compact controls draw or fold themselves (the menu's icon, the small map, the health globe): a tap
    /// is its own, a drag is the controls'.</summary>
    Own,
    /// <summary>Nobody's: it only brings the controls back that a key had put away.</summary>
    Wakes,
}

/// <summary>What of the pieces that never give a finger to the stick lies under it: something to tap (the chat window, the quests of the
/// tracker) or the chat's lines.</summary>
public enum TouchPiece : byte { None, Taps, Lines }

/// <summary>Port extension, not in the client: which of the touch controls and the client's own movies gets a finger.</summary>
public static class TouchRoute
{
    /// <summary>A movie layer (<see cref="CommonDepth"/>) with windows, which get a finger before the controls; the other layers
    /// are the HUD's own pieces, notices and tips.</summary>
    public static bool IsWindow(int layer) =>
        layer == CommonDepth.Scene || (layer >= CommonDepth.Dialog && layer is not (CommonDepth.HeadUpDisplay or CommonDepth.SystemText
            or CommonDepth.Tooltip or CommonDepth.TopLayerNotify or CommonDepth.MassiveEvent));

    /// <summary>The layer a movie counts as for a finger. The chat, the minimap and the like are always on and open again with every
    /// field, but the client loads them in the windows' layer: they are HUD pieces here. So are an npc's side popup and the notice
    /// while the connection comes back, which come by themselves in the layer above: they must not take the stick from a finger.</summary>
    public static int LayerOf(int layer, bool standing, bool hudPiece = false) =>
        standing && layer == CommonDepth.Dialog || hudPiece && layer == CommonDepth.PopupDialog ? CommonDepth.BuiltinDialog : layer;

    /// <param name="topLayer">The topmost movie's layer under the finger, -1 with none.</param>
    /// <param name="control">An engine control (a text field, a native window) lies under it.</param>
    /// <param name="button">A shown button of the controls lies under it.</param>
    /// <param name="stick">The stick can start there and no finger is on it.</param>
    /// <param name="piece">Something to tap or the chat's lines under it.</param>
    /// <param name="action">A game in the popups' layer waits for the action key alone.</param>
    /// <param name="own">A piece of the compact controls' own lies there.</param>
    public static TouchOwner Of(int topLayer, bool control, bool button, bool stick, TouchPiece piece = TouchPiece.None, bool action = false, bool own = false)
    {
        if (action && !control && (topLayer <= CommonDepth.PopupDialog || !IsWindow(topLayer))) return TouchOwner.Action;
        if (control || IsWindow(topLayer)) return TouchOwner.Ui;
        if (own && !button) return TouchOwner.Own;
        if (topLayer < 0 || button) return TouchOwner.Controls;
        if (piece != TouchPiece.None) return piece == TouchPiece.Lines ? TouchOwner.Scroll : TouchOwner.Ui;
        return stick ? TouchOwner.Either : TouchOwner.Ui;
    }

    /// <summary>The monster a tap on the field marks, 0 for none (the mark goes and the tap is a click): the one whose body is under
    /// the finger, else what a click there picks (an npc, a portal, an object), else the nearest one beside the finger.</summary>
    public static int Marked(int under, int beside, bool clickPicks) => under != 0 ? under : clickPicks ? 0 : beside;

    /// <summary>A tap on another player opens its menu, which takes the move and skill keys: not in a fight, and not while another finger
    /// steers, aims or turns the camera.</summary>
    public static bool TapMayOpenMenu(bool fight, bool otherFinger) => !fight && !otherFinger;

    /// <summary>The player whose menu a held finger opens: the one a tap there means, before the one whose body the finger's ray
    /// <paramref name="met"/>. 0 for no other player, whom one's own figure is too.</summary>
    public static int Held(int met, int tapped) => tapped != 0 ? tapped : met;

    /// <summary>How far a tap is from a standing figure, from its feet to its head on the screen; 0 or less on it. A figure is taken to be
    /// a bit more than half as wide as it is high.</summary>
    public static float Beside(System.Numerics.Vector2 at, System.Numerics.Vector2 foot, System.Numerics.Vector2 head)
    {
        var up = head - foot;
        float high = up.Length();
        float t = high > 0f ? Math.Clamp(System.Numerics.Vector2.Dot(at - foot, up) / (high * high), 0f, 1f) : 0f;
        return System.Numerics.Vector2.Distance(at, foot + up * t) - high * 0.3f;
    }
}

/// <summary>Which player a tap in the world means: the figure it is deepest in or nearest to, within a distance. The own figure counts too,
/// as 0: where that is nearest the tap means nobody.</summary>
public struct PlayerTap(System.Numerics.Vector2 at, float within)
{
    float best = within;
    public int Id { get; private set; }

    /// <param name="unseen">The screen does not show the player: a tap must not tell that it is there.</param>
    public void Add(int id, System.Numerics.Vector2 foot, System.Numerics.Vector2 head, bool unseen = false)
    {
        if (unseen) return;
        float d = TouchRoute.Beside(at, foot, head);
        if (d < best) (best, Id) = (d, id);
    }
}
