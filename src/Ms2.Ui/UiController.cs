using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui;

/// <summary>
/// Runtime state checked by CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:714-790) when reopening play-scene dialogs
/// after a field move: <see cref="Tab2"/> (CubeMapInformationService::FUN_1410c3600(2) == 1), party membership, saved FPS /
/// damage meter options, non-empty NoticeDialogUrl, and HighlightGameMenu feature 0xdd.
/// </summary>
public readonly record struct FieldEnterReopenContext(
    bool Tab2 = false,
    bool InParty = false,
    bool ShowFps = false,
    bool IndividualDamageMeterOn = false,
    bool ChaosDamageMeterOn = false,
    bool HasNoticeDialogUrl = false,
    bool HighlightGameMenuFeature = true);

/// <summary>
/// One UI movie's game-side controller (the client's UISwfEntity / UIDialog subclass). Overrides mirror the client's
/// virtuals: <see cref="OnLoadComplete"/>, <see cref="OnCallback"/> (vfunc_28), <see cref="GetUserData"/> (vfunc_45),
/// <see cref="OnStatus"/> (UIStatusEventListener vfunc_oa0_3+N), <see cref="Layout"/> (vfunc_43).
/// </summary>
public abstract class UiController
{
    public UiHost Host { get; internal set; }
    /// <summary>The guide's wrapper of this dialog (<see cref="Guide.GuideControllerDialog.Of"/>), made once.</summary>
    internal Guide.GuideControllerDialog GuideDialog;
    public UiModel Model => Host.Model;
    protected bool IsStreamerMode => Host?.Model?.IsStreamerMode == true;
    /// <summary>The text to draw for a player's name: their streamer mode label with the mode on (<see cref="StreamerNames"/>).</summary>
    protected string ShownName(string name, bool isSelf) => Host?.Model is { } m ? m.StreamerNames.Label(name, isSelf, m.IsStreamerMode) : name ?? "";
    /// <summary>The same, own or not told by the local player's name.</summary>
    protected string ShownName(string name) => Host?.Model is { } m ? m.ShownName(name) : name ?? "";
    /// <summary>A guild's name as drawn (streamer mode's label).</summary>
    protected string ShownGuild(string name) => Host?.Model is { } m ? m.ShownGuild(name) : name;
    /// <summary>The real name behind a drawn one: a movie's callback hands back the text it was given.</summary>
    protected string RealName(string shown) => Host?.Model is { } m ? m.StreamerNames.Real(shown, m.IsStreamerMode) : shown ?? "";
    /// <summary>The home address to draw: none in streamer mode.</summary>
    protected string ShownAddress(string address) => Ms2.Formats.Options.StreamerMode.MemoOrAddress(address, IsStreamerMode) ?? "";
    protected PlayerState Pc => Host.Model.Player;

    /// <summary>Called when Streamer Mode toggles so any open controller can re-render redacted text live.</summary>
    public virtual void OnStreamerModeChanged() { }

    /// <summary>The movie file name without extension ("UI" + GetTypeName(), lower case).</summary>
    public abstract string Movie { get; }

    /// <summary>A method only the driven object has; the host takes the first display object with it as m_30.</summary>
    protected abstract string EntityMethod { get; }

    /// <summary>UIDialog subclasses open with the movie's tween (UIDialog::OnLoadComplete invokes startOpen, uidialog.cpp:704).</summary>
    protected virtual bool IsDialog => true;
    /// <summary>The window is there to type one text: a phone's keyboard opens with its field's focus (<see cref="KeyboardAsk"/>). In every
    /// other window it waits for a tap on the field.</summary>
    public virtual bool OpensKeyboard => false;
    /// <summary>Whether the movie is no dialog but a piece of the HUD (UIHeadUpDisplay): see <see cref="Touch.TouchRoute.LayerOf"/>.</summary>
    public bool IsHudPiece => !IsDialog;

    public virtual AsObject FindEntity() => PartHost != null ? PartHost.Placed() : Host.Player.FindOwner(EntityMethod);

    /// <summary>What stands in for the movie of a part of the main display that is drawn without one, null with the movie.</summary>
    public Hud.NativePartHost PartHost { get; internal set; }

    /// <summary>The entity's y and its height in whole units (GetHeightCeil, asdisplayobject.cpp:546), below which another part is
    /// placed. A movie says its own height whatever it shows; a part without one takes its host's room.</summary>
    public float Bottom
    {
        get
        {
            float y = (float)Rt.ToNumber(Host.Get(Host.Entity, "y"));
            int h = (int)Math.Ceiling(PartHost?.Area.H ?? Rt.ToNumber(Host.Get(Host.Entity, "height")));
            return y + h;
        }
    }

    /// <summary>The first display object of the movie whose class is, or derives from, the named one (movies whose dialog class adds no public method of its own).</summary>
    protected AsObject FindByClass(string className)
    {
        static bool Is(AsClass k, string n) { for (; k != null; k = k.Super) if (k.Name == n) return true; return false; }
        Ms2.Avm2.Flash.AsDisplayObject Walk(Ms2.Avm2.Flash.AsDisplayObject o)
        {
            if (Is(o.Class, className)) return o;
            if (o is Ms2.Avm2.Flash.AsContainer c) foreach (var k in c.Children) if (Walk(k) is { } r) return r;
            return null;
        }
        return Host.Player.Root == null ? null : Walk(Host.Player.Root);
    }

    /// <summary>
    /// Movies the movie does not import whose classes it still finds by name, loaded beside it in the client's root movie
    /// (see MovieSource.Open); none by default.
    /// </summary>
    public virtual IEnumerable<string> Libraries => null;

    /// <summary>
    /// UIObject vfunc_43, on load and on resize (stage units). UIDialog's (uidialog.cpp:822) re-aligns the dialog through
    /// ASGameEntity::vfunc_25 = Invoke("alignment") (asgameentity.cpp:26), except that a dialog placed from its settings
    /// file (m_78) that has a drag bar and was not marked for re-alignment (m_60) keeps its place while its top left corner
    /// is on the stage (0 to the stage width / height, ASDisplayObject::FUN_1422c1500 / 1530).
    /// </summary>
    public virtual void Layout(double stageW, double stageH)
    {
        if (IsDialog && KeepsPlace(stageW, stageH)) return;
        if (AlignEntity(stageW, stageH) && IsDialog) CentreByVisibleSize(stageW, stageH);
        if (IsDialog && Host.Entity != null && HasDragBar) KeepTopLeftOnStage(stageW, stageH);
    }

    /// <summary>The entity's own alignment() puts it in its place; false when the movie has none.</summary>
    protected virtual bool AlignEntity(double stageW, double stageH)
    {
        if (Host.Player.FindOwner("alignment") is not { } al) return false;
        Host.Invoke(al, "alignment");
        return true;
    }

    /// <summary>
    /// The movie's alignment() centres by the entity's width and height, which hold everything under its masks: a window with a scrolled
    /// panel whose content is taller than the panel (the dungeon directory in the current game data: 1181 high around a 979 high frame)
    /// is placed as if the hidden content were part of the window, so a window whose frame fits the stage opens cut off by the stage
    /// edge (riyukuro/MS2Godot#237). The client has no such step. It applies per axis, and only when centring by the full size puts the
    /// window off the stage (the full size is larger than the stage), what the window shows fits the stage, and the alignment really
    /// centred that axis by the full size; the axis is then centred again by <see cref="AsContainer.VisibleBounds"/>. A window whose
    /// full size fits keeps the alignment's exact place, as the client has it.
    /// </summary>
    void CentreByVisibleSize(double stageW, double stageH)
    {
        if (Host.Entity is not AsContainer e) return;
        double fw = Rt.ToNumber(Host.Get(e, "width")), fh = Rt.ToNumber(Host.Get(e, "height"));
        bool tooWide = double.IsFinite(fw) && fw > stageW, tooHigh = double.IsFinite(fh) && fh > stageH;
        if (!tooWide && !tooHigh) return;
        var vb = e.VisibleBounds();
        if (vb.IsEmpty) return;
        double vw = vb.W * Math.Abs(e.scaleX), vh = vb.H * Math.Abs(e.scaleY);
        var (x, y) = Position();
        float nx = x, ny = y;
        if (tooWide && vw < fw - 0.5 && vw <= stageW && Math.Abs(x - (stageW - fw) / 2) < 1) nx = (float)((stageW - vw) / 2);
        if (tooHigh && vh < fh - 0.5 && vh <= stageH && Math.Abs(y - (stageH - fh) / 2) < 1) ny = (float)((stageH - vh) / 2);
        if (nx != x || ny != y) SetPosition(nx, ny);
    }

    /// <summary>
    /// A movable window the movie's alignment() centred on a stage smaller than the window (a 979 high dungeon directory on a stage
    /// under 979 high: UI scale above 100%, a small window) has a negative top, which hides its title bar and close button and, with
    /// the drag bar above the stage, leaves nothing to grab. The client has no such step (its drag rectangle only applies once the
    /// player drags); here the top left corner is lifted to the minimum of <see cref="WindowDragPolicy.ClampBounds"/> for the window's
    /// clamp size (<see cref="WindowClampWidth"/> / <see cref="WindowClampHeight"/>, the size every other drag and keep-place test uses):
    /// top 0, left 0, or for a window wider than the stage the position that puts its right edge on the stage edge. The bottom and right
    /// are left to the alignment.
    /// </summary>
    void KeepTopLeftOnStage(double stageW, double stageH)
    {
        var (x, y) = Position();
        var (ox, oy) = WindowDragOrigin();
        var (cw, ch) = OpenClampSize();
        var (minX, minY, _, _) = WindowDragPolicy.ClampBounds(stageW, stageH, cw, ch, WindowTitleBarHeight());
        float nx = MathF.Max(x + ox, minX) - ox, ny = MathF.Max(y + oy, minY) - oy;
        if (nx != x || ny != y) SetPosition(nx, ny);
    }

    /// <summary>Moves a window that fits the stage wholly onto it.</summary>
    protected void KeepWholeOnStage(double stageW, double stageH)
    {
        if (Host?.Entity == null || !HasDragBar || Opening) return;
        var (x, y) = Position();
        var (ox, oy) = WindowDragOrigin();
        float w = WindowClampWidth(), h = WindowClampHeight();
        float nx = w <= stageW ? Math.Clamp(x + ox, 0, (float)stageW - w) - ox : x, ny = h <= stageH ? Math.Clamp(y + oy, 0, (float)stageH - h) - oy : y;
        if (nx == x && ny == y) return;
        SetPosition(nx, ny);
        if (hasOpenPos) openPos = (nx, ny);
    }

