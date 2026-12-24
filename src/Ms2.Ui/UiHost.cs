using System.Collections;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// The game side of one UI movie: what GFxMovieMain and UISwfEntity do for a dialog in the client.
/// <list type="bullet">
/// <item>The movie's ExternalInterface.call(id, name, args...) goes to the controller (GFxMovieMain::vfunc_4,
/// gfxmoviemain.cpp:96): loadInit / loadComplete / playSound handled here, every other name to
/// <see cref="UiController.OnCallback"/> (UISwfEntity::vfunc_28).</item>
/// <item>The shared static functions the shell movie installs on its sharedFunctionInit / sharedDataInit
/// (NotifySwfEntity, NotifyDragSlot, NotifyBinding): MS2DataModel.getUserData → <see cref="UiController.GetUserData"/>
/// (notifyswfentity.cpp:30), DataBinding.createBindingImpl / deleteBindingImpl → <see cref="Bind"/>.</item>
/// <item>The load sequence: construct, run the first frames, the controller's sizing and stage alignment
/// (UIObject vfunc_43), then <see cref="UiController.OnLoadComplete"/>.</item>
/// </list>
/// The controller pushes data with <see cref="Invoke(string, object[])"/> (m_30->Invoke), child lookups and the
/// SetChildText / SetChildVisible helpers, with C# values converted the way the ASObj / GFx::Value setters do.
/// </summary>
public sealed class UiHost
{
    /// <summary>The movie; null once <see cref="Release"/> let it go (the dialog's node was freed), when the controller the
    /// client keeps holds this host without a movie (UISwfEntity with m_30 = 0) and the calls below do nothing.</summary>
    public Player Player { get; private set; }
    public readonly UiController Controller;
    public readonly UiModel Model;
    /// <summary>The dialog id: the name of the Loader the movie sits in, which CommonDef.getID returns in every call.</summary>
    public readonly string Id;
    /// <summary>The object the controller drives (UISwfEntity m_30, CreateGameEntity of the root).</summary>
    public AsObject Entity;

    /// <summary>The character's UI settings folder (GetCharacterFolder); null before a character is chosen (nothing is kept).</summary>
    public ICharacterFolder Folder;

    /// <summary>
    /// The client size times the UI scale (DAT_143af62d4 / DAT_143af62d8 times FUN_141276490), which a dialog's saved rates
    /// are relative to (UIDialog vfunc_53 / vfunc_54). The window host sets it; until then it is the movie's stage.
    /// </summary>
    public double ClientStageW, ClientStageH;
    /// <summary>Every callback name the movie sent, in order (for tests and logs).</summary>
    public readonly List<string> Calls = new();
    /// <summary>Callback names no controller handled (the client returns 0 for these too).</summary>
    public readonly HashSet<string> Unhandled = new();

    readonly Dictionary<string, List<(object Fn, object Scope)>> bindings = new();

    // In the client, every dialog shares main.gfx's single TooltipManager.ms_instance (GFxMovieMain::vfunc_4 ->
    // GFxMovieTooltip::vfunc_3, gfxmoviemain.cpp:130, gfxmovietooltip.cpp:54), so m_tooltipID increments globally.
    // Here each UiHost has its own FlashPlayer and TooltipManager starting at 0, so local IDs are remapped to
    // globally unique monotonic IDs above small direct-caller IDs and cleaned up on Unload.
    static int nextGlobalTooltipId = 1_000_000;
    Dictionary<int, int> tooltipIds;

    public Runtime RT => Player?.RT;

    /// <summary>The drag slots this movie's drag callbacks look up: its own controller's, or a shared stage's
    /// (<see cref="UiStage"/>), as the client's one binding map.</summary>
    public BindingRegistry DragSlots { get; set; }

    /// <summary>
    /// The movie sent OnTopMostLayer: Window.setTopMostLayer (on a mouse down, Window.onSortDepthControl) got true from
    /// CommonDepth.topmostLayer, which moved the dialog's loader to the end of its layer. Here each movie has its own stage,
    /// so the shared layer is the host's (<see cref="UiStage"/>), which moves the movie to its layer's front on this.
    /// </summary>
    public event Action TopMost;

    public UiHost(Player player, UiController controller, UiModel model, string id = null)
    {
        Player = player; Controller = controller; Model = model;
        ClientStageW = player.StageW; ClientStageH = player.StageH;
        Id = id ?? (string)player.Layout["movie"];
        Player.HostId = Id;
        Player.FrameRate = controller.MovieFrameRate(Player.HeaderFrameRate);
        // every movie the game loads into main.gfx goes into its CommonDepth layer (scenestategame.cpp:6972 LoadSwfPath(GetSwfFileName(),
        // GetLayer())), the HUD's as well as the dialogs': so a dialog of a higher layer opened later is drawn and hit over them
        if (controller.IsDialogEntity || controller.MovieGroup == UiController.MainGroup) Player.HostLayer = controller.LoadLayer;
        Player.External = External;
        controller.Host?.RaiseHeldUnloaded();   // a kept controller opened again: its last close is told before this open
        controller.Host = this;
        DragSlots = new BindingRegistry();
        DragSlots.Add(controller as IDragSlotOwner);
        RT.Guard("sharedFunctionInit", InstallShared);
    }

    // ---- load -------------------------------------------------------------------------------------------------

    /// <summary>What sets the mouse cursor over this dialog, null where its movie does that itself or has none.</summary>
    public CursorDelegate Cursor { get; internal set; }

    /// <summary>Timing marks of <see cref="Load"/>'s steps (null: none).</summary>
    public Action<string> Mark;

    /// <summary>
    /// The window's owner subscribes to <see cref="UiController.Unloaded"/> after the load, or keeps the window in a field it
    /// sets after it. The client has no such event: UIDialog::vfunc_67 (uidialog.cpp:607) with the tween off unloads the swf
    /// inside the load as at any other time. So a close at once during <see cref="Load"/> (a window with nothing to show, with
    /// no close tween or Instant window animation) unloads the controller there, and the event waits
    /// (<see cref="UnloadedHeld"/>) for <see cref="RaiseHeldUnloaded"/>, or for the controller's next open when that comes first.
    /// </summary>
    public bool HoldUnloadedInLoad { get; init; }

