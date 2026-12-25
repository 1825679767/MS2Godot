using System.Collections.Generic;
using Godot;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Ui;

/// <summary>
/// Port extension, not in the client: what the compact touch controls draw themselves besides the buttons (HudScene.TouchCompact):
/// the menu's one icon with its mark, and the three lines of help. Both use the pictures and the text formats of the player's own
/// movie files. Each is a canvas item of its own that is drawn only when it changes.
/// </summary>
public sealed partial class TouchCorner : Node2D
{
    const string MenuMovie = "uigamemenudialog", Entry = "UIGameMenuDialog_menu", Icon = "commonresource", IconName = "export_common_menu_",
        MarkEntry = "UIGameMenuDialog_dropdown_menu", TipMovie = "component_v1", Tip = "export_common_tooltip_tooltipText";
    /// <summary>A text field's own corner: two units outside the text's.</summary>
    static readonly Vector2 FieldStart = new(-2f, -2f);
    /// <summary>The help's lines: the size of its text, the step from one to the next and the room round them, in millimetres.</summary>
    const float HelpTextMm = 2.4f, HelpStepMm = 3.6f, HelpRoomMm = 2.2f, HelpEdgeMm = 1.1f, HelpCloseMm = 1.6f;

    readonly UiAssets assets;
    readonly NativeArt art;
    readonly TextPainter text;
    readonly TouchPaint menu, help;
    readonly List<Texture2D> menuPages = new(), helpPages = new();
    /// <summary>The mark in data whose entries have no red circle: its size in the entry's units and its colour, those of the circle.</summary>
    const float DotSize = 21f;
    static readonly Color DotRed = new(0xed1c24ff);
    // where the mark is, in the entry's units from the icon's place
    readonly Rect2 markBox;
    readonly NativeSkin mark;
    readonly Rect2 captionBox;
    readonly PaintStyle caption;
    NativeSkin icon, panel;
    string layer, words;
    Vector2 button;
    bool wantsLook;
    PaintStyle helpStyle;
    string[] lines;
    Rect2 box;
    float mm;

    public TouchCorner(UiAssets assets)
    {
        Name = "TouchCorner";
        (this.assets, art, text) = (assets, new NativeArt(assets), new TextPainter(assets));
        foreach (var p in art.Parts(MenuMovie, MarkEntry))
        {
            if (p.Name == "m_notifyRedCircle" && art.Bake(MenuMovie, MarkEntry + "/" + p.Name) is { } circle)
            {
                (mark, markBox) = (circle, new Rect2(p.Xf.Origin + circle.Origin, circle.Size));
                break;
            }
            // without a circle a dot stands where the entry's count does
            if (p.Name == "m_notifyCount" && art.Bake(MenuMovie, MarkEntry + "/" + p.Name + "/bg") is { } badge)
                markBox = new Rect2(p.Xf.Origin + badge.Rect.GetCenter() - new Vector2(DotSize, DotSize) / 2f, new Vector2(DotSize, DotSize));
        }
        if (art.Bake(MenuMovie, Entry) is { } entry)
            foreach (var t in entry.Texts)
                if (t.Name == "tag") (captionBox, caption) = (t.Rect, new PaintStyle(t.Def, t.Filters));
        AddChild(menu = new TouchPaint("Menu", DrawMenu) { Visible = false });
        AddChild(help = new TouchPaint("Help", DrawHelp) { Visible = false });
    }

    /// <summary>The menu's icon: the picture <paramref name="layerName"/> of the menu's own entries and the words under it.</summary>
    /// <param name="at">Where an entry's origin is, in window pixels, <paramref name="scale"/> pixels to its unit.</param>
    /// <param name="buttonAt">The picture's place in the entry.</param>
    public void ShowMenu(Vector2 at, float scale, Vector2 buttonAt, string layerName, string caption, bool sign)
    {
        if (layer != layerName) icon = string.IsNullOrEmpty(layerName) ? null : art.Bake(Icon, IconName + layerName);
        bool same = menu.Visible && menu.Position == at && menu.Scale.X == scale && button == buttonAt && layer == layerName && words == caption && wantsLook == sign;
        if (same) return;
        (menu.Position, menu.Scale, menu.Visible) = (at, new Vector2(scale, scale), true);
        (button, layer, words, wantsLook) = (buttonAt, layerName, caption, sign);
        menu.QueueRedraw();
    }

