using System;
using System.Linq;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless run (res://tests/portal_theme_image.tscn, MS2_DATA = the data folder): verifies SpawnedPortalDraws replaces
/// Theme_Image_Plane's baked Item_Box_test.dds base map with the target field's minimap texture for every visible
/// Theme_Image_Plane portal model (Eff_Com_Portal_E, Eff_Com_Portal_E_Quest, Eff_Com_Portal_House) on type 6 (quest)
/// and named type 3 / 0x10 portals, while leaving unnamed type 3 portals on their baked texture
/// (CPortal::FUN_14169c280 / ApplyMinimapTexture, portal.cpp:198-240, 301-319; GMS2 @0x140bc6140 / @0x140bc5b60).
/// Quits with 0 when all checks hold, else 1.
/// </summary>
public partial class PortalThemeImageCheck : Node3D
{
    public override void _Ready()
    {
        int rc = 0;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            var spec = ModelBuilder.SharedSpec(Settings.NifXml);
            var builder = new ModelBuilder(spec, packs) { TextureArchives = [.. FieldBuilder.FieldTextureArchives] };
            var flats = new FlatLibrary(packs);
            var assets = AssetIndex.For(packs);

            var portals = new LivePortals(52010034, null, null, null);
            portals.Attach(Array.Empty<FieldEntity>());
            var draws = new SpawnedPortalDraws(packs, builder, flats, assets, this);
            draws.Bind(portals);

            var expectedMinimap = builder.TextureEntry(SpawnedPortalModel.ImageArchive, "map/minimap/02000095.dds");
            var expectedOther = builder.TextureEntry(SpawnedPortalModel.ImageArchive, "map/minimap/02000001.dds");
            var placeholderTex = builder.Texture("Item_Box_test.dds");
            if (expectedMinimap == null || expectedOther == null || placeholderTex == null)
                throw new InvalidOperationException($"missing test textures (minimap={expectedMinimap != null}, other={expectedOther != null}, placeholder={placeholderTex != null})");

            var cases = new (int Id, byte Type, string Model, int Target, string Owner, Texture2D Want)[]
            {
                (101, 6, "Eff_Com_Portal_E_Quest", 2000095, "", expectedMinimap),
                (102, 6, "Eff_Com_Portal_E", 2000095, "", expectedMinimap),
                (103, 6, "Eff_Com_Portal_House", 2000095, "", expectedMinimap),
                (104, 3, "Eff_Com_Portal_E", 2000095, "Host", expectedMinimap),
                (105, 0x10, "Eff_Com_Portal_E", 2000095, "Host", expectedMinimap),
                (106, 3, "Eff_Com_Portal_E", 2000095, "", placeholderTex),
                (107, 6, "Eff_Com_Portal_E", 2000001, "", expectedOther),
            };

            Texture2D ReadTex(int id)
            {
                var plane = GetNodeOrNull<MeshInstance3D>($"SpawnedPortal_{id}/Z/Theme_Image_Plane");
                if (plane?.MaterialOverride is not ShaderMaterial mat) return null;
                using var v = mat.GetShaderParameter("tex");
                return v.AsGodotObject() as Texture2D;
            }

            foreach (var c in cases)
            {
                portals.Apply(new FieldPortalMessage
                {
                    Mode = 0, Id = c.Id, Type = c.Type, Model = c.Model, TargetMap = c.Target, OwnerName = c.Owner,
                    Visible = true, Enabled = true,
                    Position = new System.Numerics.Vector3(0, 0, 0),
                    Dimension = new System.Numerics.Vector3(200, 200, 250),
                });
                var fxNode = GetNodeOrNull<Ms2Godot.Net.EffectInstance>("SpawnedPortal_" + c.Id);
                var got = ReadTex(c.Id);
                if (fxNode == null || got == null)
                {
                    GD.Print($"portal theme image: FAIL id={c.Id} {c.Model}: Theme_Image_Plane ShaderMaterial/tex missing");
                    rc = 1;
                    continue;
                }
                bool expectSwap = !ReferenceEquals(c.Want, placeholderTex);
                bool texOk = ReferenceEquals(got, c.Want) && (!expectSwap || !ReferenceEquals(got, placeholderTex));
                float wantScale = c.Type == 0x10 ? 1.5f : 1f;
                var gotScale = fxNode.GetNode<Node3D>("Z").Transform.Basis.Scale;
                bool scaleOk = Mathf.Abs(gotScale.X - wantScale) < 1e-4f
                    && Mathf.Abs(gotScale.Y - wantScale) < 1e-4f
                    && Mathf.Abs(gotScale.Z - wantScale) < 1e-4f;
                bool ok = texOk && scaleOk;
                GD.Print($"portal theme image: id={c.Id} type={c.Type} model={c.Model} owner='{c.Owner}' target={c.Target} swap={expectSwap} got={got.GetWidth()}x{got.GetHeight()} scale={gotScale.X:F2} wantScale={wantScale:F2} ok={ok}");
                if (!ok) rc = 1;
            }
            // two live portals sharing the same NIF (Eff_Com_Portal_E) targeting different maps keep distinct textures
            var tex102 = ReadTex(102);
            var tex107 = ReadTex(107);
            bool distinctOk = ReferenceEquals(tex102, expectedMinimap) && ReferenceEquals(tex107, expectedOther) && !ReferenceEquals(tex102, tex107);
            GD.Print($"portal theme image: simultaneous same-nif distinct targets (102=2000095 vs 107=2000001) ok={distinctOk}");
            if (!distinctOk) rc = 1;
            // moving a type 0x10 portal (mode 3) preserves its 1.5 scale
            portals.Apply(new FieldPortalMessage { Mode = 3, Id = 105, Position = new System.Numerics.Vector3(10, 20, 30), Rotation = new System.Numerics.Vector3(0, 0, 45) });
            var movedFx = GetNodeOrNull<Node3D>("SpawnedPortal_105/Z");
            var movedScale = movedFx?.Transform.Basis.Scale ?? Vector3.Zero;
            bool moveScaleOk = Mathf.Abs(movedScale.X - 1.5f) < 1e-4f
                && Mathf.Abs(movedScale.Y - 1.5f) < 1e-4f
                && Mathf.Abs(movedScale.Z - 1.5f) < 1e-4f;
            GD.Print($"portal theme image: moved id=105 scale={movedScale.X:F2} ok={moveScaleOk}");
            if (!moveScaleOk) rc = 1;
            draws.Detach();
        }
        catch (Exception e) { GD.Print("portal theme image: FAIL " + e); rc = 1; }
        GetTree().Quit(rc);
    }
}
