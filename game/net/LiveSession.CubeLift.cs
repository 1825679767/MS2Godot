using Godot;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>The wheel in cube mode lifts or lowers the craft (<see cref="CubeCraftState.LiftStep"/>); E, R and C remove, turn
/// and configure the cube at the craft's cell (<see cref="CubeKey"/>, from the HUD's key pass).</summary>
public partial class LiveSession
{
    World.CubeGuideMark cubeGuideMark;

    /// <summary>The own craft's guide cube on the field (<see cref="World.CubeGuideMark"/>), made with the field's first
    /// cube mode and moved only when the craft's guide changed.</summary>
    void TickCubeGuideMark()
    {
        if (cubeGuideMark != null && !IsInstanceValid(cubeGuideMark)) cubeGuideMark = null;   // the field went with its children
        if (cubeGuideMark == null)
        {
            if (!CubeCraft.InCubeMode || triggerField == null || !IsInstanceValid(triggerField) || fieldBuilder == null) return;
            var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
            cubeGuideMark = World.CubeGuideMark.Create(triggerField, fieldBuilder, packs, key => GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource(key));
        }
        cubeGuideMark.Follow(CubeCraft.InCubeMode ? CubeCraft.Current : null);
    }

    World.ConstructionGuideActors constructionGuides;
    System.Action<CubeCraftState, int> showConstructionGuide;

    /// <summary>Every construction guide's model on the field, the own one and other players' (<see cref="World.ConstructionGuideActors"/>):
    /// each frame the guides out are shown and the ones gone dropped. The own guide's item copy is the HUD's
    /// (HudScene.BirdHead); the others' are brought up to date here (<see cref="RemoteLayer.EachConstructionGuide"/>).</summary>
    /// <summary>The guide model makers both guides share (the construction guide's FUN_1410a2a60 and the carried model's
    /// FUN_1410a9630 choose alike): the objCode's object data, the item's fitting doll, a preset item's field model.</summary>
    internal Look.CarriedModel.GuideModels GuideModels => guideModels ??= new Look.CarriedModel.GuideModels
    {
        ObjectData = code => GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ObjectDataOf(code),
        FittingDoll = item => FittingDollLayer.BuildGuideDoll(fieldBuilder, item),
        Preset = item => triggerField != null && IsInstanceValid(triggerField) ? triggerField.PlacedCubes?.PresetGuideModel(item) : null,
    };
    Look.CarriedModel.GuideModels guideModels;

