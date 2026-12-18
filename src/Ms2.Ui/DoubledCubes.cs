using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The map cubes a field draws where its xblock has two or more MS2CubeProp entities at one position (Summer Leaf Hill,
/// 63000056_CS, has three such cells; KMS has 547 such positions on 80 maps, GMS2 474 on 72; Ms2.Ui.Tests/DoubledCubesTests).
/// The client keeps the first cube of a cell in its cube map (FUN_1410c1330, cubemapinformationservice_3.cpp) and leaves
/// the later one's entity as it is (FUN_1410cf160 @0x1410cf160, :4027-4051), so both draw, opaque, with z test and write
/// (ZFlags 15) and their tops in one plane. On the client the first one's picture holds still (client capture
/// 63000056_1042_719_1651_cubedup: the blue flowers of he_ground_grass_E05, the first of the cell under the player at
/// 1042, 719, 1651, in every frame of a burst); here the two fought for each pixel as the camera turned (GitHub issue #211). So the later cube at a position an earlier one took is not drawn: the field shows the first one, as the
/// client does. Its collision stays (the client keeps its actors).
/// <para>Only a plain cube takes part, a shown one that nothing hides or moves after the load: a trigger mesh or cube (its
/// event shows and hides it), an object weapon (picked up), a vibrate object (breaks), a lift, a ugc banner, a breakable
/// or a hide and seek entity keeps its draw, and its position is not taken. In a house or plot field the first cube is
/// the cell's map cube, which an owner's cube hides; the later one stays hidden with it there, where the client would
/// show it in the owner's cube (one more z-fight).</para>
/// Cleared with the field build that holds it.
/// </summary>
public sealed class DoubledCubes
{
    readonly HashSet<Vec3> taken = new();

    /// <summary>A shown MS2CubeProp that nothing hides, moves or breaks after the field load.</summary>
    public static bool Plain(FieldEntity e) =>
        e.HasMixin("MS2CubeProp") && e.Bool("IsVisible", true) && !e.Bool("IsObjectWeapon")
        && TriggerObjects.KindOf(e.HasMixin) == null
        && !FieldVibrates.Registers(e) && !e.HasMixin(LiftableObjects.Model) && !e.HasMixin(MouseInteract.UgcBannerMixin)
        && !e.HasMixin(BreakableObjects.Model)
        && !(e.HasMixin("MS2MapProperties") && e.Number("ObjectSearchIndex") is double n && n > 0);

    /// <summary>Takes the entity in the field's entity order: true when it is a plain cube at a position an earlier plain
    /// cube took, so its draw is left out.</summary>
    public bool Covers(FieldEntity e) => Plain(e) && !taken.Add(e.Position);

    /// <summary>The positions taken so far.</summary>
    public int Count => taken.Count;

    public void Clear() => taken.Clear();
}
