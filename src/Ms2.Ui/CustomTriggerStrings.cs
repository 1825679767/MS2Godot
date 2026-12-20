using Ms2.Net.Packets;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The running custom trigger string events (GameEventCustomTriggerStringCli, client/ms2/gameeventcli.cpp:1069-1094). OnStart
/// (@0x140ce5f80) puts each key of the event's map into the trigger string group's run time map (CServerString m_trigger,
/// stringTrigger.xml, through FUN_140a87690: CServerStringGroup::SetString @0x14087f0f0) with its text read through the game
/// event group (CServerString::GetGameEvent, CServerStringGroup::GetString @0x14087ede0: a "$key$" text is looked up, any other
/// text is kept); vfunc_6 (@0x140ce6080) removes each key (RemoveString @0x14087f140). The trigger group's GetString looks a
/// "$key$" up in the run time map before the file, so while the event runs a trigger that shows "$key$" shows the event's text.
/// The HUD attaches the groups (<see cref="Attach"/>); events that started before are applied then.
/// </summary>
public sealed class CustomTriggerStrings
{
    public readonly HeldEventContexts<CustomTriggerStringEvent> Held = new(e => e.Id);

    ServerStringGroup trigger;
    Func<string, string> gameEventText = t => t;

    public CustomTriggerStrings()
    {
        Held.Started += Set;
        Held.Ended += Remove;
    }

    /// <summary>The trigger group the texts go into and the game event group's GetString (with ReplaceValueWords).</summary>
    public void Attach(ServerStringGroup triggerGroup, Func<string, string> gameEventGroupText)
    {
        trigger = triggerGroup;
        gameEventText = gameEventGroupText ?? (t => t);
        foreach (var e in Held.All) Set(e);
    }

    public void Apply(GameEventMessage m) => Held.Apply(m);

    /// <summary>A session that ends takes its events' texts out of the trigger group, which outlives it.</summary>
    public void Clear()
    {
        foreach (var e in Held.All) Remove(e);
        Held.Clear();
    }

    void Set(CustomTriggerStringEvent e)
    {
        if (trigger == null) return;
        foreach (var (key, text) in e.Strings) trigger.SetString(key, gameEventText(text));
    }

    void Remove(CustomTriggerStringEvent e)
    {
        if (trigger == null) return;
        foreach (var (key, _) in e.Strings) trigger.RemoveString(key);
    }
}
