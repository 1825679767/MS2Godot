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
            var placeholderTex = builder.Texture("Item_Box_test.dds");
            if (expectedMinimap == null || placeholderTex == null)
                throw new InvalidOperationException($"missing test textures (minimap={expectedMinimap != null}, placeholder={placeholderTex != null})");

            var cases = new (int Id, byte Type, string Model, int Target, string Owner, bool ExpectSwap)[]
            {
                (101, 6, "Eff_Com_Portal_E_Quest", 2000095, "", true),
                (102, 6, "Eff_Com_Portal_E", 2000095, "", true),
                (103, 6, "Eff_Com_Portal_House", 2000095, "", true),
                (104, 3, "Eff_Com_Portal_E", 2000095, "Host", true),
                (105, 0x10, "Eff_Com_Portal_E", 2000095, "Host", true),
                (106, 3, "Eff_Com_Portal_E", 2000095, "", false),
            };

            foreach (var c in cases)
            {
                portals.Apply(new FieldPortalMessage
                {
                    Mode = 0, Id = c.Id, Type = c.Type, Model = c.Model, TargetMap = c.Target, OwnerName = c.Owner,
                    Visible = true, Enabled = true,
                    Position = new System.Numerics.Vector3(0, 0, 0),
                    Dimension = new System.Numerics.Vector3(200, 200, 250),
                });
                var fxNode = GetNodeOrNull<Node3D>("SpawnedPortal_" + c.Id);
                var plane = fxNode?.GetNodeOrNull<MeshInstance3D>("Z/Theme_Image_Plane");
                if (plane?.MaterialOverride is not ShaderMaterial mat)
                {
                    GD.Print($"portal theme image: FAIL id={c.Id} {c.Model}: Theme_Image_Plane ShaderMaterial missing");
                    rc = 1;
                    continue;
                }
                using var v = mat.GetShaderParameter("tex");
                var got = v.AsGodotObject() as Texture2D;
                var want = c.ExpectSwap ? expectedMinimap : placeholderTex;
                bool ok = ReferenceEquals(got, want) && (!c.ExpectSwap || !ReferenceEquals(got, placeholderTex));
                GD.Print($"portal theme image: id={c.Id} type={c.Type} model={c.Model} owner='{c.Owner}' swap={c.ExpectSwap} got={got?.GetWidth()}x{got?.GetHeight()} ok={ok}");
                if (!ok) rc = 1;
            }
            draws.Detach();
        }
        catch (Exception e) { GD.Print("portal theme image: FAIL " + e); rc = 1; }
        GetTree().Quit(rc);
    }
}
