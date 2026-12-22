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
using Ms2.Ui;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/profile_image_part_race.tscn) that:
/// 1) two concurrent ProfileImageService.Fetch downloads for the same file name use distinct temporary .part paths and
///    both succeed without clobbering each other's decode or rename;
/// 2) when rename fails, a 0-byte target on disk is rejected while a valid non-empty target is accepted
///    (CUgcDownloadCtrl::OnFailure, ugcmanager_2.cpp:389-402);
/// 3) leaving the tree (_ExitTree) cancels an in-flight download and removes only this service's own .part file without
///    touching another process's .part file.
/// Quits with 0 when all checks pass, else 1.
/// </summary>
public partial class ProfileImagePartRaceCheck : Node
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    const ulong WaitTimeoutMs = 10_000;

    static byte[] TinyPng()
    {
        using var img = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8);
        img.Fill(new Color(0.2f, 0.5f, 0.9f, 1f));
        return img.SavePngToBuffer();
    }

    async Task WaitUntil(Func<bool> done, ulong timeoutMs)
    {
        ulong until = Time.GetTicksMsec() + timeoutMs;
        while (!done() && Time.GetTicksMsec() < until)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    static void SetDirWritable(string path, bool writable)
    {
        if (OperatingSystem.IsWindows() || !Directory.Exists(path)) return;
        File.SetUnixFileMode(path, writable
            ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            : UnixFileMode.UserRead | UnixFileMode.UserExecute);
    }

    public override async void _Ready()
    {
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }

        int pid = System.Environment.ProcessId;
        string testName = $"part_race_check_{pid}.png";
        string zeroName = $"part_zero_check_{pid}.png";
        string validName = $"part_valid_check_{pid}.png";
        string abortName = $"part_abort_check_{pid}.png";
        string foreignPartName = $"{abortName}.999999999.1.part";
        string roSubDir = $"race_ro_{pid}/";

        string dir = ProfileImageService.Dir;
        string finalPath = dir + testName;
        string roUserDir = dir + roSubDir;
        string globalDir = ProjectSettings.GlobalizePath(dir);
        string roGlobalDir = Path.Combine(globalDir, $"race_ro_{pid}");
        string foreignPartGlobal = Path.Combine(globalDir, foreignPartName);

        using var cts = new CancellationTokenSource();
        TcpListener listener = null;
        Task serve = null;
        ProfileImageService svc = null;
        ProfileImageService abortSvc = null;
        LruCache<string, ImageTexture> cache = null;
        LruCache<string, ImageTexture> roCache = null;
        LruCache<string, ImageTexture> abortCache = null;
        string abortPart = null;

        try
        {
            if (Godot.FileAccess.FileExists(finalPath)) DirAccess.RemoveAbsolute(finalPath);

            byte[] png = TinyPng();
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string host = $"http://127.0.0.1:{port}";

            async Task ServeAsync(CancellationToken ct)
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        using var client = await listener.AcceptTcpClientAsync(ct);
                        using var stream = client.GetStream();
                        var buf = new byte[1024];
                        _ = await stream.ReadAsync(buf.AsMemory(0, buf.Length), ct);
                        string header = $"HTTP/1.1 200 OK\r\nContent-Type: image/png\r\nContent-Length: {png.Length}\r\nConnection: close\r\n\r\n";
                        byte[] hb = Encoding.ASCII.GetBytes(header);
                        await stream.WriteAsync(hb.AsMemory(), ct);
                        await stream.WriteAsync(png.AsMemory(), ct);
                        await stream.FlushAsync(ct);
                    }
                }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { }
                catch (SocketException) { }
                catch (IOException) { }
            }
            serve = ServeAsync(cts.Token);

            var fetch = typeof(ProfileImageService).GetMethod("Fetch", Private);
            Check(fetch != null, "ProfileImageService.Fetch method not found");
            if (fetch == null) return;

            // 1. Concurrent fetches for the same file name use distinct .part paths and both succeed.
            svc = new ProfileImageService();
            AddChild(svc);
            cache = new LruCache<string, ImageTexture>(8, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
            var results = new List<bool>();
            Action<bool> onDone = ok => results.Add(ok);
            string url = $"{host}/data/profiles/avatar/1/{testName}";

            fetch.Invoke(svc, new object[] { host, dir, "data/profiles/avatar/1/" + testName, url, testName, cache, onDone, null, false });
            fetch.Invoke(svc, new object[] { host, dir, "data/profiles/avatar/1/" + testName, url, testName, cache, onDone, null, false });

            var partPaths = new List<string>();
            for (int i = 0; i < svc.GetChildCount(); i++)
                if (svc.GetChild(i) is HttpRequest req) partPaths.Add(req.DownloadFile);

            Check(partPaths.Count == 2, $"expected 2 HttpRequest children, got {partPaths.Count}");
            Check(partPaths.Distinct(StringComparer.Ordinal).Count() == 2, $"concurrent fetches collided on temp path: [{string.Join(", ", partPaths)}]");
            Check(partPaths.All(p => p.StartsWith(dir, StringComparison.Ordinal) && p.EndsWith(".part", StringComparison.Ordinal)),
                $"unexpected temp paths: [{string.Join(", ", partPaths)}]");

            await WaitUntil(() => results.Count >= 2, WaitTimeoutMs);

            Check(results.Count == 2 && results.All(r => r), $"expected both fetches to succeed, got [{string.Join(", ", results)}]");
            Check(Godot.FileAccess.FileExists(finalPath), "final cached file missing after download");
            string[] leftovers = Directory.Exists(globalDir) ? Directory.GetFiles(globalDir, testName + "*.part") : Array.Empty<string>();
            Check(leftovers.Length == 0, $"leftover .part files: [{string.Join(", ", leftovers)}]");

            // 2. Rename-failure fallback: reject a 0-byte target on disk, accept a valid non-empty target.
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(roGlobalDir);
                roCache = new LruCache<string, ImageTexture>(8, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());

                // 2a. Pre-existing 0-byte target in a dir that becomes read-only before Finish -> must fail.
                string zeroGlobal = Path.Combine(roGlobalDir, zeroName);
                File.WriteAllBytes(zeroGlobal, Array.Empty<byte>());
                var zeroResults = new List<bool>();
                Action<bool> onZero = ok => zeroResults.Add(ok);
                fetch.Invoke(svc, new object[] { host, roUserDir, "data/profiles/avatar/1/" + zeroName, $"{host}/data/profiles/avatar/1/{zeroName}", zeroName, roCache, onZero, null, false });
                HttpRequest zeroReq = null;
                for (int i = 0; i < svc.GetChildCount(); i++)
                    if (svc.GetChild(i) is HttpRequest r && r.DownloadFile.StartsWith(roUserDir, StringComparison.Ordinal)) zeroReq = r;
                Check(zeroReq != null, "0-byte fallback check: HttpRequest child missing");
                if (zeroReq != null)
                {
                    zeroReq.RequestCompleted += (_, _, _, _) => SetDirWritable(roGlobalDir, false);
                    await WaitUntil(() => zeroResults.Count >= 1, WaitTimeoutMs);
                }
                SetDirWritable(roGlobalDir, true);
                Check(zeroResults.Count == 1 && !zeroResults[0], $"0-byte target must be rejected when rename fails, got [{string.Join(", ", zeroResults)}]");
                Check(!roCache.TryGetValue(zeroName, out _), "0-byte target must not populate texture cache");

                // 2b. Pre-existing valid non-empty target in a dir that becomes read-only before Finish -> must succeed.
                string validGlobal = Path.Combine(roGlobalDir, validName);
                File.WriteAllBytes(validGlobal, png);
                var validResults = new List<bool>();
                Action<bool> onValid = ok => validResults.Add(ok);
                fetch.Invoke(svc, new object[] { host, roUserDir, "data/profiles/avatar/1/" + validName, $"{host}/data/profiles/avatar/1/{validName}", validName, roCache, onValid, null, false });
                HttpRequest validReq = null;
                for (int i = 0; i < svc.GetChildCount(); i++)
                    if (svc.GetChild(i) is HttpRequest r && r.DownloadFile.StartsWith(roUserDir, StringComparison.Ordinal) && r != zeroReq) validReq = r;
                Check(validReq != null, "non-empty fallback check: HttpRequest child missing");
                if (validReq != null)
                {
                    validReq.RequestCompleted += (_, _, _, _) => SetDirWritable(roGlobalDir, false);
                    await WaitUntil(() => validResults.Count >= 1, WaitTimeoutMs);
                }
                SetDirWritable(roGlobalDir, true);
                Check(validResults.Count == 1 && validResults[0], $"non-empty target should succeed when rename fails, got [{string.Join(", ", validResults)}]");
                Check(roCache.TryGetValue(validName, out _), "non-empty target should populate texture cache");
            }

            // 3. _ExitTree cancels an in-flight fetch/decode and removes only its own .part file, preserving foreign .part files.
            Directory.CreateDirectory(globalDir);
            File.WriteAllBytes(foreignPartGlobal, Encoding.ASCII.GetBytes("other-process"));
            abortSvc = new ProfileImageService();
            AddChild(abortSvc);
            abortCache = new LruCache<string, ImageTexture>(8, StringComparer.OrdinalIgnoreCase, t => t?.Dispose());
            var abortResults = new List<bool>();
            Action<bool> onAbort = ok => abortResults.Add(ok);
            fetch.Invoke(abortSvc, new object[] { host, dir, "data/profiles/avatar/1/" + abortName, $"{host}/data/profiles/avatar/1/{abortName}", abortName, abortCache, onAbort, null, false });
            HttpRequest abortReq = null;
            for (int i = 0; i < abortSvc.GetChildCount(); i++)
                if (abortSvc.GetChild(i) is HttpRequest r) abortReq = r;
            abortPart = abortReq?.DownloadFile;
            Check(!string.IsNullOrEmpty(abortPart) && abortPart.EndsWith(".part", StringComparison.Ordinal),
                $"abort check: expected .part DownloadFile, got '{abortPart}'");
            if (abortReq != null && !string.IsNullOrEmpty(abortPart))
            {
                string abortPartGlobal = ProjectSettings.GlobalizePath(abortPart);
                bool abortExited = false;
                bool partExistedAtExit = false;
                abortReq.RequestCompleted += (_, _, _, _) =>
                {
                    partExistedAtExit = File.Exists(abortPartGlobal);
                    if (abortSvc != null && abortSvc.GetParent() == this) RemoveChild(abortSvc);
                    abortExited = true;
                };
                await WaitUntil(() => abortExited, WaitTimeoutMs);
                Check(abortExited, "abort check: download did not reach RequestCompleted");
                Check(partExistedAtExit, $"abort check: in-flight .part file missing before _ExitTree: {abortPart}");
                abortSvc.Free();
                abortSvc = null;
                Check(!File.Exists(abortPartGlobal), $"aborted fetch left own .part file behind: {abortPart}");
                Check(File.Exists(foreignPartGlobal), "aborted fetch removed another process's .part file");
                Check(abortResults.Count == 0, $"aborted fetch should not invoke done callback, got [{string.Join(", ", abortResults)}]");
            }
        }
        catch (Exception e)
        {
            fails.Add("unexpected exception: " + e);
        }
        finally
        {
            cts.Cancel();
            try { listener?.Stop(); } catch { }
            if (serve != null) try { await serve.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }

            if (abortSvc != null)
            {
                if (abortSvc.GetParent() == this) RemoveChild(abortSvc);
                abortSvc.Free();
            }
            if (svc != null)
            {
                if (svc.GetParent() == this) RemoveChild(svc);
                svc.Free();
            }

            cache?.Remove(testName);
            roCache?.Remove(zeroName);
            roCache?.Remove(validName);
            abortCache?.Remove(abortName);

            try { if (Godot.FileAccess.FileExists(finalPath)) DirAccess.RemoveAbsolute(finalPath); } catch { }
            try { if (!string.IsNullOrEmpty(abortPart) && Godot.FileAccess.FileExists(abortPart)) DirAccess.RemoveAbsolute(abortPart); } catch { }
            try { if (File.Exists(foreignPartGlobal)) File.Delete(foreignPartGlobal); } catch { }
            try
            {
                if (Directory.Exists(globalDir))
                {
                    foreach (string f in Directory.GetFiles(globalDir, testName + "*.part")) try { File.Delete(f); } catch { }
                    foreach (string f in Directory.GetFiles(globalDir, abortName + "*.part")) try { File.Delete(f); } catch { }
                }
            }
            catch { }
            try
            {
                SetDirWritable(roGlobalDir, true);
                if (Directory.Exists(roGlobalDir)) Directory.Delete(roGlobalDir, true);
            }
            catch { }

            if (fails.Count == 0)
            {
                GD.Print("ProfileImagePartRaceCheck: PASS");
                GetTree().Quit(0);
            }
            else
            {
                foreach (var f in fails) GD.PrintErr("ProfileImagePartRaceCheck FAIL: " + f);
                GetTree().Quit(1);
            }
        }
    }
}
