using System.Collections.Generic;
using Godot;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/blob_shadow_writes.tscn) that a simple shadow writes its strength only when the value changes:
/// an owner walking on flat ground re-casts every frame but keeps one strength, so after the first frame nothing is written;
/// lifted 200 units the strength fades and is written again with the fade's value. A walking owner's cast allocates under
/// <see cref="Bound"/> bytes (the ray result was a new tracked Dictionary per cast), lands on the floor with the lift, and
/// skips an owner that is a body standing in the ray. Quits with 0 when all hold, else 1.
/// </summary>
public partial class BlobShadowWritesCheck : Node3D
{
    const long Bound = 32;
    Node3D owner;
    BlobShadow shadow, bodyShadow;
    int frame;
    long startWrites;
    ulong liftedAt;
    readonly List<string> fails = new();

    public override void _Ready()
    {
        BlobShadow.Load(PackSet.Shared(Settings.DataDir));
        var floor = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0 };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(100000, 10, 100000) }, Position = new Vector3(0, -5, 0) });
        AddChild(floor);
        owner = new Node3D { Position = new Vector3(0, 0, 0) };
        AddChild(owner);
        shadow = BlobShadow.Add(owner, 50f);
        if (shadow == null) { GD.PrintErr("blob shadow writes: no shadow (texture missing?)"); GetTree().Quit(1); return; }
        // an owner that is a body: its own box is in the ray's way, the shadow lands on the floor under it
        var body = new StaticBody3D { CollisionLayer = 1, CollisionMask = 0, Position = new Vector3(-500, 0, 0) };
        body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(20, 40, 20) }, Position = new Vector3(0, 20, 0) });
        AddChild(body);
        bodyShadow = BlobShadow.Add(body, 50f, 1f);
        startWrites = BlobShadow.StrengthWrites;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (shadow == null) return;
        // the shadow casts once a drawn frame, and a slow frame runs several physics steps: after the lift wait for drawn ones
        if (frame < 63 || Engine.GetProcessFrames() >= liftedAt + 3) frame++;
        else return;
        if (frame <= 60) owner.Position += new Vector3(5, 0, 0);   // past MovedSq: a cast every frame
        else if (frame == 61) { owner.Position = new Vector3(owner.Position.X, 200, 0); liftedAt = Engine.GetProcessFrames(); }
        else if (frame == 64)
        {
            long walked = BlobShadow.StrengthWrites - startWrites;
            var mat = (ShaderMaterial)shadow.MaterialOverride;
            float shown = (float)mat.GetShaderParameter("strength");
            float fade = 1f - Mathf.Clamp(200f / BlobShadow.FadeHeight, 0f, 1f) * (1f - BlobShadow.FadeScale);
            float want = BlobShadow.Strength * fade;
            GD.Print($"blob shadow writes: {walked} strength writes over 60 walked frames and a lift, shown {shown:F4} want {want:F4}");
            if (walked != 3) fails.Add($"{walked} writes, want 3 (one on each shadow's first cast, one after the lift)");
            if (Mathf.Abs(shown - want) > 1e-6f) fails.Add($"strength {shown} after the lift, want {want}");
            if (!bodyShadow.Visible || Mathf.Abs(bodyShadow.GlobalPosition.Y - 11f) > 0.01f)
                fails.Add($"the body owner's shadow at y {bodyShadow.GlobalPosition.Y} (shown {bodyShadow.Visible}), want the floor + 11");

            // the cast itself: an owner walking on the floor, the shadow's frame called directly
            owner.Position = new Vector3(0, 0, 0);
            void Walk() { owner.Position += new Vector3(5, 0, 0); shadow._Process(1.0 / 60); }
            for (int i = 0; i < 20; i++) Walk();
            long b0 = System.GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 200; i++) Walk();
            long per = (System.GC.GetAllocatedBytesForCurrentThread() - b0) / 200;
            GD.Print($"blob shadow writes: {per} B a cast");
            if (per >= Bound) fails.Add($"a cast allocates {per} B");
            if (!shadow.Visible || Mathf.Abs(shadow.GlobalPosition.Y - 13f) > 0.01f || Mathf.Abs(shadow.GlobalPosition.X - owner.Position.X) > 0.01f)
                fails.Add($"the walked shadow at {shadow.GlobalPosition} (shown {shadow.Visible}), want under {owner.Position} at the floor + 13");
            foreach (var f in fails) GD.PrintErr("blob shadow writes: " + f);
            GD.Print(fails.Count == 0 ? "blob shadow writes: OK" : "blob shadow writes: FAIL");
            GetTree().Quit(fails.Count == 0 ? 0 : 1);
        }
    }
}
