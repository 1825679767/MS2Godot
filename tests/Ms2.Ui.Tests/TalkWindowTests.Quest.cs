using System.Text.RegularExpressions;
using Ms2.Avm2.Flash;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

// What the talk's manager gives a page (the rewards, the pick talk, the held key) comes out the same in the native windows.
public partial class TalkWindowTests
{
    static readonly Ms2.Net.Packets.MaidRecord Maid = new(0, 0, 77, 0, 0, 0, 0, 0, 0, 0, 6, 0, 0, Array.Empty<int>(), Ms2.Net.Packets.MaidProfile.Empty);

    static string[] MaidLines(Talk t)
    {
        if (t.Native != null) return t.Window.Values.Select(v => v.Text).ToArray();
        // one block of lines beside an item, another without one
        return new[] { "m_maidDummy", "m_maidNoItemDummy" }.Select(n => Named(t, n)).OfType<AsContainer>().SelectMany(b => Enumerable.Range(0, b.numChildren).Select(b.getChildAt))
            .OfType<AsTextField>().Where(f => f.text.Length > 0 && Alpha(f) > 0.5).OrderBy(f => f.y).Select(f => f.text).ToArray();
    }

    /// <summary>The mood and affinity a maid's talk gives: an npc that is no maid, a maid, and a maid that went up a level.</summary>
    [Test]
    [GameData]
    public void AMaidsMoodAndAffinityReadAsInTheOriginal([Values(0, 1, 2)] int maidCase, [Values(0, 12, -3)] int mood)
    {
        var answers = new List<string>();
        string[] Lines(bool native)
        {
            var t = Open(native, new() { Script = "Here you go.", OpenTalkReward = true }, 4, c =>
            {
                if (maidCase != 0) c.TalkMaid = () => Maid;
                c.Rewards.OnRewardExp(mood);
                c.Rewards.OnRewardAffinity(35, maidCase == 2);
            });
            t.Run(5);
            t.C.Key(TalkCinematicController.TalkKey.Next);
            t.Run(5);
            answers.Add($"{t.Page()} {string.Join(" ", t.Log)}");       // a gain that says nothing keeps nobody waiting
            t.Run(90);
            return MaidLines(t);
        }
        var original = Lines(false);
        Assert.That(original, Has.Length.EqualTo((maidCase != 0 ? 1 : 0) + (mood != 0 ? 1 : 0)));
        Assert.That(Lines(true), Is.EqualTo(original));
        Assert.That(answers[1], Is.EqualTo(answers[0]));
        var (phone, window) = OpenPhone(new() { Script = "Here you go.", OpenTalkReward = true }, 4, c =>
        {
            if (maidCase != 0) c.TalkMaid = () => Maid;
            c.Rewards.OnRewardExp(mood);
            c.Rewards.OnRewardAffinity(35, maidCase == 2);
        });
        phone.Run(90);
        Assert.That(window.Stage.Values.Select(v => v.Text), Is.EqualTo(original), "the phone");
    }

    /// <summary>A reward that comes with no window up is on the next page that lists rewards, once.</summary>
    [Test]
    [GameData]
    public void ARewardFromBeforeTheWindowShowsOnce()
    {
        string Try(int window)
        {
            var kept = new TalkRewardIntake();
            kept.OnRewardMeso(4321);
            TalkCinematicController.TalkContent Gives() => new() { Script = "Here you go.", OpenTalkReward = true };
            TalkPhoneWindow phone = null;
            Talk t;
            if (window == 2) (t, phone) = OpenPhone(new() { Script = "One" }, 4, c => c.Rewards = kept);
            else t = Open(window == 1, new() { Script = "One" }, 4, c => c.Rewards = kept);
            var all = new List<string>();
            void Note() { t.Run(90); all.Add($"{(window == 0 ? Shown(t) : (phone?.Stage ?? t.Window).Reward != null)} {kept.Reward.Meso}"); }
            Note();
            t.C.OnServerPage(Gives(), 4); Note();
            t.C.OnServerPage(Gives(), 4); Note();
            return string.Join(", ", all);
        }
        static bool Shown(Talk t) => Named(t, "m_rewardTitle") is { } title && Alpha(title) > 0.5;
        Assert.That(Try(0), Is.EqualTo("False 4321, True 0, False 0"));
        Assert.That(Try(1), Is.EqualTo(Try(0)));
        Assert.That(Try(2), Is.EqualTo(Try(0)), "the phone");
    }