    /// <summary>The controller closed at once inside its load and its <see cref="UiController.Unloaded"/> was not raised yet.</summary>
    public bool UnloadedHeld { get; private set; }

    bool loading;

    internal bool HoldUnloaded() => loading && HoldUnloadedInLoad && (UnloadedHeld = true);

    /// <summary>Raises the event a close inside the load left waiting, once.</summary>
    public void RaiseHeldUnloaded()
    {
        if (!UnloadedHeld) return;
        UnloadedHeld = false;
        Controller.RaiseHeldUnloaded();
    }

    /// <summary>Constructs the movie and runs the client's load sequence. Returns false when the document class failed.</summary>
    public bool Load(int frames = 1)
    {
        loading = true;
        try { return LoadMovie(frames); }
        finally { loading = false; }
    }

    bool LoadMovie(int frames)
    {
        if (Controller.IsDialogEntity)
        {
            Controller.AddToLayer();                                // UIDialog's open (uidialog.cpp:582): AddToLayer(this, m_e0)
            Model.TopLayer = Id;                                    // then FUN_1422d4dd0(m_20)
            Guide.GuideManager.Current?.QueueOccurrence(Guide.GuideOccurrence.Dialog, 0);   // vfunc_65 (uidialog.cpp:585)
            Controller.PlayOpenSound();                             // (:587) the open sound
        }
        if (!Player.Start()) return false;
        // Main.addedToStage's last step, m_mouseCursor = new DelegateMouseCursor(stage): for a movie in main.gfx's layers, not
        // the tooltip and mouse cursor movies of their own nor one of the other root movies (MovieGroup). Made after the
        // document class here, before it in the client
        if (Player.InGame && Controller.LoadLayer >= 0 && Controller.MovieGroup == UiController.MainGroup) RT.Guard("DelegateMouseCursor " + Id, () => Cursor = CursorDelegate.Listen(Player));
        if (Controller.LoadLayer >= 0) RT.Guard("scrollbar arrow repeat " + Id, () => UiScrollPolicy.AttachScrollbarArrowRepeat(Player, () => Model.EffectiveUiScrollSpeed));
        Mark?.Invoke("as-construct");
        // The client's Loader path: MovieRoot::ProcessLoadQueueEntry (sfr_as3_18.cpp:8483-8508) queues the INIT / COMPLETE events
        // on AL_Manual; FrameCounter::AdvanceFrame (sfr_as3_16z.cpp:240) requeues them behind the loaded movie's frame-1 script, and
        // the new sprite is skipped for frame advance by Flag_NeedExecuteFrame (:633). So the timelines stay on frame 1 until
        // msLoader.contentloadComplete calls "loadComplete" -> UISwfEntityManager::vfunc_9 -> OnLoadComplete (a lobby dialog's
        // popup() returns false from its "popup" label on frame 2), hence one tick that does not advance them; more frames only
        // where a caller asks.
        // Known order difference: the client sends configUI (the render event, stage.invalidate -> validateNow) one frame before
        // loadComplete, not in the same tick, and runs it before enterFrame/timers; our Player.Tick runs enterFrame and timers
        // first and the render event last.
        // STILL-OPEN: each open frame moves the movie's timer clock by a whole frame time (Player.Tick), with no real time
        // passed, so a setTimeout or Timer the document class starts with a delay under about frames * 1000/fps fires during
        // the open; the client fires it on a later Advance with the real deltaT. Same as before timers ran on elapsed time.
        // What the client's first Advance of a loaded swf hands as deltaT is not confirmed.
        for (int i = 0; i < frames; i++) Player.Tick(advanceTimelines: i > 0);
        Mark?.Invoke("as-frames");
        Entity = Controller.FindEntity();
        if (Entity == null) { RT.NoteMissing("ui entity of " + Id); return false; }
        // the part of a subclass's OnLoadComplete that runs before it calls UIDialog's (UIShopDialog: initShop), then
        // UISwfEntity::OnLoadComplete (uiswfentity.cpp:443): the entity's visibility (vfunc_8(m_58), :184), the settings
        // file (vfunc_5), the layout (FUN_1422dc450), then the rest of the subclass's OnLoadComplete
        Controller.ResetUnload();
        RT.Guard("OnLoadComplete start " + Id, Controller.OnLoadCompleteBeforeBase);
        if (Controller.LoadSetsVisibility)
        {
            SetVisible(Entity, Controller.VisibleOnLoad);
            RT.Guard("entity visibility " + Id, () => Controller.SetEntityVisible(Controller.VisibleOnLoad));
        }
        RT.Guard("load transform " + Id, Controller.LoadTransform);
        Model.AlignWidgets?.Add(Controller);                        // UISwfEntityManager's loaded entities
        Controller.LayoutAndClear(Player.StageW, Player.StageH);
        RT.Guard("OnLoadComplete " + Id, Controller.OnLoadComplete);
        // the client runs OnLoadComplete inside the Advance whose actions ran the movie's loadComplete, and that Advance ends
        // with the render events of a stage the load invalidated (MovieRoot::AdvanceFrame, sfr_gfx_01i.cpp:4108) before its
        // draw (:4123): a CLIK component the load changed (UIPhotoStudioMenuDialog's setState("other"),
        // uiphotostudiomenudialog.cpp:71) is redrawn and re-aligned before its first frame shows, not on the next movie frame.
        // Cost kept on purpose: a dialog whose list fills after the load (UIShopDialog: products after the header) renders
        // twice, the header here and the filled list on the next movie frame's Advance (2 sends, 15 + 72 render handlers, in
        // every shop open of the offline perf sessions; the open's own tick has no render listener yet and dispatches none),
        // about 1.6 MB more allocated per shop open than with no send here; nodes, objects, wrappers and the open's ms unchanged
        Player.SendRender();
        Model.Changed += OnStatus;
        Model.ItemSlotUnregistered += ClearBinding;
        Mark?.Invoke("controller-init");
        return true;
    }

    void OnStatus(StatusEvent e) => RT?.Guard("status " + e, () => Controller.OnStatus(e));

