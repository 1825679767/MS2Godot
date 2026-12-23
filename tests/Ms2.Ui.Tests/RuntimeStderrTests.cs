using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Ms2.Ui;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Standard error in a file for the crash report (<see cref="RuntimeStderr"/>), on this test process's own descriptor 2, which is put
/// back after each test: the file does not grow without end, and a program the game starts does not get it.
/// </summary>
[NonParallelizable]
public class RuntimeStderrTests
{
    [DllImport("libc")] static extern int dup(int fd);
    [DllImport("libc")] static extern int dup2(int from, int to);
    [DllImport("libc")] static extern int close(int fd);
    [DllImport("libc")] static extern int open(string path, int flags);
    [DllImport("libc")] static extern int fcntl(int fd, int command, int value);
    [DllImport("libc")] static extern nint write(int fd, byte[] text, nint count);

    string dir;
    int saved = -1;

    [SetUp]
    public void Make()
    {
        if (!OperatingSystem.IsLinux()) Assert.Ignore("Linux descriptors");
        Directory.CreateDirectory(dir = Path.Combine(Path.GetTempPath(), "ms2-stderr-" + Guid.NewGuid().ToString("N")));
        saved = dup(2);
        Become("/dev/null");   // a start from a menu
    }

    [TearDown]
    public void Back()
    {
        if (saved < 0) return;
        RuntimeStderr.Undo();
        dup2(saved, 2);
        close(saved);
        saved = -1;
        Directory.Delete(dir, true);
    }

    static void Become(string path)
    {
        int fd = open(path, 1);
        dup2(fd, 2);
        close(fd);
    }

    static void Say(string text) { var b = Encoding.ASCII.GetBytes(text); write(2, b, b.Length); }

    static void Child(string text) { using var p = Process.Start("sh", new[] { "-c", $"echo {text} >&2" }); p.WaitForExit(); }

    string Words => File.ReadAllText(RuntimeStderr.PathOf(dir, 77));

    [Test]
    public void TheFileIsEmptiedWhenItHasGrown()
    {
        Assert.That(RuntimeStderr.Redirect(dir, 77), Is.True);
        Say(new string('x', 5000));
        RuntimeStderr.Trim(10000);
        Assert.That(Words, Has.Length.EqualTo(5000), "below the limit");
        RuntimeStderr.Trim(1000);
        Say("Stack overflow.\n");
        Assert.That(Words, Is.EqualTo("Stack overflow.\n"), "at the start, no hole of the old length before it");
    }

    [Test]
    public void AProgramTheGameStartsDoesNotGetTheFile()
    {
        string was = Path.Combine(dir, "was.txt");
        File.WriteAllText(was, "");
        Assert.That(RuntimeStderr.Redirect(dir, 77), Is.True);
        RuntimeStderr.ForChild(() => Child("browser"));
        Assert.That(Words, Is.Empty);
        Say("after");
        Assert.That(Words, Is.EqualTo("after"), "the game's own goes to the file again");
        Assert.Throws<InvalidOperationException>(() => RuntimeStderr.ForChild(() => throw new InvalidOperationException()));
        Say("!");
        Assert.That(Words, Is.EqualTo("after!"), "also when the start fails");
    }

    [Test]
    public void AStandardErrorThatIsKeptOrIsNoneStays()
    {
        string file = Path.Combine(dir, "mine.txt");
        File.WriteAllText(file, "");
        Become(file);
        Assert.That(RuntimeStderr.Redirect(dir, 77), Is.False, "the player sent it to a file");
        Become("/dev/null");
        fcntl(2, 2, 1);   // F_SETFD, FD_CLOEXEC: what a start with a closed standard error leaves there is somebody else's file
        Assert.That(RuntimeStderr.Redirect(dir, 77), Is.False);
        Assert.That(File.Exists(RuntimeStderr.PathOf(dir, 77)), Is.False);
    }

    [Test]
    public void ALogFolderThatCannotBeMadeOrReadStopsNothing()
    {
        string file = Path.Combine(dir, "a-file");
        File.WriteAllText(file, "");
        Assert.That(RuntimeStderr.Redirect(Path.Combine(file, "logs"), 77), Is.False);
        string locked = Path.Combine(dir, "locked");
        Directory.CreateDirectory(locked);
        File.SetUnixFileMode(locked, UnixFileMode.UserExecute);
        try { Assert.DoesNotThrow(() => RuntimeStderr.RemoveOthers(locked, _ => false)); }
        finally { File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
    }

    [Test]
    public void EveryProgramTheGameOpensStartsWithoutTheFile()
    {
        string root = TestContext.CurrentContext.TestDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "game", "project.godot"))) root = Path.GetDirectoryName(root);
        Assert.That(root, Is.Not.Null);
        var call = new Regex(@"(?<!ForChild\(\(\) => )(?<!ForChild\(\(\) => Godot\.)\b(?:Godot\.)?OS\.ShellOpen\(");
        var bare = Directory.GetFiles(Path.Combine(root, "game"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + ".godot" + Path.DirectorySeparatorChar))
            .SelectMany(f => File.ReadLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal) && call.IsMatch(l)).Select(l => Path.GetFileName(f) + ": " + l.Trim())).ToArray();
        Assert.That(bare, Is.Empty, "a browser or file manager outlives the game and would write to the run's file: RuntimeStderr.ForChild");
    }
}
