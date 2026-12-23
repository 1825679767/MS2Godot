using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>The npc portraits the talk's picture checks show. The first of the data have next to no colour of their own, and one who
/// speaks and one who listens look the same in them: only a portrait with colour shows which of the two is greyed.</summary>
sealed class TalkPortraits
{
    /// <summary>The mean difference between a pixel's strongest and weakest part, 0 to 1, from which a portrait counts as coloured.</summary>
    public const double Coloured = 0.15;

    /// <summary>A maid of the highest level, for the line a talk's gift ends with.</summary>
    public static readonly Ms2.Net.Packets.MaidRecord Maid = new(0, 0, 77, 0, 0, 0, 0, 0, 0, 0, 10, 0, 0, System.Array.Empty<int>(), Ms2.Net.Packets.MaidProfile.Empty);

    readonly PackSet packs;
    readonly UiAssets assets;
    readonly string folder;

    public TalkPortraits(PackSet packs, UiAssets assets, string folder) => (this.packs, this.assets, this.folder) = (packs, assets, folder);

    /// <summary>The archive's entry of a path as the client writes it, null when it has none.</summary>
    public string EntryOf(string path)
    {
        int at = path.IndexOf("resource/image/", System.StringComparison.OrdinalIgnoreCase);
        return at >= 0 && path[(at + "resource/image/".Length)..].ToLowerInvariant() is var entry && packs.Exists("Resource/Image", entry) ? entry : null;
    }

    public Image Picture(string name)
    {
        var image = assets.ImageFileUncached(EntryOf(folder + name + ".dds"))?.GetImage();
        if (image != null && image.IsCompressed()) image.Decompress();
        return image;
    }

    public static double Colour(Color c) => System.Math.Max(c.R, System.Math.Max(c.G, c.B)) - System.Math.Min(c.R, System.Math.Min(c.G, c.B));

    /// <summary>The pixels that hide what is behind them, every fourth of each fourth row.</summary>
    public static IEnumerable<(int X, int Y)> Solid(Image picture, int rows)
    {
        for (int y = 0; y < System.Math.Min(rows, picture.GetHeight()); y += 4)
            for (int x = 0; x < picture.GetWidth(); x += 4)
                if (picture.GetPixel(x, y).A > 0.99f) yield return (x, y);
    }

    /// <summary>The first two portraits of the scripts that have colour, in the order of the npcs.</summary>
    public List<string> Two(NpcScriptTable scripts)
    {
        var two = new List<string>();
        int grey = 0;
        foreach (string name in scripts.AllNpcs().OrderBy(n => n.Id).SelectMany(n => n.Scripts).SelectMany(s => s.Contents).SelectMany(c => new[] { c.LeftIllust, c.RightIllust, c.Illust })
            .Where(n => !string.IsNullOrEmpty(n) && EntryOf(folder + n + ".dds") != null).Distinct())
        {
            using var picture = Picture(name);
            if (picture == null) continue;
            double colour = Solid(picture, int.MaxValue).Select(p => Colour(picture.GetPixel(p.X, p.Y))).DefaultIfEmpty().Average();
            GD.Print($"talk portrait {name}: colour {colour:0.000}{(colour < Coloured ? ", passed over" : "")}");
            if (colour < Coloured) { grey++; continue; }
            two.Add(name);
            if (two.Count == 2) break;
        }
        GD.Print($"talk portraits: {string.Join(", ", two)} after {grey} with little colour");
        return two;
    }
}
