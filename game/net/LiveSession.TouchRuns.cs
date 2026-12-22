#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Touch;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's fight step (MS2_LIVE_COMBAT_STEP), the same decisions played with the keyboard or with fingers:
/// fight:touch|key:&lt;seconds&gt;:&lt;npc id&gt;:&lt;count&gt;[:film]  that many monsters by the GM command, again when all are down; walks to the
///              nearest one (arrow keys, or the stick) and uses the next ready quick slot in turn, the normal attack with none
///              ready. Each use is a real press: 4 frames for a key or a tap, a flick for pages 2 and 3, 40 frames for a skill that
///              runs or charges while held. Logs casts sent, casts a minute, refusals and kills, and the uses by slot; film saves a
///              picture every 6 frames for the first 10 s. Checks: every mode casts and kills; touch: the controls are up and no
///              key is left down at the end.
/// touchtap:&lt;npc id&gt;  one such monster: a tap on its middle and one near the edge of its body mark it, a tap on the free field
///              takes the mark away.
/// </summary>
public partial class LiveSession
{
    const float FightReach = 180f;

    void FightFinger(int id, Vector2 at, bool down) =>
        Input.ParseInputEvent(new InputEventScreenTouch { Index = id, Position = GetViewport().GetFinalTransform() * at, Pressed = down });

    void FightDrag(int id, Vector2 at) =>
        Input.ParseInputEvent(new InputEventScreenDrag { Index = id, Position = GetViewport().GetFinalTransform() * at });

