using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/name_tag_skin.tscn) of the name tag gem's background (CGemNametag -> UINameTag::Entity::FUN_141a5f040,
/// uinametag.cpp:374; NameTag.setSkin):
/// - a skin id builds nametag_bg_&lt;id&gt; into m_bgSkin.m_bg and shows m_bgSkin, 120 units wider than the name's text width
///   and centred on it (x = m_name.x + (textWidth - width) * 0.5 + 3);
/// - another id replaces the class (clearSkin first), an empty id clears it and hides m_bgSkin again;
/// - a new title (a longer name line) widens the skin with the text; a root with no tag is not changed (false).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class NameTagSkinCheck : Node3D
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var tags = new LiveNameTags(packs);
        AddChild(tags);
        var fails = new System.Collections.Generic.List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var tables = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage);
        int title = 0;
        for (int id = 10000001; id < 10001000 && title == 0; id++) if (tables.TitleName(id).Length > 0) title = id;

        var root = new Node3D { Name = "A" }; var model = new Node3D { Name = "Model" };
        AddChild(root); root.AddChild(model);
        tags.AddPc(root, model, "Model", new FieldAddUser { ObjectId = 1, User = new UserBlock { CharacterId = 10, Name = "Alice", Level = 50 } }, false);
        var node = tags.TagNode(root);
        Check(node != null, "no tag");
        var bgSkin = node?.FindClip("m_bgSkin");
        var bg = bgSkin?.FindClip("m_bg");
        Check(bg != null, "the tag has no m_bgSkin.m_bg");
        if (node == null || bg == null) { Finish(fails); return; }
        bool Shown() => node.Direct("m_bgSkin") is { } c && node.Frame >= c.First && node.Frame <= c.Last && c.Node.Visible;
        Check(!Shown() || bg.GetChildCount() == 0, "a tag without a skin shows a background");

        // the two first name tag backgrounds of the library
        var entry = packs.List("Resource/Gfx").First(e => System.IO.Path.GetFileNameWithoutExtension(e).Equals("commonnametag", System.StringComparison.OrdinalIgnoreCase));
        var lib = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", entry));
        var ids = lib.Exports.Values.Concat(lib.SymbolClasses.Values).Where(c => c.StartsWith("nametag_bg_")).Select(c => c.Substring(11)).Distinct().OrderBy(c => c).ToList();
        Check(ids.Count >= 2, "the library has fewer than two name tag backgrounds");
        string a = ids.Count > 0 ? ids[0] : "", b = ids.Count > 1 ? ids[1] : "";

        // width and x of the skin as AS3 sets them: the built class's box at scale 1, times the scales of m_bg and m_bgSkin
        float Width() => bg.GetChild(0) is MovieClipNode made
            ? (made.ContentRect()?.Size.X ?? 0) * System.Math.Abs(bgSkin.Direct("m_bg").Base.X.X) * System.Math.Abs(node.Direct("m_bgSkin").Base.X.X) : 0;
        Check(tags.SetSkin(root, a), "SetSkin on a tag returned false");
        Check(Shown() && bg.GetChildCount() == 1, $"skin {a} shown {Shown()} children {bg.GetChildCount()}");
        float tw = NameTagSkin.TextWidth(node);
        float w1 = Width();
        Check(tw > 0, "the name has no text width");
        Check(Mathf.Abs(w1 - (tw + NameTagSkin.Extra)) < 1.5f, $"width {w1} vs textWidth {tw} + {NameTagSkin.Extra}");
        float nameX = node.Direct("m_name").Base.Origin.X;
        float wantX = nameX + (tw - (tw + NameTagSkin.Extra)) * 0.5f + 3;
        float gotX = node.Direct("m_bgSkin").Base.Origin.X;
        Check(Mathf.Abs(gotX - wantX) < 0.01f, $"x {gotX} vs {wantX}");
        var first = bg.GetChild(0);
        Check(tags.SetSkin(root, b) && bg.GetChildCount() == 1 && bg.GetChild(0) != first, "another skin did not replace the class");
        Check(tags.SkinOf(root) == b, "SkinOf does not hold the skin");
        if (title != 0)
        {
            tags.SetTitle(root, title);
            float tw2 = NameTagSkin.TextWidth(node);
            float w2 = Width();
            Check(tw2 > tw && Mathf.Abs(w2 - (tw2 + NameTagSkin.Extra)) < 1.5f, $"after a title width {w2} vs textWidth {tw2} + {NameTagSkin.Extra}");
        }
        Check(tags.SetSkin(root, "") && !Shown() && bg.GetChildCount() == 0, "an empty skin did not clear");
        var stray = new Node3D();
        Check(!tags.SetSkin(stray, a), "a root with no tag was changed");
        stray.Free();

        GD.Print($"name tag skin: width {w1} text {tw} x {gotX}");
        Finish(fails);
    }

    void Finish(System.Collections.Generic.List<string> fails)
    {
        GD.Print($"name tag skin: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
