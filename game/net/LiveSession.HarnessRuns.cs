#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Net.Packets;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's own steps (MS2_LIVE_COMBAT_STEP, or among the field moves of MS2_LIVE_MOVES, see <see cref="HarnessSteps"/>).
/// Each runs a path the game itself has; no step changes how the game behaves.
/// place:x y z  the GM chat command /coord x y z --force: the server answers with the move-by-portal packet the client applies
///              for a server placed move; checks: the server's move came and the player stands at the point (a relative part,
///              ~ or ~N, is not checked).
/// sysshop:N[:close]  the game menu's system shop entry, ToggleShopTab(N) (SystemShopRequest 0x65); the second form is the same tab
///              asked again, which the client closes; checks: the shop window is open / closed.
/// displayimage:[name=]xml  the nearest display image interact object (of that name) is given the ranking answer xml (a comma or
///              pipe in it written %2C, %7C), the player is put at it and the action key pick shows the guild flag tooltip;
///              checks: the object, the tooltip shows.
/// labx:drop|pickup|trade|mail|shop|portal  the checks of a room that rewards nothing, see LiveSession.LabRuns.cs.
/// trigger:camera:id:on|off | trigger:cameras:id;id:end | trigger:actor:id:show|hide[:anim]  a Trigger packet of the field's trigger
///              object (id, or first of the kind) built as the server sends it and given to the packet handler (OnTrigger);
///              logs the camera effect state and the minimap trigger mark; checks: the event was applied.
///              trigger:summary:id:show|hide[:text id[:ms]] the Ui type's guide summary (a trigger's ShowGuideSummary / HideGuideSummary);
///              checks: the guide pane's summary panel is drawn (show) or not (hide).
/// dismantle:itemId  the item made by the GM item command when the bag has none, the dismantle dialog and the bag open, the item's slot right clicked (the add the dialog takes);
///              logs its red seal mark and the system notice (the chat line) the refusal shows; checks: a sealed item is refused
///              with the notice, an unsealed one is not. A shot.
/// breakrun:break:n | breakrun:donate:n  n pieces of equipment of rank 1 or 2 made by the GM item command, each right clicked in the bag into
///              the dismantle dialog (break: opened here, then a second round with one item of rank 4 and its question answered yes) or the open
///              donation dialog (donate: after its interact object), the bag closed, the dialog's button pressed; checks: they are listed, only
///              they leave the bag, the question comes for the rank 4 item only, every result row has its icon after the server's packets and
///              a while later. Shots.
/// guidesummary:shown|gone  the guide pane's summary panel is drawn or not now (whatever its frame); a shot.
/// </summary>
public partial class LiveSession
{
    /// <summary>The combat steps' quest log handler is on (CombatRun runs once per combat step list among the moves).</summary>
    bool combatQuestLogged;
    bool darkStreamWatched;   // the dswatch log hook once, though the moves run the combat steps more than once

