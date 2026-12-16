using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The GMS2 apartment window (0x4e75, movie uiapartmentdialog, <see cref="ApartmentDialogController"/>): the owned portal of
/// a sellType 2 group opens it (LiveSession.OpenApartmentDialog, PortalAction @0x140956aa0 → @0x1404f7cd0), OnEnterUgcMap
/// mode 1 shows its room number error (LiveSession.ApartmentEnterError, @0x140cf6010), a contract refills it, and a key
/// bound to action 0x493e2 moves to the own room while it is open. The KMS client never makes the window.
/// </summary>
public partial class HudScene
{
    ApartmentDialogController apartment;
    MovieDialog apartmentMovie;

    bool ApartmentOpen => apartmentMovie != null && apartment?.IsClosed == false;

    /// <summary>The session's apartment hooks and the contract refill; returns their undo.</summary>
    Action BindApartment(Net.LiveSession live)
    {
        Action onContract = () => { if (ApartmentOpen) apartment.OnContracted(); };
        live.HomeContracted += onContract;
        live.OpenApartmentDialog = OpenApartment;
        live.ApartmentEnterError = mode => ApartmentOpen && apartment.EnterError(mode, MessageBoxQueue.Layer);
        return () =>
        {
            live.HomeContracted -= onContract;
            live.OpenApartmentDialog = null;
            live.ApartmentEnterError = null;
            if (ApartmentOpen) apartment.Close();
        };
    }

    /// <summary>@0x1404f7cd0: the group's sellType 2 checked again (our caller did), OpenDialog(0x4e75) (0x140e46740), then the
    /// select (@0x140cf5e50: the portal's target, the portal and the group, and the group's row).</summary>
    void OpenApartment(int target, int portalId, int group)
    {
        var live = Net.LiveSession.Instance;
        if (live == null) return;
        // an open window only takes the select; the fill runs at the load (@0x140cf4b70) and on the UGC events
        if (ApartmentOpen) { apartment.Select(target, portalId, group); return; }
        if (GuideRefusesOpen("ApartmentDialog")) return;
        if (apartmentMovie != null)
        {
            apartmentMovie.Host.Unload();
            apartmentMovie.QueueFree();
            apartmentMovie = null;
        }
        var tables = hudModel.Tables;
        var keys = hudModel.Keys;
        var c = apartment = new ApartmentDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            FieldId = () => live.FieldId ?? 0,
            Maps = live.UgcMaps,
            Plots = () => live.FieldPlots,
            OwnPlot = () => !live.Home.HasNoHome && live.Home.Info is { } i ? (i.Field20, i.Field24) : null,
            OwnAccountId = () => live.OwnAccountId,
            MapText = id => tables.MapName(id) ?? "",     // CAddressTable::GetText = string table 3 (addresstable.cpp:192-196)
            CommonByKey = key => MessageBoxData.CommonByKey(key) ?? "",
            ActionKeyName = action => keys.GetKeyName(keys.FindKeyByActionAndPriority(action, 0)),
            KeyBound = (key, action) => keys.IsKeyBoundToAction(key, action),
            SetLastUsedPortal = id => live.PortalAction.LastUsed = id,
            SendMove = (t, portal, g, room) => live.PortalAction.SendMode0(t, portal, g, room, "", ""),
            RealEstateOpen = () => RealEstateOpen,
            OpenRealEstate = ToggleRealEstate,
        };
        c.Select(target, portalId, group);
        var m = apartmentMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (apartmentMovie == m) apartmentMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>The open window's key: action 0x493e2 moves to the own room.</summary>
    bool ApartmentKeys(InputEventKey k) => ApartmentOpen && ViewShown(apartmentMovie) && !Ms2.Ui.InputBlock.TextFieldFocused() && apartment.KeyPressed(IdOfKey(k));
}