    /// <summary>The clamp size at open time: <see cref="WindowClampWidth"/> / <see cref="WindowClampHeight"/> for a window that answers
    /// (an m_panel, or getWindowWidth and getWindowHeight on its entity), else the entity's own width and height. A movie without those
    /// methods is not invoked, which would only record an error on every layout.</summary>
    (float W, float H) OpenClampSize()
    {
        var e = Host.Entity;
        bool answers = Host.Get(e, "m_panel") is AsObject
            || (ReferenceEquals(Host.Player.FindOwner("getWindowWidth"), e) && ReferenceEquals(Host.Player.FindOwner("getWindowHeight"), e));
        if (answers) return (WindowClampWidth(), WindowClampHeight());
        float w = (float)Math.Ceiling(Rt.ToNumber(Host.Get(e, "width"))), h = (float)Math.Ceiling(Rt.ToNumber(Host.Get(e, "height")));
        return (float.IsFinite(w) && w > 0f ? w : 0f, float.IsFinite(h) && h > 0f ? h : 0f);
    }

    /// <summary>The test of UIDialog::vfunc_43: placed from its settings file (m_78), not marked for re-alignment (m_60),
    /// with a drag bar (vfunc_52), and its title bar / close button on the stage.</summary>
    protected bool KeepsPlace(double stageW, double stageH)
    {
        if (realign || !placedFromFile || !HasDragBar) return false;
        var (x, y) = Position();
        var (ox, oy) = WindowDragOrigin();
        return WindowDragPolicy.IsWithinBounds(x + ox, y + oy, stageW, stageH, WindowClampWidth(), WindowClampHeight(), WindowTitleBarHeight());
    }

    /// <summary>m_78: the dialog was placed from its settings file (LoadTransform), for a subclass's own vfunc_43.</summary>
    protected bool PlacedFromFile => placedFromFile;

    /// <summary>m_60 = 1 (UISwfEntity): the next layout re-aligns the dialog (<see cref="KeepsPlace"/> false) until
    /// <see cref="LayoutAndClear"/> clears it.</summary>
    protected void MarkRealign() => realign = true;

    /// <summary>m_60 (UISwfEntity), for a subclass's own vfunc_43.</summary>
    protected bool RealignMarked => realign;

    /// <summary>ASDisplayObject::SetPositionInt of m_30, for a subclass's own vfunc_43.</summary>
    protected void SetPositionInt(int x, int y) => SetPosition(x, y);

    // ---- UIDialog: the dialog's place and its settings file (uidialog.cpp) ---------------------------------------------

    /// <summary>GetTypeName (UIDialog: "Dialog"): the settings file's name and root element.</summary>
    public virtual string TypeName => "Dialog";

    /// <summary>CFeatureManager 0x5f (WebGuide): UIDialog::BindWebGuideButton shows the guide button only with it on.</summary>
    public const int WebGuideFeature = 0x5f;

    /// <summary>UIDialog::GetTypeNameWithIndex (@0x1419268a0, uidialog.cpp:1100): GetTypeName() for 0, else GetTypeName() and the number.</summary>
    public string TypeNameWithIndex(int n) => n == 0 ? TypeName : TypeName + n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// UIDialog::FUN_1419260d0 / BindWebGuideButton (@0x1419260d0, @0x141926180, uidialog.cpp:997-1025): the movie's button
    /// <paramref name="name"/> stays hidden when feature 0x5f is off or the WebGuideTable has no row for
    /// <see cref="TypeNameWithIndex"/>; else it is shown and its click runs FUN_141925e10: FUN_140d01960 (@0x140d01960) asks the
    /// web browser 0x4e6a for NavigateToGuide (@0x141b50490), which opens that row's page in it. A movie without the button does
    /// nothing. <paramref name="root"/> is the clip the button is looked up in (the dialog's movie by default;
    /// UIShopDialog passes its shop movie m_spShop). Returns whether the button is shown with its click bound.
    /// </summary>
    protected bool BindWebGuideButton(string name, int n = 0, object root = null)
    {
        if (Host.Child(name, root) is not { } button) return false;
        if (!HasWebGuide(n)) { Host.SetVisible(button, false); return false; }
        Host.SetVisible(button, true);
        Func<object[], object> click = _ => { NavigateToGuide(TypeNameWithIndex(n)); return null; };
        Host.Invoke(button, "addEventListener", "buttonClick", click, false, 0, false);   // ASButton::AddClickHandler
        return true;
    }

    /// <summary>Whether <see cref="BindWebGuideButton"/> shows its button; for windows that are not their movie.</summary>
    protected bool HasWebGuide(int n = 0) =>
        Model.IsFeatureEnabled(WebGuideFeature) && Model.Tables.WebGuides.Find(TypeNameWithIndex(n)) != null;

    /// <summary>A click on that button.</summary>
    protected void OpenWebGuide(int n = 0) => NavigateToGuide(TypeNameWithIndex(n));

    /// <summary>FUN_140d01960 (@0x140d01960) and UIWebBrowser::NavigateToGuide (@0x141b50490): the page of the guide row
    /// <paramref name="key"/> in the web browser (0x4e6a, Navigate(url, true)); nothing without a row or a browser.</summary>
    void NavigateToGuide(string key)
    {
        if (Model.Tables.WebGuides.Find(key) is { } url) Model.OpenWebPage?.Invoke(url);
    }

    /// <summary>UIDialog::vfunc_82 (@0x141925bf0, uidialog.cpp:914): the dialog's sub index for guide conditions (-1 by default).</summary>
    public virtual int GuideSubIndex => -1;

    /// <summary>UIDialog::vfunc_56 @0x141924810 (uidialog.cpp:494): IsFlagSet(0) — the dialog is an always-on one
    /// (UIBuiltInDialog's and UIMinimapDialog's ctors set the flag: the game menu, the main player info, the
    /// minimap). The always-on ones never block the Esc and guide gates (FUN_141adcbb0's walk skips them).</summary>
    public virtual bool AlwaysOn => false;

    /// <summary>
    /// The smallest stage, in stage units, the movie's dialog fits on; (0, 0) when the movie places itself on any stage. A movie
    /// authored as one full-screen dialog centers that dialog on the stage (Align CENTER), so on a stage smaller than the dialog
    /// its edges are drawn off the window. The client clips such a dialog too; this is a deviation from it, see
    /// <see cref="StageScale"/>.
    /// </summary>
    public virtual (float W, float H) MinStage => (0f, 0f);

    /// <summary>
    /// The movie is a full screen of its own (a mini game's board): the player's UI scale has no part in how large it is drawn. The
    /// client leaves the UI scale option out of every scene but the field's (FUN_141276490: 1 unless the sub scene is 0x620001d;
    /// UISceneGamePlay::vfunc_49 sets it back to 1 on the way to one, uiscenegame.cpp:1079), so the board fills a 1920 x 1080
    /// window at any option. Here it does in every window.
    /// </summary>
    public virtual bool FillsStage => false;

    /// <summary>
    /// The scale the movie is drawn at in a window, given the one the player's UI scale gives every movie there
    /// (<paramref name="scale"/>): that one, or for a movie with a <see cref="MinStage"/> the largest that keeps the stage at least
    /// that large where that is smaller; a movie that <see cref="FillsStage"/> always gets the latter. The movie is drawn larger
    /// or smaller as a whole and lays itself out as authored; nothing is moved.
    /// </summary>
    public float StageScale(float windowW, float windowH, float scale)
    {
        var (w, h) = MinStage;
        if (w <= 0f || h <= 0f) return scale;
        float fit = Math.Min(windowW / w, windowH / h);
        return FillsStage ? fit : Math.Min(scale, fit);
    }

    /// <summary>UIDialog IsFlagSet(1): the dialog is not closable. Esc passes it by (UIDialog::vfunc_13, uidialog.cpp:848) and
    /// so do the field Esc's open-dialog test and CloseAllDialogs (FUN_141274df0, CUIService::IsDialogClosable,
    /// uiservice.cpp:1001). The ctors that set it override this.</summary>
    public virtual bool NotClosable => false;

    /// <summary>True for full-screen movies (loading screen, screen masks, cut-scene overlays) that must always span the
    /// entire viewport even when an ultrawide HUD horizontal safe-zone is active.</summary>
    public virtual bool FullViewportOverlay => false;

    /// <summary>UIDialog IsFlagSet(2): <c>CloseClosableDialogs</c> skips the dialog (uiservice.cpp:1503). Only UIDPSDialog's ctor sets it
    /// (uidpsdialog.cpp:66), so every other dialog is closed by the leave of the game scene.</summary>
    public virtual bool KeptAtSceneLeave => false;

    /// <summary>
    /// The dialog is open again after a field move without the closing walk's help: CUIService::FUN_141ad9e50 (@0x141ad9e50,
    /// uiservice.cpp:714-790) reopens it at the entry into the play scene (UISceneGamePlay::vfunc_11, uiscenegame.cpp:1084, from
    /// WorldService::OnObjectCreated for the local player, worldservice_1.cpp:3126-3145), right after the old field's unload closed
    /// it (<see cref="CloseAtSceneLeave"/>), or it is no CUIService dialog (a messenger browser's window). The HUD keeps these open
    /// over the move instead of closing and opening them again. False for the rest, which the move closes.
    /// Conditional reopen rules (bTab2, party, options, notice URL, feature 0xdd) are evaluated by <see cref="IsReopenedAtFieldEnter"/>.
    /// </summary>
    public virtual bool ReopenedAtFieldEnter => false;

    /// <summary>
    /// Evaluates whether this dialog would be reopened by CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:714-790) under
    /// <paramref name="ctx"/>. Defaults to <see cref="ReopenedAtFieldEnter"/>; dialogs with conditional reopen rules override it.
    /// </summary>
    public virtual bool IsReopenedAtFieldEnter(in FieldEnterReopenContext ctx) => ReopenedAtFieldEnter;

    /// <summary>
    /// One dialog's turn in CUIService::CloseClosableDialogs (@0x141adc050, uiservice.cpp:1496-1510): a dialog with flag 2 is skipped,
    /// an open one (vfunc_55 is 0) is closed with vfunc_68 (<see cref="CloseAtOnce"/>). It runs from CUIService::FUN_141ada610(0x620001d)
    /// (uiservice.cpp:1141), which the game scene's leave (UISceneGame::vfunc_49 @0x141ac74f0, uiscenegame.cpp:218) and every field
    /// unload (UISceneGamePlay::vfunc_56 @0x141aca500, uiscenegame.cpp:1150) call. Returns whether it closed.
    /// </summary>
    public bool CloseAtSceneLeave()
    {
        if (KeptAtSceneLeave || IsClosed) return false;
        CloseAtOnce();
        return true;
    }

    /// <summary>m_8c (1 in UIDialog's ctor, uidialog.cpp:198; set by vfunc_61, which nothing calls): the dialog plays its open
    /// and close sounds unless it is always on (vfunc_56).</summary>
    public virtual bool PlaysDialogSound => true;

