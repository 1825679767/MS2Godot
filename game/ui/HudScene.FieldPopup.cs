using System;
using System.Collections.Generic;
using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>
/// The popup menu on a player clicked in the field: OnRightMouseDown (@0x141a8a010, uipartydialog.cpp:3619) and
/// FUN_141a8ab90 (:3760). A right press the HUD's movies did not take picks the field under the cursor; the PCs hit are
/// sorted by their screen distance to the cursor (Unk_PdCursor, :3604) and the first one opens the menu in mode 1 with
/// flags 0x3f3fe (<see cref="PopupMenuController.OpenOnFieldPc"/>), a pet in mode 1 with flags 0xc00 (the own summoned pet)
/// or 0x440 (<see cref="PopupMenuController.OpenOnFieldPet"/>). Nothing picked closes the menu (ClosePopupMenu).
/// MS2-FUNCTIONAL: the client picks the scene's meshes (CameraMgr::FUN_140af0850, NiPick); here the ray meets the PCs'
/// and the npcs' controller capsules (collision layers PcLayer and NpcLayer, and group 5's layer: a pet's row has the capsule
/// ignore, so its controller is in group 5 (NpcPresence.ControllerGroup) as a dead npc's is; an npc that is no pet opens
/// nothing, as FUN_141a8ab90's DynamicCast&lt;CPet&gt; fails on it). Non-GameObject hits then check visible MS2UccProp
/// wall-poster banners (FUN_141a8b460, :3866-3890 -> PopUpMenuForBanner, :3814-3827 -> <see cref="PopupMenuController.OpenForBanner"/>).
/// NOT A GAP: FUN_141a8b670 (:3893, the interact objects of tag 0x72f49865) -> FUN_141a8b190 (:3830-3862) returns false
/// before any popup unless the service region DAT_143ab0248 is 3 (:3835, the China service); the KMS (0) and global (2)
/// clients never open the guild house poster's mode 2 menu, so the click falls through as it does here.
/// The scene entity property lookup (:3676-3686, property 0x85b708e6 of the picked mesh's entity -> FindObjectById) is the dead
/// PC's tombstone (pc.cpp:4084; breakableobject.cpp:254, worldservice_1.cpp:10464 are the only other readers): its pick body
/// (<see cref="Ms2Godot.Movement.PlayerTombstone.OwnerOf"/>) opens the PC's menu after the PCs, pets and banners the earlier loops take.
/// </summary>
public partial class HudScene
{
    readonly FieldPopupPick popupPick = new();

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true } mb) return;
        if (!OnFieldRightMouseDown(mb.Position)) return;
        GetViewport().SetInputAsHandled();
    }

    /// <summary>OnRightMouseDown at a window position; true when a menu was opened. <paramref name="tapped"/> is given for a finger that
    /// was held there: the player a tap there means, 0 for none (<see cref="TouchRoute.Held"/>).</summary>
    bool OnFieldRightMouseDown(Vector2 at, int? tapped = null)
    {
        if (!FieldPopupAllowed(out var me, out var camera)) return false;
        var space = me.GetWorld3D().DirectSpaceState;
        var from = camera.ProjectRayOrigin(at);
        var to = from + camera.ProjectRayNormal(at) * 20000f;
        // made only for something that has a menu: a new movie is a window more, and takes the finger off the touch stick
        PopupMenuController Menu()
        {
            var made = EnsurePopupMenu();
            PlaceFieldPopup(made, camera);
            return made;
        }
        bool Pc(ulong id) => tapped is { } t ? OpenHeldPopup(Menu, me, id, t) : OpenFieldPcPopup(Menu, me, id);
        var dir = camera.ProjectRayNormal(at);
        if (popupPick.Run(space, from, to, id => camera.UnprojectPosition(InstancePosition(id)).DistanceTo(at),
                id => Pc(id) || OpenFieldPetPopup(Menu, id),
                () => tapped is > 0 and var beside && OpenPlayerPopup(Menu, beside) || OpenFieldBannerPopup(Menu, from, dir, at), Pc)) return true;
        popupMenu?.ClosePopup();                                    // ClosePopupMenu (:3690)
        return false;
    }

    /// <summary>A held finger's ray met a body: the menu of the player a tap there means, else the body's own. False for no player's body
    /// and for a player the screen does not show.</summary>
    bool OpenHeldPopup(Func<PopupMenuController> menu, Player me, ulong id, int tapped)
    {
        int met = 0;
        if (me.GetInstanceId() != id)
        {
            if (Ms2Godot.Net.LiveSession.Instance is not { } live || live.PopupTargetOf(id, (_, _) => "") is not { } t) return false;
            met = live.PcUnseen(t.ObjectId) ? 0 : t.ObjectId;
            if (met == 0 && tapped == 0) return false;
        }
        int player = TouchRoute.Held(met, tapped);
        return player == 0 ? OpenFieldPcPopup(menu, me, id) : OpenPlayerPopup(menu, player);
    }

    bool FieldPopupAllowed(out Player me, out Camera3D camera)
    {
        (me, camera) = (null, null);
        if (hudModel == null || Ms2.Ui.InputBlock.SceneHeld || Ms2.Ui.InputBlock.PhotoModeActive) return false;
        me = GetTree().GetFirstNodeInGroup(Player.Group) as Player;
        // FUN_141a8b910 (:3923): not in states 0x3f and 0xe
        if (me == null || me.ClientStateId is 0x3f or 0xe) return false;
        camera = GetViewport().GetCamera3D();
        // the sub-scene 0x620001f opens nothing (:3633)
        return camera != null && Ms2Godot.Net.LiveSession.Instance?.Guide?.World.SubSceneId != 0x620001f;
    }

    static Vector3 InstancePosition(ulong id) => GodotObject.InstanceFromId(id) is Node3D n ? n.GlobalPosition : default;

    /// <summary>FUN_141a8ab90 for a PC: the own PC (GetTargetKind 1) or another player's (2); false for anything else.</summary>
    bool OpenFieldPcPopup(Func<PopupMenuController> menu, Player me, ulong id)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (me.GetInstanceId() == id)
        {
            var self = hudModel.Player;
            var p = me.GlobalPosition;
            long own = live?.CharacterId ?? 0;
            menu().OpenOnFieldPc((long)id, 1, new PopupMenuTarget
            {
                World = new System.Numerics.Vector3(p.X, -p.Z, p.Y), Name = self.Name ?? "", CharacterId = own, AccountId = live?.OwnAccountId ?? 0,
                Level = (ushort)self.Level, Alive = !(live?.Me.Dead ?? self.HpCur <= 0), JobGroup = self.JobGroup,
                JobCode = self.SubJob, Trophy = (int)(live?.AchieveSum ?? 0),
                Image = Ms2Godot.Net.ProfileImageService.Images.Path(own, "", true),
            });
            return true;
        }
        if (live?.PopupTargetOf(id, (cid, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(cid, picture, true)) is not { } t)
            return false;
        OpenOtherPlayerPopup(menu(), t.ObjectId, t.Target);
        return true;
    }

    /// <summary>The menu of another player by its object id; false when it is not in the field.</summary>
    bool OpenPlayerPopup(Func<PopupMenuController> menu, int objectId)
    {
        if (Ms2Godot.Net.LiveSession.Instance?.PopupTargetOf(objectId, (cid, picture) => Ms2Godot.Net.ProfileImageService.Images.Path(cid, picture, true)) is not { } target)
            return false;
        OpenOtherPlayerPopup(menu(), objectId, target);
        return true;
    }

    static void OpenOtherPlayerPopup(PopupMenuController menu, int objectId, PopupMenuTarget target)
    {
        target.AccountId = Ms2Godot.Net.LiveSession.Instance?.OtherUserInField(target.CharacterId)?.AccountId ?? 0;
        menu.OpenOnFieldPc(objectId, 2, target);
    }

    /// <summary>FUN_141a8ab90 for a pet (GetTargetKind 5): false when the collider is no pet's or another pet's owner is not
    /// in the field (FindPCById fails).</summary>
    bool OpenFieldPetPopup(Func<PopupMenuController> menu, ulong id)
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        if (live?.PetPopupOf(id, hudModel.Player.Name, npcId => hudModel.Tables.StringTableText(Ms2.Ui.Items.PetActor.PetNameTable, npcId)) is not { } p)
            return false;
        menu().OpenOnFieldPet(p.ObjectId, p.Own, p.Target, p.Pet);
        return true;
    }

    /// <summary>MS2UccProp pick (FUN_141a8b460 @0x141a8b460, uipartydialog.cpp:3866-3890): a shown wall-poster banner's mesh
    /// under the ray takes the click, its banner id given to PopUpMenuForBanner (@0x141a8b020, :3814-3827,
    /// <see cref="PopupMenuController.PopUpMenuForBanner"/>), which checks the field scene (0x620000c) and
    /// CUgcManager::GetRegistBanner itself. False when no banner was hit.</summary>
    bool OpenFieldBannerPopup(Func<PopupMenuController> menu, Vector3 rayOrigin, Vector3 rayDir, Vector2 at)
    {
        int bannerId = 0;
        bool picked = GetTree().GetFirstNodeInGroup(Field.Group) is Field field && field.Banners != null
            ? field.Banners.TryPickBanner(rayOrigin, rayDir, out bannerId)
            : Ms2Godot.Net.LiveSession.Instance?.BannerRegistry is { Count: > 0 } reg
              && TryPickRegistryBanner(reg, rayOrigin, rayDir, out bannerId);
        if (!picked) return false;
        return menu().PopUpMenuForBanner(bannerId, at.X / u, at.Y / u, MovieLayerHost.Layers.InFieldScene,
            ugc?.GetRegisteredBanner(bannerId), hudModel.HasLocalPlayer ? hudModel.Player : null);
    }

    static bool TryPickRegistryBanner(UgcBannerRegistry reg, Vector3 rayOrigin, Vector3 rayDir, out int bannerId)
    {
        var o = World.FieldPortals.ToMs2(rayOrigin);
        var d = World.FieldPortals.ToMs2(rayDir);
        return reg.TryPickBanner(
            new System.Numerics.Vector3((float)o.X, (float)o.Y, (float)o.Z),
            new System.Numerics.Vector3((float)d.X, (float)d.Y, (float)d.Z),
            out bannerId);
    }

    /// <summary>The menu's target on the screen (UIPopUpMenu::vfunc_15, uipartydialog.cpp:1854-1857) by its entity key: the own player's
    /// instance id, else the object id of another player or a pet. A place behind the camera has no screen place in the client's
    /// projection; it counts as past the lower edge, where the camera's own side of the field is.</summary>
    (bool Shown, float X, float Y)? FieldPopupPlace(long key)
    {
        if (GetViewport()?.GetCamera3D() is not { } camera) return null;
        System.Numerics.Vector3? place = null;
        if (GetTree().GetFirstNodeInGroup(Player.Group) is Player me && (long)me.GetInstanceId() == key)
            place = new System.Numerics.Vector3(me.GlobalPosition.X, -me.GlobalPosition.Z, me.GlobalPosition.Y);
        else if (key is > 0 and <= int.MaxValue)
            place = Ms2Godot.Net.LiveSession.Instance?.PopupTargetPlace((int)key);
        if (place is not { } w) return null;
        var g = new Vector3(w.X, w.Z, -w.Y);
        if (camera.IsPositionBehind(g)) return (false, 0.5f, 2f);
        var at = camera.UnprojectPosition(g);
        var size = GetViewport().GetVisibleRect().Size;
        float x = at.X / size.X, y = at.Y / size.Y;
        return (x is >= 0 and <= 1 && y is >= 0 and <= 1, x, y);
    }

    System.Action unwatchFieldPopup;

    /// <summary>The removals that close the menu: another player's or a pet's object (vfunc_o70_2, uipartydialog.cpp:1864) and a player's
    /// proxy (vfunc_4, :1920).</summary>
    void WatchFieldPopup(Ms2Godot.Net.LiveSession live)
    {
        System.Action<int> gone = id => popupMenu?.OnEntityRemoved(id);
        System.Action<long> proxyGone = id => popupMenu?.OnProxyRemoved(id);
        live.FieldPcLeft += gone;
        live.NpcRemoved += gone;
        live.PlayerProxyRemoved += proxyGone;
        unwatchFieldPopup = () => { live.FieldPcLeft -= gone; live.NpcRemoved -= gone; live.PlayerProxyRemoved -= proxyGone; };
    }

    /// <summary>Open's mode 1 inputs: CameraMgr::FUN_140af0700 at the movie's stage units, GetCameraHeightOffset of the
    /// field camera (nearest m_58, farthest m_54, distance m_50) in stage units, and OffsetPcPopupMenu.</summary>
    void PlaceFieldPopup(PopupMenuController menu, Camera3D camera)
    {
        slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs);
        menu.OffsetPcPopupMenu = slotConstants.Float("OffsetPcPopupMenu", 0f);
        menu.WorldToMovie = w =>
        {
            var g = new Vector3(w.X, w.Z, -w.Y);
            if (camera.IsPositionBehind(g)) return null;
            var p = camera.UnprojectPosition(g);
            return (p.X / u, p.Y / u);
        };
        menu.ScreenPlace = FieldPopupPlace;
        menu.MenuHeightOffset = () =>
        {
            if (GetTree().GetFirstNodeInGroup(Field.Group) is not Field f) return 0;
            uint screenH = (uint)GetViewport().GetVisibleRect().Size.Y;
            return PopupMenuController.CameraHeightOffset(Field.MinCameraDistance, f.CameraFarthest, f.CameraDistance, screenH) / u;
        };
    }
}

