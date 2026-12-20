#if MS2_TESTHOOKS
using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Ms2Godot.Net;

/// <summary>
/// The live run's game event steps (MS2_LIVE_COMBAT_STEP): raw GameEvent packets (KMS 0xB2) the server's debug packet command
/// sends, for the event types no test server runs: FieldEffect, GameMenuPopup, WorldmapIcon, CustomTriggerString and
/// BurningLevelup (with the GameEventUserValue that picks the character). Each step checks the session's holder and the HUD,
/// then shoots.
/// </summary>
public partial class LiveSession
{
    const int LiveEventBase = 990100;     // the injected events' ids, apart from any a server sends

    /// <summary>A GameEvent of <paramref name="kind"/> (0 load, 1 add, 2 remove) with one event of <paramref name="name"/>
    /// whose body <paramref name="body"/> writes after the id; kind 2 carries only the id.</summary>
    string GameEventBytes(byte kind, string name, int id, Action<Maple2.PacketLib.Tools.ByteWriter> body = null)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.GameEvent));
        w.WriteByte(kind); w.WriteInt(1);
        if (kind == 2) w.WriteInt(id);
        else { w.WriteUnicodeString(name); w.WriteInt(id); body?.Invoke(w); }
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>A GameEvent of <paramref name="kind"/> (0 load, 1 add) with every event of <paramref name="events"/> in order.</summary>
    string GameEventListBytes(byte kind, params (string Name, int Id, Action<Maple2.PacketLib.Tools.ByteWriter> Body)[] events)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.GameEvent));
        w.WriteByte(kind); w.WriteInt(events.Length);
        foreach (var e in events) { w.WriteUnicodeString(e.Name); w.WriteInt(e.Id); e.Body?.Invoke(w); }
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>A GameEventUserValue kind 1 (one value) into list 0.</summary>
    string UserValueBytes(int type, int id, string value, long expiry)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.GameEventUserValue));
        w.WriteByte(1); w.WriteByte(0);
        w.WriteInt(type); w.WriteInt(id); w.WriteUnicodeString(value); w.WriteLong(expiry);
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    /// <summary>A Trigger side popup talk (type 0x13, the layout TriggerObjects.ReadSidePopup reads): kind 0 for
    /// <paramref name="ms"/>, no name, illustration, sound or script, and <paramref name="text"/>, which the HUD reads through
    /// the trigger string group.</summary>
    string TriggerSidePopupBytes(string text, int ms)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        w.WriteShort((short)game.Profile.Number(Ms2.Net.Inbound.Trigger));
        byte type = Ms2.Net.Packets.TriggerObjects.SidePopup;
        w.WriteByte(game.Profile.IsGms2 ? (byte)(type - 1) : type);
        w.WriteByte(0); w.WriteInt(ms);
        for (int i = 0; i < 4; i++) w.WriteString("");
        w.WriteUnicodeString(text);
        return string.Join(" ", w.ToArray().Select(b => b.ToString("X2")));
    }

    internal async Task<bool> GameEventStep(string step, Ui.HudScene hud, Func<int, Task> frames, Func<Func<bool>, int, Task> until,
        Action<string> shot, Action<string, bool> check)
    {
        if (!step.StartsWith("gameevent:")) return false;
        string what = step[10..];
        int field = FieldId ?? 0;
        switch (what)
        {
            case "fieldeffect:on":      // the current field gets the snow area effect
            {
                int id = LiveEventBase + 1;
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventBytes(1, "FieldEffect", id, w =>
                {
                    w.WriteByte(1); w.WriteInt(field); w.WriteUnicodeString("BG/weather/Eff_JustSnow.xml");
                }));
                await until(() => FieldEffectEvents.Current?.Id == id, 60 * 8);
                await frames(180);
                string area = triggerField != null && IsInstanceValid(triggerField) ? triggerField.AreaEffectId : "no field";
                check($"gameevent fieldeffect on: current {FieldEffectEvents.Current?.Id}, field {field} area effect \"{area}\" (sent {sent})",
                    FieldEffectEvents.Current?.Id == id && area == "BG/weather/Eff_JustSnow.xml");
                shot("gameevent_fieldeffect_on.png");
                return true;
            }
            case "fieldeffect:off":     // the event ends: the field's own map effect again
            {
                int id = LiveEventBase + 1;
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventBytes(2, "FieldEffect", id));
                await until(() => FieldEffectEvents.Current == null, 60 * 8);
                await frames(180);
                string area = "no field", map = "";
                if (triggerField != null && IsInstanceValid(triggerField)) { area = triggerField.AreaEffectId; map = triggerField.MapEffectId; }
                check($"gameevent fieldeffect off: current {FieldEffectEvents.Current?.Id}, area effect \"{area}\", map effect \"{map}\" (sent {sent})",
                    FieldEffectEvents.Current == null && area == map);
                shot("gameevent_fieldeffect_off.png");
                return true;
            }
            case "menupopup":       // a popup over menu 7's button on the game menu bar
            {
                int id = LiveEventBase + 2;
                const string text = "Live event popup";
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventBytes(1, "GameMenuPopup", id, w => { w.WriteShort(7); w.WriteUnicodeString(text); }));
                await until(() => GameMenuPopups.MenuTexts.Any(p => p.Value == text), 60 * 8);
                await frames(90);
                check($"gameevent menupopup: menu texts [{string.Join(" ", GameMenuPopups.MenuTexts.Select(p => p.Key + "=" + p.Value))}] (sent {sent})",
                    GameMenuPopups.MenuTexts.Any(p => p.Key == 7 && p.Value == text));
                shot("gameevent_menupopup.png");
                return true;
            }
            case "worldmap":        // event tags on the current field and on 2000264, then the world map opens
            {
                int id = LiveEventBase + 3;
                string xml = $"<ms><v fieldID=\"{field:D8}\" iconFrame=\"mushking\" eventStr=\"s_world_WorldmapIcon_mushking_appear\" offsetX=\"-20\" offsetY=\"-40\" scale=\"1.3\" />"
                    + "<v fieldID=\"02000264\" iconFrame=\"event\" eventStr=\"s_world_WorldmapIcon_mushking_appear\" offsetX=\"-50\" offsetY=\"-65\" scale=\"1.3\" /></ms>";
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventBytes(1, "WorldmapIcon", id, w => w.WriteUnicodeString(xml)));
                await until(() => WorldmapEventIcons.Get((uint)field) != null, 60 * 8);
                check($"gameevent worldmap: icons {WorldmapEventIcons.Count}, here {WorldmapEventIcons.Get((uint)field)?.IconFrame}, 2000264 {WorldmapEventIcons.Get(2000264)?.IconFrame} (sent {sent})",
                    WorldmapEventIcons.Get((uint)field) != null && WorldmapEventIcons.Get(2000264) != null);
                hud.CloseAllDialogsScripted();
                hud.OpenWorldMapScripted();
                await until(hud.WorldMapOpenScripted, 60 * 10);
                await frames(150);
                check("gameevent worldmap: the world map opened", hud.WorldMapOpenScripted());
                shot("gameevent_worldmap.png");
                hud.CloseAllDialogsScripted();
                await frames(60);
                return true;
            }
            case "triggerstring":   // a trigger string key's event text, drawn by a trigger side popup whose text is the "$key$"
            {
                int id = LiveEventBase + 4;
                const string key = "61000003_ME_003__MAIN__0", text = "Live event trigger text";
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventBytes(1, "CustomTriggerString", id, w =>
                {
                    w.WriteInt(1); w.WriteUnicodeString(key); w.WriteUnicodeString(text);
                }));
                await until(() => CustomTriggerStrings.Held.All.Any(e => e.Id == id), 60 * 8);
                string got = hud.TriggerStringScripted(key);
                check($"gameevent triggerstring: held {CustomTriggerStrings.Held.All.Count}, \"${key}$\" -> \"{got}\" (sent {sent})", got == text);
                bool popup = hud.SubmitChatLine("/debug packet " + TriggerSidePopupBytes("$" + key + "$", 6000));
                await until(() => hud.LastTriggerSidePopupTextScripted == text, 60 * 8);
                await frames(60);
                check($"gameevent triggerstring: the side popup shows \"{hud.LastTriggerSidePopupTextScripted}\" (sent {popup})",
                    hud.LastTriggerSidePopupTextScripted == text);
                shot("gameevent_triggerstring.png");
                return true;
            }
            case "issue238":        // a GMS2 server's list: GMS2-only events, then the "Go to Event Map", "Reward" and timed attendance events
            {
                int id = LiveEventBase + 20, eventField = 63000060;
                long now = ServerTime;
                bool sent = hud.SubmitChatLine("/debug packet " + GameEventListBytes(1,
                    ("LuckyChance", id, null),
                    ("SurvivalHotTime", id + 1, w => { for (int i = 0; i < 4; i++) w.WriteInt(0); w.WriteInt(0); }),
                    ("EventFieldPopup", id + 2, w => w.WriteInt(eventField)),
                    ("DTReward", id + 3, w =>
                    {
                        w.WriteUnicodeString("0,3600,0,20302686,1,1,0,0,0"); w.WriteUnicodeString("1,1"); w.WriteUnicodeString("1"); w.WriteUnicodeString("0");
                    }),
                    ("AttendGift", id + 4, w =>
                    {
                        w.WriteLong(now - 86400); w.WriteLong(now + 7 * 86400);
                        w.WriteUnicodeString("Play Time Event"); w.WriteString("");
                        w.WriteBool(false); w.WriteBool(false); w.WriteInt(1800); w.WriteByte(0); w.WriteInt(0); w.WriteByte(0);
                        w.WriteInt(1); w.WriteInt(20302686); w.WriteShort(1); w.WriteInt(1); w.WriteInt(0);
                    })));
                await until(() => hud.EnterEventFieldOpenScripted && hud.DtEventOpenScripted && hud.DtAttendOpenScripted, 60 * 15);
                await frames(90);
                check($"gameevent issue238: enter event field {hud.EnterEventFieldOpenScripted} (field {EventFieldPopups.FieldId}), dt event {hud.DtEventOpenScripted}, "
                    + $"{hud.DtAttendText()} (sent {sent})",
                    hud.EnterEventFieldOpenScripted && hud.DtEventOpenScripted && hud.DtAttendOpenScripted && EventFieldPopups.FieldId == eventField);
                // table/alignwidget.xml's first widget (top right, x offset -298): from the right "Go to Event Map", the gauge tile, the
                // attendance tile, one row at the top, each the next one's left neighbour (within 1: placed by the int width, moved on by the
                // ceiled one)
                var row = hud.EventRowScripted();
                bool inRow = row.All(e => e is { Visible: true, Y: 0 })
                    && Math.Abs(row[1].Value.X + row[1].Value.W - row[0].Value.X) <= 1 && Math.Abs(row[2].Value.X + row[2].Value.W - row[1].Value.X) <= 1;
                check("gameevent issue238 row: " + string.Join("; ", row.Select(e => e is { } v
                    ? $"{v.Name} x={v.X} y={v.Y} w={v.W} visible={v.Visible} editAlign={v.EditAlign} held={v.Held}" : "not loaded")), inRow);
                shot("gameevent_issue238.png");
                return true;
            }
            case "burning":         // a burning event with symbol 47 and a reward, and the value that picks this character; the widget opens at the next field entry
            {
                int id = LiveEventBase + 5, eventId = LiveEventBase + 5;
                long end = ServerTime + 7 * 86400;
                bool sentEvent = hud.SubmitChatLine("/debug packet " + GameEventBytes(1, "BurningLevelup", id, w =>
                {
                    w.WriteInt(eventId); w.WriteLong(end); w.WriteInt(1); w.WriteInt(70); w.WriteInt(2); w.WriteInt(0);
                    w.WriteUnicodeString("s_burning_levelup_event_set_character_popup");
                    w.WriteUnicodeString("s_burning_levelup_event_set_character_popup_bottom");
                    w.WriteUnicodeString("s_buring_levelup_envent_desc_popup");
                    w.WriteUnicodeString("s_burning_levelup_event_reward_ui_title");
                    w.WriteShort(47); w.WriteShort(0);
                    w.WriteInt(1); w.WriteInt(20302686); w.WriteShort(1); w.WriteInt(1); w.WriteInt(0);
                    w.WriteBool(false);
                }));
                await until(() => BurningLevelups.Get(eventId) != null, 60 * 8);
                bool sentValue = hud.SubmitChatLine("/debug packet " + UserValueBytes(Ms2.Ui.BurningLevelupEvents.PickedCharacter, eventId, CharacterId.ToString(), end));
                await until(() => Ms2.Ui.BurningLevelupEvents.PickedFor(BurningLevelups.Get(eventId), UserValues, CharacterId), 60 * 8);
                check($"gameevent burning: held {BurningLevelups.Get(eventId) != null}, picked for {CharacterId} {Ms2.Ui.BurningLevelupEvents.PickedFor(BurningLevelups.Get(eventId), UserValues, CharacterId)}, "
                    + $"name tag 47 met {BurningLevelups.NametagMet(47, UserValues, CharacterId)} (sent {sentEvent} {sentValue})",
                    BurningLevelups.WidgetContext(UserValues, CharacterId)?.EventId == eventId && BurningLevelups.NametagMet(47, UserValues, CharacterId));
                return true;
            }
            case "burningwidget":   // after a field entry: the burning widget is open
            {
                int eventId = LiveEventBase + 5;
                await until(() => hud.BurningWidgetOpenScripted, 60 * 10);
                await frames(90);
                check($"gameevent burningwidget: open {hud.BurningWidgetOpenScripted}, context {BurningLevelups.WidgetContext(UserValues, CharacterId)?.EventId}, "
                    + $"picked {Ms2.Ui.BurningLevelupEvents.PickedFor(BurningLevelups.Get(eventId), UserValues, CharacterId)}", hud.BurningWidgetOpenScripted);
                shot("gameevent_burningwidget.png");
                return true;
            }
        }
        check($"gameevent: unknown step {what}", false);
        return true;
    }
}
#endif