    /// <summary>m_c8 and m_d0 (UIDialog's ctor, uidialog.cpp:203-204: s_strDialogOpen "dialog_open", s_strDialogClose
    /// "dialog_close").</summary>
    public const string OpenSound = "dialog_open", CloseSound = "dialog_close";

    /// <summary>m_c8, the sound vfunc_65 plays on open: <see cref="OpenSound"/> unless a subclass ctor sets its own (UIWebBrowser's
    /// ctor @0x141b4f220: "System_MaviewOpen").</summary>
    protected virtual string DialogOpenSound => OpenSound;

    /// <summary>m_d0, the sound the close plays: <see cref="CloseSound"/> unless a subclass ctor sets its own (UIWebBrowser:
    /// "System_MaviewClose").</summary>
    protected virtual string DialogCloseSound => CloseSound;

    /// <summary>vfunc_65 (uidialog.cpp:587), after the dialog is added to its layer: PlaySystemSound(m_c8, "") when its entity
    /// shows on load (m_58), it is not always on and its sound is on.</summary>
    internal void PlayOpenSound()
    {
        if (VisibleOnLoad && !AlwaysOn && PlaysDialogSound) UiSound.PlayDialog(DialogOpenSound, Host?.Id);
    }

    bool closeAtOnce;

    /// <summary>
    /// UIDialog::vfunc_68 @0x141924df0 (uidialog.cpp:620-633), the close at once: when the dialog is open (m_68 0), or its close
    /// tween still runs (m_c4 set and m_c0 not 2), stopTweens (with the tween on), then vfunc_67 with the tween turned off for the
    /// call (m_c4 0, restored after): the movie unloads now. A closed dialog is left. While the close tween runs, a
    /// controller's own Close may return early (its guard against closing twice): its close steps have run already, so the
    /// dialog's own part runs here.
    /// </summary>
    public void CloseAtOnce()
    {
        if (!IsDialog) return;
        bool tween = TweenEnabled;
        if (closed && !(tween && closeState != 2)) return;
        if (tween) StopTweens();
        bool closing = closeState == 1;
        closeAtOnce = true;
        try
        {
            Close();
            if (closing && closeState == 1) CloseDialog();
        }
        finally { closeAtOnce = false; }
    }

    /// <summary>vfunc_64 (uidialog.cpp:550): minimized (m_6c). Only the group messenger windows minimize.</summary>
    public virtual bool Minimized => false;

    /// <summary>vfunc_69 (uidialog.cpp:637), the close the Esc key asks for: vfunc_67 unless vfunc_71 takes it (0 in UIDialog;
    /// the skill book, which overrides it, takes Esc in the HUD's own key lines first; the store's ask is
    /// <see cref="Hud.StoreDialogController.AskClose"/>). The group messenger windows minimize instead.</summary>
    public virtual void EscapeClose() => Close();

    /// <summary>
    /// UIDialog::vfunc_13 (uidialog.cpp:840-853), a key pressed while the dialog's entity is shown: Esc runs
    /// <see cref="EscapeClose"/> and takes the key unless the dialog is closed (vfunc_55), always on (vfunc_56), minimized
    /// (vfunc_64) or not closable (flag 1). The dialogs whose own vfunc_13 never reaches it override this.
    /// </summary>
    public virtual bool EscapeKey()
    {
        if (IsClosed || AlwaysOn || Minimized || NotClosable) return false;
        EscapeClose();
        return true;
    }

    /// <summary>m_5c (UISwfEntity::FUN_1422dc3d0): set by FUN_1422dc3b0(1), mostly in the ctor. While a text field has the
    /// focus the key walk (uiswfentitymanager.cpp:296) asks only the entities that have it.</summary>
    public virtual bool KeysWhileTextFocused => false;

    /// <summary>
    /// m_e0, the entity manager layer (0..4) the dialog joins at its open: 4 from the UIDialog ctor (uidialog.cpp:200);
    /// UIRevivalDialog sets 3 (uirevivaldialog.cpp:157), UIModalDialog 0 (uimodaldialog.cpp:21). The key walk asks layer 0
    /// first (UISwfEntityManager::FUN_1422d1c20, uiswfentitymanager.cpp:296).
    /// </summary>
    public virtual int EntityLayer => 4;

    /// <summary>
    /// m_2c, the CommonDepth layer the movie is loaded into (UISwfEntity::LoadSwfPath passes it to LoadSwf, uiswfentity.cpp:226;
    /// msLoader.loadSwf adds the loader to it). The UISwfEntity ctor leaves <see cref="CommonDepth.Default"/> (uiswfentity.cpp:39);
    /// the UIDialog ctor sets <see cref="CommonDepth.Dialog"/> (uidialog.cpp:202), the UIHeadUpDisplay ctor
    /// <see cref="CommonDepth.Damage"/> (uiheadupdisplay.cpp:33) and the UISceneEntity ctor <see cref="CommonDepth.Scene"/>
    /// (uisceneentity.cpp:31). Here a dialog gets the Dialog layer and any other controller the Default one, so a head up display,
    /// a scene, a UIDialog the port runs without the dialog frame (IsDialog false) or an entity whose own ctor or load sets
    /// another overrides this. -1: a movie of its own, in no layer of main.gfx (the tooltip and mouse cursor movies).
    /// The movie is drawn only while its layer is visible (<see cref="MovieLayers"/>; the host binds it). A dialog's movie and
    /// every other main.gfx movie (<see cref="MovieGroup"/>) is put into its layer's sprite (<see cref="UiHost"/>), so the
    /// HUD's movies and the dialogs share one layer order; STILL-OPEN: the other root movies' entities (CommonPostDisplay)
    /// stay on their own stage, so their draw order among main.gfx's layers is not the client's.
    /// </summary>
    public virtual int LoadLayer => IsDialog ? CommonDepth.Dialog : CommonDepth.Default;

    /// <summary>
    /// The root movie the client loads this entity's movie into (UISwfEntity m_28, FUN_1422db730; 2 by default,
    /// uiswfentity.cpp:39): 0 CommonHeadUpDisplay (UIPortalEmoticon, uiportalemoticon.cpp:62), 1 CommonDamageText
    /// (UIDamageText, uidamagetext.cpp:209), 2 main.gfx, 3 CommonPostDisplay (the entities whose ctor takes
    /// FUN_141277f50's 3: UISystemText, UICastingBar, UILoadingProgress, UIStanceBar). Only main.gfx makes a
    /// DelegateMouseCursor (<see cref="CursorDelegate"/>), so only main's movies get one.
    /// </summary>
    public virtual int MovieGroup => MainGroup;

    /// <summary><see cref="MovieGroup"/>'s main.gfx and CommonPostDisplay.</summary>
    public const int MainGroup = 2, PostDisplayGroup = 3;

    /// <summary>
    /// The frame rate of the root movies the entities' movies are loaded into (main.gfx, CommonHeadUpDisplay, CommonDamageText,
    /// CommonPostDisplay and Background: every <see cref="MovieGroup"/> used has 60 in its header). A loaded movie plays at its
    /// root's rate, whatever its own header says: MovieImpl has one FrameTime, set from the level-0 movie only
    /// (sfr_gfx_01i.cpp:3177), and Advance runs every timeline on it (:4061-4104).
    /// </summary>
    public const double RootFrameRate = 60;

    /// <summary>The rate this controller's movie plays at: its root's, or its own header's for a movie that is a root itself
    /// (<see cref="LoadLayer"/> -1: the tooltip and mouse cursor movies, 24).</summary>
    public double MovieFrameRate(double headerRate) => LoadLayer < 0 ? headerRate : RootFrameRate;

    /// <summary><see cref="MovieFrameRate(double)"/> by the movie's name, for the windows drawn without a movie.</summary>
    public static double MovieFrameRate(string movie, double headerRate) =>
        string.Equals(movie, "commontooltip", StringComparison.OrdinalIgnoreCase) || string.Equals(movie, "commonmousecursor", StringComparison.OrdinalIgnoreCase)
            ? headerRate : RootFrameRate;

    static long layerClock;

    /// <summary>The dialog's place in m_listLayers[m_e0]: 0 while it is not in the list; a larger one is nearer the tail.</summary>
    internal long LayerPlace { get; private set; }

    /// <summary>UISwfEntityManager::AddToLayer (uiswfentitymanager.cpp:749), at the open (uidialog.cpp:582): appended to the
    /// tail only when it is not in the list already.</summary>
    internal void AddToLayer()
    {
        if (LayerPlace != 0) return;
        LayerPlace = System.Threading.Interlocked.Increment(ref layerClock);
        if (ListedType != 0 && ListedLast) Model.ListOpenDialogLast(ListedType);
        else if (ListedType != 0) Model.ListOpenDialog(ListedType);   // uidialog.cpp:589: s_openDialogs.AddHead(vfunc_48())
    }

    /// <summary>vfunc_48 of a dialog whose constructor sets m_164 (+0x164, uidialog.h:148): its open puts the type at the head of
    /// s_openDialogs (<see cref="UiModel.OpenDialogHead"/>); 0 = a dialog that does not register.</summary>
    public virtual int ListedType => 0;
    /// <summary>The dialog is part of another window and never the front one: a shop, a trade or the bank that is open keeps saying
    /// what the bag's items are for.</summary>
    protected virtual bool ListedLast => false;

    /// <summary>BringToFront (:769), UIDialog::vfunc_78 on the movie's OnTopMostLayer (uidialog.cpp:809, :891): a dialog in
    /// the list moves to its tail, so a clicked dialog is the first its layer asks. The other half of vfunc_78 moves the
    /// dialog's type to the head of s_openDialogs when m_164 is set (uidialog.cpp:812-815).</summary>
    internal void BringToFront()
    {
        if (LayerPlace == 0) return;
        LayerPlace = System.Threading.Interlocked.Increment(ref layerClock);
        if (ListedType != 0 && !ListedLast) Model.RaiseOpenDialog(ListedType);
    }

    /// <summary>vfunc_9 (uiswfentity.cpp:193): the entity (m_30) is shown. The key walk asks only shown entities.</summary>
    public bool EntityShown => Host?.Entity != null && Rt.ToBoolean(Host.Get(Host.Entity, "visible"));

    /// <summary>m_68: a close was asked (set by vfunc_67, before its tween ends).</summary>
    internal bool CloseAsked => closed;

    /// <summary>m_74 (editAlign): set when the player moved the dialog (vfunc_77).</summary>
    public int EditAlign;
    bool placedFromFile;       // m_78
    bool realign;              // m_60 (UISwfEntity): set by a saved rate above 1, cleared after the load's layout
    bool dragging;             // m_70
    int closeState = 2;        // m_c0: 0 open, 1 closing (the close tween), 2 closed
    bool closed = true;        // m_68