    /// <summary>
    /// The dialog's movie is taken down, in UISwfEntity::Unload's order (uiswfentity.cpp:241): first the entity's listeners go
    /// (vfunc_26, before the swf is dropped: the status dispatcher unregister and the widget alignment list here), then the
    /// loader manager unloads the swf (UnloadSwf, uiswfentitymanager.cpp:215 → ASMovieClipLoader's "unloadSwf",
    /// asmoviecliploader.cpp:47, whose AS side, scaleform.ms2.loader.msLoader.unloadSwf, removes the dialog's clip from its
    /// layer and unloads its Loader). The removedFromStage that runs down its display tree makes every element registered
    /// with the movie's TooltipManager destroy its tooltip (TooltipManager.appendMouseEvent's REMOVED_FROM_STAGE listener →
    /// handleRemovedFromStage → destroyTooltipByOwner → "Tooltip" "destroyTooltip", and UIComponent.handleRemoveFromStage →
    /// unregisterMouseEvent likewise), so a dialog closed while one of its tooltips shows leaves none behind in the run's
    /// tooltip movie; the unload also stops the content (its listeners, and the Timers of classes the movie defines; its setInterval keeps running: <see cref="AsLoader.unloadAndStop"/>). vfunc_27
    /// follows. Last the entity is dropped (m_30 = 0, uiswfentity.cpp:248), so the controller reads as not loaded until its
    /// movie loads again.
    /// </summary>
    public void Unload()
    {
        Model.Changed -= OnStatus;
        Model.AlignWidgets?.Remove(Controller);
        GiveKeys();
        if (Player == null)
        {
            // released (its dialog was freed): no movie to unload; the hook still runs once per load, so a movie freed
            // without an unload (a scene change) clears its controller's per-movie values here
            Model.ItemSlotUnregistered -= ClearBinding;   // Release dropped it already: no setters left to clear
            Controller.RunUnload();
            Entity = null;
            return;
        }
        RT.Guard("vfunc_26 " + Id, Controller.RunUnload);
        // after the hook: a binder clear it runs (DestroyItemInfoSlot -> BindData::ClearBinding) still calls the movie's
        // setters with null, as the client's does before the movie's closures go
        Model.ItemSlotUnregistered -= ClearBinding;
        if (Player?.HostLoader is { } loader) RT.Guard("unload " + Id, () => loader.unloadAndStop());
        DestroyOwnedTooltips();
        Entity = null;
    }

    /// <summary>
    /// Lets the movie go once its dialog's node is freed, after <see cref="Unload"/>: the player (with its runtime and display
    /// tree) and the data bindings, whose setters are the movie's functions. The client keeps the dialog object in CUIService's
    /// m_mapDlg after OnEndClose unloaded its swf (uidialog.cpp:893, UISwfEntity::Unload, uiswfentity.cpp:241-248, m_30 = 0) and
    /// loads a fresh one on the next open (vfunc_65, uidialog.cpp:563), so a controller kept across a close (a HUD field, a
    /// handler) keeps this host but no part of the closed movie; the movie calls below are no-ops without one, as a call on an
    /// empty GFx value is.
    /// </summary>
    public void Release()
    {
        if (Player == null) return;
        GiveKeys();
        Model.Changed -= OnStatus;   // a movie freed without an unload (a scene change) is still subscribed
        Model.ItemSlotUnregistered -= ClearBinding;
        Entity = null;
        bindings.Clear();
        tooltipIds?.Clear();
        Cursor = null;               // it holds the player
        Runtime.Release(Player.RT);
        Player = null;
    }

    /// <summary>The controller's hold on the keys goes with its movie; a controller that has a newer movie keeps it.</summary>
    void GiveKeys()
    {
        if (Controller.Host == null || Controller.Host == this) Controller.GiveKeys();
    }

    /// <summary>Destroys any tooltips this host created in the shared tooltip movie and clears its remap table.
    /// Called both from <see cref="Unload"/> and when a hosted movie leaves the scene tree without unloading (scene change).</summary>
    public void DestroyOwnedTooltips()
    {
        if (tooltipIds is not { Count: > 0 }) return;
        if (Tooltips is { } t && RT != null)
            foreach (int globalId in tooltipIds.Values)
                RT.Guard("Tooltip unload", () => t.Call("destroyTooltip", new object[] { globalId }));
        tooltipIds.Clear();
    }

    // ---- AS -> C++ --------------------------------------------------------------------------------------------

