using System.Text.Json.Nodes;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>
/// Draws the lines of a reward list (<see cref="RewardRows"/>) into any natively drawn window: the number or text in its kind's
/// colour, then its picture. The item slots are the window's own (<see cref="NativeWindowCanvas.DrawSlotLook"/> at
/// <see cref="RewardRows.SlotPlace"/>), since each window keeps their pictures and lights.
/// </summary>
public sealed class RewardPainter
{
    internal const string Exp = "qd_label_exp", Meso = "qd_label_meso", Coin = "qd_label_karma";
    internal const string ExpColor = "#8bdc26", MesoColor = "#ffb400", CoinColor = "#ffffff";
    const string MesoIcon = "export_icon_meso", KarmaIcon = "export_icon_karma", LuIcon = "export_icon_lu", FundIcon = "export_icon_guild_fund";
    /// <summary>From the end of a number to its picture.</summary>
    const float IconGap = 5;
    static readonly Color FameColor = Color.Color8(0x5D, 0xE6, 0xFF);

    readonly NativeWindowCanvas canvas;
    readonly PictureText exp, meso, coin;
    readonly float grown;

    /// <param name="grown">How much larger than the quest journal's the texts and pictures are; the rows' heights are set to match.</param>
    public RewardPainter(NativeWindowCanvas canvas, float grown = 1)
    {
        (this.canvas, this.grown) = (canvas, grown);
        exp = Field(Exp, ExpColor);
        meso = Field(Meso, MesoColor);
        coin = Field(Coin, CoinColor);
    }

    /// <summary>The pictures it draws, for a window's preparation.</summary>
    public static void Ask(NativePictures p)
    {
        foreach (string s in new[] { MesoIcon, KarmaIcon, LuIcon }) p.Get(s);
        foreach (string s in new[] { Exp, Meso, Coin }) if (p.Has(s)) p.Get(s);
    }

    PictureText Field(string symbol, string color)
    {
        var t = FieldOf(canvas.pics, symbol, color);
        return grown == 1 ? t : t with { Style = t.Style.Sized(grown), Rect = new Rect2(t.Rect.Position, t.Rect.Size * grown) };
    }

    /// <summary>The field of a line: the quest journal's own where the window's movie has it, else one of the same format.</summary>
    internal static PictureText FieldOf(NativePictures pics, string symbol, string color) =>
        pics.Has(symbol) && pics.Get(symbol).Texts is { Count: > 0 } own ? own[0] : new PictureText("textField", new Rect2(0, 0, 320, 26), new Vector2(-2, -2), Vector2.One,
            // the numbers are doubles, as a layout's are: a style cannot read a whole number of the code's
            new PaintStyle(new JsonObject { ["fontClass"] = "$Font_SD_Neo_3", ["size"] = 18.0, ["color"] = color, ["align"] = "left", ["leading"] = 2.0, ["multiline"] = false },
                new JsonArray(new JsonObject { ["type"] = "dropShadow", ["color"] = "#000000", ["blurX"] = 1.0, ["blurY"] = 1.0, ["angle"] = 1.571, ["distance"] = 1.0, ["strength"] = 6.0 })), "");

    /// <summary>Draws the lines with the list's corner at <paramref name="at"/>.</summary>
    public void Draw(DrawLayer l, RewardRows rows, Vector2 at)
    {
        foreach (var line in rows.Lines)
        {
            var place = at + new Vector2(0, (float)line.Y);
            switch (line.Kind)
            {
                case RewardKind.Exp or RewardKind.GuildExp: canvas.DrawText(l, exp, line.Text, place, whole: true); break;
                case RewardKind.Fame: canvas.DrawText(l, exp, line.Text, place, FameColor, true); break;
                case RewardKind.Meso: Number(l, meso, line.Text, MesoIcon, place); break;
                case RewardKind.Karma: Number(l, coin, line.Text, KarmaIcon, place); break;
                case RewardKind.Lu: Number(l, coin, line.Text, LuIcon, place); break;
                case RewardKind.GuildFund:
                    // its picture is a letter of the text in the original
                    canvas.DrawBlock(l, meso, canvas.BlockOf(meso, $"{line.Text}<font size='10'> </font><img src='{FundIcon}' vspace='-4' />"), place);
                    break;
            }
        }
    }

    void Number(DrawLayer l, PictureText t, string number, string icon, Vector2 at)
    {
        canvas.DrawText(l, t, number, at, whole: true);
        var place = grown == 1 ? Transform2D.Identity : new Transform2D(new Vector2(grown, 0), new Vector2(0, grown), Vector2.Zero);
        NativeWindowCanvas.DrawPicture(l, canvas.pics.Get(icon, 0, place), at + new Vector2(canvas.TextWidth(t, number) + IconGap * grown, 0));
    }
}
