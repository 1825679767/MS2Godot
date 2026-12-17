using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/random_target_body_hide.tscn): PC::vfunc_23 (pc.cpp:4633-4660) hides a PC's random
/// target effect with its body (m_spRandomTarget12c8->Hide, pc.cpp:4654-4660) and shows it again with the body. The own
/// pc goes through LiveSession.OwnBodyShown (the bound player's BodyShownSet), another pc through RandomTargetShown;
/// a pc without an effect is left alone. Quits with 0 when clean, else 1.
/// </summary>
public partial class RandomTargetBodyHideCheck : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const int Self = 7, Other = 9, Without = 11;

    public override void _Ready()
    {
        var fails = new List<string>();
        var session = new LiveSession { Name = "LiveSession" };
        AddChild(session);
        var own = new Node3D { Name = "Own" };
        var other = new Node3D { Name = "Other" };
        AddChild(own);
        AddChild(other);

        var nodes = new Dictionary<int, Node3D> { [Self] = own, [Other] = other };
        var host = new RandomTargetEffectHost(id => nodes.GetValueOrDefault(id), (_, _, _) => 1, _ => { });
        var hostField = typeof(LiveSession).GetField("randomTargetHost", Any);
        var selfField = typeof(LiveSession).GetField("selfObject", Any);
        var ownShown = typeof(LiveSession).GetMethod("OwnBodyShown", Any);
        var shown = typeof(LiveSession).GetMethod("RandomTargetShown", Any);
        if (hostField == null || selfField == null || ownShown == null || shown == null)
        {
            fails.Add($"missing hooks: host={hostField != null} self={selfField != null} OwnBodyShown={ownShown != null} RandomTargetShown={shown != null}");
            Finish(fails);
            return;
        }
        hostField.SetValue(session, host);
        selfField.SetValue(session, Self);

        host.Create(Self, "fx");
        host.Create(Other, "fx");
        host.SetVisible(Self, true);
        host.SetVisible(Other, true);
        var ownAnchor = own.GetNodeOrNull<Node3D>($"RandomTargetEffect_{Self}");
        var otherAnchor = other.GetNodeOrNull<Node3D>($"RandomTargetEffect_{Other}");
        if (ownAnchor == null || otherAnchor == null) { fails.Add("setup: anchors were not made"); Finish(fails); return; }

        ownShown.Invoke(session, new object[] { false });   // the own body hides (StateDead, vfunc_23(1))
        if (ownAnchor.Visible) fails.Add("own random target stays shown after the own body hides");
        if (!otherAnchor.Visible) fails.Add("own body hide hid another pc's random target");
        ownShown.Invoke(session, new object[] { true });    // revival in place (vfunc_23(0))
        if (!ownAnchor.Visible) fails.Add("own random target stays hidden after the own body shows");

        shown.Invoke(session, new object[] { Other, false });
        if (otherAnchor.Visible) fails.Add("another pc's random target stays shown after its body hides");
        if (!ownAnchor.Visible) fails.Add("another pc's body hide hid the own random target");
        shown.Invoke(session, new object[] { Other, true });
        if (!otherAnchor.Visible) fails.Add("another pc's random target stays hidden after its body shows");
        shown.Invoke(session, new object[] { Without, false });   // no m_spRandomTarget12c8: nothing to hide

        hostField.SetValue(session, null);
        shown.Invoke(session, new object[] { Other, false });     // no host (between fields): no throw
        host.Clear();
        Finish(fails);
    }

    void Finish(List<string> fails)
    {
        GD.Print($"random target body hide: {fails.Count} failures");
        foreach (var f in fails) GD.PrintErr("random target body hide: FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
