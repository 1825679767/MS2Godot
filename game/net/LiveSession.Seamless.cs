using Godot;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// A channel change that keeps the loaded field on screen (docs/server-extensions.md, SeamlessChannel; <see cref="SeamlessChannelMove"/>).
/// Not the original client's: its GameToGame always unloads the field (WorldService::FUN_141bbc580) and loads it again behind the
/// loading screen. Both servers have to say the map is kept and the field has to be one that can be put back as its load left it;
/// in every other case, and when the next server is slow, the move is the client's. What a field change resets in the session is
/// reset here with the same calls; only the map, the camera, the own body and the open windows stay.
/// </summary>
public partial class LiveSession
{
    readonly SeamlessChannelMove seamless = new();
    int keptMap;            // the GameToGame's map while its field stays on screen for the next server; 0: no such move
    Player channelBody;     // the own body from the swap until its own FieldAddUser binds it again
    (string XBlock, IReadOnlyList<FieldEntity> Entities) attachedField;   // what the build attached the interact objects and portals to
    readonly List<Node> channelLayers = new();   // the children OnFieldBuilt gave the field: the server's part of it

    /// <summary>How long the old field stays without the next server's entry; then the loading screen comes.</summary>
    const double KeptMoveSeconds = 3;

    /// <summary>The HUD's say: nothing is open or running in it that a channel change ends. Without a HUD no field is kept.</summary>
    internal Func<bool> HudKeepsField;
    /// <summary>The HUD's field leave and field entry for a field that stays, around the new server's registries.</summary>
    internal Action HudChannelLeft, HudChannelEntered;

    /// <summary>The field is on screen without a server that knows the own PC: input is held, as for a session resume.</summary>
    internal bool KeepsField => keptMap != 0 || ChannelBodyWaits;
    bool ChannelBodyWaits => channelBody != null && channelBody == player;

    /// <summary>The loaded map when it can stay for another channel, else 0. Asked before the Channel request, at the GameToGame
    /// and again at the next server's entry: anything that began in between brings the loading screen.</summary>
    int KeepableMap()
    {
        if (fieldEntry.Current is not { } at || !SeamlessChannelMove.Open(at) || !fieldEntry.Answered || dungeonRoomId != 0) return 0;
        if (triggerField == null || !IsInstanceValid(triggerField) || triggerField != Field.Active || !triggerField.KeepsForChannel) return 0;
        if (fieldBuilder == null || attachedField.Entities == null || remote == null || FieldProperties.ChangedField) return 0;
        if (channelBody != null || !BodyKeepsForChannel(player) || Me.Dead || HeldItem.Held || InInteractionStateNow()) return 0;
        if (recallCast is { IsCasting: true } || AutoInteracting) return 0;
        if (Cinematic.KeyMode || Cinematic.IsShowing || Movie.IsPlaying) return 0;
        return HudKeepsField?.Invoke() == true ? at.MapId : 0;
    }

    /// <summary>The own body stands, walks or falls by itself: no mount, seat, instrument, rod, skill or other state the
    /// old server holds a part of.</summary>
    static bool BodyKeepsForChannel(Player body) =>
        body != null && IsInstanceValid(body) && body.Live && !body.DeadFlag && body.Mount == null && body.SkillSequence == null
        && body.State is Player.MoveState.Idle or Player.MoveState.Walk or Player.MoveState.Jump or Player.MoveState.Fall or Player.MoveState.Land;

    /// <summary>FUN_141bbc580 at a GameToGame: SetMyPC(0) and the field's objects go, no input reaches the old field from now.</summary>
    void TearDownForMove()
    {
        Ms2.Ui.FieldMoveCover.Raise();
        fieldEntry.TornDown();   // m_state = 6: the next server's entry is a fresh load, the cube map values go
        LeaveField();            // the same FUN_141bbc580 as LoadMap's: region skills, field properties, fishing, ...
        DropOwnPc();
        guide?.StopAndUpdate();  // FUN_141bbc580 (worldservice_1.cpp:10021): stop active guide events before SceneLeft hides UIGuideEvent
        PortalAction.Current = null;
        // CStateService::FUN_1417e25a0(0x620003b) runs FUN_14151f460(1) before the scene switch (networkservice.cpp:953):
        // no message box stays up over the move
        Ms2.Ui.Hud.SceneChange.StateChanged();
    }

