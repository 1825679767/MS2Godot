using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The running on-time events (GameEventOntimeCli, client/ms2/gameeventcli.cpp:189-240) and their notice, the on-time side of the system
/// mail popup. An event that starts before a HUD can open the popup waits for the next one (<see cref="Flush"/>).
/// </summary>
public sealed class OntimeNotice
{
    public readonly HeldEventContexts<OntimeEvent> Held = new(e => e.Id);
    readonly SystemMailNotifyDialogController dialog;
    readonly Func<bool> taken;
    readonly Func<long> serverNow;
    OntimeEvent waiting;

    /// <param name="taken">Whether the user value <see cref="SystemMailNotifyDialogController.OnTimeValue"/> is there.</param>
    public OntimeNotice(SystemMailNotifyDialogController dialog, Func<bool> taken, Func<long> serverNow)
    {
        (this.dialog, this.taken, this.serverNow) = (dialog, taken, serverNow);
        Held.Started += e => { waiting = e; Flush(); };
        Held.Ended += e => { waiting = null; dialog.OnTimeEnded(); };
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    /// <summary>Starts the event that waits for a dialog, once there is one.</summary>
    public void Flush()
    {
        if (waiting is not { } e || dialog.Open == null) return;
        waiting = null;
        dialog.OnTimeStarted(e, taken(), serverNow());
    }

    public void Clear() { waiting = null; Held.Clear(); }
}
