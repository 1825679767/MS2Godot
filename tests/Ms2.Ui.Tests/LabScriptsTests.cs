using System.Text;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The Design Lab's script texts: one for each project, what is known of the stored script, and when a save must ask.</summary>
public class LabScriptsTests
{
    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    static UgdProjectInfo Info(long id, string name, int bytes, int version = 1) => new(id, name, 3, bytes, version, 0);
    static UgdReply List(long held, params UgdProjectInfo[] ps) => new(UgdSub.List, 0, ps, held, false, 0, 0);
    static UgdReply Ok(short sub, long id, int version = 1) => new(sub, 0, Array.Empty<UgdProjectInfo>(), 0, false, id, version);
    static UgdReply No(short sub) => new(sub, 1, Array.Empty<UgdProjectInfo>(), 0, false, 0, 0);

    /// <summary>Two projects the client knows, 7 held.</summary>
    static LabScripts Two(string a = "a()", string b = "b()")
    {
        var s = new LabScripts();
        s.OnStored(7, 1, a);
        s.OnStored(8, 1, b);
        s.OnReply(List(7, Info(7, "Hall", a.Length), Info(8, "Cave", b.Length)));
        return s;
    }

    [Test]
    public void EachProjectKeepsItsOwnText()
    {
        var s = Two();
        s.Type("a2()");
        s.OnReply(Ok(UgdSub.Load, 8));
        Assert.That((s.HeldName, s.Text, s.Unsaved), Is.EqualTo(("Cave", "b()", false)));
        s.OnReply(Ok(UgdSub.Load, 7));
        Assert.That((s.HeldName, s.Text, s.Unsaved), Is.EqualTo(("Hall", "a2()", true)));
    }

    [Test]
    public void TheStoredTextTypedAgainIsNoChange()
    {
        var s = Two("a\r\nb");
        Assert.That(s.Text, Is.EqualTo("a\nb"));
        s.Type("a\rb");
        Assert.That(s.Unsaved, Is.False);
        s.Type("a");
        Assert.That(s.Unsaved, Is.True);
        s.Type("a\nb");
        Assert.That(s.Unsaved, Is.False);
    }

    [Test]
    public void AnUnseenStoredScriptIsUnknownAndASaveOverItAsks()
    {
        var s = new LabScripts();
        s.OnReply(List(7, Info(7, "Hall", 40)));
        Assert.That((s.Unknown, s.StoredBytes, s.Text, s.Unsaved), Is.EqualTo((true, 40, "", false)));
        Assert.That(s.Status, Is.EqualTo(GameMakerText.EditorUnknown(40)));
        s.Type("x");
        Assert.That(s.SaveQuestion, Is.EqualTo(GameMakerText.ReplaceUnknownAsk(40)));
        s.Type("");
        Assert.That((s.Unsaved, s.SaveQuestion), Is.EqualTo((false, (string)null)));
        s.OnStored(7, 1, "a()");
        Assert.That((s.Unknown, s.Text, s.Status), Is.EqualTo((false, "a()", (string)null)));
    }

    [Test]
    public void AProjectWithoutAScriptIsKnownAndNeedsNoQuestion()
    {
        var s = new LabScripts();
        s.OnReply(List(7, Info(7, "Hall", 0)));
        s.Type("x");
        Assert.That((s.Unknown, s.SaveQuestion), Is.EqualTo((false, (string)null)));
    }

    [Test]
    public void AnEmptyTextOverAStoredScriptAsks()
    {
        var s = Two();
        s.Type("");
        Assert.That((s.Unsaved, s.SaveQuestion), Is.EqualTo((true, GameMakerText.EraseAsk)));
    }

    [Test]
    public void AStoredScriptThatChangedUnderTheTypedTextAsks()
    {
        var s = Two();
        s.Type("a2()");
        s.OnStored(7, 2, "other()");
        Assert.That((s.Text, s.Foreign, s.SaveQuestion), Is.EqualTo(("a2()", true, GameMakerText.ReplaceForeignAsk)));
        s.Type("other()");
        Assert.That((s.Unsaved, s.Foreign), Is.EqualTo((false, false)));
    }