    /// <summary>The movie's window takes over at the native one's page: its reward shows again, once, and a request that is out is known.</summary>
    [Test]
    [GameData]
    public void AnotherWindowAtTheSamePageShowsItsRewardAgain()
    {
        var kept = new TalkRewardIntake();
        kept.OnRewardMeso(4321);
        kept.OnRewardMerat(5);
        TalkCinematicController.TalkContent Gives() => new() { Script = "Here you go.", OpenTalkReward = true };
        var t = Open(true, Gives(), 4, c => c.Rewards = kept);
        t.Run(90);
        Assert.That((t.Window.Values.Count, kept.Reward.Meso, t.C.Waiting), Is.EqualTo((2, 0L, false)));
        string shown = string.Join("|", t.Window.Values);
        t.C.GiveRewardBack();
        t.C.GiveRewardBack();
        Assert.That((kept.Reward.Meso, kept.Reward.Merat), Is.EqualTo((4321L, 5L)));
        var again = Open(true, Gives(), 4, c => c.Rewards = kept);
        Assert.That(string.Join("|", again.Window.Values), Is.EqualTo(shown));
        again.Run(90);
        again.C.Key(TalkCinematicController.TalkKey.Next);
        Assert.That(again.C.Waiting, Is.True);
        again.C.OnServerPage(new() { Script = "Two" }, 4);
        Assert.That(again.C.Waiting, Is.False);
        again.C.GiveRewardBack();
        Assert.That(kept.Reward.Meso, Is.Zero, "a page left keeps nothing");
    }

    /// <summary>The pick talk's own choices stand before the quests, the job and the talk, and each answers with its place in that list.</summary>
    [Test]
    [GameData]
    public void ThePickTalksChoicesAnswerAsInTheOriginal()
    {
        static void Set(TalkCinematicController c)
        {
            c.Flags = 1 | 2 | 4 | 8 | 0x20;
            c.QuestIds.Add(5);
            c.QuestOf = q => new("Quest", 10, "");
            c.QuestStateString = q => 0x5d9;
        }
        static string[] Pick() => new[] { "First pick", "Second pick" };
        var sent = new HashSet<string>();
        for (int at = 0; at < 5; at++)
        {
            string Try(int window, bool key)
            {
                TalkPhoneWindow phone = null;
                Talk t;
                if (window == 2) (t, phone) = OpenPhone(new() { Script = "Hello." }, 5, Set, pick: Pick);
                else t = Open(window == 1, new() { Script = "Hello." }, 5, Set, pick: Pick);
                t.Run(60);
                string shown = string.Join("/", t.C.ShownChoices);
                if (key) t.C.ChoiceKey(at + 1);
                else if (window == 2) Tap(t, phone, "choice " + at);
                else if (at < 4) { t.Click(900, ChoiceY(at) - 46); t.Click(900, ChoiceY(at) - 46); }
                else        // under the lowest row
                {
                    for (int i = 0; i < at; i++) t.C.Key(TalkCinematicController.TalkKey.Down);
                    t.Run(1);
                    t.C.Key(TalkCinematicController.TalkKey.Next);
                }
                t.Run(3);
                return shown + " " + string.Join(" ", t.Log.Where(l => l.StartsWith("Send")));
            }
            string original = Try(0, true);
            Assert.That(original, Does.StartWith("First pick/Second pick/"));
            sent.Add(original);
            foreach (int window in new[] { 0, 1, 2 }) foreach (bool key in new[] { true, false })
                Assert.That(Try(window, key), Is.EqualTo(original), $"choice {at}, window {window}, {(key ? "its number key" : "the mouse or finger")}");
        }
        Assert.That(sent, Has.Count.EqualTo(5), "each choice sends its own place");
    }

