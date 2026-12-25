using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>--part names: every field's name in every language of the data, at both text sizes, in the place it has on the map. A name
/// without room is written smaller; the check lists the smallest and fails when one is less than <see cref="Smallest"/> of the
/// original's size.</summary>
public partial class WorldMapWindowDriver
{
    const float Smallest = 0.7f;
    static readonly string[] Folders = { "en", "kr", "de", "fr", "es", "pt", "jp", "cn" };

    async Task CheckNames()
    {
        foreach (int size in new[] { 100, 150 })
        {
            Settings.TextSize = size;
            await OpenFresh(false);
            var canvas = Canvases(Movie).OfType<WorldMapCanvas>().Single();
            var painter = canvas.Map;
            var nameField = typeof(MapPainter).GetMethod("NameField", Private)!;
            var pics = (NativePictures)typeof(MapPainter).GetField("pics", Private)!.GetValue(painter);
            var packs = Field<UiAssets>("assets").Packs;
            foreach (string language in Folders.Where(l => packs.Exists("Xml", $"string/{l}/korflash.xml")))
            {
                var tables = GameTables.Shared(packs, language);
                var found = new List<(float Share, string Name, uint Field, int World, bool Two)>();
                int names = 0, twoLines = 0;
                foreach (int world in new[] { 102, 103, 105, 104 })
                {
                    Map.OnCallback("onChangeWorld", new object[] { world });
                    foreach (var f in Win.Fields.Where(f => !f.Scenery && f.ShowName))
                    {
                        if (tables.MapName((int)f.Field) is not { Length: > 0 } name) continue;
                        names++;
                        f.Name = name;
                        PictureText t;
                        float room;
                        if (f.Tag.Length == 0)
                        {
                            t = (PictureText)nameField.Invoke(painter, new object[] { f });
                            var (space, size100) = painter.NameLines(t, name);
                            if (space > 0) twoLines++;
                            found.Add((size100, name, f.Field, world, space > 0));
                            continue;
                        }
                        else
                        {
                            string tag = MapPainter.TagName(f.Tag);
                            t = MapPainter.TagOf(pics, tag, 4).Texts[0];
                            var (_, _, width) = WorldMapMarks.TagPlace(f, TextMeasure.Width(t.Style.FontClass, t.Style.Size, name));
                            room = (float)(width - WorldMapMarks.LookOf(tag).Frame);
                        }
                        // the share of the size the original writes it in
                        float share = Math.Min(1, room / canvas.TextWidth(t, name)) * size / 100f;
                        found.Add((share, name, f.Field, world, false));
                    }
                }
                found.Sort((a, b) => a.Share.CompareTo(b.Share));
                GD.Print($"world map window names: {language}, text {size}: {names} names, {found.Count(n => n.Share < size / 100f)} written smaller, {twoLines} on two lines, the smallest {string.Join(", ", found.Take(3).Select(n => n.Share.ToString("P0", CultureInfo.InvariantCulture) + " " + n.Name))}");
                Check(names > 100, $"{language}: {names} names");
                if (shotDir != null)
                {
                    // the longest name in its place, with its neighbours
                    var one = found.Where(n => n.Two).DefaultIfEmpty(found[0]).First();
                    Map.OnCallback("onChangeWorld", new object[] { one.World });
                    foreach (var f in Win.Fields) if (f.Name.Length > 0 && tables.MapName((int)f.Field) is { Length: > 0 } name) f.Name = name;
                    var at = Win.Fields.First(f => f.Field == one.Field);
                    Win.View.Centre(at.X + at.Width / 2, at.Y + at.Height / 2);
                    await Drawn();
                    using var image = await Shot();
                    image.SavePng(System.IO.Path.Combine(shotDir, $"names-{language}-{size}.png"));
                }
                foreach (var n in found.Where(n => n.Share < Smallest).Take(5)) Check(false, $"{language}, text {size}: '{n.Name}' of {n.Field} is written at {n.Share:P0}");
            }
            await CloseWindow();
        }
    }
}
