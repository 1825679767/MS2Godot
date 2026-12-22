using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Scene check (res://tests/language_tables.tscn): no table keeps the old language's text after a switch without a restart.
///  1. <see cref="StaticTextCensus"/>: a static field that can hold translated text is a <see cref="LanguageTable"/>, or has a reason
///     there. A new one that is neither fails here.
///  2. Every <see cref="LanguageTable"/> is filled, the language switched (GMS2: the game's own switch; a data set that offers one
///     language: the holders asked with each string folder it ships), and each must be in the new language with other text.
///  3. The readers: an npc's name and script table, the quest names, and per HUD the trophy names, the guild seasons and the chat emoticons,
///     with the session living on over the switch; all against tables read afresh.
///  4. Two characters after each other: a mail's $MyPCName$ is the name of the one who plays.
///  5. What the switch costs, and 0 bytes for asking a held table.
/// Data: MS2_DATA and MS2_GMS2_DATA, each one that is set.
/// </summary>
public partial class LanguageTablesCheck : Node
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly string[] Folders = { "kr", "en", "jp", "cn", "fr", "de", "pt", "es" };
    static readonly int[] Npcs = { 11000001, 11000006, 11000015, 11000031, 11000044, 11000064, 11000075, 11000119, 11000251 };

    int failures;

    void Fail(string msg) { failures++; GD.Print("language tables: FAIL " + msg); }
    void Expect(bool ok, string msg) { if (!ok) Fail(msg); }
    static string Ms(long from) => Stopwatch.GetElapsedTime(from).TotalMilliseconds.ToString("0.0") + " ms";

    public override void _Ready()
    {
        try
        {
            Census();
            int sets = 0;
            string had = System.Environment.GetEnvironmentVariable("MS2_DATA");
            foreach (var data in new[] { had, System.Environment.GetEnvironmentVariable("MS2_GMS2_DATA") }.Distinct())
            {
                if (string.IsNullOrEmpty(data) || !Directory.Exists(data)) continue;
                System.Environment.SetEnvironmentVariable("MS2_DATA", data);
                GameOptions.ReloadAfterImport();
                sets++;
                Walk(PackSet.Shared(Settings.DataDir));
            }
            if (sets == 0) GD.Print("language tables: no data set (MS2_DATA, MS2_GMS2_DATA): the census only");
        }
        catch (Exception e) { Fail("exception " + e); }
        GD.Print(failures == 0 ? "language tables: PASS" : $"language tables: {failures} FAIL");
        GetTree().Quit(failures == 0 ? 0 : 1);
    }

    void Census()
    {
        var c = StaticTextCensus.Run();
        foreach (var f in c.Unknown)
            Fail($"{f} is a static that can hold translated text: make it a LanguageTable (TextTables), or give the reason it cannot go stale in StaticTextCensus.Known");
        foreach (var f in c.Gone) Fail($"{f} stands in StaticTextCensus.Known, but no such field can hold text any more");
        int held = typeof(TextTables).GetFields(BindingFlags.Static | BindingFlags.Public).Count(f => typeof(LanguageTable).IsAssignableFrom(f.FieldType));
        Expect(c.Tables >= held && held > 0, $"the census sees {c.Tables} language tables, TextTables has {held}");
        GD.Print($"language tables: census of {c.Fields} static fields: {c.Tables} language tables, {StaticTextCensus.Known.Count} others with a reason, {c.Unknown.Count} unknown");
    }

    void Walk(PackSet packs)
    {
        string set = $"region {GameOptions.RegionIndex}";
        var folders = Folders.Where(l => packs.List("Xml").Any(e => e.StartsWith($"string/{l}/", StringComparison.OrdinalIgnoreCase))).ToArray();
        var offered = GameOptions.OfferedLanguages;
        GD.Print($"language tables: {set}: string folders {string.Join(",", folders)}, offered {string.Join(",", offered)}");
        // HudScene per scene, the session over both
        var instance = typeof(LiveSession).GetProperty("Instance", BindingFlags.Static | BindingFlags.Public)!;
        var before = instance.GetValue(null);
        instance.SetValue(null, new LiveSession());
        try
        {
            MailNames(packs, set);
            if (offered.Length >= 2) Switch(packs, set, offered[0], offered[^1]);
            else if (folders.Length >= 2) AskEach(packs, set, folders);
            else GD.Print($"language tables: {set}: one language, no switch to walk");
        }
        finally { instance.SetValue(null, before); }
    }

    // ---- 2: the holders ----

    void Switch(PackSet packs, string set, int first, int second)
    {
        GameOptions.ConfirmLanguage(first);
        string a = GameOptions.StringLanguage;
        var tables = LanguageTable.All;
        var old = tables.ToDictionary(t => t, t => t.Value(packs, a));
        var oldText = tables.ToDictionary(t => t, t => Texts(old[t]));
        var oldReaders = Readers(packs);
        SessionTables(packs, set, a);

        long at = Stopwatch.GetTimestamp();
        Expect(GameOptions.SwitchLanguageNow(second), $"{set}: switch to {second}");
        string main = Ms(at), b = GameOptions.StringLanguage;
        foreach (var t in tables) Expect(t.Language == b, $"{set}: {t.Name} holds {t.Language} after the switch to {b}");
        foreach (var t in tables) t.Value(packs, b);
        string all = Ms(at);
        at = Stopwatch.GetTimestamp();
        foreach (var t in tables)
        {
            var now = t.Value(packs, b);
            Expect(!ReferenceEquals(now, old[t]), $"{set}: {t.Name} is the {a} object after the switch to {b}");
            CompareText($"{set}: {t.Name}", a, oldText[t], b, Texts(now));
        }
        GD.Print($"language tables: {set}: {a} -> {b}: {main} on the main thread, {all} until the worker has read all {tables.Length}");

        var readers = Readers(packs);
        var fresh = Fresh(packs, b);
        foreach (var (what, text) in readers)
        {
            Expect(text != oldReaders[what] && text.Length > 0, $"{set}: {what} after the switch to {b} is still: {oldReaders[what]}");
            if (fresh.TryGetValue(what, out var want)) Expect(text == want, $"{set}: {what} is '{text}', a fresh read gives '{want}'");
        }

        SessionTables(packs, set, b);

        // back, with the time a player needs until the first use: nothing is read then
        Expect(GameOptions.SwitchLanguageNow(first), $"{set}: switch back");
        System.Threading.Thread.Sleep(6000);
        at = Stopwatch.GetTimestamp();
        foreach (var t in tables) t.Value(packs, a);
        GD.Print($"language tables: {set}: first use of all {tables.Length} six seconds after the switch: {Ms(at)}");
        foreach (var (what, text) in Readers(packs)) Expect(text == oldReaders[what], $"{set}: {what} after the switch back is '{text}', was '{oldReaders[what]}'");

        SessionTables(packs, set, a);

        // 5: a held table costs nothing
        string lang = GameOptions.StringLanguage;
        long bytes = CheckAlloc.Least(() =>
        {
            for (int i = 0; i < 1000; i++) { TextTables.Quests.Get(packs, lang); TextTables.Quests.TryGet(lang, out _); TextTables.NpcScripts.Get(packs, lang); }
        });
        Expect(bytes == 0, $"{set}: 3000 asks of held tables allocate {bytes} B");
    }

    // A data set that offers one language, but ships more string folders: the holders alone.
    void AskEach(PackSet packs, string set, string[] folders)
    {
        foreach (var t in LanguageTable.All)
        {
            // the folder whose texts differ most: a folder without the text gives the first one's
            string a = folders[0], other = null;
            var one = t.Value(packs, a);
            var oneText = Texts(one);
            int least = int.MaxValue;
            foreach (string b in folders.Skip(1))
            {
                var two = t.Value(packs, b);
                Expect(t.Language == b && !ReferenceEquals(one, two), $"{set}: {t.Name} asked for {b} holds {t.Language}");
                int same = Texts(two).Count(oneText.Contains);
                if (same < least) (least, other) = (same, b);
            }
            GD.Print($"language tables: {set}: {t.Name}: {oneText.Count} texts {a}, {least} the same in {other}");
            Expect(oneText.Count > 0 && least < oneText.Count, $"{set}: {t.Name}: the texts of {a} in every folder");
        }
    }

    // The two languages' texts share some (names, untranslated rows), never most of them.
    void CompareText(string what, string a, HashSet<string> one, string b, HashSet<string> two)
    {
        int same = one.Count(two.Contains);
        GD.Print($"language tables: {what}: {one.Count} texts {a}, {two.Count} {b}, {same} the same");
        Expect(one.Count > 0 && two.Count > 0, $"{what}: no text found in it");
        Expect(same < one.Count, $"{what}: all its texts are the same in {a} and {b}");
    }

    // The texts (strings with a space) an object reaches, breadth first by reflection, bounded.
    static HashSet<string> Texts(object root)
    {
        var found = new HashSet<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<object>();
        if (root is Ms2.Formats.World.NpcScriptTable scripts) found.UnionWith(scripts.ScriptTexts.Where(s => s.Contains(' ')).Take(4000));   // held packed
        void Add(object o)
        {
            if (o is string s) { if (s.Contains(' ')) found.Add(s); return; }
            if (o == null || o is Delegate or Type or PackSet or GodotObject or System.Threading.Tasks.Task or System.Threading.Thread) return;
            var t = o.GetType();
            if (t.IsPrimitive || t.IsEnum || t.IsPointer) return;
            if (t.IsValueType || seen.Add(o)) queue.Enqueue(o);
        }
        Add(root);
        for (int n = 0; n < 200_000 && found.Count < 4000 && queue.TryDequeue(out var o); n++)
        {
            if (o is Array { Rank: 1 } arr)
            {
                var e = arr.GetType().GetElementType()!;
                if (e.IsPrimitive || e.IsPointer) continue;
                foreach (var x in arr) Add(x);
                continue;
            }
            for (var t = o.GetType(); t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(Priv | BindingFlags.DeclaredOnly))
                    if (!f.FieldType.IsPrimitive && !f.FieldType.IsPointer && !f.FieldType.IsByRefLike) Add(f.GetValue(o));
        }
        return found;
    }

    // ---- 3: the readers ----

    static Dictionary<string, string> Readers(PackSet packs)
    {
        var hud = Hud(packs, "Reader");
        try
        {
            var achieves = (AchieveTexts)Call(hud, "AchieveTextsFor", new AchieveBook(new Dictionary<int, AchieveData>()));
            return new()
            {
                ["npc names"] = Join(Npcs.Select(n => NpcTalk.NpcDisplayName(packs, n))),
                ["quest names"] = Join(Quests.Select(q => NpcTalk.ClientQuests(packs).QuestName(q))),
                ["trophy names"] = Join(Trophies(packs).Select(achieves.Name)),
            };
        }
        finally { hud.Free(); }
    }

    // The session's guild book and emoticon state outlive a HUD. By the table, not its text: both data sets ship the same emoticon
    // words in every language, and the GMS2 one has no guild season.
    void SessionTables(PackSet packs, string set, string language)
    {
        var hud = Hud(packs, "Reader");
        try
        {
            Expect(ReferenceEquals(((GuildBook)Call(hud, "GuildState")).Seasons, WindowTables.GuildTables(packs, language).Seasons),
                $"{set}: the guild book's seasons are not the table of {language}");
            Expect(ReferenceEquals(((Ms2.Ui.ChatEmoticons.ChatEmoticonState)Call(hud, "ChatEmoticonStateOf")).Table, GameTables.Shared(packs, language).ChatEmoticonData),
                $"{set}: the chat emoticons are not the table of {language}");
        }
        finally { hud.Free(); }
    }

    static Dictionary<string, string> Fresh(PackSet packs, string language)
    {
        var scripts = Ms2.Formats.World.NpcScriptTable.Load(packs, language);
        var quests = DataCache.Quests(packs, DataCache.QuestConfig.Current(packs));
        return new()
        {
            ["npc names"] = Join(Npcs.Select(n => scripts.NpcDisplayName(n))),
            ["quest names"] = Join(Quests.Select(q => quests.QuestName(q))),
        };
    }

    static readonly int[] Quests = { 10000000, 20002391, 40002604, 50001501, 10001550, 60000000 };

    static int[] Trophies(PackSet packs)
    {
        var order = new List<AchieveData>();
        AchieveData.LoadAll(packs, order);
        return order.Take(100).Select(d => d.Id).ToArray();
    }

    static string Join(IEnumerable<string> texts) => string.Join(" | ", texts.Where(t => !string.IsNullOrEmpty(t)));

    // ---- 4: the mails ----

    void MailNames(PackSet packs, string set)
    {
        var first = Hud(packs, "FirstName");
        var second = Hud(packs, "SecondName");
        try
        {
            long at = Stopwatch.GetTimestamp();
            var one = (MailTexts)Call(first, "MailTexts");
            string read = Ms(at);
            Expect(one.ReplaceValueWords("$MyPCName$") == "FirstName", $"{set}: the first character's mail says '{one.ReplaceValueWords("$MyPCName$")}'");
            at = Stopwatch.GetTimestamp();
            var two = (MailTexts)Call(second, "MailTexts");
            GD.Print($"language tables: {set}: the mail texts: {read} for the first scene, {Ms(at)} for the next");
            Expect(two.ReplaceValueWords("$MyPCName$") == "SecondName", $"{set}: the second character's mail says '{two.ReplaceValueWords("$MyPCName$")}'");
            Expect(two.ReplaceObjectAndValueWords("$MyPCName$") == "SecondName", $"{set}: the second character's mail content says '{two.ReplaceObjectAndValueWords("$MyPCName$")}'");
        }
        finally { first.Free(); second.Free(); }
    }

    // A HUD scene that is not in the tree, with its assets and the character
    static HudScene Hud(PackSet packs, string character)
    {
        var hud = new HudScene();
        var model = new UiModel(GameTables.Shared(packs, GameOptions.StringLanguage)) { HasLocalPlayer = true };
        model.Player.Name = character;
        typeof(HudScene).GetField("assets", Priv)!.SetValue(hud, UiAssets.Shared(packs));
        typeof(HudScene).GetField("hudModel", Priv)!.SetValue(hud, model);
        return hud;
    }

    static object Call(HudScene hud, string method, params object[] args) => typeof(HudScene).GetMethod(method, Priv)!.Invoke(hud, args);
}
