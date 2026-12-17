using System;
using System.Collections.Generic;
using Godot;
using Ms2.Formats.Model;
using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui;
using Ms2.Ui.Hud;

namespace Ms2Godot.Net;

/// <summary>
/// NurturingCubeAction (action key 3, actionkeyobject.cpp:2685-2755), StateNurturing (PC state 0x40,
/// statenurturing.cpp:162-420), and FunctionCube mode 0x0D near notice (functioncubeobject.cpp:2580-2597).
/// </summary>
public partial class LiveSession
{
    string polledNurturingCubeId;
    bool polledNurturingGiftReady;
    Player nurturingPlayer;

    /// <summary>Hooks StateNurturing's enter, complete, and exit events onto the local player once per Player instance.</summary>
    void WireNurturingPlayer(Player p)
    {
        if (p == null || ReferenceEquals(nurturingPlayer, p)) return;
        nurturingPlayer = p;
        p.NurturingEntered += sub => OnNurturingEntered(p, sub);
        p.NurturingCompleted += () => OnNurturingCompleted(p);
        p.NurturingExited += () => OnNurturingExited(p);
    }

    /// <summary>Clears any in-progress nurturing state and casting bar on field leave, disconnect, or relogin.</summary>
    internal void ResetNurturingOnLeave()
    {
        polledNurturingCubeId = null;
        polledNurturingGiftReady = false;
        if (nurturingPlayer != null && IsInstanceValid(nurturingPlayer) && nurturingPlayer.State == Player.MoveState.Nurturing)
            nurturingPlayer.LeaveNurturing();
        else if (nurturingPlayer != null && IsInstanceValid(nurturingPlayer) && nurturingPlayer.Nurturing.Active)
            OnNurturingExited(nurturingPlayer);
    }

    bool CanUseNurturingCube(FunctionCubes.Cube c, bool emitNotice)
    {
        var k = Constants();
        string tag = k?.String("NurturingQuestTag", "") ?? "";
        bool termRunning = !string.IsNullOrEmpty(tag) && TermTagStore.Instance.Running(tag) != null;
        bool ownHome = CubeMap.Owner == OwnAccountId;
        var tables = CaptionTables();
        bool hasFeed = NurturingState.HasUsableFeedItem(Items, tables.Items, CharacterId, ServerTime, OwnItemUsePc());
        var rec = NurturingRecords;
        int eaten = rec?.Eaten.Count ?? 0;
        int played = rec?.Played.Count ?? 0;
        bool playedThis = false;
        if (!ownHome && rec != null && FieldCubeCells()?.TryCubeItemAtKey(c.CellKey, out var info) == true)
        {
            for (int i = 0; i < rec.Played.Count; i++)
                if (rec.Played[i] == info.InstanceId) { playedThis = true; break; }
        }
        uint eatMax = (uint)(k?.Int("NurturingEatMaxCount", 6) ?? 6);
        uint playMax = (uint)(k?.Int("NurturingPlayMaxCount", 2) ?? 2);
        bool ok = FunctionCubes.CanUseNurturing(c, tag, termRunning, ownHome, hasFeed, eaten, eatMax, playedThis, played, playMax, out var notice);
        if (!ok && emitNotice)
        {
            string text = ShowNurtureNotice(notice);
            if (LiveCheck && text != null) GD.Print($"nurturing: refused '{notice.Value.Key}' notice '{text}'");
        }
        return ok;
    }

