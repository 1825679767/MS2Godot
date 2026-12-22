using System;
using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/leave_character.tscn): what a character leaves in the session's books when its HUD goes with dialogs
/// open. Both ways out are run on a session with every flag set: the return to character select (LiveSession.LeaveCharacter) and the
/// session reset of the login scene (ResetSessionCaches). Nothing is left for the next character, and nothing is sent.
/// Quits with 0 when every check passes, else 1.
/// </summary>
public partial class LeaveCharacterCheck : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    readonly List<string> fails = new();

    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try
        {
            Run("LeaveCharacter", "leave");
            Run("ResetSessionCaches", "reset");
        }
        catch (Exception e) { fails.Add("threw " + e); }
        foreach (var f in fails) GD.Print("leave character FAIL: " + f);
        GD.Print(fails.Count == 0 ? "leave character OK" : $"leave character: {fails.Count} failures");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    void Run(string method, string tag)
    {
        var session = new LiveSession();
        try
        {
            typeof(LiveSession).GetField("selfObject", Any)!.SetValue(session, 1);
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            int sent = 0;
            OpenDialogs(session, () => sent++);
            WearAndSummon(session);
            typeof(LiveSession).GetMethod(method, Any, Type.EmptyTypes)!.Invoke(session, null);
            Dialogs(session, tag);
            ClosetAndPet(session, tag);
            Check(sent == 0, $"{tag}: {sent} packet(s) sent by the leave");
        }
        finally
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session.Free();
        }
    }

    /// <summary>Every dialog flag and partner a dialog's own close would clear.</summary>
    static void OpenDialogs(LiveSession s, Action onSend)
    {
        s.Trades.Begin(42, "partner", "key");
        s.LockBook.DialogOpen = true;
        s.LockBook.Mode = 1;
        s.BreakManager.DialogOpen = s.BreakManager.BreakInProgress = s.BreakManager.CanSendOptions = true;
        s.EnchantBook.IsOpen = true;
        s.ScrollBook.IsOpen = true;
        s.Trades.Send = _ => onSend();
        s.LockBook.Send = _ => onSend();
        s.BreakManager.Send = _ => onSend();
        s.EnchantBook.Send = _ => onSend();
        s.ScrollBook.Send = _ => onSend();
    }

    void Dialogs(LiveSession s, string tag)
    {
        Check(s.Trades.Partner == 0 && s.Trades.PartnerName == "", $"{tag}: the trade partner {s.Trades.Partner} is kept");
        Check(!s.LockBook.DialogOpen && s.LockBook.Mode == 0, $"{tag}: the item lock dialog counts as open");
        Check(!s.BreakManager.DialogOpen, $"{tag}: the item break dialog counts as open");
        Check(!s.BreakManager.BreakInProgress && !s.BreakManager.CanSendOptions, $"{tag}: an item break counts as running");
        Check(!s.EnchantBook.IsOpen, $"{tag}: the enchant dialog counts as open");
        Check(!s.ScrollBook.IsOpen, $"{tag}: the enchant scroll dialog counts as open");
    }

    /// <summary>A closet tab the next character may not have, a skin item on a PC of the field, a summoned pet with its options.</summary>
    static void WearAndSummon(LiveSession s)
    {
        s.ClosetTabs.Put(new Ms2.Ui.Hud.ClosetTab { Index = 3 });
        s.SkinItems[1] = new();
        typeof(PetManager).GetProperty(nameof(PetManager.SummonUid))!.SetValue(s.Pets, 77L);
        typeof(PetManager).GetProperty(nameof(PetManager.Options))!.SetValue(s.Pets, new[] { new PetOption(1, 10f, 1) });
    }

    void ClosetAndPet(LiveSession s, string tag)
    {
        Check(s.ClosetTabs.Count == 0, $"{tag}: {s.ClosetTabs.Count} closet tab(s) are kept");
        Check(s.SkinItems.Count == 0, $"{tag}: the skin items of {s.SkinItems.Count} pc(s) are kept");
        Check(s.Pets.SummonUid == 0, $"{tag}: the pet {s.Pets.SummonUid} counts as summoned");
        Check(s.Pets.Options.Count == 0, $"{tag}: the pet's auto-use options are kept");
    }
}
