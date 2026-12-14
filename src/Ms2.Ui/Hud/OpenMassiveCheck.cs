using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>The world the OpenMassive checks read (WorldService, the field entry bytes, the local player, the scene).</summary>
public readonly record struct OpenMassiveFacts(
    bool Shutdown, bool HasPlayer, int PlayerPortals, int TippedPortals, bool HasFieldData, int FieldType, int InstanceType,
    int MassiveEventField, int StateId, int SubSceneId);

/// <summary>
/// The checks of the item function OpenMassive (@0x140d20710, unit_140d1ae30_itemfunctiondispatch.cpp:1782-1862) and of its box's
/// yes (UIMessageBox::HandleOpenMassiveButton @0x1419ff130, uimessagebox.cpp:2193-2253), in the client's order.
/// </summary>
public static class OpenMassiveCheck
{
    public enum Notice { None, Shutdown, AnotherPortal, TooManyPortals, CantOpen, InvalidState }

    public const string AnotherPortalKey = "s_msg_item_open_massive_error_another_portal",
        TooManyPortalsKey = "s_msg_item_open_massive_error_too_many_portal", CantOpenKey = "s_msg_item_open_massive_cant_open",
        InvalidStateKey = "s_msg_item_open_massive_invalid_state", OpenKey = "s_msg_item_open_massive_open",
        OpenWeddingKey = "s_msg_item_open_massive_open_wedding";
    /// <summary>Portals with a tip text (the massive event's) that the field may hold at once.</summary>
    public const int MaxTippedPortals = 10;
    /// <summary>DAT_143ab287c of a wedding hall.</summary>
    public const int WeddingInstanceType = 0xf;
    public const int IdleState = 1;

    /// <summary>The item's use: the notice that refuses it (None: it opens the box); <paramref name="silent"/> is the refusal
    /// without a notice (no field data, 0).</summary>
    public static Notice ForItem(in OpenMassiveFacts f, bool wedding, out bool silent)
    {
        silent = false;
        if (f.Shutdown) return Notice.Shutdown;
        if (f.PlayerPortals > 0) return Notice.AnotherPortal;
        if (f.TippedPortals >= MaxTippedPortals) return Notice.TooManyPortals;
        if (!f.HasFieldData) { silent = true; return Notice.None; }
        if (f.FieldType != 0) return Notice.CantOpen;                       // FUN_140930b10
        if (f.MassiveEventField == 1) return Notice.CantOpen;
        if (wedding ? f.InstanceType != WeddingInstanceType : !QuestCommon.FieldEntryAllows(f.FieldType, f.InstanceType)) return Notice.CantOpen;   // FUN_140930b70
        if (f.StateId != IdleState || f.SubSceneId != FieldReactors.FieldSubSceneId) return Notice.InvalidState;
        return Notice.None;
    }

    /// <summary>The box's yes: the shutdown, the portal under the player, the field type, the state and scene, the tipped portals.</summary>
    public static Notice ForConfirm(in OpenMassiveFacts f)
    {
        if (f.Shutdown) return Notice.Shutdown;
        if (f.PlayerPortals > 0) return Notice.AnotherPortal;
        if (f.FieldType != 0) return Notice.CantOpen;
        if (f.StateId != IdleState || f.SubSceneId != FieldReactors.FieldSubSceneId) return Notice.InvalidState;
        if (f.TippedPortals >= MaxTippedPortals) return Notice.TooManyPortals;
        return Notice.None;
    }

    public static string KeyOf(Notice n) => n switch
    {
        Notice.AnotherPortal => AnotherPortalKey, Notice.TooManyPortals => TooManyPortalsKey, Notice.CantOpen => CantOpenKey,
        Notice.InvalidState => InvalidStateKey, _ => null,
    };

    /// <summary>
    /// Picks the confirmation box format string for OpenMassive (unit_140d1ae30_itemfunctiondispatch.cpp:1849).
    /// Retail deviation (visible bug fix): when a weddingParty item's s_msg_item_open_massive_open_wedding key has no text
    /// in the data (absent on GMS2 or gated off by the Wedding feature on KMS), retail shows an empty box; fall back to
    /// s_msg_item_open_massive_open with the same arguments.
    /// </summary>
    public static string OpenBoxFormat(bool wedding, Func<string, string> common)
    {
        if (wedding)
        {
            string w = common?.Invoke(OpenWeddingKey);
            if (!string.IsNullOrEmpty(w)) return w;
        }
        return common?.Invoke(OpenKey) ?? "";
    }
}
