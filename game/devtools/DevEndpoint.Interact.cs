#if MS2_DEVTOOLS
using Ms2.Devtools;
using Ms2.Formats.Model;
using Ms2Godot.Net;
using System.Text.Json.Nodes;

namespace Ms2Godot;

public partial class DevEndpoint
{
    /// <summary>interact {action=list|use, object, row, max, force}: see <see cref="InteractCommand.Run"/>.</summary>
    JsonNode Interact(Request r)
    {
        var live = LiveSession.Instance;
        if (live == null || !live.HasOwnPlayer) return InteractCommand.Run(r, null, false, default, 0, () => 0);
        var p = live.OwnPositionMs2;
        return InteractCommand.Run(r, live.InteractObjects, true, new Vec3(p.X, p.Y, p.Z), live.FieldId ?? 0, () => live.InteractSends);
    }
}
#endif
