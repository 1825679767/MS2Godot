using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Ui;

namespace Ms2.Formats.World;

/// <summary>
/// Npc talk scripts (Xml.m2d : script/npc/npcscript*.xml, the client's LoadNpcTalks). Per &lt;npc id&gt;: the first &lt;select&gt;
/// (the greeting the server opens a plain talk with, talk flag 8), &lt;script id&gt; pages chosen by the server, &lt;job&gt; and
/// &lt;monologue&gt; balloons. Content text is a "$script:&lt;id&gt;$" reference into the script strings
/// (string/&lt;lang&gt;/scriptnpc*.xml; the ids are the same number with or without a leading zero).
/// </summary>
public sealed class NpcScriptTable
{
    /// <summary>
    /// A &lt;content&gt; (CCinematicContent::vfunc_2, scriptcontent.cpp:250, after CScriptContent's text / voiceID / illust :62).
    /// </summary>
    public sealed class Content
    {
        public string Text, VoiceId, Illust;
        /// <summary>The &lt;distractor&gt; choices: the text and the scripts its goto lists ("51", or "61,62,...").</summary>
        public List<(string Text, int[] Goto)> Distractors = new();
        /// <summary>The page had a &lt;distractor&gt; in the file, before <see cref="DropUnreachableChoices"/>: the servers keep every one, so
        /// such a page is a choice page on their side even when the client drops its choices.</summary>
        public bool HadDistractors;
        /// <summary>m_buttonSet ("buttonSet", :253): the page's own button set, which GetTalkButtonSet takes first.</summary>
        public int ButtonSet;
        /// <summary>m_openTalkReward ("openTalkReward", :255): the page shows the talk rewards (FillTalkReward).</summary>
        public bool OpenTalkReward;
        public int FunctionId, OtherNpcTalk, SpeakerNpc, Redirect;
        /// <summary>m_myTalk ("myTalk", scriptcontent.cpp:265, an enum-typed read through FUN_14078ebd0): 2 puts the local player's illust on
        /// the left, any other value on the right (UITalkCinematic::FUN_141b1c720, uitalkcinematic.cpp:674); 0 for none.</summary>
        public int MyTalk;
        public string LeftIllust, RightIllust, SpeakerIllust, ImagePlate, Movie;
        /// <summary>
        /// m_screenEffectMovie / m_screenEffectAction / m_screenEffectValue ("screenEffectMovie", "screenEffectAction",
        /// "screenEffectValue", scriptcontent.cpp:268-270): a screen effect the page plays, such as "mask_black" "fadeout" 2000.
        /// CCinematicComponent::vfunc_5 (cinematiccomponent.cpp:323) hands it to the page as "screenEffect" when the movie is set.
        /// </summary>
        public string ScreenEffectMovie, ScreenEffectAction;
        public int ScreenEffectValue;
        /// <summary>m_questId: the quest of a quest script's page (FUN_140859160, talkscript.cpp:595), 0 for npc scripts.</summary>
        public int QuestId;

        public static Content Parse(XElement c, int questId = 0)
        {
            var ct = new Content
            {
                Text = (string)c.Attribute("text"), VoiceId = (string)c.Attribute("voiceID"), Illust = (string)c.Attribute("illust"),
                ButtonSet = Int(c, "buttonSet"), OpenTalkReward = Bool(c, "openTalkReward"), FunctionId = Int(c, "functionID"),
                OtherNpcTalk = Int(c, "otherNpcTalk"), LeftIllust = (string)c.Attribute("leftIllust"),
                RightIllust = (string)c.Attribute("rightIllust"), SpeakerIllust = (string)c.Attribute("speakerIllust"),
                SpeakerNpc = Int(c, "speakerNpc"), MyTalk = Int(c, "myTalk"), ImagePlate = (string)c.Attribute("imagePlate"), Movie = (string)c.Attribute("movie"),
                Redirect = Int(c, "redirect"), QuestId = questId,
                ScreenEffectMovie = (string)c.Attribute("screenEffectMovie"), ScreenEffectAction = (string)c.Attribute("screenEffectAction"),
                ScreenEffectValue = Int(c, "screenEffectValue"),
            };
            foreach (var d in c.Elements("distractor")) ct.Distractors.Add(((string)d.Attribute("text"), Ints(d, "goto")));
            ct.HadDistractors = ct.Distractors.Count > 0;
            return ct;
        }

