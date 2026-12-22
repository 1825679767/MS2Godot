using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Ms2Godot.Tests;

/// <summary>
/// Every static field of the game and its libraries whose type can hold translated text. A type can when it is the string tables
/// (GameStrings), when it is made from a language (a constructor or a static method giving it takes a string or string list named
/// "language..."), or when it is made from such a type (a constructor takes one, or it has an instance field of one); a list, dictionary, lazy or task of one counts too.
/// Such a field keeps the language it was read in for the process, so it must be a LanguageTable or stand in <see cref="Known"/>
/// with the reason it cannot go stale. By reflection only (types by name), so it needs nothing of the holders themselves.
/// Not seen: a static of plain strings (or of a type that takes the strings themselves), and a delegate over a table.
/// </summary>
static class StaticTextCensus
{
    const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    /// <summary>"Type.field" and why it is right after a language switch.</summary>
    public static readonly Dictionary<string, string> Known = new()
    {
        // keyed by the language or by a table of it
        ["Ms2.Devtools.ItemCatalog.shared"] = "one per GameTables, which are per language",
        ["Ms2.Formats.World.NpcTable.shared"] = "one slot that knows its language and is read again for another",
        ["Ms2.Ui.GameTables.shared"] = "one per language",
        ["Ms2.Ui.Guide.GuideStrings.shared"] = "one per language",
        ["Ms2.Ui.PlayerText.dpsNoticeMatchers"] = "one per GameTables, which are per language",
        ["Ms2Godot.DataCache.questTables"] = "the key has the language; weak",
        ["Ms2Godot.Ui.HudScene.questNavigationMaps"] = "one per quest table, which is per language",
        ["Ms2Godot.Ui.TextNode.SharedText"] = "laid out lines, keyed by the text itself",
        ["Ms2Godot.Ui.WindowTables.sets"] = "each window table per language",
        // no text in them
        ["Ms2.Ui.GameTables.Empty"] = "no rows",
        ["Ms2.Ui.Items.ItemDescriptionTable.Empty"] = "no rows",
        ["Ms2.Ui.VipTable.Empty"] = "no rows",
        ["Ms2Godot.GameTts.LoggingTtsBackend.SyntheticVoices"] = "the voice list of the logging speech backend",
        // given their tables by each scene, and a switch shows from the next scene
        ["Ms2.Ui.KeyTable.Game"] = "each HUD sets its own and clears it when it goes",
        ["Ms2.Ui.PadInput.Shared"] = "its key table is given at each poll",
        ["Ms2Godot.Ui.HudScene.ChatLog"] = "each HUD gives its model, name checker and emoticons; the lines are what was said",
        ["Ms2Godot.Ui.HudScene.offlineAchieves"] = "records only; the texts are HudScene.AchieveTextsFor",
        ["Ms2Godot.Ui.HudScene.offlineGuild"] = "each HUD gives its tables (HudScene.GuildState)",
        ["Ms2Godot.Ui.HudScene.offlineMails"] = "its texts are given at each open",
        ["Ms2Godot.Net.LiveSession.Instance"] = "the books' texts are given by each HUD (mails, guild, emoticons, trophies), its own calls ask the current tables",
        ["Ms2Godot.World.NpcTalk.sandboxQuests"] = "its rules take the quest table in use at each access (SandboxQuests.Use)",
        // nodes of one scene, gone with it
        ["Ms2Godot.CreativeMenu.Current"] = "a scene's node",
        ["Ms2Godot.Field.Active"] = "a scene's node",
        ["Ms2Godot.Field.dayNightOwner"] = "a scene's node",
        ["Ms2Godot.Net.EffectPreload.inTree"] = "a scene's nodes",
        ["Ms2Godot.Net.LiveBanners.Live"] = "a scene's node",
        ["Ms2Godot.Net.LiveBuffBalloons.Live"] = "a scene's node",
        ["Ms2Godot.Net.LiveMasteryMarks.Live"] = "a scene's node",
        ["Ms2Godot.Net.LiveShieldBars.Live"] = "a scene's node",
        ["Ms2Godot.Net.LiveTamingBars.Live"] = "a scene's node",
        ["Ms2Godot.Ui.Create.CharacterCreateScene.current"] = "a scene's node",
        ["Ms2Godot.Ui.MovieDialog.Live"] = "the open windows",
        ["Ms2Godot.World.BreedingAnimalLayer.Live"] = "a scene's node",
        ["Ms2Godot.World.FieldContents.Current"] = "a scene's node",
        ["Ms2Godot.World.FieldContents.carried"] = "the loading cover between two scenes",
        ["Ms2Godot.World.FieldContents.shownCover"] = "the loading cover between two scenes",
        ["Ms2Godot.World.NpcEmoticons.Live"] = "a scene's node",
        ["Ms2Godot.World.NpcTalk.Current"] = "a scene's node",
        ["Ms2Godot.World.NurturingPetLayer.Live"] = "a scene's node",
        // layers of the whole session
        ["Ms2Godot.Ui.MessageBoxLayer.instance"] = "takes the new tables at GameOptions.LanguageSwitched",
        ["Ms2Godot.Ui.MouseCursorLayer.instance"] = "a cursor movie without text",
        ["Ms2Godot.Ui.ScreenReaderLayer.instance"] = "reads what the open window shows",
        ["Ms2Godot.Ui.TooltipLayer.instance"] = "takes the new tables at GameOptions.LanguageSwitched",
    };