    /// <summary>
    /// A movie's ExternalInterface call. The client gives every root movie its own dispatcher: main.gfx's
    /// (GFxMovieMain::vfunc_4, gfxmoviemain.cpp:96-198) and those of the head up and post layer roots, "CommonHeadUpDisplay.gfx"
    /// (GFxMovieHeadUpDisplay::vfunc_4 @0x1422f3120, gfxmovieheadupdisplay.cpp:51-109, GFxManager movie 0, loaded by
    /// LoadHeadUpDisplayMovie, gfxmanager.cpp:1168-1184) and "CommonPostDisplay.gfx" (GFxMoviePostDisplay::vfunc_4
    /// @0x1422f3a00, gfxmoviepostdisplay.cpp:51-109, movie 3, LoadPostDisplayMovie, gfxmanager.cpp:1186-1202). The two layer
    /// roots' dispatchers are the same body: initializeClass takes the stage and the loader, loadInit / loadComplete go to
    /// the swf entity manager, playSound to the entity's vfunc_29, and any other name to the UISwfEntity named by the event
    /// (OnTopMostLayer raises that entity first). Their own movies hold only the document class (CommonHeadUpDisplay /
    /// CommonPostDisplay: configUI raises initializeClass, addedToStage makes the MovieClipLoader), no symbol and an empty
    /// root, so the calls all come from the movies loaded into them. The port has one host per movie on one dispatch (this
    /// one), so the layer roots themselves are not read.
    /// </summary>
    object External(string ev, object[] args)
    {
        // one-argument shell calls from the shared library classes' initialize()
        if (ev == "dataBindingInit" || ev == "gameDataModelInit") { RT.Guard(ev, InstallShared); return null; }
        bool own = false;
        RT.Guard("movie event " + ev, () => own = Controller.OnMovieEvent(ev, args));
        if (own) return null;
        if (ev == "Tooltip")
        {
            // GFxMovieMain::vfunc_4 (gfxmoviemain.cpp:130): FindMovie(5)->vfunc_3(args[0], the rest), the tooltip movie
            if (args.Length > 0 && Tooltips is { } t)
                RT.Guard("Tooltip", () => ForwardTooltip(t, args));
            return null;
        }
        if (ev == "MouseCursor")
        {
            // GFxMovieMain::vfunc_4 (gfxmoviemain.cpp:139-146): FindMovie(6)->vfunc_3(args[0], the rest), the cursor movie
            if (args.Length > 0 && MouseCursor is { } c)
                RT.Guard("MouseCursor", () => c.Call(Rt.ToString(args[0]), args.Skip(1).Select(FromAs).ToArray()));
            return null;
        }
        if (args.Length == 0) return null;
        var name = Rt.ToString(args[0]);
        var rest = args.Skip(1).ToArray();
        if (ev != Id) return null;      // another loader inside the movie (msLoader of an image or sub movie)
        Calls.Add(name);
        // GFxMovieHeadUpDisplay's callback: "OnTopMostLayer" makes this movie the top one, then goes to the entity too
        if (name.Equals("OnTopMostLayer", StringComparison.OrdinalIgnoreCase)) { Model.TopLayer = Id; TopMost?.Invoke(); }
        switch (name)
        {
            case "loadInit": return null;       // the client's CreateGameEntity: Load() finds the entity
            case "loadComplete": return null;   // Load() runs OnLoadComplete
            // GFxMovieMain::vfunc_4 (gfxmoviemain.cpp:181) hands it to the entity's vfunc_29, which UISwfEntity leaves empty
            // (uiswfentity.cpp:489) and no UI class overrides: the movies' sounds go through MS2DataModel.playSound (InstallShared)
            case "playSound": return null;
        }
        bool handled = false;
        ReturnValue = null;
        RT.Guard("callback " + name, () => handled = Controller.OnCallbackBeforeDialog(name, rest));
        if (handled) return null;
        if (Controller.IsDialogEntity)
        {
            RT.Guard("dialog callback " + name, () => handled = Controller.DialogCallback(name));
            if (handled) return null;
        }
        RT.Guard("callback " + name, () => handled = Controller.OnCallback(name, rest));
        if (!handled) Unhandled.Add(name);
        var ret = ReturnValue;
        ReturnValue = null;
        return ret == null ? null : ToAs(ret);
    }

    /// <summary>Port extension, not in the client: where the movies' stages lie on one another while a touch screen draws the
    /// windows larger. It takes a movie's stage point to the tooltip movie's; null while every movie is drawn at one place, as
    /// in the client, whose movies hand their stage's numbers over as they are.</summary>
    public static Func<UiHost, double, double, (double X, double Y)> TooltipPlace;

    /// <summary>The rectangle a tooltip belongs to ("x", "y", "width", "height"), in the tooltip movie's units.</summary>
    void PlaceOwner(Func<UiHost, double, double, (double X, double Y)> place, Dictionary<string, object> owner)
    {
        double Of(string key) => owner.TryGetValue(key, out var v) && v is not null ? Rt.ToNumber(v) : 0;
        double x = Of("x"), y = Of("y");
        var (left, top) = place(this, x, y);
        var (right, bottom) = place(this, x + Of("width"), y + Of("height"));
        (owner["x"], owner["y"]) = (left, top);
        if (owner.ContainsKey("width")) owner["width"] = right - left;
        if (owner.ContainsKey("height")) owner["height"] = bottom - top;
    }

    static bool IsNumericTooltipId(object v) => v is int or uint or double or float or long;

    void ForwardTooltip(ITooltipMovie target, object[] args)
    {
        string method = Rt.ToString(args[0]);
        int n = args.Length - 1;
        if (n >= 1 && string.Equals(method, "createTooltip", StringComparison.OrdinalIgnoreCase) && IsNumericTooltipId(args[1]))
        {
            int localId = Rt.ToInt32(args[1]);
            tooltipIds ??= new Dictionary<int, int>();
            if (tooltipIds.TryGetValue(localId, out int oldGlobal))
                target.Call("destroyTooltip", new object[] { oldGlobal });
            int globalId = System.Threading.Interlocked.Increment(ref nextGlobalTooltipId);
            tooltipIds[localId] = globalId;
            var forwarded = new object[n];
            forwarded[0] = globalId;
            for (int i = 1; i < n; i++) forwarded[i] = FromAs(args[i + 1]);
            if (TooltipPlace is { } place && n > 2 && forwarded[2] is Dictionary<string, object> owner) PlaceOwner(place, owner);
            target.Call(method, forwarded);
            return;
        }
        if (n >= 1 && string.Equals(method, "destroyTooltip", StringComparison.OrdinalIgnoreCase) && IsNumericTooltipId(args[1]))
        {
            int localId = Rt.ToInt32(args[1]);
            if (tooltipIds == null || !tooltipIds.Remove(localId, out int globalId)) return;
            target.Call(method, new object[] { globalId });
            return;
        }
        var raw = new object[n];
        for (int i = 0; i < n; i++) raw[i] = FromAs(args[i + 1]);
        target.Call(method, raw);
    }

    /// <summary>
    /// GFx::Movie::SetExternalInterfaceRetVal: what the ExternalInterface.call being handled returns to the movie (set by
    /// <see cref="UiController.OnCallback"/>; undefined when not set).
    /// </summary>
    public object ReturnValue;

    static readonly Func<object[], object> PlaySoundStatic = a =>
    {
        if (a.Length < 1) return null;
        UiSound.Play(Rt.ToString(a[0]), a.Length > 1 ? Rt.ToString(a[1]) : "");
        return null;
    };