    void TickConstructionGuides(double delta)
    {
        if (constructionGuides == null)
        {
            if (CubeCraft.Guide == null && remote == null) return;
            constructionGuides = new World.ConstructionGuideActors
            {
                Contents = () => GetTree().GetFirstNodeInGroup(World.FieldContents.Group) as World.FieldContents,
                Builder = () => fieldBuilder,
                Packs = () => Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir),
                ItemData = ItemDataOf,
                PresetModel = GuideModels.Preset,
                ObjectData = GuideModels.ObjectData,
                FittingDollModel = GuideModels.FittingDoll,
                Cubes = FieldCubeCells,
                CenterMarkPath = () => GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage)
                    .CommonResource(CubeCraftState.ConstructionGuide.CenterMarkKey),
                LiftEffectAt = (at, yaw) => PlayFieldEffect(ConstructionGuideLiftEffect(), at, yaw, Ms2.Audio.SoundMusicEffectState.CasterBackground),
                LiftEffectOn = id => remote?.PlayEffectOnObject(ConstructionGuideLiftEffect(), id, Ms2.Audio.SoundMusicEffectState.CasterBackground),
            };
            showConstructionGuide = constructionGuides.Show;
        }
        if (CubeCraft.Guide == null && constructionGuides.Count == 0 && remote == null) return;
        constructionGuides.Begin();
        if (CubeCraft.Guide != null) constructionGuides.Show(CubeCraft, SelfObjectId);
        remote?.EachConstructionGuide(showConstructionGuide, (float)delta);
        constructionGuides.End();
    }

    /// <summary>The own construction guide's root point while its model is in the tree, else null (the guide that
    /// CConstructionGuideObject::vfunc_10 puts in BGTransparencyMgr's test set while m_bLocal, cubecraft_1.cpp:787-790).</summary>
    internal Godot.Vector3? OwnConstructionGuideAt()
    {
        if (constructionGuides == null || CubeCraft.Guide is not { } g || constructionGuides.RootOf(g) is not { } root
            || !root.IsInsideTree() || !root.IsVisibleInTree()) return null;
        return root.GlobalPosition;
    }

    /// <summary>Another player's construction guide as shown here (the live check, <see cref="World.ConstructionGuideActors.Other"/>).</summary>
    internal bool OtherConstructionGuide(out System.Numerics.Vector3 at, out int itemId, out bool itemModel, out string sequence)
    {
        if (constructionGuides != null) return constructionGuides.Other(SelfObjectId, out at, out itemId, out itemModel, out sequence);
        at = default; itemId = 0; itemModel = false; sequence = null;
        return false;
    }

    string ConstructionGuideLiftEffect()
    {
        var packs = Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir);
        return GameTables.Shared(packs, GameOptions.StringLanguage).CommonResource(CubeCraftState.ConstructionGuide.LiftEffectKey);
    }

    /// <summary>The own construction guide's move input (StateFloat::vfunc_8, statefloat.cpp:89-97: vfunc_22 of the guide's own
    /// Unk_PCMove::FUN_141683900, unit_141682f80.cpp:426-436): the move keys while a guide is out, a released diagonal held for
    /// 50 ms (<see cref="Ms2.Ui.CubeCraftState.GuideKeys"/>), as m_pos98 (x +1 left, y +1 forward) and as the camera-turned world
    /// direction (CalcMoveDirectionNoYaw). The guide's own move gate (FUN_141683ef0, :495-519) shuts it while the own pc is dead
    /// or the keys are held back (MoveInput.Blocked); the own pc's gate is shut in cube mode 1 instead (<see cref="Player"/>
    /// Step), so the keys move the guide only.</summary>
    (System.Numerics.Vector3 Input, System.Numerics.Vector3 World) OwnGuideMove(float seconds)
    {
        if (CubeCraft.Guide == null || player == null || !IsInstanceValid(player)) return default;
        bool open = !Me.Dead && Movement.MoveInput.GuideReads;
        var keys = open ? Movement.MoveInput.ReadGuide().Move : Vector2.Zero;
        var held = CubeCraft.GuideKeys(new(keys.X, keys.Y), open, seconds, Settings.CrispDiagonalRelease);
        var k = new Vector2(held.X, held.Y);
        if (k == Vector2.Zero) return default;
        return (new System.Numerics.Vector3(-k.X, k.Y, 0f), player.SteerDirection(k));
    }

    /// <summary>CConstructionGuideObject::vfunc_53 (@0x1410a3e70, cubecraft_1.cpp:904-906): each tick a local guide turns its
    /// owner toward it (PCBase::LookAtPoint with no snap).</summary>
    void FaceOwnGuide()
    {
        if (CubeCraft.Guide is not { } g || CubeCraft.Owner is not { IsLocal: true } || player == null || !IsInstanceValid(player)) return;
        player.LookAtPointMs2(g.Position, false);
    }

    readonly Ms2.Ui.GuideCameraFocus guideCameraFocus = new();
    Field.OtherCameraTarget guideCameraTarget;

    /// <summary>The camera on the own construction guide (<see cref="Ms2.Ui.GuideCameraFocus"/>): CGuideObject::vfunc_127 when
    /// the guide is made turns CameraMgr's target to it, vfunc_128 when it goes turns it back to the own pc while the guide is
    /// still the target, SetTarget's snap only outside the follow mode. The guide's place and rotation z are read each frame;
    /// SetTarget's FUN_1416781a0 does nothing on a guide (its records take the camera mode type from CameraMgr,
    /// cubecraft_1.cpp:439).</summary>
    void FocusOwnGuideCamera()
    {
        var f = triggerField;
        if (f == null || !IsInstanceValid(f)) return;
        var guide = CubeCraft.Owner is { IsLocal: true } ? CubeCraft.Guide : null;
        bool onGuide = guideCameraTarget != null && ReferenceEquals(f.CameraTargetOther, guideCameraTarget);
        var left = guideCameraFocus.Focused as CubeCraftState.ConstructionGuide;
        switch (guideCameraFocus.Tick(guide, onGuide, f.CameraModeType, out bool snap))
        {
            case Ms2.Ui.GuideCameraFocus.Step.Focus:
                var g = guide;
                guideCameraTarget = new Field.OtherCameraTarget(
                    () => new Vector3(g.Position.X, g.Position.Z, -g.Position.Y),
                    () => g.Direction.Z,
                    z => g.Direction = g.Direction with { Z = z },
                    _ => { }) { Model = () => constructionGuides?.RootOf(g) };
                f.GuideCameraZoom(guideCameraFocus, Ms2.Ui.GuideCameraFocus.Step.Focus);
                f.SetCameraTarget(guideCameraTarget, snap);
                if (LiveCheck) GD.Print($"live: camera on construction guide {g.Id} (snap {snap}, farthest zoom {f.CameraFarthest})");
                break;
            case Ms2.Ui.GuideCameraFocus.Step.Return:
                guideCameraTarget = null;
                f.GuideCameraZoom(guideCameraFocus, Ms2.Ui.GuideCameraFocus.Step.Return);
                f.SetCameraTarget(null, snap);
                float fly = left != null && OwnMs2Position() is { } pc
                    ? f.GuideCameraFlyBack(guideCameraFocus, Ms2.Ui.GuideCameraFocus.Step.Return, pc, left.Position) : 0f;
                if (LiveCheck) GD.Print($"live: camera back on the own pc (snap {snap}, farthest zoom {f.CameraFarthest}, fly-by {fly:F2} s)");
                break;
        }
    }

    /// <summary>WorldService's world box (field axes) for the own construction guide's move; null with no own pc.</summary>
    (System.Numerics.Vector3 Min, System.Numerics.Vector3 Max)? OwnGuideBox()
    {
        if (player == null || !IsInstanceValid(player)) return null;
        var (min, max) = (player.BoundsMin, player.BoundsMax);
        return (new(min.X, min.Y, min.Z), new(max.X, max.Y, max.Z));
    }

    readonly Ms2.Net.Packets.GuideObjectSyncOut constructionGuideSyncOut = new() { Kind = (short)Ms2.Net.Packets.GuideObjectMessage.TypeConstruction };

    /// <summary>CGuideObject::vfunc_126 (@0x1410a1340, cubecraft_1.cpp:419-447) for the own construction guide, from the scene
    /// tick after the own pc's records (scenestategame.cpp:1370-1375): its controller's record goes out as GuideObjectSync
    /// (SendOp 0x35, kind 0: StatePcGuideObjectController::vfunc_0, state.cpp:510-526) by <see cref="GuideSyncRecorder"/>.
    /// No allocation but the send's.</summary>
    void SendOwnGuideSync(double delta)
    {
        if (CubeCraft.Guide is not { } g || CubeCraft.Owner is not { IsLocal: true } || player == null || !IsInstanceValid(player)) return;
        g.Records.TrafficLimitMs = TrafficOptimizer.GuideLimit();   // IsRecordDue: GetTrafficLimit of the guide object
        var r = g.Records.Tick((float)delta, CubeCraftState.GuideFloatState, g.MoveInput, g.Busy, g.Position, g.Direction.Z,
            (byte)(player.CameraModeType?.Invoke() ?? 2), game.Session.ServerTick, out int tick);
        if (r == null) return;
        var records = constructionGuideSyncOut.Records;
        records.Clear();
        records.Add((r, tick));
        Send(constructionGuideSyncOut);
        if (LogPackets) GD.Print($"live: GuideObjectSync sent, construction guide {g.Id} pos ({r.Position.X},{r.Position.Y},{r.Position.Z}) move 0x{r.Animation:x2} age {r.Unknown3}");
    }

    /// <summary>ClientConstants CubeLiftHeightLimitUp / CubeLiftHeightLimitDown (2 each when the tables do not set them;
    /// unit_1402ab440_constantsblocks.cpp:901-902).</summary>
    (int Up, int Down)? liftLimits;
    (int Up, int Down) LiftLimits => liftLimits ??=
        (Constants()?.Int("CubeLiftHeightLimitUp", 2) ?? 2, Constants()?.Int("CubeLiftHeightLimitDown", 2) ?? 2);

    /// <summary>The cube palette's key controller (<see cref="Ms2.Ui.UgcKeyController"/>): the palette dialog is made once, so
    /// its mode lasts the session.</summary>
    public readonly UgcKeyController CubeKeys = new();

    /// <summary>UGCKeyController::vfunc_0 (@0x140ef29c0, uiugccubepalettedialog.cpp:2145-2159), run in the palette's per-frame
    /// update (:849): the release of F1, F2 or F3 swaps the key mode while the own pc is in cube mode. The client polls the
    /// key state (WasKeyReleased) and takes nothing from the other key readers, so the event is only looked at here.</summary>
    public override void _Input(InputEvent e)
    {
        if (Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld) return;
        if (e is not InputEventKey { Pressed: false, Echo: false } k || PaletteHotKey == null) return;
        int dik = k.PhysicalKeycode switch { Key.F1 => UgcKeyController.KeyPlain, Key.F2 => UgcKeyController.KeyPick, Key.F3 => UgcKeyController.KeyPickAll, _ => 0 };
        if (dik != 0 && CubeKeys.KeyReleased(dik, CubeCraft.InCubeMode))
            GD.Print($"live: cube key mode {CubeKeys.Mode}");
    }

    /// <summary>The palette's field mouse slots (UIUGCCubePaletteDialog::vfunc_32..39, uiugccubepalettedialog.cpp:975-1008) to
    /// UGCKeyController::vfunc_1..6 (:2162-2214), each while the own pc is in cube mode (FUN_140ef4970) and, past the move,
    /// the event reached the field (no dialog took it, FUN_1422aeed0(2) == 0), then to the key mode
    /// (<see cref="CubeKeys"/>):
    /// the left button's release is the mode's click move (its per-frame vfunc_1, WasMouseButtonReleased(0)); the right
    /// button's press (slot 35 to the controller's vfunc_4 @0x140ef2d90, the mode's vfunc_5) places or removes at the craft's
    /// cell; the wheel (slot 39, vfunc_6 :2207, the mode's vfunc_7 :2049-2058) steps the craft in mode 1 only, while
    /// GetUGCCubePaletteDialog(0x4f16) finds the palette. Everything here needs the palette open (<see cref="PaletteHotKey"/>
    /// set). While mode 1 holds the wheel from the game (<see cref="UgcKeyController.WheelHeld"/>) the camera zoom does not
    /// read it (<see cref="Ms2Godot.Field"/>'s wheel).
    /// STILL-OPEN: slot 35 is taken as the right button's press from the slots' order (32-37 as WM_LBUTTONDOWN..
    /// WM_RBUTTONDBLCLK, 38 the move, 39 the wheel). The window side is read (windowservice.cpp:682-707: messages 0x200-0x20a
    /// and 0x2a3 go to the current scene state's vfunc_13 with the message, x, y, the buttons and the wheel); the scene
    /// state's switch from there to the slots is not recovered.</summary>
    public override void _UnhandledInput(InputEvent e)
    {
        if (Ms2.Ui.InputBlock.PhotoModeActive || Ms2.Ui.InputBlock.RequestsHeld) return;
        if (e is not InputEventMouseButton mb || !CubeCraft.InCubeMode) return;
        bool wheel = mb.Pressed && mb.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown;
        if (wheel && Ms2Godot.Ui.HudScene.PadWheelSending) return;
        bool click = !mb.Pressed && !mb.Canceled && mb.ButtonIndex == MouseButton.Left;
        bool place = mb.Pressed && mb.ButtonIndex == MouseButton.Right;
        if (!(wheel || click || place)) return;
        if (Ms2Godot.Ui.As3View.AnyMouseOverUi(GetViewport())) return;
        if (PaletteHotKey == null) return;
        if (click) { if (CubeKeys.Picks) CubeClickMove(mb.Position, CubeKeys.PickSkips); }
        else if (place) { if (CubeKeys.PlaceRemove) CubeMousePlace(); }
        else if (CubeKeys.Wheel) CubeLiftStep(mb.ButtonIndex == MouseButton.WheelUp);
    }

    /// <summary>The palette's place (<see cref="Ms2.Ui.Hud.UgcCubePaletteDialogController.PlaceOrBuySelected"/>), set while it
    /// is open.</summary>
    public Func<bool> PalettePlace;

    /// <summary>UGCKeyMode1::vfunc_5 (@0x140ef21c0, uiugccubepalettedialog.cpp:2031-2046) and UGCKeyMode2::vfunc_5
    /// (@0x140ef2810, :2119-2134): a cube at the craft's cell (HasCubeAtPoint) is removed (FUN_140ef3840,
    /// <see cref="CubeRemoveKey"/>), else the palette's selected cube is placed (FUN_140ef2fb0, <see cref="PalettePlace"/>).</summary>
    void CubeMousePlace()
    {
        if (CubeCraft.Current is not { } c || CubeCraft.BuildContext?.Cubes is not { } map) return;
        bool remove = map.HasCubeAtKey(CubeCell.Key(c.Cell));
        GD.Print($"live: cube mouse {(remove ? "remove" : "place")} at ({c.Cell.X},{c.Cell.Y},{c.Cell.Z})");
        if (remove) CubeRemoveKey();
        else PalettePlace?.Invoke();
    }

    /// <summary>UGCKeyMode1::vfunc_1 (@0x140ef1c70, uiugccubepalettedialog.cpp:1967-2028; UGCKeyMode2's @0x140ef2370,
    /// :2068-2116, has no skips), run by the palette's per-frame
    /// UGCKeyController::vfunc_0 (:2145-2159) while the palette is open: on the left button's release over the field
    /// (WasMouseButtonReleased(0), FUN_1422aeed0(2) == 0) CameraMgr's pick under the cursor (<see cref="World.FieldCubes.PickCubes"/>)
    /// and the construction guide's jump onto the first cube that passes (<see cref="CubeCraftState.ClickMoveGuide"/>). The
    /// guide's point is the one its float and the camera read, so GuideObjectSync and the camera follow it.</summary>
    void CubeClickMove(Vector2 at, bool skips)
    {
        if (CubeCraft.Guide is not { } g || triggerField is not { } f || !IsInstanceValid(f) || f.PlacedCubes is not { } cubes) return;
        if (GetViewport().GetCamera3D() is not { } cam) return;
        var hits = cubes.PickCubes(cam.ProjectRayOrigin(at), cam.ProjectRayNormal(at));
        bool moved = CubeCraft.ClickMoveGuide(hits, skips);
        if (LiveCheck) GD.Print($"live: cube click move at ({at.X:0},{at.Y:0}): {hits.Length} records, moved {moved}, guide ({g.Position.X:0},{g.Position.Y:0},{g.Position.Z:0})");
    }

    /// <summary>Steps the cube craft lift up or down within ClientConstants CubeLiftHeightLimitUp/Down and displays refusal notice.</summary>
    public void CubeLiftStep(bool upDir)
    {
        if (!CubeCraft.InCubeMode) return;
        var (up, down) = LiftLimits;
        int refused = CubeCraft.LiftStep(upDir, up, down);
        GD.Print($"live: cube lift {(upDir ? "up" : "down")}: {(refused == 0 ? $"lift {CubeCraft.Current?.Lift}" : $"refused (notice 0x{refused:x})")}");
        if (refused == 0) return;
        string text = MessageBoxData.Common(refused);      // FUN_141275260(id, 1, 1)
        if (!string.IsNullOrEmpty(text)) SystemNoticeSink?.Invoke(text);
    }

    /// <summary>
    /// UIUGCCubePaletteDialog::FUN_140eee630 (@0x140eee630, uiugccubepalettedialog.cpp:1623-1690), the palette's hot keys E
    /// (DIK 0x12, the remove), R (0x13, the rotate) and C (0x2e, the home action), each refused while
    /// CGuideManager::IsActionRestricted holds its key; these three run on the session's cube craft. The palette's own keys go
    /// to the open palette (<see cref="PaletteHotKey"/>, <see cref="Ms2.Ui.Hud.UgcCubePaletteDialogController.HotKey"/>):
    /// Space (0x39, guide 0x493ed), A (0x1e), F (0x21), W (0x11) and S (0x1f) with their mouse mode checks, the page keys
    /// 0x7a / 0x7f, then the digit row map (DIK 2-11, unguarded, :1702-1711). All of them are the palette dialog's key handler,
    /// so with no palette open (no <see cref="PaletteHotKey"/>) none is taken.
    /// </summary>
    /// <summary>The open palette's <see cref="Ms2.Ui.Hud.UgcCubePaletteDialogController.HotKey"/>; true = taken.</summary>
    public Func<int, bool> PaletteHotKey;

    /// <summary>The cube mode's key pass, called by the HUD before its cast keys (<see cref="Ui.HudScene"/>): the palette's
    /// vfunc_13 key handler runs ahead of the pc's key poll, and in the cube mode the quick slot keys (1-0, A, F, E, R) belong
    /// to the palette. True = the key was taken.</summary>
    public bool CubeKey(InputEventKey k)
    {
        if (k is not { Pressed: true, Echo: false } || !CubeCraft.InCubeMode) return false;
        // an open talk (UITalkCinematic, layer 4 after the palette) is asked first in the key walk and keeps its keys:
        // the next key (Space) advances the talk in FieldContents' action-key poll, the end and arrow keys go to
        // NpcTalk._Input; the palette's place key no longer runs under the talk (GitHub issue #165)
        if (World.NpcTalk.Current?.Open == true && TalkCinematicController.TakesKeyBeforePalette(true,
                Movement.MoveInput.ActionPressed(Ms2.Ui.KeyTable.InteractAction, k), World.NpcTalk.TalkKeyOf(k))) return false;
        return CubeEditKey(k);
    }

    bool CubeEditKey(InputEventKey k)
    {
        if (k.CtrlPressed || k.AltPressed || k.ShiftPressed) return false;
        int dik = k.PhysicalKeycode switch
        {
            Key.Space => 0x39, Key.E => 0x12, Key.R => 0x13, Key.C => 0x2e, Key.A => 0x1e, Key.F => 0x21,
            Key.W => 0x11, Key.S => 0x1f, Key.Pageup => 0x7a, Key.Pagedown => 0x7f,
            >= Key.Key1 and <= Key.Key9 => 2 + (int)(k.PhysicalKeycode - Key.Key1), Key.Key0 => 11,
            _ => 0,
        };
        if (dik == 0) return false;
        // FUN_140eee630 is the palette dialog's vfunc_13 (:1623): E, R and C too are only read while the palette is open
        if (PaletteHotKey == null) return false;
        bool digit = dik is >= 2 and <= 11;
        // UIUGCCubePaletteDialog::FUN_140eee630 (uiugccubepalettedialog.cpp:1626-1700): Space checks guide 0x493ed, other non-digits check dik
        if (dik == 0x39)
        {
            if (guide != null && guide.IsActionRestricted(0x493ed)) return false;
            return PaletteHotKey?.Invoke(dik) == true;
        }
        if (!digit && guide != null && guide.IsActionRestricted(dik)) return false;
        if (dik is 0x1e or 0x21 or 0x11 or 0x1f or 0x7a or 0x7f || digit) return PaletteHotKey?.Invoke(dik) == true;
        if (dik == 0x12) CubeRemoveKey();
        else if (dik == 0x13) CubeRotate();
        else CubeHomeAction();
        return true;
    }

    /// <summary>FUN_140ef3f00 (uiugccubepalettedialog.cpp:2385-2395) to <see cref="CubeCraftState.Rotate"/>: RequestCube 0xe,
    /// or its build notice.</summary>
    public CubeCraftState.EditStop CubeRotate()
    {
        var stop = CubeCraft.Rotate(Me.Dead, out var send);
        GD.Print(send != null ? $"live: RequestCube rotate cell 0x{send.CellKey:x}" : $"live: cube rotate stopped: {stop}");
        if (send != null) Send(send);
        int notice = CubeCraftState.RotateNoticeOf(stop);
        if (notice != 0) ShowBuildNotice(notice);
        return stop;
    }

    /// <summary>FUN_140ef3840 (uiugccubepalettedialog.cpp:2310-2382) to <see cref="CubeCraftState.RemoveKey"/>: the confirm
    /// box (ShowMessageBox type 1, tag "remove"), else the remove at once.</summary>
    public CubeCraftState.EditStop CubeRemoveKey()
    {
        var stop = CubeCraft.RemoveKey(Me.Dead, GameOptions.FeatureEnabled, out var confirm, out var send, out long dollReturn);
        if (stop == CubeCraftState.EditStop.Confirm)
        {
            string text = MessageBoxData.Common(confirm.Text);
            if (confirm.WithItemName && CubeCraft.BuildContext?.Cubes is { } map && CubeCraft.Current is { } c
                && map.TryCubeItemAtKey(CubeCell.Key(c.Cell), out var item) && item != null)
                text = Ms2.Quest.ClientFormat.Format(text, Ms2.Ui.GameTables.Shared(Ms2.Formats.Pack.PackSet.Shared(Settings.DataDir), GameOptions.StringLanguage).ItemName(item.ItemId));
            GD.Print($"live: cube remove asks first (box 0x{confirm.Text:x})");
            MessageBoxQueue.ShowMessageBox(text ?? "", 1, removeConfirm ??= new RemoveConfirmListener(this), "remove");
            return stop;
        }
        if (dollReturn != 0) ReturnFittingDollItems(dollReturn);
        return SendRemove(stop, send);
    }

    /// <summary>UIMainPlayerInfo::OnMessage "remove" (uimainplayerinfo.cpp:549-566): the first button runs MyPC::FUN_14152f140
    /// with feature 0xd4 on (<see cref="CubeCraftState.RemoveAnswerDollReturn"/>), then FUN_1410abb40.</summary>
    public CubeCraftState.EditStop CubeRemove()
    {
        long dollReturn = CubeCraft.RemoveAnswerDollReturn(GameOptions.FeatureEnabled);
        if (dollReturn != 0) ReturnFittingDollItems(dollReturn);
        var stop = CubeCraft.Remove(Me.Dead, out var send);
        return SendRemove(stop, send);
    }

    CubeCraftState.EditStop SendRemove(CubeCraftState.EditStop stop, Ms2.Net.Packets.CubeRemoveRequest send)
    {
        GD.Print(send != null ? $"live: RequestCube remove cell 0x{send.CellKey:x}" : $"live: cube remove stopped: {stop}");
        if (send != null) Send(send);
        int notice = CubeCraftState.RemoveNoticeOf(stop);
        if (notice != 0) ShowBuildNotice(notice);
        return stop;
    }

    /// <summary>MyPC::FUN_14152f140 (<see cref="Ms2.Ui.Hud.FittingDollDemolish.Return"/>) for the doll of the cube item
    /// <paramref name="uid"/>, with the item test the home demolish uses (the skin share game rule read as off, as there).</summary>
    void ReturnFittingDollItems(long uid)
    {
        if (OwnPlayer is not { } player || !GodotObject.IsInstanceValid(player)) return;
        bool hasPlayer = SelfObjectId >= 0, dead = Me is { Dead: true };
        long self = CharacterId;
        Ms2.Ui.Items.ItemDataTable items;
        try { items = itemData ??= SharedItemTable(); }
        catch (Exception e) { GD.Print($"live: item data unavailable ({e.Message})"); return; }
        int sent = Ms2.Ui.Hud.FittingDollDemolish.Return(uid, FittingDolls.All, player.Cubes.Cells, OwnAccountId,
            item => Ms2.Ui.Hud.FittingDollDemolish.HandBack(item, items.Get(item.Id), hasPlayer, dead, self, TransferItemBound.Bound, AccountHasCharacter),
            p => SendFittingDoll(p));
        GD.Print($"live: fitting doll item return for 0x{uid:x}: {sent} packets");
    }

    RemoveConfirmListener removeConfirm;

    sealed class RemoveConfirmListener : IMessageBoxListener
    {
        readonly LiveSession s;
        public RemoveConfirmListener(LiveSession s) => this.s = s;
        public bool OnMessageBox(MessageBoxController sender, int button, string tag)
        {
            if (tag == "remove" && button == 0) s.CubeRemove();
            return true;
        }
    }

    /// <summary>FUN_140ef44f0 (uiugccubepalettedialog.cpp:2522-2531) to <see cref="CubeCraftState.HomeAction"/>: HomeAction 0xd
    /// for a configurable cube; nothing is shown otherwise.</summary>
    public CubeCraftState.EditStop CubeHomeAction()
    {
        var stop = CubeCraft.HomeAction(Me.Dead, out var send);
        GD.Print(send != null ? $"live: HomeAction 0xd cell 0x{send.CellKey:x}" : $"live: cube home action stopped: {stop}");
        if (send != null) Send(send);
        return stop;
    }
}
