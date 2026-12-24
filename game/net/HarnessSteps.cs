using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Ms2Godot.Net;

/// <summary>
/// The live harness's step grammar that needs no engine: which steps may stand among the field moves of MS2_LIVE_MOVES, how
/// the arguments of the harness steps (place, sysshop, displayimage, trigger) parse, and the body of the Trigger packet a
/// trigger step feeds to the packet handler. Kept apart from LiveSession so the unit tests can link it.
/// </summary>
public static class HarnessSteps
{
    /// <summary>The combat steps (MS2_LIVE_COMBAT_STEP, comma separated) that also run among the pipe separated moves: the ones that
    /// act on the field the player stands in. "combat:a,b" runs any combat steps in a row.</summary>
    static readonly string[] AmongMoves =
    {
        "combat:", "place:", "interact:", "reactable:", "telescope:", "sysshop:", "displayimage:", "trigger:", "learningauto:", "labx:", "chanx:",
        "dismantle:", "guidesummary:", "feel:rope:", "feel:void:",
        "breakrun:",
    };

    /// <summary>The combat steps among the moves that are a bare word or the word with ":" arguments (a longer word is another step).</summary>
    static readonly string[] AmongMovesWords = { "skipscene", "mobs" };

    /// <summary>The step is a combat-grammar step the moves run through the combat step runner.</summary>
    public static bool RunsAmongMoves(string step) => AmongMoves.Any(p => step.StartsWith(p, StringComparison.Ordinal))
        || AmongMovesWords.Any(w => IsWord(step, w)) || EquipWithOptions(step);

    /// <summary>The step is <paramref name="word"/> alone or <paramref name="word"/> followed by ":" and its arguments.</summary>
    static bool IsWord(string step, string word) => step.StartsWith(word, StringComparison.Ordinal) && (step.Length == word.Length || step[word.Length] == ':');

    static bool Num(string s, out int v) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

    /// <summary>"equip:id:copies:options" (the combat grammar's equip with item command options) is the combat step among the moves
    /// too. The moves' own "equip:id[:slot]" (a bag item put on by slot) keeps its form: its second part is a slot, the combat
    /// grammar's a copy count, so only the form with options, which the slot form never had, is told apart.</summary>
    static bool EquipWithOptions(string step) => step.StartsWith("equip:", StringComparison.Ordinal) && step.Split(':').Length > 3;

    /// <summary>The comma separated combat steps of a moves step ("combat:a,b" gives "a,b"; a bare step is its own list).</summary>
    public static string CombatSteps(string step) => step.StartsWith("combat:", StringComparison.Ordinal) ? step[7..] : step;

    /// <summary>An argument written for a comma or pipe separated list: "%2C", "%7C" and "%25" stand for a comma, a pipe and a percent sign.</summary>
    public static string Decode(string s) => s.Replace("%2C", ",", StringComparison.Ordinal).Replace("%7C", "|", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal);