    void InstallShared()
    {
        CommonCallback();
        if (RT.GetClass("scaleform.ms2.Data.MS2DataModel") is { } dm)
        {
            Static(dm, "getUserData", a =>
            {
                if (a.Length < 2) return null;
                var name = Rt.ToString(a[1]);
                Calls.Add("getUserData:" + name);
                // UIObject vfunc_45 (uiobject.cpp:115) -> vfunc_50 (:257): PlaySystemSound(the first argument, ""), then the
                // subclass's own methods. STILL-OPEN: 22 subclass overrides (UIBlackMarketDialog, UIPartyDialog, ...) do not
                // chain to UIObject's and so play nothing; no movie of those classes asks for it (the census's direct calls
                // are the bingo, dice, card, gallery and reward movies), so it is not kept per controller.
                if (name == "playSystemSound") { UiSound.Play(a.Length > 2 ? Rt.ToString(a[2]) : ""); return null; }
                var args = a.Skip(2).ToArray();
                var r = Controller.GetUserData(name, args);
                return r != null ? ToAs(r) : ToAs(Controller.GetUserValue(name, args));
            });
            // NotifySwfEntity::playSound @0x142303260 (notifyswfentity.cpp:60): the sound and, when given, its argument as
            // strings; a non-empty sound goes to GFxManager::InvokeSoundCallback -> CEffectService::PlaySystemSound
            Static(dm, "playSound", PlaySoundStatic);
        }
        if (RT.GetClass("scaleform.clik.data.DataBinding") is { } db)
        {
            Static(db, "createBindingImpl", a => { Bind(Rt.ToString(a.ElementAtOrDefault(0)), a.ElementAtOrDefault(1), a.ElementAtOrDefault(2)); return null; });
            Static(db, "deleteBindingImpl", a => { Unbind(Rt.ToString(a.ElementAtOrDefault(0)), a.ElementAtOrDefault(1)); return null; });
        }
        if (RT.GetClass("com.scaleform.mmo.GameDataModel") is { } gm)
        {
            foreach (var n in new[] { "notifySlotUse", "notifySlotShiftClick" })
                Static(gm, n, a => { RT.Guard(n, () => Controller.OnCallback(n, a)); return null; });
            // NotifyDragSlot::SlotDragStart / SlotDragEnd (notifydragslot.cpp:77, :93) over the screen's drag slots
            Static(gm, "notifySlotDragStart", a => { RT.Guard("notifySlotDragStart", () => NotifyDragSlot.SlotDragStart(DragSlots, a)); return null; });
            Static(gm, "notifySlotDragEnd", a => { RT.Guard("notifySlotDragEnd", () => NotifyDragSlot.SlotDragEnd(DragSlots, a)); return null; });
            // NotifyDragSlot::GetSlotTooltip (notifydragslot.cpp:127): for a bound slot a new object, filled by its vfunc_0
            Static(gm, "getSlotTooltip", a =>
            {
                IDictionary<string, object> t = null;
                RT.Guard("getSlotTooltip", () => t = Controller.GetSlotTooltip(Rt.ToString(a.ElementAtOrDefault(0))));
                return t == null ? null : ToAs(t);
            });
            Static(gm, "getBagSlotBindings", a => ToAs(Controller.GetBagSlotBindings(Rt.ToString(a.ElementAtOrDefault(0)))));
        }
    }

    /// <summary>
    /// GFxMovie::InvokeCommonCallback (gfxmovie.cpp:334) with the callback CUIService sets, FUN_141ade430
    /// (uiservice.cpp:3185): members of scaleform.ms2.common.Common: the feature list, and the meso and numeric text
    /// functions (GetMesoText / GetNumericText, uiservice.cpp:3147 / 3166: (obj, text) sets obj.text) and the stage margins
    /// (uiservice.cpp:3196-3197, <see cref="StageMargins"/>) and the tooltip label width (uiservice.cpp:3205,
    /// <see cref="GameTables.TooltipLabelMaxWidth"/>).
    /// </summary>
    void CommonCallback()
    {
        if (RT.GetClass("scaleform.ms2.common.Common") is not { } common) return;
        if (Model.FeatureEnabledByName != null)
            RT.SetProperty(common, Name.Public("m_currentFeatureByString"), FeatureTable.EnabledString(Model.FeatureEnabledByName));
        // m_bottomMarginOfStage = FUN_1418dd0c0() + FUN_1418dd110(), m_bottomMarginOfGamePlayScene = FUN_1418dd0d0(): the area the
        // exp bars use, which the dialogs' drag clamp (DockingDialog.onStopDrag) keeps a window out of
        bool adventure = Model.IsFeatureEnabled(StageMargins.AdventureLevelFeature);
        RT.SetProperty(common, Name.Public("m_bottomMarginOfStage"), (uint)StageMargins.BottomOfStage(adventure));
        RT.SetProperty(common, Name.Public("m_bottomMarginOfGamePlayScene"), (uint)StageMargins.BottomOfGamePlayScene(adventure));
        RT.SetProperty(common, Name.Public("m_tooltipLabelMaxWidth"), (uint)Model.Tables.TooltipLabelMaxWidth);
        // GFxMovie::RegisterFormatFunction (gfxmovie.cpp:319) with CUIService's format callback (FUN_141addb30)
        Static(common, "m_getFormatFunction", FormatCallback);
        Static(common, "m_getMesoTextFunction", a => TextCallback(a, NumberText.MesoText));
        Static(common, "m_getNumericFunction", a => TextCallback(a, NumberText.NumericText));
    }

    /// <summary>
    /// FUN_141addb30 (uiservice.cpp:3252), Common.getFormatText's function: (obj, key, args...) sets obj.text. A key that
    /// starts with "$" is the movie translator's text (GFxManager::Localize), "s_" a common string (GetStringCommonByKey),
    /// anything else the text itself; an empty key or text sets nothing. Each further argument becomes a string by its
    /// GFx type (int "%d", uint "%ld", Number "%f" of the float, strings as they are, any other type empty) and the text
    /// is formatted with them (StringFormat); without them it is the text.
    /// </summary>
    object FormatCallback(object[] a)
    {
        if (a.Length < 1) return null;
        string key = a.Length > 1 && a[1] is not null && a[1] is not Undefined ? Rt.ToString(a[1]) : "";
        if (key.Length == 0) return null;
        string format = key.StartsWith('$') ? Player.Translate?.Invoke(key) ?? ""
            : key.StartsWith("s_", StringComparison.Ordinal) ? Model.Tables.Common(key) ?? ""
            : key;
        if (format.Length == 0) return null;
        string result = format;
        if (a.Length > 2)
        {
            var args = a.Skip(2).Select(v => (object)(v switch
            {
                int i => i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                uint u => u.ToString(System.Globalization.CultureInfo.InvariantCulture),
                double d => ((double)(float)d).ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
                string str => str,
                _ => "",
            })).ToArray();
            result = Ms2.Quest.ClientFormat.Format(format, args);
        }
        if (a[0] is AsObject o) RT.SetProperty(o, Name.Public("text"), result);
        return null;
    }

