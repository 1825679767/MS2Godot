#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's main bar steps (HarnessStep):
/// mainbar:native and mainbar:classic change the option "Original windows"; from the first of them on, each packet the session sends
/// is a log line, the periodic ones left out, so the same steps can be compared in both forms.
/// mainbar:actions does the same mouse and key actions at the same points of the screen in both forms and compares what they send:
/// a key, a click, a slot moved to an empty one and back, two slots exchanged, a slot dropped outside, a right click, the page
/// buttons and the row buttons.
/// mainbar:switch changes the form with the mouse on a slot, in a drag and with a button held: nothing may be sent for it.
/// </summary>
public partial class LiveSession
{
    const int Slots = Ms2.Ui.Hud.MainPlayerInfoController.SlotCount;
    bool mainBarLogged;

    static bool Periodic(IOutPacket p) =>
        p is UserSyncOut or StateChange or RequestTimeSync or ResponseClientTickSync or SyncWorldRequest;

    /// <summary>A packet as text that is the same for the same action: a cast without its tick, place and running number.</summary>
    static string MainBarLine(IOutPacket p) =>
        p.Op == Ms2.Net.Outbound.KeyTable ? p.ToString()
        : p.GetType().GetProperty("SkillId") is { } id ? $"{p.GetType().Name} {id.GetValue(p)}" : p.GetType().Name;