    [Test]
    public void AnEditorSaveBecomesTheStoredScriptAndTextTypedMeanwhileStaysUnsaved()
    {
        var s = Two();
        s.Type("a2()");
        s.SaveSent(7, "Hall", B("a2()"), fromEditor: true);
        s.Type("a3()");
        s.OnReply(Ok(UgdSub.Save, 7, 2));
        Assert.That((s.Text, s.Unsaved, s.SaveQuestion), Is.EqualTo(("a3()", true, (string)null)));
        s.Type("a2()");
        Assert.That(s.Unsaved, Is.False);
    }

    /// <summary>Undone back to the saved script between a Save and its answer: the box keeps that text, now unsaved, and does not jump
    /// to the script that was sent.</summary>
    [Test]
    public void TextTakenBackBeforeTheSavesAnswerStaysInTheBox()
    {
        var s = Two();
        s.Type("a2()");
        s.SaveSent(7, "Hall", B("a2()"), fromEditor: true);
        s.Type("a()");
        s.OnReply(Ok(UgdSub.Save, 7, 2));
        Assert.That((s.Text, s.Unsaved, s.Unknown, s.Foreign), Is.EqualTo(("a()", true, false, false)));
        s.Type("a2()");
        Assert.That(s.Unsaved, Is.False, "the stored script is the sent one");
    }

    [Test]
    public void ARefusedSaveChangesNothing()
    {
        var s = Two();
        s.LoadSent(false);
        s.OnReply(Ok(UgdSub.Load, 7));
        s.Type("a2()");
        s.SaveSent(7, "Hall", B("a2()"), fromEditor: true);
        var save = s.OnReply(No(UgdSub.Save));
        Assert.That(save.Id, Is.EqualTo(7));
        Assert.That((s.Text, s.Unsaved), Is.EqualTo(("a2()", true)));
        s.SaveSent(7, "Hall", null);
        s.OnReply(Ok(UgdSub.Save, 7, 2));
        Assert.That((s.Text, s.Unsaved, s.Unknown), Is.EqualTo(("a2()", true, false)), "each answer goes with its own save");
    }

    [Test]
    public void ASaveWithoutAScriptIsKnownOnlyWhenTheRoomHadTheProjectsScript()
    {
        var s = Two();
        s.LoadSent(false);
        s.OnReply(Ok(UgdSub.Load, 7));
        s.RunSent(B("one line"));
        s.SaveSent(7, "Hall", null);
        s.OnReply(Ok(UgdSub.Save, 7, 2));
        Assert.That((s.Unknown, s.Text), Is.EqualTo((false, "a()")));
        s.RunSent(B("two\nlines"));
        s.SaveSent(7, "Hall", null);
        s.OnReply(Ok(UgdSub.Save, 7, 3));
        Assert.That((s.Unknown, s.Text, s.Unsaved), Is.EqualTo((true, "a()", true)), "the server stored the run text");
        Assert.That(s.SaveQuestion, Is.Not.Null);
    }

    /// <summary>The server runs a load before the save sent after it: that save stores the loaded project's script.</summary>
    [Test]
    public void ASaveWithoutAScriptSentBeforeALoadsAnswerIsUnknown()
    {
        var s = Two();
        s.LoadSent(false);
        s.OnReply(Ok(UgdSub.Load, 7));
        Assert.That(s.Loading, Is.False);
        s.LoadSent(false);
        Assert.That(s.Loading, Is.True);
        s.SaveSent(7, "Hall", null);
        s.OnReply(Ok(UgdSub.Load, 8));
        s.OnReply(Ok(UgdSub.Save, 7, 2));
        Assert.That((s.HeldId, s.Loading, s.Unknown), Is.EqualTo((7L, false, true)));
    }

    [Test]
    public void ASaveAsANewProjectTakesTheTextAlong()
    {
        var s = new LabScripts();
        s.Type("x()");
        s.SaveSent(0, "New", null);
        s.OnReply(Ok(UgdSub.Save, 9));
        Assert.That((s.HeldId, s.HeldName, s.Text, s.Unsaved), Is.EqualTo((9L, "New", "x()", true)));
        s.OnReply(Ok(UgdSub.Delete, 9));
        Assert.That((s.HeldId, s.Text), Is.EqualTo((0L, "")), "the text went with its project");
    }