    /// <summary>NurturingCubeAction::vfunc_1 (@0x14095e4d0, actionkeyobject.cpp:2690-2723): polls usable nurturing cubes
    /// within MasteryObjectInteractionDistance on the same cube Z layer and keeps the nearest cube id and gift flag.</summary>
    public bool PollNurturing(Vec3 playerMs2)
    {
        polledNurturingCubeId = null;
        polledNurturingGiftReady = false;
        if (selfObject < 0 || OwnPlayer == null || Me.Dead) return false;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null || cubes.Count == 0) return false;
        float range = Constants()?.Float("MasteryObjectInteractionDistance", 300f) ?? 300f;
        var pos = new System.Numerics.Vector3((float)playerMs2.X, (float)playerMs2.Y, (float)playerMs2.Z);
        bool ownHome = CubeMap.Owner == OwnAccountId;
        float best = float.MaxValue;
        FunctionCubes.Cube nearest = null;
        foreach (var c in cubes.All)
        {
            if (c.Kind != 0xd || c.Nurture == null) continue;
            float dist = System.Numerics.Vector3.Distance(pos, c.Position);
            if (dist >= range || !FunctionCubes.SameCubeLayer(pos, c.Position)) continue;
            if (!CanUseNurturingCube(c, emitNotice: true)) continue;
            if (dist < best) { best = dist; nearest = c; }
        }
        if (nearest == null) return false;
        polledNurturingCubeId = nearest.Id;
        polledNurturingGiftReady = FunctionCubes.IsGiftReady(nearest, ownHome);
        return true;
    }

    /// <summary>NurturingCubeAction::vfunc_6 (@0x14095e870, actionkeyobject.cpp:2731-2744): caption for the tooltip.</summary>
    string NurturingCaption()
    {
        if (string.IsNullOrEmpty(polledNurturingCubeId)) return "";
        var tables = CaptionTables();
        string key = NurturingState.ActionCaptionKey(polledNurturingGiftReady, CubeMap.Owner == OwnAccountId);
        return ActionCaption.Interact(tables.Common(0x634) ?? "", tables.Common(key) ?? "");
    }

    /// <summary>NurturingCubeAction::vfunc_2 -> CNurturingCubeObject::vfunc_8 (@0x14122bc30, functioncubeobject.cpp:1903-1921):
    /// dismounts if riding, otherwise enters StateNurturing (0x40) with sub 0xa7/0xa5/0xa6.</summary>
    public bool UseNurturing(string cubeId = null)
    {
        string id = cubeId ?? polledNurturingCubeId;
        if (string.IsNullOrEmpty(id) || player == null || !IsInstanceValid(player) || Me.Dead) return false;
        var cubes = FieldCubeCells()?.Functions;
        if (cubes?.Find(id) is not { Kind: 0xd, Nurture: not null } c) return false;
        if (!CanUseNurturingCube(c, emitNotice: true)) return false;
        if (player.Mount != null)
        {
            if (game != null) Send(new RideOffSkillRequest(new RideOffNurturing(0, id, 0)));
            return false;
        }
        int sub = FunctionCubes.NurturingActionSub(c, CubeMap.Owner == OwnAccountId);
        if (sub == 0) return false;
        WireNurturingPlayer(player);
        return player.EnterNurturing(sub);
    }

    void OnNurturingEntered(Player p, int sub)
    {
        var cubes = FieldCubeCells()?.Functions;
        float range = Constants()?.Float("MasteryObjectInteractionDistance", 300f) ?? 300f;
        var g = p.GlobalPosition;
        var pos = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
        p.Nurturing.Enter(sub, pos, range, cubes, c => CanUseNurturingCube(c, emitNotice: false), out var target, out var mode4Ids);
        if (target?.Nurture?.Pet is { } pet)
            World.NurturingPetLayer.Live?.SetPetInteraction(pet, sub);
        int durationMs = Constants()?.Int("NurturingDuration", 2000) ?? 2000;
        string labelKey = NurturingState.CastLabelKey(sub);
        string label = string.IsNullOrEmpty(labelKey) ? "" : CaptionTables().Common(labelKey) ?? "";
        CastingBar?.StartCastingText(p.Nurturing, label, durationMs, showTime: false, activeBar: true, endText: "");
        if (game != null) Send(new FunctionCubeHomemadeRequest(FunctionCubeHomemadeRequest.Begin, new List<string>(mode4Ids)));
    }

    void OnNurturingCompleted(Player p)
    {
        if (!p.Nurturing.TryComplete(c => CanUseNurturingCube(c, emitNotice: false), out var mode5Ids)) return;
        CastingBar?.Cancel();
        if (game != null) Send(new FunctionCubeHomemadeRequest(FunctionCubeHomemadeRequest.End, new List<string>(mode5Ids)));
    }

    /// <summary>
    /// StateNurturing::vfunc_4's cube part for another PC at <paramref name="pos"/> (MS2 units, statenurturing.cpp:190-226):
    /// CollectNurturingCubes, the nearest within MasteryObjectInteractionDistance on the same layer (FUN_1408a1360) is the
    /// target and its pet takes the interaction of <paramref name="sub"/> (vfunc_59(0x19, 0, m_n10)); the feed-item test is
    /// MyPC's. The target cube, or null.
    /// </summary>
    internal FunctionCubes.Cube RemoteNurturingEntered(System.Numerics.Vector3 pos, int sub)
    {
        var cubes = FieldCubeCells()?.Functions;
        if (cubes == null) return null;
        float range = Constants()?.Float("MasteryObjectInteractionDistance", 300f) ?? 300f;
        float best = float.MaxValue;
        FunctionCubes.Cube target = null;
        foreach (var c in cubes.All)
        {
            if (c.Kind != 0xd || c.Nurture == null) continue;
            float dist = System.Numerics.Vector3.Distance(pos, c.Position);
            if (dist >= range || !FunctionCubes.SameCubeLayer(pos, c.Position)) continue;
            if (dist < best) { best = dist; target = c; }
        }
        if (target?.Nurture?.Pet is { } pet)
            World.NurturingPetLayer.Live?.SetPetInteraction(pet, sub);
        return target;
    }

    /// <summary>StateNurturing::vfunc_5 for another PC: the target cube's pet back to idle (vfunc_59(1, 0, 0xa2)).</summary>
    internal static void RemoteNurturingExited(FunctionCubes.Cube target)
    {
        if (target?.Nurture?.Pet is { } pet)
            World.NurturingPetLayer.Live?.SetPetIdle(pet);
    }

    void OnNurturingExited(Player p)
    {
        CastingBar?.Cancel();
        var target = p.Nurturing.Exit();
        if (target?.Nurture?.Pet is { } pet)
            World.NurturingPetLayer.Live?.SetPetIdle(pet);
    }
}