        /// <summary>
        /// CCinematicContent::vfunc_3 / vfunc_4 (scriptcontent.cpp:300-360), which FUN_1408559b0 (talkscript.cpp:786) runs on every content once
        /// all the script files are loaded: a choice whose goto lists scripts, none of which the owner (the npc's, or the quest's) has,
        /// is removed. A choice with no goto stays. The client keeps the addresses of the array slots to remove and removes them one by one,
        /// so with two or more dead choices on one page a later address can name a shifted (live) choice or none; no page of either data
        /// set has two (the whole-list test), and this removes exactly the dead ones.
        /// </summary>
        public void DropUnreachableChoices(Func<int, bool> scriptExists)
        {
            HadDistractors |= Distractors.Count > 0;
            Distractors.RemoveAll(d => d.Goto.Length > 0 && !d.Goto.Any(scriptExists));
        }
    }

    public sealed class Script
    {
        public string Kind;          // select, script, job, monologue
        public int Id;
        public bool RandomPick;
        /// <summary>m_tag, the "tag" attribute every kind reads (talkscript.cpp:662-746); FindNpcTalkByTag (@0x140856980) looks it up.</summary>
        public string Tag = "";
        /// <summary>m_questId of a quest script (LoadQuestTalks, talkscript.cpp:660), 0 for npc scripts.</summary>
        public int QuestId;
        /// <summary>
        /// m_popupState / m_popupProp of a &lt;monologue&gt; (FUN_140859320, talkscript.cpp:603; the CTalkScript constructor's
        /// 9 and 100, :187): the balloon kind it is picked for (9 a plain npc, 7 / 8 an affinity npc's) and its weight.
        /// </summary>
        public int PopupState = 9, PopupProp = 100;
        public List<Content> Contents = new();
        /// <summary>m_gotoConditionTalkIds (talkscript.cpp:699-702): the comma list of an npc &lt;script&gt;'s gotoConditionTalkID, the scripts the
        /// client moves on to when a condition of its own holds after the last page; empty on every other script.</summary>
        public int[] GotoConditionTalkIds = Array.Empty<int>();

        /// <summary>GetTalkButtonSet's isLast (talkscript.cpp:872-874): the last page, and no gotoConditionTalkID after it.</summary>
        public bool IsLastPage(int page) => page == Contents.Count - 1 && GotoConditionTalkIds.Length == 0;

        /// <summary>The Maple2 server NpcScriptManager.GetButton, the offline stand-in for the server's set: the page's own set, 9 with
        /// choices, 4 while pages or a gotoConditionTalkID follow, then on the last page 5 for a select talk (flag 8), 6 / 8 / 7 for a
        /// quest's 100 / 200 / 300 script, else 3. Only the last-page test is the client's GetTalkButtonSet (talkscript.cpp:875-877);
        /// that function's own order (flag 8 first, :878) is not this one.</summary>
        public int ButtonSet(int page, int flags, int questId)
        {
            var c = Contents[page];
            if (c.ButtonSet != 0) return c.ButtonSet;
            if (c.Distractors.Count > 0) return 9;
            if (!IsLastPage(page)) return 4;
            if ((flags & 8) != 0) return 5;
            if (questId != 0) return (Id / 100) switch { 1 => 6, 2 => 8, 3 => 7, _ => 3 };
            return 3;
        }