    [Test]
    public void ALoadOfTheHeldProjectAgainPutsTheStoredScriptBack()
    {
        var s = Two();
        s.Type("a2()");
        s.LoadSent(revert: true);
        s.OnReply(Ok(UgdSub.Load, 7));
        Assert.That((s.Text, s.Unsaved), Is.EqualTo(("a()", false)));
        s.Type("a2()");
        s.LoadSent(revert: true);
        s.OnReply(No(UgdSub.Load));
        Assert.That(s.Text, Is.EqualTo("a2()"), "a refused load drops nothing");
    }

    [Test]
    public void AListWithAnotherVersionForgetsTheKnownScriptButKeepsItsText()
    {
        var s = Two();
        s.OnReply(List(7, Info(7, "Hall", 9, version: 2), Info(8, "Cave", 3)));
        Assert.That((s.Unknown, s.StoredBytes, s.Text, s.Unsaved), Is.EqualTo((true, 9, "a()", true)));
        Assert.That(s.SaveQuestion, Is.Not.Null);
    }

    // ---- one test for each way out ----

    [Test]
    public void LeavingTheRoomHoldsNothingAwaitsNothingAndKeepsTheTexts()
    {
        var s = Two();
        s.Type("a2()");
        s.SaveSent(7, "Hall", B("lost"));
        s.LoadSent(false);
        s.LeaveRoom();
        Assert.That(s.Loading, Is.False, "the next room's save is not held back");
        Assert.That((s.HeldId, s.Text), Is.EqualTo((0L, "")));
        Assert.That(s.OnReply(Ok(UgdSub.Save, 7, 1)), Is.Null, "the old room's save is no longer awaited");
        Assert.That(s.Text, Is.EqualTo("a2()"));
    }

    [Test]
    public void APublishedPlayHoldsNoOwnProject()
    {
        var s = Two();
        s.HoldNone();
        Assert.That((s.HeldId, s.HeldName, s.Text), Is.EqualTo((0L, "", "")));
    }

    [Test]
    public void ADeletedProjectsTextGoesAndAnotherIdNeverShowsIt()
    {
        var s = Two();
        s.Type("a2()");
        s.OnReply(Ok(UgdSub.Delete, 7));
        Assert.That((s.HeldId, s.Text), Is.EqualTo((0L, "")));
        s.OnReply(List(7, Info(7, "Hall", 5)));
        Assert.That((s.Text, s.Unknown), Is.EqualTo(("", true)));
    }

    [Test]
    public void AResetForgetsEveryText()
    {
        var s = Two();
        s.Type("a2()");
        s.Reset();
        s.OnReply(List(7, Info(7, "Hall", 3)));
        Assert.That((s.Text, s.Unsaved, s.Unknown), Is.EqualTo(("", false, true)), "another account's session sees nothing of it");
    }

    // ---- against a model of the server ----

    /// <summary>The server's rules: a save without a script stores the room's; a run of several lines and a load set the room's.</summary>
    sealed class Server
    {
        public readonly Dictionary<long, (string Name, string Script, int Version)> Projects = new();
        public long Held;
        public string Room = "";
        long next = 100;

        public UgdReply List() => LabScriptsTests.List(Held,
            Projects.Select(p => Info(p.Key, p.Value.Name, B(p.Value.Script).Length, p.Value.Version)).ToArray());

        public UgdReply Save(long id, string name, string script)
        {
            if (id == 0) id = next++;
            else if (!Projects.ContainsKey(id)) return No(UgdSub.Save);
            int version = Projects.TryGetValue(id, out var p) ? p.Version + 1 : 1;
            Projects[id] = (name, Room = script ?? Room, version);
            Held = id;
            return Ok(UgdSub.Save, id, version);
        }

        public UgdReply Load(long id)
        {
            if (!Projects.TryGetValue(id, out var p)) return No(UgdSub.Load);
            Held = id;
            Room = p.Script;
            return Ok(UgdSub.Load, id, p.Version);
        }
    }

