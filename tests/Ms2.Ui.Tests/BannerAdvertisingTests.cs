using System;
using System.Collections.Generic;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Shop;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

[DataFixture]
public sealed class BannerAdvertisingTests
{
    [Test]
    public void AdBannerStore_FirstActiveAndFindByName_PreferLanguageSlotThenWildcard()
    {
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            new AdBannerData(5, "title_any", "title", "link", "https://example.com/any", "https://example.com/any.png", -1, 100, 200),
            new AdBannerData(5, "title_kr", "title", "link", "https://example.com/kr", "https://example.com/kr.png", 0, 100, 200),
            new AdBannerData(2, "promo_a", "merat", "link", "https://example.com/p", "https://example.com/p.png", -1, 100, 200),
            new AdBannerData(5, "expired", "title", "link", "https://example.com/old", "https://example.com/old.png", 0, 10, 50),
        }));

        Assert.That(store.FirstActive(AdBannerStore.Title, 0, 150)?.TypeName, Is.EqualTo("title_kr"));
        Assert.That(store.FirstActive(AdBannerStore.Title, 1, 150)?.TypeName, Is.EqualTo("title_any"));
        Assert.That(store.FirstActive(AdBannerStore.Title, 0, 250), Is.Null);
        Assert.That(store.FindByName(AdBannerStore.Merat, "promo_a", 0, 150)?.Str40, Is.EqualTo("https://example.com/p.png"));

        store.Clear();
        Assert.That(store.All, Is.Empty);
    }

    [Test]
    public void BannerImages_EnforcesUrlValidationInFlightBoundAndClear()
    {
        var requested = new List<(int Kind, string Url, string File)>();
        var ready = new List<(int Kind, string Url, string Path)>();
        var images = new BannerImages();
        images.DownloadRequested += (k, u, f) => requested.Add((k, u, f));
        images.Ready += (k, u, p) => ready.Add((k, u, p));

        Assert.That(BannerImages.IsAllowedUrl("file:///etc/passwd"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("../evil.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("javascript:alert(1)"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://localhost/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://localhost./a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://sub.localhost/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://host.local/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://meta.internal/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://127.0.0.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://127.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[::1]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[::ffff:127.0.0.1]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[::ffff:10.0.0.1]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[::ffff:169.254.169.254]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://0.0.0.0/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[::]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://169.254.169.254/latest/meta-data"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[fe80::1]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://[fc00::1]/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://10.0.0.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://172.16.0.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://172.31.255.254/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://192.168.1.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://100.64.0.1/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://100.127.255.254/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("http://user:pass@cdn.example.com/a.png"), Is.False);
        Assert.That(BannerImages.IsAllowedUrl("https://cdn.example.com/a.png"), Is.True);
        Assert.That(BannerImages.IsAllowedUrl("http://172.32.0.1/a.png"), Is.True);
        Assert.That(BannerImages.IsAllowedUrl("http://100.63.255.255/a.png"), Is.True);
        Assert.That(BannerImages.FileName("https://cdn.example.com/banner.jpg"), Does.EndWith(".jpg"));
        Assert.That(BannerImages.FileOfPath("./Custom/Download/Banner/abc123.png"), Is.EqualTo("abc123.png"));
        Assert.That(BannerImages.FileOfPath("./Custom/Download/Banner/../evil.png"), Is.Null);

        for (int i = 0; i < BannerImages.MaxInFlight + 2; i++)
            images.Request(0xcd, $"https://cdn.example.com/b{i}.png");

        Assert.That(requested.Count, Is.EqualTo(BannerImages.MaxInFlight));
        Assert.That(images.InFlightCount, Is.EqualTo(BannerImages.MaxInFlight));

        images.Completed(0xcd, "https://cdn.example.com/b0.png", true);
        Assert.That(images.InFlightCount, Is.EqualTo(BannerImages.MaxInFlight), "a waiting request takes the free place");
        Assert.That(ready, Has.Count.EqualTo(1));

        images.Clear();
        Assert.That((images.InFlightCount, images.WaitingCount), Is.EqualTo((0, 0)));

        // Stale completion after logout (Clear) must not raise Ready
        int readyBefore = ready.Count;
        images.Completed(0xcd, "https://cdn.example.com/b1.png", true);
        Assert.That(ready.Count, Is.EqualTo(readyBefore));
    }

    [Test]
    public void EveryBannerAskedForIsDownloadedEvenOverTheLimit()
    {
        static string Url(int i) => $"https://cdn.example.com/w{i}.png";
        int n = BannerImages.MaxInFlight * 2 + 1;
        var requested = new List<string>();
        var ready = new List<string>();
        var images = new BannerImages();
        images.DownloadRequested += (_, u, _) => requested.Add(u);
        images.Ready += (_, u, _) => ready.Add(u);
        for (int turn = 0; turn < 2; turn++)          // asked for twice: still one download each
            for (int i = 0; i < n; i++) images.Request(0xcd, Url(i));
        Assert.That((requested.Count, images.WaitingCount), Is.EqualTo((BannerImages.MaxInFlight, n - BannerImages.MaxInFlight)));
        for (int i = 0; i < n; i++)
        {
            images.Completed(0xcd, Url(i), i != 1);   // a failed one frees its place too
            Assert.That(images.InFlightCount, Is.LessThanOrEqualTo(BannerImages.MaxInFlight));
        }
        Assert.That(requested, Is.EqualTo(Enumerable.Range(0, n).Select(Url)), "each once, in the order asked");
        Assert.That(ready, Is.EqualTo(Enumerable.Range(0, n).Where(i => i != 1).Select(Url)));
        Assert.That((images.InFlightCount, images.WaitingCount), Is.EqualTo((0, 0)));

        // logout: what still waits is dropped, a late answer starts nothing
        for (int i = 0; i < n; i++) images.Request(0xcf, Url(i));
        requested.Clear();
        images.Clear();
        images.Completed(0xcf, Url(0), true);
        Assert.That((requested.Count, images.InFlightCount, images.WaitingCount), Is.EqualTo((0, 0, 0)));

        // downloads that cannot start answer from inside the event
        var broken = new BannerImages();
        int asked = 0;
        broken.DownloadRequested += (k, u, _) => { asked++; broken.Completed(k, u, false); };
        for (int i = 0; i < n; i++) broken.Request(0xcd, Url(i));
        Assert.That((asked, broken.InFlightCount, broken.WaitingCount), Is.EqualTo((n, 0, 0)));
    }

    [Test]
    public void BannerDecodeGate_PreventsImageLeaksAcrossLogoutRace()
    {
        var decodeGate = new BannerDecodeGate();
        var engineGate = new object();
        int liveImages = 0;

        for (int iter = 0; iter < 50; iter++)
        {
            int gen = decodeGate.Current(engineGate);
            object stored = null;
            using var workerStarted = new System.Threading.ManualResetEventSlim(false);
            using var allowDecode = new System.Threading.ManualResetEventSlim(false);

            var work = System.Threading.Tasks.Task.Run(() =>
            {
                workerStarted.Set();
                allowDecode.Wait();
                decodeGate.TryDecode(gen, engineGate, static () => false, () =>
                {
                    System.Threading.Interlocked.Increment(ref liveImages);
                    return new object();
                }, img => stored = img);
            });

            workerStarted.Wait();
            // Logout races with the worker still in ReadCapped (leavingTree: false)
            decodeGate.Cancel(permanent: false, engineGate, () =>
            {
                if (stored != null)
                {
                    System.Threading.Interlocked.Decrement(ref liveImages);
                    stored = null;
                }
            });
            allowDecode.Set();
            work.Wait();
            Assert.That(stored, Is.Null, "stale worker must not publish an image after logout");
        }
        Assert.That(liveImages, Is.EqualTo(0), "no Image wrapper may leak across logout");

        // Fresh session after non-permanent logout can still decode
        int nextGen = decodeGate.Current(engineGate);
        object fresh = null;
        Assert.That(decodeGate.TryDecode(nextGen, engineGate, static () => false, () => new object(), img => fresh = img), Is.True);
        Assert.That(fresh, Is.Not.Null);

        // Permanent drop (_ExitTree) blocks even matching generation
        decodeGate.Cancel(permanent: true, engineGate, null);
        Assert.That(decodeGate.IsStale(nextGen, engineGate), Is.True);
        int afterDropGen = decodeGate.Current(engineGate);
        Assert.That(decodeGate.TryDecode(afterDropGen, engineGate, static () => false, () => new object(), _ => { }), Is.False);
    }

    [Test]
    public void BannerUrlGetter_LoadsActiveBannerDownloadsAndOpensLinkOnlyWhenLinkType()
    {
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            new AdBannerData(3, "pc", "pcbang", "link", "https://example.com/go", "https://cdn.example.com/pc.png", -1, 100, 300),
        }));
        var images = new BannerImages();
        using var getter = new BannerUrlGetter(AdBannerStore.PcBang, images);

        getter.LoadBanner(store, 0, 200);
        Assert.That(getter.Ready, Is.False);
        Assert.That(getter.TakeReady(), Is.False);

        images.Completed(BannerUrlGetter.UgcKind, "https://cdn.example.com/pc.png", true);
        Assert.That(getter.Ready, Is.True);
        Assert.That(getter.TakeReady(), Is.True);
        Assert.That(getter.TakeReady(), Is.False);
        Assert.That(getter.Path, Does.StartWith(BannerImages.Folder + "/"));

        string opened = null;
        Assert.That(getter.OpenLink(u => opened = u), Is.True);
        Assert.That(opened, Is.EqualTo("https://example.com/go"));

        // Malicious or non-public Link values are rejected by both BannerUrlGetter and BannerAdvertisingDialogController
        var evilStore = new AdBannerStore();
        evilStore.Apply(new BannerList(new[]
        {
            new AdBannerData(3, "pc_evil", "pcbang", "link", "file:///etc/passwd", "https://cdn.example.com/pc.png", -1, 100, 300),
        }));
        using var evilGetter = new BannerUrlGetter(AdBannerStore.PcBang, images);
        evilGetter.LoadBanner(evilStore, 0, 200);
        string evilOpened = null;
        Assert.That(evilGetter.OpenLink(u => evilOpened = u), Is.False);
        Assert.That(evilOpened, Is.Null);

        var evilDlg = new BannerAdvertisingDialogController { OpenLink = u => evilOpened = u };
        evilDlg.SetBanner("https://cdn.example.com/t.png", "javascript:alert(1)");
        evilDlg.OnCallback("OnClickImage", Array.Empty<object>());
        evilDlg.SetBanner("https://cdn.example.com/t.png", "http://127.0.0.1/admin");
        evilDlg.OnCallback("OnClickImage", Array.Empty<object>());
        Assert.That(evilOpened, Is.Null);
    }

    [Test]
    public void BannerAdvertisingDialog_RefCountedShowHideAndClickLink()
    {
        int shows = 0, hides = 0;
        string clicked = null;
        var ctrl = new BannerAdvertisingDialogController
        {
            ShowRequested = () => shows++,
            HideRequested = () => hides++,
            OpenLink = u => clicked = u,
        };

        ctrl.AddRefShow();
        ctrl.AddRefShow();
        Assert.That(ctrl.RefCount, Is.EqualTo(2));
        Assert.That(shows, Is.EqualTo(1));

        ctrl.ReleaseHide();
        Assert.That(ctrl.RefCount, Is.EqualTo(1));
        Assert.That(hides, Is.EqualTo(0));

        ctrl.SetBanner("https://cdn.example.com/t.png", "https://example.com/title");
        Assert.That(ctrl.OnCallback("OnClickImage", Array.Empty<object>()), Is.True);
        Assert.That(clicked, Is.EqualTo("https://example.com/title"));

        ctrl.ReleaseHide();
        Assert.That(ctrl.RefCount, Is.EqualTo(0));
        Assert.That(hides, Is.EqualTo(1));
    }

    [Test, GameData]
    public void BannerAdvertisingDialog_LoadsMovieAndAppliesImage()
    {
        var m = HudTests.Model();
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            new AdBannerData(AdBannerStore.Title, "t1", "title", "link", "https://example.com/t", "https://cdn.example.com/t.png", -1, 100, 300),
        }));
        var images = new BannerImages { Exists = _ => true };
        string clicked = null;
        var ctrl = new BannerAdvertisingDialogController
        {
            Store = store,
            Images = images,
            ServerTime = () => 200,
            OpenLink = u => clicked = u,
        };

        var host = HudTests.Load(ctrl, m);
        Assert.That(host.RT.Errors, Is.Empty);
        Assert.That(ctrl.ImagePath, Does.StartWith(BannerImages.Folder + "/"));
        Assert.That(ctrl.Link, Is.EqualTo("https://example.com/t"));
        Assert.That(ctrl.OnCallback("OnClickImage", Array.Empty<object>()), Is.True);
        Assert.That(clicked, Is.EqualTo("https://example.com/t"));
    }

    [Test, GameData]
    public void BannerAdvertisingDialog_SubscribesToAsyncReadyUnsubscribesOnCloseAndClosesBeforeHideRequested()
    {
        var m = HudTests.Model();
        const string url1 = "https://cdn.example.com/async1.png";
        const string url2 = "https://cdn.example.com/async2.png";
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            new AdBannerData(AdBannerStore.Title, "t1", "title", "link", "https://example.com/t", url1, -1, 100, 300),
        }));
        var images = new BannerImages { Exists = _ => false };
        bool unsubscribedBeforeHide = false;
        var ctrl = new BannerAdvertisingDialogController
        {
            Store = store,
            Images = images,
            ServerTime = () => 200,
        };

        ctrl.AddRefShow();
        var host = HudTests.Load(ctrl, m);
        Assert.That(host.RT.Errors, Is.Empty);
        Assert.That(ctrl.ImagePath, Is.Empty, "uncached banner starts empty until Ready fires");

        images.Completed(BannerAdvertisingDialogController.UgcKind, url1, true);
        Assert.That(host.RT.Errors, Is.Empty);
        Assert.That(ctrl.ImagePath, Is.EqualTo(BannerImages.BannerPath(url1)));

        // Re-SetBanner unsubscribes from prior pending URL, and ReleaseHide calls Close() before HideRequested
        ctrl.HideRequested = () =>
        {
            // If Close() ran first, Ready is already unsubscribed and display state cleared before HideRequested unloads host
            images.Completed(BannerAdvertisingDialogController.UgcKind, url2, true);
            unsubscribedBeforeHide = ctrl.ImagePath.Length == 0 && ctrl.PendingUrl.Length == 0;
        };
        ctrl.SetBanner(url2, "https://example.com/t2");
        ctrl.ReleaseHide();
        Assert.That(unsubscribedBeforeHide, Is.True, "Close() must run before HideRequested unloads host");
        Assert.That(ctrl.ImagePath, Is.Empty);
        Assert.That(ctrl.PendingUrl, Is.Empty);
        Assert.That(ctrl.Link, Is.Empty);
    }

    [Test]
    public void LruCache_ClearEvictsAllEntries()
    {
        var evicted = new List<string>();
        var cache = new LruCache<int, string>(4, onEvict: evicted.Add);
        cache.Set(1, "a");
        cache.Set(2, "b");
        cache.Clear();
        Assert.That(cache.Count, Is.EqualTo(0));
        Assert.That(evicted, Is.EquivalentTo(new[] { "a", "b" }));
    }
}

