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
using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using Ms2Godot.Net;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Check on a display (res://tests/shop_banners_and_designer.tscn) in the real HUD over an unconnected session.
/// The merat market's first visit with more home banners than downloads run at once (<see cref="BannerImages.MaxInFlight"/>): the
/// pictures come over a proxy of the check's own, one of them is refused, and every other banner must be downloaded and shown.
/// The item designer: each model is turned and zoomed, and Initialize must bring the angle and the camera back.
/// --out DIR saves pictures. Quits with 0 when all of that holds, else 1. Needs an empty user folder (no banner downloaded before).
/// </summary>
public partial class ShopBannersAndDesignerCheck : Node
{
    public override void _Ready()
    {
        FieldContents.ShowInputGuide = false;
        GetTree().Root.Size = new Vector2I(1280, 720);
        GetTree().Root.CallDeferred(Node.MethodName.AddChild, new ShopBannersAndDesignerDriver());
        GetTree().CallDeferred(SceneTree.MethodName.ChangeSceneToFile, "res://ui/hud.tscn");
    }
}

/// <summary>The check's driver, at the tree root so it outlives the scene change to the HUD.</summary>
public partial class ShopBannersAndDesignerDriver : Node
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    const int Banners = 9, Refused = 3, AnswerMs = 250;

    string shotDir;
    int failures;

    void Fail(string what) { failures++; GD.Print("shop banners and designer: FAIL " + what); }

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    async Task<bool> UntilMs(Func<bool> cond, ulong ms)
    {
        ulong end = Time.GetTicksMsec() + ms;
        while (Time.GetTicksMsec() < end) { if (cond()) return true; await Frames(1); }
        return cond();
    }

    Image Shot(string name)
    {
        var img = GetViewport().GetTexture().GetImage();
        if (shotDir != null)
        {
            DirAccess.MakeDirRecursiveAbsolute(shotDir);
            img.SavePng(Path.Combine(shotDir, name));
        }
        return img;
    }

    static string Name(int i) => $"homeproduct_{i + 1:00}";
    static string Url(int i) => $"http://banners.example/{Name(i)}.png";
    static Color ColorOf(int i) => Color.FromHsv(i / (float)Banners, 0.85f, 0.9f);

    /// <summary>The banner's picture: its own colour with one white bar more than the banner before it.</summary>
    static byte[] Picture(int i)
    {
        using var img = Image.CreateEmpty(538, 227, false, Image.Format.Rgb8);
        img.Fill(ColorOf(i));
        for (int b = 0; b <= i; b++) img.FillRect(new Rect2I(30 + b * 30, 60, 14, 100), Colors.White);
        return img.SavePngToBuffer();
    }

    /// <summary>A proxy for the banner addresses: every answer takes <see cref="AnswerMs"/>, <see cref="Refused"/>'s is a 404.</summary>
    sealed class BannerProxy : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly byte[][] pictures;
        int running;
        public int Most, Asked;
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public BannerProxy(byte[][] pictures)
        {
            this.pictures = pictures;
            listener.Start();
            _ = Accept();
        }

        async Task Accept()
        {
            try { while (true) { var c = await listener.AcceptTcpClientAsync().ConfigureAwait(false); _ = Task.Run(() => Answer(c)); } }
            catch (Exception e) when (e is SocketException or ObjectDisposedException) { }
        }

        async Task Answer(TcpClient client)
        {
            using (client)
            {
                int now = Interlocked.Increment(ref running);
                InterlockedMax(ref Most, now);
                try
                {
                    var stream = client.GetStream();
                    using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);
                    string first = await reader.ReadLineAsync() ?? "";
                    while (await reader.ReadLineAsync() is { Length: > 0 }) { }
                    Interlocked.Increment(ref Asked);
                    await Task.Delay(AnswerMs);
                    int at = pictures.Length - 1;
                    while (at >= 0 && !first.Contains($"/{Name(at)}.png", StringComparison.Ordinal)) at--;
                    byte[] body = at < 0 || at == Refused ? Array.Empty<byte>() : pictures[at];
                    string head = $"HTTP/1.1 {(body.Length == 0 ? "404 Not Found" : "200 OK")}\r\nContent-Type: image/png\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                    await stream.WriteAsync(body);
                }
                catch (IOException) { }
                finally { Interlocked.Decrement(ref running); }
            }
        }

        static void InterlockedMax(ref int at, int value)
        {
            int seen;
            while (value > (seen = Volatile.Read(ref at)) && Interlocked.CompareExchange(ref at, value, seen) != seen) { }
        }

        public void Dispose() => listener.Stop();
    }

    public override async void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--out") shotDir = args[i + 1];
        LiveSession session = null;
        try
        {
            if (!await UntilMs(() => GetTree().CurrentScene is HudScene, 30_000)) { Fail("no HUD"); return; }
            var hud = (HudScene)GetTree().CurrentScene;
            session = new LiveSession { Name = "LiveSession" };
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, session);
            await Frames(10);
            await MarketBanners(hud, session);
            await Designer(hud);
        }
        catch (Exception e) { Fail(e.ToString()); }
        finally
        {
            typeof(LiveSession).GetProperty("Instance")!.SetValue(null, null);
            session?.QueueFree();
            GD.Print(failures == 0 ? "shop banners and designer: ok" : $"shop banners and designer: {failures} failures");
            GetTree().Quit(failures == 0 ? 0 : 1);
        }
    }

    async Task MarketBanners(HudScene hud, LiveSession live)
    {
        for (int i = 0; i < Banners; i++)
            if (BannerImageService.Images.CachedPath(Url(i)).Length > 0) { Fail("a banner is downloaded already: not a first visit"); return; }
        var pictures = Enumerable.Range(0, Banners).Select(Picture).ToArray();
        using var proxy = new BannerProxy(pictures);
        BannerImageService.Attach(this);
        var service = GetNode("BannerImages");
        service.ChildEnteredTree += n => { if (n is HttpRequest http) http.SetHttpProxy("127.0.0.1", proxy.Port); };
        live.AdBanners.Apply(new BannerList(Enumerable.Range(0, Banners)
            .Select(i => new AdBannerData(AdBannerStore.Merat, Name(i), "merat", "", "", Url(i), -1, 0, long.MaxValue)).ToArray()));

        var c = hud.OpenMeratMarket();
        if (c == null) { Fail("the market did not open"); return; }
        bool Shown(int i) => c.FindBanner(Name(i)) is { ImgPath.Length: > 0 };
        if (!await UntilMs(() => c.FindBanner(Name(0)) != null, 20_000)) { Fail("the market has no banners"); return; }
        // the home page's answer: a product of every banner's category, its row has the banner behind it
        live.MeratHeld.Apply(new MeretMarketBrowse
        {
            Mode = 0x65, Page = 0, HomeGroups = new[] { new List<MeratProduct>(), new(), new() },
            Products = Enumerable.Range(0, Banners).Select(i => new MeratProduct
            {
                Kind = 0, Key = new MeratKey(0, 500 + i),
                Premium = new MeratPremiumProduct { Id = 500 + i, JobFlags = 0xfff, Category = Name(i), Name = Name(i), ItemId = 20000001 },
            }).ToList(),
        });
        bool all = await UntilMs(() => Enumerable.Range(0, Banners).All(i => i == Refused || Shown(i)), 10_000);
        await Frames(5);
        for (int i = 0; i < Banners; i++)
            if (Shown(i) == (i == Refused)) Fail($"banner {Name(i)} {(i == Refused ? "has a picture though it was refused" : "has no picture")}");
        if (proxy.Asked != Banners) Fail($"{proxy.Asked} of {Banners} banners were asked for");
        if (proxy.Most > BannerImages.MaxInFlight) Fail($"{proxy.Most} downloads ran at once");
        if (BannerImageService.Images.InFlightCount != 0) Fail($"{BannerImageService.Images.InFlightCount} downloads never ended");
        GD.Print($"shop banners: {proxy.Asked} asked, at most {proxy.Most} at once, all there: {all}");

        // the pictures on the page, every page of the list in turn
        var home = typeof(MeratMarketDialogController).GetMethod("Page", Any, new[] { typeof(int) })!.Invoke(c, new object[] { 0 });
        if (home == null) { Fail("no home page"); return; }
        var most = new int[Banners];
        int page = 0;
        var pageButtons = c.Host.Invoke(home, "getChildAt", (int)Rt.ToNumber(c.Host.Get(home, "numChildren")) - 1);   // the clip of 1 .. 5, added last
        for (; page < (int)Rt.ToNumber(c.Host.Get(pageButtons, "numChildren")); page++)
        {
            var button = c.Host.Invoke(pageButtons, "getChildAt", page);
            if (!Rt.ToBoolean(c.Host.Get(button, "visible"))) break;
            c.Host.Set(button, "selected", true);
            await UntilMs(() => false, 1_000);
            using var img = Shot($"market_{page + 1}.png");
            for (int i = 0; i < Banners; i++) most[i] = Math.Max(most[i], Count(img, ColorOf(i)));
        }
        GD.Print($"shop banners: {page} pages, pixels of the banners {string.Join(", ", most)}");
        for (int i = 0; i < Banners; i++)
            if (most[i] > 5_000 == (i == Refused)) Fail($"banner {Name(i)} {(i == Refused ? "is" : "is not")} on the page ({most[i]} pixels)");
        c.CloseAtOnce();
        await Frames(5);
    }

    static int Count(Image img, Color want)
    {
        int n = 0;
        using var rgb = (Image)img.Duplicate();
        rgb.Convert(Image.Format.Rgb8);
        var data = rgb.GetData();
        int r = want.R8, g = want.G8, b = want.B8;
        for (int i = 0; i + 2 < data.Length; i += 3)
            if (Math.Abs(data[i] - r) < 12 && Math.Abs(data[i + 1] - g) < 12 && Math.Abs(data[i + 2] - b) < 12) n++;
        return n;
    }

    async Task Designer(HudScene hud)
    {
        var c = hud.OpenUgcItemEdit();
        if (c == null) { Fail("the item designer did not open"); return; }
        if (!await UntilMs(() => hud.UgcItemEditView is { ModelShown: true }, 30_000)) { Fail("the item designer shows no model"); return; }
        var view = hud.UgcItemEditView;
        var camera = (Camera3D)typeof(UgcItemEditPreview).GetField("camera", Any)!.GetValue(view);
        var roots = (Node3D[])typeof(UgcItemEditPreview).GetField("roots", Any)!.GetValue(view);
        await Frames(30);
        foreach (int model in new[] { 0, 2 })
        {
            c.OnCallback("onChangeModel", new object[] { model });
            await UntilMs(() => view.ActiveModel == model && view.ModelShown, 10_000);
            c.OnCallback("onClickInitialize", Array.Empty<object>());
            await Frames(20);
            var angle = c.Avatar.Angle; var eye = camera.GlobalPosition; var stand = roots[model].Transform;
            Shot($"designer_{model}_a_start.png").Dispose();
            c.OnCallback("OnAvatarMouseDown", new object[] { 1 });
            c.OnCallback("OnAvatarMouseMove", new object[] { 260, 0, 1 });
            for (int i = 0; i < 3; i++) { c.OnCallback("OnAvatarMouseWheel", new object[] { 1 }); await UntilMs(() => false, 300); }
            if (c.Avatar.Angle == angle || roots[model].Transform.IsEqualApprox(stand)) Fail($"model {model} did not turn");
            if (camera.GlobalPosition.DistanceTo(eye) < 1f) Fail($"model {model}: the camera did not move");
            Shot($"designer_{model}_b_turned.png").Dispose();
            c.OnCallback("onClickInitialize", Array.Empty<object>());
            await Frames(20);
            if (c.Avatar.Angle != angle || !roots[model].Transform.IsEqualApprox(stand)) Fail($"model {model}: Initialize left the angle at {c.Avatar.Angle}, not {angle}");
            if (camera.GlobalPosition.DistanceTo(eye) > 0.01f) Fail($"model {model}: Initialize left the camera {camera.GlobalPosition.DistanceTo(eye):0.0} away");
            Shot($"designer_{model}_c_initialized.png").Dispose();
        }
        c.CloseAtOnce();
        await Frames(5);
    }
}