    /// <summary>Random walks with late answers, with and without the server's script message: once every answer is in, a script the client
    /// calls known is the server's own, and no save without a question ever replaced a script the client had not seen.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void WhatTheClientKnowsIsWhatTheServerStores(bool scriptMessages)
    {
        int known = 0, unknown = 0, saves = 0, asked = 0;
        for (int seed = 0; seed < 3000; seed++)
        {
            var rnd = new Random(seed);
            var server = new Server();
            var s = new LabScripts();
            var wire = new Queue<Action>();
            var seen = new HashSet<string> { "" };
            for (int i = 1; i <= 3; i++) server.Projects[i] = ("P" + i, rnd.Next(3) == 0 ? "" : "stored" + i, i);
            server.Held = rnd.Next(4);
            if (server.Held != 0) server.Room = server.Projects[server.Held].Script;
            void Answer(UgdReply r, bool scriptless = true)
            {
                long id = r.Sub == UgdSub.List ? server.Held : r.Id;
                if (scriptMessages && r.Ok && scriptless && server.Projects.TryGetValue(id, out var p))
                    wire.Enqueue(() => { seen.Add(p.Script); s.OnStored(id, p.Version, p.Script); });
                wire.Enqueue(() => s.OnReply(r));
            }
            Answer(server.List());
            for (int step = 0; step < 25; step++)
            {
                string text = $"t{seed}.{step}" + (rnd.Next(2) == 0 ? "\n" : "");
                switch (rnd.Next(9))
                {
                    case 0: s.Type(rnd.Next(6) == 0 ? "" : text); break;
                    case 1:   // the console's save, of the held project or a new one
                    {
                        long id = rnd.Next(3) == 0 ? 0 : s.HeldId;
                        string name = id == 0 ? "N" + step : s.HeldName;
                        byte[] script = rnd.Next(3) == 0 ? B(text) : null;
                        s.SaveSent(id, name, script);
                        if (script != null) seen.Add(text);
                        Answer(server.Save(id, name, script == null ? null : text), scriptless: script == null);
                        break;
                    }
                    case 2:   // the editor's save
                    {
                        if (s.HeldId == 0 || !s.Unsaved) break;
                        while (wire.TryDequeue(out var m)) m();
                        if (s.HeldId == 0 || !s.Unsaved) break;
                        string now = server.Projects[s.HeldId].Script, sent = s.Text;
                        saves++;
                        if (s.SaveQuestion == null) Assert.That(seen, Does.Contain(now), $"seed {seed} step {step}: replaced unseen");
                        else asked++;
                        s.SaveSent(s.HeldId, s.HeldName, B(sent), fromEditor: true);
                        seen.Add(sent);
                        Answer(server.Save(s.HeldId, s.HeldName, sent), scriptless: false);
                        break;
                    }
                    case 3:
                    {
                        long id = server.Projects.Keys.ElementAt(rnd.Next(server.Projects.Count));
                        s.LoadSent(revert: id == s.HeldId && s.Unsaved);
                        Answer(server.Load(id));
                        break;
                    }
                    case 4:
                        s.RunSent(B(text));
                        if (text.Contains('\n') && rnd.Next(4) > 0) server.Room = text;   // else refused as too soon
                        break;
                    case 5: Answer(server.List()); break;
                    case 6:
                        if (rnd.Next(3) > 0 || server.Projects.Count < 2) break;
                        long gone = server.Projects.Keys.ElementAt(rnd.Next(server.Projects.Count));
                        server.Projects.Remove(gone);
                        if (server.Held == gone) server.Held = 0;
                        wire.Enqueue(() => s.OnReply(Ok(UgdSub.Delete, gone)));
                        break;
                    default:
                        for (int n = rnd.Next(3); n > 0 && wire.TryDequeue(out var m); n--) m();
                        break;
                }
                if (wire.Count > 0) continue;
                Assert.That(s.HeldId, Is.EqualTo(server.Held), $"seed {seed} step {step}");
                if (s.HeldId == 0) continue;
                if (s.Unknown) { unknown++; continue; }
                known++;
                if (!s.Unsaved) Assert.That(s.Text, Is.EqualTo(server.Projects[s.HeldId].Script), $"seed {seed} step {step}");
                Assert.That(s.StoredBytes, Is.EqualTo(B(server.Projects[s.HeldId].Script).Length), $"seed {seed} step {step}");
            }
        }
        TestContext.Out.WriteLine($"script messages {scriptMessages}: {known} known, {unknown} unknown states, {saves} editor saves, {asked} asked");
        Assert.That(known, Is.GreaterThan(1000));
        Assert.That(saves, Is.GreaterThan(500));
        if (scriptMessages) Assert.That(unknown, Is.Zero);
    }
}
