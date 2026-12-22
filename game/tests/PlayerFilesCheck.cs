using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Ui;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/player_files.tscn) of the game's own files for the player: each is replaced whole (a reader of
/// the old one still reads all of it, nothing else is left beside it), one that cannot be read now is neither written over nor
/// deleted, imported keys that wait for a field stay until they were applied; and a web answer over the cap or a streamed
/// sound that fails ends there. Works in the run's own user folder and removes what it made.
/// Quits with 0 on pass, 1 on any failure.
/// </summary>
public partial class PlayerFilesCheck : Node
{
    const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
    const ulong AccountId = 9_100_000_001, CharacterId = 9_100_000_002;

    int failures;

    void Expect(bool ok, string what)
    {
        if (ok) return;
        failures++;
        GD.Print("player files: FAIL " + what);
    }

    /// <summary>One part of the check; what it throws is a failure of that part.</summary>
    void Part(string what, Action run)
    {
        try { run(); }
        catch (Exception e) { Expect(false, $"{what}: {e}"); }
    }

    static string Global(string userPath) => ProjectSettings.GlobalizePath(userPath);

    void ExpectReplacedWhole(string path, Action save, string what)
    {
        string old = new('x', 200_000);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, old);
        using (var reader = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            save();
            Expect(new StreamReader(reader).ReadToEnd() == old, what + ": the old file is changed in place");
        }
        Expect(File.ReadAllText(path) != old, what + ": saved");
        Expect(!Directory.GetFiles(Path.GetDirectoryName(path)).Any(f => f.StartsWith(path + ".", StringComparison.Ordinal)), what + ": a temporary file is left");
        File.Delete(path);
    }

    /// <summary>A file made where none was: it must get its name when it is whole.</summary>
    void ExpectAppearsWhole(string path, Func<bool> make, string what)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.Delete(path);
        string how = null, name = Path.GetFileName(path);
        using var seen = new ManualResetEventSlim();
        using (var watch = new FileSystemWatcher(Path.GetDirectoryName(path)) { NotifyFilter = NotifyFilters.FileName })
        {
            void Note(string file, string kind)
            {
                if (file != name) return;
                Interlocked.CompareExchange(ref how, kind, null);
                seen.Set();
            }
            watch.Created += (_, e) => Note(e.Name, "created");
            watch.Renamed += (_, e) => Note(e.Name, "renamed");
            watch.EnableRaisingEvents = true;
            Expect(make(), what + ": made");
            Expect(seen.Wait(5000), what + ": seen");
        }
        Expect(how == "renamed", $"{what}: {how}, not renamed");
        File.Delete(path);
    }

    static byte[] Png(int side)
    {
        using var img = Image.CreateEmpty(side, side, false, Image.Format.Rgba8);
        img.Fill(new Color(0.2f, 0.5f, 0.9f));
        return img.SavePngToBuffer();
    }

    public override void _Ready()
    {
        try
        {
            Part("language picks", LanguagePicks);
            Part("keybinds copy", KeybindsCopy);
            Part("waiting keybinds", WaitingKeybinds);
            Part("character folder", () => ExpectReplacedWhole(Global($"user://Config/{AccountId}/{CharacterId}/check.xml"),
                () => new CharacterFolder((long)AccountId, (long)CharacterId).Write("check.xml", "<ms2/>"), "character folder"));
            Part("own pictures", OwnPictures);
            Part("cached pictures", CachedPictures);
            Part("web answer", WebAnswer);
            Part("streamed sound", StreamedSound);   // last: thrown out of the feeder's thread, the failure ends the program
        }
        finally
        {
            string made = Global($"user://Config/{AccountId}");
            if (Directory.Exists(made)) Directory.Delete(made, true);
            GD.Print(failures == 0 ? "player files: PASS" : $"player files: {failures} failures");
            GetTree().Quit(failures == 0 ? 0 : 1);
        }
    }

    void LanguagePicks()
    {
        var file = (string)typeof(GameOptions).GetProperty("PickFile", Hidden)!.GetValue(null);
        var record = typeof(GameOptions).GetMethod("RecordPick", Hidden)!;
        byte[] own = File.Exists(file) ? File.ReadAllBytes(file) : null;
        try
        {
            ExpectReplacedWhole(file, () => record.Invoke(null, new object[] { 0, 1 }), "language picks");
            record.Invoke(null, new object[] { 0, 1 });
            string before = File.ReadAllText(file);
            using (new FileStream(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                record.Invoke(null, new object[] { 1, 2 });
            Expect(File.ReadAllText(file) == before, "language picks: a file that cannot be read is written over");
            record.Invoke(null, new object[] { 1, 2 });
            Expect(LanguageChoice.Parse(File.ReadAllText(file)).Count == 2, "language picks: the next pick is added");
        }
        finally
        {
            if (own == null) File.Delete(file);
            else File.WriteAllBytes(file, own);
        }
    }

    void KeybindsCopy()
    {
        var write = typeof(SettingsBackupHost).GetMethod("WriteKeybindsCopy", Hidden)!;
        ExpectReplacedWhole(Global($"user://Config/{AccountId}/{CharacterId}/check-keys.xml"),
            () => write.Invoke(null, new object[] { (ulong?)AccountId, (ulong?)CharacterId, "check-keys.xml", "<ms2/>" }), "keybinds copy");
    }

    void WaitingKeybinds()
    {
        string file = Path.Combine((string)typeof(SettingsBackupHost).GetProperty("ConfigRootPath", Hidden)!.GetValue(null), SettingsArchive.PendingKeybindsFileName);
        Expect(!File.Exists(file), "waiting keybinds: the run starts without any");
        var keys = new KeyTable(PackSet.Shared(Settings.DataDir), "en");
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        File.WriteAllText(file, SettingsArchive.SerializeKeybindsXml(keys.ExportBindings()));
        try
        {
            void Refuse(IReadOnlyList<Ms2.Net.Packets.KeyBinding> _) => throw new InvalidOperationException("not applied");
            keys.KeysSentToServer += Refuse;
            bool threw = false;
            try { SettingsBackupHost.ConsumePendingKeybinds(keys); }
            catch (InvalidOperationException) { threw = true; }
            Expect(threw, "waiting keybinds: the apply reached the send");
            Expect(File.Exists(file), "waiting keybinds: deleted before they were applied");
            keys.KeysSentToServer -= Refuse;
            if (!File.Exists(file)) return;
            Expect(SettingsBackupHost.ConsumePendingKeybinds(keys) > 0, "waiting keybinds: the next entry applies them");
            Expect(!File.Exists(file), "waiting keybinds: applied and still there");
        }
        finally { File.Delete(file); }
    }

    void OwnPictures()
    {
        const string From = "user://ugc/check/from.png";
        Directory.CreateDirectory(Path.GetDirectoryName(Global(From)));
        File.WriteAllBytes(Global(From), Png(64));
        var files = new UgcFileService(this);
        void Made(string name, Func<string, bool> make) =>
            ExpectAppearsWhole(Global("user://ugc/check/" + name), () => make("user://ugc/check/" + name), "own pictures: " + name);
        try
        {
            Made("thumbnail.png", to => files.MakeThumbnail(From, to, 32) == 0);
            Made("texture.png", to => files.ConvertTexture(From, to, 32, true) == 0);
            Made("texture.dds", to => files.ConvertTexture(From, to, 32, false) == 0);
            Made("banner.png", to => files.ConvertBanner(From, to, 32, 32) == 0);
            Made("packed.m2u", to => files.CompressM2u(From, to) == 0);
            Made("copy.png", to => files.Copy(From, to) && File.ReadAllBytes(Global(to)).AsSpan().SequenceEqual(File.ReadAllBytes(Global(From))));
        }
        finally { Directory.Delete(Path.GetDirectoryName(Global(From)), true); }
    }

    void CachedPictures()
    {
        foreach (var (what, dir, load) in new (string, string, Func<string, Texture2D>)[]
        {
            ("profile picture", ProfileImageService.Dir, ProfileImageService.Texture),
            ("banner", BannerImageService.Dir, BannerImageService.Texture),
        })
        {
            string name = $"held_check_{System.Environment.ProcessId}.png", file = Global(dir + name);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllBytes(file, Png(8));
            try
            {
                using (new FileStream(file, FileMode.Open, System.IO.FileAccess.Read, FileShare.None))
                    Expect(load(name) == null, what + ": a held file loads");
                Expect(File.Exists(file), what + ": deleted because it could not be read once");
                if (File.Exists(file)) Expect(load(name) != null, what + ": loads when it can be read");
                string bad = "bad_" + name;
                File.WriteAllText(Global(dir + bad), "not a picture");
                Expect(load(bad) == null && !File.Exists(Global(dir + bad)), what + ": a file that is no picture is deleted, as before");
            }
            finally { File.Delete(file); }
        }
    }

    /// <summary>A small answer arrives, one over 4 MB never does: asked in that order, the small one again after it.</summary>
    void WebAnswer()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        bool Arrives(int length)
        {
            using var got = new ManualResetEventSlim();
            int answered = -1;
            WebApiGet.Get($"http://127.0.0.1:{port}/", s => { answered = s.Length; got.Set(); });
            var serve = Task.Run(() =>
            {
                using var client = listener.AcceptTcpClient();
                using var s = client.GetStream();
                s.ReadTimeout = s.WriteTimeout = 5000;
                var ask = new byte[4096];
                _ = s.Read(ask, 0, ask.Length);
                try
                {
                    // no length told: the cap has to hold on what arrives
                    s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n"));
                    var part = new byte[65536];
                    Array.Fill(part, (byte)'a');
                    for (int sent = 0; sent < length; sent += part.Length) s.Write(part, 0, Math.Min(part.Length, length - sent));
                }
                catch (IOException) { }   // the asker stopped reading
            });
            Expect(serve.Wait(10_000), $"web answer: {length} bytes served");
            bool arrived = got.Wait(length > 1 << 20 ? 1500 : 5000);
            Expect(!arrived || answered == length, $"web answer: {answered} of {length} bytes");
            return arrived;
        }
        Expect(Arrives(3000), "web answer: a small one arrives");
        Expect(!Arrives(9 << 20), "web answer: 9 MB are taken");
        Expect(Arrives(3000), "web answer: a small one arrives after it");
    }

    /// <summary>Two streamed sounds of silent frames; one's decode fails (its cursor's decoder taken away), the other's whole
    /// pass does (its lock taken away). Both end, and the program and the next sound go on.</summary>
    void StreamedSound()
    {
        // MPEG 1 layer II, 192 kbit/s, 44.1 kHz stereo: header only, every allocation 0
        const int FrameBytes = 144 * 192000 / 44100, Frames = 400;
        var mpeg = new byte[FrameBytes * Frames];
        for (int i = 0; i < Frames; i++) new byte[] { 0xff, 0xfd, 0xa0, 0x00 }.CopyTo(mpeg, i * FrameBytes);
        var sound = MpegStream.Open(mpeg);
        Expect(sound != null, "streamed sound: the frames open");
        if (sound == null) return;
        var players = new List<AudioStreamPlayer>();
        StreamFeed Play()
        {
            var p = new AudioStreamPlayer { Stream = StreamFeed.Generator(sound.Rate) };
            AddChild(p);
            players.Add(p);
            var f = new StreamFeed(_ => { });
            f.Start(() => p.Play(), p.GetStreamPlayback, sound, 0, true, 0);
            return f;
        }
        static object Field(object o, string name) => o.GetType().GetField(name, Hidden)!.GetValue(o);
        static void Take(object o, string name) => o.GetType().GetField(name, Hidden)!.SetValue(o, null);
        static bool Within(Func<bool> done)
        {
            ulong until = Time.GetTicksMsec() + 5000;
            while (!done() && Time.GetTicksMsec() < until) Thread.Sleep(5);
            return done();
        }

        int before = StreamFeeder.Count;
        var decode = Play();
        Expect(decode.Active, "streamed sound: plays");
        Take(Field(decode, "cursor"), "decoder");
        Expect(Within(() => (bool)Field(decode, "ended")), "streamed sound: one that does not decode ends");
        decode.Stop();
        var whole = Play();
        Take(whole, "gate");
        Expect(Within(() => StreamFeeder.Count == before), "streamed sound: one whose pass fails is taken off");
        var next = Play();
        long at = (long)Field(next, "pushed");
        Expect(Within(() => (long)Field(next, "pushed") > at), "streamed sound: the feeder still fills the next one");
        next.Stop();
        foreach (var p in players) { p.Stop(); p.Free(); }
    }
}
