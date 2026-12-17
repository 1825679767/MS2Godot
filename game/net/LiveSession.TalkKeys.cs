#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's talk key step (MS2_LIVE_COMBAT_STEP): talkkeys:&lt;npc id&gt;:&lt;digit|hold|job|fade&gt; (npc id 0: the field's first npc with a job script beside its talk) puts the own pc in front of
/// the field's npc of that id, opens the talk with the action key and logs the milliseconds from the key to the talk's loaded
/// movie. digit: on a page with choices, once its script, page and choices have held for half a second and then stayed put
/// for one more second with no key (a late server echo would move them on its own), the number key of the first choice goes
/// through the engine's input (the HUD's key read) and the page after it is logged and shot. fade: the talk's own screen fade
/// layer runs a mask_black fadeout, is shot, and must cover the whole stage. hold: the action key is held down through the talk's pages for up to
/// 20 seconds (fast talk walks plain pages and stops at the next choice, reward or the last page) and every page shown is
/// logged with its time.
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> TalkKeysStep(string step, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("talkkeys:")) return false;
        var a = step.Split(':');
        int id = int.Parse(a[1]);
        string how = a.Length > 2 ? a[2] : "digit";
        var tfc = player?.GetTree().GetFirstNodeInGroup(Ms2Godot.World.FieldContents.Group) as Ms2Godot.World.FieldContents;
        // id 0: the field's npcs in turn (job scripts first) until one opens on a page with choices
        bool Wanted(Ms2Godot.World.FieldNpcs.Placed x) => x.Root != null && GodotObject.IsInstanceValid(x.Root) && x.Root.Visible && (id == 0 || x.Row.Id == id);
        await until(() => TalkNpcs.Any(Wanted), 60 * 30);
        // a shop or bank npc opens its window, not a talk; id 0 takes only npcs whose script has a choice or a select list
        int Rank(Ms2Godot.World.FieldNpcs.Placed x) => tfc?.Talk?.ScriptTable.Find(x.Row.Id) is not { } d ? 3
            : d.Scripts.Any(sc => sc.Kind == "job") ? 0 : d.Scripts.Any(sc => sc.Kind == "select") ? 1
            : d.Scripts.Any(sc => sc.Contents.Any(c => c.Distractors.Count > 0)) ? 2 : 3;
        var tries = TalkNpcs.Where(Wanted).Where(x => id != 0 || Rank(x) < 3).OrderBy(Rank)
            .Take(id == 0 ? 8 : 1).ToList();
        if (id == 0) GD.Print($"live: talkkeys candidates {string.Join(" ", tries.Select(x => $"{x.Row.Id}:{Rank(x)}"))}");
        check($"{step}: the npc in the field", tries.Count > 0);
        if (tries.Count == 0 || tfc?.Talk == null || player == null || !GodotObject.IsInstanceValid(player)) return true;
        var talk = tfc.Talk;
        bool opened = false;
        foreach (var n in tries)
        {
            bool found = false;
            for (int t = 0; t < 8 && !found; t++)
            {
                double y = n.Root.Rotation.Y + t * Math.PI / 4;
                var side = new Vector3((float)Math.Sin(y), 0, (float)Math.Cos(y));
                player.GlobalPosition = n.Position + side * 110 + new Vector3(0, 20, 0);
                player.Velocity = Vector3.Zero;
                player.Face(-side);
                await frames(30);
                found = talk.FindTalkable() == n;
            }
            if (!found) continue;
            // the put is no move: without a sync the server would range the talk from the pc's old point
            player.ForceSyncStep(); player.FlushStateSync();
            await frames(10);
            ulong t0 = Time.GetTicksUsec();
            talk.ActionKey();
            await until(() => talk.CinematicLoaded, 60 * 8);
            double openMs = (Time.GetTicksUsec() - t0) / 1000.0;
            GD.Print($"live: talkkeys {n.Row.Id}: open {openMs:0} ms (key to loaded movie), script {talk.ScriptId}, page {talk.Page}, choices [{string.Join(" | ", talk.ShownChoices)}]");
            if (!talk.CinematicLoaded) continue;
            await frames(30);
            // a function or job npc's select list comes after the movie
            if (how == "digit") await until(() => talk.ShownChoices.Count > 0 || !talk.Open, 60 * 3);
            // a choice on a later page (11004326: script 10 page 2): Space taps through the plain pages before it
            for (int k = 0; how == "digit" && k < 4 && talk.Open && talk.ShownChoices.Count == 0; k++)
            {
                Press(Godot.Key.Space, true); await frames(2); Press(Godot.Key.Space, false);
                await until(() => talk.ShownChoices.Count > 0 || !talk.Open, 60 * 2);
                GD.Print($"live: talkkeys {n.Row.Id}: Space to script {talk.ScriptId} page {talk.Page}, choices [{string.Join(" | ", talk.ShownChoices)}]");
            }
            if (how == "digit" && id == 0 && talk.ShownChoices.Count == 0)
            {
                talk.End();
                await until(() => !talk.Open, 60 * 5);
                await frames(30);
                continue;
            }
            id = n.Row.Id; opened = true;
            break;
        }
        check($"{step}: the talk opened", opened);
        if (!opened) return true;
        shot($"talkkeys_{id}_{how}_open.png");
        if (how == "digit")
        {
            string State() => $"{talk.Open} {talk.ScriptId} {talk.Page} {string.Join("|", talk.ShownChoices)}";
            // the page shown ahead of the server's echo: wait until script, page and choices hold for 30 frames (5 s at most)
            string held = State();
            for (int f = 0, same = 0; f < 60 * 5 && same < 30; f++)
            {
                await frames(1);
                string now = State();
                same = now == held ? same + 1 : 0;
                held = now;
            }
            int script = talk.ScriptId, page = talk.Page, choices = talk.ShownChoices.Count;
            check($"{step}: the first page has choices", choices > 0);
            // control: with no key the page stays put, so a change after key 1 is the key's
            await frames(60);
            check($"{step}: the page settled before key 1 ({held} -> {State()})", State() == held);
            Press(Godot.Key.Key1, true);
            await frames(2);
            Press(Godot.Key.Key1, false);
            await frames(60);
            GD.Print($"live: talkkeys {id}: after key 1: open {talk.Open}, script {script} -> {talk.ScriptId}, page {page} -> {talk.Page}, choices [{string.Join(" | ", talk.ShownChoices)}]");
            shot($"talkkeys_{id}_digit_after.png");
            check($"{step}: key 1 picked the first choice", !talk.Open || talk.ScriptId != script || talk.Page != page);
        }
        else if (how == "fade")
        {
            // the page's screen fade as a content's screenEffect drives it (TalkCinematicScreenEffect.setData), on the live window
            var host = talk.Cinematic?.Host;
            var fx = host?.Get(host.Get(host.Entity, "m_container"), "m_screenEffect") as Ms2.Avm2.Flash.AsDisplayObject;
            check($"{step}: the talk has its fade layer", fx != null);
            if (fx != null)
            {
                host.Invoke(fx, "setData", host.Obj(("movie", "mask_black"), ("action", "fadeout"), ("value", (uint)500)));
                await frames(90);
                var b = fx.GetBounds(null);
                double sw = host.Player.StageW, sh = host.Player.StageH;
                var vp = player.GetViewport().GetVisibleRect().Size;
                GD.Print($"live: talkkeys {id}: fade bounds {b} on stage {sw}x{sh}, viewport {vp.X}x{vp.Y}");
                shot($"talkkeys_{id}_fade.png");
                check($"{step}: the fade covers the stage", b.X <= 1.5 && b.Y <= 1.5 && b.X + b.W >= sw - 1.5 && b.Y + b.H >= sh - 1.5);
            }
        }
        else if (how == "job")
        {
            // the JobChangeDialog talk action (uitalkcinematic.cpp:1123) run through the talk dialog queue while the talk is up
            string job = a.Length > 3 ? a[3] : "10";
            bool queued = TalkDialogs.Dispatch("JobChangeDialog", job);
            static Ms2.Ui.UiController Dialog() => Ms2Godot.Ui.MovieDialog.Live.FirstOrDefault(c => c.TypeName == "JobChangeDialog" && !c.IsClosed);
            await until(() => Dialog() != null, 60 * 10);
            await frames(90);
            check($"{step}: the job change dialog opened (dispatched {queued})", Dialog() != null);
            shot($"talkkeys_{id}_job.png");
            Dialog()?.Close();
            await frames(30);
        }
        else
        {
            int last = talk.Page, lastScript = talk.ScriptId;
            ulong t0 = Time.GetTicksUsec();
            Press(Godot.Key.Space, true);
            double still = 0;
            for (int f = 0; f < 60 * 20 && talk.Open; f++)
            {
                await frames(1);
                double ms = (Time.GetTicksUsec() - t0) / 1000.0;
                if (talk.Page != last || talk.ScriptId != lastScript)
                {
                    last = talk.Page; lastScript = talk.ScriptId; still = ms;
                    GD.Print($"live: talkkeys {id}: hold {ms:0} ms: script {talk.ScriptId} page {talk.Page}, choices {talk.ShownChoices.Count}");
                }
                else if (ms - still > 3000) break;     // 3 s on one page while held: the hold stopped there
            }
            GD.Print($"live: talkkeys {id}: hold stopped at script {talk.ScriptId} page {talk.Page} (open {talk.Open}, choices {talk.ShownChoices.Count}), {(Time.GetTicksUsec() - t0) / 1000.0:0} ms");
            shot($"talkkeys_{id}_hold_stop.png");
            Press(Godot.Key.Space, false);
            await frames(10);
        }
        if (talk.Open) talk.End();
        await until(() => !talk.Open, 60 * 5);
        return true;

        static void Press(Godot.Key k, bool down) =>
            Input.ParseInputEvent(new InputEventKey { Keycode = k, PhysicalKeycode = k, Pressed = down });
    }
}
#endif