    /// <summary>vfunc_26: the entity's listeners and cached child scripts go when its movie is unloaded (UiHost.Unload, before
    /// the swf is dropped).</summary>
    protected internal virtual void OnUnload() { }

    bool unloadRan;

    /// <summary>The Unload call (UISwfEntity::Unload, uiswfentity.cpp:241) runs vfunc_26 once per loaded movie: a dialog's
    /// OnEndClose runs it at the close, and UiHost.Unload runs it for a movie torn down without one.</summary>
    public void RunUnload()
    {
        if (unloadRan) return;
        unloadRan = true;
        DetachDragSnap();
        dragSnapFn = null;
        draggedSprite = null;
        dragSnapSiblings?.Clear();
        mainMotionState = default;
        innerMotionState = default;
        mainSlotCache = default;
        innerSlotCache = default;
        OnUnload();
    }

    internal void ResetUnload() => unloadRan = false;

    /// <summary>The input this controller holds while it is up (<see cref="KeyLayerHold"/>), null for none.</summary>
    protected virtual KeyLayerHold KeyHold => null;

    /// <summary>
    /// Every hold on the player's input goes back: the host calls it whenever its movie goes (<see cref="UiHost.Unload"/>,
    /// <see cref="UiHost.Release"/>), closed or not. A client dialog gives its keys back in its own hide (vfunc_47, vfunc_67), and
    /// its layer counts are never cleared (uicommon.cpp:1540-1682), so a window that goes without its close would keep the pc still
    /// at every later dialog. A second call gives nothing back twice.
    /// </summary>
    protected internal virtual void GiveKeys() => KeyHold?.Give();

    /// <summary>The dialog finished closing (OnEndClose, uidialog.cpp:893: Unload): the host drops the movie.</summary>
    public event Action Unloaded;

    /// <summary>A UIDialog: it opens, closes and keeps its place (public read of <see cref="IsDialog"/>).</summary>
    public bool IsDialogEntity => IsDialog;

    /// <summary>Raises <see cref="Unloaded"/>; a close inside the load of a host that subscribes after it is held
    /// (<see cref="UiHost.HoldUnloadedInLoad"/>).</summary>
    void RaiseUnloaded()
    {
        if (Host?.HoldUnloaded() != true) Unloaded?.Invoke();
    }

    internal void RaiseHeldUnloaded() => Unloaded?.Invoke();

    /// <summary>vfunc_55 (uidialog.cpp:487): closed (m_68) with the close finished (m_c0 2), not while the close tween runs.</summary>
    public bool IsClosed => closed && closeState == 2;
    /// <summary>The close has begun and its tween still runs.</summary>
    public bool CloseRuns => closed && closeState == 1;

    /// <summary>
    /// Closed by a swap the port does without unloading the movie: FUN_140ef4330 (uiugccubepalettedialog.cpp:2510) closes
    /// the always-on game menu (CloseDialog(0x4e28), which unloads its script) while the build palette is open and opens it
    /// again at :2500. The HUD keeps the movie loaded and hidden; while this is set the guide's lookups read the dialog as
    /// the client's closed one (vfunc_55 1, GetScript() 0): no arrow finds it and its dialog conditions answer closed.
    /// A change queues the guide's dialog event, as the close (uidialog.cpp:380) and the open (:585) do.
    /// </summary>
    public bool SwappedClosed
    {
        get => swappedClosed;
        set
        {
            if (swappedClosed == value) return;
            swappedClosed = value;
            Guide.GuideManager.Current?.QueueOccurrence(Guide.GuideOccurrence.Dialog, 0);
        }
    }
    bool swappedClosed;

    /// <summary>BindDragBar (UIDialog @0x141925fa0, uidialog.cpp:985): the child's setDragBar call on the movie, which makes the bar
    /// start and stop the window drag (the movie's onStartDrag / onStopDrag callbacks, StartDrag / StopDrag here). A dialog whose
    /// OnLoadComplete binds "m_dragBar" calls this; without it the movie never raises the drag.</summary>
    protected void BindDragBar(string name = "m_dragBar")
    {
        if (Host.Entity == null) return;
        // FUN_141926e30 asks the movie's container to FindButton(name), a search below the root (a bar inside a page clip is found too)
        object bar = Host.Child(name) ?? Host.FindNamed(name, Host.Entity as AsDisplayObject);
        if (bar != null) Host.Invoke(Host.Entity, "setDragBar", bar);   // no child: nothing
    }

    /// <summary>vfunc_52 (uidialog.cpp:220): the dialog has a m_dragBar child. Dialogs whose drag bar sits deeper override
    /// it (UIShopDialog returns 1).</summary>
    protected virtual bool HasDragBar => Host.Child("m_dragBar") != null;

    /// <summary>ASDisplayObject::GetPosition of m_30 (asdisplayobject.cpp:465).</summary>
    protected (float X, float Y) Position() =>
        ((float)Rt.ToNumber(Host.Get(Host.Entity, "x")), (float)Rt.ToNumber(Host.Get(Host.Entity, "y")));

    /// <summary>The dialog's own y on its stage now.</summary>
    public float EntityY => Host?.Entity == null ? 0f : Position().Y;

    /// <summary>Ours: the dialog's window covers the whole stage. It stays at the corner, and its place is not written over the one
    /// the player gave the desktop's window.</summary>
    public virtual bool CoversStage => false;

    /// <summary>ASDisplayObject::SetPositionFloat (asdisplayobject.cpp:195) of m_30.</summary>
    void SetPosition(float x, float y) { if (CoversStage) (x, y) = (0, 0); Host.Set(Host.Entity, "x", (double)x); Host.Set(Host.Entity, "y", (double)y); }

    /// <summary>The opening motion runs: the movie keeps its tween in a private slot, a window drawn natively in a public one.</summary>
    bool Opening => closeState == 0 && (!Rt.IsNullish(GetTweenSlot(Host.Entity, ref mainSlotCache, "m_openTween"))
                                        || !Rt.IsNullish(Host.Get(Host.Entity, "m_openTween")));

    /// <summary>
    /// The place beside another window. The client docks in vfunc_66, before startOpen takes the height the opening motion comes
    /// to rest at (uidialog.cpp:701-704). A window placed here while its motion runs already gave that height, so the motion ends,
    /// the window is placed, and it opens from there.
    /// </summary>
    void Dock(float x, float y)
    {
        bool opening = Opening;
        if (opening) Host.Invoke("stopOpenTweens");
        SetPosition(x, y);
        if (opening) StartOpenMotion();
    }

    /// <summary>Where the window stands, or comes to rest when its opening motion still runs (the motion ends there).</summary>
    public (float X, float Y) RestPosition()
    {
        if (Opening) Host.Invoke("stopOpenTweens");
        return Position();
    }

    /// <summary>The window opens where the one it replaces stood, so it keeps its place beside a shop or a storage.</summary>
    public void TakePlace((float X, float Y) place)
    {
        if (Host?.Entity == null) return;
        Dock(place.X, place.Y);
        if (hasOpenPos) openPos = place;
    }

    /// <summary>
    /// The width FUN_141275c30 takes for a window: its m_panel member's width rounded up (ASDisplayObject::GetWidthCeil,
    /// asdisplayobject.cpp:539), else ASWindow::GetWindowWidth (aswindow.cpp:55: getWindowWidth() rounded up, 0 when it
    /// gives null or undefined).
    /// </summary>
    float WindowWidth()
    {
        if (Host.Get(Host.Entity, "m_panel") is AsObject panel)
            return (float)Math.Ceiling(Rt.ToNumber(Host.Get(panel, "width")));
        var v = Host.Invoke(Host.Entity, "getWindowWidth");
        return Rt.IsNullish(v) ? 0f : (float)Math.Ceiling(Rt.ToNumber(v));
    }

    /// <summary>Width used for on-screen clamping and snapping, covering the panel/window and any top-right close button.</summary>
    internal float WindowClampWidth()
    {
        if (Host?.Entity == null) return 0f;
        if (CoversStage) return (float)Host.Player.StageW;
        float w = WindowWidth();
        if (w <= 0f) w = (float)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
        if (FindCloseButton() is AsObject close)
        {
            double cx = Rt.ToNumber(Host.Get(close, "x"));
            double cw = Rt.ToNumber(Host.Get(close, "width"));
            if (!double.IsNaN(cx) && !double.IsNaN(cw) && cw > 0 && cx + cw > w)
                w = (float)Math.Ceiling(cx + cw);
        }
        return float.IsFinite(w) && w > 0f ? w : 0f;
    }

