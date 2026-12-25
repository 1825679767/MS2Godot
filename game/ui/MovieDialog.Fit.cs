using System.Collections.Generic;
using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2.Ui.Shop;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>Port extension, not in the client: a movie drawn larger and elsewhere than the client puts it, for a touch screen
/// (<see cref="PhoneWindows"/>). The movie keeps its stage and its own place on it; without a fit nothing here acts.</summary>
public partial class MovieDialog
{
    /// <summary>The movies of the game's own stage in the tree (<see cref="OwnMovie"/> ones are not), in the order they entered.</summary>
    internal static readonly List<MovieDialog> Open = new();

    /// <summary><see cref="PhoneWindows"/>' own data of this movie.</summary>
    internal PhoneWindows.Info Phone;

    /// <summary>The scene that made the movie fits it: <see cref="PhoneWindows"/> leaves its place alone.</summary>
    internal bool PlacedByOwner;

    FitPlace? fit;
    float pcScale, stageScale;
    (float X, float Width) clientPart;
    Vector2 pcOrigin;
    ColorRect dim;

    const float DimAlpha = 0.55f;

    /// <summary>The scale and the pixel of the stage's origin with no fit.</summary>
    internal FitPlace PcPlace => new(pcScale, pcOrigin.X, pcOrigin.Y);

    internal FitPlace? Fitted => fit;

    /// <summary>The window is drawn by the game itself, not by its movie.</summary>
    internal bool IsNative => native != null;

    /// <summary>The window is made for a phone and finds its own place, or shows nothing: it is not drawn larger.</summary>
    internal bool PlacesItself => native is PhoneWindowHost or PhoneWornHost or PhoneShopBagHost or MessageBoxWindowHost { Window.Phone: not null };

    /// <summary>A question drawn for a phone that waits for its answer: everything behind it is darkened, as behind the movie's. The one
    /// that is a scene brings its own dark, and one that does not wait leaves the game as it is.</summary>
    internal bool AsksOverDark => native is MessageBoxWindowHost { Window: { Phone: not null, Box.Modal: true, Layout: { Staged: false } } };

    /// <summary>What is shown: another box in the same movie or in the same drawn window is another window.</summary>
    internal object Page => native is MessageBoxWindowHost box ? box.Window.Box : Host.Controller.ShownPart;

    /// <summary>The phone window it shows, null for any other form.</summary>
    internal PhoneWindow PhonePage => (native as PhoneWindowHost)?.Shown;

    /// <summary>One of them that darkens the whole screen behind it.</summary>
    internal bool TakesScreen => native is PhoneWindowHost { Shown.Dims: true };

    /// <summary>The units of <paramref name="c"/>'s stage to a pixel; <paramref name="scale"/> is the client's own scale.</summary>
    internal static float UnitsPerPixel(UiController c, float scale)
    {
        foreach (var m in Open) if (m.fit is { } p && m.Host?.Controller == c) return 1f / p.Scale;
        return scale > 0 ? 1f / scale : 1f;
    }

    /// <summary>The stage's own scale of <see cref="SetStageScale"/>, 0 for the client's.</summary>
    internal float StageScale => stageScale;

    /// <summary><see cref="UiScale.ClientSize"/> as the movie <paramref name="of"/> has it: with its own stage scale, and only its part
    /// of the screen (<see cref="SetClientPart"/>).</summary>
    internal static (int Width, int Height, double MovieScale) ClientSize(Window window, MovieDialog of)
    {
        var client = UiScale.ClientSize(window);
        if (of == null) return client;
        return (of.clientPart.Width > 0f ? (int)of.clientPart.Width : client.Width, client.Height,
            of.stageScale > 0f ? 1.0 / of.stageScale : client.MovieScale);
    }

    /// <summary>The pixels left of the movie's part of the screen.</summary>
    internal float ClientLeft => clientPart.X;

    /// <summary>The part of the screen's width the movie is told of as the client's, nothing for all of it.</summary>
    internal void SetClientPart((float X, float Width) part)
    {
        if (released || clientPart == part) return;
        clientPart = part;
        Relayout(window);
    }

    float MovieScale(Vector2 lw) => stageScale > 0f ? stageScale : Scale(lw);

    Vector2 MovieStage(Vector2 lw) => UiScale.MovieStageAt(lw, MovieScale(lw));

    /// <summary>Draws the movie at <paramref name="at"/>, or where the client has it.</summary>
    internal void FitTo(FitPlace? at)
    {
        if (released || fit == at) return;
        fit = at;
        Place(window);
    }

    /// <summary>A stage of its own scale (a full screen gets a smaller stage), 0 for the client's.</summary>
    internal void SetStageScale(float scale)
    {
        if (released || stageScale == scale) return;
        stageScale = scale;
        Relayout(window);
    }

    /// <summary>Darkens what lies behind the movie; the rectangle takes no input.</summary>
    internal void SetDim(bool on)
    {
        if (released) return;
        if (dim == null)
        {
            if (!on) return;
            dim = new ColorRect { Color = new Color(0f, 0f, 0f, DimAlpha), MouseFilter = Control.MouseFilterEnum.Ignore, Name = "Dim" };
            AddChild(dim);
            MoveChild(dim, 0);
        }
        if (dim.Visible != on) dim.Visible = on;
        if (!on || !IsInsideTree()) return;
        var inv = GetGlobalTransformWithCanvas().AffineInverse();
        var size = GetViewportRect().Size;
        dim.Position = inv * Vector2.Zero;
        dim.Size = inv * size - inv * Vector2.Zero;
    }

    /// <summary>What a finger finds at a point of the stage.</summary>
    internal WindowLook LookAt(double x, double y) =>
        native != null ? native.Look(x, y) : WindowTargets.At(Player, Host.Controller.ShownPart, Host.Controller.Movie, x, y);

    internal bool Dimmed => dim is { Visible: true };
}
