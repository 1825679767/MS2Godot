using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Model;

namespace Ms2.Ui.Hud;

// The player's own pins on the minimap (ours): marks of a layer of their own, which only the engine's minimap has.
public sealed partial class MinimapController
{
    /// <summary>The icon and the layer of the player's own pins; the picture is ours.</summary>
    public const string PinIcon = "own_pin";

    /// <summary>The pins of this map.</summary>
    public Func<IReadOnlyList<MapPin>> Pins;
    /// <summary>The player clicked a pin.</summary>
    public Action<MapPin> PinOpened;
    /// <summary>The player asked for a pin at a place of the field.</summary>
    public Action<Vec3> PinAsked;

    readonly List<AsObject> pinClips = new();

    /// <summary>Whether a press on the picture can set a pin.</summary>
    internal bool TakesPins => native != null && fieldLoaded && Pins != null && PinAsked != null && Viewport != null && LocalPlayer != null;

    /// <summary>Whether a place of the field is on this minimap's picture.</summary>
    public bool CanPin(Vec3 at) => native != null && fieldLoaded && WorldToMinimap(at, out _, out _);

    /// <summary>The player's pins were changed: the ones on the picture are made again.</summary>
    public void PinsChanged()
    {
        if (native == null || !fieldLoaded) return;
        RemovePins();
        BuildPins();
    }

    void RemovePins()
    {
        foreach (var clip in pinClips) Host.Invoke("removeEntity", clip);
        pinClips.Clear();
    }

    void BuildPins()
    {
        if (native == null || Pins?.Invoke() is not { } pins) return;
        foreach (var pin in pins)
        {
            var clip = Create(PinIcon, "", PinIcon, pin.Name, false, false, false, pin.At, true, 1,
                a => OnUserFunction(a, () => BuildTooltip(Host.Obj(), pin.Name), () => PinOpened?.Invoke(pin)));
            if (clip != null) pinClips.Add(clip);
        }
    }

    /// <summary>A shift+click at a point of the picture asks for a pin there, as high as the player stands.</summary>
    internal void AskPin(double x, double y)
    {
        if (TakesPins && MinimapToWorld(x, y, LocalPlayer().Pos.Z) is { } at) PinAsked(at);
    }

    /// <summary>The place of a height that <see cref="WorldToMinimap"/> puts at a point of the picture; null when there is none.</summary>
    Vec3? MinimapToWorld(double x, double y, double z)
    {
        if (Viewport is not { } v || viewScale <= 0) return null;
        WorldToMinimap(v.CamPos, out _, out _);     // brings the camera's axes up to date
        var (right, up) = (axesRight, axesUp);
        double a = (x / viewScale + v.ImgLeft) / (v.ScrRight - v.ScrLeft) * (v.FrRight - v.FrLeft) + v.FrLeft;
        double b = v.FrBottom + (1 - (y / viewScale + v.ImgTop) / (v.ScrBottom - v.ScrTop)) * (v.FrTop - v.FrBottom);
        double dz = z - v.CamPos.Z, det = right.X * up.Y - right.Y * up.X;
        if (Math.Abs(det) < 1e-9) return null;
        a -= right.Z * dz;
        b -= up.Z * dz;
        var at = new Vec3(v.CamPos.X + (a * up.Y - b * right.Y) / det, v.CamPos.Y + (right.X * b - up.X * a) / det, z);
        return WorldToMinimap(at, out _, out _) ? at : null;
    }
}