    async Task<bool> MainBarStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        async Task Form(bool classic)
        {
            hud.OriginalWindowsScripted(classic);
            await frames(90);           // the slots come up in about half a second
        }
        switch (step["mainbar:".Length..])
        {
            case "native" or "classic":
            {
                bool classic = step.EndsWith("classic", StringComparison.Ordinal);
                if (!mainBarLogged) SendTap += p => { if (!Periodic(p)) GD.Print($"live: mainbar[{(hud.MainBarNativeScripted ? "native" : "classic")}] sends {MainBarLine(p)}"); };
                mainBarLogged = true;
                await Form(classic);
                check($"{step}: the bar is that one", hud.MainBarNativeScripted != classic);
                shot($"mainbar_{(classic ? "classic" : "native")}.png");
                return true;
            }
            case var put when put.StartsWith("put:", StringComparison.Ordinal):      // put:<slot>:<skill>:<item>:<item uid>: an entry of the first page, as a drop writes it
            {
                var e = put.Split(':')[1..].Select(long.Parse).ToArray();
                var want = new QuickSlotEntry((int)e[1], (int)e[2], e[3]);
                Send(new KeyTableSetQuickSlotRequest(0, want.SkillId, want.ItemId, want.ItemUid, (int)e[0]));
                await until(() => hud.QuickSlotEntryScripted((int)e[0]) == want, 60 * 5);
                check($"{step}: the slot has it", hud.QuickSlotEntryScripted((int)e[0]) == want);
                return true;
            }
            case "actions": await MainBarActions(hud, Form, frames, until, shot, check); return true;
            case "switch": await MainBarSwitch(hud, Form, frames, shot, check); return true;
        }
        return false;
    }

    async Task MainBarActions(Ui.HudScene hud, Func<bool, Task> form, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        hud.CloseAllDialogsScripted();
        await form(false);
        var at = hud.MainBarPointsScripted();
        check("mainbar: the native bar has a place for each slot and button", at?.Length == Slots + 4);
        if (at?.Length != Slots + 4) return;
        var before = Enumerable.Range(0, Slots).Select(i => hud.QuickSlotShownSkill(i)).ToArray();
        int empty = hud.QuickSlotEmptyScripted();
        var usable = new List<int>();
        for (int i = 0; i < Slots; i++) if (hud.FightSlotScripted(i, out _, out _, out var k) && k != null) usable.Add(i);
        GD.Print($"live: mainbar: slots [{string.Join(' ', before)}], empty {empty}, can be used [{string.Join(' ', usable)}]; {hud.QuickBarLine()}");
        check("mainbar: an empty slot and two that can be used", empty >= 0 && usable.Count > 1);
        if (empty < 0 || usable.Count < 2) return;
        int a = usable[0], b = usable[1];
        short page = (short)(hud.QuickSlotPageScripted);
        var entries = Enumerable.Range(0, Slots).Select(i => hud.QuickSlotEntryScripted(i)).ToArray();

        var sent = new List<string>();
        void Tap(IOutPacket p)
        {
            if (p.Op == Ms2.Net.Outbound.KeyTable || p is SkillCastRequest) sent.Add(MainBarLine(p));
        }
        async Task Click(Vector2 p, bool right = false)
        {
            hud.SendMouseScripted(p, null, false); await frames(3);
            hud.SendMouseScripted(p, true, right); await frames(3);
            hud.SendMouseScripted(p, false, right); await frames(3);
        }
        async Task Drag(Vector2 from, Vector2 to)
        {
            hud.SendMouseScripted(from, null, false); await frames(3);
            hud.SendMouseScripted(from, true, false); await frames(3);
            for (int i = 1; i <= 8; i++) { hud.SendMouseScripted(from.Lerp(to, i / 8f), null, false); await frames(2); }
            hud.SendMouseScripted(to, false, false); await frames(3);
        }
        // the page as it was before, whatever the last action made of it
        async Task Restore()
        {
            if (hud.QuickSlotPageScripted != page) return;      // another page is shown: the next action goes back to this one
            for (int i = 0; i < Slots; i++)
                if (before[i] != 0 && hud.QuickSlotShownSkill(i) != before[i])
                {
                    Send(new KeyTableSetQuickSlotRequest(page, before[i], entries[i].ItemId, entries[i].ItemUid, i));
                    int slot = i;
                    await until(() => hud.QuickSlotShownSkill(slot) == before[slot], 60 * 5);
                }
        }
        async Task Free() { await until(() => hud.OwnCastScripted() == "none" && hud.FightSlotScripted(a, out _, out _, out _), 60 * 40); await frames(20); }

        hud.FightSlotScripted(a, out _, out _, out var key);
        var away = new Vector2(at[a].X, GetViewport().GetVisibleRect().Size.Y * 0.45f);
        var actions = new (string Name, Func<Task> Do)[]
        {
            ("key", async () => { KeyEv(key.Value, true); await frames(4); KeyEv(key.Value, false); }),
            ("click", () => Click(at[a])),
            ("to the empty slot", () => Drag(at[a], at[empty])),
            ("there and back", async () => { await Drag(at[a], at[empty]); await frames(45); await Drag(at[empty], at[a]); }),
            ("exchange", () => Drag(at[a], at[b])),
            ("exchange back", () => Drag(at[b], at[a])),
            ("onto itself", () => Drag(at[a], at[a] + new Vector2(8, 0))),
            ("the empty slot dragged", () => Drag(at[empty], at[b])),
            ("dropped outside", () => Drag(at[a], away)),
            ("right click", () => Click(at[a], true)),
            ("right click on the empty slot", () => Click(at[empty], true)),
            ("next page", () => Click(at[^1])),
            ("previous page", () => Click(at[^2])),
            ("skill row button", async () => { await Click(at[^4]); await frames(40); await Click(at[^4]); }),
            ("common row button", async () => { await Click(at[^3]); await frames(40); await Click(at[^3]); }),
        };
        var got = new Dictionary<string, string[]>();
        foreach (bool classic in new[] { false, true })
        {
            await form(classic);
            check($"mainbar: the {(classic ? "classic" : "native")} bar is up", hud.MainBarNativeScripted != classic);
            if (classic)
            {
                float off = Enumerable.Range(0, Slots).Select(i => hud.QuickSlotPointScripted(i) is { } p ? p.DistanceTo(at[i]) : 0).Max();
                check($"mainbar: the movie's slots are at the same points (off {off:0.0} px)", off < 6);
            }
            foreach (var (name, act) in actions)
            {
                await Free();
                hud.SendMouseScripted(away, null, false); await frames(5);
                sent.Clear();
                SendTap += Tap;
                await act();
                await frames(45);
                SendTap -= Tap;
                string now = string.Join(" + ", sent);
                string shown = string.Join(' ', Enumerable.Range(0, Slots).Select(i => hud.QuickSlotShownSkill(i)));
                if (!classic) got[name] = [now, shown];
                else
                {
                    GD.Print($"live: mainbar action {name}: native [{got[name][0]}], classic [{now}]");
                    check($"mainbar: {name}: the same packets", now == got[name][0]);
                    check($"mainbar: {name}: the same slots after it", shown == got[name][1]);
                }
                await Restore();
            }
            shot($"mainbar_actions_{(classic ? "classic" : "native")}.png");
        }
        await form(false);
    }

    async Task MainBarSwitch(Ui.HudScene hud, Func<bool, Task> form, Func<int, Task> frames, Action<string> shot, Action<string, bool> check)
    {
        await form(false);
        if (hud.MainBarPointsScripted() is not { Length: Slots + 4 } at) { check("mainbar: the native bar is up", false); return; }
        int slot = Enumerable.Range(0, Slots).FirstOrDefault(i => hud.QuickSlotShownSkill(i) != 0);
        var shown = Enumerable.Range(0, Slots).Select(i => hud.QuickSlotShownSkill(i)).ToArray();
        var away = new Vector2(at[slot].X, GetViewport().GetVisibleRect().Size.Y * 0.45f);
        foreach (bool classic in new[] { true, false })
            foreach (string how in new[] { "tooltip", "drag", "button" })
            {
                string name = $"mainbar: changed to {(classic ? "classic" : "native")} with a {how}";
                await form(!classic);
                var sent = new List<string>();
                void Tap(IOutPacket p) { if (p.Op == Ms2.Net.Outbound.KeyTable || p is SkillCastRequest) sent.Add(MainBarLine(p)); }
                var from = at[how == "button" ? Slots + 3 : slot];
                SendTap += Tap;
                hud.SendMouseScripted(from, null, false); await frames(how == "tooltip" ? 60 : 3);
                if (how != "tooltip") { hud.SendMouseScripted(from, true, false); await frames(3); }
                if (how == "drag")
                    for (int i = 1; i <= 8; i++) { hud.SendMouseScripted(from.Lerp(away, i / 8f), null, false); await frames(2); }
                shot($"mainbar_switch_{(classic ? "classic" : "native")}_{how}_0.png");
                await form(classic);
                shot($"mainbar_switch_{(classic ? "classic" : "native")}_{how}_1.png");
                if (how != "tooltip") hud.SendMouseScripted(how == "drag" ? away : from, false, false);
                await frames(5);
                hud.SendMouseScripted(away, null, false); await frames(40);
                SendTap -= Tap;
                shot($"mainbar_switch_{(classic ? "classic" : "native")}_{how}_2.png");
                check($"{name}: the bar is that one", hud.MainBarNativeScripted != classic);
                check($"{name}: nothing is sent [{string.Join(" + ", sent)}]", sent.Count == 0);
                check($"{name}: the slots stay", Enumerable.Range(0, Slots).All(i => hud.QuickSlotShownSkill(i) == shown[i]));
            }
        await form(false);
    }
}
#endif