    // GetMesoText / GetNumericText: no work without an argument; the first is the object, the second the text (ASData Pop order)
    object TextCallback(object[] a, Func<string, int, string> f)
    {
        if (a.Length < 1 || a[0] is not AsObject o) return null;
        string text = a.Length > 1 ? Rt.ToString(a[1]) : "";
        RT.SetProperty(o, Name.Public("text"), f(text, NumberText.DefaultLanguage));
        return null;
    }

    void Static(AsClass cls, string name, Func<object[], object> f) =>
        RT.SetProperty(cls, Name.Public(name), new AsPlainFunction(RT, new NativeMethod(cls.Name + "." + name, (s, a) => f(a))));

    // ---- data bindings (DataBinding.createBinding(name, setter, scope)) ---------------------------------------

    /// <summary>NotifyBinding: keeps the setter and pushes the current value (PushBinding, the BindData's vfunc_8).</summary>
    void Bind(string name, object fn, object scope)
    {
        if (name == null || fn is not AsFunction) return;
        if (!bindings.TryGetValue(name, out var l)) bindings[name] = l = new();
        l.Add((fn, scope));
        // CreateBindingImpl: SetData(the scope) runs the BindData's vfunc_9 before PushBinding
        if (!Rt.IsNullish(scope)) RT.Guard("binding data " + name, () => Controller.OnBindData(name, scope));
        // PushBinding pushes to the binding's target, the setter just bound; the ones bound before already hold the value
        // (pushing them again made binding n slots under one name n*(n+1)/2 setter calls)
        Push(name, fn, scope);
    }

    void Unbind(string name, object fn)
    {
        if (name != null && bindings.TryGetValue(name, out var l)) l.RemoveAll(b => ReferenceEquals(b.Fn, fn));
    }

    /// <summary>The first object a binding named <paramref name="name"/> was created with (a slot's display object); null when none.</summary>
    public object BindingScope(string name) =>
        bindings.TryGetValue(name, out var l) ? l.Select(b => b.Scope).FirstOrDefault(sc => !Rt.IsNullish(sc)) : null;

    public IEnumerable<string> BindingNames => bindings.Where(b => b.Value.Count > 0).Select(b => b.Key);

    /// <summary>Calls every setter bound to <paramref name="name"/> with the controller's value (null clears the slot).</summary>
    public void Push(string name)
    {
        if (!bindings.TryGetValue(name, out var l)) return;
        var v = ToAs(Controller.GetBinding(name));
        foreach (var (fn, scope) in l.ToArray()) Call(name, fn, scope, v);
    }

    void Push(string name, object fn, object scope) => Call(name, fn, scope, ToAs(Controller.GetBinding(name)));

    /// <summary>
    /// Unk_NotifyContext::UnregisterBinding (notifycontext.cpp:190-197) of an unregistered item slot: BindData::ClearBinding
    /// (:81-89) calls the setters bound to the name with null, so their slots drop the item, then the BindData goes with
    /// its setter list (RemoveKey, :197). A setter of a clip the movie threw away without an unbind does not outlive the
    /// name, and a name registered again starts from the clips that bind it anew.
    /// </summary>
    void ClearBinding(string name)
    {
        if (Player == null || !bindings.TryGetValue(name, out var l)) return;
        foreach (var (fn, scope) in l.ToArray()) Call(name, fn, scope, null);
        bindings.Remove(name);
    }

    void Call(string name, object fn, object scope, object v) =>
        RT.Guard("binding " + name, () => ((AsFunction)fn).Call(Rt.IsNullish(scope) ? null : scope, new[] { v }));

    // ---- C++ -> AS --------------------------------------------------------------------------------------------

    /// <summary>Optional observer for C++ -> AS calls (target, method, converted AS args), null in play.</summary>
    public Action<object, string, object[]> Invoked;

    /// <summary>m_30->Invoke(method, args...).</summary>
    public object Invoke(string method, params object[] args) => Invoke(Entity, method, args);

    /// <summary>Value::Invoke on any AS object (a child component, a value object).</summary>
    public object Invoke(object target, string method, params object[] args)
    {
        if (Rt.IsNullish(target) || Player is not { } player) return null;
        // a fresh array: the callee owns it and may keep it
        var a = args.Length == 0 ? Array.Empty<object>() : new object[args.Length];
        for (int i = 0; i < a.Length; i++) a[i] = ToAs(args[i]);
        Invoked?.Invoke(target, method, a);
        return player.Call(target, method, a);
    }

    /// <summary>True when the movie's object has the member (a method or property). The KMS2 movies carry members the
    /// GMS2 movies lack (e.g. the menu's red circle); the client only calls what its own movie declares.</summary>
    public bool Has(object target, string member)
    {
        if (Rt.IsNullish(target) || RT == null) return false;
        bool ok = RT.Guard("has", member, (this, target, member),
            static s => s.Item1.hasResult = s.Item1.RT.HasProperty(s.target, Name.Public(s.member)));
        bool v = ok && hasResult;
        hasResult = false;
        return v;
    }
    bool hasResult;

    /// <summary>The declared type of a method parameter of the movie's own object (e.g. "String" or "int"), null when the member is not
    /// a method the movie declares or has no such parameter. The movies of the two data sets declare different contracts for the same
    /// call, so a caller can send what its movie takes.</summary>
    public string ParamType(object target, string method, int index)
    {
        if (Get(target, method) is not AsMethodClosure { Method: AbcMethod m }) return null;
        var types = m.Info.ParamTypes;
        return types != null && index >= 0 && index < types.Length ? m.Ctx.TypeNameAt(types[index]) : null;
    }