    /// <summary>The fields that hold text and are neither a LanguageTable nor known, and the known ones that are gone; with the
    /// number of LanguageTable fields and of fields looked at.</summary>
    public static (List<string> Unknown, List<string> Gone, int Tables, int Fields) Run()
    {
        var types = Assemblies().SelectMany(TypesOf).Where(t => t.Namespace?.StartsWith("Ms2Godot.Tests", StringComparison.Ordinal) != true).ToArray();
        var text = TextTypes(types);
        var unknown = new List<string>();
        var left = new HashSet<string>(Known.Keys);
        int tables = 0, fields = 0;
        foreach (var t in types)
        {
            if (t.ContainsGenericParameters) continue;
            foreach (var f in t.GetFields(AnyStatic))
            {
                fields++;
                if (IsHolder(f.FieldType)) { tables++; continue; }
                if (!Holds(f.FieldType, text)) continue;
                string name = $"{t.FullName?.Replace('+', '.')}.{Plain(f.Name)}";
                if (!left.Remove(name)) unknown.Add($"{name} ({Show(f.FieldType)})");
            }
        }
        unknown.Sort(StringComparer.Ordinal);
        return (unknown, left.OrderBy(n => n, StringComparer.Ordinal).ToList(), tables, fields);
    }

    static IEnumerable<Assembly> Assemblies()
    {
        var game = typeof(StaticTextCensus).Assembly;
        var seen = new HashSet<string> { game.GetName().Name };
        var todo = new Queue<Assembly>();
        todo.Enqueue(game);
        while (todo.TryDequeue(out var a))
        {
            yield return a;
            foreach (var r in a.GetReferencedAssemblies())
                if (r.Name!.StartsWith("Ms2", StringComparison.Ordinal) && seen.Add(r.Name))
                    todo.Enqueue(System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(game)!.LoadFromAssemblyName(r));
        }
    }

    static IEnumerable<Type> TypesOf(Assembly a)
    {
        try { return a.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null); }
    }

    static bool IsHolder(Type t) => t.IsGenericType && t.GetGenericTypeDefinition().Name == "LanguageTable`1";

    static HashSet<Type> TextTypes(Type[] types)
    {
        var text = new HashSet<Type>();
        foreach (var t in types)
        {
            if (t.Name == "GameStrings" || t.GetConstructors(AnyInstance).Any(TakesLanguage)) text.Add(t);
            foreach (var m in t.GetMethods(AnyStatic))
                if (m.ReturnType.Assembly == t.Assembly && !m.ReturnType.IsEnum && !m.ReturnType.IsPrimitive && TakesLanguage(m)) text.Add(m.ReturnType);
        }
        for (bool more = true; more;)
        {
            more = false;
            foreach (var t in types)
                if (!text.Contains(t) && t.GetConstructors(AnyInstance).Any(c => c.GetParameters().Any(p => Holds(p.ParameterType, text)))
                    || !text.Contains(t) && t.GetFields(AnyInstance).Any(f => Holds(f.FieldType, text)))
                    more |= text.Add(t);
        }
        return text;
    }

    static bool TakesLanguage(MethodBase m) => m.GetParameters().Any(p =>
        p.Name?.Contains("lang", StringComparison.OrdinalIgnoreCase) == true && (p.ParameterType == typeof(string)
            || typeof(IEnumerable<string>).IsAssignableFrom(p.ParameterType)));

    // the type or one it is made of; a delegate is not looked into
    static bool Holds(Type t, HashSet<Type> text)
    {
        if (text.Contains(t)) return true;
        if (typeof(Delegate).IsAssignableFrom(t)) return false;
        if (t.HasElementType) return Holds(t.GetElementType()!, text);
        return t.IsGenericType && (text.Contains(t.GetGenericTypeDefinition()) || t.GetGenericArguments().Any(a => Holds(a, text)));
    }

    // an auto property's field by the property's name
    static string Plain(string field) => field.StartsWith('<') && field.IndexOf('>') is var end and > 1 ? field[1..end] : field;

    static string Show(Type t) => !t.IsGenericType ? t.Name
        : $"{t.Name.Split('`')[0]}<{string.Join(", ", t.GetGenericArguments().Select(Show))}>";
}