    internal async Task<bool> HarnessStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (step.StartsWith("place:", StringComparison.Ordinal)) { await PlaceStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("sysshop:", StringComparison.Ordinal)) { await SysShopStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("displayimage:", StringComparison.Ordinal)) { await DisplayImageStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("trigger:", StringComparison.Ordinal)) { await TriggerStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("guidesummary:", StringComparison.Ordinal))
        {
            bool want = step == "guidesummary:shown";
            bool up = GuideSummaryDrawn(hud);
            GD.Print($"live: {step}: summary panel drawn {up}, field {FieldId}");
            check($"{step}: the guide summary panel is {(want ? "drawn" : "not drawn")}", up == want);
            shot($"guidesummary_{(want ? "shown" : "gone")}.png");
            return true;
        }
        if (step.StartsWith("dismantle:", StringComparison.Ordinal)) { await DismantleStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("breakrun:", StringComparison.Ordinal)) { await BreakRunStep(step, hud, frames, until, shot, check); return true; }
        if (step.StartsWith("labx:", StringComparison.Ordinal)) return await LabRefusalStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("chanx:", StringComparison.Ordinal)) return await ChannelStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("quickbar", StringComparison.Ordinal)) return QuickBarStep(step, hud, check);
        if (step.StartsWith("mainbar:", StringComparison.Ordinal)) return await MainBarStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("wearown:", StringComparison.Ordinal)) return await WearOwnStep(step, hud, frames, until, check);
        if (step.StartsWith("worngear:", StringComparison.Ordinal)) return await WornGearStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("guild:", StringComparison.Ordinal)) return await GuildStep(step, frames, until, shot, check);
        if (step.StartsWith("touchtap:", StringComparison.Ordinal)) return await TouchTapStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("fight:", StringComparison.Ordinal)) return await FightStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("feel:", StringComparison.Ordinal)) return await FeelStep(step, hud, frames, until, shot, check);
        if (step.StartsWith("cashpremium", StringComparison.Ordinal)) { await CashPremiumStep(step, hud, frames, until, shot, check); return true; }
        return false;
    }

    async Task PlaceStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        string arg = step["place:".Length..];
        string line = HarnessSteps.PlaceLine(arg);
        check($"{step}: the step is three map coordinates", line != null);
        if (line == null) return;
        await until(() => player != null && GodotObject.IsInstanceValid(player), 60 * 20);
        int moves = ServerMoves;
        var from = FieldPortals.ToMs2(player.GlobalPosition);
        bool sent = hud.SubmitChatLine(line);
        GD.Print($"live: place: {line} {(sent ? "sent" : "no chat window")} from ({from.X:F0}, {from.Y:F0}, {from.Z:F0})");
        await until(() => ServerMoves > moves, 60 * 10);
        await frames(2);
        var put = FieldPortals.ToMs2(player.GlobalPosition);
        GD.Print($"live: place: just after the server's move the player is at ({put.X:F0}, {put.Y:F0}, {put.Z:F0}), {put.Z - from.Z:+0;-0;0} high from where it stood");
        await frames(60);
        var at = FieldPortals.ToMs2(player.GlobalPosition);
        GD.Print($"live: place: a second later the player is at ({at.X:F0}, {at.Y:F0}, {at.Z:F0}), server moves {ServerMoves - moves}");
        check($"{step}: the server's move came ({line})", ServerMoves > moves);
        if (HarnessSteps.PlacePoint(arg) is { } p)
            check($"{step}: the player stands at the point (off {Math.Sqrt(Math.Pow(at.X - p.X, 2) + Math.Pow(at.Y - p.Y, 2)):F0} sideways)",
                Math.Abs(at.X - p.X) < 100 && Math.Abs(at.Y - p.Y) < 100);
        shot($"place_{arg.Replace(' ', '_').Replace(':', '_')}.png");
    }

    async Task SysShopStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var parsed = HarnessSteps.SysShop(step["sysshop:".Length..]);
        check($"{step}: the step is a shop tab", parsed != null);
        if (parsed is not { } t) return;
        int rc = hud.SystemShopToggleScripted(t.Tab);
        GD.Print($"live: sysshop {t.Tab}: ToggleShopTab returned {rc}, window open {hud.ShopWindowOpen}");
        if (!t.Close)
        {
            check($"{step}: the tab is asked for (ToggleShopTab 1)", rc == 1);
            await until(() => hud.ShopWindowOpen, 60 * 10);
            await frames(30);
            check($"{step}: the shop window is open", hud.ShopWindowOpen);
            shot($"sysshop_{t.Tab}_open.png");
        }
        else
        {
            check($"{step}: the same tab closes the shop (ToggleShopTab 0)", rc == 0);
            await until(() => !hud.ShopWindowOpen, 60 * 5);
            await frames(30);
            check($"{step}: the shop window is closed", !hud.ShopWindowOpen);
            shot($"sysshop_{t.Tab}_closed.png");
        }
    }

    async Task DisplayImageStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var parsed = HarnessSteps.DisplayImage(step["displayimage:".Length..]);
        check($"{step}: the step is xml, or name=xml", parsed != null);
        if (parsed is not { } d) return;
        var io = InteractObjects;
        Ms2.Ui.LiveInteractObject o = null;
        await until(() => player != null && GodotObject.IsInstanceValid(player) && (o = io?.All
            .Where(x => x.Kind == InteractObjectMessage.KindDisplayImage && (d.Name == "" || x.Name == d.Name || (HarnessSteps.DisplayType(d.Name) is { } want && x.DisplayUrlType == want)))
            .OrderBy(x => FieldBuilder.ToGodotPoint(x.Position).DistanceSquaredTo(player.GlobalPosition)).FirstOrDefault()) != null, 60 * 20);
        check($"{step}: a display image object in the field ({o?.Name}, url type {o?.DisplayUrlType})", o != null);
        if (o == null) return;
        int type = o.DisplayUrlType;
        o.Display.ApplyXml(type, d.Xml);
        GD.Print($"live: displayimage {o.Name} type {type}: caption '{o.Display.DisplayName(type)}', rank {o.Display.Rank(type)}, score {o.Display.DisplayScore(type)}");
        player.GlobalPosition = FieldBuilder.ToGodotPoint(o.Position) + new Vector3(0, 5, 0);
        player.Velocity = Vector3.Zero;
        await until(() => hud.GuildFlagTooltip?.Showing == true, 60 * 6);
        await frames(30);
        bool showing = hud.GuildFlagTooltip?.Showing == true;
        GD.Print($"live: displayimage {o.Name}: tooltip showing {showing}, last show {hud.GuildFlagTooltip?.LastShow.Method} {string.Join(", ", hud.GuildFlagTooltip?.LastShow.Args ?? Array.Empty<object>())}");
        check($"{step}: the guild flag tooltip shows (object {o.Name})", showing);
        shot($"displayimage_{o.Name}.png");
    }

    async Task DismantleStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        int id = int.Parse(step["dismantle:".Length..]);
        if (!Items.All.Any(e => e.Id == id))
        {
            GD.Print($"live: {step}: item {(hud.SubmitChatLine(HarnessSteps.ItemLine(id, "")) ? "sent" : "no chat window")}");
            await until(() => Items.All.Any(e => e.Id == id), 60 * 10);
            await frames(30);
        }
        bool open = hud.OpenItemBreakScripted();
        await frames(30);
        string slot = hud.BagSlotScripted(id, Items.TabOf(id));
        await frames(20);
        check($"{step}: the dismantle dialog is open and the bag shows the item", open && slot != null);
        if (slot == null) return;
        bool sealedMark = hud.BagSlotSealedScripted(slot);
        int before = hud.SystemNoticesScripted.Count;
        bool clicked = hud.BagRightClickScripted(slot);
        await frames(30);
        var (after, last) = hud.SystemNoticesScripted;
        GD.Print($"live: {step}: slot {slot} sealed {sealedMark}, right click {clicked}, notices {after - before}, last \"{last}\"");
        check($"{step}: {(sealedMark ? "the sealed item is refused with the notice" : "the unsealed item gets no notice")}",
            sealedMark == (after > before));
        shot($"dismantle_{id}.png");
    }

    async Task BreakRunStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        var parts = step.Split(':');
        bool donate = parts[1] == "donate";
        int[] ids = hud.BreakableEquipScripted(parts.Length > 2 && int.TryParse(parts[2], out int n) ? n : 3, 1, 2);
        int dialog = donate ? Ms2.Ui.Hud.ItemBreakDialogController.DonationUiId : Ms2.Ui.Hud.ItemBreakDialogController.UiId;
        int packets = 0;
        void Count(ItemDismantlePacket p) { packets++; GD.Print($"live: {step}: packet mode {p.Mode} rewards {p.Rewards?.Length} previews {p.Previews?.Length} result {p.Result}"); }
        ItemDismantleReceived += Count;
        try
        {
            if (!donate) hud.OpenItemBreakScripted();
            await until(() => hud.ItemBreakStateScripted().Id == dialog, 60 * 10);
            check($"{step}: the {(donate ? "donation" : "dismantle")} dialog is open", hud.ItemBreakStateScripted().Id == dialog);
            if (hud.ItemBreakStateScripted().Id != dialog) return;
            for (int round = 1; round <= (donate ? 1 : 2); round++)
            {
                var picked = new System.Collections.Generic.List<long>();
                foreach (int id in round == 1 ? ids : hud.BreakableEquipScripted(1, 4, 4))
                {
                    var held = Items.All.Where(e => e.Id == id).Select(e => e.Uid).ToHashSet();
                    hud.SubmitChatLine(HarnessSteps.ItemLine(id, ""));
                    EquipItem made = null;
                    await until(() => (made = Items.All.FirstOrDefault(e => e.Id == id && !held.Contains(e.Uid))) != null, 60 * 10);
                    if (made == null) { check($"{step}: item {id} was made", false); continue; }
                    hud.OpenInventoryScripted();
                    hud.BagSlotScripted(id, Items.TabOf(id));
                    await frames(20);
                    int listed = hud.ItemBreakStateScripted().Listed;
                    bool clicked = hud.BagRightClickScripted(hud.BagSlotOfUidScripted(made.Uid));
                    await until(() => hud.ItemBreakStateScripted().Listed > listed, 60 * 5);
                    if (clicked && hud.ItemBreakStateScripted().Listed > listed) picked.Add(made.Uid);
                }
                await frames(40);
                var others = Items.All.Select(e => e.Uid).Except(picked).ToHashSet();
                check($"{step} {round}: {picked.Count} items listed, no more", picked.Count > 0 && hud.ItemBreakStateScripted().Listed == picked.Count);
                hud.CloseInventoryScripted();
                await frames(40);
                shot($"breakrun_{parts[1]}{round}_list.png");
                int before = packets;
                bool pressed = hud.ItemBreakPressScripted();
                await frames(20);
                bool asked = Ui.MessageBoxLayer.Instance?.Shown == true, runs = hud.ItemBreakStateScripted().Running;
                check($"{step} {round}: {(round == 1 ? "it starts with no question" : "the question comes first")} (pressed {pressed}, asked {asked}, runs {runs})",
                    pressed && asked == (round == 2) && runs == (round == 1));
                if (asked) { shot($"breakrun_{parts[1]}{round}_question.png"); Ui.MessageBoxLayer.Instance.Click(0); await frames(5); }
                check($"{step} {round}: a press while it runs starts nothing", !hud.ItemBreakPressScripted());
                await until(() => hud.ItemBreakStateScripted() is { Running: false, Listed: 0 } && packets > before, 60 * 20);
                await until(() => donate || hud.ItemBreakStateScripted().Rows.Length > 0, 60 * 10);
                await frames(10);
                var rows = hud.ItemBreakStateScripted().Rows;
                GD.Print($"live: {step} {round}: rows [{string.Join(", ", rows)}]");
                shot($"breakrun_{parts[1]}{round}_result.png");
                await frames(120);
                rows = hud.ItemBreakStateScripted().Rows;
                shot($"breakrun_{parts[1]}{round}_result_later.png");
                check($"{step} {round}: the listed items left the bag", picked.All(u => Items.Get(u) == null));
                check($"{step} {round}: nothing else left it", others.All(u => Items.Get(u) != null));
                if (donate) continue;
                check($"{step} {round}: every result row has its icon [{string.Join(", ", rows)}]", rows.Length > 0 && rows.All(r => r.EndsWith('+')));
                hud.ItemBreakPressScripted();       // the button over the result: the bag again
                await frames(5);
            }
        }
        finally { ItemDismantleReceived -= Count; hud.ItemBreakCloseScripted(); }
        await frames(60);
    }

    /// <summary>The guide pane's summary panel is drawn: its movie clip visible, whatever its frame (its isShowing is only the opening's label).</summary>
    static bool GuideSummaryDrawn(Ui.HudScene hud) =>
        hud?.GuideEvent is { Loaded: true, Host: { } h } && Ms2.Avm2.Rt.ToBoolean(h.Get(h.Child("guideSummary"), "visible"));

    async Task TriggerStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        string arg = step["trigger:".Length..];
        await until(() => triggerField != null && GodotObject.IsInstanceValid(triggerField) && triggerField.Triggers != null, 60 * 30);
        var triggers = triggerField?.Triggers;
        check($"{step}: the field holds trigger objects ({triggers?.Count})", triggers != null);
        if (triggers == null) return;
        int First(string kind) => (kind == "actor" ? triggers.IdsOf(TriggerObjectKind.Actor) : triggers.IdsOf(TriggerObjectKind.Camera)).DefaultIfEmpty(-1).First();
        var body = HarnessSteps.TriggerBody(arg, First, game.Profile?.IsGms2 == true);
        check($"{step}: the step names a known kind and id", body != null);
        if (body == null) return;
        var before = triggers.CameraEffects;
        int applied = TriggerEventsApplied;
        var inCamera = before == null ? "no camera" : $"dof {before.DofOn} flag-remembered {before.Remembered}";
        GD.Print($"live: trigger {arg}: camera before: {inCamera}, applied so far {applied}");
        OnTrigger(body);                         // the packet handler the server's Trigger packet reaches
        await frames(60);
        var after = triggers.CameraEffects;
        GD.Print($"live: trigger {arg}: applied {TriggerEventsApplied - applied}, camera steps {triggers.CameraSteps.Count}, " +
                 $"dof {after?.DofOn} near {after?.DofNear} far {after?.DofFar} fadeout {after?.DofFadeOut} remembered {after?.Remembered}");
        var parts = arg.Split(':');
        if (parts[0] == "actor")
        {
            int id = parts[1] == "first" ? First("actor") : int.Parse(parts[1]);
            GD.Print($"live: trigger {arg}: minimap mark of {id}: {(hud.MinimapTriggerMarkScripted(id)?.ToString() ?? "no mark")}");
        }
        if (parts[0] == "summary")
        {
            bool want = parts.Length > 2 && parts[2] == "show";
            check($"{step}: the guide summary panel is {(want ? "drawn" : "not drawn")}", GuideSummaryDrawn(hud) == want);
        }
        else check($"{step}: the packet handler applied the event", TriggerEventsApplied > applied);
        shot($"trigger_{arg.Replace(':', '_').Replace(';', '-')}.png");
    }
}
#endif