        /// <summary>GetTalkButtonSet (@0x140857990, talkscript.cpp:866) by the talk's flags: flag 8 gives 5, then the page's own set; with
        /// no npc data 0; 9 with choices (0x13 for a script the server sent, CTalkScript::Is88), unless flag 1 talks to an npc of a type
        /// group other than 3; 4 before the last page, and on the last page the type group for flag 1, 3 for flags 2 or 0x20
        /// (FUN_140855cd0), 7 / 6 / 8 by the script id for flag 4, 3 for flag 0x10, else 0 (no buttons, the talk closes).</summary>
        /// <param name="npcTypeGroup">CNpcData::GetNpcTypeGroup (<see cref="NpcRow.NpcTypeGroup"/>), null with no npc data.</param>
        /// <param name="fromPacket">The script came in a packet (m_88), not from the files.</param>
        public int ButtonSetByFlags(int flags, int page, int? npcTypeGroup, bool fromPacket = false)
        {
            if (page < 0 || page >= Contents.Count) return 0;
            var c = Contents[page];
            if ((flags & 8) != 0) return 5;
            if (c.ButtonSet != 0) return c.ButtonSet;
            if (npcTypeGroup is not { } group) return 0;
            bool byType = (flags & 1) != 0;
            if (c.Distractors.Count > 0 && !(byType && group != 3)) return fromPacket ? 0x13 : 9;
            if (!IsLastPage(page)) return 4;
            if (byType) return group;
            if ((flags & (2 | 0x20)) != 0) return 3;
            if ((flags & 4) != 0) return Id >= 300 ? 7 : Id >= 100 && Id < 200 ? 6 : 8;
            return (flags & 0x10) != 0 ? 3 : 0;
        }

        /// <summary>
        /// A plain next on <paramref name="page"/> leads to the following page of this script with the set
        /// <see cref="ButtonSet(int, int, int)"/> gives it, whatever the server holds: a talk (flag 2 or 0x20) or quest (flag 4) script,
        /// not a select (flag 8, whose every page the server answers with set 5), a job or a component talk; the page left a next
        /// page (set 4) with no choices, function, reward or redirect; the page reached with no function (the server runs its
        /// ProcessScriptFunction by the function id), reward, redirect or movie. Both the Maple2 server and its fork answer such a
        /// next by moving its page index one on in the same script and sending it with that set. Not plain: a select or job script, the
        /// page before a gotoConditionTalkID, a page whose choices the client dropped, or a page reached whose every choice it dropped. A page reached may carry choices:
        /// a pick on it still waits for the server.
        /// </summary>
        public bool NextPageIsPlain(int page, int flags, int questId)
        {
            if (Kind != "script" || flags == 0 || (flags & ~(2 | 4 | 0x20)) != 0) return false;
            if (page < 0 || page + 1 >= Contents.Count) return false;
            // the last page before a gotoConditionTalkID: the client gives it a next (4), both servers a close (3), and a server that
            // reads the condition decides by it
            if (page + 1 == Contents.Count - 1 && GotoConditionTalkIds.Length > 0) return false;
            var left = Contents[page];
            var next = Contents[page + 1];
            if (left.HadDistractors || left.Distractors.Count > 0 || left.FunctionId != 0 || left.OpenTalkReward || left.Redirect != 0) return false;
            if (next.HadDistractors && next.Distractors.Count == 0 || next.FunctionId != 0 || next.OpenTalkReward || next.Redirect != 0 || !string.IsNullOrEmpty(next.Movie)) return false;
            return ButtonSet(page, flags, questId) == 4;
        }

        /// <summary>The script the talk moves on to after its last page through gotoConditionTalkID: no condition table exists offline, so
        /// the first listed script the npc has (with a page), null when there is none.</summary>
        public Script GotoConditionTarget(Npc npc) =>
            GotoConditionTalkIds.Select(id => npc?.ById(id)).FirstOrDefault(t => t != null && t.Contents.Count > 0);
    }

    public sealed class Npc
    {
        public int Id;
        public List<Script> Scripts = new();
        public Script Select => Scripts.FirstOrDefault(s => s.Kind == "select");
        /// <summary>
        /// GetNpcPickTalk(npc, 0): the &lt;select&gt; talk as LoadNpcTalks keeps it (talkscript.cpp:735-778). A &lt;select&gt; with no page gets
        /// one empty page, and an npc without a &lt;select&gt; gets a script of one empty page (its id a random free one, 0 here), so the
        /// menu of a flag 8 talk opens for every npc the script files name.
        /// </summary>
        public Script PickSelect => Select is { Contents.Count: > 0 } s ? s : new Script { Kind = "select", Id = Select?.Id ?? 0, Tag = Select?.Tag ?? "", Contents = { new Content() } };
        public Script ById(int id) => Scripts.FirstOrDefault(s => s.Kind == "script" && s.Id == id);
        /// <summary>FindNpcTalkByTag (@0x140856980, talkscript.cpp:372): the first of the npc's s_npcTalks with the tag. Only &lt;script&gt;
        /// talks are in that list (<see cref="InNpcTalks"/>), so the &lt;select&gt; and &lt;job&gt; talks never match, not even the untagged tag "".</summary>
        public Script ByTag(string tag) => Scripts.FirstOrDefault(s => InNpcTalks(s) && s.Tag == tag);
    }

