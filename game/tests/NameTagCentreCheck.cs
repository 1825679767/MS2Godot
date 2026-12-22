using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_centre.tscn) that the name stays vertically centred on its name tag (GitHub issue #245).
/// The movie's setData gives the name field VALIGN_CENTER, and the alignment belongs to the field's document
/// (TextFieldEx::setVerticalAlign @0x1424cbf60), so whatever changes afterwards the line sits where a tag built at that moment
/// has it. Another player's tag, an npc's and the own one take every ordered choice of three of: a title, a guild, a skin, a
/// symbol, a new name, another window, another interface size, the readable font, a larger text; for a short, a wide,
/// an accented (marks above, tails below) and a fallback-font name. After each step the name line's height is compared with the
/// centred place in its field and with a tag built new for the same text. Run once per data set (MS2_DATA). Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagCentreCheck : Node3D
{
    readonly Dictionary<string, (int Count, string First)> fails = new();
    int checks;

    void Fail(string what, string detail) => fails[what] = fails.TryGetValue(what, out var f) ? (f.Count + 1, f.First) : (1, detail);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var ui = FieldContents.Ui(packs);
        var movie = new UiMovie(ui, "uinametag");
        var constants = Ms2.Ui.FeatureElements.Constants(packs);
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int title = 0;
        for (int id = 10000001; id < 10001000 && title == 0; id++) if (tables.TitleName(id).Length > 0) title = id;
        var viewer = new Ms2.Ui.NametagSymbols.Player(50, 10, 0, Array.Empty<uint>(), 0);
        ushort symbol = (ushort)Enumerable.Range(1, 999).First(id => tables.NametagSymbols.Get((ushort)id) is { } s
            && s.Condition != Ms2.Ui.NametagSymbols.Condition.Enchant && !string.IsNullOrEmpty(tables.NametagSymbols.IconRanked((ushort)id, viewer)));
        var entry = packs.List("Resource/Gfx").First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        string skin = lib.Exports.Values.Concat(lib.SymbolClasses.Values).Where(c => c.StartsWith("nametag_bg_")).Select(c => c[11..]).OrderBy(c => c).First();
        var npcRow = NpcTable.For(packs).Rows.First(r => r.Nametag && !string.IsNullOrEmpty(r.Name));

        var window = Base;
        LiveNameTags tags = null;
        PlayerNameTag own = null;
        Node3D pc = null, npc = null;
        string name = "";
        void Relayout() { tags.Resize(window); own.Resize(window); }
        void Fonts() { tags._Process(0); own._Process(0); }
        var events = new (string Name, Action Do)[]
        {
            ("title", () => { if (title != 0) tags.SetTitle(pc, title); }),
            ("guild", () => { tags.SetGuild(pc, "Guild"); own.SetGuild("Guild"); }),
            ("skin", () => { tags.SetSkin(pc, skin); own.SetSkin(skin); }),
            ("symbol", () => { tags.SetSymbol(pc, symbol, true); own.SetSymbol(symbol, true, 50, 10); }),
            ("name", () => own.SetName(name + "x")),
            ("window", () => { window = new Vector2(2560, 1440); Relayout(); }),
            ("interface size", () => { UiScale.SetOptionScale(0.8f); Relayout(); }),
            ("readable font", () => { Settings.ReadableFont = true; Fonts(); }),
            ("text size", () => { Settings.TextSize = 150; Fonts(); }),
        };
        void Look(string steps)
        {
            foreach (var (who, node) in new[] { ("player", tags.TagNode(pc)), ("npc", tags.TagNode(npc)), ("own", own.GetChild<MovieClipNode>(0)) })
            {
                var lines = Lines(node);
                if (lines.Count == 0) { Fail($"{who}: no name line", steps); continue; }
                var fresh = NpcPresence.BuildTag(movie, UiScale.For(window), lines[0].Text, "", Colors.White);
                AddChild(fresh);
                var like = Lines(fresh);
                for (int i = 0; i < lines.Count; i++)
                {
                    checks++;
                    var t = lines[i];
                    float y = t.Label.Position.Y, centred = t.Bounds.Position.Y + t.BaselineShift + Math.Max(0, (t.Bounds.Size.Y - 4 - t.FlashTextHeight()) / 2);
                    string last = steps.Split(", ")[^1];
                    if (Mathf.Abs(y - centred) > 0.02f) Fail($"{who}: not centred after {last}", $"'{name}' {steps}: y {y:0.00}, centred {centred:0.00}");
                    if (Mathf.Abs(y - like[i].Label.Position.Y) > 0.02f) Fail($"{who}: not where a new tag has it after {last}", $"'{name}' {steps}: y {y:0.00}, new {like[i].Label.Position.Y:0.00}");
                }
                fresh.Free();
            }
        }
        foreach (var n in new[] { "Alice", "WWWWWWWWWWWW", "\u00c5\u00c9\u00d1\u00fc\u00e7gjpq", new string((char)0xAC00, 5) })
            for (int a = 0; a < events.Length; a++)
                for (int b = 0; b < events.Length; b++)
                    for (int c = 0; c < events.Length; c++)
                    {
                        if (a == b || b == c || a == c) continue;
                        name = n; window = Base;
                        Settings.ReadableFont = false; Settings.TextSize = 100; UiScale.SetOptionScale(1);
                        tags ??= Add(new LiveNameTags(packs));
                        tags._Process(0); tags.Resize(window);
                        own = Add(new PlayerNameTag(ui, constants, n, window));
                        pc = Actor(out var model); npc = Actor(out var npcModel);
                        tags.AddPc(pc, model, "Model", new FieldAddUser { ObjectId = 1, User = new UserBlock { CharacterId = 10, Name = n, Level = 50 } }, false);
                        tags.AddNpc(npc, npcModel, npcRow);
                        Look("built");
                        string steps = "";
                        foreach (int e in new[] { a, b, c })
                        {
                            events[e].Do();
                            steps += (steps.Length > 0 ? ", " : "") + events[e].Name;
                            Look(steps);
                        }
                        tags.Remove(pc); tags.Remove(npc);
                        pc.Free(); npc.Free(); own.Free();
                    }
        Settings.ReadableFont = false; Settings.TextSize = 100; UiScale.SetOptionScale(1);
        foreach (var (what, f) in fails) GD.Print($"name tag centre: FAIL {what}: {f.Count} times, first {f.First}");
        GD.Print($"name tag centre: {(fails.Count == 0 ? "ok" : "FAIL")}, {checks} checks, {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static readonly Vector2 Base = new(1280, 720);

    T Add<T>(T node) where T : Node { AddChild(node); return node; }

    Node3D Actor(out Node3D model)
    {
        var root = Add(new Node3D());
        root.AddChild(model = new Node3D { Name = "Model" });
        return root;
    }

    static List<TextNode> Lines(MovieClipNode node) => (node?.FindClip("m_name")?.AllClips() ?? []).SelectMany(c => c.TextFields).ToList();
}