/// <summary>
/// The field popup's pick order (OnRightMouseDown, uipartydialog.cpp:3619-3690): the ray's colliders, the PCs and pets sorted by their
/// screen distance to the cursor, then the wall-poster banners, then the tombstones' scene entity lookup (:3676-3686), whose
/// pick body names the dead PC (<see cref="Ms2Godot.Movement.PlayerTombstone.OwnerOf"/>). Split from the scene so a check can drive it
/// with a ray instead of a mouse event.
/// </summary>
sealed class FieldPopupPick
{
    readonly RayQuery ray = RayQuery.CastRay(Ms2Godot.Movement.MoveConfig.PcLayer | Ms2Godot.Movement.MoveConfig.NpcLayer
        | 1u << Ms2Godot.World.NpcPresence.DeadGroup | Ms2Godot.Movement.PlayerTombstone.PickLayer);
    readonly List<(float Distance, ulong Id)> hits = new();
    readonly List<ulong> tombs = new();

    /// <summary>Casts the ray and offers the hits in the client's order; true when one of the openers took it.</summary>
    /// <param name="distance">The screen distance of a collider's body to the cursor.</param>
    /// <param name="openPcOrPet">FUN_141a8ab90 on a PC or pet collider.</param>
    /// <param name="openBanner">The wall-poster banner pick.</param>
    /// <param name="openPc">The PC menu of a tombstone's owner.</param>
    public bool Run(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 to, System.Func<ulong, float> distance,
        System.Func<ulong, bool> openPcOrPet, System.Func<bool> openBanner, System.Func<ulong, bool> openPc)
    {
        hits.Clear();
        tombs.Clear();
        ray.Set(from, to, default);
        ray.Ex.Clear();
        for (int i = 0; i < 16; i++)
        {
            ray.Query.Exclude = ray.Ex;
            using var hit = space.IntersectRay(ray.Query);
            if (hit.Count == 0) break;
            var rid = (Rid)hit[PhysicsKeys.Rid];
            ulong id = (ulong)hit[PhysicsKeys.ColliderId];
            ray.Ex.Add(rid);
            if (Ms2Godot.Movement.PlayerTombstone.OwnerOf(id) is { } tombOwner) { tombs.Add(tombOwner); continue; }
            hits.Add((distance(id), id));
        }
        hits.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        foreach (var (_, id) in hits)
            if (openPcOrPet(id)) return true;
        if (openBanner()) return true;
        // the scene entity property lookup (:3676-3686): a tombstone's mesh is no object's own, its entity names the PC
        foreach (var owner in tombs)
            if (openPc(owner)) return true;
        return false;
    }
}