    readonly Dictionary<int, Npc> npcs = new();
    readonly Dictionary<int, List<Script>> monologues = new();     // s_npcAlt
    readonly ScriptStrings strings;
    public int Count => npcs.Count;
    public IEnumerable<Npc> AllNpcs() => npcs.Values;
    public int StringCount => strings.Count;
    /// <summary>The $script:N$ text of <paramref name="id"/>, "" without one.</summary>
    public string ScriptText(long id) => strings.TryGetValue(id, out var v) ? v : "";
    /// <summary>Every $script:N$ text.</summary>
    public IEnumerable<string> ScriptTexts => strings.Values;
    /// <summary>The $script:N$ text of an id as loaded (null text read as empty).</summary>
    internal bool TryScriptText(long id, out string text) => strings.TryGetValue(id, out text);
    readonly GameStrings gameText;
    ReservedWords words;

    /// <summary>What the parse makes (the cache file holds it): the npcs' scripts, the monologues and the script texts.</summary>
    sealed class Parsed
    {
        public Dictionary<int, Npc> Npcs;
        public Dictionary<int, List<Script>> Monologues;
        public ScriptStrings Strings;
    }

    NpcScriptTable(Parsed p, GameStrings text)
    {
        npcs = p.Npcs;
        monologues = p.Monologues;
        strings = p.Strings;
        gameText = text;
    }

    const string CachePiece = "npcscripts";
    static string CacheBuild => Cache.CacheStore.Build(typeof(NpcScriptTable).Assembly);

    /// <summary>The cache configuration: the string languages the texts are read in, in order, and the feature levels the
    /// monologues and the text rows are picked by.</summary>
    static string CacheConfig(PackSet packs, GameStrings text) => $"{string.Join(",", text.Languages)}|{LobbyFeatures.Stamp(packs)}";

    static Parsed Parse(PackSet packs, GameStrings text)
    {
        var t = new NpcScriptTable(packs, text, e => FeatureElements.IsAvailable(packs, e));
        return new Parsed { Npcs = t.npcs, Monologues = t.monologues, Strings = t.strings };
    }

    /// <summary>
    /// The game's table in <paramref name="language"/> (the monologues picked by <see cref="FeatureElements.IsAvailable"/>):
    /// from the install's file (<see cref="Cache.CacheStore"/>, keyed by the Xml archive's hashes, the languages, the feature
    /// levels and the build of this code), else parsed and the file written. The parse reads every npc script file and the
    /// script strings on each session's first field; the file is the parsed scripts and texts. MS2_UICACHE=off parses;
    /// =check parses too and reports the first difference.
    /// </summary>
    public static NpcScriptTable Load(PackSet packs, string language)
    {
        var text = new GameStrings(packs, language);
        return new NpcScriptTable(Cache.CacheStore.Load(packs, CachePiece, CacheConfig(packs, text), CacheBuild, () => Parse(packs, text), _ => { }), text);
    }

    /// <summary>Writes the cache file of <paramref name="language"/>'s table when it is missing (the setup step); true when written.</summary>
    public static bool BuildCache(PackSet packs, string language, Cache.CacheStore cache)
    {
        var text = new GameStrings(packs, language);
        return cache.Ensure(CachePiece, CacheConfig(packs, text), CacheBuild, () => Parse(packs, text));
    }