    /// <summary>Height used for on-screen clamping and snapping.</summary>
    internal float WindowClampHeight()
    {
        if (Host?.Entity == null) return 0f;
        if (CoversStage) return (float)Host.Player.StageH;
        float h = 0f;
        if (Host.Get(Host.Entity, "m_panel") is AsObject panel)
            h = (float)Math.Ceiling(Rt.ToNumber(Host.Get(panel, "height")));
        if (h <= 0f)
        {
            var v = Host.Invoke(Host.Entity, "getWindowHeight");
            if (!Rt.IsNullish(v)) h = (float)Math.Ceiling(Rt.ToNumber(v));
        }
        if (h <= 0f) h = (float)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "height")));
        return float.IsFinite(h) && h > 0f ? h : 0f;
    }

    /// <summary>Height of the top title-bar / close-button band kept inside the stage.</summary>
    internal float WindowTitleBarHeight()
    {
        if (Host?.Entity == null) return WindowDragPolicy.DefaultTitleBarHeight;
        float bottom = 0f;
        if (FindDragBar() is AsObject bar)
        {
            double by = Rt.ToNumber(Host.Get(bar, "y"));
            double bh = Rt.ToNumber(Host.Get(bar, "height"));
            if (!double.IsNaN(by) && !double.IsNaN(bh) && bh > 0) bottom = MathF.Max(bottom, (float)(by + bh));
        }
        if (FindCloseButton() is AsObject close)
        {
            double cy = Rt.ToNumber(Host.Get(close, "y"));
            double ch = Rt.ToNumber(Host.Get(close, "height"));
            if (!double.IsNaN(cy) && !double.IsNaN(ch) && ch > 0) bottom = MathF.Max(bottom, (float)(cy + ch));
        }
        return bottom > 0f ? bottom : WindowDragPolicy.DefaultTitleBarHeight;
    }

    AsObject FindDragBar()
    {
        if (Host.Get(Host.Entity, "m_setupDragBar") is AsObject setup) return setup;
        return Host.Child("m_dragBar") as AsObject;
    }

    AsObject FindCloseButton() => (Host.Child("m_close") ?? Host.Child("m_btnClose") ?? Host.Child("m_closeBtn")) as AsObject;

    /// <summary>
    /// Local visual bounds origin offset (x, y) relative to <see cref="UiHost.Entity"/>'s registration point.
    /// Zero for standard top-left-origin dialogs; subclasses whose movie centers or shifts its panel relative to (0,0)
    /// (such as <c>AdPushLimitedBundleDialog</c>) override this so clamping keeps the visual box on screen.
    /// </summary>
    protected virtual (float X, float Y) WindowDragOrigin() => (0f, 0f);

    /// <summary>Called at the end of <see cref="StopDrag"/> after snapping, clamping, and saving transform.</summary>
    protected virtual void OnAfterStopDrag() { }

    (float X, float Y) ClampEntityPosition(float x, float y, double stageW, double stageH)
    {
        var (ox, oy) = WindowDragOrigin();
        var (vx, vy) = WindowDragPolicy.ClampPosition(x + ox, y + oy, stageW, stageH, WindowClampWidth(), WindowClampHeight(), WindowTitleBarHeight());
        return (vx - ox, vy - oy);
    }

    /// <summary>Current dialog bounds in stage units for sibling edge snapping.</summary>
    public DialogRect DialogBounds()
    {
        if (Host?.Entity == null) return default;
        var (x, y) = Position();
        var (ox, oy) = WindowDragOrigin();
        return new DialogRect(x + ox, y + oy, WindowClampWidth(), WindowClampHeight());
    }

    /// <summary>Port extension, not in the client: what the window shows on its stage, for the large windows of a touch screen: the
    /// dialog's entity, or what its movie puts beside that instead.</summary>
    public virtual AsDisplayObject ShownPart => Host?.Entity as AsDisplayObject;

    /// <summary>The place and size of <see cref="ShownPart"/>: the dialog's own where that is its entity and its movie tells a size (a
    /// component keeps the width of its first frame, which can be empty), else what it shows.</summary>
    public virtual DialogRect ShownBounds()
    {
        if (Host?.Entity == null) return default;
        if (ShownPart is not { } part) return default;
        bool own = part == Host.Entity;
        if (own && DialogBounds() is { Width: > 0f, Height: > 0f } told) return told;
        var b = own ? Touch.WindowBounds.Shown(part) : part.GetBounds(null);
        return b.IsEmpty ? default : new DialogRect((float)b.X, (float)b.Y, (float)b.W, (float)b.H);
    }

    /// <summary>Whether this dialog has a drag bar (public read for sibling snap collection).</summary>
    public bool IsDraggable => Host?.Entity != null && HasDragBar;

    protected (double W, double H) StageSize()
    {
        double w = Host.Player.StageW > 0 ? Host.Player.StageW : Host.ClientStageW;
        double h = Host.Player.StageH > 0 ? Host.Player.StageH : Host.ClientStageH;
        return (w, h);
    }

    /// <summary>
    /// FUN_141275c30 (unit_141274d10_uihelpers.cpp:554): <paramref name="right"/> placed beside <paramref name="left"/>, at
    /// the left one's remembered place (UIDialog::vfunc_66: its position when it opened, <paramref name="leftPlace"/>) plus
    /// its width. When the two would run past the stage's right edge (ASStage::GetStageWidth, the stage's stageWidth), the
    /// pair is centred: the left one moves to (stage width - both widths) / 2, plus <paramref name="leftOffset"/>.
    /// </summary>
    public static void PlaceSideBySide(UiController left, (float X, float Y) leftPlace, UiController right,
        (float X, float Y) leftOffset = default, (float X, float Y) rightOffset = default)
    {
        if (left?.Host?.Entity == null || right?.Host?.Entity == null) return;
        if (left.CoversStage || right.CoversStage) return;      // nothing is beside a window over the whole stage
        PlacedBeside?.Invoke(left, right);
        float leftWidth = left.WindowWidth(), rightWidth = right.WindowWidth();
        var (x, y) = leftPlace;
        int stageWidth = Rt.ToInt32(left.Host.Get(left.Host.Player.Stage, "stageWidth"));
        float both = leftWidth + rightWidth;
        float overflow = stageWidth - (x + both);
        if (overflow < 0f)
        {
            x += overflow;
            x -= (stageWidth - both) * 0.5f;
            left.Dock(x + leftOffset.X, y + leftOffset.Y);
        }
        right.Dock(x + leftWidth + rightOffset.X, y + rightOffset.Y);
    }

    /// <summary>Port extension, not in the client: told which window stands left of which, for the large windows of a touch screen
    /// (set only while they are on).</summary>
    public static Action<UiController, UiController> PlacedBeside;

    /// <summary>
    /// The dock of UIItemBreakBase::vfunc_43 (@0x1419a1bb0): this dialog at the inventory's x minus its own width
    /// (ASDisplayObject::GetWidthCeil: the entity's "width" rounded up, asdisplayobject.cpp:539), at the inventory's y.
    /// </summary>
    protected void PlaceLeftOf(UiController other)
    {
        if (Host?.Entity == null || other?.Host?.Entity == null || CoversStage || other.CoversStage) return;
        PlacedBeside?.Invoke(this, other);
        var (x, y) = other.Position();
        float width = (float)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
        Dock(x - width, y);
    }

    /// <summary>m_d8 (UIDialog::vfunc_66 @0x141924cb0, uidialog.cpp:597): the dialog's position as it opens, saved before
    /// startOpen shifts y by startOffsetY, cleared in vfunc_67 (uidialog.cpp:607).</summary>
    (float X, float Y) openPos;
    bool hasOpenPos;

    /// <summary>UIDialog::FUN_1419265c0 (@0x1419265c0, uidialog.cpp:1042): the remembered open position m_d8 (or the current
    /// position when not yet saved).</summary>
    public (float X, float Y) OpenPosition() => hasOpenPos ? openPos : Position();

    /// <summary>UIDialog::vfunc_66 (@0x141924cb0, uidialog.cpp:597): remembers m_d8 before startOpen runs (uidialog.cpp:701).
    /// Subclasses such as UIShopDialog override this to place beside another window before the open tween starts.</summary>
    protected virtual void OnOpenPosition()
    {
        if (Host?.Entity == null) return;
        openPos = Position();
        hasOpenPos = true;
    }

    /// <summary>
    /// The settings file's other members (a subclass's vfunc_53 after UIDialog's: UIQuestDialog writes its tab filters).
    /// </summary>
    protected virtual void SaveSettings(DialogSettings s) { }

    /// <summary>A subclass's vfunc_54 after UIDialog's.</summary>
    protected virtual void LoadSettings(DialogSettings s) { }

    /// <summary>
    /// vfunc_4 / vfunc_53 (uidialog.cpp:261, :296): with the movie loaded (m_4c) and a character folder, the file is written
    /// again from scratch: with a drag bar transform.editAlign, then transform.x and y (the dialog's position), then with a
    /// drag bar transform.rateX / rateY, the position over the client size times the UI scale (DAT_143af62d4 / 62d8 times
    /// FUN_141276490). m_7c is 1 for every dialog here (UIDialog ctor, UIQuestDialog :295), so no width and height.
    /// </summary>
    public virtual void SaveTransform()
    {
        if (!IsDialog || Host.Entity == null || Host.Folder == null || CoversStage) return;
        var s = new DialogSettings(TypeName);
        bool bar = HasDragBar;
        if (bar) s.Set("transform", "editAlign", EditAlign);
        var (x, y) = Position();
        DialogTransform.Write(s, x, y, bar, Host.ClientStageW, Host.ClientStageH);
        SaveSettings(s);
        Host.Folder.Write(TypeName + ".xml", s.ToString());
    }

    /// <summary>
    /// vfunc_5 / vfunc_54 (uidialog.cpp:279, :324), before the load's layout: a file with the type's root element marks the
    /// dialog placed from its file (m_78). With a drag bar it reads editAlign and the position; a saved rateX or rateY of 0
    /// or more places it at the rates times the client size times the UI scale instead (both, the missing one as -1), and a
    /// rate above 1 marks it for re-alignment (m_60).
    /// </summary>
    public virtual void LoadTransform()
    {
        if (!IsDialog || Host.Folder == null) return;
        var s = DialogSettings.Parse(TypeName, Host.Folder.Read(TypeName + ".xml"));
        if (s == null) return;
        if (HasDragBar && Host.Entity != null)
        {
            s.Get("transform", "editAlign", ref EditAlign);
            var (x, y, rateOver1) = DialogTransform.Read(s, Host.ClientStageW, Host.ClientStageH);
            if (rateOver1) realign = true;
            else
            {
                var (sw, sh) = StageSize();
                (x, y) = ClampEntityPosition(x, y, sw, sh);
            }
            SetPosition(x, y);
        }
        LoadSettings(s);
        placedFromFile = true;
    }

    /// <summary>Ours: the dialog's file was replaced while it is up (a settings import). It is read again, and what the movie got
    /// from it at the load is given to the movie again.</summary>
    public virtual void ReloadAfterImport() => LoadTransform();

    /// <summary>
    /// FUN_1422dc450 (uiswfentity.cpp:347): an entity an align widget holds asks for the widgets' layout (done on the next
    /// update, <see cref="AlignWidgetManager.ProcessPendingLayout"/>), any other is laid out now; then m_60 cleared.
    /// </summary>
    public void LayoutAndClear(double stageW, double stageH)
    {
        bool kept = IsDialog && Host?.Entity != null && KeepsPlace(stageW, stageH);
        if (Model.AlignWidgets is { } aw && aw.HasWidgetForEntity(this, false)) aw.RequestLayout(false);
        else Layout(stageW, stageH);
        realign = false;
        if (hasOpenPos && IsDialog && !IsClosed && !kept && Host?.Entity != null)
            openPos = Position();
    }

    /// <summary>UISwfEntity::vfunc_44 (uiswfentity.cpp:587): ASDisplayObject::vfunc_2 on m_30; returns its width, rounded
    /// up.</summary>
    internal int AlignTo(int alignType, int dx, int dy)
    {
        Host.Align(Host.Entity, alignType, dx, dy);
        return (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "width")));
    }

    /// <summary>
    /// UIDialog::vfunc_18 (uidialog.cpp:734), the window was resized: an open dialog with a drag bar keeps its position's
    /// ratio to the stage, from the stage size cached before the resize (GFxManager::FUN_1422b0840; ResizeMovies caches it
    /// before resizing each movie, gfxmanager.cpp:164) to the new one. An opening dialog first stops its open tween
    /// (FUN_141924510) and updates m_d8 (uidialog.cpp:753-756). Then UISwfEntity::vfunc_18: the layout (FUN_1422dc450).
    /// </summary>
    public virtual void Resize(double oldW, double oldH, double newW, double newH)
    {
        if (IsDialog && HasDragBar && !IsClosed)
        {
            if (Opening) Host.Invoke("stopOpenTweens");
            var (x, y) = Position();
            var (fx, fy) = DialogTransform.Rescale(x, y, oldW, oldH, newW, newH);
            (fx, fy) = ClampEntityPosition(fx, fy, newW, newH);
            SetPosition(fx, fy);
            if (hasOpenPos) openPos = (fx, fy);
        }
        LayoutAndClear(newW, newH);
    }

    /// <summary>
    /// UIDialog::vfunc_17 (uidialog.cpp:764), run for every loaded entity when the render device is restored after a
    /// resize or a screen mode change (GFxService::vfunc_17 -> UISwfEntityManager::vfunc_5, gfxservice.cpp:101): an open
    /// dialog with a drag bar keeps its position's ratio to the stage, from the stage cached before the resize to the new
    /// one. Unlike <see cref="Resize"/> (vfunc_18) it leaves an open tween running. The layout follows separately, once
    /// every entity has taken this step (UISwfEntityManager::vfunc_1, <see cref="LayoutAndClear"/>).
    /// </summary>
    public void RestoreDevice(double oldW, double oldH, double newW, double newH)
    {
        if (!IsDialog || !HasDragBar || IsClosed) return;
        var (x, y) = Position();
        var (fx, fy) = DialogTransform.Rescale(x, y, oldW, oldH, newW, newH);
        (fx, fy) = ClampEntityPosition(fx, fy, newW, newH);
        SetPosition(fx, fy);
        if (hasOpenPos) openPos = (fx, fy);
    }

    /// <summary>UIDialog::vfunc_28 (uidialog.cpp:879): the dialog callbacks every UIDialog handles before its subclass.</summary>
    internal bool DialogCallback(string name)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclosedialog": Close(); return true;           // vfunc_70 -> vfunc_67 (vfunc_71 is 0)
            case "onstartdrag": StartDrag(); return true;         // vfunc_76
            case "onstopdrag": StopDrag(); return true;           // vfunc_77
            case "ontopmostlayer": BringToFront(); return true;   // vfunc_78
            case "onendclose":      // m_c0 not 2: closed, the guide's dialog occurrence (3), Unload
                if (closeState != 2) { closeState = 2; Guide.GuideManager.Current?.QueueOccurrence(Guide.GuideOccurrence.Dialog, 0); RunUnload(); RaiseUnloaded(); }
                return true;
        }
        return false;
    }

    AsFunction dragSnapFn;
    Ms2.Avm2.Flash.AsStage dragSnapStage;
    Ms2.Avm2.Flash.AsSprite draggedSprite;
    List<DialogRect> dragSnapSiblings;
    /// <summary>Where a dialog was when a drag of it began while the touch controls have it at a place of their own: such a drag moves
    /// nothing and saves nothing.</summary>
    (float X, float Y)? shiftedDrag;
    float dragW, dragH, dragTitleH, dragOriginX, dragOriginY, dragBottomHudMargin;

    /// <summary>Port extension, not in the client: true when the window's place is not the movie's now (a touch screen's large
    /// window), so its bar moves nothing in the movie.</summary>
    public Func<bool> DragTaken;

    /// <summary>vfunc_76 (uidialog.cpp:787): begins a drag, clamping the AS3 drag rect to keep the title bar and close button
    /// on screen and attaching optional magnetic edge snapping while dragged.</summary>
    void StartDrag()
    {
        if (DragTaken?.Invoke() == true)
        {
            Host.Invoke("stopDrag");
            return;
        }
        dragging = true;
        draggedSprite = null;
        shiftedDrag = null;
        if (Host?.Entity == null || Host.Player == null) return;
        if (Host.Player.HostLoader is { } shift && (shift.Matrix.Tx != 0.0 || shift.Matrix.Ty != 0.0))
        {
            shiftedDrag = Position();
            Host.Invoke("stopDrag");
            return;
        }
        // Only clamp startDrag() bounds and attach magnetic snapping when startDrag() actually started a sprite drag;
        // DockingDialog subclasses drive movement through their own onMoveWindow docking loop without startDrag().
        if (Host.Player.DraggedSprite is not Ms2.Avm2.Flash.AsSprite dragged) return;
        draggedSprite = dragged;
        var (sw, sh) = StageSize();
        dragW = WindowClampWidth();
        dragH = WindowClampHeight();
        dragTitleH = WindowTitleBarHeight();
        (dragOriginX, dragOriginY) = WindowDragOrigin();
        if (sw > 0 && sh > 0)
        {
            var (minX, minY, maxX, maxY) = WindowDragPolicy.ClampBounds(sw, sh, dragW, dragH, dragTitleH);
            double gx0 = minX - dragOriginX, gy0 = minY - dragOriginY;
            double gx1 = maxX - dragOriginX, gy1 = maxY - dragOriginY;
            double lx0 = gx0, ly0 = gy0, lx1 = gx1, ly1 = gy1;
            if (dragged.Parent != null)
            {
                (lx0, ly0) = dragged.Parent.GlobalToLocal(gx0, gy0);
                (lx1, ly1) = dragged.Parent.GlobalToLocal(gx1, gy1);
            }
            double bx = Math.Min(lx0, lx1), by = Math.Min(ly0, ly1);
            double bw = Math.Abs(lx1 - lx0), bh = Math.Abs(ly1 - ly0);
            var rect = Ms2.Avm2.Flash.AsRectangle.New(Host.RT, bx, by, bw, bh);
            dragged.startDrag(false, rect);
            if (Host.Get(Host.Entity, "m_dragRect") is Ms2.Avm2.Flash.AsRectangle mr)
            {
                mr.x = bx; mr.y = by; mr.width = bw; mr.height = bh;
            }
        }
        if (Model.IsWindowEdgeSnap)
        {
            dragSnapSiblings ??= new List<DialogRect>(8);
            Model.GatherSiblingDialogs(this, dragSnapSiblings);
            dragBottomHudMargin = Model.EffectiveBottomHudMargin();
            AttachDragSnap();
        }
    }

    void AttachDragSnap()
    {
        if (Host?.Player?.Stage == null || !Model.IsWindowEdgeSnap) return;
        if (dragSnapStage == Host.Player.Stage) return;
        DetachDragSnap();
        dragSnapFn ??= new AsPlainFunction(Host.RT,
            new NativeMethod("window drag snap", (_, _) => { ApplyDragSnap(); return null; }, (_, _) => { ApplyDragSnap(); return null; }));
        dragSnapStage = Host.Player.Stage;
        dragSnapStage.addEventListener("mouseMove", dragSnapFn, false, 0, true);
    }

    void DetachDragSnap()
    {
        if (dragSnapStage != null && dragSnapFn != null)
            dragSnapStage.removeEventListener("mouseMove", dragSnapFn);
        dragSnapStage = null;
    }

    internal void ApplyDragSnap()
    {
        if (Host?.Player?.DraggedSprite is not Ms2.Avm2.Flash.AsSprite target) return;
        ApplyDragSnapTo(target);
    }

    void ApplyDragSnapTo(Ms2.Avm2.Flash.AsSprite target)
    {
        if (!dragging || target == null || Host?.Entity == null || Host.Player == null || !Model.IsWindowEdgeSnap || Host.Player.AltKeyDown) return;
        var (sw, sh) = StageSize();
        if (sw <= 0 || sh <= 0) return;
        double gx = target.Matrix.Tx, gy = target.Matrix.Ty;
        if (target.Parent != null) (gx, gy) = target.Parent.LocalToGlobal(gx, gy);
        float vx = (float)gx + dragOriginX;
        float vy = (float)gy + dragOriginY;
        var (sx, sy) = WindowDragPolicy.SnapAndClamp(
            vx, vy, dragW, dragH, dragTitleH,
            sw, sh, dragBottomHudMargin, dragSnapSiblings);
        float targetGx = sx - dragOriginX;
        float targetGy = sy - dragOriginY;
        if (MathF.Abs(targetGx - (float)gx) > 1e-3f || MathF.Abs(targetGy - (float)gy) > 1e-3f)
        {
            double lx = targetGx, ly = targetGy;
            if (target.Parent != null) (lx, ly) = target.Parent.GlobalToLocal(targetGx, targetGy);
            var m = target.Matrix;
            m.Tx = lx;
            m.Ty = ly;
            target.Matrix = m;
            target.ScriptMoved();
        }
    }

    /// <summary>vfunc_77 (uidialog.cpp:794): a drag that ends marks the dialog moved (m_74) and saves the file.</summary>
    void StopDrag()
    {
        if (!dragging) return;
        if (shiftedDrag is { } home)
        {
            (shiftedDrag, dragging) = (null, false);
            Host.Invoke("stopDrag");
            SetPosition(home.X, home.Y);
            return;
        }
        var sprite = draggedSprite;
        draggedSprite = null;
        if (sprite != null) ApplyDragSnapTo(sprite);
        DetachDragSnap();
        Host.Invoke("stopDrag");
        dragging = false;
        if (sprite != null && Host?.Entity != null)
        {
            var (sw, sh) = StageSize();
            if (sw > 0 && sh > 0)
            {
                var (x, y) = Position();
                var (cx, cy) = ClampEntityPosition(x, y, sw, sh);
                if (MathF.Abs(cx - x) > 1e-3f || MathF.Abs(cy - y) > 1e-3f) SetPosition(cx, cy);
            }
        }
        EditAlign = 1;
        SaveTransform();
        OnAfterStopDrag();
    }

    /// <summary>m_c4 (SetTweenEnabled, uidialog.cpp:363): the dialog opens and closes with the movie's tween (startOpen /
    /// startClose). The UIDialog ctor sets it 0 (uidialog.cpp:200); only the dialogs whose ctor calls SetTweenEnabled(1) turn it
    /// on, and each of those overrides this with its ctor cite. No other SetTweenEnabled call is live: the preload pair in
    /// vfunc_65 / OnLoadComplete (uidialog.cpp:571-578, 705-710) runs only with m_158 set, which nothing sets.</summary>
    protected virtual bool TweenEnabled => false;

    struct MotionOffsetState
    {
        public AsObject Entity;
        public double OrigStartAlpha, OrigStartOffsetY, OrigTopOffsetY;
        public bool Scaled;
    }

    struct TweenSlotCache
    {
        public AsClass Class;
        public Name OpenTween, OpenTween2, CloseTween;
        public bool HasOpenTween, HasOpenTween2, HasCloseTween;
    }

    MotionOffsetState mainMotionState, innerMotionState;
    TweenSlotCache mainSlotCache, innerSlotCache;

    /// <summary>Finds an instance slot by local name across public, protected, and private namespaces on <paramref name="o"/>.</summary>
    internal static bool TryFindSlot(AsObject o, string local, out Name name)
    {
        name = default;
        if (o?.Class?.InstanceTraits == null) return false;
        foreach (var b in o.Class.InstanceTraits.All)
            if (b.Local == local && b.Kind == BindingKind.Slot)
            {
                name = b.Ns.Kind == NsKind.Public ? Name.Public(local) : new Name(local, new[] { b.Ns });
                return true;
            }
        return false;
    }

    static void EnsureTweenSlots(AsObject o, ref TweenSlotCache cache)
    {
        var cls = o?.Class;
        if (cls == null || ReferenceEquals(cache.Class, cls)) return;
        cache = new TweenSlotCache
        {
            Class = cls,
            HasOpenTween = TryFindSlot(o, "m_openTween", out var open),
            OpenTween = open,
            HasOpenTween2 = TryFindSlot(o, "m_openTween2", out var open2),
            OpenTween2 = open2,
            HasCloseTween = TryFindSlot(o, "m_closeTween", out var close),
            CloseTween = close,
        };
    }

    bool TryGetTweenSlot(AsObject o, ref TweenSlotCache cache, string local, out Name name)
    {
        EnsureTweenSlots(o, ref cache);
        switch (local)
        {
            case "m_openTween": name = cache.OpenTween; return cache.HasOpenTween;
            case "m_openTween2": name = cache.OpenTween2; return cache.HasOpenTween2;
            case "m_closeTween": name = cache.CloseTween; return cache.HasCloseTween;
            default: return TryFindSlot(o, local, out name);
        }
    }

    object GetTweenSlot(AsObject o, ref TweenSlotCache cache, string local) =>
        o != null && TryGetTweenSlot(o, ref cache, local, out var n) ? Host.RT.GetProperty(o, n) : null;

    void SetTweenSlot(AsObject o, ref TweenSlotCache cache, string local, object value)
    {
        if (o != null && TryGetTweenSlot(o, ref cache, local, out var n)) Host.RT.SetProperty(o, n, value);
    }

    /// <summary>
    /// Stops both open and close tweens on <see cref="UiHost.Entity"/>. Retail <c>OpenCloseTween.stopTweens()</c>
    /// (main.gfx) calls only <c>stopOpenTweens()</c>, leaving an active <c>m_closeTween</c> running; invoke
    /// <c>stopCloseTween</c> and clear <c>m_closeTween</c> when present so <see cref="CloseAtOnce"/> cancels an
    /// in-flight close cleanly without a stray <c>OnEndClose</c> later.
    /// </summary>
    protected void StopTweens()
    {
        Host.Invoke("stopTweens");
        StopActiveCloseTween(Host.Entity, ref mainSlotCache);
        if (Host.Get(Host.Entity, "m_dialog") is AsObject inner)
            StopActiveCloseTween(inner, ref innerSlotCache);
    }

    void StopActiveCloseTween(AsObject target, ref TweenSlotCache cache)
    {
        if (target == null || Rt.IsNullish(GetTweenSlot(target, ref cache, "m_closeTween"))) return;
        Host.Invoke(target, "stopCloseTween");
        SetTweenSlot(target, ref cache, "m_closeTween", null);
    }

    void ApplyMotionOffsets(AsObject target, ref MotionOffsetState state, bool snappy)
    {
        if (target == null) return;
        if (!ReferenceEquals(state.Entity, target))
        {
            if (!snappy) return;
            state.Entity = target;
            state.OrigStartAlpha = Rt.ToNumber(Host.Invoke(target, "getStartAlpha"));
            state.OrigStartOffsetY = Rt.ToNumber(Host.Invoke(target, "getStartOffsetY"));
            state.OrigTopOffsetY = Rt.ToNumber(Host.Invoke(target, "getTopOffsetY"));
            state.Scaled = false;
        }
        if (double.IsNaN(state.OrigStartAlpha) || double.IsNaN(state.OrigStartOffsetY) || double.IsNaN(state.OrigTopOffsetY)) return;
        if (snappy)
        {
            if (!state.Scaled)
            {
                Host.Invoke(target, "setAniDetail",
                    state.OrigStartAlpha,
                    state.OrigStartOffsetY * Ms2.Formats.Options.WindowMotionOptions.SnappyStartOffsetScale,
                    state.OrigTopOffsetY * Ms2.Formats.Options.WindowMotionOptions.SnappyTopOffsetScale);
                state.Scaled = true;
            }
        }
        else if (state.Scaled)
        {
            Host.Invoke(target, "setAniDetail", state.OrigStartAlpha, state.OrigStartOffsetY, state.OrigTopOffsetY);
            state.Scaled = false;
        }
    }

    void ScaleTweenDuration(AsObject target, ref TweenSlotCache cache, string field, double factor)
    {
        if (target == null || GetTweenSlot(target, ref cache, field) is not AsObject tween) return;
        double dur = Rt.ToNumber(Host.Get(tween, "duration"));
        if (!double.IsNaN(dur) && dur > 0) Host.Set(tween, "duration", dur * factor);
    }

    static void EnsureFullAlpha(AsObject target)
    {
        if (target is Ms2.Avm2.Flash.AsDisplayObject d && d.alpha < 1.0)
            d.alpha = 1.0;
    }

    void StartOpenMotion()
    {
        var mode = Host?.Model?.EffectiveWindowAnimation ?? Ms2.Formats.Options.WindowAnimationMode.Classic;
        var inner = Host.Get(Host.Entity, "m_dialog") as AsObject;
        if (mode == Ms2.Formats.Options.WindowAnimationMode.Instant)
        {
            EnsureFullAlpha(Host.Entity);
            if (inner != null) EnsureFullAlpha(inner);
            return;
        }
        bool snappy = mode == Ms2.Formats.Options.WindowAnimationMode.Snappy;
        ApplyMotionOffsets(Host.Entity, ref mainMotionState, snappy);
        if (inner != null) ApplyMotionOffsets(inner, ref innerMotionState, snappy);
        Host.Invoke("startOpen");
        if (snappy)
        {
            ScaleTweenDuration(Host.Entity, ref mainSlotCache, "m_openTween", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
            ScaleTweenDuration(Host.Entity, ref mainSlotCache, "m_openTween2", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
            if (inner != null)
            {
                ScaleTweenDuration(inner, ref innerSlotCache, "m_openTween", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
                ScaleTweenDuration(inner, ref innerSlotCache, "m_openTween2", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
            }
        }
    }

    void StartCloseMotion()
    {
        var mode = Host?.Model?.EffectiveWindowAnimation ?? Ms2.Formats.Options.WindowAnimationMode.Classic;
        bool snappy = mode == Ms2.Formats.Options.WindowAnimationMode.Snappy;
        var inner = Host.Get(Host.Entity, "m_dialog") as AsObject;
        ApplyMotionOffsets(Host.Entity, ref mainMotionState, snappy);
        if (inner != null) ApplyMotionOffsets(inner, ref innerMotionState, snappy);
        Host.Invoke("startClose");
        if (snappy)
        {
            ScaleTweenDuration(Host.Entity, ref mainSlotCache, "m_closeTween", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
            if (inner != null)
                ScaleTweenDuration(inner, ref innerSlotCache, "m_closeTween", Ms2.Formats.Options.WindowMotionOptions.SnappyDurationScale);
        }
    }

    /// <summary>
    /// vfunc_67 (uidialog.cpp:607): FUN_141924190 (an unfinished drag ends and saves, m_78 cleared), then FUN_141924330
    /// (:393). With the tween on: stopTweens, the file saved while the dialog was open (m_68 0), the closing state and
    /// startClose; the movie's OnEndClose unloads it. With it off (or Instant window animation): FUN_1422dc080, the file
    /// saved and the movie unloaded now, closed (m_c0 2).
    /// </summary>
    public virtual void Close() => CloseDialog();

    void CloseDialog()
    {
        if (!IsDialog) return;
        if (!closed)
        {
            placedFromFile = false;
            StopDrag();
            LayerPlace = 0;            // FUN_141924190 (:378): RemoveFromLayer(this, m_e0)
            if (ListedType != 0) Model.UnlistOpenDialog(ListedType);   // (:384-388) s_openDialogs.RemoveAt(Find(vfunc_48()))
            Guide.GuideManager.Current?.QueueOccurrence(Guide.GuideOccurrence.Dialog, 0);   // FUN_141924190 (uidialog.cpp:380)
            if (!AlwaysOn && PlaysDialogSound) UiSound.PlayDialog(DialogCloseSound, Host?.Id);                   // (:382) PlaySystemSound(m_d0, "")
        }
        bool instant = Host?.Model?.EffectiveWindowAnimation == Ms2.Formats.Options.WindowAnimationMode.Instant;   // a controller with no host or model (tests) closes as Classic
        if (!TweenEnabled || closeAtOnce || instant)
        {
            if (TweenEnabled) StopTweens();
            SaveTransform();
            openPos = default; hasOpenPos = false;    // UIDialog::vfunc_67 (uidialog.cpp:614): m_d8 = ZERO
            closed = true;
            if (closeState != 2) { closeState = 2; RunUnload(); RaiseUnloaded(); }
            return;
        }
        if (closeState == 1) return;                  // already playing the close tween: do not restart from alpha 0
        StopTweens();
        if (!closed) SaveTransform();
        openPos = default; hasOpenPos = false;        // UIDialog::vfunc_67 (uidialog.cpp:614): m_d8 = ZERO
        closeState = 1;
        StartCloseMotion();
        closed = true;
    }

    /// <summary>
    /// The part of a subclass's OnLoadComplete that runs before it calls UIDialog's, whose UISwfEntity::OnLoadComplete
    /// (uiswfentity.cpp:443) reads the settings file and aligns the dialog (the host runs those between this and
    /// <see cref="OnLoadComplete"/>).
    /// </summary>
    public virtual void OnLoadCompleteBeforeBase() { }

    /// <summary>
    /// The visibility UISwfEntity::OnLoadComplete gives the entity (m_58, 1 by default: uiswfentity.cpp:39; applied by
    /// vfunc_8 at :445 -> :184). Subclasses whose constructor clears it start hidden until their movie shows itself.
    /// </summary>
    public virtual bool VisibleOnLoad => true;

    /// <summary>
    /// Whether that load step reaches the entity at all: vfunc_8 sets the visibility only when the root is an ASMovieClip
    /// (the dynamic_cast at uiswfentity.cpp:186). UIHeadUpDisplay, UIHudEntity, UIDialog and the classes with their own
    /// vfunc_41 wrap the root in one (CreateGameEntity, ASUIComponent, ASDialog); the base vfunc_41 (:568) makes a plain
    /// ASDisplayObject, so a class that keeps it (vftable slot 41 = 0x1422dc8c0) leaves the movie's own visibility. The
    /// movies that are no UISwfEntity (the cursor and tooltip GFxMovies) have no such step either.
    /// </summary>
    public virtual bool LoadSetsVisibility => true;

    /// <summary>
    /// The classes of the clips a HUD movie makes when its first drawing comes on an event during play, not at its load (a
    /// chat balloon over a speaker, a sale sign over a plot): the atlases those clips can draw are read ahead once the loading
    /// screen is gone and kept until a frame takes each one, so that first show makes only the textures in its frame (the
    /// host's read-ahead, MovieDialog). Null (the default) reads nothing ahead past the load's.
    /// </summary>
    public virtual IReadOnlyList<string> ReadAheadClasses => null;

    /// <summary>
    /// Whether the movie's view holds every atlas it has drawn from until the movie is let go, as the client's loaded movie
    /// holds its images: for a HUD movie whose clips come and go during play. Without it (the default) an atlas only a passing
    /// clip draws from is let go at the next garbage collection and read, decoded and uploaded again, in a frame of play, by
    /// the clip's next show (the host's textures, As3View).
    /// </summary>
    public virtual bool KeepsAtlases => false;

    /// <summary>
    /// Lets the kept atlases of <see cref="KeepsAtlases"/> go, set by the host: where the client unloads a movie that stays
    /// loaded here (a HUD movie at a field's leave), its images go with it. The next show keeps the ones it draws from again.
    /// </summary>
    public Action ReleaseAtlases;

    /// <summary>
    /// What a subclass's vfunc_8(nVisible) does besides setting the entity's visibility, which the host calls after it set it
    /// (UIModalDialog takes and gives back the s_keyInput layers, <see cref="ModalDialogController"/>).
    /// </summary>
    public virtual void SetEntityVisible(bool visible) { }

    /// <summary>UIDialog::OnLoadComplete (uidialog.cpp:696): vfunc_66 (open position m_d8), open (m_c0 0), shown, and startOpen when the tween is on (m_c4).</summary>
    public virtual void OnLoadComplete()
    {
        if (!IsDialog) return;
        OnOpenPosition();                             // UIDialog::vfunc_66 (uidialog.cpp:701) before startOpen (:704)
        closed = false;
        closeState = 0;
        unloadRan = false;
        if (ShownByDialogLoad) Host.SetVisible(Host.Entity, true);
        if (TweenEnabled) StartOpenMotion();
    }

    /// <summary>Whether <see cref="OnLoadComplete"/> shows the entity. UIDialog::OnLoadComplete itself never does (uidialog.cpp:696-711:
    /// FUN_141926880, vfunc_66 reads the position, m_c0 0, startOpen); false for a dialog whose movie shows itself after initData
    /// (UIIGuideMovieDialog).</summary>
    protected virtual bool ShownByDialogLoad => true;

    /// <summary>
    /// UIDialog::OnLoadComplete's open state (m_c0 0, shown) for a dialog that is not run as one here
    /// (<see cref="IsDialog"/> false) but whose client OnLoadComplete still calls UIDialog's, so <see cref="IsClosed"/> is false.
    /// </summary>
    protected void MarkOpen() { closed = false; closeState = 0; unloadRan = false; }
    /// <summary>Pairs with <see cref="MarkOpen"/> when a non-dialog (<see cref="IsDialog"/> false) closes.</summary>
    protected void MarkClosed() { closed = true; closeState = 2; }

    /// <summary>A call the subclass's vfunc_28 takes before UIDialog's dialog calls (UIGameOptionDialog's OnCloseDialog);
    /// true = handled.</summary>
    public virtual bool OnCallbackBeforeDialog(string name, object[] args) => false;

    /// <summary>ExternalInterface callback from the movie; true = handled.</summary>
    public virtual bool OnCallback(string name, object[] args) => false;

    /// <summary>MS2DataModel.getUserData(id, name, args) (vfunc_45): the members of the returned object, or null.
    /// UIObject's (uiobject.cpp:115-200) answers "getTooltip" with <see cref="GetTooltip"/> (vfunc_49), "webPage" /
    /// "externalWeb", the text link methods ("worldmap", "quest", "itemdictionary", "npcdictionary", "dungeon",
    /// "petCollectGroup") through the host's hooks. A link method takes its id from the first argument,
    /// which the movie passes as the second field of the event text (TooltipManager.showTooltipTextLinkEvent).</summary>
    public virtual IDictionary<string, object> GetUserData(string name, object[] args)
    {
        var model = Host?.Model;
        switch (name)
        {
            case "getTooltip": return GetTooltip(args);
            // vfunc_45 (uiobject.cpp:118, :128): the link events of a text field, the page in the web browser dialog or in
            // the external browser, by the address in the first argument
            case "webPage": model?.OpenWebPage?.Invoke(LinkText(args)); return null;
            case "externalWeb": model?.OpenExternalWeb?.Invoke(LinkText(args)); return null;
            // vfunc_45 (uiobject.cpp:131-137): UIWorldMapDialog(0x4e42) SetPendingField(id), then the open
            case "worldmap": model?.OpenWorldMapAtField?.Invoke(LinkId(args)); return null;
            // vfunc_45 (uiobject.cpp:138-148): the quest dialog's HasAvailable(id); false shows the unknown quest notice,
            // true focuses the quest and opens the log
            case "quest":
            {
                if (model?.OpenQuestLogAtQuest == null) return null;
                int id = LinkId(args);
                if (model.QuestLinkAvailable?.Invoke(id) != true)
                {
                    model.ShowCommonNotice?.Invoke("s_quest_dialog_unknown_quest");
                    return null;
                }
                model.OpenQuestLogAtQuest(id);
                return null;
            }
            // vfunc_45 (uiobject.cpp:149-155): the dictionary on tab 3, the item's name from string table 1
            case "itemdictionary":
            {
                if (model?.OpenDictionaryTabWithSearch == null) return null;
                model.OpenDictionaryTabWithSearch(3, model.Tables.ItemName(LinkId(args)));
                return null;
            }
            // vfunc_45 (uiobject.cpp:156-168): FindNpcData(id); friendly npcs tab 1, the others tab 2, the npc's name (title
            // and name, FUN_1401aa6a0) as the search
            case "npcdictionary":
            {
                if (model?.OpenDictionaryTabWithSearch == null) return null;
                int id = LinkId(args);
                if (model.NpcFriendly?.Invoke(id) is not int friendly) return null;
                model.OpenDictionaryTabWithSearch(friendly > 0 ? 1 : 2, model.Tables.NpcNameWithTitle(id));
                return null;
            }
            // vfunc_45 (uiobject.cpp:175-183): UIDungeonRoomDialog(0x4ebd) closes when open, OpenRoom(id), then the open
            case "dungeon": model?.OpenDungeonRoom?.Invoke(LinkId(args)); return null;
            // vfunc_45 (uiobject.cpp:169-174): UIPetSystemDialog(0x4f38) OpenCollectTab(id) when the window is open
            case "petCollectGroup": model?.OpenPetCollectGroup?.Invoke(LinkId(args)); return null;
            default: return null;
        }
    }

    /// <summary>
    /// ASData::FUN_1422b8d30 (asdata.cpp:291-305): the head of the call's arguments as a narrow string; "" when the call gave
    /// none or the head is not a string (a number, bool or null is dropped), a wide string converted. The movie's link
    /// handler passes every field as String(l3[i]) (TooltipManager.showTooltipTextLinkEvent), so a malformed link with no
    /// second field gives "" here and id 0 below.
    /// </summary>
    static string LinkText(object[] args) => args is { Length: > 0 } && args[0] is string s ? s : "";

    /// <summary>
    /// ParseUInt (packetlogger.cpp:150 -> atoi): the leading decimal integer of a link's text field (leading C-locale white
    /// space, one sign, digits), 0 when there is none; the CRT's atoi clamps an overflow to INT_MAX / INT_MIN. Every link id
    /// is this parse of the first argument.
    /// </summary>
    static int LinkId(object[] args)
    {
        string s = LinkText(args);
        int i = 0;
        while (i < s.Length && (s[i] == ' ' || s[i] is >= '\t' and <= '\r')) i++;     // isspace in the C locale
        bool negative = false;
        if (i < s.Length && (s[i] == '+' || s[i] == '-')) { negative = s[i] == '-'; i++; }
        long value = 0;
        bool any = false;
        for (; i < s.Length && s[i] >= '0' && s[i] <= '9'; i++)
        {
            any = true;
            if (value <= int.MaxValue) value = value * 10 + (s[i] - '0');
        }
        if (!any) return 0;
        if (negative) value = -value;
        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }


    /// <summary>vfunc_45's answers that are a plain value rather than an object (a GFx::Value bool, number or string
    /// set on the result), asked when <see cref="GetUserData"/> gives null; null = no answer.</summary>
    public virtual object GetUserValue(string name, object[] args) => null;

    /// <summary>vfunc_49 (UIObject's @0x14131edf0 is empty): the tooltip of a movie item whose tooltip text is
    /// "#callback" (TooltipManager.showTooltipMouseEvent passes the item's name), an <see cref="AsTooltip"/>; null = none.</summary>
    public virtual IDictionary<string, object> GetTooltip(object[] args) => null;

    /// <summary>The movie's ExternalInterface events other than its dialog calls (GFxMovie vfunc_4 of the movie's own
    /// class, e.g. GFxMovieTooltip's "initializeClass"); true = handled.</summary>
    public virtual bool OnMovieEvent(string ev, object[] args) => false;

    public virtual void OnStatus(StatusEvent e) { }

    /// <summary>The value a DataBinding slot name currently holds (null = empty); the model's item slots
    /// (<see cref="UiModel.ItemSlots"/>) by default.</summary>
    public virtual object GetBinding(string name)
        => Host?.Model is { } m && m.ItemSlots.TryGetValue(name, out var slot) ? slot.Value(Host, m, m.ItemSlotSources) : null;

    /// <summary>BindData::vfunc_9 (DragSlot base @0x1422c8dd0: nothing): NotifyBinding::CreateBindingImpl's SetData gave the
    /// binding <paramref name="name"/> its AS data, the object that called DataBinding.createBinding (a slot).</summary>
    public virtual void OnBindData(string name, object data) { }

    /// <summary>GameDataModel.getBagSlotBindings(bag): the slot binding names of a bag.</summary>
    public virtual IEnumerable<string> GetBagSlotBindings(string bag) => Array.Empty<string>();

    /// <summary>The slot bound as <paramref name="name"/>'s tooltip (ITooltip::vfunc_0, which NotifyDragSlot::GetSlotTooltip
    /// calls); null when no slot is bound so; an empty tooltip when the slot has none.</summary>
    /// <remarks>NotifyDragSlot::GetSlotTooltip (@0x142302860, notifydragslot.cpp:127) looks the name up in the one binding
    /// table every movie shares, so a registered <see cref="ItemInfoSlot"/> answers whichever movie asks (the npc talk
    /// rewards, quest rewards and the like); a dialog with its own slots overrides this and falls back here.</remarks>
    public virtual IDictionary<string, object> GetSlotTooltip(string name)
        => Host?.Model is { } m && m.ItemSlots.TryGetValue(name, out var slot) ? slot.Tooltip(m) : null;

    protected static string Thousands(long n) => n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
}