    /// <summary>The mark's place on the menu's icon, in the entry's units; empty when the data's entries have no place for one.</summary>
    internal Rect2 MarkBox => markBox.Size == default ? default : new Rect2(button + markBox.Position, markBox.Size);

    public void HideMenu() { if (menu.Visible) menu.Visible = false; }

    void DrawMenu()
    {
        menuPages.Clear();
        icon?.Draw(menu, new Rect2(button + icon.Origin, icon.Size), Colors.White);
        text.Follow(menu);
        // the entries' captions stand at the foot of their fields
        float down = caption == null ? 0f : Mathf.Max(0f, captionBox.Size.Y - 4f - assets.LineRatios(caption.FontClass).Height * caption.Size);
        if (caption != null) text.Draw(menu.GetCanvasItem(), caption, words, new Rect2(captionBox.Position + new Vector2(0f, down), captionBox.Size), FieldStart, Vector2.One, caption.Color, menuPages);
        TextPainter.End();
        if (!wantsLook) return;
        if (mark != null) mark.Draw(menu, MarkBox, Colors.White);
        else if (MarkBox is { Size.X: > 0f } dot) menu.DrawCircle(dot.GetCenter(), dot.Size.X / 2f, DotRed, antialiased: true);
    }

    /// <summary>The size of the help's box round <paramref name="said"/>, in window pixels; none when its panel is not in the data.</summary>
    public Vector2 HelpSize(float pxPerMm, string[] said)
    {
        if (lines == said && mm == pxPerMm) return box.Size;
        if (panel == null)
        {
            panel = art.Bake(TipMovie, Tip + "/m_panel");
            if (art.Bake(TipMovie, Tip) is { } tip)
                foreach (var t in tip.Texts) if (t.Name == "m_textField") helpStyle = new PaintStyle(t.Def, t.Filters);
        }
        if (helpStyle == null) return default;
        (lines, mm) = (said, pxPerMm);
        text.Follow(help);
        float wide = 0f, k = HelpScale;
        foreach (string s in said) wide = Mathf.Max(wide, text.Width(helpStyle, s, k));
        // the closing mark has the end of the first line's height to itself
        box = new Rect2(0f, 0f, Mathf.Ceil(wide + (2f * HelpRoomMm + HelpCloseMm + HelpRoomMm) * mm), Mathf.Ceil((said.Length * HelpStepMm + 2f * HelpEdgeMm) * mm));
        help.QueueRedraw();
        return box.Size;
    }

    /// <summary>The help at <paramref name="at"/>, its upper left corner in window pixels, after <see cref="HelpSize"/>.</summary>
    public void ShowHelp(Vector2 at)
    {
        if (help.Position != at) help.Position = at;
        if (!help.Visible) help.Visible = true;
    }

    public void HideHelp() { if (help.Visible) help.Visible = false; }

    float HelpScale => HelpTextMm * mm / helpStyle.Size;

    void DrawHelp()
    {
        helpPages.Clear();
        panel?.Draw(help, box, Colors.White);
        text.Follow(help);
        float k = HelpScale, room = HelpRoomMm * mm, edge = HelpEdgeMm * mm, step = HelpStepMm * mm;
        for (int i = 0; i < lines.Length; i++)
        {
            // the letters' height is near the size of the text: the line stands in the middle of its step
            var field = new Rect2(room, edge + i * step + (step - helpStyle.Size * 1.2f * k) * .5f - 2f * k, box.Size.X - 3f * room - HelpCloseMm * mm, step);
            text.Draw(help.GetCanvasItem(), helpStyle, lines[i], field, FieldStart, new Vector2(k, k), helpStyle.Color, helpPages);
        }
        TextPainter.End();
        float g = HelpCloseMm * .5f * mm, w = Mathf.Max(1.5f, .3f * mm);
        var c = new Vector2(box.Size.X - room - g, edge + step * .5f);
        help.DrawLine(c + new Vector2(-g, -g), c + new Vector2(g, g), helpStyle.Color, w, true);
        help.DrawLine(c + new Vector2(-g, g), c + new Vector2(g, -g), helpStyle.Color, w, true);
    }
}
