using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Builds a packet record with a real name in every field that can hold one: whole numbers and flags take the given values,
/// free texts (a memo, a notice, a rank's name) take a neutral text, because streamer mode leaves what players write alone.</summary>
sealed class NameFiller
{
    public static readonly string[] Names = { "Ownelda", "Zephyrine", "Quillonde" };
    static readonly string[] Free = { "memo", "text", "message", "code", "mark", "url", "picture", "reason", "path", "title", "arg", "motto", "action", "key", "notice", "profile", "content" };
    readonly long number;
    readonly bool flag;
    int next;
    public NameFiller(long number, bool flag) { this.number = number; this.flag = flag; }

    public static bool Real(string text) => text != null && Names.Any(text.Contains);

    public T Make<T>(Action<object, string> _ = null) => (T) Value(typeof(T), "", 0);

    /// <summary>The value for a member of the type and name.</summary>
    public object Value(Type t, string name, int depth)
    {
        t = Nullable.GetUnderlyingType(t) ?? t;
        if (t == typeof(string)) return Free.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)) ? "free" : Names[next++ % Names.Length];
        if (t == typeof(bool)) return flag;
        if (t.IsEnum) return Enum.ToObject(t, number);
        if (t == typeof(StringIdText)) return new StringIdText(false, 0, 0, Array.Empty<string>(), Names[next++ % Names.Length]);
        if (t.IsPrimitive) return Number(t);
        if (depth > 3) return null;
        if (t.IsArray) return Rows(t.GetElementType(), name, depth);
        if (t.IsGenericType && typeof(IEnumerable).IsAssignableFrom(t) && t.GetGenericArguments().Length == 1)
        {
            var row = t.GetGenericArguments()[0];
            var rows = Rows(row, name, depth);
            if (t.IsAssignableFrom(rows.GetType())) return rows;
            return t.IsAbstract ? null : Activator.CreateInstance(t, rows);
        }
        if (t.IsAbstract || t.IsInterface || typeof(Delegate).IsAssignableFrom(t) || t.Namespace?.StartsWith("System.Collections") == true) return null;
        return Fill(t, depth);
    }

    Array Rows(Type row, string name, int depth)
    {
        var rows = Array.CreateInstance(row, 1);
        if (Value(row, name, depth + 1) is { } v) rows.SetValue(v, 0);
        else return Array.CreateInstance(row, 0);
        return rows;
    }

    object Number(Type t) =>
        t == typeof(float) ? (float) number : t == typeof(double) ? (double) number : t == typeof(char) ? (char) number
        : t == typeof(byte) ? unchecked((byte) number) : t == typeof(sbyte) ? unchecked((sbyte) number)
        : t == typeof(short) ? unchecked((short) number) : t == typeof(ushort) ? unchecked((ushort) number)
        : t == typeof(int) ? unchecked((int) number) : t == typeof(uint) ? unchecked((uint) number)
        : t == typeof(ulong) ? unchecked((ulong) number) : (object) number;

    public object Fill(Type t, int depth, params object[] first)
    {
        var ctor = t.GetConstructors().Where(c => !c.GetParameters().Any(p => p.ParameterType == t)).OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
        var o = ctor == null ? Activator.CreateInstance(t)
            : ctor.Invoke(ctor.GetParameters().Select((p, i) => i < first.Length ? Convert.ChangeType(first[i], p.ParameterType) : Value(p.ParameterType, p.Name, depth + 1)).ToArray());
        var set = ctor?.GetParameters().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? new HashSet<string>();
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (!f.IsInitOnly && !set.Contains(f.Name) && Value(f.FieldType, f.Name, depth + 1) is { } v) f.SetValue(o, v);
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0 && !set.Contains(p.Name) && Value(p.PropertyType, p.Name, depth + 1) is { } v) p.SetValue(o, v);
        return o;
    }

    /// <summary>Every packet record of the family: the class itself or its nested and sibling records.</summary>
    public static IEnumerable<Type> Family(Type packet) => packet.IsAbstract
        ? packet.Assembly.GetTypes().Where(t => !t.IsAbstract && packet.IsAssignableFrom(t)).OrderBy(t => t.FullName)
        : new[] { packet };
}

