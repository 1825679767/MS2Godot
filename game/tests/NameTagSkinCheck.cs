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
///   and centred on it (x = m_name.x + (textWidth - width) * 0.5 + 3), with the client's values after setData's auto-size:
///   textWidth in the tag's units (the COUNTER_SCALE Label draws its field unscaled) and m_name.x the auto-sized label's
///   (centre - ceil(textWidth + 5) / 2). The check measures the drawn boxes: the banner's box against the drawn name line;
/// - every nametag_bg_ class of the data set's library, on a short, a mid and a long name, on another player's tag and on the
///   own tag; the first two and the ones whose box is not at the class origin also with and without a guild line and a title,
///   at three window sizes;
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

        Check(tags.SetSkin(root, a), "SetSkin on a tag returned false");
        Check(Shown() && bg.GetChildCount() == 1, $"skin {a} shown {Shown()} children {bg.GetChildCount()}");
        float tw = NameTagSkin.TextWidth(node);
        Check(tw > 0, "the name has no text width");
        var (w1, d1) = Fit(node);
        float gotX = node.Direct("m_bgSkin").Base.Origin.X;
        Check(Mathf.Abs(w1) < 0.05f && Mathf.Abs(d1) < 0.05f, $"skin {a} on Alice: width off {w1}, centre off {d1}");

        // every background of the library, on a short, a mid and a long name, on another player's tag
        var names = new[] { "A", "Alice", "WWWWWWWWWWWW" };
        var roots = new Node3D[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            roots[i] = new Node3D { Name = "N" + i }; var m = new Node3D { Name = "Model" };
            AddChild(roots[i]); roots[i].AddChild(m);
            tags.AddPc(roots[i], m, "Model", new FieldAddUser { ObjectId = 100 + i, User = new UserBlock { CharacterId = 100 + i, Name = names[i], Level = 50 } }, false);
        }
        int cases = 0; float worstW = 0, worstD = 0;
        var odd = new System.Collections.Generic.List<string> { a, b };
        void One(Node3D r, string id, string what)
        {
            var n = tags.TagNode(r);
            cases++;
            if (!tags.SetSkin(r, id)) { fails.Add($"{what}: skin {id} not built"); return; }
            var (dw, dc) = Fit(n);
            worstW = Mathf.Max(worstW, Mathf.Abs(dw)); worstD = Mathf.Max(worstD, Mathf.Abs(dc));
            if (Mathf.Abs(dw) > 0.05f || Mathf.Abs(dc) > 0.05f) fails.Add($"{what}: skin {id} width off {dw} centre off {dc}");
        }
        foreach (var id in ids)
        {
            for (int i = 0; i < names.Length; i++) One(roots[i], id, $"'{names[i]}'");
            if (BoxAt(tags.TagNode(roots[0])) is { } box && (Mathf.Abs(box.Position.X) > 0.01f || Mathf.Abs(box.Size.X - 140) > 0.01f) && !odd.Contains(id)) odd.Add(id);
        }
        // with and without a guild line and a title, at three window sizes
        foreach (var window in new[] { new Vector2(1280, 720), new Vector2(1920, 1080), new Vector2(2560, 1440) })
        {
            tags.Resize(window);
            foreach (bool guild in new[] { false, true })
                foreach (bool titled in title != 0 ? new[] { false, true } : new[] { false })
                    for (int i = 0; i < names.Length; i++)
                    {
                        tags.SetGuild(roots[i], guild ? "Guild" : "");
                        tags.SetTitle(roots[i], titled ? title : 0);
                        foreach (var id in odd) One(roots[i], id, $"'{names[i]}' {window} guild {guild} title {titled}");
                    }
        }
        tags.Resize(new Vector2(1280, 720));

        // the own tag (the MyPC's UINameTag entity)
        var own = new PlayerNameTag(new UiAssets(packs), Ms2.Ui.FeatureElements.Constants(packs), "Me", new Vector2(1280, 720));
        AddChild(own);
        var ownNode = own.GetChild<MovieClipNode>(0);
        foreach (var name in names)
        {
            own.SetName(name);
            foreach (var id in ids)
            {
                cases++;
                own.SetSkin(id);
                var (dw, dc) = Fit(ownNode);
                worstW = Mathf.Max(worstW, Mathf.Abs(dw)); worstD = Mathf.Max(worstD, Mathf.Abs(dc));
                if (Mathf.Abs(dw) > 0.05f || Mathf.Abs(dc) > 0.05f) fails.Add($"own '{name}': skin {id} width off {dw} centre off {dc}");
            }
        }
        own.SetSkin("");
        Check(!(ownNode.Direct("m_bgSkin") is { } os && os.Node.Visible), "the own tag keeps a background after the gem comes off");
        GD.Print($"name tag skin: {ids.Count} backgrounds, {odd.Count} off their origin, {cases} cases, worst width off {worstW} centre off {worstD}");
        var first = bg.GetChild(0);
        Check(tags.SetSkin(root, b) && bg.GetChildCount() == 1 && bg.GetChild(0) != first, "another skin did not replace the class");
        Check(tags.SkinOf(root) == b, "SkinOf does not hold the skin");
        if (title != 0)
        {
            tags.SetTitle(root, title);
            float tw2 = NameTagSkin.TextWidth(node);
            var (w2, d2) = Fit(node);
            Check(tw2 > tw && Mathf.Abs(w2) < 0.05f && Mathf.Abs(d2) < 0.05f, $"after a title width off {w2} centre off {d2} (text {tw2} vs {tw})");
        }
        Check(tags.SetSkin(root, "") && !Shown() && bg.GetChildCount() == 0, "an empty skin did not clear");
        var stray = new Node3D();
        Check(!tags.SetSkin(stray, a), "a root with no tag was changed");
        stray.Free();

        GD.Print($"name tag skin: text {tw} x {gotX}");
        Finish(fails);
    }

    /// <summary>The drawn background's box in the tag's units: m_bgSkin's and m_bg's transforms over the built class's box (null
    /// without one).</summary>
    static Rect2? Banner(MovieClipNode node)
    {
        var skin = node.Direct("m_bgSkin");
        if (skin?.Node is not MovieClipNode bgSkin || bgSkin.Direct("m_bg") is not { Node: MovieClipNode bg } bgc) return null;
        if (bg.GetChildCount() == 0 || bg.GetChild(0) is not MovieClipNode made || made.ContentRect() is not { } r) return null;
        var xf = skin.Node.Transform * bgc.Node.Transform * made.Transform;
        float x0 = (xf * r.Position).X, x1 = (xf * r.End).X;
        return new Rect2(Mathf.Min(x0, x1), 0, Mathf.Abs(x1 - x0), 0);
    }

    /// <summary>The built class's own box (its ContentRect at scale 1).</summary>
    static Rect2? BoxAt(MovieClipNode node) =>
        node.FindClip("m_bgSkin.m_bg") is { } bg && bg.GetChildCount() > 0 && bg.GetChild(0) is MovieClipNode made ? made.ContentRect() : null;

    /// <summary>
    /// How far the drawn background is from the client's: width less (textWidth + 120), and centre less the name line's drawn
    /// centre plus the client's offset 3 + (textWidth - ceil(textWidth + 5)) / 2 (m_name.x = centre - ceil(textWidth + 5) / 2,
    /// m_bgSkin.x = m_name.x + (textWidth - width) / 2 + 3). textWidth is the drawn line's width in the tag's units; the
    /// centre is the line's label middle (a centred line), both through m_name's and the field's transforms. A class whose box
    /// does not start at its origin is moved by that much in the client too (the box is what width scales).
    /// </summary>
    static (float Width, float Centre) Fit(MovieClipNode node)
    {
        if (Banner(node) is not { } box || BoxAt(node) is not { } own) return (float.NaN, float.NaN);
        var name = node.Direct("m_name");
        var clip = (MovieClipNode)name.Node;
        var f = clip.Children.First(c => c.Name == "textField" && c.Node is TextNode);
        var t = (TextNode)f.Node;
        var toTag = name.Node.Transform * f.Node.Transform;
        float tw = t.TextWidth * Mathf.Abs(toTag.X.X);
        var lab = t.Label;
        float mid = (toTag * new Vector2(lab.Position.X + lab.Size.X * lab.Scale.X * 0.5f, 0)).X;
        float wantWidth = tw + NameTagSkin.Extra;
        float scale = box.Size.X / Mathf.Max(own.Size.X, 0.001f);
        float wantCentre = mid + 3 + (tw - Mathf.Ceil(tw + 5)) * 0.5f + (own.Position.X + own.Size.X * 0.5f) * scale - wantWidth * 0.5f;
        return (box.Size.X - wantWidth, box.Position.X + box.Size.X * 0.5f - wantCentre);
    }

    void Finish(System.Collections.Generic.List<string> fails)
    {
        GD.Print($"name tag skin: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
