using Ms2.Formats.Model;
using System.Linq;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

public partial class LiveSession
{
    /// <summary>
    /// The world of the OpenMassive checks (unit_140d1ae30_itemfunctiondispatch.cpp:1782, uimessagebox.cpp:2193): the content
    /// shutdown, the portals the local player stands in (WorldService::FUN_141bc2c90 at its position), the field entry's two type
    /// bytes, the massive event flag, the player's state and the scene.
    /// The field's portals somebody opened (CPortal +0x178, the owner name of its packet) are counted for the limit of ten.
    /// </summary>
    public OpenMassiveFacts OpenMassiveWorld()
    {
        bool has = selfObject >= 0 && player != null && IsInstanceValid(player);
        int here = 0;
        if (has && Portals != null)
        {
            var at = World.FieldPortals.ToMs2(player.GlobalPosition);
            var pt = new Vec3(at.X, at.Y, at.Z);
            here = Portals.All.Count(p => p.Contains(pt));
        }
        return new OpenMassiveFacts(
            ContentShutdown.IsShutdown(InventoryController.OpenMassiveShutdownContent), has, here, Portals?.OwnedCount ?? 0, FieldDataKnown,
            CurrentFieldType, CurrentInstanceType, CurrentFieldData()?.MassiveEventField ?? 0,
            has ? InteractPlayerStateId() : 0, Ui.MovieLayerHost.Layers.CurrentSubScene);
    }
}
