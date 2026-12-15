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
/// - the class is drawn through m_bgSkin's scale9 grid at that width (its ends keep their size), not stretched;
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
        var (w1, d1) = Fit(node, fails, $"skin {a} on Alice");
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
            var (dw, dc) = Fit(n, fails, $"{what} skin {id}");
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
                var (dw, dc) = Fit(ownNode, fails, $"own '{name}' skin {id}");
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

    /// <summary>The grid context of the built class's shapes (null when they are drawn plain).</summary>
    static NineCtx ShapeGrid(MovieClipNode made)
    {
        foreach (var c in made.AllClips()) foreach (var ch in c.Children) if (ch.Node is ShapeNode { Nine: { } n }) return n;
        return null;
    }

    /// <summary>The drawn background's box in the tag's units: the built class's box through the grid its shapes are sliced by
    /// (taken where m_bg sits in m_bgSkin), then m_bgSkin's, m_bg's and its own transforms (null without one).</summary>
    static Rect2? Banner(MovieClipNode node)
    {
        var skin = node.Direct("m_bgSkin");
        if (skin?.Node is not MovieClipNode bgSkin || bgSkin.Direct("m_bg") is not { Node: MovieClipNode bg } bgc) return null;
        if (bg.GetChildCount() == 0 || bg.GetChild(0) is not MovieClipNode made || made.ContentRect() is not { } r) return null;
        float l = r.Position.X, e = r.End.X;
        if (ShapeGrid(made) is { } g)
        {
            var at = new NineCtx { Grid = g.Grid, Bounds = g.Bounds, Sx = g.Sx, Sy = g.Sy, Offset = bgc.Base.Origin };
            float o = at.Offset.X;
            l = at.MapX(l + o) - o; e = at.MapX(e + o) - o;
        }
        var xf = skin.Node.Transform * bgc.Node.Transform * made.Transform;
        float x0 = (xf * new Vector2(l, 0)).X, x1 = (xf * new Vector2(e, 0)).X;
        return new Rect2(Mathf.Min(x0, x1), 0, Mathf.Abs(x1 - x0), 0);
    }

    /// <summary>The built class's own box (its ContentRect at scale 1).</summary>
    static Rect2? BoxAt(MovieClipNode node) =>
        node.FindClip("m_bgSkin.m_bg") is { } bg && bg.GetChildCount() > 0 && bg.GetChild(0) is MovieClipNode made ? made.ContentRect() : null;

    /// <summary>
    /// Empty when the built class's shapes are sliced as the client's: by m_bgSkin's symbol grid (the Nameplate scale9) over the
    /// class's box (the grid node's visible bounds; m_dummy is hidden) at x scale width / box width and the placement's y
    /// scale, else what differs. Scaleform maps the shapes of clips under a
    /// scaled scale9 sprite through its grid (Scale9GridInfo::Transform), so the banner's ends keep their size.
    /// </summary>
    static string Sliced(MovieClipNode node, float width)
    {
        var skin = node.Direct("m_bgSkin");
        if (skin?.Node is not MovieClipNode bgSkin || bgSkin.Symbol?["scale9"] is not { } g9) return "m_bgSkin has no grid";
        if (BoxAt(node) is not { } own || node.FindClip("m_bgSkin.m_bg") is not { } bg || bg.GetChild(0) is not MovieClipNode made) return "no class";
        if (ShapeGrid(made) is not { } g) return "the class is drawn plain";
        float sy = Mathf.Abs(UiBuilder.F(skin.Def["matrix"]?["d"], 1));
        var at = bgSkin.Direct("m_bg").Base.Origin;
        if (g.Grid != UiBuilder.Rc(g9) || !g.Bounds.Position.IsEqualApprox(own.Position + at) || !g.Bounds.Size.IsEqualApprox(own.Size) || Mathf.Abs(g.Sx * own.Size.X - width) > 0.01f || Mathf.Abs(g.Sy - sy) > 1e-4f)
            return $"grid {g.Grid} bounds {g.Bounds} at {g.Sx} x {g.Sy}";
        return "";
    }

    /// <summary>
    /// How far the drawn background is from the client's: width less (textWidth + 120), and centre less the client's. The client
    /// puts m_bgSkin at m_name.x + (textWidth - width) / 2 + 3 (m_name.x = the name line's drawn centre - ceil(textWidth + 5) / 2)
    /// and draws the class's box through m_bgSkin's grid at x scale width / box width over that box (the grid's bounds), so a
    /// box that does not start at the class origin keeps that margin and the drawn box is width wide. textWidth is the drawn line's width in the tag's units; the centre is the line's label
    /// middle (a centred line), both through m_name's and the field's transforms. Also adds to <paramref name="fails"/> when
    /// the class is not sliced (<see cref="Sliced"/>).
    /// </summary>
    static (float Width, float Centre) Fit(MovieClipNode node, System.Collections.Generic.List<string> fails = null, string what = "")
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
        var bgSkin = (MovieClipNode)node.Direct("m_bgSkin").Node;
        var bgc = bgSkin.Direct("m_bg");
        float o = bgc.Base.Origin.X;
        var grid = new NineCtx { Grid = UiBuilder.Rc(bgSkin.Symbol["scale9"]), Bounds = new Rect2(own.Position + bgc.Base.Origin, own.Size), Sx = wantWidth / Mathf.Max(own.Size.X, 0.001f), Sy = 1 };
        float l = grid.MapX(own.Position.X + o), e = grid.MapX(own.End.X + o);
        float wantCentre = mid + 3 + (tw - Mathf.Ceil(tw + 5)) * 0.5f - wantWidth * 0.5f + (l + e) * 0.5f;
        if (fails != null && Sliced(node, wantWidth) is { Length: > 0 } why) fails.Add($"{what}: not sliced: {why}");
        return (box.Size.X - wantWidth, box.Position.X + box.Size.X * 0.5f - wantCentre);
    }

    void Finish(System.Collections.Generic.List<string> fails)
    {
        GD.Print($"name tag skin: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