    /// <summary>The action key held for three seconds goes on as often, and sends the same, on every kind of page, also
    /// on the phone, where a reward stands with its page.</summary>
    [Test]
    [GameData]
    public void AHeldKeyGoesOnAsInTheOriginal([ValueSource(nameof(Kinds))] int kind)
    {
        (string All, string Sent) Try(int window)
        {
            var t = window == 2 ? OpenPhone(Page(kind), kind, c => Setup(c, kind)).Talk : Open(window == 1, Page(kind), kind, c => Setup(c, kind));
            var all = new List<string>();
            for (int i = 0; i < 180; i++)
            {
                int had = t.Log.Count;
                t.C.Hold(true, 1 / 60.0);
                t.Run(1);
                if (t.Log.Count > had) all.Add($"{i}: " + string.Join(" ", t.Log.Skip(had)));
                if (i == 100) t.C.OnServerPage(Page(kind), kind);
            }
            return (string.Join("\n", all), string.Join(" ", t.Log.Where(l => !l.StartsWith("PlaySystemSound"))));
        }
        var original = Try(0);
        TestContext.WriteLine(original.All);
        if (kind > 2) Assert.That(original.All, Is.Not.Empty);
        Assert.That(Try(1), Is.EqualTo(original));
        Assert.That(Try(2), Is.EqualTo(original), "the phone");
    }

    /// <summary>A tap on the phone's button answers a reward at once, one time, whenever it comes; a key first ends the wait, as in the original.</summary>
    [Test]
    [GameData]
    public void ATapAnswersAPhonesRewardAtOnce([Values(3, 7, 17)] int kind, [Values(0, 20, 90)] int after)
    {
        string Sent(Action<Talk, TalkPhoneWindow> act, int wait)
        {
            var (t, w) = OpenPhone(Page(kind), kind, c => Setup(c, kind));
            t.Run(wait);
            act(t, w);
            t.Run(90);
            return string.Join(" ", t.Log.Where(l => l.StartsWith("Send")));
        }
        static void Key(Talk t) => t.C.Key(TalkCinematicController.TalkKey.Next);
        string part = OpenPhone(Page(kind), kind, c => Setup(c, kind)).Window.Stage.NextText == null ? "end" : "next";
        string late = Sent((t, w) => Tap(t, w, part), 90);
        Assert.That(late, Is.Not.Empty);
        Assert.That(Sent((t, w) => Tap(t, w, part), after), Is.EqualTo(late));
        Assert.That(Sent((t, w) => { Tap(t, w, part); Tap(t, w, part); }, after), Is.EqualTo(late), "two taps");
        if (part != "next") return;
        Assert.That(Sent((t, _) => Key(t), after), after < 58 ? Is.Empty : Is.EqualTo(late), "one key");
        Assert.That(Sent((t, _) => { Key(t); Key(t); }, after), Is.EqualTo(late), "two keys");
    }

    static void Next(Talk t) => t.C.Key(TalkCinematicController.TalkKey.Next);

    /// <summary>What happens to a page beside its own answer: a slow server, another text, an end, a window of the talk's.</summary>
    static readonly (string Name, Action<Talk, int> Do)[] Courses =
    {
        ("the answer is slow", (t, kind) => { Next(t); t.Run(80); Next(t); t.Run(1); Next(t); t.Run(60); t.C.OnServerPage(Page(4), 4); t.Run(3); Next(t); Next(t); t.Run(90); Next(t); }),
        ("the answer is the same page", (t, kind) => { t.Run(80); Next(t); Next(t); t.C.OnServerPage(Page(kind), kind); t.Run(80); Next(t); Next(t); }),
        ("another text", (t, kind) => { t.Run(80); t.C.ModifyScript("Three", null); t.Run(5); t.C.ChoiceKey(2); Next(t); t.Run(5); Next(t); }),
        ("another text while the answer is out", (t, kind) => { t.Run(80); Next(t); t.C.ModifyScript("Three", null); Next(t); t.C.OnServerPage(Page(2), 2); t.Run(5); Next(t); }),
        ("the npc is gone", (t, kind) => { t.Run(20); t.C.EndTalk(); Next(t); t.C.ChoiceKey(1); t.Run(5); Next(t); t.C.Key(TalkCinematicController.TalkKey.End); t.Run(60); Next(t); }),
        ("the npc is gone while the answer is out", (t, kind) => { t.Run(80); Next(t); t.C.EndTalk(); Next(t); t.Run(60); Next(t); }),
        ("the server ends it", (t, kind) => { t.Run(80); Next(t); Next(t); t.C.OnServerEnd(); Next(t); t.Run(60); Next(t); }),
        ("a window of the npc's opens", (t, kind) => { t.Run(80); Next(t); t.C.HideForTalkUi(); Next(t); t.C.Key(TalkCinematicController.TalkKey.End); t.Run(60); Next(t); }),
        ("there is no page after it", (t, kind) => { t.Run(80); Next(t); t.C.OnServerPagePastEnd(); t.Run(3); Next(t); t.Run(3); Next(t); }),
    };