    /// <summary><see cref="ParamType"/> for a class of the movie (its qualified name) whose instance the movie makes itself; the
    /// method may be a private one.</summary>
    public string ClassParamType(string className, string method, int index)
    {
        AbcMethod m = null;
        foreach (var b in RT?.GetClass(className)?.InstanceTraits.All ?? [])
            if (b.Local == method && b.Method is AbcMethod found) m = found;
        if (m == null) return null;
        var types = m.Info.ParamTypes;
        return types != null && index >= 0 && index < types.Length ? m.Ctx.TypeNameAt(types[index]) : null;
    }

    /// <summary>GetChild&lt;T&gt;("m_x"): a member of the entity (the instance names the movie declares).</summary>
    public object Child(string name, object parent = null)
    {
        var p = parent ?? Entity;
        if (Rt.IsNullish(p)) return null;
        var v = Read("child", p, name);
        return Rt.IsNullish(v) ? null : v;
    }

    public object Get(object target, string member) => Rt.IsNullish(target) ? null : Read("get", target, member);

    // the member reads the HUD and the guide arrows make every frame: the state goes in as an argument and the label is
    // made only on an error (as Player.Call). A read nested in this one writes readResult first, so it is taken only
    // after this read itself finished.
    object Read(string what, object target, string member)
    {
        if (RT == null) return null;
        bool ok = RT.Guard(what, member, (this, target, member),
            static s => s.Item1.readResult = s.Item1.RT.GetProperty(s.target, Name.Public(s.member)));
        var v = ok ? readResult : null;
        readResult = null;
        return v;
    }
    object readResult;

    /// <summary>Value::SetMember.</summary>
    public void Set(object target, string member, object value)
    {
        if (Rt.IsNullish(target) || RT == null) return;
        RT.Guard("set", member, (this, target, member, value),
            static s => s.Item1.RT.SetProperty(s.target, Name.Public(s.member), s.Item1.ToAs(s.value)));
    }

    /// <summary>A variable the movie's class declares protected or private (a CutSceneCinematic or TalkCinematicScreenEffect
    /// field the host lays out with). Get and Set name the public member, which misses such a slot, and on a dynamic MovieClip
    /// Set then only adds a dynamic property the movie never reads. Null when the object declares no such variable. The name
    /// must not be shadowed by a subclass (TraitTable.FindAny gives the first class's slot); the movie variables read here
    /// are each declared once.</summary>
    public object GetSlot(object target, string member) =>
        target is AsObject o && o.Traits?.FindAny(member) is { Kind: BindingKind.Slot } b && o.Slots is { } slots
            && (uint)b.Slot < (uint)slots.Length ? slots[b.Slot] : null;

    /// <summary>Writes the variable <see cref="GetSlot"/> reads, coerced to its declared type; no-op when there is none.</summary>
    public void SetSlot(object target, string member, object value)
    {
        if (target is not AsObject o || o.Traits?.FindAny(member) is not { Kind: BindingKind.Slot } b || RT == null) return;
        RT.Guard("set", member, (this, o, b, value),
            static s => s.Item1.RT.SetProperty(s.o, new Name(s.b.Local, new[] { s.b.Ns }), s.Item1.ToAs(s.value)));
    }

    /// <summary>ASDisplayObject::vfunc_3 / vfunc_4 (SetDisplayInfo visible).</summary>
    public void SetVisible(object target, bool visible) => Set(target, "visible", Rt.Box(visible));   // the shared box: a bare bool boxes a new object per call

    /// <summary>
    /// ASUIComponent::SetTooltipText (@0x1422c7b40, asuicomponent.cpp:211): the text into the component's _tooltipData when it has
    /// one (the authored id, "null" or a movie placeholder, is replaced), else tooltipData = {id: text}; then RegisterTooltip.
    /// </summary>
    public void SetTooltipText(object component, string text)
    {
        if (Rt.IsNullish(component)) return;
        var data = Get(component, "_tooltipData");
        if (!Rt.IsNullish(data)) Set(data, "text", text ?? "");
        else Set(component, "tooltipData", Obj(("id", text ?? "")));
        RegisterTooltip(component);
    }

    /// <summary>ASUIComponent::SetTooltipOffset (@0x1422c7d30, asuicomponent.cpp:236): offsetX and offsetY of an existing _tooltipData.</summary>
    public void SetTooltipOffset(object component, int x, int y)
    {
        if (Rt.IsNullish(component) || Get(component, "_tooltipData") is not { } data || Rt.IsNullish(data)) return;
        Set(data, "offsetX", x);
        Set(data, "offsetY", y);
    }

    /// <summary>ASUIComponent::RegisterTooltip (@0x1422c7e20, asuicomponent.cpp:247): once per component (m_bTooltip), FUN_1422c6380 =
    /// the movie's TooltipManager.registerMouseEvent(component) (ASTooltipManager::RegisterMouseEvent, astooltipmanager.cpp:26).</summary>
    public void RegisterTooltip(object component)
    {
        if (Rt.IsNullish(component) || RT == null || !tooltipRegistered.TryAdd(component, null)) return;
        if (RT.GetClass("scaleform.ms2.manager.TooltipManager") is { } tm) Invoke(tm, "registerMouseEvent", component);
    }
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, object> tooltipRegistered = new();

    /// <summary>SetTextAutoSize (@0x140d013b0) and SetChildTextAutoSize (@0x140d01420): TextFieldEx.setTextAutoSize(field, "shrink"), the
    /// text shrinks to fit the field (the int argument is the movie id, not a mode).</summary>
    public void SetTextAutoSizeShrink(object field)
    {
        if (field is AsTextField t) { t.TextAutoSize = "shrink"; t.Version++; }
    }

    /// <summary>FUN_140d01340: TextFieldEx.setVerticalAlign(field, GetVerticalAlignName(align)) (astextfieldex.cpp:47: 0 none, 1 top,
    /// 2 center, 3 bottom).</summary>
    public void SetTextVerticalAlign(object field, int align)
    {
        if (field is AsTextField t) t.VerticalAlign = align switch { 1 => "top", 2 => "center", 3 => "bottom", _ => "none" };
    }

