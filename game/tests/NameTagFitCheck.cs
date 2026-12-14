using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_fit.tscn) that a long name is not cut off on a name tag. The uinametag NameTag sets
/// autoSize "center" on m_name and m_guild; CLIK's Label.alignForAutoSize then takes the width ceil(textWidth + 5) (calculateWidth)
/// about the label's centre and Constraints.update gives the text field that width, so the field always holds its text.
/// For every kind of tag text (enemy, boss, npc and pet names of the data set, and the player lines: a longest-name worst case
/// with and without a title prefix) the ten widest are built through <see cref="NpcPresence.BuildTag"/> (the one build of npc,
/// pet and player tags) and each text field must hold its text (Scaleform's TextClip.Fits: width within the field's own size)
/// with the field's centre where the movie put it. Run once per data set (MS2_DATA). Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagFitCheck : Node3D
{
    const int Top = 10;

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var movie = new UiMovie(FieldContents.Ui(packs), "uinametag");
        var table = NpcTable.For(packs);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        var kinds = new Dictionary<string, List<string>>
        {
            ["enemy"] = Names(table.Rows.Where(r => r.Friendly == 0 && !r.IsBoss).Select(r => r.Name)),
            ["boss"] = Names(table.Rows.Where(r => r.IsBoss).Select(r => r.Name)),
            ["npc"] = Names(table.Rows.Where(r => r.Friendly != 0).Select(r => r.Name)),
            ["pet"] = Names(table.Rows.Select(r => tables.StringTableText(Ms2.Ui.Items.PetActor.PetNameTable, r.Id))),
            // a player's name is up to 12 wide letters; a title goes in front of it (LiveNameTags.AddPc prefix)
            ["player"] = new List<string> { "WWWWWWWWWWWW", "Mmmmmmmmmmmm" },
            ["player+title"] = new List<string> { "<Grand Master of the Sky Isles> WWWWWWWWWWWW" },
        };
        var fails = new List<string>();
        var reference = Build(movie, "Reference").FindClip("m_name").AllClips().SelectMany(c => c.TextFields).First();
        var font = reference.Label.LabelSettings.Font;
        foreach (var (kind, all) in kinds)
        {
            // the widest by the font's own advance sum at the field's size 18 (the build below measures the same text again)
            var top = all.OrderByDescending(n => font.GetStringSize(n, HorizontalAlignment.Left, -1, 4000).X).Take(Top).ToList();
            foreach (var name in top)
            {
                var node = Build(movie, name);
                var nameClip = node.FindClip("m_name");
                foreach (var c in nameClip.AllClips())
                    foreach (var t in c.TextFields)
                    {
                        float stage = t.TextWidth * c.Scale.X;
                        float center = t.Bounds.Position.X + t.Bounds.Size.X / 2;
                        if (!TextClip.Fits(true, t.TextWidth, 0, t.Bounds.Size))
                            fails.Add($"{kind} '{name}' cut off: text {stage:0.0} px in a field of {t.Bounds.Size.X * c.Scale.X:0.0} px");
                        if (Mathf.Abs(center - reference.Bounds.GetCenter().X) > 0.01f)
                            fails.Add($"{kind} '{name}' field centre {center} moved from {reference.Bounds.GetCenter().X}");
                        GD.Print($"name tag fit: {kind} '{name}' text {stage:0.0} px field {t.Bounds.Size.X * c.Scale.X:0.0} px");
                    }
                node.Free();
            }
        }
        GD.Print(fails.Count == 0 ? "name tag fit: OK" : "name tag fit: FAIL\n  " + string.Join("\n  ", fails));
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    MovieClipNode Build(UiMovie movie, string name)
    {
        var node = NpcPresence.BuildTag(movie, 1f, name, "", Colors.White);
        AddChild(node);
        return node;
    }

    static List<string> Names(IEnumerable<string> names) => names.Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
}
