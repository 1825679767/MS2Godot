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
        var (w1, d1, c1) = Fit(node, fails, $"skin {a} on Alice");
        float gotX = node.Direct("m_bgSkin").Base.Origin.X;
        Check(Mathf.Abs(w1) < 0.05f && Mathf.Abs(d1) < 0.05f && c1 < 0.05f, $"skin {a} on Alice: width off {w1}, centre off {d1}, corner off {c1}");

        // every background of the library, on a short, a mid and a long name, on another player's tag
        var names = new[] { "A", "Alice", "WWWWWWWWWWWW" };
        var roots = new Node3D[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            roots[i] = new Node3D { Name = "N" + i }; var m = new Node3D { Name = "Model" };
            AddChild(roots[i]); roots[i].AddChild(m);
            tags.AddPc(roots[i], m, "Model", new FieldAddUser { ObjectId = 100 + i, User = new UserBlock { CharacterId = 100 + i, Name = names[i], Level = 50 } }, false);
        }
        int cases = 0; float worstW = 0, worstD = 0, worstC = 0;
        var odd = new System.Collections.Generic.List<string> { a, b };
        void One(Node3D r, string id, string what)
        {
            var n = tags.TagNode(r);
            cases++;
            if (!tags.SetSkin(r, id)) { fails.Add($"{what}: skin {id} not built"); return; }
            var (dw, dc, corner) = Fit(n, fails, $"{what} skin {id}");
            worstW = Mathf.Max(worstW, Mathf.Abs(dw)); worstD = Mathf.Max(worstD, Mathf.Abs(dc)); worstC = Mathf.Max(worstC, corner);
            if (Mathf.Abs(dw) > 0.05f || Mathf.Abs(dc) > 0.05f || corner > 0.05f) fails.Add($"{what}: skin {id} width off {dw} centre off {dc} corner off {corner}");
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
                var (dw, dc, corner) = Fit(ownNode, fails, $"own '{name}' skin {id}");
                worstW = Mathf.Max(worstW, Mathf.Abs(dw)); worstD = Mathf.Max(worstD, Mathf.Abs(dc)); worstC = Mathf.Max(worstC, corner);
                if (Mathf.Abs(dw) > 0.05f || Mathf.Abs(dc) > 0.05f || corner > 0.05f) fails.Add($"own '{name}': skin {id} width off {dw} centre off {dc} corner off {corner}");
            }
        }
        own.SetSkin("");
        Check(!(ownNode.Direct("m_bgSkin") is { } os && os.Node.Visible), "the own tag keeps a background after the gem comes off");
        GD.Print($"name tag skin: {ids.Count} backgrounds, {odd.Count} off their origin, {cases} cases, worst width off {worstW} centre off {worstD} corner off {worstC}");
        var first = bg.GetChild(0);
        Check(tags.SetSkin(root, b) && bg.GetChildCount() == 1 && bg.GetChild(0) != first, "another skin did not replace the class");
        Check(tags.SkinOf(root) == b, "SkinOf does not hold the skin");
        var kept = bg.GetChild(0);
        if (title != 0)
        {
            tags.SetTitle(root, title);
            float tw2 = NameTagSkin.TextWidth(node);
            var (w2, d2, c2) = Fit(node);
            Check(tw2 > tw && Mathf.Abs(w2) < 0.05f && Mathf.Abs(d2) < 0.05f && c2 < 0.05f, $"after a title width off {w2} centre off {d2} corner off {c2} (text {tw2} vs {tw})");
            Check(bg.GetChildCount() == 1 && bg.GetChild(0) == kept, "title width change rebuilt the skin subtree instead of resizing in place");
        }
        tags.SetGuild(root, "Guild");
        Check(bg.GetChildCount() == 1 && bg.GetChild(0) == kept, "guild change rebuilt the skin subtree");
        Check(tags.SetSkin(root, "") && !Shown() && bg.GetChildCount() == 0, "an empty skin did not clear");

        // single-build, in-place resize, and empty-skin fast-path on a fresh NameTagSkin (no extra API on NameTagSkin)
        var probe = new NameTagSkin();
        var ownBg = ownNode.FindClip("m_bgSkin.m_bg");
        int entered = 0, exited = 0;
        void OnEnter(Node _) => entered++;
        void OnExit(Node _) => exited++;
        ownBg.ChildEnteredTree += OnEnter;
        ownBg.ChildExitingTree += OnExit;
        var ownName = ownNode.Direct("m_name").Node;
        var savedPos = ownName.Position;
        ownName.Position = savedPos + Vector2.Right;
        probe.Set(ownNode, ownNode.Movie, 1f, "");
        probe.Set(ownNode, ownNode.Movie, 1f, "");
        bool fastEmpty = ownName.Position == savedPos + Vector2.Right;
        ownName.Position = savedPos;
        Check(fastEmpty && entered == 0 && exited == 0, $"empty skin on hidden tag ran GotoFrame/tree churn (fastEmpty={fastEmpty}, entered={entered}, exited={exited})");
        Check(probe.Set(ownNode, ownNode.Movie, 1f, a) && entered == 1 && exited == 0, $"first skin added {entered} / removed {exited} subtrees (want 1/0)");
        var ownKept = ownBg.GetChild(0);
        own.SetName("A");
        Check(probe.Set(ownNode, ownNode.Movie, 1f, a) && entered == 1 && exited == 0 && ownBg.GetChild(0) == ownKept, $"width change rebuilt skin (entered={entered}, exited={exited})");
        var (pw, pd, pc) = Fit(ownNode, fails, "probe after in-place resize");
        Check(Mathf.Abs(pw) < 0.05f && Mathf.Abs(pd) < 0.05f && pc < 0.05f, $"probe resize width off {pw} centre off {pd} corner off {pc}");
        probe.Set(ownNode, ownNode.Movie, 1f, "");
        ownName.Position = savedPos + Vector2.Right;
        probe.Set(ownNode, ownNode.Movie, 1f, "");
        bool fastAfterClear = ownName.Position == savedPos + Vector2.Right;
        ownName.Position = savedPos;
        Check(fastAfterClear && exited == 1, $"repeat empty skin after clear ran GotoFrame/extra clear (fast={fastAfterClear}, exited={exited})");
        ownBg.ChildEnteredTree -= OnEnter;
        ownBg.ChildExitingTree -= OnExit;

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

    /// <summary>The drawn background's box in the tag's units: the union of every visible shape's drawn bitmap corners through
    /// the full Godot transform chain (or the built class's bounds through its grid when a class has no bitmap fills).</summary>
    static Rect2? Banner(MovieClipNode node)
    {
        var skin = node.Direct("m_bgSkin");
        if (skin?.Node is not MovieClipNode bgSkin || bgSkin.Direct("m_bg") is not { Node: MovieClipNode bg } bgc) return null;
        if (bg.GetChildCount() == 0 || bg.GetChild(0) is not MovieClipNode made || made.ContentRect() is not { } r) return null;
        var rootXf = skin.Node.Transform * bgc.Node.Transform * made.Transform;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
        void Walk(MovieClipNode clip, Transform2D toTag)
        {
            foreach (var c in clip.Children)
            {
                if (!(clip.Frame >= c.First && clip.Frame <= c.Last) || !c.Node.Visible || c.IsMask) continue;
                var xf = toTag * c.Node.Transform;
                if (c.Node is MovieClipNode sub) Walk(sub, xf);
                else if (c.Node is ShapeNode s)
                    foreach (var (_, _, corners) in s.PieceCorners())
                        foreach (var pt in corners)
                        {
                            float x = (xf * pt).X;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                        }
            }
        }
        Walk(made, rootXf);
        if (!float.IsPositiveInfinity(minX)) return new Rect2(minX, 0, maxX - minX, 0);
        // vector-only class (no bitmap fills, e.g. 70300000): map its bounds corners through the shape's grid
        var g = ShapeGrid(made);
        Vector2 p0 = g != null ? g.MapPoint(r.Position) : r.Position;
        Vector2 p1 = g != null ? g.MapPoint(r.End) : r.End;
        float x0 = (rootXf * p0).X, x1 = (rootXf * p1).X;
        return new Rect2(Mathf.Min(x0, x1), 0, Mathf.Abs(x1 - x0), 0);
    }

    /// <summary>The built class's own box (its ContentRect at scale 1).</summary>
    static Rect2? BoxAt(MovieClipNode node) =>
        node.FindClip("m_bgSkin.m_bg") is { } bg && bg.GetChildCount() > 0 && bg.GetChild(0) is MovieClipNode made ? made.ContentRect() : null;

    /// <summary>
    /// Checks every visible <see cref="ShapeNode"/> under the built skin class against Scaleform's Scale9GridInfo::Transform
    /// (sfr_render_05e.cpp:50-173): every shape must carry a Chain-mode <see cref="NineCtx"/> with its exact nested matrix chain
    /// (Scale9GridData::ShapeMtx, sfr_render_03f.cpp:534), and every bitmap fill corner drawn through the full Godot transform
    /// chain (skin.Node.Transform * ... * shape.Transform) must match Scale9GridInfo (including Bounds.Position * (S - 1)).
    /// </summary>
    static string CheckShapes(MovieClipNode node, float wantWidth, float wantX, out float worstCorner)
    {
        worstCorner = 0;
        var skin = node.Direct("m_bgSkin");
        if (skin?.Node is not MovieClipNode bgSkin || bgSkin.Symbol?["scale9"] is not { } g9) return "m_bgSkin has no grid";
        if (bgSkin.Direct("m_bg") is not { Node: MovieClipNode bg } bgc || bg.GetChildCount() == 0 || bg.GetChild(0) is not MovieClipNode made || made.ContentRect() is not { } own) return "no class";
        var at = bgc.Base;
        var box = new Rect2(at * own.Position, Vector2.Zero)
            .Expand(at * new Vector2(own.End.X, own.Position.Y))
            .Expand(at * new Vector2(own.Position.X, own.End.Y))
            .Expand(at * own.End);
        float wantSx = wantWidth / Mathf.Max(box.Size.X, 0.001f);
        float wantSy = Mathf.Abs(UiBuilder.F(skin.Def["matrix"]?["d"], 1));
        float wantY = skin.Node.Transform.Origin.Y;
        var wantGrid = UiBuilder.Rc(g9);
        var refNine = new NineCtx { Grid = wantGrid, Bounds = box, Sx = wantSx, Sy = wantSy };
        string err = "";
        int shapes = 0;
        float worst = 0;
        void Walk(MovieClipNode clip, Transform2D shapeMtx, Transform2D toTag)
        {
            foreach (var c in clip.Children)
            {
                if (!(clip.Frame >= c.First && clip.Frame <= c.Last) || !c.Node.Visible || c.IsMask) continue;
                var sm = shapeMtx * c.Node.Transform;
                var tt = toTag * c.Node.Transform;
                if (c.Node is MovieClipNode sub) { Walk(sub, sm, tt); continue; }
                if (c.Node is not ShapeNode s) continue;
                shapes++;
                if (s.Nine is not { } g) { if (err.Length == 0) err = "the class is drawn plain"; }
                else if (g.Chain is not { } ch) { if (err.Length == 0) err = "shape uses Offset mode instead of Chain"; }
                else if (!SameTransform(ch, sm)) { if (err.Length == 0) err = $"shape Chain {ch} != {sm}"; }
                else if (g.Grid != wantGrid || !g.Bounds.Position.IsEqualApprox(box.Position) || !g.Bounds.Size.IsEqualApprox(box.Size) || Mathf.Abs(g.Sx * box.Size.X - wantWidth) > 0.01f || Mathf.Abs(g.Sy - wantSy) > 1e-4f)
                    if (err.Length == 0) err = $"grid {g.Grid} bounds {g.Bounds} at {g.Sx} x {g.Sy}";
                foreach (var (fill, sz, drawn) in s.PieceCorners())
                {
                    var uvs = new[] { Vector2.Zero, new Vector2(sz.X, 0), new Vector2(0, sz.Y), sz };
                    for (int k = 0; k < 4; k++)
                    {
                        var got = tt * drawn[k];
                        var p = sm * (fill * uvs[k]);
                        var want = new Vector2(wantX + box.Position.X * (wantSx - 1) + refNine.MapX(p.X), wantY + box.Position.Y * (wantSy - 1) + refNine.MapY(p.Y));
                        float d = (got - want).Length();
                        if (d > worst) worst = d;
                    }
                }
            }
        }
        Walk(made, bgc.Node.Transform * made.Transform, skin.Node.Transform * bgc.Node.Transform * made.Transform);
        worstCorner = worst;
        if (shapes == 0 && err.Length == 0) return "no visible shapes";
        return err;
    }

    static bool SameTransform(Transform2D a, Transform2D b) =>
        (a.X - b.X).Length() < 1e-3f && (a.Y - b.Y).Length() < 1e-3f && (a.Origin - b.Origin).Length() < 1e-3f;

    /// <summary>
    /// How far the drawn background is from the client's: width less (textWidth + 120), centre less Scaleform's
    /// Scale9GridInfo bounds centre (m_bgSkin.x + (box.x1 + box.x2) * 0.5 * Sx, sfr_render_05e.cpp:77-84), and worst drawn
    /// bitmap corner distance across every visible shape in the class. Also adds to <paramref name="fails"/> when any shape's
    /// grid context differs (<see cref="CheckShapes"/>).
    /// </summary>
    static (float Width, float Centre, float Corner) Fit(MovieClipNode node, System.Collections.Generic.List<string> fails = null, string what = "")
    {
        if (Banner(node) is not { } drawn || BoxAt(node) is not { } own) return (float.NaN, float.NaN, float.NaN);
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
        var at = bgc.Base;
        var box = new Rect2(at * own.Position, Vector2.Zero)
            .Expand(at * new Vector2(own.End.X, own.Position.Y))
            .Expand(at * new Vector2(own.Position.X, own.End.Y))
            .Expand(at * own.End);
        float wantSx = wantWidth / Mathf.Max(box.Size.X, 0.001f);
        float wantX = mid + 3 + (tw - Mathf.Ceil(tw + 5)) * 0.5f - wantWidth * 0.5f;
        float wantCentre = wantX + (box.Position.X + box.End.X) * 0.5f * wantSx;
        string why = CheckShapes(node, wantWidth, wantX, out float worstCorner);
        if (fails != null && why.Length > 0) fails.Add($"{what}: not sliced: {why} (corner off {worstCorner})");
        return (drawn.Size.X - wantWidth, drawn.Position.X + drawn.Size.X * 0.5f - wantCentre, worstCorner);
    }

    void Finish(System.Collections.Generic.List<string> fails)
    {
        GD.Print($"name tag skin: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