    /// <summary>A kept field does not stay after all: the client's teardown and loading screen, late.</summary>
    void DropKeptField(int mapId, int ticket)
    {
        if (keptMap == 0) return;
        GD.Print($"live: the field of map {keptMap} does not stay, loading screen");
        keptMap = 0;
        TearDownForMove();
        FieldContents.ServerMove(GetTree(), mapId, () => !Migrating, () => ticket != moveTicket);
    }

    /// <summary>The kept field waits for the next server no longer than <see cref="KeptMoveSeconds"/>.</summary>
    void LimitKeptMove(int mapId, int ticket)
    {
        GetTree().CreateTimer(KeptMoveSeconds, processAlways: true, ignoreTimeScale: true).Timeout +=
            () => { if (ticket == moveTicket && IsInsideTree()) DropKeptField(mapId, ticket); };
    }

    /// <summary>The next server's entry keeps the field: the field leave and the field entry of a move, in the client's order, on
    /// the map that stays.</summary>
    void SwapChannel()
    {
        var field = triggerField;
        var builder = fieldBuilder;
        var (xblock, entities) = attachedField;
        HudChannelLeft?.Invoke();
        LeaveField();
        fieldEntry.TornDown();
        DropOwnPc(keepBody: true);
        channelBody = player;
        guide?.StopAndUpdate();
        PortalAction.Current = null;
        OwnBuffList?.ClearAll();
        OnFieldTreeExiting(remote);
        foreach (var layer in channelLayers)
            if (IsInstanceValid(layer) && layer.GetParent() == field) { field.RemoveChild(layer); layer.QueueFree(); }
        channelLayers.Clear();
        field.ResetForChannel();
        TakeEntry();
        FieldMoveStarted?.Invoke(entry.Field);
        AttachPortals(xblock, entities);
        AttachInteractObjects(xblock, entities);
        field.BindServerObjects();
        OnFieldBuilt(field, builder);
        HudChannelEntered?.Invoke();
        keptMap = 0;
        Migrating = false;
        FieldLoaded();
    }

    /// <summary>How far the server's place for the own PC may be from the body for it to stay where it stands.</summary>
    const float KeptBodyReach = 150;

    /// <summary>The own FieldAddUser of the new channel on the body that stayed. It is a new MyPC to the client, so what the "added
    /// again" and the bind set is set here; the handlers the first bind put on the body stay as they are.</summary>
    void RebindChannelBody(Player body)
    {
        channelBody = null;
        SyncDeadFlag();
        bool stays = !body.DeadFlag && body.Grounded && selfAddAt is { } add
            && KeptBodyInReach(body.GlobalPosition, new Vector3(add.Position.X, add.Position.Z, -add.Position.Y));
        if (stays) { body.SetStandCell(selfAddAt.Value.StandCell); selfAddAt = null; }
        else PlaceAtAddUser(body);
        CubeCraft.ModelAttached();
        EndOwnStateRecords();
        ReleasePc.Clear();
        ClearQuestUserFind();
        if (Tomb != null && IsInstanceValid(Tomb)) Tomb.QueueFree();
        ReapplyOwnRideOnAddedAgain();
        if (stays) body.EnterKeptInPlace(); else body.EnterAddedAgain();
        body.MoveSpeed = OwnMoveSpeed;
        if (FieldProperties.HidesMyPC) OnHideMyPC(true);
        if (FieldProperties.LocksMyPC) OnLockMyPC(true);
        InitOwnSkillSets();
        OwnLookChanged?.Invoke();
        if (HeldItem.Held || ownCostume.Items.Count > 0) RedressOwn();
        body.WalkRecordByAge = game?.Profile.IsGms2 ?? false;
        body.Gms2InstrumentRecord = game?.Profile.IsGms2 ?? false;
        body.SetBattleStance(SelfInBattle);
        RefreshHomemadeCubeSounds();
        ReplayOwnSetEffects();
        AutoFindOwnPcIn();
        SyncCarriedModel();
        OwnPlayerBound?.Invoke();
        GD.Print($"live: the own body stayed for the channel, {(stays ? "in place" : "moved to the server's place")}");
    }

    internal static bool KeptBodyInReach(Vector3 body, Vector3 server) =>
        new Vector2(body.X - server.X, body.Z - server.Z).Length() <= KeptBodyReach && Mathf.Abs(body.Y - server.Y) <= KeptBodyReach;
}
