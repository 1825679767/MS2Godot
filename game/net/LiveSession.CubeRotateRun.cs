#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// Live harness for repeated housing cube rotation (GitHub issue #194):
/// <list type="bullet">
/// <item><c>cuberotate:&lt;item&gt;:&lt;count&gt;</c>: enters build mode with the item, places it on a free cell in front
/// of the player, rotates it <c>count</c> times in a row (plus a mid-turn rotate guard check), logs every frame's tween
/// yaw and node basis yaw verifying monotonic clockwise (-90 deg) turns across 0 -&gt; 270 wraps, and leaves the cube
/// placed for <c>cubepersist</c> / relog verification.</item>
/// <item><c>cuberotate:verify:&lt;hexKey&gt;:&lt;item&gt;:&lt;rot&gt;</c>: after a relog into the house, checks that the
/// cube at <c>hexKey</c> holds <c>item</c> at <c>rot</c> degrees (both in <see cref="Ms2.Ui.CubeCellMap"/> and on the
/// drawn <see cref="World.FieldCubes"/> node).</item>
/// </list>
/// </summary>
public partial class LiveSession
{
    async Task CubeRotateStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check, Action<int, int, float> rememberPlaced)
    {
        if (step.StartsWith("cuberotate:verify:", StringComparison.Ordinal))
        {
            var p = step["cuberotate:verify:".Length..].Split(':');
            int key = int.Parse(p[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int wantItem = int.Parse(p[1], CultureInfo.InvariantCulture);
            float wantRot = float.Parse(p[2], CultureInfo.InvariantCulture);
            var cells = FieldCubeCells();
            await until(() => cells != null && cells.TryCubeItemAtKey(key, out var it) && it != null && it.ItemId == wantItem, 60 * 10);
            await frames(30);
            int gotItem = cells != null && cells.TryCubeItemAtKey(key, out var cur) && cur != null ? cur.ItemId : 0;
            float gotRot = float.NaN;
            cells?.TryRotation(key, out gotRot);
            var node = triggerField?.PlacedCubes?.NodeAt(key);
            float nodeYaw = node != null ? NormalizeDeg360(Mathf.RadToDeg(Mathf.Atan2(node.Transform.Basis.X.Y, node.Transform.Basis.X.X))) : float.NaN;
            GD.Print($"live: cuberotate verify cell 0x{key:x}: item {gotItem} (want {wantItem}), rot {gotRot:0.#} (want {wantRot:0.#}), nodeYaw {nodeYaw:0.#}");
            check($"{step}: relog restored item {gotItem} (want {wantItem}) rot {gotRot:0.#} (want {wantRot:0.#}) nodeYaw {nodeYaw:0.#}",
                gotItem == wantItem && MathF.Abs(gotRot - wantRot) < 0.01f && AngleDiffDeg(nodeYaw, wantRot) < 1f);
            shot("cuberotate_relog.png");
            return;
        }

        var a = step["cuberotate:".Length..].Split(':');
        bool autoItem = a[0] == "auto";
        int itemId = autoItem ? 0 : int.Parse(a[0], CultureInfo.InvariantCulture);
        int count = a.Length > 1 ? int.Parse(a[1], CultureInfo.InvariantCulture) : 9;
        if (autoItem)
        {
            if (!SendCraftModeStart(0)) GD.Print($"live: {step}: SendCraftModeStart(0) refused");
            await until(() => CubeCraft.InCubeMode && CubeCraft.Guide != null && PaletteHotKey != null
                && hud.CubePaletteReadyScripted && CubeCraft.Current is { Mode: 0, RequestPending: false, Item.ItemId: > 0 }, 60 * 15);
            await frames(30);
            itemId = CubeCraft.Current?.Item?.ItemId ?? 0;
            check($"{step}: auto build mode ready (mode {CubeCraft.Current?.Mode}, item {itemId})",
                CubeCraft.InCubeMode && CubeCraft.Current is { Mode: 0 } && itemId > 0);
            if (!CubeCraft.InCubeMode || itemId == 0) return;
        }
        else if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        var map = FieldCubeCells();
        var guide = CubeCraft.Guide;
        var turnLayer = triggerField?.PlacedCubes;
        if (map == null || guide == null || turnLayer == null || player == null || !IsInstanceValid(player))
        {
            check($"{step}: cube map, guide, and FieldCubes ready", false);
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
            return;
        }

        var g = player.GlobalPosition;
        var f = -player.GlobalTransform.Basis.Z;
        var (cx, cy, cz) = Ms2.Ui.CubeCell.Of(new System.Numerics.Vector3(g.X, -g.Z, g.Y)
            + new System.Numerics.Vector3(f.X, -f.Z, 0) * Ms2.Ui.CubeCell.Size * 2 + new System.Numerics.Vector3(0, 0, 10));
        while (map.HasCubeAtKey(Ms2.Ui.CubeCell.Key(cx, cy, cz)) && cz < 30) cz++;
        int cellKey = Ms2.Ui.CubeCell.Key(cx, cy, cz);
        guide.Position = new System.Numerics.Vector3(cx * Ms2.Ui.CubeCell.Size, cy * Ms2.Ui.CubeCell.Size, cz * Ms2.Ui.CubeCell.Size + 210f);
        await frames(10);

        if (!await ConfirmBuildItemBeforePlace(step, "place", itemId, hud, until, check))
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
            return;
        }
        var placed = ConfirmPlacement();
        await until(() => map.TryCubeItemAtKey(cellKey, out var it) && it?.ItemId == itemId, 60 * 5);
        await frames(20);
        check($"{step}: placed item {itemId} at 0x{cellKey:x} ({placed})", placed == Ms2.Ui.CubeCraftState.PlacementStop.Send && map.TryCubeItemAtKey(cellKey, out var pi) && pi?.ItemId == itemId);
        if (placed != Ms2.Ui.CubeCraftState.PlacementStop.Send || !map.HasCubeAtKey(cellKey))
        {
            SendCraftModeOff();
            await until(() => !CubeCraft.InCubeMode, 60 * 5);
            return;
        }

        map.TryRotation(cellKey, out float curRot);
        GD.Print($"live: cuberotate start cell 0x{cellKey:x} item {itemId} rot {curRot:0.#}");
        shot("cuberotate_p0.png");

        bool wrapShot = false;
        bool midTurnBlockedChecked = false;
        for (int press = 1; press <= count; press++)
        {
            float rBefore = curRot;
            float turnFrom = float.NaN;
            bool turnStarted = false;
            void OnTurn(Ms2.Ui.CubeChange c)
            {
                if (c.Kind == Ms2.Ui.CubeChangeKind.Rotated && c.Key == cellKey)
                    turnStarted = turnLayer.TurningScripted(cellKey, out turnFrom);
            }
            map.Changed += OnTurn;
            var rs = CubeRotate();
            var tweenSeen = new List<float>();
            var nodeSeen = new List<float>();
            bool sawMidTurnBlock = false;
            await until(() =>
            {
                if (turnLayer.TurningScripted(cellKey, out float d))
                {
                    if (!midTurnBlockedChecked)
                    {
                        var midStop = CubeRotate();
                        sawMidTurnBlock = midStop == Ms2.Ui.CubeCraftState.EditStop.Turning;
                        midTurnBlockedChecked = true;
                        GD.Print($"live: cuberotate press {press}: mid-turn CubeRotate returned {midStop}");
                    }
                    tweenSeen.Add(d);
                    var n = turnLayer.NodeAt(cellKey);
                    float ny = n != null ? NormalizeDeg360(Mathf.RadToDeg(Mathf.Atan2(n.Transform.Basis.X.Y, n.Transform.Basis.X.X))) : float.NaN;
                    nodeSeen.Add(ny);
                    if (!wrapShot && rBefore == 0f && tweenSeen.Count == 2)
                    {
                        wrapShot = true;
                        shot("cuberotate_wrap_mid.png");
                    }
                }
                return map.TryRotation(cellKey, out float r) && r != rBefore && !turnLayer.IsTurning(cellKey);
            }, 60 * 5);
            map.Changed -= OnTurn;
            map.TryRotation(cellKey, out float rAfter);
            float expectAfter = (rBefore + 270f) % 360f;
            float expectFrom = Ms2.Ui.CubeTurns.StartDegrees(rBefore, rAfter);
            bool monotonicCw = turnStarted && MathF.Abs(turnFrom - expectFrom) < 0.01f && expectFrom - rAfter > 0f;
            float last = turnFrom;
            bool nodesMatch = true;
            for (int i = 0; i < tweenSeen.Count; i++)
            {
                float d = tweenSeen[i];
                if (d > last + 1e-3f || d < rAfter - 1e-3f || d > turnFrom + 1e-3f) monotonicCw = false;
                if (float.IsNaN(nodeSeen[i]) || AngleDiffDeg(nodeSeen[i], d) > 1.5f) nodesMatch = false;
                last = d;
            }
            var endNode = turnLayer.NodeAt(cellKey);
            float endNodeYaw = endNode != null ? NormalizeDeg360(Mathf.RadToDeg(Mathf.Atan2(endNode.Transform.Basis.X.Y, endNode.Transform.Basis.X.X))) : float.NaN;
            GD.Print($"live: cuberotate press {press}/{count}: {rBefore:0.#} -> {rAfter:0.#} (start {turnFrom:0.#}, expectStart {expectFrom:0.#}), "
                + $"{tweenSeen.Count} frames tween=[{string.Join(", ", tweenSeen.ConvertAll(d => d.ToString("0.#", CultureInfo.InvariantCulture)))}] "
                + $"node=[{string.Join(", ", nodeSeen.ConvertAll(d => d.ToString("0.#", CultureInfo.InvariantCulture)))}] endNode={endNodeYaw:0.#}");
            check($"{step}: press {press} ({rBefore:0.#}->{rAfter:0.#}) clockwise from {turnFrom:0.#} ({tweenSeen.Count} frames, node matches {nodesMatch}, end {endNodeYaw:0.#})",
                rs == Ms2.Ui.CubeCraftState.EditStop.Send && MathF.Abs(rAfter - expectAfter) < 0.01f && monotonicCw && nodesMatch && AngleDiffDeg(endNodeYaw, rAfter) < 1f);
            if (sawMidTurnBlock || (midTurnBlockedChecked && press == 1))
                check($"{step}: mid-turn press refused with EditStop.Turning", sawMidTurnBlock);
            if (press <= 5) shot($"cuberotate_p{press}.png");
            curRot = rAfter;
            await frames(10);
        }

        rememberPlaced(cellKey, itemId, curRot);
        GD.Print($"live: cuberotate stored key=0x{cellKey:x} item={itemId} rot={curRot:0.#}");
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 10);
        await frames(30);
    }

    static float NormalizeDeg360(float deg)
    {
        float d = deg % 360f;
        return d < 0f ? d + 360f : d;
    }

    static float AngleDiffDeg(float a, float b)
    {
        float d = MathF.Abs(NormalizeDeg360(a) - NormalizeDeg360(b));
        return d > 180f ? 360f - d : d;
    }
}
#endif
