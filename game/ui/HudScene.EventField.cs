using Godot;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The enter event field button (UIEnterEventFieldDialog, 0x4f00, uientereventfielddialog.cpp): the running EventFieldPopup game
/// event opens it (GameEventEventFieldPopupCli::OnStart) and closes it (vfunc_6); the game scene's open list shows it again while
/// CUIService keeps an event field (uiservice.cpp:757); the minimap's load lays it out (uiminimapentity.cpp:1120).
/// </summary>
public partial class HudScene
{
    EnterEventFieldDialogController enterEventField;   // kept between opens, as the client's dialog object is
    MovieDialog enterEventFieldMovie;
    Action unwatchEventField;
    string eventFieldXBlock;                           // the field data UpdateVisible reads, cached per field
    FieldData eventFieldData;

    /// <summary>Scripted runs: whether the "Go to Event Map" dialog is up.</summary>
    public bool EnterEventFieldOpenScripted => enterEventFieldMovie != null && enterEventField is { Closing: false };

    /// <summary>Scripted runs: the top-right event row (table/alignwidget.xml's first widget) as laid out, per entity its stage x, y,
    /// width, visibility, editAlign and whether the align widgets hold it; null for an entity not loaded.</summary>
    public (string Name, int X, int Y, int W, bool Visible, int EditAlign, bool Held)?[] EventRowScripted()
    {
        Ms2.Ui.UiController[] row = { enterEventField, dtEvent, dtAttend };
        var r = new (string, int, int, int, bool, int, bool)?[row.Length];
        for (int i = 0; i < row.Length; i++)
        {
            if (row[i]?.Host?.Entity is not { } e) continue;
            var h = row[i].Host;
            r[i] = (row[i].TypeName, (int)Ms2.Avm2.Rt.ToNumber(h.Get(e, "x")), (int)Ms2.Avm2.Rt.ToNumber(h.Get(e, "y")),
                (int)Math.Ceiling(Ms2.Avm2.Rt.ToNumber(h.Get(e, "width"))), Ms2.Avm2.Rt.ToBoolean(h.Get(e, "visible")), row[i].EditAlign,
                alignWidgets?.HasWidgetForEntity(row[i], false) == true);
        }
        return r;
    }

    void EventFieldPane()
    {
        enterEventField ??= NewEnterEventField();
        unwatchEventField?.Invoke();
        unwatchEventField = null;
        if (Net.LiveSession.Instance is not { } live) return;
        var popups = live.EventFieldPopups;
        Action<int> started = enterEventField.Start;
        Action ended = enterEventField.End;
        popups.Started += started;
        popups.Ended += ended;
        unwatchEventField = () => { popups.Started -= started; popups.Ended -= ended; };
        // CUIService (uiservice.cpp:757): the game scene's open list holds 0x4f00 while GetEventFieldPopup() is not 0
        if (popups.FieldId != 0)
        {
            enterEventField.SetFieldId(popups.FieldId);
            OpenEnterEventField();
        }
    }

    EnterEventFieldDialogController NewEnterEventField()
    {
        var c = new EnterEventFieldDialogController
        {
            NowMs = () => (uint)Time.GetTicksMsec(),
            CurrentField = EventFieldCurrentField,
            Minimap = EventFieldMinimap,
            Send = p => Net.LiveSession.Instance?.SendTalk(p),
            OpenRequested = OpenEnterEventField,
        };
        c.Unloaded += EnterEventFieldUnloaded;
        return c;
    }

    /// <summary>WorldService::GetFieldData: the field's id, HasTutorialType and map type.</summary>
    (int Id, bool Tutorial, int MapType)? EventFieldCurrentField()
    {
        if (string.IsNullOrEmpty(xblock)) return null;
        if (eventFieldXBlock != xblock)
        {
            eventFieldXBlock = xblock;
            try { eventFieldData = FieldData.FindByXBlock(assets.Packs, xblock); }
            catch (Exception e) { GD.PushWarning("field data: " + e.Message); eventFieldData = null; }
        }
        return eventFieldData is { } f ? (f.Id, f.HasTutorialType, f.MapType) : null;
    }

    /// <summary>FindMinimapDialog(0x4e29): its load state and its clip's global x.</summary>
    (bool Loaded, double? X)? EventFieldMinimap()
    {
        if (minimap == null || minimapSide == null) return null;
        if (!minimap.Loaded || minimapSide.Host?.Entity is not Ms2.Avm2.Flash.AsDisplayObject clip) return (false, null);
        return (true, clip.LocalToGlobal(0, 0).X);
    }

    /// <summary>FUN_141924680 on 0x4f00: its movie loaded when it is not (a closing one is dropped first).</summary>
    void OpenEnterEventField()
    {
        if (enterEventFieldMovie != null && enterEventField.Closing) EnterEventFieldUnloaded();
        if (enterEventFieldMovie != null) return;
        enterEventFieldMovie = new MovieDialog(assets, enterEventField, hudModel, ScreenMode.PixelSize(GetWindow()));
        if (Net.LiveSession.LiveCheck)
            GD.Print($"live: enter event field open field {enterEventField.FieldId} load={enterEventFieldMovie.Loaded} shown={enterEventField.EntityShown}");
        uiRoot.AddChild(enterEventFieldMovie);
    }

    void EnterEventFieldUnloaded()
    {
        enterEventFieldMovie?.Host.Unload();
        enterEventFieldMovie?.QueueFree();
        enterEventFieldMovie = null;
    }

    /// <summary>The minimap's OnLoadComplete (uiminimapentity.cpp:1119-1124): LayoutAndClear (FUN_1422dc450) on 0x4f00, 0x4f01 and the
    /// level-up package widget (0x4f5e), the dialogs that place themselves by the minimap when the align widgets do not hold them.</summary>
    void EventFieldMinimapLoaded()
    {
        if (enterEventFieldMovie != null) enterEventFieldMovie.LayoutLoaded();
        if (dtEventMovie != null && dtEvent is { IsClosed: false }) dtEventMovie.LayoutLoaded();
        if (eventWidgets?.Find(m => m.Host.Controller is LevelUpPackageWidgetController) is { } package) package.LayoutLoaded();
    }

    /// <summary>UIEnterEventFieldDialog::vfunc_72 while it is loaded.</summary>
    void EventFieldTick()
    {
        if (enterEventFieldMovie != null) enterEventField?.Update();
    }

    void EventFieldUnwatch()
    {
        unwatchEventField?.Invoke();
        unwatchEventField = null;
    }
}