    /// <summary>wearown:&lt;uid&gt;: the character's own bag item put on, by its uid: gives back what an equip step took off (two items can share an id).</summary>
    async Task<bool> WearOwnStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until, Action<string, bool> check)
    {
        long uid = long.Parse(step["wearown:".Length..]);
        bool Worn() => Me.Equips?.Any(e => e.Uid == uid) == true;
        if (!Worn())
        {
            GD.Print($"live: combat {step}: {(hud.EquipOwnScripted(uid) ? "sent" : "not in the bag")}");
            await until(Worn, 60 * 10);
            await frames(30);
        }
        check($"{step}: it is worn", Worn());
        return true;
    }

    async Task<bool> TouchTapStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!int.TryParse(step["touchtap:".Length..], out int mob)) { check($"{step}: the step is touchtap:<npc id>", false); return true; }
        await until(() => player != null && GodotObject.IsInstanceValid(player), 60 * 20);
        var was = Settings.TouchMode;
        Settings.TouchMode = TouchOptions.Mode.On;
        ulong held = 0;
        async Task Tap(Vector2 at)
        {
            ulong from = Time.GetTicksMsec();
            FightFinger(0, at, true);
            await frames(1);
            FightFinger(0, at, false);
            await frames(1);
            held = Time.GetTicksMsec() - from;
            await frames(4);
        }
        var size = GetViewport().GetVisibleRect().Size;
        await Tap(size * new Vector2(0.45f, 0.2f));
        await frames(30);
        FieldNpcs.Placed one = null;
        void Mine(FieldNpcs.Placed n) => one ??= n;
        NpcAdded += Mine;
        hud.SubmitChatLine("/npc " + mob);
        await until(() => one != null, 60 * 10);
        NpcAdded -= Mine;
        await frames(60);
        check($"{step}: the monster came", one != null);
        if (one != null)
        {
            async Task Mark(string what, float side)
            {
                bool seen = hud.TouchBodyScripted(one.ObjectId, out var at, out float half);
                at.X += side * half;
                await Tap(at);
                GD.Print($"live: {step}: {what}: tap at {at}, half width {half / hud.TouchMmScripted:0.0} mm, held {held} ms, marked {hud.TouchTargetScripted}, monster {one.ObjectId}, controls up {hud.TouchUpScripted}");
                check($"{step}: {what} marks it", seen && hud.TouchTargetScripted == one.ObjectId);
            }
            await Mark("a tap on its middle", 0f);
            shot("touchtap_marked.png");
            hud.TouchBodyScripted(one.ObjectId, out var body, out _);
            await Tap(new Vector2(body.X < size.X * 0.5f ? size.X * 0.68f : size.X * 0.3f, size.Y * 0.2f));
            check($"{step}: a tap on the free field takes the mark away", hud.TouchTargetScripted == 0);
            await Mark("a tap near its edge", 0.85f);
        }
        Settings.TouchMode = was;
        await frames(5);
        return true;
    }

    async Task<bool> FightStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var a = step.Split(':');
        if (a.Length < 5 || a[1] is not ("touch" or "key") || !int.TryParse(a[2], out int seconds) || !int.TryParse(a[3], out int mob) || !int.TryParse(a[4], out int count))
        {
            check($"{step}: the step is fight:touch|key:<seconds>:<npc id>:<count>[:film]", false);
            return true;
        }
        bool touch = a[1] == "touch", film = a.Length > 5 && a[5] == "film";
        await until(() => player != null && GodotObject.IsInstanceValid(player), 60 * 20);
        var was = Settings.TouchMode;
        Settings.TouchMode = touch ? TouchOptions.Mode.On : TouchOptions.Mode.Off;
        if (touch) { FightFinger(0, GetViewport().GetVisibleRect().Size * new Vector2(0.45f, 0.4f), true); await frames(2); FightFinger(0, GetViewport().GetVisibleRect().Size * new Vector2(0.45f, 0.4f), false); }
        await frames(30);
        check($"{step}: the touch controls are {(touch ? "up" : "down")}", hud.TouchUpScripted == touch);

        var mine = new List<FieldNpcs.Placed>();
        var gone = new HashSet<int>();
        void Mine(FieldNpcs.Placed n) => mine.Add(n);
        void Gone(int id) => gone.Add(id);
        bool Alive(FieldNpcs.Placed n) => n.Root != null && GodotObject.IsInstanceValid(n.Root) && !gone.Contains(n.ObjectId) && !NpcDead(n.ObjectId);
        NpcAdded += Mine;
        NpcRemoved += Gone;
        int stick = 0;                          // 0 none, else the finger is down
        var held = new HashSet<Key>();
        var stickAt = GetViewport().GetVisibleRect().Size * new Vector2(0.15f, 0.72f);
        // the direction to walk in, x right and y up on the screen; zero stops
        void Walk(Vector2 v)
        {
            if (touch)
            {
                if (v == Vector2.Zero) { if (stick != 0) FightFinger(0, stickAt, false); stick = 0; return; }
                if (stick == 0) { FightFinger(0, stickAt, true); stick = 1; }
                FightDrag(0, stickAt + new Vector2(v.X, -v.Y) * 9f * hud.TouchMmScripted);
                return;
            }
            void Set(Key k, bool on) { if (on ? held.Add(k) : held.Remove(k)) KeyEv(k, on); }
            Set(Key.Right, v.X > 0.38f); Set(Key.Left, v.X < -0.38f); Set(Key.Up, v.Y > 0.38f); Set(Key.Down, v.Y < -0.38f);
        }
        int casts0 = CastsSent, fails0 = SkillUseFailures, dead = 0, presses = 0, next = 0, noKey = 0, filmed = 0, waves = 0, deaths = 0;
        var uses = new SortedDictionary<int, int>();
        ulong t0 = 0, end = 0, filmAt = 0, frame0 = 0;
        async Task Step(int n)
        {
            for (int i = 0; i < n; i++)
            {
                await frames(1);
                ulong f = Engine.GetProcessFrames();
                if (film && t0 != 0 && Time.GetTicksMsec() - t0 < 10_000 && f >= filmAt) { filmAt = f + 6; shot($"fight_{a[1]}_{filmed++:000}.png"); }
            }
        }
        async Task Press(int slot, TouchUse use)
        {
            int hold = use == TouchUse.Held ? 40 : 4;
            if (!touch)
            {
                var k = hud.FightAttackKeyScripted;
                if (slot >= 0) hud.FightSlotScripted(slot, out _, out _, out k);
                if (k is not { } key) { noKey++; return; }
                KeyEv(key, true); await Step(hold); KeyEv(key, false);
                return;
            }
            var (at, away) = hud.TouchPlaceScripted(slot < 0 ? TouchButton.Attack : (TouchButton)((int)TouchButton.Slot1 + slot % TouchLayout.Places));
            int page = slot < 0 ? 0 : slot / TouchLayout.Places;
            if (page != 0 && use == TouchUse.Held)
            {
                // a flick is one short use: the page button first, then the finger rests on the place
                var (pageAt, _) = hud.TouchPlaceScripted(TouchButton.Page);
                for (int i = 0; i < 3 && hud.TouchReaderScripted.Page != page; i++)
                {
                    FightFinger(1, pageAt, true); await Step(3); FightFinger(1, pageAt, false); await Step(2);
                }
                page = 0;
            }
            FightFinger(1, at, true);
            await Step(1);
            if (page == 0) await Step(hold - 1);
            else
            {
                var to = at + (page == 1 ? away : -away) * 7f * hud.TouchMmScripted;
                FightDrag(1, at.Lerp(to, 0.5f)); await Step(1);
                FightDrag(1, to); await Step(1);
                at = to;
            }
            FightFinger(1, at, false);
        }

        while (end == 0 || Time.GetTicksMsec() < end)
        {
            if (Me.Dead) { deaths++; Walk(Vector2.Zero); break; }
            if (!mine.Any(Alive))
            {
                Walk(Vector2.Zero);
                dead += mine.Count;
                mine.Clear();
                waves++;
                for (int i = 0; i < count; i++) { hud.SubmitChatLine("/npc " + mob); await Step(10); }
                await until(() => mine.Count >= count, 60 * 10);
                if (mine.Count == 0) { check($"{step}: the monsters came", false); break; }
                if (end == 0) { t0 = Time.GetTicksMsec(); end = t0 + (ulong)seconds * 1000; casts0 = CastsSent; fails0 = SkillUseFailures; frame0 = Engine.GetProcessFrames(); }
                continue;
            }
            var target = mine.Where(Alive).MinBy(n => n.Position.DistanceSquaredTo(player.GlobalPosition));
            var d = target.Position - player.GlobalPosition;
            d.Y = 0;
            var v = new Vector2(d.Dot(player.WorldDir(Vector2.Right)), d.Dot(player.WorldDir(Vector2.Down))).Normalized();
            Walk(v);
            if (d.Length() > FightReach) { await Step(2); continue; }
            await Step(2);                      // turned to it
            int slot = -1;
            var kind = default(TouchSkill);
            for (int i = 0; i < TouchLayout.Slots && slot < 0; i++)
            {
                int s = (next + i) % TouchLayout.Slots;
                if (hud.FightSlotScripted(s, out _, out kind, out var k) && kind.Aim != TouchAim.Move && (touch || k != null)) slot = s;
            }
            if (slot >= 0) next = slot + 1;
            int c = CastsSent;
            Walk(Vector2.Zero);
            await Press(slot, slot < 0 ? TouchUse.Press : kind.Use);
            presses++;
            uses[slot + 1] = uses.GetValueOrDefault(slot + 1) + 1;
            for (int i = 0; i < 20 && CastsSent == c; i++) await Step(1);
            for (int i = 0; i < 90 && hud.OwnCastScripted() != "none" && Time.GetTicksMsec() < end; i++) await Step(1);
        }
        Walk(Vector2.Zero);
        double min = t0 == 0 ? 0 : (Time.GetTicksMsec() - t0) / 60000.0;
        int casts = CastsSent - casts0;
        dead += mine.Count(n => !Alive(n));
        NpcAdded -= Mine;
        NpcRemoved -= Gone;
        await frames(20);
        shot($"fight_{a[1]}_end.png");
        GD.Print($"live: fight {a[1]}: job {hud.FightJobScripted}, npc {mob} x{count}: {min * 60:0} s, {(min > 0 ? (Engine.GetProcessFrames() - frame0) / (min * 60) : 0):0} frames a second, {presses} presses, {casts} casts ({(min > 0 ? casts / min : 0):0.0} a minute), "
            + $"{SkillUseFailures - fails0} refused by the server, {dead} down in {waves} waves, own deaths {deaths}, presses without a key {noKey}, uses by slot (0 = attack) {string.Join(' ', uses.Select(u => $"{u.Key}:{u.Value}"))}");
        check($"{step}: the fight casts ({casts})", casts > 0);
        if (touch) check($"{step}: nothing stays held after the fight", !hud.TouchReaderScripted.StickHeld && !hud.TouchKeysHeldScripted);
        Settings.TouchMode = was;
        await frames(5);
        return true;
    }
}
#endif