/// <summary>Streamer mode in the lines, notices and boxes the books format: every packet of the guild, the friends, the clubs, the group
/// chats, mentoring, the home and the mail is applied with a real name in each name field, in and out of the guild or club, with both
/// data sets' strings. With the mode on no text holds a real name; what is sent, and the number of texts, stay the same.</summary>
[DataFixture]
[NonParallelizable]
public class StreamerModeLineTests
{
    /// <summary>What one book said and sent for one packet, and the string ids it formatted.</summary>
    sealed class Said
    {
        public readonly List<string> Texts = new();
        public readonly List<IOutPacket> Sent = new();
        public readonly List<Action> Answers = new();
        public readonly HashSet<string> Used = new();
        public GameTables Tables;
        public string Common(int id) { Used.Add("0x" + id.ToString("x")); return Tables.Common(id); }
        public string CommonByKey(string key) { Used.Add(key); return Tables.Common(key); }
        public void Text(string text) => Texts.Add(text);
        public void Box(MessageBoxData box) => Texts.Add(box.Msg);
    }

    static readonly long[] Numbers = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 0x46, 0x4c, 0xcf };

    static GuildInfo Guild()
    {
        var g = new GuildInfo { Id = 1, Name = NameFiller.Names[2], MaxMembers = 50, MasterCharId = 1, MasterName = NameFiller.Names[0] };
        for (int i = 0; i < 3; i++) g.Members.Add(new GuildMember { Name = NameFiller.Names[i], CharId = i + 1, Grade = (byte) (i > 0 ? 1 : 0) });
        g.Grades.Add(new GuildGrade(0, "Master", 4095));
        g.Grades.Add(new GuildGrade(1, "Member", 8));
        return g;
    }

    static ClubInfo Club(int state)
    {
        var c = new ClubInfo { Id = 1, Name = NameFiller.Names[2], State = state, LeaderCharacterId = 1, LeaderName = NameFiller.Names[0] };
        for (int i = 0; i < 3; i++)
            c.AddMember(new ClubMember { Type = 2, Info = new ClubMemberProxy { AccountId = i + 11, CharacterId = i + 1, Name = NameFiller.Names[i] } });
        c.Leader = c.FindMember(NameFiller.Names[0]);
        return c;
    }

    /// <summary>The books: a fresh one with some state, its texts and sends logged, and one packet applied.</summary>
    static readonly Dictionary<string, (Type Packet, bool HasMode, int States, Action<Said, UiModel, int, object> Run)> Books = new()
    {
        ["guild"] = (typeof(GuildMessage), true, 3, (s, m, state, p) =>
        {
            var b = new GuildBook { Common = s.Common, CommonByKey = s.CommonByKey, Send = s.Sent.Add, Level = () => 10, PlayerName = () => NameFiller.Names[0], ShownName = m.ShownName, ShownGuild = m.ShownGuild };
            b.Events = new GuildEventTable(System.Xml.Linq.XDocument.Parse("<ms2><guildEvent id='1' mapCode='2000001'/></ms2>"));
            b.SkillTable = new GuildSkillTable(System.Xml.Linq.XDocument.Parse("<ms2><guildBuff id='1' level='1' additionalEffectId='70' additionalEffectLevel='3'/></ms2>"));
            if (state > 0) b.Apply(new GuildMessage(0) { GuildId = 1, Info = Guild() });
            b.ChatLine += (t, _) => s.Text(t);
            b.Notice += (t, _, _) => s.Text(t);
            b.Box += s.Text;
            if (state == 2) b.PlayerName = () => NameFiller.Names[1];
            b.Apply((GuildMessage) p);
        }),
        ["friends"] = (typeof(BuddyMessage), true, 3, (s, m, state, p) =>
        {
            var b = new BuddyBook { Common = s.Common, Send = s.Sent.Add, ShownName = m.ShownName };
            if (state > 0)
                b.Apply(new BuddyMessage(1)
                {
                    Entries = NameFiller.Names.Select((n, i) => new BuddyInfo { Id = i + 1, CharacterId = i + 1, Name = n, Online = i == 0, Received = state == 2, Waiting = false }).ToArray(),
                });
            b.ChatLine += (t, _) => s.Text(t);
            b.Notice += (t, _, _) => s.Text(t);
            b.Box += s.Text;
            b.Apply((BuddyMessage) p);
        }),
        ["clubs"] = (typeof(ClubPacket), true, 4, (s, m, state, p) =>
        {
            var b = new ClubBook { Common = s.Common, Send = s.Sent.Add, LocalName = () => NameFiller.Names[state == 3 ? 1 : 0], ShownName = m.ShownName, ShownGroup = m.ShownGroup };
            if (state > 0) b.AddClub(Club(state == 1 ? 1 : 2));
            b.ChatLine += (t, _) => s.Text(t);
            b.Notice += s.Text;
            b.Box += (t, answer) => { s.Text(t); answer(0); answer(1); };
            b.Apply((ClubPacket) p);
        }),
        ["group chats"] = (typeof(GroupChatMessage), false, 2, (s, m, state, p) =>
        {
            var b = new GroupChatBook { Common = s.Common, Send = s.Sent.Add, LocalName = () => NameFiller.Names[0], ShownBox = () => null, ShowBox = s.Box, ShownName = m.ShownName };
            for (int i = 1; i <= (state == 0 ? 0 : 3); i++) b.Apply(new GroupChatAdd(new GroupChat { Oid = i }));
            b.Create("");
            b.Apply((GroupChatMessage) p);
        }),
        ["mentoring"] = (typeof(MentoringPacket), true, 2, (s, m, state, p) =>
        {
            var b = new MentoringBook { Common = s.CommonByKey, Send = s.Sent.Add, CharacterName = id => NameFiller.Names[Math.Abs(id) % 3], FindPlayer = _ => true, SelfObject = () => 1, DialogShown = () => state == 0, ShownName = m.ShownName };
            if (state > 0)
                foreach (byte list in new byte[] { 2, 3 })
                    b.OnPacket(new MentoringPacket(list) { Entries = ((MentoringPacket) new NameFiller(1, true).Fill(typeof(MentoringPacket), 0, list)).Entries });
            b.ChatLine += (t, _) => s.Text(t);
            b.Notice += s.Text;
            b.OnPacket((MentoringPacket) p);
        }),
        ["blocked visitors"] = (typeof(HomeBlockPacket), false, 2, (s, m, state, p) =>
        {
            var b = new HomeBlockBook { Common = s.Common, Send = s.Sent.Add, ShownName = m.ShownName };
            if (state > 0) b.Apply(new HomeBlockPacket.Added((HomeBlockEntry) new NameFiller(1, false).Fill(typeof(HomeBlockEntry), 0)));
            b.Notice += s.Text;
            b.Apply((HomeBlockPacket) p);
        }),
        ["home invitations"] = (typeof(HomeInvitePacket), false, 1, (s, m, state, p) => Home(s, m).Apply((HomeInvitePacket) p)),
        ["red envelopes"] = (typeof(PlayerHostPacket), false, 1, (s, m, state, p) => Home(s, m).Apply((PlayerHostPacket) p)),
        ["mail"] = (typeof(MailMessage), false, 1, (s, m, state, p) =>
        {
            var texts = MailTexts.Empty();
            texts.CommonByKey = s.CommonByKey;
            var b = new MailBook(texts) { ShownName = m.ShownName };
            b.Notice += (t, _, _) => s.Text(t);
            b.ChatLine += s.Text;
            b.Box += s.Text;
            b.Apply((MailMessage) p, true, 1000);
        }),
    };

    static HomeNotices Home(Said s, UiModel m) => new()
    {
        Common = s.Common, CommonByKey = s.CommonByKey, ItemName = id => "item", MapName = id => "map", Send = s.Sent.Add,
        Notice = (t, _) => s.Text(t), ChatLine = (t, _) => s.Text(t), ShownName = m.ShownName,
        ShowBox = box => { s.Box(box); box.Callback?.Invoke(1, box); },
    };

    static UiModel Model(bool on)
    {
        var m = HudTests.Model();
        m.HasLocalPlayer = true;
        m.Player.Name = NameFiller.Names[0];
        m.StreamerMode = () => on;
        return m;
    }

    static Said Run(string book, UiModel m, int state, object packet, out bool threw)
    {
        var s = new Said { Tables = m.Tables };
        threw = false;
        try { Books[book].Run(s, m, state, packet); }
        catch (Exception e) when (e is NullReferenceException or ArgumentException or InvalidOperationException or IndexOutOfRangeException or InvalidCastException or OverflowException) { threw = true; }
        return s;
    }

    // the string ids that must have printed a name in the sweep: the floor under it, so that a packet that stops reaching its line shows
    [DataCase("guild", 30)]
    [DataCase("friends", 7)]
    [DataCase("clubs", 18)]
    [DataCase("group chats", 4)]
    [DataCase("mentoring", 4)]
    [DataCase("blocked visitors", 3)]
    [DataCase("home invitations", 8)]
    [DataCase("red envelopes", 4)]
    [DataCase("mail", 1)]
    [GameData]
    public void NoPacketsLineHoldsARealName(string book, int atLeast)
    {
        UiModel on = Model(true), off = Model(false);
        var (packet, hasMode, states, _) = Books[book];
        var named = new HashSet<string>();
        var leaks = new List<string>();
        int texts = 0, threw = 0, packets = 0;
        foreach (var type in NameFiller.Family(packet))
            for (int mode = 0; mode < (hasMode ? 256 : 1); mode++)
                foreach (long n in Numbers)
                    foreach (bool flag in new[] { false, true })
                        for (int state = 0; state < states; state++)
                        {
                            object Packet()
                            {
                                var f = new NameFiller(n, flag);
                                if (packet == typeof(ClubPacket)) { var c = (ClubPacket) f.Fill(type, 0); c.Mode = (byte) mode; c.ClubId = 1; return c; }
                                return hasMode ? f.Fill(type, 0, mode) : f.Fill(type, 0);
                            }
                            packets++;
                            var a = Run(book, off, state, Packet(), out bool failed);
                            var b = Run(book, on, state, Packet(), out bool failedOn);
                            if (failed) threw++;
                            string where = $"{type.Name} {mode:x} number {n} flag {flag} state {state}";
                            Assert.That(failedOn, Is.EqualTo(failed), where);
                            Assert.That(b.Texts, Has.Count.EqualTo(a.Texts.Count), where);
                            Assert.That(b.Sent.Select(Hex), Is.EqualTo(a.Sent.Select(Hex)), where + ": what is sent");
                            texts += a.Texts.Count;
                            if (a.Texts.Any(NameFiller.Real)) named.UnionWith(a.Used);
                            // result 13 repeats the name the user has just typed ("... contains inappropriate words")
                            if (type != typeof(GroupChatResult) || n != 13)
                                foreach (string t in b.Texts.Where(NameFiller.Real)) leaks.Add(where + ": " + t);
                            for (int i = 0; i < a.Texts.Count; i++)
                                if (!NameFiller.Real(a.Texts[i])) Assert.That(b.Texts[i], Is.EqualTo(a.Texts[i]), where + ": a text without a name");
                        }
        TestContext.Out.WriteLine($"{book}: {packets} packets, {threw} the book refuses, {texts} texts, {named.Count} string ids with a name: {string.Join(" ", named.OrderBy(x => x))}");
        Assert.That(leaks.Distinct().Take(20), Is.Empty, $"{leaks.Count} texts hold a real name");
        Assert.That(named, Has.Count.GreaterThanOrEqualTo(atLeast));
    }

    /// <summary>A named survey's result lists who voted for each answer; its title and its answers are the owner's own text.</summary>
    [Test, GameData]
    public void ASurveysResultListsTheVotersLabels()
    {
        List<string> Lines(UiModel m)
        {
            var s = new Said { Tables = m.Tables };
            var survey = new SurveyState { Common = s.Common, Chat = (t, _) => s.Text(t), ShownName = m.ShownName };
            survey.OnPacket(new SurveyAnswered(NameFiller.Names[1]));
            survey.OnPacket(new SurveyResult(1, true, "Lunch", new() { new("Yes", 2, new() { NameFiller.Names[1], NameFiller.Names[2] }), new(null, 1, new() { NameFiller.Names[0] }) }));
            return s.Texts;
        }
        UiModel on = Model(true), off = Model(false);
        List<string> real = Lines(off), shown = Lines(on);
        Assert.That(real.Where(NameFiller.Real).Count(), Is.GreaterThanOrEqualTo(2));
        Assert.That(shown.Where(NameFiller.Real), Is.Empty);
        Assert.That(shown, Is.EqualTo(real.Select(l => NameFiller.Names.Aggregate(l, (t, n) => t.Replace(n, on.ShownName(n))))));
    }

    static string Hex(IOutPacket p)
    {
        var w = new Maple2.PacketLib.Tools.ByteWriter();
        p.Write(w);
        return $"{p.Op} {Convert.ToHexString(w.Buffer.AsSpan(0, w.Length).ToArray())}";
    }
}
