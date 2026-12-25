using Godot;

namespace Ms2Godot.Movement;

/// <summary>
/// Click to move (the client's mouse controller, option interface/EnableMouseControl, default off; it also needs feature
/// 0xaf). Releasing the left button on a cube sets a target; the direction to it is taken once and walked straight, with
/// no path finding. The move ends when the distance starts growing within 75 of the target, after 15 of growth in a
/// row (not counted while jumping), in cube mode 1, or on any keyboard direction. A probe (every 100 ms from 75 up along the
/// facing, 50 long) that hits a cube makes the walk jump (the next tick), it does not end it.
/// With feature 0xe2 "MouseInteract" a release first tries the click picks (CMouseController::FUN_140ad3550,
/// <see cref="Ms2.Ui.MouseInteract"/>) in the client's order: talk cancel, taxi, ugc banner, weapon object, portal, interact
/// object, npc (<see cref="World.NpcTalk.FindClickTarget"/>). The first hit is kept and walked to. Each frame (UpdateHover) the
/// kept pick is checked against the action key's current action (the picks' vfunc_3). Once it matches, the walk stops and that
/// action runs (vfunc_4, ActivateCurrentAction): the talk, the taxi, the portal or the object, as the action key would. A
/// click during the npc talk ends it (SendNpcTalkMode0). The kept pick is cleared by the next click or once it runs
/// (FUN_140ad40b0), not when the walk ends.
/// The weapon object pick (CMouseInteractWeaponObject, <see cref="Ms2.Ui.MouseInteract.FindWeapon"/>) runs PullObjectWeaponAction
/// (0xd) once it is the action key's current action with the kept cube.
/// The ugc banner pick (CMouseInteractUgcBanner, model 0xc7f9dd65) walks to the banner and activates RegistUgcAction (0x10).
/// STILL-OPEN: holding (action 6) and the held npc's hint (s_mouse_interact_hold).
/// Every 100 ms the same picks under the mouse, within MouseInteractLimitDistance of the player, set the cursor movie's
/// interact cursor and the pick's hint beside it (UpdateHover, GetCursorKind, <see cref="Ui.MouseCursorLayer"/>).
/// </summary>
public partial class MouseMove : Node
{
    readonly RayQuery ray = new();
    // FUN_140ad2830's forward probe: CPhysXHelper::CastRay with m_groups 0x201 (mousecontroller.cpp:602-607)
    readonly RayQuery probeRay = RayQuery.CastRay(ProbeGroups);
    internal const uint ProbeGroups = 0x201;
    readonly Player player;
    readonly Camera3D camera;
    Vector3 dir;                  // world, flat, unit; zero when not moving
    Vector3 target;
    /// <summary>m_vDir (SetClickPoint @0x140ad4000): the target mirrored through the player where the move started, on the
    /// ground plane; the give-up distance is measured to it while the own buffs confuse (<see cref="Ms2.Ui.ConfusionMove"/>).</summary>
    Vector3 mirrored;
    Ms2.Ui.ClickWalkTracker walk;
    float probeT;
    // m_spCurrent: the kept pick and what its vfunc_3 compares
    Ms2.Ui.MousePick pick;
    World.FieldNpcs.Placed clickedNpc;    // CMouseInteractNpc m_nNpcId
    bool clickedNpcHold;                  // CMouseInteractNpc m_nAction: 6 (HoldAction) for an npc with hold nodes, else 0x14
    int pickPortalTarget;                 // CMouseInteractPortal m_nPortalId (the portal's target map, FUN_14169d280)
    string pickObject;                    // CMouseInteractObject m_strObjectId
    int pickObjectAction;                 // CMouseInteractObject m_nAction
    int pickWeaponKey = -1;               // CMouseInteractWeaponObject m_qwObjectId (the cube's cell key)
    readonly bool interact = Ms2Godot.GameOptions.FeatureEnabled(0xe2);
    /// <summary>The last pick a click kept and the last that ran (logged; the scripted live runs read them).</summary>
    public static Ms2.Ui.MousePick LastKept, LastRan;
    /// <summary>The last hover cursor kind set (logged; the scripted live runs read it).</summary>
    public static int LastHoverKind;
    /// <summary>The last hint the hover set (the scripted live runs read it).</summary>
    public static string LastHint;
    double hoverT;
    Ms2.Ui.GameTables hintTables;
    int? limitDistance;                   // Common::Constants MouseInteractLimitDistance (m_pickRange)

    public MouseMove(Player player, Camera3D camera)
    {
        this.player = player;
        this.camera = camera;
        ProcessPriority = -5;      // before the player reads its input (Player.ProcessPriority -1)
    }

    readonly Ms2.Ui.MouseReleaseGate gate = new();

