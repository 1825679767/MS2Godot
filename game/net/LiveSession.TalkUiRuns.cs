#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's npc talk ui step (MS2_LIVE_COMBAT_STEP): talkui:&lt;npc id&gt;:&lt;ui id hex&gt; puts the own pc in front of the
/// field's npc of that id and presses the talk key; a talk without a script opens the npc's talk ui (CNpc::OpenTalkUi
/// @0x141094200). The step waits for that dialog, logs its state and the talk's, takes a picture, closes the dialog and logs
/// whether the talk is still on (the black market's close ends it, the mail send's does not).
/// </summary>
public partial class LiveSession
{
    internal async Task<bool> TalkUiStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("talkui:")) return false;
        var a = step.Split(':');
        int id = int.Parse(a[1]), ui = Convert.ToInt32(a[2], 16);
        Ms2Godot.World.FieldNpcs.Placed n = null;
        await until(() => (n = TalkNpcs.FirstOrDefault(x => x.Row.Id == id && x.Root != null && GodotObject.IsInstanceValid(x.Root))) != null, 60 * 30);
        check($"{step}: the npc in the field", n != null);
        if (n == null || player == null || !GodotObject.IsInstanceValid(player)) return true;
        var tfc = player.GetTree().GetFirstNodeInGroup(Ms2Godot.World.FieldContents.Group) as Ms2Godot.World.FieldContents;
        bool found = false;
        for (int t = 0; t < 8 && !found && tfc?.Talk != null; t++)
        {
            double y = n.Root.Rotation.Y + t * Math.PI / 4;
            var side = new Vector3((float)Math.Sin(y), 0, (float)Math.Cos(y));
            player.GlobalPosition = n.Position + side * 120 + new Vector3(0, 20, 0);
            player.Velocity = Vector3.Zero;
            player.Face(-side);
            await frames(90);
            found = tfc.Talk.FindTalkable() == n;
            GD.Print($"live: talkui {step}: spot {t}: talk key finds it {found}");
        }
        shot($"talkui_{id}_npc.png");
        tfc?.Talk?.ActionKey();
        await until(() => hud.TalkUiIsOpen(ui), 60 * 8);
        await frames(120);
        bool open = hud.TalkUiIsOpen(ui);
        GD.Print($"live: talkui {step}: dialog 0x{ui:x} open {open}, talking {IsTalking()}, talk npc {TalkNpcId}, mail list open {MailListOpen()}");
        shot($"talkui_{id}_open.png");
        check($"{step}: the npc's talk ui opened", open);
        hud.TalkUiCloseScripted(ui);
        await frames(60);
        GD.Print($"live: talkui {step}: after the close: dialog open {hud.TalkUiIsOpen(ui)}, talking {IsTalking()}");
        shot($"talkui_{id}_closed.png");
        return true;
    }
}
#endif
