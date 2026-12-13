#if MS2_TESTHOOKS
using System;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// Live harness for the own pc in the build mode:
/// cubeface:item  the build mode with the item: the pc's sequence is UGC_CRAFT_IDLE (Ugc_Build_A, StateIdle sub 9) and its
///             record's sub state is 9; the guide moved right, forward and left with the arrow keys turns the pc toward it
///             (CConstructionGuideObject::vfunc_53's LookAtPoint each tick); off: the plain idle and sub 1 again.
/// </summary>
public partial class LiveSession
{
    async Task CubeFaceStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int itemId = int.Parse(step["cubeface:".Length..]);
        for (int i = 0; i < 4 && hud.ShownBoxScripted() is { } box; i++) { hud.BagBoxAnswerScripted(box, 0, box.Extra ?? ""); await frames(15); }
        hud.CloseAllDialogsScripted(); await frames(20);
        if (!await EnterBuildModeWithItem(step, itemId, hud, frames, until, check)) return;
        await until(() => CubeCraft.Guide is { RiseSpeed: 0f }, 60 * 5);
        await frames(40);
        if (player == null || !IsInstanceValid(player) || CubeCraft.Guide == null) { check($"{step}: pc and guide", false); return; }
        int n = 0;
        string build = player.Anims?.Name(Movement.ActionAnims.Act.UgcCraftIdle);
        float Off()
        {
            var gp = player.GlobalPosition;
            var at = new System.Numerics.Vector3(gp.X, -gp.Z, gp.Y);
            if (CubeCraft.Guide is not { } g || Ms2.Ui.Guide.TriggerGuide.LookAtYawDeg(at, g.Position) is not { } want) return float.NaN;
            return MathF.Abs(Mathf.Wrap(want - player.FacingRotZ, -180f, 180f));
        }
        void Log(string phase) => GD.Print($"live: cubeface {step}: {phase}: sequence '{player.CurrentAnim}', state {player.State}, sub {player.MoveSubStateId}, facing {player.FacingRotZ:0.0}, off the guide {Off():0.0}, guide {CubeCraft.Guide?.Position}");
        async Task Hold(Key key, int count)
        {
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
            await frames(count);
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
            await frames(40);
        }

        Log("in");
        shot($"cubeface_{n++}_in.png");
        check($"{step}: mode 1 plays UGC_CRAFT_IDLE ('{player.CurrentAnim}', the table's '{build}')", build != null && player.CurrentAnim == build);
        check($"{step}: mode 1 idle record sub state 9 ({player.MoveSubStateId})", player.MoveSubStateId == 9);
        // the craft's gear (FUN_1410ad780, cubecraft_2.cpp:826-865): the safety cap, in mode 1 the two light sticks
        var gear = CraftGearOf(CubeCraft);
        string Worn() => $"cap {Built(Ms2.Net.Packets.EquipSlot.CP)} left {Built(Ms2.Net.Packets.EquipSlot.LH)} right {Built(Ms2.Net.Packets.EquipSlot.RH)}";
        int Built(Ms2.Net.Packets.EquipSlot slot) => Look.PlayerLook.BuiltItem(player, slot);
        check($"{step}: mode 1 gear: the cap and both light sticks ({gear.Count} pieces, worn {Worn()})", gear.Count == 3
            && Built(Ms2.Net.Packets.EquipSlot.CP) == gear[0].Id && Built(Ms2.Net.Packets.EquipSlot.LH) == gear[1].Id && Built(Ms2.Net.Packets.EquipSlot.RH) == gear[2].Id);
        foreach (var (key, name) in new[] { (Key.Right, "right"), (Key.Up, "up"), (Key.Left, "left") })
        {
            var before = CubeCraft.Guide?.Position;
            await Hold(key, 45);
            Log(name);
            shot($"cubeface_{n++}_{name}.png");
            check($"{step}: {name}: the guide moved ({before} -> {CubeCraft.Guide?.Position})", CubeCraft.Guide != null && before != CubeCraft.Guide.Position);
            check($"{step}: {name}: the pc faces the guide (off {Off():0.0} deg)", Off() < 3f);
            check($"{step}: {name}: still UGC_CRAFT_IDLE ('{player.CurrentAnim}')", player.CurrentAnim == build);
        }
        SendCraftModeOff();
        await until(() => !CubeCraft.InCubeMode, 60 * 5); await frames(40);
        Log("off");
        shot($"cubeface_{n++}_off.png");
        check($"{step}: off: the plain idle ('{player.CurrentAnim}')", player.CurrentAnim != build);
        check($"{step}: off: idle record sub state 1 ({player.MoveSubStateId})", player.MoveSubStateId is 1 or 0xc);
        check($"{step}: off: the gear is off (worn {Worn()})", gear.Count == 3 && Built(Ms2.Net.Packets.EquipSlot.CP) != gear[0].Id
            && Built(Ms2.Net.Packets.EquipSlot.LH) != gear[1].Id && Built(Ms2.Net.Packets.EquipSlot.RH) != gear[2].Id);
    }
}
#endif
