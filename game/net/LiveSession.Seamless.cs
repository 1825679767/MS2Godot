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
    /// <summary>How long the own body waits after the swap for the new server's FieldAddUser; then the field is loaded after all.</summary>
    const double KeptEntrySeconds = 5;

    /// <summary>The new server's packets that wait for the own body, or for the field loaded instead.</summary>
    readonly ChannelEntryHold entryHold = new();

    /// <summary>The HUD's say: null when nothing is open or running in it that a channel change ends, else what is. Without a HUD no
    /// field is kept.</summary>
    internal Func<string> HudKeepsField;
    /// <summary>The HUD's field leave and field entry for a field that stays, around the new server's registries.</summary>
    internal Action HudChannelLeft, HudChannelEntered;

    /// <summary>The field is on screen without a server that knows the own PC: input is held, as for a session resume.</summary>
    internal bool KeepsField => keptMap != 0 || ChannelBodyWaits;
    bool ChannelBodyWaits => channelBody != null && channelBody == player;

    ulong askedAt;   // when the last ask went out (Time.GetTicksMsec)
    /// <summary>How long an ask the server has not answered counts as a running change; a server that changes channels answers in well under this.</summary>
    const ulong AskedMs = 10_000;

    /// <summary>A change that may keep the field runs: from the request to the own body on the new channel. The HUD says so on the
    /// screen, since no loading screen does. Never on a server without the extension, where no ask goes out.</summary>
    internal bool ChangesChannel => KeepsField || seamless.Asks && game != null && Time.GetTicksMsec() - askedAt < AskedMs;

    /// <summary>The loaded map when it can stay for another channel, else 0. Asked before the Channel request, at the GameToGame
    /// and again at the next server's entry: anything that began in between brings the loading screen.</summary>
    int KeepableMap() => ChannelKeepRefusal() == null ? fieldEntry.Current?.MapId ?? 0 : 0;

    /// <summary>The ask before a Channel request; null when the server has no such extension or the field cannot stay.</summary>
    SeamlessChannelAsk AskToKeepField(short channel)
    {
        string no = ChannelKeepRefusal();
        var ask = seamless.Ask(game.Session.Extensions, channel, KeepableMap());
        askedAt = Time.GetTicksMsec();
        GD.Print($"live: channel {channel}: {(ask != null ? "asks to keep the field" : no != null ? $"loading screen, {no}" : "loading screen, the server does not know the extension")}");
        return ask;
    }

    /// <summary>The map a GameToGame keeps, 0 for the loading screen.</summary>
    int TakeKeptField(GameToGame m)
    {
        bool asked = seamless.Asks;
        int keep = seamless.Take(m, KeepableMap());
        if (asked && keep == 0) GD.Print($"live: the field does not stay: {ChannelKeepRefusal() ?? "the server did not agree"}");
        return keep;
    }

    /// <summary>What keeps the loaded field from staying for another channel, for the log; null when it can stay.</summary>
    string ChannelKeepRefusal()
    {
        if (fieldEntry.Current is not { } at || !SeamlessChannelMove.Open(at) || !fieldEntry.Answered || dungeonRoomId != 0) return "not an open field";
        if (triggerField == null || !IsInstanceValid(triggerField) || triggerField != Field.Active) return "no field";
        if (triggerField.ChannelKeepRefusal() is { } changed) return changed;
        if (fieldBuilder == null || attachedField.Entities == null || remote == null) return "the field is not attached";
        if (FieldProperties.ChangedField) return "a field property";
        if (channelBody != null) return "the last change's body still waits";
        if (!BodyKeepsForChannel(player) || Me.Dead) return "the own character's state";
        if (HeldItem.Held) return "a held item";
        if (InInteractionStateNow() || AutoInteracting) return "an interaction";
        if (recallCast is { IsCasting: true }) return "a recall";
        if (Cinematic.KeyMode || Cinematic.IsShowing || Movie.IsPlaying) return "a cut scene";
        return HudKeepsField == null ? "no HUD" : HudKeepsField();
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
        AfterByClock(KeptMoveSeconds, () => { if (ticket == moveTicket) DropKeptField(mapId, ticket); });
    }

    /// <summary>Runs <paramref name="act"/> once that much time went by on the clock, while this is in the tree. A tree timer alone ends
    /// early: the frame it is made in counts against it, so after a frame of 0.6 s a limit of 3 s was one of 2.4 s.</summary>
    void AfterByClock(double seconds, Action act) => AtClock(Time.GetTicksMsec() + (ulong)(seconds * 1000), act);

    void AtClock(ulong at, Action act)
    {
        ulong now = Time.GetTicksMsec();
        GetTree().CreateTimer(at > now ? (at - now) / 1000.0 : 0.001, processAlways: true, ignoreTimeScale: true).Timeout += () =>
        {
            if (!IsInsideTree()) return;
            if (Time.GetTicksMsec() < at) AtClock(at, act);
            else act();
        };
    }

    /// <summary>The next server's entry keeps the field: the field leave and the field entry of a move, in the client's order, on
    /// the map that stays.</summary>
    void SwapChannel()
    {
        var field = triggerField;
        var builder = fieldBuilder;
        var (xblock, entities) = attachedField;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        HudChannelLeft?.Invoke();
        LeaveField();
        fieldEntry.TornDown();
        DropOwnPc(keepBody: true);
        channelBody = player;
        guide?.StopAndUpdate();
        PortalAction.Current = null;
        OwnBuffList?.ClearAll();
        OnFieldTreeExiting(remote);
        TakeOffChannelLayers(field);
        PickupKeyHeld = false;   // the old channel's drops; its key up may come while the input is held
        field.ResetForChannel();
        double left = clock.Elapsed.TotalMilliseconds;
        TakeEntry();
        FieldMoveStarted?.Invoke(entry.Field);
        AttachPortals(xblock, entities);
        AttachInteractObjects(xblock, entities);
        field.BindServerObjects();
        double entered = clock.Elapsed.TotalMilliseconds;
        OnFieldBuilt(field, builder);
        double built = clock.Elapsed.TotalMilliseconds;
        HudChannelEntered?.Invoke();
        GD.Print($"live: the field stayed for the channel: leave {left:0.0}, entry {entered - left:0.0}, layers {built - entered:0.0}, hud {clock.Elapsed.TotalMilliseconds - built:0.0} ms");
        keptMap = 0;
        Migrating = false;
        FieldLoaded();
        LimitKeptEntry(moveTicket);
    }

    /// <summary>The old channel's layers leave the field, whose effect service stays: the effects they keep there, on their characters
    /// and npcs too, end first.</summary>
    void TakeOffChannelLayers(Node field)
    {
        foreach (var layer in channelLayers)
        {
            if (!IsInstanceValid(layer) || layer.GetParent() != field) continue;
            (layer as IKeepsFieldEffects)?.EndFieldEffects();
            FieldEffects?.EndEffectsOn(layer);
            field.RemoveChild(layer);
            oldLayers.Enqueue(layer);
        }
        channelLayers.Clear();
        World.NpcEmoticons.Live?.ResetForChannel();
    }

    /// <summary>The old channel's layers, out of the tree and freed over the next frames.</summary>
    readonly Queue<Node> oldLayers = new();
    /// <summary>The time of one frame that goes to them.</summary>
    const double FreeMs = 3;

    /// <summary>Each frame: the old channel's bodies (a town's hundred npcs) are freed one by one, <see cref="FreeMs"/> a frame, then
    /// their layer. A field that is loaded frees them in one frame, behind its loading screen. <paramref name="all"/>: the session ends.</summary>
    void FreeOldLayers(bool all = false)
    {
        if (oldLayers.Count == 0) return;
        long end = System.Diagnostics.Stopwatch.GetTimestamp() + (long)(FreeMs * System.Diagnostics.Stopwatch.Frequency / 1000);
        while (oldLayers.TryPeek(out var layer))
        {
            if (!IsInstanceValid(layer) || layer.GetChildCount() == 0)
            {
                oldLayers.Dequeue();
                if (IsInstanceValid(layer)) layer.Free();
            }
            else layer.GetChild(layer.GetChildCount() - 1).Free();
            if (!all && System.Diagnostics.Stopwatch.GetTimestamp() >= end) return;
        }
    }

    /// <summary>The own body waits for its FieldAddUser no longer than <see cref="KeptEntrySeconds"/>.</summary>
    void LimitKeptEntry(int ticket)
    {
        AfterByClock(KeptEntrySeconds, () => { if (ticket == moveTicket) LoadKeptEntry(); });
    }

    /// <summary>The new server does not have the own character in the field yet: the entry it sent loads the field as any other does,
    /// behind the loading screen. The loaded field asks for its cubes and answers the entry again (a server that has the first answer
    /// drops the second); what the server sends meanwhile waits for the loaded field.</summary>
    void LoadKeptEntry()
    {
        if (!ChannelBodyWaits || game is not { IsClosed: false }) return;
        GD.Print($"live: no own character on the channel after {KeptEntrySeconds:0} s, the field of map {entry.Field.MapId} loads");
        entryHold.Loads(AskedByTheLoad);
        fieldEntry.TornDown();
        guide?.StopAndUpdate();
        PortalAction.Current = null;
        Ms2.Ui.Hud.SceneChange.StateChanged();
        OnRequestFieldEnter(entry.Field);
    }

    /// <summary>The answers to a loaded field's RequestLoadUgcMap.</summary>
    bool AskedByTheLoad(Ms2.Net.Wire.RawPacket p) => game.Is(p, Inbound.LoadUgcMap) || game.Is(p, Inbound.LoadCubes);

    /// <summary>One packet off the game connection: handled, or kept while <see cref="entryHold"/> waits.</summary>
    void TakePacket(Ms2.Net.Wire.RawPacket p)
    {
        if (!entryHold.Holds) { Handle(p); SyncDeadFlag(); return; }
        entryHold.Keep(p, IsOwnAddUser(p), game.Is(p, Inbound.RequestFieldEnter) || game.Is(p, Inbound.GameToGame), AskedByTheLoad(p));
        TakeHeldPackets();
    }

    /// <summary>The kept packets that are due, in arrival order; a move to another server among them is the last.</summary>
    void TakeHeldPackets()
    {
        if (game is { IsDrained: true }) entryHold.Ended();
        var from = game;
        while (entryHold.TryTake(out var p))
        {
            if (!ReferenceEquals(from, game)) { entryHold.Clear(); return; }
            Handle(p); SyncDeadFlag();
        }
    }

    bool IsOwnAddUser(Ms2.Net.Wire.RawPacket p)
    {
        if (!game.Is(p, Inbound.FieldAddUser)) return false;
        try { return FieldAddUser.Read(p.Reader(), game.Profile).User.CharacterId == entry.Enter.CharacterId; }
        catch (System.Exception) { return false; }   // its handling reports the packet
    }

    /// <summary>How far the server's place for the own PC may be from the body for it to stay where it stands.</summary>
    const float KeptBodyReach = 150;

    /// <summary>The longest the new channel's players and npcs are spread over the frames (<see cref="RemoteLayer.SpreadAdds"/>).</summary>
    const ulong SpreadAddsMs = 1500;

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
        ownBuffSkillSets?.Flush();   // the list decoded while the body was not bound yet, as at the first bind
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
        remote?.SpreadAdds(SpreadAddsMs);
        GD.Print($"live: the own body stayed for the channel, {(stays ? "in place" : "moved to the server's place")}");
    }

    internal static bool KeptBodyInReach(Vector3 body, Vector3 server) =>
        new Vector2(body.X - server.X, body.Z - server.Z).Length() <= KeptBodyReach && Mathf.Abs(body.Y - server.Y) <= KeptBodyReach;
}
