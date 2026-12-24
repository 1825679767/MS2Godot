#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's steps for an own maid and for another builder's guide (among the housing steps). They run the paths a player takes.
/// maidpay:npc:salary[:days]  the maid of that npc on this field; its contract end moved nearer by days (default 24, the maid
///              dialog's debug button, a GM's), so its talk asks for the salary; the talk by the action key, then up to four picks
///              of the answer that names the salary (its digits); logs each page and its answers; checks: no reserved word is
///              left raw on a page, in an answer or in the maid's name, the salary goes from the mesos.
/// cubeguidewatch:s  each frame of s seconds, the place of the first other player's construction guide; logs a line per 0.1 s and
///              the steps' sizes and the fastest one (a stop steps back to its release record); checks: a guide came and it moved.
/// </summary>
public partial class LiveSession
{
    async Task MaidPayStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        var a = step.Split(':');
        int npcId = int.Parse(a[1]);
        string salary = a[2];
        int days = a.Length > 3 ? int.Parse(a[3]) : 24;
        await until(() => TalkNpcs.Any(x => x.Row?.Id == npcId && x.MaidUid != 0 && GodotObject.IsInstanceValid(x.Root)), 60 * 30);
        var npc = TalkNpcs.FirstOrDefault(x => x.Row?.Id == npcId && x.MaidUid != 0 && GodotObject.IsInstanceValid(x.Root));
        var talk = (player?.GetTree().GetFirstNodeInGroup(FieldContents.Group) as FieldContents)?.Talk;
        check($"{step}: the maid is in the field", npc != null && talk != null);
        if (npc == null || talk == null) return;
        Send(new MaidExpiryDebugRequest(npc.MaidUid, days * 86400L, 0));
        await frames(180);
        await until(() => talk.TalkIntervalElapsed, 60 * 5);
        double yaw = npc.Root.Rotation.Y;
        var front = new Vector3((float)Math.Sin(yaw), 0, (float)Math.Cos(yaw));
        player.GlobalPosition = npc.Position + front * 100 + new Vector3(0, 20, 0);
        player.Velocity = Vector3.Zero;
        player.Face(-front);
        await frames(30);
        long meso = Me.Meso;
        talk.ActionKey();
        await until(() => talk.CinematicLoaded, 60 * 5);
        await frames(180);
        check($"{step}: the talk opened", talk.CinematicLoaded);
        var raw = new List<string>();
        for (int i = 0; i < 5 && talk.CinematicLoaded; i++)
        {
            var answers = talk.ShownChoices.ToList();
            GD.Print($"live: maidpay page {i}: script {talk.ScriptId}, name '{talk.MaidNameOf(npc)}', text '{talk.ShownText}', answers [{string.Join(" | ", answers)}]");
            raw.AddRange(answers.Append(talk.ShownText).Append(talk.MaidNameOf(npc)).Where(t => t.Contains('$')));
            shot($"maidpay_{i}.png");
            int pick = answers.FindIndex(t => new string(t.Where(char.IsDigit).ToArray()).Contains(salary));
            if (pick < 0) break;
            string before = talk.ShownText;
            GD.Print($"live: maidpay page {i}: pick {pick}: {(talk.SelectForCheck(pick) ? "sent" : "refused")}");
            await until(() => talk.ShownText != before || !talk.CinematicLoaded, 60 * 10);
            await frames(180);
        }
        check($"{step}: no raw word [{string.Join(" | ", raw)}]", raw.Count == 0);
        check($"{step}: mesos {meso} -> {Me.Meso}", meso - Me.Meso == long.Parse(salary));
        if (talk.CinematicLoaded) talk.End();
        await until(() => !talk.CinematicLoaded, 60 * 5);
        await frames(60);
        shot("maidpay_after.png");
    }

    async Task GuideWatchStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string> shot, Action<string, bool> check)
    {
        double seconds = double.Parse(step["cubeguidewatch:".Length..], System.Globalization.CultureInfo.InvariantCulture);
        Ms2.Ui.CubeCraftState.ConstructionGuide First() => remote?.FirstGuideForCheck();
        await until(() => First() != null, 60 * 120);
        var guide = First();
        check($"{step}: another player's guide", guide != null);
        if (guide == null) return;
        var last = guide.Position;
        ulong t0 = Time.GetTicksUsec(), before = t0, line = t0;
        int moved = 0, n = 0;
        double way = 0, worst = 0;
        while ((Time.GetTicksUsec() - t0) / 1e6 < seconds && First() is { } g)
        {
            if (!ReferenceEquals(g, guide)) { guide = g; last = g.Position; }
            await frames(1);
            ulong now = Time.GetTicksUsec();
            double dt = (now - before) / 1e6;
            before = now;
            var at = guide.Position;
            double d = System.Numerics.Vector3.Distance(at, last);
            last = at;
            n++;
            if (d > 0.01) { moved++; way += d; worst = Math.Max(worst, d / Math.Max(dt, 1e-3)); }
            if (moved == 30) shot("cubeguidewatch.png");
            if (now - line < 100_000) continue;
            line = now;
            GD.Print($"live: cubeguidewatch {(now - t0) / 1e6:0.0} s: ({at.X:0},{at.Y:0},{at.Z:0}) turn {guide.Direction.Z:0}, input ({guide.MoveInput.X:0},{guide.MoveInput.Y:0}), step {d:0.0} in {dt * 1000:0} ms");
        }
        GD.Print($"live: cubeguidewatch: {n} frames, {moved} with a step, {way:0} units, fastest {worst:0} units/s");
        check($"{step}: the guide moved in {moved} of {n} frames over {way:0} units", moved > 20 && way > 100);
        shot("cubeguidewatch_end.png");
    }
}

public sealed partial class RemoteLayer
{
    /// <summary>For the live run's guide watch: the first other player's construction guide, null without one.</summary>
    internal Ms2.Ui.CubeCraftState.ConstructionGuide FirstGuideForCheck()
    {
        foreach (var r in users.Values)
            if (r.Cube.Guide is { } g) return g;
        return null;
    }
}
#endif
