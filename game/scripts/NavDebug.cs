using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Navigation;

namespace Ms2Godot;

/// <summary>
/// The debug draw of the field's navmesh (F9 toggles; --nav starts it on). The mesh comes from Ms2.Navigation and is built
/// on a worker thread when the draw is first switched on: nothing else needs one, so a field load builds none. Navmesh
/// units are metres with Y up; the game's world is 100 times that with the same axes, so a vertex is drawn at 100 x its
/// navmesh position.
/// </summary>
public partial class NavDebug : Node3D
{
    PackSet packs; AssetIndex assets; NifSpec spec; FlatLibrary flats; string xblock;
    Task<FieldNavigation> loading;   // null until the draw is first switched on
    readonly System.Threading.CancellationTokenSource cancel = new();
    public FieldNavigation Navigation { get; private set; }

    public static NavDebug Start(Node parent, PackSet packs, AssetIndex assets, NifSpec spec, FlatLibrary flats, string xblock, bool on)
    {
        var n = new NavDebug { Name = "NavDebug", packs = packs, assets = assets, spec = spec, flats = flats, xblock = xblock, Visible = false };
        parent.AddChild(n);
        n.SetProcess(false);
        if (on) n.Toggle();
        return n;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.F9 }) Toggle();
    }

    public void Toggle()
    {
        Visible = !Visible;
        if (!Visible || loading != null) return;
        var (p, a, sp, f, x, c) = (packs, assets, spec, flats, xblock, cancel.Token);
        loading = Task.Run(() => FieldNavigation.Build(p, a, sp, f, x, c), c);
        SetProcess(true);   // until the build is there to draw
    }

    // the field is gone: a build not yet in Recast is dropped
    public override void _ExitTree() => cancel.Cancel();

    public override void _Process(double delta)
    {
        if (!loading.IsCompleted) return;
        SetProcess(false);
        if (loading.IsCanceled) return;
        if (loading.IsFaulted) { GD.PushWarning("navmesh: " + loading.Exception?.GetBaseException().Message); return; }
        Navigation = loading.Result;
        if (Navigation == null) { GD.Print($"navmesh {xblock}: no navigation geometry"); return; }
        AddChild(new MeshInstance3D { Name = "NavMesh", Mesh = Build(Navigation.Mesh) });
    }

    static ArrayMesh Build(DotRecast.Detour.DtNavMesh nav)
    {
        var fill = new List<Vector3>(); var line = new List<Vector3>();
        for (int t = 0; t < nav.GetMaxTiles(); t++)
        {
            var tile = nav.GetTile(t);
            var d = tile?.data;
            if (d == null) continue;
            foreach (var poly in d.polys)
            {
                if (poly.GetPolyType() != DotRecast.Detour.DtPolyTypes.DT_POLYTYPE_GROUND) continue;
                Vector3 V(int i) => new(d.verts[poly.verts[i] * 3] * 100, d.verts[poly.verts[i] * 3 + 1] * 100 + 6, d.verts[poly.verts[i] * 3 + 2] * 100);
                for (int i = 2; i < poly.vertCount; i++) { fill.Add(V(0)); fill.Add(V(i - 1)); fill.Add(V(i)); }
                for (int i = 0; i < poly.vertCount; i++) { line.Add(V(i)); line.Add(V((i + 1) % poly.vertCount)); }
            }
        }
        var mesh = new ArrayMesh();
        void Surface(List<Vector3> v, Mesh.PrimitiveType type, Color c)
        {
            if (v.Count == 0) return;
            var arr = new Godot.Collections.Array(); arr.Resize((int)Mesh.ArrayType.Max);
            arr[(int)Mesh.ArrayType.Vertex] = v.ToArray();
            mesh.AddSurfaceFromArrays(type, arr);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = c.LinearToSrgb(), CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                Transparency = c.A < 1 ? BaseMaterial3D.TransparencyEnum.Alpha : BaseMaterial3D.TransparencyEnum.Disabled,
                NoDepthTest = false,
            });
        }
        Surface(fill, Mesh.PrimitiveType.Triangles, new Color(0.1f, 0.7f, 1f, 0.28f));
        Surface(line, Mesh.PrimitiveType.Lines, new Color(0.9f, 1f, 1f, 0.9f));
        return mesh;
    }
}