[NonParallelizable]
[DataFixture]
public sealed class BannerAdvertisingMessageBoxTests
{
    [Test, GameData]
    public void GameExitMessageBox_RefCountsBannerAdvertisingOnOpenReplaceAndClose()
    {
        var m = HudTests.Model();
        int shows = 0, hides = 0;
        var banner = new BannerAdvertisingDialogController
        {
            ShowRequested = () => shows++,
            HideRequested = () => hides++,
        };
        var boxCtrl = new MessageBoxController
        {
            ShowBannerAdvertising = banner.AddRefShow,
            HideBannerAdvertising = banner.ReleaseHide,
        };

        var prevLayer = MessageBoxQueue.Layer;
        try
        {
            var host = HudTests.Load(boxCtrl, m);
            Assert.That(host.RT.Errors, Is.Empty);
            MessageBoxQueue.Layer = boxCtrl;

            // Non-"gameexit" box never touches BannerAdvertising.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0, "Plain notice", null, "other"));
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 0, 0)));
            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 0, 0)));

            // Opening a "gameexit" box (uimessagebox.cpp:747) calls AddRefShow -> RefCount 1, ShowRequested once.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0x17, "Exit game?", null, MessageBoxController.GameExitTag));
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((1, 1, 0)));

            // Replacing it with another box closes current (ResetAfterClose :775 -> ReleaseHide -> RefCount 0, HideRequested once)
            // and pushes "gameexit" back to the queue.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0, "Interrupting notice", null, "interrupt"));
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 1, 1)));

            // Closing the interrupting box re-opens "gameexit" from the queue -> AddRefShow -> RefCount 1, ShowRequested twice.
            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((1, 2, 1)));

            // Composing with an external holder keeps banner open when "gameexit" closes.
            banner.AddRefShow();
            Assert.That(banner.RefCount, Is.EqualTo(2));
            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((1, 2, 1)));

            banner.ReleaseHide();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 2, 2)));
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = prevLayer;
        }
    }

    [Test, GameData]
    public void GameExitMessageBox_EarlyCloseResetsPendingUrlSoSecondOpenLoadsBanner()
    {
        var m = HudTests.Model();
        const string url = "https://cdn.example.com/early-close-title.png";
        const string link = "https://example.com/title-promo";
        var store = new AdBannerStore();
        store.Apply(new BannerList(new[]
        {
            new AdBannerData(AdBannerStore.Title, "t_early", "title", "link", link, url, -1, 100, 500),
        }));
        bool onDisk = false;
        var images = new BannerImages { Exists = _ => onDisk };
        UiHost bannerHost = null;
        int shows = 0, hides = 0;
        var banner = new BannerAdvertisingDialogController
        {
            Store = store,
            Images = images,
            ServerTime = () => 200,
        };
        banner.ShowRequested = () =>
        {
            shows++;
            bannerHost = HudTests.Load(banner, m);
            Assert.That(bannerHost.RT.Errors, Is.Empty);
        };
        banner.HideRequested = () =>
        {
            hides++;
            bannerHost = null;
        };

        var boxCtrl = new MessageBoxController
        {
            ShowBannerAdvertising = banner.AddRefShow,
            HideBannerAdvertising = banner.ReleaseHide,
        };

        var prevLayer = MessageBoxQueue.Layer;
        try
        {
            var host = HudTests.Load(boxCtrl, m);
            Assert.That(host.RT.Errors, Is.Empty);
            MessageBoxQueue.Layer = boxCtrl;

            // 1. Open "gameexit" while title banner is uncached -> PendingUrl set, ImagePath empty.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0x17, "Exit game?", null, MessageBoxController.GameExitTag));
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((1, 1, 0)));
            Assert.That(banner.PendingUrl, Is.EqualTo(url));
            Assert.That(banner.ImagePath, Is.Empty);

            // 2. Close "gameexit" BEFORE download finishes -> state cleared and unsubscribed.
            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 1, 1)));
            Assert.That(banner.PendingUrl, Is.Empty);
            Assert.That(banner.ImagePath, Is.Empty);
            Assert.That(banner.Link, Is.Empty);

            // Download completes while closed -> no subscriber leak, ImagePath remains empty.
            onDisk = true;
            images.Completed(BannerAdvertisingDialogController.UgcKind, url, true);
            Assert.That(banner.ImagePath, Is.Empty);

            // 3. Re-open "gameexit" -> LoadTitleBanner runs again, finds cached image, sets ImagePath/Link.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0x17, "Exit game?", null, MessageBoxController.GameExitTag));
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((1, 2, 1)));
            Assert.That(banner.ImagePath, Is.EqualTo(BannerImages.BannerPath(url)));
            Assert.That(banner.Link, Is.EqualTo(link));

            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides), Is.EqualTo((0, 2, 2)));
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = prevLayer;
        }
    }

    [Test, GameData]
    public void GameExitMessageBox_ExternalBannerCloseFreesMovieAndAllowsCleanReopen()
    {
        var m = HudTests.Model();
        int shows = 0, hides = 0;
        bool movieAlive = false;
        var banner = new BannerAdvertisingDialogController();
        banner.ShowRequested = () =>
        {
            if (movieAlive) return;
            shows++;
            movieAlive = true;
        };
        banner.HideRequested = () =>
        {
            hides++;
            movieAlive = false;
        };

        var boxCtrl = new MessageBoxController
        {
            ShowBannerAdvertising = banner.AddRefShow,
            HideBannerAdvertising = banner.ReleaseHide,
        };

        var prevLayer = MessageBoxQueue.Layer;
        try
        {
            var host = HudTests.Load(boxCtrl, m);
            Assert.That(host.RT.Errors, Is.Empty);
            MessageBoxQueue.Layer = boxCtrl;

            // Open "gameexit" -> movie created, RefCount 1.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0x17, "Exit game?", null, MessageBoxController.GameExitTag));
            Assert.That((banner.RefCount, shows, hides, movieAlive), Is.EqualTo((1, 1, 0, true)));

            // External banner.Close() must invoke HideRequested (freeing movie) and zero RefCount.
            banner.Close();
            Assert.That((banner.RefCount, shows, hides, movieAlive), Is.EqualTo((0, 1, 1, false)));

            // Closing "gameexit" afterwards must not drive RefCount negative or double-fire HideRequested.
            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides, movieAlive), Is.EqualTo((0, 1, 1, false)));

            // Opening "gameexit" again must fire ShowRequested and recreate the movie cleanly.
            MessageBoxQueue.Show(MessageBoxQueue.Create(0x17, "Exit game?", null, MessageBoxController.GameExitTag));
            Assert.That((banner.RefCount, shows, hides, movieAlive), Is.EqualTo((1, 2, 1, true)));

            MessageBoxQueue.Next();
            Assert.That((banner.RefCount, shows, hides, movieAlive), Is.EqualTo((0, 2, 2, false)));
        }
        finally
        {
            MessageBoxQueue.Clear(0);
            MessageBoxQueue.Layer = prevLayer;
        }
    }
}
