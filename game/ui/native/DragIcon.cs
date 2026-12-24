using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The picture of a slot under the mouse while the slot is dragged, its middle at the mouse.</summary>
public sealed partial class DragIcon : Node2D, INativeContent
{
    public DragIcon(BagSlotLook look, Func<string, Texture2D> image)
    {
        Name = "DragIcon";
        if (look.Icon is not { Length: > 0 } path || image(path) is not { } icon) return;
        AddChild(new Sprite2D { Texture = icon, Scale = new Vector2((float)look.IconSize, (float)look.IconSize) / icon.GetSize() });
    }

    public Node2D ContentOf(AsDisplayObject o) => null;
    public bool ForMouseOnly(AsDisplayObject o) => false;
    public void TextChanged() { }
}
