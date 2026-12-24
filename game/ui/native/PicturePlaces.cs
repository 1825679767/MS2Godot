using Ms2.Ui.Hud;

namespace Ms2Godot.Ui.Native;

/// <summary>The places of a movie file's parts for a state that asks where they stand, read from the file its pictures come from.</summary>
public sealed class PicturePlaces(NativePictures pics) : IPartPlaces
{
    public PartPlace? At(string symbol, string part, int frame) =>
        pics.PlaceAt(symbol, part, frame) is var (at, alpha) ? new PartPlace(at.Origin.X, at.Origin.Y, at.X.X, at.Y.Y, alpha) : null;

    public int Frames(string symbol) => pics.Has(symbol) ? pics.Timeline(symbol).Frames : 0;
}