    /// <param name="available">
    /// IsElementAvailable (the locale and feature test, Ms2.Ui FeatureElements.IsAvailable), which LoadNpcTalks
    /// (talkscript.cpp:704) runs on each &lt;monologue&gt;; null keeps them all.
    /// </param>
    public NpcScriptTable(PackSet packs, GameStrings text, Func<XElement, bool> available = null)
    {
        gameText = text;
        var all = packs.List("Xml").Where(n => n.StartsWith("script/npc/", StringComparison.OrdinalIgnoreCase)
                                               && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).OrderBy(n => n).ToList();
        var tables = all.Where(n => n.StartsWith("script/npc/npcscript", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var entry in tables)
        {
            XDocument x;
            try { x = GameStrings.Parse(packs.Read("Xml", entry)); } catch { continue; }
            foreach (var n in x.Root?.Elements("npc") ?? Enumerable.Empty<XElement>())
                if (int.TryParse((string)n.Attribute("id"), out int id)) AddNpc(packs, id, n, available);
        }
        // GMS2 has no npcscript table: script/npc/<id>.xml per npc, the scripts directly under <ms2>, the id the file's number.
        // A data-shape adapter; the GMS2 client's reader is not in the restored source (STILL-OPEN)
        if (tables.Count == 0)
            foreach (var entry in all)
            {
                string stem = entry[(entry.LastIndexOf('/') + 1)..^4];
                if (!int.TryParse(stem, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int id)) continue;
                XDocument x;
                try { x = GameStrings.Parse(packs.Read("Xml", entry)); } catch { continue; }
                if (x.Root != null) AddNpc(packs, id, x.Root, available);
            }
        // FUN_1408559b0 (talkscript.cpp:788-802): the load filter of the choices, with every file in. It walks s_npcTalks only, and
        // FUN_140856820 looks a goto up there too: so only the pages of the <script> elements are filtered, and only they are targets
        foreach (var npc in npcs.Values)
        {
            var own = new HashSet<int>(npc.Scripts.Where(InNpcTalks).Select(sc => sc.Id));
            foreach (var sc in npc.Scripts)
                if (InNpcTalks(sc))
                    foreach (var c in sc.Contents) c.DropUnreachableChoices(own.Contains);
        }
        // the $script:N$ words: npc scripts' text in scriptnpc*.xml, quest scripts' (QuestScriptTable) in scriptquest_*.xml,
        // one id space (the ids are unique stamps, e.g. 0831180104000004 for quest 90000000's complete talk). The preferred
        // language's text wins, but a localisation marker it holds for a row it has no translation for (the en folder's
        // SCRIPTNPCFUNCTION_1205093910002285_NAME:[F]UnlimitedEnchant, the limit break npc's page) takes the next language's
        // real text, as GameStrings.Table does; a marker no language has a real text for is no text, never the raw key
        var load = new Dictionary<long, string>();
        foreach (var prefix in new[] { "scriptnpc", "scriptquest" })
            foreach (var k in text.Rows(prefix, "key", available: true))
            {
                if (!long.TryParse((string)k.Attribute("id"), out long sid)) continue;
                string name = (string)k.Attribute("name");
                if (!load.TryGetValue(sid, out string had) || (GameStrings.IsUntranslated(had) && !GameStrings.IsUntranslated(name))) load[sid] = name;
            }
        foreach (long sid in load.Where(kv => GameStrings.IsUntranslated(kv.Value)).Select(kv => kv.Key).ToList()) load.Remove(sid);
        strings = new ScriptStrings(load);
    }

    /// <summary>
    /// The $script:N$ texts kept as one block of text with the ids in order beside it: no string object or table entry per
    /// text (about 60k of them, most read only when a talk shows them). The block is UTF-8 or UTF-16, whichever is smaller
    /// for the data's language, so a text comes back exactly as loaded; it is made only when a page asks for it.
    /// </summary>
    internal sealed class ScriptStrings
    {
        readonly long[] ids;
        readonly int[] starts;      // ids.Length + 1 offsets into text or utf8
        readonly char[] text;
        readonly byte[] utf8;

        public ScriptStrings(Dictionary<long, string> all)
        {
            ids = all.Keys.ToArray();
            Array.Sort(ids);
            long chars = 0, bytes = 0;
            foreach (var v in all.Values)
            {
                chars += v?.Length ?? 0;
                bytes += v == null ? 0 : System.Text.Encoding.UTF8.GetByteCount(v);
            }
            starts = new int[ids.Length + 1];
            bool wide = bytes > 2 * chars;
            if (wide) text = new char[chars]; else utf8 = new byte[bytes];
            int at = 0;
            for (int i = 0; i < ids.Length; i++)
            {
                starts[i] = at;
                var v = all[ids[i]] ?? "";
                if (wide) { v.CopyTo(text.AsSpan(at)); at += v.Length; }
                else at += System.Text.Encoding.UTF8.GetBytes(v, utf8.AsSpan(at));
            }
            starts[ids.Length] = at;
        }

        public int Count => ids.Length;
        internal bool Wide => text != null;
        /// <summary>Every text, in id order, each made as it is read.</summary>
        public IEnumerable<string> Values
        {
            get { for (int i = 0; i < ids.Length; i++) yield return At(i); }
        }

        public bool TryGetValue(long id, out string value)
        {
            int i = Array.BinarySearch(ids, id);
            if (i < 0) { value = null; return false; }
            value = At(i);
            return true;
        }

        string At(int i)
        {
            int a = starts[i], n = starts[i + 1] - a;
            return text != null ? new string(text, a, n) : System.Text.Encoding.UTF8.GetString(utf8, a, n);
        }
    }

    /// <summary>
    /// One &lt;npc&gt;'s scripts (LoadNpcTalks, talkscript.cpp:694..739): the &lt;select&gt;, &lt;script&gt; and &lt;job&gt; elements the client
    /// takes one of per id among the available ones (FeatureElements.Collect, FUN_14028faa0: a later element of the same id replaces
    /// the kept one when its locale and feature win), and each available &lt;monologue&gt;. GMS2 writes a locale and a feature on every
    /// one of them, with up to 628 script ids repeated by locale or feature.
    /// </summary>
    void AddNpc(PackSet packs, int id, XElement n, Func<XElement, bool> available)
    {
        if (!npcs.TryGetValue(id, out var npc)) npcs[id] = npc = new Npc { Id = id };
        var kept = new HashSet<XElement>();
        foreach (var kind in new[] { "select", "script", "job" })
            foreach (var e in FeatureElements.Collect(packs, n, kind, "id")) kept.Add(e);
        List<Script> alt = new();
        foreach (var s in n.Elements())
        {
            bool mono = s.Name.LocalName == "monologue";
            if (mono ? available != null && !available(s) : s.Name.LocalName is "select" or "script" or "job" && !kept.Contains(s)) continue;
            var sc = new Script { Kind = s.Name.LocalName, Id = Int(s, "id"), RandomPick = Int(s, "randomPick") != 0, Tag = (string)s.Attribute("tag") ?? "" };
            if (s.Name.LocalName == "script") sc.GotoConditionTalkIds = Ints(s, "gotoConditionTalkID");
            if (mono)
            {
                // FUN_140859320: QueryIntAttribute only when the attribute is there
                if (int.TryParse((string)s.Attribute("popupProp"), out int prop)) sc.PopupProp = prop;
                if (int.TryParse((string)s.Attribute("popupState"), out int state)) sc.PopupState = state;
                alt.Add(sc);
            }
            foreach (var c in s.Elements("content")) sc.Contents.Add(Content.Parse(c));
            npc.Scripts.Add(sc);
        }
        // s_npcAlt.SetAt per <npc>, when it has any (talkscript.cpp:714): a later file's npc replaces the list
        if (alt.Count > 0) monologues[id] = alt;
    }

    /// <summary>
    /// Whether the client's LoadNpcTalks puts the script in s_npcTalks (GetNpcTalks, talkscript.cpp:694-714): a &lt;script&gt; element, except
    /// a randomPick one with no page. The &lt;select&gt; and &lt;job&gt; elements go to s_pick (:735-759) and the monologues to s_npcAlt (:731).
    /// </summary>
    public static bool InNpcTalks(Script s) => s.Kind == "script" && !(s.RandomPick && s.Contents.Count == 0);

    static int Int(XElement e, string a) => int.TryParse((string)e.Attribute(a), out int v) ? v : 0;

    /// <summary>XmlGetBool: "1" or "true".</summary>
    static bool Bool(XElement e, string a) => (string)e.Attribute(a) is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    static int[] Ints(XElement e, string a) => ((string)e.Attribute(a) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(x => int.TryParse(x, out int v) ? v : 0).Where(v => v != 0).ToArray();

    public Npc Find(int npcId) => npcs.GetValueOrDefault(npcId);

    /// <summary>
    /// HasNpcTalks (@0x140855d10, talkscript.cpp:345): GetNpcTalks(npc) is not null, that is the npc has a talk in s_npcTalks. Only its
    /// &lt;script&gt; talks are there (<see cref="InNpcTalks"/>): an npc whose file holds only a &lt;select&gt; or &lt;job&gt; element (the
    /// Wanted Boards) has an <see cref="Find"/> entry but no talks, and the talk key and the mouse pick offer it nothing.
    /// </summary>
    public bool HasNpcTalks(int npcId)
    {
        if (!npcs.TryGetValue(npcId, out var n)) return false;
        for (int i = 0; i < n.Scripts.Count; i++)      // no LINQ: this runs every frame near a friendly npc, and Any boxes the list's enumerator
            if (InNpcTalks(n.Scripts[i])) return true;
        return false;
    }

    /// <summary>GetNpcMonologues (s_npcAlt): the npc's available &lt;monologue&gt; scripts, null when it has none.</summary>
    public IReadOnlyList<Script> Monologues(int npcId) => monologues.GetValueOrDefault(npcId);

    /// <summary>The npcs with &lt;monologue&gt; scripts (the s_npcAlt keys), for the data sweeps.</summary>
    public IEnumerable<int> MonologueNpcIds => monologues.Keys;

    /// <summary>
    /// FUN_140856fa0 (talkscript.cpp:445): the npc's monologues of popup state <paramref name="state"/>, weighted by their
    /// popupProp. With total the weights' sum (none or 0: null), a roll of <paramref name="rand"/>() % 100 under total
    /// picks one by rand() % total; at or over it nothing shows. <paramref name="rand"/> is FUN_140767ff0 (s_random).
    /// </summary>
    public Script PickMonologue(int npcId, int state, Func<uint> rand)
    {
        var list = Monologues(npcId);
        if (list == null) return null;
        int total = 0;
        var candidates = new List<Script>();
        foreach (var s in list)
        {
            if (s.PopupState != state) continue;
            candidates.Add(s);
            total += s.PopupProp;
        }
        if (candidates.Count == 0 || total == 0) return null;
        int roll = (int)(rand() % 100);
        if (roll < total)
        {
            roll = (int)(rand() % (uint)total);
            int accumulated = 0;
            foreach (var s in candidates)
            {
                accumulated += s.PopupProp;
                if (accumulated > roll) return s;
            }
        }
        return null;
    }

    /// <summary>
    /// The text of a content as the talk window shows it: the object words (CReservedWordTable::ReplaceObjectWords, which
    /// the client runs when it loads the content, CScriptContent::vfunc_2), so "$script:0831180407000001$" becomes its
    /// string and the $map, $npcName, $item ... words in that string their names; then the value words
    /// (ReplaceValueWords, CCinematicComponent::vfunc_5 when the page is shown) with <paramref name="playerName"/> for
    /// $MyPCName and <paramref name="playerGender"/> (0 male, 1 female) for $male and $female. Both depend only on the tables and the name, so running them together here gives the same text.
    /// </summary>
    ReservedWords Words => words ??= new ReservedWords(gameText, id => strings.TryGetValue(unchecked((long)id), out var v) ? TouchWords.Shown(v) : "");

    /// <summary>FUN_1401aa6a0: the npc's "title name" (string tables 19 and 2), or the name alone when it has no title.</summary>
    public string NpcDisplayName(int npcId) => Words.NpcDisplayName(npcId);

    /// <summary>
    /// The text of a content as the client holds it after loading (CScriptContent::vfunc_2 runs ReplaceObjectWords), so
    /// "$script:..$" is its string, without the value words a shown page adds (<see cref="Resolve"/>): the alliance quest
    /// dialog's npc line (UIAllianceQuestDialog FUN_140bf70f0) takes this text.
    /// </summary>
    public string ObjectText(string text) =>
        string.IsNullOrEmpty(text) ? "" : Words.ReplaceObjectWords(text).Replace("\\n", "\n");

    public string Resolve(string text, string playerName, int? playerGender = null)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return Words.ReplaceValueWords(Words.ReplaceObjectWords(text), playerName, playerGender).Replace("\\n", "\n");
    }
}
