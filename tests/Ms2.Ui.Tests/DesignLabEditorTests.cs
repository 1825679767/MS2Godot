using System.Text;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The Design Lab's script editor on the mail writing movie, on the restored data and the GMS2 data: the parts it reuses and
/// hides, the byte count under the box, the 65535 byte cap (never sent over it), Save into the held project, Run, the .lua file
/// fallback, and the box of the server's script errors.
/// </summary>
[DataFixture]
public class DesignLabEditorTests
{
    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    static (PackSet, MovieSource) Data()
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name == "kms" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Rig
    {
        public readonly List<byte[]> Saved = new(), Ran = new();
        public readonly List<string> Chat = new();
        public string Project, Kept;
        public byte[] File;
        public DesignLabEditorController C;
        public UiHost H;

        public Rig(string project = "Hall", string initial = "")
        {
            Project = project;
            C = new DesignLabEditorController
            {
                Project = () => Project,
                SaveScript = b => { Saved.Add(b); return true; },
                RunScript = b => { Ran.Add(b); return true; },
                ChooseFile = done => done(("/x/a.lua", "a.lua")),
                ReadFile = _ => File,
                SystemMessage = Chat.Add,
                Initial = initial,
                Keep = t => Kept = t,
            };
            var (packs, src) = Data();
            var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
            var (rt, p) = src.Open(C.Movie, x => x.Budget = 40_000_000);
            p.StageW = 1280; p.StageH = 720;
            H = new UiHost(p, C, model);
            Assert.That(H.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
            for (int i = 0; i < 30; i++) p.Tick();
        }

        public IEnumerable<AsDisplayObject> Kids()
        {
            for (int i = 0, n = Rt.ToInt32(H.Get(H.Entity, "numChildren")); i < n; i++)
                if (H.Invoke(H.Entity, "getChildAt", (double)i) is AsDisplayObject ch) yield return ch;
        }

        public bool Visible(object o) => Rt.ToBoolean(H.Get(o, "visible"));
        public string Text(object o) => Rt.ToString(H.Get(o, "text"));
        public string Label(object o) => Rt.ToString(H.Get(o, "label"));
        public object Button(string label) => Kids().FirstOrDefault(k => k.Class.Name == "export_btn_type_a" && Label(k) == label);
        public string Limit => Text(H.Child("m_textLimit"));
        public string ErrorBox => Text(H.Invoke(H.Entity, "getChildByName", "m_errors"));
        public string Box => Text(H.Get(H.Child("m_content"), "textField"));

        // A user's typing: the text field's text changes and it dispatches its change event (the movie's own counter listens too).
        public void Type(string text)
        {
            var tf = H.Get(H.Child("m_content"), "textField");
            H.Set(tf, "text", text);
            H.Invoke(tf, "dispatchEvent", H.RT.Construct(H.RT.GetClass("flash.events.Event"), new object[] { "change", true }));
        }

        public void Click(object b)
        {
            H.Player.Advance(1000, 3);
            H.Invoke(b, "dispatchEvent", H.RT.Construct(H.RT.GetClass("flash.events.MouseEvent"), new object[] { "click" }));
        }
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMailWritingPartsBecomeTheEditor(string set)
    {
        var rig = new Rig();
        var fields = rig.Kids().Where(k => k.Class.Name == "flash.text.TextField").ToList();
        Assert.That(fields.Any(f => rig.Text(f) == GameMakerText.EditorTitle("Hall")), "title");
        Assert.That(fields.Any(f => rig.Visible(f) && rig.Text(f) == GameMakerText.Editor), "the box's head");
        Assert.That(rig.Visible(rig.H.Child("m_receiver")), Is.False);
        Assert.That(rig.Visible(rig.H.Child("m_title")), Is.False);
        // only the title, the box's head, the counter and the errors box are left showing
        Assert.That(fields.Count(f => rig.Visible(f)), Is.EqualTo(4), string.Join("|", fields.Where(f => rig.Visible(f)).Select(rig.Text)));
        Assert.That(rig.ErrorBox, Is.EqualTo(GameMakerText.NoErrors));
        Assert.That(rig.Limit, Is.EqualTo(GameMakerText.Bytes(0, 65535)));
        Assert.That(Rt.ToInt32(rig.H.Get(rig.H.Child("m_content"), "maxChars")), Is.EqualTo(65535));
        Assert.That(rig.Label(rig.H.Child("m_send")), Is.EqualTo(GameMakerText.Save));
        Assert.That(rig.Button(GameMakerText.OpenFile), Is.Not.Null);
        Assert.That(rig.Button(GameMakerText.Run), Is.Not.Null);
        Assert.That(rig.C.KeysWhileTextFocused, Is.True);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheCountIsUtf8BytesWithOneByteLineEnds(string set)
    {
        var rig = new Rig();
        rig.Type("a\rbé\r\n一");   // a, \n, b, e-acute (2), \n, a CJK sign (3)
        Assert.That(rig.C.Bytes, Is.EqualTo(9));
        Assert.That(rig.Limit, Is.EqualTo(GameMakerText.Bytes(9, 65535)));
        Assert.That(rig.Kept, Is.EqualTo("a\nbé\n一"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheOpeningTextIsTheKeptOne(string set)
    {
        var rig = new Rig(initial: "x = 1");
        Assert.That(rig.Box, Is.EqualTo("x = 1"));
        Assert.That(rig.Limit, Is.EqualTo(GameMakerText.Bytes(5, 65535)));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SaveSendsTheTextAndRunSendsItThroughTheScriptPath(string set)
    {
        var rig = new Rig();
        rig.Type("a\rb");
        rig.Click(rig.H.Child("m_send"));
        Assert.That(rig.Saved.Single(), Is.EqualTo("a\nb"u8.ToArray()));
        rig.Click(rig.Button(GameMakerText.Run));
        Assert.That(rig.Ran.Single(), Is.EqualTo("a\nb"u8.ToArray()));
        Assert.That(rig.Chat, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void SaveNeedsAHeldProject(string set)
    {
        var rig = new Rig(project: "");
        rig.Type("a");
        rig.Click(rig.H.Child("m_send"));
        Assert.That(rig.Saved, Is.Empty);
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.EditorNeedsProject }));
        rig.Click(rig.Button(GameMakerText.Run));
        Assert.That(rig.Ran.Count, Is.EqualTo(1), "Run needs no project");
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AScriptOverTheCapIsNeverSent(string set)
    {
        var rig = new Rig();
        rig.Type(new string('é', 32768));   // 65536 bytes in 32768 characters
        Assert.That(rig.Limit, Is.EqualTo(GameMakerText.Bytes(65536, 65535)));
        rig.Click(rig.H.Child("m_send"));
        rig.Click(rig.Button(GameMakerText.Run));
        Assert.That(rig.Saved, Is.Empty);
        Assert.That(rig.Ran, Is.Empty);
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerText.TooLarge(65535), GameMakerText.TooLarge(65535) }));
        rig.Chat.Clear();
        rig.Type(new string('é', 32767) + "a");   // 65535: the cap itself is sent
        rig.Click(rig.H.Child("m_send"));
        Assert.That(rig.Saved.Single().Length, Is.EqualTo(65535));
        Assert.That(rig.Chat, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void OpenFilePutsTheFilesTextInTheBox(string set)
    {
        var rig = new Rig();
        rig.File = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'p', (byte)'(', (byte)')', 0, (byte)'z' };
        rig.Click(rig.Button(GameMakerText.OpenFile));
        Assert.That(rig.Box, Is.EqualTo("p()"));
        Assert.That(rig.Limit, Is.EqualTo(GameMakerText.Bytes(3, 65535)));
        Assert.That(rig.Saved, Is.Empty, "opening only fills the box");
        rig.File = null;
        rig.Click(rig.Button(GameMakerText.OpenFile));
        Assert.That(rig.Chat, Is.EqualTo(new[] { GameMakerMainDialogController.UnreadableText }));
        Assert.That(rig.Box, Is.EqualTo("p()"));
        rig.File = Encoding.UTF8.GetBytes(new string('a', 65536));
        rig.Click(rig.Button(GameMakerText.OpenFile));
        Assert.That(rig.Chat.Last(), Is.EqualTo(GameMakerText.TooLarge(65535)));
        Assert.That(rig.Box, Is.EqualTo("p()"));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheServersScriptErrorsAreListedUntilTheNextSaveOrRun(string set)
    {
        var rig = new Rig();
        rig.C.OnNotice("[lab] line 3: attempt to call a nil value (global &#39;foo&#39;)");
        rig.C.OnNotice("[lab] too fast, wait a moment");
        rig.C.OnNotice("[lab] stopped");
        rig.C.OnNotice("Welcome");
        rig.C.OnNotice("[lab] error: out of memory");
        Assert.That(rig.C.Errors, Is.EqualTo(new[] { "line 3: attempt to call a nil value (global 'foo')", "error: out of memory" }));
        Assert.That(rig.ErrorBox, Is.EqualTo(GameMakerText.ErrorsHead + "\nline 3: attempt to call a nil value (global 'foo')\nerror: out of memory"));
        for (int i = 0; i < 6; i++) rig.C.OnNotice($"[lab] line {i}: script stopped: too long");
        Assert.That(rig.C.Errors.Count, Is.EqualTo(DesignLabEditorController.MaxErrors));
        Assert.That(rig.C.Errors.Last(), Is.EqualTo("line 5: script stopped: too long"));
        rig.Type("x");
        rig.Click(rig.Button(GameMakerText.Run));
        Assert.That(rig.C.Errors, Is.Empty);
        Assert.That(rig.ErrorBox, Is.EqualTo(GameMakerText.NoErrors));
        rig.C.OnNotice("[lab] script stopped: too many steps");
        Assert.That(rig.C.Errors, Is.EqualTo(new[] { "script stopped: too many steps" }));
    }

    /// <summary>Steady frames with the dialog open: the controller has no frame work of its own (it acts on clicks, typing and
    /// answers), so a frame allocates only what the movie's own frame does; the CLIK tween ticker's 72 bytes are the most.</summary>
    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void AnOpenDialogsSteadyFrameAllocatesNothingOfOurs(string set)
    {
        var rig = new Rig(initial: "x = 1\ny = 2");
        rig.C.OnNotice("[lab] line 1: bad");
        var p = rig.H.Player;
        for (int i = 0; i < 60; i++) p.Tick();
        long least = long.MaxValue;
        for (int round = 0; round < 3; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) p.Tick();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }
        TestContext.Out.WriteLine($"{set}: {least / 100.0:F1} B/frame over 100 steady frames");
        Assert.That(least / 100, Is.LessThanOrEqualTo(72));
    }
}
