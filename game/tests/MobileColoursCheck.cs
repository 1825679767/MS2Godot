using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/mobile_colours.tscn, with <c>--rendering-method mobile</c>): a 3D view's values come out
/// unencoded, and go on following the world's environment after <see cref="GammaGuard"/> has converted its cameras (the field
/// changes its background, fog and ambient light all day). Two cameras draw one world in turn. The same holds on Forward+, where
/// Ms2Bloom converts. Quits with 0 when every colour is right, else 1.
/// </summary>
public partial class MobileColoursCheck : Node
{
    static readonly Color[] Colours = { new(0.5f, 0.25f, 0.75f), new(0.2f, 0.6f, 0.4f), new(0.9f, 0.1f, 0.3f) };

    int failures;

    public override void _Ready() => Run();

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async void Run()
    {
        var env = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colours[0] };
        var vp = new SubViewport { Size = new Vector2I(64, 64), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        AddChild(vp);
        vp.AddChild(new WorldEnvironment { Environment = env });
        var first = new Camera3D { Compositor = Ms2Bloom.GammaOut(), Current = true };
        var second = new Camera3D { Compositor = Ms2Bloom.GammaOut() };
        vp.AddChild(first);
        vp.AddChild(second);
        await Frames(20);
        for (int i = 0; i < Colours.Length; i++)
        {
            env.BackgroundColor = Colours[i];
            foreach (var cam in new[] { first, second })
            {
                cam.MakeCurrent();
                await Frames(4);
                Color c = vp.GetTexture().GetImage().GetPixel(32, 32), want = Colours[i].SrgbToLinear();   // Godot takes a background colour as sRGB
                bool ok = Mathf.Abs(c.R - want.R) < 0.02f && Mathf.Abs(c.G - want.G) < 0.02f && Mathf.Abs(c.B - want.B) < 0.02f;
                if (!ok) failures++;
                GD.Print($"mobile colours: {(ok ? "OK" : "FAIL")} colour {i}, camera {(cam == first ? 1 : 2)}: {c}, wanted {want}");
            }
        }
        GD.Print($"mobile colours: {RenderingServer.GetCurrentRenderingMethod()}: {(failures == 0 ? "PASS" : $"FAIL ({failures})")}");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }
}
