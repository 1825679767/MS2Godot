using Godot;
using Ms2.Ui;

namespace Ms2Godot.Ui;

/// <summary>
/// The game's one set of <see cref="CommonDepth"/> layers. The client loads every movie into a layer sprite of one shell
/// movie; here each movie has its own canvas layer, which is drawn only while its CommonDepth layer is visible.
/// </summary>
public static class MovieLayerHost
{
    public static readonly MovieLayers Layers = new();

    /// <summary>
    /// The canvas layer a world movie of CommonDepth layer <paramref name="depth"/> (DamageEffect 1 .. Damage 8) is drawn in.
    /// The client's layer sprites stack in CommonDepth order (CommonDepth.addLayer), so a chat balloon (7) draws over a
    /// name tag (2) and damage numbers (8) draw over chat balloons (7). Godot draws canvas layers by their layer number and,
    /// on a tie, by each node's index in its own parent, so world movies added by different parents (the live name tags under
    /// the field, the npc balloons under its contents) tied on one number in no set order. Each CommonDepth group gets its own
    /// canvas layer under the HUD's (9 and up, HudScene.screenMaskLayer) and over the full-screen effects'
    /// (<see cref="World.ScreenMaskEffectNode.Layer"/> and <see cref="World.ScreenPassNode"/>, below 0): DamageEffect 1, NameTag 3, HpBar 4, Emoticon 5,
    /// DropIcon/Monologue 6, ChatBalloon 7, Damage 8.
    /// </summary>
    public static int WorldCanvasLayer(int depth) => depth switch
    {
        <= CommonDepth.DamageEffect => 1,
        CommonDepth.NameTag => 3,
        CommonDepth.HpBar => 4,
        CommonDepth.Emoticon => 5,
        < CommonDepth.ChatBalloon => 6,
        CommonDepth.ChatBalloon => 7,
        _ => 8,
    };

    /// <summary>Draws <paramref name="node"/> only while CommonDepth layer <paramref name="layer"/> is visible, from the
    /// time it enters the tree until it leaves it.</summary>
    public static void Bind(CanvasLayer node, int layer)
    {
        void Apply(int l, bool on) { if (l == layer) node.Visible = on; }
        node.TreeEntered += () => { node.Visible = Layers.IsVisible(layer); Layers.Changed += Apply; };
        node.TreeExited += () => Layers.Changed -= Apply;
    }
}