    /// <summary>Whatever comes between two keys, every page is answered as often and with the same as in the original.</summary>
    [Test]
    [GameData]
    public void EveryCourseOfATalkSendsWhatTheOriginalSends([ValueSource(nameof(Kinds))] int kind)
    {
        var wrong = new List<string>();
        int sent = 0;
        foreach (var (name, course) in Courses)
        {
            string Try(int window)
            {
                var t = window == 2 ? OpenPhone(Page(kind), kind, c => Setup(c, kind)).Talk : Open(window == 1, Page(kind), kind, c => Setup(c, kind));
                course(t, kind);
                sent += t.Log.Count;
                return $"{string.Join(" ", t.Log)} talking {t.C.Talking} loaded {t.C.IsLoaded} complete {t.C.IsTalkComplete}";
            }
            string original = Try(0);
            for (int window = 1; window < 3; window++)
                if (Try(window) is var now && now != original) wrong.Add($"{name}:\n  original {original}\n  {(window == 1 ? "native  " : "phone   ")} {now}");
        }
        TestContext.WriteLine($"kind {kind}: {sent / 3} calls each");
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    static void Down(Talk t) => t.C.Key(TalkCinematicController.TalkKey.Down);
    static void Up(Talk t) => t.C.Key(TalkCinematicController.TalkKey.Up);

    /// <summary>What a player does on a page with choices whose text was changed, before and after it.</summary>
    static readonly (string Name, Action<Talk> Before, Action<Talk, TalkPhoneWindow> After)[] Picks =
    {
        ("the next key", t => { }, (t, _) => Next(t)),
        ("the next key after the focus went down", t => { Down(t); Down(t); }, (t, _) => Next(t)),
        ("down and the next key", t => { }, (t, _) => { Down(t); t.Run(2); Next(t); }),
        ("down three times, up and the next key", t => { }, (t, _) => { for (int i = 0; i < 3; i++) { Down(t); t.Run(20); } Up(t); t.Run(20); Next(t); }),
        ("down after the focus went down", Down, (t, _) => { Down(t); Next(t); }),
        ("down too often", t => { }, (t, _) => { for (int i = 0; i < 20; i++) Down(t); Next(t); }),
        ("a number key", t => { }, (t, _) => t.C.ChoiceKey(2)),
        ("a number key past the end", t => { }, (t, _) => { t.C.ChoiceKey(9); t.Run(2); Next(t); }),
        ("the next button", Down, (t, phone) => { t.Run(5); if (phone == null) t.Click(1380, TalkWindow.ButtonY + 40); else Tap(t, phone, "next"); }),
    };

    /// <summary>Another text takes the choices off the page, but the page still waits for one: the keys pick as in the original, past a
    /// text that is all in view and past one that scrolls.</summary>
    [Test]
    [GameData]
    public void AnotherTextLeavesTheChoicesToTheKeys([Values(5, 9, 10, 19)] int kind, [Values(3, 5, 6, 12, 60)] int lines)
    {
        string text = string.Join("\n", Enumerable.Range(1, lines).Select(i => "Line " + i));
        string Try(int window, (string Name, Action<Talk> Before, Action<Talk, TalkPhoneWindow> After) pick)
        {
            var (t, phone) = window == 2 ? OpenPhone(Page(kind), kind, c => Setup(c, kind)) : (Open(window == 1, Page(kind), kind, c => Setup(c, kind)), null);
            t.Run(80);
            pick.Before(t);
            t.Run(3);
            t.C.ModifyScript(text, null);
            t.Run(3);
            Assert.That(phone?.ChoiceCount ?? t.Choices, Is.Zero, "the list goes");
            pick.After(t, phone);
            return $"{string.Join(" ", t.Log)}{(window == 2 ? "" : " " + Regex.Match(t.Page(), @"row \S+").Value)}";
        }
        var wrong = new List<string>();
        foreach (var pick in Picks)
        {
            string original = Try(0, pick);
            TestContext.WriteLine($"{pick.Name}: {original}");
            if (Try(1, pick) is var native && native != original) wrong.Add($"{pick.Name}:\n  original {original}\n  native   {native}");
            // six lines and twelve scroll on the PC, the phone shows them at once
            if (lines is 6 or 12) continue;
            original = Regex.Replace(original, @" row \S+$", "");
            if (Try(2, pick) is var phone && phone != original) wrong.Add($"{pick.Name}:\n  original {original}\n  phone    {phone}");
        }
        Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
    }

    static readonly string[] Nothing = { "a quest", "an unknown quest", "an item that is not known", "a spin", "a talk" };

    /// <summary>A reward page with nothing on it: a key does what it does in the original, at the same time.</summary>
    [Test]
    [GameData]
    public void ARewardOfNothingWaitsAsLongAsTheOriginals([ValueSource(nameof(Nothing))] string of)
    {
        string Try(int window)
        {
            int kind = of == "a talk" ? 3 : of == "a spin" ? 4 : 7;
            void Set(TalkCinematicController c)
            {
                Setup(c, kind);
                if (kind == 3) c.Reward.Clear();
                c.QuestRewardOf = q => of == "an unknown quest" ? null : new();
                if (of == "an item that is not known") c.QuestRewardOf = q => new() { ChoiceRewards = { (1, 1, 1) } };
            }
            var t = window == 2 ? OpenPhone(Page(kind), kind, Set).Talk : Open(window == 1, Page(kind), kind, Set);
            if (of == "a spin")
            {
                t.Run(5);
                t.C.ShowRewardPage(new List<Items.Item>(), "Reward");
                t.C.ModifyScript("Two", null);
            }
            var all = new List<string>();
            for (int i = 0; i < 70; i++)
            {
                if (i is 3 or 30) { t.C.Key(TalkCinematicController.TalkKey.Next); }
                t.Run(1);
                all.Add($"{t.C.IsTalkComplete}");
            }
            return $"told at {all.IndexOf("True")}, {string.Join(" ", t.Log)}";
        }
        string original = Try(0);
        TestContext.WriteLine(original);
        Assert.That((Try(1), Try(2)), Is.EqualTo((original, original)));
    }

    /// <summary>What an accepted quest will give is no reward yet: the accept page answers its first key, as the original's, which does not show it.</summary>
    [Test]
    [GameData]
    public void TheAcceptPageWaitsForNoReward()
    {
        string Try(int window)
        {
            var t = window == 2 ? OpenPhone(Page(6), 6, c => Setup(c, 6)).Talk : Open(window == 1, Page(6), 6, c => Setup(c, 6));
            t.C.Key(TalkCinematicController.TalkKey.Next);
            return string.Join(" ", t.Log);
        }
        Assert.That(Try(0), Does.Contain("SendQuestAccept"));
        Assert.That((Try(1), Try(2)), Is.EqualTo((Try(0), Try(0))));
    }

    /// <summary>On the phone the line of the closeness is green and the one of the mood pink, as on the desktop.</summary>
    [Test, GameData]
    public void AMaidsLinesKeepTheirColoursOnThePhone()
    {
        var (_, w) = OpenPhone(new() { Script = "One", OpenTalkReward = true }, 3, c =>
        {
            c.TalkMaid = () => Maid;
            c.Rewards.OnRewardAffinity(35, false);
            c.Rewards.OnRewardExp(-3);
        });
        w.Settle();
        var texts = w.Areas.Where(a => !a.Hidden).SelectMany(a => a.Parts).SelectMany(p => p.Texts).ToList();
        Assert.That(texts.Where(t => t.Text.Contains("35")).Select(t => t.Color), Is.EqualTo(new[] { 0x7ef2adu }));
        Assert.That(texts.Where(t => t.Text.Contains('3') && !t.Text.Contains("35")).Select(t => t.Color), Is.EqualTo(new[] { 0xff9cc8u }));
    }
}
