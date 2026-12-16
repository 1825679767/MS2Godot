using System.Text;
using Ms2.Formats.Model;
using Ms2.Formats.Nif;
using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// Whole-list sweep of every portal NIF carrying Theme_Image_Plane (CPortal::ApplyMinimapTexture @0x14169ba90,
/// portal.cpp:198-240; GMS2 @0x140bc5b60) and every non-portal prop referencing its placeholder texture
/// item_box_test.dds (CDropItem::SetIconTexture @dropitem.cpp:386).
/// </summary>
[DataFixture]
public class PortalThemeImageSweepTests
{
    static readonly string[] FieldTextureArchives = { "Resource/Model/Map", "Resource/Model/Textures", "Resource/Model/Effect" };

    static readonly string[] ExpectedVisiblePlaneNifs =
    {
        "bg/common/eff_com_portal_e.nif",
        "bg/common/eff_com_portal_e_quest.nif",
        "bg/common/eff_com_portal_house.nif",
    };

    static readonly string[] ExpectedCulledPlaneNifs =
    {
        "bg/common/eff_com_portal_e_wedding.nif",
        "bg/common/eff_com_portal_ox.nif",
    };

    static bool ContainsAsciiIgnoreCase(ReadOnlySpan<byte> hay, ReadOnlySpan<byte> needle)
    {
        if (needle.Length == 0) return true;
        if (hay.Length < needle.Length) return false;
        byte firstLo = (byte)(needle[0] | 0x20);
        int limit = hay.Length - needle.Length;
        for (int i = 0; i <= limit; i++)
        {
            if ((hay[i] | 0x20) != firstLo) continue;
            int j = 1;
            while (j < needle.Length && (hay[i + j] | 0x20) == (needle[j] | 0x20)) j++;
            if (j == needle.Length) return true;
        }
        return false;
    }

    static readonly byte[] ThemePlaneBytes = Encoding.ASCII.GetBytes("Theme_Image_Plane");
    static readonly byte[] ItemBoxTestBytes = Encoding.ASCII.GetBytes("item_box_test");

    [Test, GameData]
    public void EveryPortalModelWithThemeImagePlaneMatchesExpectedListAndAllPortalTexturesResolve()
    {
        var (packs, spec) = NifEnv.Open();
        var foundVisible = new List<string>();
        var foundCulled = new List<string>();
        var unresolvedTextures = new List<string>();
        int portalNifCount = 0;

        foreach (var archive in new[] { "Resource/Model/Effect", "Resource/Model/Map" })
        {
            foreach (var entry in packs.List(archive))
            {
                if (!entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
                bool isPortalName = entry.Contains("portal", StringComparison.OrdinalIgnoreCase)
                    || entry.Contains("potral", StringComparison.OrdinalIgnoreCase);
                if (!isPortalName) continue;
                portalNifCount++;

                var bytes = packs.Read(archive, entry);
                var nif = NifFile.Load(spec, bytes);
                var scene = EffectScene.Load(nif);

                foreach (var em in scene.Meshes)
                {
                    foreach (var kv in em.Mesh.Textures)
                    {
                        string baseName = Path.GetFileName(kv.Value.Replace('\\', '/'));
                        bool exists = FieldTextureArchives.Any(a =>
                        {
                            try { return packs.FindByFileName(a, baseName) != null; }
                            catch { return false; }
                        });
                        if (!exists) unresolvedTextures.Add($"{archive}::{entry} '{em.Mesh.Name}' {kv.Key}={kv.Value}");
                    }
                }

                var drawnPlane = scene.Meshes.FirstOrDefault(m => string.Equals(m.Mesh.Name, "Theme_Image_Plane", StringComparison.Ordinal));
                if (drawnPlane != null)
                {
                    foundVisible.Add(entry.ToLowerInvariant());
                    Assert.That(drawnPlane.Mesh.Maps.ContainsKey("base"), Is.True, $"{entry}: Theme_Image_Plane lacks base map");
                    Assert.That(drawnPlane.Mesh.Textures.TryGetValue("base", out var baseTex), Is.True, $"{entry}: Theme_Image_Plane lacks base texture");
                    Assert.That(baseTex, Does.EndWith("item_box_test.dds").IgnoreCase, $"{entry}: unexpected Theme_Image_Plane baked texture");
                    Assert.That(drawnPlane.Flips, Is.Empty, $"{entry}: Theme_Image_Plane should not have a flip controller");
                }
                else if (ContainsAsciiIgnoreCase(bytes, ThemePlaneBytes))
                {
                    foundCulled.Add(entry.ToLowerInvariant());
                }
            }
        }

        Assert.That(portalNifCount, Is.GreaterThanOrEqualTo(100));
        Assert.That(unresolvedTextures, Is.Empty);
        Assert.That(foundVisible.OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(ExpectedVisiblePlaneNifs));
        Assert.That(foundCulled.OrderBy(x => x, StringComparer.Ordinal), Is.EqualTo(ExpectedCulledPlaneNifs));
    }

    [Test, GameData]
    public void EveryNonPortalItemBoxTestModelHasNoThemeImagePlaneAndUsesItemIcon()
    {
        var (packs, spec) = NifEnv.Open();
        var unexpected = new List<string>();
        int dropModels = 0;

        foreach (var archive in new[] { "Resource/Model/Effect", "Resource/Model/Map", "Resource/Model/Item", "Resource/Model/Npc", "Resource/Model/Tool" })
        {
            foreach (var entry in packs.List(archive))
            {
                if (!entry.EndsWith(".nif", StringComparison.OrdinalIgnoreCase)) continue;
                var bytes = packs.Read(archive, entry);
                bool hasTheme = ContainsAsciiIgnoreCase(bytes, ThemePlaneBytes);
                bool hasPlaceholder = ContainsAsciiIgnoreCase(bytes, ItemBoxTestBytes);
                if (!hasTheme && !hasPlaceholder) continue;

                string lower = entry.ToLowerInvariant();
                if (ExpectedVisiblePlaneNifs.Contains(lower) || ExpectedCulledPlaneNifs.Contains(lower)) continue;

                if (hasTheme)
                {
                    unexpected.Add($"unexpected Theme_Image_Plane in {archive}::{entry}");
                    continue;
                }

                var md = ModelData.Load(NifFile.Load(spec, bytes));
                var placeholderMeshes = md.Meshes
                    .Where(m => m.Textures.Values.Any(v => v.Contains("item_box_test", StringComparison.OrdinalIgnoreCase)))
                    .Select(m => m.Name)
                    .ToList();
                if (placeholderMeshes.Count == 0) continue; // unattached texture block (e.g. eff_dropeffect_event.nif)

                dropModels++;
                bool hasItemIcon = placeholderMeshes.Any(n => n.StartsWith("Item_Icon", StringComparison.OrdinalIgnoreCase));
                if (!hasItemIcon) unexpected.Add($"non-Item_Icon item_box_test in {archive}::{entry}: [{string.Join(", ", placeholderMeshes)}]");
            }
        }

        Assert.That(dropModels, Is.GreaterThanOrEqualTo(10));
        Assert.That(unexpected, Is.Empty);
    }
}
