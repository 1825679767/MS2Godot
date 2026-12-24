using System;
using System.Collections.Generic;
using Ms2.Formats.Model;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// The own home's mark (UIMinimapDialog m_return): BuildReturn (@0x141a3dda0, uiminimapentity.cpp:2730-2745) makes it in
/// BuildEntities when MyPC::GetHomePosition gives a point, and UpdateReturn (@0x141a3a9a0, :2009-2036) moves, drops or makes it
/// on a plot bought (vfunc_ugc_5, UpdateReturn(false)) or given up (vfunc_ugc_6, UpdateReturn(true)).
/// </summary>
public sealed partial class MinimapController
{
    /// <summary>MyPC::GetHomePosition (@0x141528020, mypc.cpp:2140-2157): the own plot's point on this field, else null
    /// (<see cref="HomePositionOf"/>).</summary>
    public Func<Vec3?> HomePosition = () => null;

    /// <summary>MyPC::GetHomeAddress, the mark's tooltip (UIMinimapEntity::GetText type 4).</summary>
    public Func<string> HomeAddress = () => "";

    Mark home;      // m_return

    /// <summary>The own home's mark (m_return); null when there is none.</summary>
    public Mark HomeMark => home;

    /// <summary>
    /// MyPC::GetHomePosition: a home (HasNoHome false) whose map (+0x20) is the current field, and the sale post of its group
    /// (+0x24) there: CubeMapInformationService::TryGetHouseMarkPosition (@0x1410d33a0, cubemapinformationservice_3.cpp:1439)
    /// reads f238[group].m_pt, which FUN_1410bbf20 (:3189) set to the field's MS2SalePost entity of that CubeSalableGroup
    /// (a later post of the group replaces an earlier one). Null otherwise.
    /// </summary>
    public static Vec3? HomePositionOf(OwnHome home, int? fieldId, System.Collections.Generic.IEnumerable<FieldEntity> entities)
    {
        if (home == null || home.HasNoHome || home.Info is not { } info || fieldId != info.Field20 || entities == null) return null;
        return SalePostPosition(info.Field24, entities);
    }

    /// <summary>TryGetHouseMarkPosition's point for a group: the field's last MS2SalePost entity of that CubeSalableGroup.</summary>
    public static Vec3? SalePostPosition(int group, System.Collections.Generic.IEnumerable<FieldEntity> entities)
    {
        Vec3? at = null;
        if (entities == null) return null;
        foreach (var e in entities)
            if (e.HasMixin("MS2SalePost") && int.TryParse(e.Get("CubeSalableGroup"), out int g) && g == group) at = e.Position;
        return at;
    }

    /// <summary>
    /// The marks of a field's apartment buildings, which only the global client has (its 0x140deebf0, as the field's marks are
    /// built): one for each sale post whose group is sold as an apartment (sellType 2) and shows its house mark (hideEmoticon
    /// off). The house marks are kept by group, so a later post of a group replaces an earlier one. The tooltip is the house
    /// mark's address, the field's name.
    /// </summary>
    public static IEnumerable<Mark> ApartmentMarks(IEnumerable<FieldEntity> entities, Func<int, UgcMapTable.UgcGroup> groupOf, string mapName)
    {
        var posts = new SortedDictionary<int, Vec3>();
        foreach (var e in entities)
            if (e.HasMixin("MS2SalePost"))
                posts[int.TryParse(e.Get("CubeSalableGroup"), out int g) ? g : 0] = e.Position;
        foreach (var (group, at) in posts)
            if (groupOf(group) is { SellType: 2, HideEmoticon: false } row)
                yield return new Mark
                {
                    Entity = MinimapIcons.Apartment(DropPickup.IsMeratId(row.ContractPriceItemCode)), Position = () => at,
                    TooltipText = mapName, GroupType = 5,
                };
    }

    /// <summary>BuildReturn: with a home point, a UIMinimapEntity of type 4, icon my_home, layer myhome, shown, through
    /// FUN_141a3e7d0; kept as m_return when its entity was made.</summary>
    void BuildReturn()
    {
        if (HomePosition() is not { } at) return;
        var m = new Mark { Entity = MinimapIcons.MyHome, Position = () => at, GroupType = 4 };
        CreateMark(m);
        if (m.Clip != null) home = m;
    }

    /// <summary>
    /// UpdateReturn: nothing before the movie (m_30; here also before the field image, whose BuildEntities makes the mark). A
    /// mark that is kept moves to the home point (ProjectClip) unless <paramref name="remove"/> or there is no point; then
    /// removeEntity and m_return is cleared. Without a mark and not removing, BuildReturn.
    /// </summary>
    public void UpdateReturn(bool remove)
    {
        if (Host?.Entity == null || !fieldLoaded) return;
        if (home != null)
        {
            if (!remove && HomePosition() is { } at && home.Clip != null)
            {
                home.Position = () => at;
                if (ProjectClip(at, home.Clip)) home.Visible = true;
                return;
            }
            if (home.Clip != null) Host.Invoke("removeEntity", home.Clip);
            home.Clip = null;
            home = null;
        }
        else if (!remove) BuildReturn();
    }

    /// <summary>RemoveAllEntities' part for m_return: its entity removed and the mark cleared.</summary>
    void RemoveReturn()
    {
        if (home?.Clip != null) Host.Invoke("removeEntity", home.Clip);
        home = null;
    }
}