    /// <summary>
    /// "place:x y z" (map points, the server's axes; a part may be ~ or ~N for a step from the present one): the GM chat line that
    /// moves the player there, "/coord x y z --force". The server answers it with the move-by-portal packet the client applies
    /// for any server placed move. Null when the argument is not three numbers.
    /// </summary>
    public static string PlaceLine(string arg)
    {
        var p = arg.Split(new[] { ' ', ',', ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 3 || !p.All(IsCoord)) return null;
        return $"/coord {p[0]} {p[1]} {p[2]} --force";
    }

    static bool IsCoord(string s)
    {
        if (s.StartsWith('~')) return s.Length == 1 || float.TryParse(s[1..], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    /// <summary>The map point of a "place:" argument with no relative part; null for a relative or a malformed one.</summary>
    public static (float X, float Y, float Z)? PlacePoint(string arg)
    {
        var p = arg.Split(new[] { ' ', ',', ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length != 3 || p.Any(s => s.StartsWith('~'))) return null;
        if (!p.All(IsCoord)) return null;
        float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        return (F(p[0]), F(p[1]), F(p[2]));
    }

    /// <summary>"sysshop:N" or "sysshop:N:close": the shop tab N (1-9 or more, the client's ToggleShopTab argument); the second form
    /// is the same tab asked once more, which the client answers by closing the shop. Null when the tab is not a number.</summary>
    public static (int Tab, bool Close)? SysShop(string arg)
    {
        var p = arg.Split(':');
        if (!int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tab) || tab < 0) return null;
        if (p.Length == 1) return (tab, false);
        return p.Length == 2 && p[1] == "close" ? (tab, true) : null;
    }

    /// <summary>"displayimage:xml" or "displayimage:name=xml": the xml of the ranking answer (an element with the name, rank, trophy,
    /// score and build_point attributes); a comma or pipe inside it is written %2C or %7C. The name part picks the object by its name.</summary>
    public static (string Name, string Xml)? DisplayImage(string arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return null;
        string name = "";
        int lt = arg.IndexOf('<');
        if (lt > 0)
        {
            string head = arg[..lt];
            if (!head.EndsWith('=')) return null;
            name = head[..^1];
        }
        else if (lt < 0) return null;
        return (name, Decode(arg[lt..]));
    }

    /// <summary>The GM item line of an equip step: "/item id" and the options of the step's third part, as written ("--limit-break 30").</summary>
    public static string ItemLine(int id, string options) => string.IsNullOrWhiteSpace(options) ? $"/item {id}" : $"/item {id} {options.Trim()}";

    /// <summary>The name part "type1" to "type5" of a displayimage step picks the objects of that display type (1 and 3 a guild's flag, 2, 4 and 5 a character's) instead of one object by name.</summary>
    public static int? DisplayType(string name) =>
        name.StartsWith("type", StringComparison.Ordinal) && name.Length == 5 && name[4] is >= '1' and <= '5' ? name[4] - '0' : null;

    /// <summary>The trigger step's kinds and what each takes after the id: camera:id:on|off, cameras:id;id:end (or 1/0), actor:id:show|hide[:anim],
    /// summary:id:show|hide[:text id[:ms]] (the guide summary of a trigger's ShowGuideSummary / HideGuideSummary; the text id is the id by default).</summary>
    public static readonly string[] TriggerKinds = { "camera", "cameras", "actor", "summary" };

    /// <summary>
    /// "trigger:kind:id:args": the Trigger packet body (the packet's type byte and its events, no opcode) for the kind. The id is
    /// a number, or "first" which the caller resolves to the first trigger object of that kind the field holds. The type is 3
    /// (an object update) for camera and actor, 5 (the camera object list) for cameras; both types are numbered alike in the
    /// KMS and the GMS2 data. The summary is the Ui type, 9 on the KMS wire and 8 on the GMS2 one (<see cref="Ms2.Net.Packets.TriggerObjects.ClientType"/>),
    /// sub 2 with the id, the text id and the duration, or sub 3 with the id. Null when the step does not parse.
    /// </summary>
    public static byte[] TriggerBody(string arg, Func<string, int> firstOf, bool gms2 = false)
    {
        var p = arg.Split(':');
        if (p.Length < 3 || !TriggerKinds.Contains(p[0]) || OnWord(p[2]) is not bool isOn) return null;
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms, Encoding.Unicode);
        bool on() => isOn;
        int Id(string s) => s == "first" ? firstOf(p[0] == "cameras" ? "camera" : p[0]) : int.Parse(s, CultureInfo.InvariantCulture);
        try
        {
            switch (p[0])
            {
                case "camera":
                    w.Write((byte)3); w.Write(Id(p[1])); w.Write((byte)(on() ? 1 : 0));
                    break;
                case "cameras":
                {
                    var ids = p[1].Split(';', StringSplitOptions.RemoveEmptyEntries).Select(Id).ToArray();
                    w.Write((byte)5); w.Write((byte)ids.Length);
                    foreach (int i in ids) w.Write(i);
                    w.Write((byte)(on() ? 1 : 0));
                    break;
                }
                case "summary":
                    w.Write((byte)(gms2 ? Ms2.Net.Packets.TriggerObjects.Ui - 1 : Ms2.Net.Packets.TriggerObjects.Ui));
                    w.Write(on() ? Ms2.Net.Packets.TriggerObjects.UiShowSummary : Ms2.Net.Packets.TriggerObjects.UiHideSummary);
                    w.Write(Id(p[1]));
                    if (on()) { w.Write(p.Length > 3 ? Id(p[3]) : Id(p[1])); w.Write(p.Length > 4 ? Id(p[4]) : 0); }
                    break;
                case "actor":
                {
                    string anim = p.Length > 3 ? p[3] : "";
                    w.Write((byte)3); w.Write(Id(p[1])); w.Write((byte)(on() ? 1 : 0));
                    w.Write((ushort)anim.Length);
                    foreach (char c in anim) w.Write((ushort)c);
                    break;
                }
            }
        }
        catch (Exception e) when (e is FormatException or OverflowException) { return null; }
        return ms.ToArray();
    }

    /// <summary>The on/off part of a trigger step: 1, on, show or end; 0, off or hide. Another word is not a trigger step.</summary>
    static bool? OnWord(string s) => s switch { "1" or "on" or "show" or "end" => true, "0" or "off" or "hide" => false, _ => null };

    /// <summary>"mobs[:secs[:min]]": waits up to <c>secs</c> (default 20) for at least <c>min</c> (default 1) live npcs on the field,
    /// then lists them. Null when the step is not this one or a part is bad.</summary>
    public static (int Secs, int Min)? Mobs(string step)
    {
        if (!IsWord(step, "mobs")) return null;
        var p = step.Split(':');
        if (p.Length > 3) return null;
        int secs = 20, min = 1;
        if (p.Length > 1 && (!Num(p[1], out secs) || secs < 0)) return null;
        if (p.Length > 2 && (!Num(p[2], out min) || min < 0)) return null;
        return (secs, min);
    }

    /// <summary>Which npcs a kill step takes: one npc row id, any attackable npc (a non-boss first), or an attackable boss.</summary>
    public enum KillPick { Id, Any, Boss }

    /// <summary>A parsed kill step: what it takes (<see cref="Id"/> is the row id for <see cref="KillPick.Id"/>, 0 otherwise) and how many.</summary>
    public readonly record struct KillStep(KillPick Pick, int Id, int Count);

    /// <summary>"kill:&lt;npc id|any|boss&gt;[:count]": the npcs to kill and how many (default 1). "any" takes the nearest attackable npc
    /// that is no boss and a boss only when no other is left, so a first fight is not with the room's boss; "boss" takes an attackable
    /// boss only. Null when the target is not a positive id, "any" or "boss", the count is not a positive number, or a part is left over.</summary>
    public static KillStep? Kill(string step)
    {
        if (!step.StartsWith("kill:", StringComparison.Ordinal)) return null;
        var p = step.Split(':');
        if (p.Length > 3) return null;
        int id = 0, count = 1;
        var pick = p[1] switch { "any" => KillPick.Any, "boss" => KillPick.Boss, _ => KillPick.Id };
        if (pick == KillPick.Id && (!Num(p[1], out id) || id < 1)) return null;
        if (p.Length > 2 && (!Num(p[2], out count) || count < 1)) return null;
        return new KillStep(pick, id, count);
    }

    /// <summary>The npc a kill step goes for among the alive <paramref name="npcs"/>: those the step takes (<see cref="Kill"/>), the
    /// non-bosses first for "any" (by the npc row's boss flag, NpcRow.IsBoss = CNpcData::IsBoss), then the nearest. Null when none fits.</summary>
    public static T KillTarget<T>(KillStep k, System.Collections.Generic.IEnumerable<T> npcs, Func<T, int> rowId, Func<T, bool> attackable,
        Func<T, bool> boss, Func<T, float> distanceSquared) where T : class
    {
        T best = null; bool bestBoss = false; float bestD = 0;
        foreach (var n in npcs)
        {
            bool takes = k.Pick switch { KillPick.Id => rowId(n) == k.Id, KillPick.Boss => attackable(n) && boss(n), _ => attackable(n) };
            if (!takes) continue;
            bool b = k.Pick == KillPick.Any && boss(n);
            float d = distanceSquared(n);
            if (best == null || (bestBoss && !b) || (bestBoss == b && d < bestD)) { best = n; bestBoss = b; bestD = d; }
        }
        return best;
    }

    /// <summary>A parsed tame step: the bag item used (a taming candy or a trap), the wild pet's npc row id (0: any wild pet), whether
    /// it takes a pet whose taming point is already at the maximum (a pacified one, for the trap) and the most uses.</summary>
    public readonly record struct TameStep(int Item, int Pet, bool Tamed, int Uses);

    /// <summary>"tame:&lt;item id&gt;[:&lt;pet npc id|any|tamed&gt;[:uses]]": the bag item to use on the nearest wild field pet, which pet
    /// (default any: a pet below the maximum taming point; tamed: a pet at it) and the most uses (default 12: a candy's splash
    /// gives 1000 of the 10000 taming points). Null when the item or the pet id is not a positive number, the uses are not a
    /// positive number, or a part is left over.</summary>
    public static TameStep? Tame(string step)
    {
        if (!step.StartsWith("tame:", StringComparison.Ordinal)) return null;
        var p = step.Split(':');
        if (p.Length > 4) return null;
        int item, pet = 0, uses = 12;
        bool tamed = p.Length > 2 && p[2] == "tamed";
        if (!Num(p[1], out item) || item < 1) return null;
        if (p.Length > 2 && p[2] is not ("any" or "tamed") && (!Num(p[2], out pet) || pet < 1)) return null;
        if (p.Length > 3 && (!Num(p[3], out uses) || uses < 1)) return null;
        return new TameStep(item, pet, tamed, uses);
    }

    /// <summary>The pet a tame step goes for: a wild one (owner 0; an owned pet or an npc, owner -1, is never one), of the step's
    /// npc row id unless it takes any, below the maximum taming point (at it for tamed), the nearest. Null when none fits.</summary>
    public static T TameTarget<T>(TameStep t, System.Collections.Generic.IEnumerable<T> npcs, Func<T, int> rowId, Func<T, int> petOwner,
        Func<T, bool> atMaxPoint, Func<T, float> distanceSquared) where T : class
    {
        T best = null; float bestD = 0;
        foreach (var n in npcs)
        {
            if (petOwner(n) != 0 || t.Pet != 0 && rowId(n) != t.Pet || atMaxPoint(n) != t.Tamed) continue;
            float d = distanceSquared(n);
            if (best == null || d < bestD) { best = n; bestD = d; }
        }
        return best;
    }

    /// <summary>Where a trap's thrower stands: the skill slot refuses a main type 0x11 skill (a trap) while a pet the player tames is
    /// within its trap area distance (skillslot.cpp:3305-3310, WorldService::FindPetByKind, worldservice_1.cpp:6555), and the trap
    /// lies at the thrower's feet for the pet to walk into. So the point on the line from the pet through the player (straight
    /// back from the pet when they stand on one spot) that is <paramref name="margin"/> past the area, across (x, z).</summary>
    public static (float X, float Z) TrapStandoff(float petX, float petZ, float pcX, float pcZ, float area, float margin)
    {
        float dx = pcX - petX, dz = pcZ - petZ, len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 1e-3f) { dx = 0; dz = 1; len = 1; }
        float r = area + margin;
        return (petX + dx / len * r, petZ + dz / len * r);
    }

    /// <summary>"box:all[:secs per box]": how long to wait in each trigger box for an attackable npc (default 4). Null when the step
    /// is not this one or the wait is not a positive number.</summary>
    public static int? BoxAll(string step)
    {
        if (!IsWord(step, "box:all")) return null;
        var p = step.Split(':');
        if (p.Length > 3) return null;
        int secs = 4;
        if (p.Length > 2 && (!Num(p[2], out secs) || secs < 1)) return null;
        return secs;
    }

    /// <summary>"skipscene[:chapters[:wait seconds]]": the most cut scene chapters to skip (default 12) and how long to wait for the next
    /// one to start after an answered box (default 8). Null when a part is not a positive number.</summary>
    public static (int Chapters, int WaitSecs)? SkipScene(string step)
    {
        if (!IsWord(step, "skipscene")) return null;
        var p = step.Split(':');
        int chapters = 12, wait = 8;
        if (p.Length > 3) return null;
        if (p.Length > 1 && (!Num(p[1], out chapters) || chapters < 1)) return null;
        if (p.Length > 2 && (!Num(p[2], out wait) || wait < 1)) return null;
        return (chapters, wait);
    }

    /// <summary>What a kill step saw of one target over its presses.</summary>
    public readonly record struct KillFacts(
        bool Died, bool FieldChanged, bool PcDead, int Presses, int Casts, int DisabledPresses, int InvulnerablePresses,
        int FarPresses, int Numbers, long HpFirst, long HpLast, bool TimedOut);

    /// <summary>The reason a kill step gives when its target did not die: the first cause that holds, from the pc's own state to the
    /// target's, so a boss that cannot be hurt is not blamed on the press count.</summary>
    public static string KillWhy(KillFacts f)
    {
        if (f.Died) return "died";
        if (f.FieldChanged) return "the field changed before it died";
        if (f.PcDead) return "pc disabled: the own pc died";
        if (f.Presses > 0 && f.Casts == 0)
            return f.DisabledPresses > 0 ? $"pc disabled: stunned, knocked down or dead for {f.DisabledPresses} of {f.Presses} presses, no cast went out"
                : $"no cast went out in {f.Presses} presses (key unbound, cooldown or a skill still running)";
        if (f.Numbers == 0 && f.InvulnerablePresses > 0) return $"boss invulnerable: no damage number in {f.Presses} presses, {f.InvulnerablePresses} of them with its invincible flag set";
        if (f.Numbers == 0 && f.FarPresses > 0) return $"out of reach: no damage number, {f.FarPresses} of {f.Presses} presses from beyond reach";
        if (f.Numbers == 0) return $"no damage number in {f.Presses} presses (casts {f.Casts}): the casts missed or the target is not hit";
        string hp = f.HpFirst > 0 ? $", hp {f.HpFirst} to {f.HpLast}" : "";
        return f.HpLast >= f.HpFirst && f.HpFirst > 0 ? $"boss not hurt: {f.Numbers} numbers but hp did not fall{hp} (shield or heal)"
            : $"{(f.TimedOut ? "time" : "press")} limit reached with the target alive{hp}, {f.Numbers} numbers";
    }
}
