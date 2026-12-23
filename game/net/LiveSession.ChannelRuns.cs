#if MS2_TESTHOOKS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's channel change step (among the combat steps and the moves, HarnessStep): the request a channel dialog sends, and
/// what the change did to the field, the body, the camera, the windows and the server's lists.
/// chanx:&lt;channel|other&gt;:kept|loaded[:after=&lt;chat line&gt;|:shot]
/// "other" takes the next channel of the server's list. kept: the field node, the body and the camera are the same ones and no loading
/// screen came; loaded: the field node is a new one. after: a chat line first (a GM kill or drop), and the request as soon as the
/// field answered it (an npc died or a drop came). shot: a picture on the first frame of the HUD's notice (it costs that frame some time).
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> ChannelStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("chanx:", StringComparison.Ordinal)) return false;
        var a = step.Split(':', 4);
        bool keeps = a.Length > 2 && a[2] == "kept";
        int from = CurrentChannel;
        int to = a[1] == "other" ? channelTabs.Select(c => (int) c).Where(c => c != from).DefaultIfEmpty(0).First() : int.TryParse(a[1], out int n) ? n : 0;
        check($"{step}: another channel is there ({from} -> {to})", to != 0 && to != from);
        if (to == 0 || to == from) return true;
        var tree = GetTree();

        string Users() => string.Join(" ", FieldUsers().Select(u => u.Name).OrderBy(x => x, StringComparer.Ordinal));
        string Party_() => string.Join(" ", Party.Members.Select(m => m.User?.Name));
        string Windows() => string.Join(" ", Ui.MovieDialog.Live.Where(d => !d.IsClosed && !d.AlwaysOn).Select(d => d.GetType().Name).Distinct());
        string Buffs() => string.Join(" ", (OwnBuffList?.Buffs ?? []).OrderBy(b => b.Id).Select(b => $"{b.Id}/{b.Level}/{((long) b.EndTick - OwnBuffList.ServerTick()) / 1000}s"));
        string Lists() => $"items {Items.All.Count()}, quests {Quests.All.Count}, pet {Pets.SummonUid != 0}, party [{Party_()}]";
        void Say(string when) => GD.Print($"live: chanx {when}: channel {CurrentChannel} map {FieldId} object {selfObject}; users [{Users()}] npcs {LiveNpcs.Count()} "
            + $"drops {DropIds().Length}; windows [{Windows()}]; buffs [{Buffs()}]; {Lists()}; body {player?.State} at {player?.GlobalPosition}");

        if (a.Length > 3 && a[3].StartsWith("after=", StringComparison.Ordinal))
        {
            bool seen = false;
            void Dropped(Ms2.Net.Packets.FieldAddItem d, bool made) => seen = true;
            DropAdded += Dropped;
            hud.SubmitChatLine(a[3]["after=".Length..]);
            await until(() => seen, 60 * 5);
            DropAdded -= Dropped;
            check($"{step}: a drop came before the change", seen);
        }
        Say("before");
        shot($"chanx_{from}_{to}_before.png");
        var (field, body, camera) = (triggerField, player, tree.Root.GetCamera3D());
        var view = camera?.GlobalTransform ?? default;
        int moves = hud.FieldMoves, entries = 0, objectBefore = selfObject;
        void Entered(int map, long ms) => entries++;
        FieldEntered += Entered;
        bool covered = false;
        float worst = 0, drift = 0;
        long noticed = -1;
        ulong began = Time.GetTicksMsec(), last = began;
        bool asked = RequestChannel(to);
        check($"{step}: the request went out", asked);
        // the whole change, frame by frame: the loading cover, the longest frame, how far the camera moved
        for (int i = 0; asked && i < 60 * 90; i++)
        {
            await frames(1);
            ulong now = Time.GetTicksMsec();
            worst = Math.Max(worst, now - last); last = now;
            covered |= Ms2.Ui.FieldMoveCover.Up;
            if (noticed < 0 && IsInstanceValid(hud) && hud.ChannelNoticeUp)
            {
                noticed = (long) (now - began);
                if (a.Length > 3 && a[3] == "shot") shot($"chanx_{from}_{to}_notice.png");
            }
            if (IsInstanceValid(camera) && camera.IsInsideTree() && tree.Root.GetCamera3D() == camera) drift = Math.Max(drift, camera.GlobalPosition.DistanceTo(view.Origin));
            if (CurrentChannel == to && !Migrating && !KeepsField && !Ms2.Ui.FieldMoveCover.Up && player != null && selfObject >= 0
                && (entries > 0 || IsInstanceValid(field) && triggerField == field)) break;
        }
        ulong took = Time.GetTicksMsec() - began;
        FieldEntered -= Entered;
        await frames(120);
        hud = tree.CurrentScene as Ui.HudScene ?? hud;
        bool same = IsInstanceValid(field) && triggerField == field && field.IsInsideTree();
        bool sameBody = IsInstanceValid(body) && player == body, sameCamera = IsInstanceValid(camera) && tree.Root.GetCamera3D() == camera;
        Say("after");
        GD.Print($"live: chanx {from} -> {to}: {took} ms, longest frame {worst:F0} ms, loading cover {covered}, notice {(noticed < 0 ? "none" : $"after {noticed} ms")}{(IsInstanceValid(hud) && hud.ChannelNoticeUp ? ", still up" : "")}, field {(same ? "kept" : "new")}, body {(sameBody ? "kept" : "new")}, "
            + $"camera {(sameCamera ? "kept" : "new")} moved {drift:F1}, object {objectBefore} -> {selfObject}");
        shot($"chanx_{from}_{to}_after.png");
        check($"{step}: the channel is {to} ({CurrentChannel})", CurrentChannel == to);
        if (keeps)
        {
            check($"{step}: the field, the body and the camera stayed, no loading screen", same && sameBody && sameCamera && !covered);
            check($"{step}: the notice came within 200 ms and went ({noticed} ms)", noticed is >= 0 and < 200 && !hud.ChannelNoticeUp);
        }
        else check($"{step}: the field was loaded again behind the loading screen", !same && covered);
        return true;
    }
}
#endif
