using System.Text.Json.Nodes;
using Ms2.Avm2.Flash;
using Ms2.Ui.Touch;

namespace Ms2.Ui.Hud;

/// <summary>The small friend window drawn by the engine (<see cref="NativeWindowHost"/>), over <see cref="CommunityQueryController"/>.</summary>
public sealed partial class CommunityQueryWindowHost : NativeWindowHost
{
    public readonly CommunityQueryWindow Window;

    readonly CommunityQueryController controller;

    public CommunityQueryWindowHost(CommunityQueryController controller, bool homeBlocks) : this(controller, new CommunityQueryWindow(homeBlocks)) { }

    CommunityQueryWindowHost(CommunityQueryController controller, CommunityQueryWindow window)
        : base(controller.Movie, window, ChatWindowHost.StageWidth, ChatWindowHost.StageHeight)
    {
        this.controller = controller;
        Window = window;
        window.Model.Report = (name, args) => Send(name, args);
        window.Model.Opening = Build;
        window.WindowDrag = StartWindowDrag;
        window.WindowDrop = StopWindowDrag;
        window.Resized = Follow;
        controller.Native = window.Model;
    }

    public override void Release()
    {
        if (controller.Native == Window.Model) controller.Native = null;
    }

    protected override (double Width, double Height, double BarWidth, double BarHeight) Sizes =>
        (Window.Panel.W, Window.Panel.H, CommunityQueryWindow.Bar.W, CommunityQueryWindow.Bar.H);

    protected override (double X, double Y, double BarX, double BarY) Places =>
        (Window.Panel.X, Window.Panel.Y, CommunityQueryWindow.Bar.X, CommunityQueryWindow.Bar.Y);

    AsTextField name, memo;

    protected override void Built(AsMovieClip entity)
    {
        var scope = new SymbolScope { Key = Player.Main.Key, Layout = new JsonObject() };
        AsTextField Box(string field, int most, CommunityQueryPart part)
        {
            var f = TextInput(entity, field, TextSize, most);
            // drawn as a text of a movie's layout is: with its shade, and with what is selected
            (f.Symbol, f.Scope) = (new JsonObject { ["text"] = new JsonObject { ["fontClass"] = "$Font_SD_Neo_1", ["size"] = TextSize } }, scope);
            f.antiAliasType = "normal";
            Listen(f, "focusIn", _ => Window.FocusChanged(part, true));
            Listen(f, "focusOut", _ => Window.FocusChanged(part, false));
            Listen(f, "change", _ => Window.MarkAll());
            return f;
        }
        name = Box("m_inputID", CommunityQueryModel.NameMaxChars, CommunityQueryPart.Name);
        memo = Box("m_inputMemo", CommunityQueryModel.MemoMaxChars, CommunityQueryPart.Memo);
        name.ComposingChanged += Window.MarkAll;     // the hint gives way to the letters of an input method
        memo.wordWrap = true;
        Window.Model.TakeFields(Player, name, memo);
        PlaceFields();
    }

    const double TextSize = 15, Margin = 2;   // Margin: of a text field around its text
    const double NameMiddle = 13.5;           // of the name's line, from the top of its box
    double nameLine = 15;

    /// <summary>The texts' sizes as the canvas draws them, the height of the name's line, and the shade under both.</summary>
    public void SetTexts(double nameSize, double lineHeight, double memoSize, double leading, JsonArray shade)
    {
        nameLine = lineHeight;
        foreach (var (f, size) in new[] { (name, nameSize), (memo, memoSize) })
        {
            var format = (AsTextFormat)Player.RT.GetClass("flash.text.TextFormat").Construct();
            (format.size, format.leading) = (size, leading);
            f.defaultTextFormat = format;
            f.setTextFormat(format);
            f.PlaceFilters = shade;
        }
        PlaceFields();
    }

    void PlaceFields()
    {
        var (n, m) = (CommunityQueryWindow.NameBox, Window.MemoBox);
        double high = nameLine + 2 * Margin;
        (name.x, name.y, name.width, name.height) = (n.X + 5, n.Y + NameMiddle - high / 2, n.W - 12, high);
        (memo.x, memo.y, memo.width, memo.height) = (m.X + 5, m.Y + 4, m.W - 12, m.H - 10);
    }

    /// <summary>The window has another height: it grows downwards, and stays on the stage.</summary>
    void Follow()
    {
        if (Entity == null) return;
        Resize();
        PlaceFields();
        double over = Entity.y + Window.Ground.H * Entity.scaleY - Player.StageH;
        if (over > 0) Entity.y = Math.Max(0, Entity.y - over);
    }

    protected override bool BarAt(double x, double y) => Window.HitTest(x, y) == CommunityQueryPart.Bar;

    protected override WindowLook? Finds(double x, double y) => Window.HitTest(x, y) switch
    {
        CommunityQueryPart.None or CommunityQueryPart.Panel or CommunityQueryPart.Bar => new(FingerHit.None, FingerSpot.Plain, 0),
        _ => new(FingerHit.Target, FingerSpot.Plain, 0),
    };

    protected override uint CursorAt(double x, double y) => Window.HitTest(x, y) switch
    {
        CommunityQueryPart.Bar => CursorDelegate.Move,
        CommunityQueryPart.Memo => CursorDelegate.Text,
        CommunityQueryPart.Name when Window.Model.NameTyped => CursorDelegate.Text,
        _ => CursorDelegate.Hand,
    };
}