    /// <summary>
    /// CMouseController::OnMouseMessage (@0x140ad1da0): the press and the release read the UI movie's sampled flag
    /// (<see cref="Ui.As3View.AnyMouseOverUi"/>), not what any view's event handler did, so this sees the event before the views
    /// (_Input runs before every _UnhandledInput): a press over a dialog's sample is ignored, with its release (m_nIgnoreRelease);
    /// a press taken in the field walks on its release even when it ends over a dialog (<see cref="Ms2.Ui.MouseReleaseGate"/>).
    /// Godot's own controls (the creative menu, text inputs, widgets) are no part of the client's UI movie, but they took the
    /// click before this node saw it while it ran in _UnhandledInput; here a control under the cursor counts as the UI too
    /// (<see cref="UiTakesMouse"/>). A release under the flag also walks while the move of an earlier click runs (m_nMode 2), but
    /// not for a click a Godot control took: the GUI took both its press and release before. A release out of the window does
    /// not walk (IsCursorInWindow).
    /// </summary>
    public override void _Input(InputEvent e)
    {
        NoteMotion(e);
        if (TouchInput.Active && TouchInput.OwnsMouse?.Invoke(e) == true) return;   // the test mouse as a finger on the touch controls, not a click
        if (!MoveInput.IsAppActive || Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld) return;
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mb) return;
        if (mb.Canceled && !mb.Pressed) { gate.Reset(); return; }       // a lost finger is no click
        var vp = GetViewport();
        var (over, control) = TakesMouse(vp, mb.Position);
        if (mb.Pressed) { gate.Press(over); return; }
        if (gate.Release(over, Moving && !control, InWindow(vp, mb.Position))) Release(mb);
    }

    /// <summary>What the press or release at <paramref name="at"/> reads: the UI movie's sampled flag or a Godot Control under the
    /// point (<c>over</c>, the gate's flag), and whether it was a Control (<c>control</c>: the GUI takes both halves of such a click,
    /// so a release over it never retargets a running move).</summary>
    public static (bool over, bool control) TakesMouse(Viewport vp, Vector2 at)
    {
        bool control = ControlTakesMouse(vp, at);
        return (control || Ui.As3View.AnyMouseOverUi(vp), control);
    }

    /// <summary>
    /// WM_MOUSELEAVE (0x2a3, OnMouseMessage mousecontroller.cpp:331-334): the cursor left the window, ResetToIdle (m_nMode 1) ends
    /// the move that runs (FUN_140ad2070). A press taken no longer walks on a release over a dialog (the flag set, mode 1
    /// returns), but a release on the ground in the window still walks (the flag clear: m_nIgnoreRelease and IsCursorInWindow
    /// only). The pick (m_spCurrent) and m_nIgnoreRelease are kept.
    /// </summary>
    public override void _Notification(int what)
    {
        if (what != NotificationWMMouseExit) return;
        if (Moving) GD.Print("mouse: the cursor left the window, the move stops");
        ResetToIdle();
    }

    /// <summary>CMouseController::ResetToIdle (@0x140ad22d0): the running move ends (FUN_140ad2070) and m_nMode is 1 (the
    /// release gate's taken press is dropped). The talk start runs it too (uitalkcinematic.cpp:1430-1431).</summary>
    public void ResetToIdle()
    {
        gate.Reset();
        Stop();
    }

    /// <summary>Stops any running click walk and drops any kept mouse interact pick when entering Photo Mode so no
    /// deferred interact or movement packet fires while Photo Mode is active.</summary>
    public void ClearForPhotoMode()
    {
        ResetToIdle();
        ClearPick();
    }

    /// <summary>The sampled flag of the UI movie (<see cref="Ui.As3View.AnyMouseOverUi"/>), or a Godot Control with a mouse filter
    /// other than Ignore under the cursor (the hovered control: what the GUI would give the click to).</summary>
    public static bool UiTakesMouse(Viewport vp) => Ui.As3View.AnyMouseOverUi(vp) || ControlTakesMouse(vp);

    static bool ControlTakesMouse(Viewport vp) => vp.GuiGetHoveredControl() is { MouseFilter: not Control.MouseFilterEnum.Ignore };

    /// <summary>The press/release version of <see cref="UiTakesMouse(Viewport)"/>: the sampled flag, or a Godot Control under the
    /// event's own position (<see cref="ControlTakesMouse(Viewport, Vector2)"/>).</summary>
    public static bool UiTakesMouse(Viewport vp, Vector2 at) => Ui.As3View.AnyMouseOverUi(vp) || ControlTakesMouse(vp, at);

    /// <summary>The position of the last mouse motion seen (NaN before one). The GUI handles a motion after the nodes' _Input, so the
    /// viewport's hover is that position's by the next event.</summary>
    static Vector2 lastMotion = new(float.NaN, float.NaN);

    /// <summary>Records a mouse motion's position (call with every input event; others are ignored).</summary>
    public static void NoteMotion(InputEvent e) { if (e is InputEventMouseMotion m) lastMotion = m.Position; }

    /// <summary>Nodes the last <see cref="ControlTakesMouse(Viewport, Vector2)"/> hit test visited (0: the hover answered).</summary>
    public static int LastWalkNodes;

    /// <summary>
    /// A Godot Control with a mouse filter other than Ignore holds the point. A press where the last mouse motion ended (the GUI
    /// updated the hover with that motion) asks the viewport's hover, which Godot keeps current for the GUI
    /// itself, also for a control that appears under a still cursor: no walk of the scene. Only a press elsewhere, a touch tap with no
    /// motion before it, hit-tests the controls at the point. A loaded field holds about 26,000 nodes and that walk took 5 to 25 ms.
    /// </summary>
    public static bool ControlTakesMouse(Viewport vp, Vector2 at) => ControlAt(vp, at) != null;

    /// <summary>That control, or null.</summary>
    public static Control ControlAt(Viewport vp, Vector2 at)
    {
        LastWalkNodes = 0;
        if ((lastMotion - at).LengthSquared() < 0.25f) return vp.GuiGetHoveredControl() is { MouseFilter: not Control.MouseFilterEnum.Ignore } hovered ? hovered : null;
        for (int i = vp.GetChildCount() - 1; i >= 0; i--)
            if (HitControl(vp.GetChild(i), at) is { } hit) return hit;
        return null;
    }

    /// <summary>The tap's hit test: a visible Control with a mouse filter other than Ignore holds the point. A hidden or clipping
    /// control hides its children as the GUI does. Windows and sub-viewports (an avatar preview's SubViewport) are other viewports,
    /// with their own coordinates, and are not searched. A view of the UI movie is not searched either: the sampled flag
    /// (<see cref="Ui.As3View.AnyMouseOverUi"/>) covers it, and the Controls it builds (text fields, masks) are MouseFilter Ignore.</summary>
    static Control HitControl(Node n, Vector2 at)
    {
        if (n is Viewport or Ui.As3View) return null;
        LastWalkNodes++;
        if (n is CanvasItem { Visible: false }) return null;
        if (n is CanvasLayer { Visible: false }) return null;
        if (n is Control c)
        {
            var local = c.GetGlobalTransformWithCanvas().AffineInverse() * at;
            bool inside = new Rect2(Vector2.Zero, c.Size).HasPoint(local);
            if (inside && c.MouseFilter != Control.MouseFilterEnum.Ignore) return c;
            if (c.ClipContents && !inside) return null;
        }
        for (int i = n.GetChildCount() - 1; i >= 0; i--)
            if (HitControl(n.GetChild(i), at) is { } hit) return hit;
        return null;
    }

    /// <summary>A finger on it opens its list. The engine closes an open list on any press beside it, and the mouse that stands for the
    /// finger comes after the touch: that press must not be sent. With a list open already it is, for that is what closes it.</summary>
    public static bool FingerOpensList(Viewport vp, Control c)
    {
        if (c is not (OptionButton or MenuButton)) return false;
        foreach (var w in vp.GetEmbeddedSubwindows()) if (w is Popup { Visible: true }) return false;
        return true;
    }

    /// <summary>CMouseController::IsCursorInWindow (@0x140ad3dd0, mousecontroller.cpp:929-943): 0 to the width and height, both ends in.</summary>
    static bool InWindow(Viewport vp, Vector2 p)
    {
        var r = vp.GetVisibleRect();
        return p.X >= r.Position.X && p.Y >= r.Position.Y && p.X <= r.End.X && p.Y <= r.End.Y;
    }

    void Release(InputEventMouseButton mb)
    {
        if (Ms2.Ui.InputBlock.SceneHeld) return;       // no field to click under a move's loading screen
        // FUN_140ad23f0 (mousecontroller.cpp:492-493): in cube mode 1 the release returns before any pick, with no mark
        if (!Ms2.Ui.MouseClickEffect.TakesRelease(player.Craft.CubeMode1)) return;
        // A state flag on the own pc (a cutscene's key layer, a dialog's) does not stop the click: FUN_140ad23f0
        // (mousecontroller.cpp:486-534) asks for none, it sets the click point and m_vMove. The pc states skip the move while
        // PCBase::vfunc_63 is 0 (StateWalk::vfunc_3, statewalk.cpp:169; StateWalk::vfunc_8, :218), so the point is walked to once
        // the flag is gone (see _Process).
        bool held = !player.CanAct;
        var from = camera.ProjectRayOrigin(mb.Position);
        var normal = camera.ProjectRayNormal(mb.Position);
        // The picks (npc talk, portal, object) are dropped while held. FUN_140ad3550 (:805-829) asks no flag either and its
        // pick runs from UpdateHover (:690-718) at once the action is current. The pick asks only the flag term (the key's sub
        // scene and death terms, InputBlock.InteractKeyRuns, are UISceneGamePlay's, not the mouse controller's), so in the
        // beauty shop or the hidden UI a click can still run the current action, as in the client.
        // STILL-OPEN: whether the client's mouse controller picks at all in the cut scene sub scene is not traced.
        // The click is then a ground click; the kept pick is cleared as FUN_140ad3550's start does.
        if (held) ClearPick();
        if (!held && interact && TryPicks(from, normal, out var picked))
        {
            LastKept = pick;
            var at = World.FieldPortals.ToMs2(picked);
            GD.Print($"mouse: pick {pick} kept, walk to {at}");
            Mark(at);
            Go(picked);
            return;
        }
        var to = from + normal * 20000f;
        // FUN_140ad23f0 (mousecontroller.cpp:496-511): no point under the click is ResetToIdle, which ends a running move
        if (ClickPoint(player.GetWorld3D().DirectSpaceState, ray, from, to, player.GetRid()) is not { } hit) { Stop(); return; }
        if (player.Cubes.CubeAt(hit.Position - hit.Normal) == null) { Stop(); return; }     // only cube blocks are picked
        Mark(World.FieldPortals.ToMs2(hit.Position));
        Go(hit.Position);
    }

    /// <summary>The field's effect service (CEffectService) the click mark is inserted through.</summary>
    public Ms2.Formats.World.IRegionSkillEffects Effects { get; set; }

    /// <summary>The number of click marks inserted (the scripted live runs read it).</summary>
    public static int Marks;

    /// <summary>
    /// FUN_140ad23f0 (mousecontroller.cpp:513-515): SetClickPoint, then SpawnClickEffect (@0x140ad2300) at the point, before the
    /// move; once per release that gave a point, even one within reach (Go then does not walk). See <see cref="Ms2.Ui.MouseClickEffect"/>.
    /// </summary>
    void Mark(Ms2.Formats.Model.Vec3 at)
    {
        Ms2.Ui.MouseClickEffect.Spawn(Effects, at);
        Marks++;
    }

    /// <summary>
    /// The click's walk point: FUN_140ad3740 (mousecontroller.cpp:833-870) takes the first pick record, front to back, whose
    /// entity has a block model (0xd8dea70d, 0x74b363a7; 0xb30dd8f0 on the special pick maps), so a click on an npc or a PC
    /// passes their model and picks what is behind it. Here the ray's first hit that is not another controller's body (an
    /// npc's capsule, a remote PC's body): such a body is left out and the ray cast again, up to 16 times.
    /// </summary>
    internal static RayQuery.Hit? ClickPoint(PhysicsDirectSpaceState3D space, RayQuery ray, Vector3 from, Vector3 to, Rid self)
    {
        var q = ray.Set(from, to, self);
        for (int i = 0; i < 16; i++)
        {
            if (!RayQuery.Cast(space, q, out var hit, out var rid)) return null;
            if (!NxController.IsController(GodotObject.InstanceFromId(hit.ColliderId))) return hit;
            ray.Ex.Add(rid);
            q.Exclude = ray.Ex;
        }
        return null;
    }

    /// <summary>FUN_140ad2830's probe (mousecontroller.cpp:581-632): a ray 75 up from the player along the move, 50 long, groups
    /// 0x201 (0 and 9: an npc's capsule, group 4, and other PCs, group 2, are not in it); its hit.</summary>
    internal static RayQuery.Hit? ProbeAhead(PhysicsDirectSpaceState3D space, RayQuery probe, Vector3 pos, Vector3 dir, Rid self)
    {
        var from = pos + new Vector3(0, MoveConfig.MouseProbeUp, 0);
        return probe.Nearest(space, from, from + dir * MoveConfig.MouseProbeLen, self, ProbeGroups);
    }

    /// <summary>Starts a move to a point (Godot space).</summary>
    public void Go(Vector3 point)
    {
        target = point;
        var at = player.GlobalPosition;
        var m = Ms2.Ui.ConfusionMove.MirroredClickPoint(new(at.X, at.Z), new(point.X, point.Z));
        mirrored = new Vector3(m.X, at.Y, m.Y);
        var d = point - player.GlobalPosition;
        d.Y = 0;
        // FUN_140ad23f0: SetClickPoint, m_fLastDist = 0, m_vMove toward the point; a click on the player's own spot gives no
        // direction, so the old walk ends (the click is inside the 75 arrive ring)
        if (d.LengthSquared() < 1f) { Stop(); return; }
        dir = d.Normalized();
        walk.Reset();
        probeT = 0;
    }

    public bool Moving => dir != Vector3.Zero;

    public override void _Process(double delta)
    {
        if (Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld) { player.MouseInput = Vector2.Zero; return; }
        if (interact) UpdateHoverCursor(delta);
        if (interact && pick != Ms2.Ui.MousePick.None)
        {
            var kept = pick;
            if (RunPickIfCurrent()) { LastRan = kept; GD.Print($"mouse: pick {kept} runs"); return; }
        }
        if (!Moving) { player.MouseInput = Vector2.Zero; return; }
        if (player.DeathHoldsMove) { Stop(); return; }   // StateDead::vfunc_4: CPushControl::Reset (statedead.cpp:152)
        // FUN_140ad3040 (mousecontroller.cpp:726-729): cube mode 1 ends the walk before anything else, a held pc's too
        if (player.Craft.CubeMode1) { Stop(); return; }
        if (!player.CanAct || Ms2.Ui.InputBlock.ClickedMoveBlocked)
        {
            // A state flag on the own pc (a cutscene's key layer, a dialog's): the pc states skip the move vector while
            // PCBase::vfunc_63 is 0 (statewalk.cpp:169, :218); the rest of the move gate (a stun, the camera's hold, ...) gives
            // FUN_141683900 no direction (unit_141682f80.cpp:428-430). FUN_140ad3040 (mousecontroller.cpp:700-757) keeps m_vMove,
            // so the click walk resumes when the hold is gone. The distance bookkeeping and the ledge probe below do not run:
            // the pc stands still and its walk asks no jump.
            player.MouseInput = Vector2.Zero;
            return;
        }
        if (MoveInput.Read().Move != Vector2.Zero) { Stop(); return; }
        // FUN_140ad3040 (mousecontroller.cpp:734): while confused the player walks away from the click point (GetMoveDirection
        // turns the click move around), so the distance is measured to the mirrored point
        bool confused = Ms2.Ui.ConfusionMove.Own();
        var d = (confused ? mirrored : target) - player.GlobalPosition;
        d.Y = 0;
        float dist = d.Length();
        // FUN_140ad3040 (mousecontroller.cpp:724-757), Ms2.Ui.ClickWalkTracker: cube mode 1, arriving and the growing distance end the walk
        if (walk.Step(dist, player.Craft.CubeMode1, player.State == Player.MoveState.Jump)) { Stop(); return; }
        probeT += (float)delta;
        if (probeT >= MoveConfig.MouseProbeEvery && player.State is Player.MoveState.Walk or Player.MoveState.Idle && !player.JumpLimit.Applies())
        {
            probeT = 0;
            // the probe runs along the pc's forward direction (GetForwardDirection, mousecontroller.cpp:604), the way it walks:
            // away from the click point while confused
            if (ProbeAhead(player.GetWorld3D().DirectSpaceState, probeRay, player.GlobalPosition, confused ? -dir : dir, player.GetRid()) is { } hit &&
                player.Cubes.CubeAt(hit.Position - hit.Normal) != null)
            {
                // FUN_140ad2830: a cube ahead calls the state's vfunc_34 (StateWalk m_n28 = 1, statewalk.cpp:425), and the next walk
                // tick jumps with it (statewalk.cpp:267-271): the click walk climbs a one cube ledge instead of stopping at it
                player.MouseJumpRequest = true;
            }
        }
        // the world direction as camera relative input
        var fwd = new Vector3(-Mathf.Sin(player.CameraYaw), 0, -Mathf.Cos(player.CameraYaw));
        var right = new Vector3(-fwd.Z, 0, fwd.X);
        player.MouseInput = new Vector2(dir.Dot(right), dir.Dot(fwd));
    }

    /// <summary>
    /// FUN_140ad3550 (unit_140ad1860_mousecontroller.cpp:806-830): the kept pick is cleared (FUN_140ad40b0). Each pick's vfunc_2
    /// is then tried in order and the first hit is kept; <paramref name="point"/> is its pick point (vPick, Godot space).
    /// </summary>
    bool TryPicks(Vector3 from, Vector3 normal, out Vector3 point)
    {
        ClearPick();
        point = default;
        var o = World.FieldPortals.ToMs2(from);
        var d = World.FieldPortals.ToMs2(normal);
        var ls = Net.LiveSession.Instance;
        foreach (var p in Ms2.Ui.MouseInteract.Order)
        {
            if (!Hit(p, from, normal, o, d, ls, out point, out var target)) continue;
            pick = p;
            if (ReferenceEquals(target, WeaponTarget)) pickWeaponKey = hitWeaponKey;    // CMouseInteractWeaponObject::vfunc_2 (m_qwObjectId)
            switch (target)
            {
                case Ms2.Ui.LivePortal portal: pickPortalTarget = portal.TargetMap; break;
                case Ms2.Ui.LiveInteractObject obj:
                    pickObject = obj.Name;
                    pickObjectAction = Ms2.Ui.MouseInteract.ObjectActionKey(obj.Kind);
                    break;
                case World.FieldNpcs.Placed npc:
                    // CMouseInteractNpc::vfunc_2 (mouseinteract.cpp:270-274): m_nAction 6 for an npc with hold nodes
                    clickedNpc = npc;
                    clickedNpcHold = ls != null && ls.NpcHoldable(npc.ObjectId);
                    break;
            }
            return true;
        }
        return false;
    }

    /// <summary>Whether a click at this point picks something (<see cref="TryPicks"/>), with nothing kept.</summary>
    public bool PicksAt(Vector2 at)
    {
        if (!interact || !player.CanAct) return false;
        var from = camera.ProjectRayOrigin(at);
        var normal = camera.ProjectRayNormal(at);
        var o = World.FieldPortals.ToMs2(from);
        var d = World.FieldPortals.ToMs2(normal);
        var ls = Net.LiveSession.Instance;
        foreach (var p in Ms2.Ui.MouseInteract.Order) if (Hit(p, from, normal, o, d, ls, out _, out _)) return true;
        return false;
    }

    /// <summary>
    /// One pick's hit (its vfunc_2, which vfunc_1 calls before it makes the hint): <paramref name="point"/> is the pick point
    /// (Godot space) and <paramref name="target"/> the portal, interact object or npc hit (null for the others).
    /// </summary>
    bool Hit(Ms2.Ui.MousePick p, Vector3 from, Vector3 normal, Ms2.Formats.Model.Vec3 o, Ms2.Formats.Model.Vec3 d,
        Net.LiveSession ls, out Vector3 point, out object target)
    {
        point = default;
        target = null;
        switch (p)
        {
            case Ms2.Ui.MousePick.TalkCancel:
                // CMouseInteractTalkCancel::vfunc_2 (mouseinteract.cpp:607-620): the player's own point
                if (World.NpcTalk.Current is not { CinematicLoaded: true }) return false;
                point = player.GlobalPosition;
                return true;
            case Ms2.Ui.MousePick.Taxi:
                return ls != null && Pick(ls.TaxiAction.Stations, Ms2.Ui.MouseInteract.TaxiPickSize, o, d, ref point);
            case Ms2.Ui.MousePick.UgcBanner:
                return ls != null && Pick(ls.UgcBanners, Ms2.Ui.MouseInteract.UgcBannerPickSize, o, d, ref point);
            case Ms2.Ui.MousePick.Portal:
                if (Ms2.Ui.MouseInteract.FindPortal(ls?.Portals?.All, o, d) is not { } portal) return false;
                point = FieldBuilder.ToGodotPoint(portal.Position);     // CPortal::GetPosition
                target = portal;
                return true;
            case Ms2.Ui.MousePick.Object:
                if (ls?.InteractObjects is not { } objects
                    || Ms2.Ui.MouseInteract.FindObject(objects.All, objects.CanUse, o, d) is not { } obj) return false;
                point = FieldBuilder.ToGodotPoint(obj.Position);        // CInteractObject::GetPos
                target = obj;
                return true;
            case Ms2.Ui.MousePick.Npc:
                if (World.NpcTalk.Current?.FindClickTarget(from, normal) is not { } npc) return false;
                point = npc.Position;
                target = npc;
                return true;
            case Ms2.Ui.MousePick.WeaponObject:
                // CMouseInteractWeaponObject::vfunc_2 (mouseinteract.cpp:652-661): the cube's world position is the pick point
                {
                    int key = Ms2.Ui.MouseInteract.FindWeapon(player.Cubes?.Cells, o, d, out var at);
                    if (key < 0) return false;
                    point = FieldBuilder.ToGodotPoint(at);
                    hitWeaponKey = key;
                    target = WeaponTarget;
                    return true;
                }
            default:
                return false;
        }
    }

    // the weapon pick's hit target (no allocation per hover); the cube's cell key is hitWeaponKey
    static readonly object WeaponTarget = new();
    int hitWeaponKey = -1;

    /// <summary>
    /// GetCursorKind @0x140ad2ac0 (unit_140ad1860_mousecontroller.cpp:636-664): the picks in order under the mouse; a hit whose
    /// point is farther from the player than MouseInteractLimitDistance is passed over for the next pick. Returns the first
    /// near one's cursor kind (vfunc_6) and its hint (vfunc_1's strCursor), or 0.
    /// </summary>
    int CursorKind(Vector2 mouse, out string hint)
    {
        hint = "";
        var from = camera.ProjectRayOrigin(mouse);
        var normal = camera.ProjectRayNormal(mouse);
        var o = World.FieldPortals.ToMs2(from);
        var d = World.FieldPortals.ToMs2(normal);
        var ls = Net.LiveSession.Instance;
        var me = World.FieldPortals.ToMs2(player.GlobalPosition);
        double limit = limitDistance ??= World.FieldContents.Constants(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir))
            .Int(Ms2.Ui.MouseInteract.LimitDistanceKey, Ms2.Ui.MouseInteract.DefaultLimitDistance);
        foreach (var p in Ms2.Ui.MouseInteract.Order)
        {
            if (!Hit(p, from, normal, o, d, ls, out var point, out var target)) continue;
            if (!Ms2.Ui.MouseInteract.InHoverRange(me, World.FieldPortals.ToMs2(point), limit)) continue;
            hint = Hint(p, target);
            return Ms2.Ui.MouseInteract.CursorKind(p);
        }
        return 0;
    }

    string Hint(Ms2.Ui.MousePick p, object target)
    {
        var t = hintTables ??= Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage);
        return target switch
        {
            Ms2.Ui.LivePortal portal => Ms2.Ui.MouseInteract.PortalHint(t, portal.Type, portal.TargetMap),
            Ms2.Ui.LiveInteractObject obj => Ms2.Ui.MouseInteract.ObjectHint(t, obj.RowId),
            World.FieldNpcs.Placed npc => npc.Row == null ? ""
                : Ms2.Ui.MouseInteract.NpcHint(t, npc.Row.Id, Net.LiveSession.Instance is { } hl && hl.NpcHoldable(npc.ObjectId),
                    npc.MaidUid != 0 ? Net.LiveSession.Instance?.Maids.Find(npc.MaidUid) : null),
            _ => Ms2.Ui.MouseInteract.FixedHint(t, p),
        };
    }

    /// <summary>
    /// UpdateHover's cursor part (unit_140ad1860_mousecontroller.cpp:672-699), every 100 ms (m_tmPick.Check(100)): while the
    /// mouse is in the window, over no UI (GFxManager::FUN_1422aeed0(2)) and the player is in the field, the kind under it
    /// (<see cref="CursorKind"/>); then, only while the cursor shows the hand or interact, it becomes interact over a pick and
    /// the hand otherwise, and a hint that is not empty goes beside it.
    /// </summary>
    void UpdateHoverCursor(double delta)
    {
        hoverT += delta;
        if (hoverT < 0.1) return;
        hoverT = 0;
        var vp = GetViewport();
        var mouse = vp.GetMousePosition();
        if (!vp.GetVisibleRect().HasPoint(mouse)) { Ui.MouseCursorLayer.MouseLeft(); return; }
        string hint = "";
        int kind = 0;
        if (!UiTakesMouse(vp) && IsInstanceValid(player)) kind = CursorKind(mouse, out hint);
        ApplyCursor(kind, hint);
    }

    static void ApplyCursor(int kind, string hint)
    {
        if (Ui.MouseCursorLayer.Cursor is not { } cursor) return;
        cursor.HoverKind = kind;
        if (kind == 0 && Ms2.Ui.CursorDelegate.HoveredLink.Field != null) return;
        int current = cursor.GetCursorType();
        if (Ms2.Ui.MouseCursorController.HoverType(current, kind) is not { } wanted) return;
        if (current != wanted) cursor.ChangeType(wanted);
        if (!string.IsNullOrEmpty(hint)) { cursor.SetText(hint); LastHint = hint; }
        if (kind != LastHoverKind) { LastHoverKind = kind; GD.Print($"mouse: hover kind {kind} hint \"{hint}\""); }
    }

    /// <summary>With mouse control off GetCursorKind gives 0 (m_nMode 0), so the next hover sets the hand back.</summary>
    public override void _ExitTree() => ApplyCursor(0, "");

    static bool Pick(System.Collections.Generic.IReadOnlyList<Ms2.Formats.Model.Vec3> at, float size, Ms2.Formats.Model.Vec3 o,
        Ms2.Formats.Model.Vec3 d, ref Vector3 point)
    {
        int i = Ms2.Ui.MouseInteract.FindModel(at, size, o, d);
        if (i < 0) return false;
        point = FieldBuilder.ToGodotPoint(at[i]);      // the entity's position (0xfd95ca52)
        return true;
    }

    /// <summary>
    /// UpdateHover's run (unit_140ad1860_mousecontroller.cpp:705-715): once the kept pick's vfunc_3 holds, the move stops, its
    /// vfunc_4 runs (the current action, ActivateCurrentAction) and the pick is cleared. True when it ran.
    /// </summary>
    bool RunPickIfCurrent()
    {
        var fc = World.FieldContents.Current;
        var ls = Net.LiveSession.Instance;
        switch (pick)
        {
            case Ms2.Ui.MousePick.TalkCancel:
                // vfunc_3 is always true; vfunc_4 SendNpcTalkMode0 (mouseinteract.cpp:623-632)
                Stop(); ClearPick();
                World.NpcTalk.Current?.SendEnd();
                return true;
            case Ms2.Ui.MousePick.Taxi:
                // CMouseInteractDynamicModel::vfunc_3 (:518-526): the current action is the taxi's (8)
                if (fc == null || ls == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.Interact || !ls.TaxiPolled) return false;
                break;
            case Ms2.Ui.MousePick.UgcBanner:
                // CMouseInteractUgcBanner (mouseinteract.cpp:567-573): the current action is RegistUgcAction (0x10)
                if (fc == null || ls == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.RegistUgc) return false;
                break;
            case Ms2.Ui.MousePick.Portal:
                // CMouseInteractPortal::vfunc_3 (:375-386): the current action is PortalAction (0x13) on a portal with the
                // kept target (PortalAction::FUN_140956110)
                if (fc == null || ls == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.Portal
                    || ls.PortalAction.Current is not { } current || current.TargetMap != pickPortalTarget) return false;
                break;
            case Ms2.Ui.MousePick.WeaponObject:
                // CMouseInteractWeaponObject::vfunc_3 (:664-673): the current action is PullObjectWeaponAction (0xd) and its picked
                // cube is the kept one
                if (fc == null || ls == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.PullWeapon || ls.PullKey != pickWeaponKey) return false;
                break;
            case Ms2.Ui.MousePick.Object:
                if (fc == null || ls?.InteractObjects is not { } objects || !ObjectIsCurrent(fc, ls, objects)) return false;
                break;
            case Ms2.Ui.MousePick.Npc:
                if (clickedNpc == null || !IsInstanceValid(clickedNpc.Root)) { ClearPick(); return false; }
                if (clickedNpcHold)
                {
                    // CMouseInteractNpc::vfunc_3 (:290-296): the current action is HoldAction with the kept npc id
                    if (fc == null || ls == null || fc.CurrentAction != Ms2.Ui.ActionKeyTarget.Hold
                        || ls.Hold.NpcId != clickedNpc.Row?.Id) return false;
                    break;
                }
                if (World.NpcTalk.Current is not { } talk || !talk.TalkIfCurrent(clickedNpc)) return false;
                Stop(); ClearPick();
                return true;
            default:
                return false;                   // the ugc banner's action (0x10) is not ported
        }
        Stop(); ClearPick();
        fc.ActivateCurrentAction();
        return true;
    }

    /// <summary>CMouseInteractObject::vfunc_3 (mouseinteract.cpp:455-468): the current action is the kept one (gathering 4,
    /// interact 0x12 or billboard 0x18), the pc's state allows it (MyPC::FUN_141527160(0x19)) and the action's object is the
    /// kept one.</summary>
    bool ObjectIsCurrent(World.FieldContents fc, Net.LiveSession ls, Ms2.Ui.LiveInteractObjects objects)
    {
        bool current = pickObjectAction switch
        {
            4 => fc.CurrentAction == Ms2.Ui.ActionKeyTarget.Interact && objects.IsGatheringCurrent,
            0x18 => fc.CurrentAction == Ms2.Ui.ActionKeyTarget.BillBoard,
            _ => fc.CurrentAction == Ms2.Ui.ActionKeyTarget.Interact && !objects.IsGatheringCurrent && !ls.TaxiPolled
                 && !ls.InteractNpcPolled,
        };
        return current && Ms2.Ui.MouseInteract.ObjectStateAllows(ls.OwnCurStateIdNow) && objects.Current?.Name == pickObject;
    }

    /// <summary>FUN_140ad40b0: no kept pick.</summary>
    void ClearPick()
    {
        pick = Ms2.Ui.MousePick.None;
        clickedNpc = null;
        clickedNpcHold = false;
        pickPortalTarget = 0;
        pickObject = null;
        pickObjectAction = 0;
        pickWeaponKey = -1;
    }

    void Stop()
    {
        dir = Vector3.Zero;
        player.MouseInput = Vector2.Zero;
    }
}