    /// <summary>ASDisplayObject::vfunc_4 (asdisplayobject.cpp:96): Value::SetDisplayInfo sets the display object's own
    /// visible flag and runs no AS3 code, so a component's <c>visible</c> setter does not send its show / hide event. It goes
    /// through the object's SetVisible (AS3ValueObjectInterface::SetDisplayInfo, sfr_as3_19.cpp), so a hidden clip stops
    /// advancing as one hidden by script does.</summary>
    public void SetDisplayVisible(object target, bool visible)
    {
        if (target is AsDisplayObject d) d.SetVisible(visible);
    }

    /// <summary>ASDisplayObject::vfunc_2 / vfunc_1 (asdisplayobject.cpp:44): places the object on the stage by its width and
    /// height. Mode 0 centre, 1 top centre, 2 bottom centre, 3 left middle, 4 right middle, 5 absolute, 6 top right,
    /// 7 bottom left, 8 bottom right; (dx, dy) is added.</summary>
    public void Align(object target, int mode, int dx, int dy)
    {
        if (Rt.IsNullish(target)) return;
        Align(target, mode, dx, dy, (int)Rt.ToNumber(Get(target, "width")), (int)Rt.ToNumber(Get(target, "height")));
    }

    /// <summary>ASDisplayObject::vfunc_1 (@0x1422bf8c0, asdisplayobject.cpp:51): <see cref="Align(object, int, int, int)"/> by the
    /// given width and height.</summary>
    public void Align(object target, int mode, int dx, int dy, int w, int h)
    {
        if (Rt.IsNullish(target) || Player == null) return;
        int sw = (int)Player.StageW, sh = (int)Player.StageH;
        int cx = (int)((sw - w) * 0.5f), cy = (int)((sh - h) * 0.5f);
        (int x, int y) = mode switch
        {
            0 => (cx, cy), 1 => (cx, 0), 2 => (cx, sh - h), 3 => (0, cy), 4 => (sw - w, cy),
            6 => (sw - w, 0), 7 => (0, sh - h), 8 => (sw - w, sh - h), _ => (0, 0),
        };
        Set(target, "x", x + dx);
        Set(target, "y", y + dy);
    }

    /// <summary>The display object named <paramref name="name"/> below <paramref name="from"/> (depth first), as
    /// SetChildText / SetChildVisible find it.</summary>
    public AsDisplayObject FindNamed(string name, AsDisplayObject from = null)
    {
        AsDisplayObject Walk(AsDisplayObject o)
        {
            if (o.InstanceName == name) return o;
            if (o is AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        from ??= Player?.Root;
        if (from == null) return null;
        if (from is AsContainer root) foreach (var k in root.Children) if (Walk(k) is { } r) return r;
        return null;
    }

    /// <summary>SetChildText(root, name, text): the text of the named text field below the root.</summary>
    public bool SetChildText(string name, string text, AsDisplayObject from = null)
    {
        var t = FindNamed(name, from);
        if (t == null) return false;
        Set(t, "text", text);
        return true;
    }

    /// <summary>SetChildVisible(root, name, visible).</summary>
    public bool SetChildVisible(string name, bool visible, AsDisplayObject from = null)
    {
        var t = FindNamed(name, from);
        if (t == null) return false;
        SetVisible(t, visible);
        return true;
    }

    /// <summary>The run's tooltip movie (GFxManager::FindMovie(5), GFxMovieTooltip), which every movie's "Tooltip" calls
    /// go to; null = none hosted.</summary>
    public static ITooltipMovie Tooltips;
    /// <summary>The cursor movie (movie 6, <see cref="MouseCursorController"/>) the "MouseCursor" calls go to.</summary>
    public static ITooltipMovie MouseCursor;

    /// <summary>
    /// An AS value as plain C# values, the copy GFxMovieTooltip::vfunc_3 makes of a call's objects into its own movie
    /// (GFxObjectAdapter / GFxArrayAdapter @0x1422f13b0 / @0x1422f1760): objects as member maps and arrays as lists,
    /// nested ones copied too, other values as they are.
    /// </summary>
    public static object FromAs(object v) => v switch
    {
        AsArray a => a.Items.Select(FromAs).ToList(),
        AsFunction => v,
        AsObject o => o.DynamicKeys.ToDictionary(k => k, k => FromAs(o.GetDynamic(k))),
        _ => v,
    };

    /// <summary>An ASObj value object with the given members.</summary>
    public AsObject Obj(params (string Key, object Value)[] members)
    {
        var o = new AsObject(RT?.ObjectClass);
        foreach (var (k, v) in members) o.SetDynamic(k, ToAs(v));
        return o;
    }

    /// <summary>C# → AS value, as the GFx::Value setters type them: integers stay int (uint above int range as Number),
    /// 64-bit counters as Number, dictionaries as Objects, sequences as Arrays, delegates as functions.</summary>
    public object ToAs(object v) => v switch
    {
        null => null,
        AsObject o => o,
        string s => s,
        bool b => Rt.Box(b),
        int i => Rt.Box(i),
        uint u => Rt.Uint(u),
        long l => l >= int.MinValue && l <= int.MaxValue ? Rt.Box((int)l) : (double)l,
        ulong ul => ul <= int.MaxValue ? Rt.Box((int)ul) : (double)ul,
        short sh => Rt.Box(sh),
        ushort us => Rt.Box(us),
        byte by => Rt.Box(by),
        float f => Rt.Num(f),
        double d => Rt.Num(d),
        IDictionary<string, object> dict => ObjOf(dict),
        Func<object[], object> fn => Function(fn),
        IEnumerable e => ArrayOf(e),
        _ => v,
    };

    // the cases that allocate live in their own methods: a lambda in the switch made its closure on every call (any value)

    AsObject ObjOf(IDictionary<string, object> dict)
    {
        var o = new AsObject(RT?.ObjectClass);
        o.ReserveDynamic(dict.Count);
        foreach (var kv in dict) o.SetDynamic(kv.Key, ToAs(kv.Value));
        return o;
    }

    AsPlainFunction Function(Func<object[], object> fn) => RT == null ? null : new(RT, new NativeMethod("host function", (s, a) => ToAs(fn(a))));

    AsArray ArrayOf(IEnumerable e)
    {
        var a = new AsArray(RT);
        if (e is ICollection c) a.Items.Capacity = c.Count;
        foreach (var x in e) a.Items.Add(ToAs(x));
        return a;
    }
}
