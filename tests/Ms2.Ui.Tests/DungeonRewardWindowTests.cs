using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>What the dungeon result dialog object does with its packet and OnOpenDialog (uidungeonrewarddialog.cpp:386, dungeonrecordcli.cpp:306); no data needed.</summary>
[NonParallelizable]
public class DungeonRewardWindowTests
{
    sealed class Rig
    {
        public readonly List<string> Log = new();
        public readonly List<DungeonRewardDialogController> Opened = new();
        public bool Open, CanOpen = true;
        public readonly DungeonRewardWindow W;

        public Rig()
        {
            W = new DungeonRewardWindow
            {
                Open = c =>
                {
                    if (!CanOpen) { Log.Add("refused"); return false; }
                    Log.Add("open"); Opened.Add(c); Open = true; return true;
                },
                IsOpen = () => Open,
                CloseWindow = () => { Log.Add("close"); Open = false; },
            };
        }
    }

    static DungeonRewardPacket Pkt(byte mode, Action<ByteWriter> body = null)
    {
        var w = new ByteWriter();
        w.WriteByte(mode);
        body?.Invoke(w);
        return DungeonRewardPacket.Read(new ByteReader(w.Buffer.AsSpan(0, w.Length).ToArray()));
    }

    static void NoRewards(ByteWriter w) { w.WriteInt(0); w.WriteInt(0); }

    static DungeonRewardPacket Result(int seconds) => Pkt(0, w =>
    {
        w.WriteBool(true); w.WriteInt(1); w.WriteBool(false); w.WriteInt(seconds); w.WriteInt(0); w.WriteInt(0);
        w.WriteByte(0); w.WriteByte(0); w.WriteByte(0); w.WriteByte(0);
        NoRewards(w); NoRewards(w);
    });

    static DungeonRewardPacket Round() => Pkt(1, w => { w.WriteInt(1); w.WriteInt(2); NoRewards(w); });
    static DungeonRewardPacket Minigame() => Pkt(3, w => { w.WriteBool(true); NoRewards(w); });

    /// <summary>Only a dungeon's result waits (OnRewardPacket): a round's and a minigame's open under the photo too.</summary>
    [Test]
    public void ARoundAndAMinigameResultDoNotWaitForThePhoto()
    {
        var r = new Rig();
        r.W.HeldBack = () => true;
        r.W.OnPacket(Round());
        r.W.OnPacket(Minigame());
        Assert.That(r.Opened.Select(c => c.Type), Is.EqualTo(new[] { 2, 4 }));
        Assert.That(r.W.Stored, Is.Null);
    }

    /// <summary>The global client plays no win sound with the result (GMS2 @0x14077f200): the photo's banner played it.</summary>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void TheWinSoundOfTheResultIsTheKoreanClients(bool gms2, int plays)
    {
        int n = 0;
        var c = new DungeonRewardDialogController { IsGms2 = gms2, SystemSound = _ => n++ };
        c.OnPacket(Result(11));
        Assert.That(n, Is.EqualTo(plays));
    }

    /// <summary>The photo and the result window wired as the HUD does, on a field with a banner.</summary>
    sealed class Both
    {
        public readonly Rig R = new();
        public readonly DungeonClosingPhotoWindow P;
        public long Now = 1000;
        public int Field = 7;
        public bool PhotoOpen, PhotoOpens = true;

        public Both()
        {
            P = new DungeonClosingPhotoWindow
            {
                NowMs = () => Now, FieldId = () => Field, MassivePanel = (_, _, _) => true,
                Open = () => PhotoOpen = PhotoOpens, IsOpen = () => PhotoOpen,
                OpenReward = R.W.OnOpenRequested, Refused = R.W.OnPhotoRefused,
            };
            P.CloseWindowAtOnce = () => { PhotoOpen = false; P.AfterClose(); };
            R.W.HeldBack = () => P.HoldsReward;
        }

        public void Photo() => P.OnClosingPhotoPacket(1, Array.Empty<ClosingPhotoEntry>());
        public void Banner() { Now += DungeonClosingPhotoWindow.BannerMs + 1; P.Tick(); }
        public int[] Shown => R.Opened.Select(c => c.Seconds).ToArray();
    }

    [Test]
    public void TheResultOpensAtOnceWithoutAPhotoAndAfterThePhotosCloseWithOne()
    {
        var b = new Both();
        b.R.W.OnPacket(Result(11));
        Assert.That(b.Shown, Is.EqualTo(new[] { 11 }));
        b.Photo();
        b.R.W.OnPacket(Result(22));
        b.Banner();
        Assert.That(b.PhotoOpen, Is.True);
        Assert.That(b.Shown, Is.EqualTo(new[] { 11 }));
        b.PhotoOpen = false;
        b.P.AfterClose();
        Assert.That(b.Shown, Is.EqualTo(new[] { 11, 22 }));
    }

    /// <summary>A photo that does not open has no close: the result that waited for it opens then, and only a waiting one does.</summary>
    [Test]
    public void ARefusedPhotoLetsTheWaitingResultGo()
    {
        var b = new Both { PhotoOpens = false };
        b.Photo();
        b.R.W.OnPacket(Result(11));
        Assert.That(b.Shown, Is.Empty);
        b.Banner();
        Assert.That(b.Shown, Is.EqualTo(new[] { 11 }));
        b.R.Open = false;                       // the player closed the result
        b.Photo();
        b.Banner();
        Assert.That(b.Shown, Is.EqualTo(new[] { 11 }), "no result waits: nothing opens");
    }

    /// <summary>The photo still counts as open while its close tween runs, but it has asked for the window already.</summary>
    [Test]
    public void AResultDuringThePhotosCloseTweenOpensAtOnce()
    {
        var b = new Both();
        b.Photo();
        b.Banner();
        b.P.AfterClose();
        Assert.That(b.PhotoOpen, Is.True, "the tween runs");
        b.R.Open = false;
        b.R.W.OnPacket(Result(11));
        Assert.That(b.Shown.Last(), Is.EqualTo(11));
        Assert.That(b.R.W.Stored, Is.Null);
    }

    /// <summary>After a move the old field's photo holds nothing back, and the result of the old field does not open in the new one.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void AFieldChangeEndsTheWait(bool photoUp)
    {
        var b = new Both();
        b.Photo();
        b.R.W.OnPacket(Result(11));
        if (photoUp) b.Banner();
        b.Field = 0;                            // the move has begun
        b.P.OnSceneLeft();
        b.R.W.OnSceneLeft();
        b.Field = 8;
        Assert.That(b.Shown, Is.Empty);
        b.R.W.OnPacket(Result(22));
        Assert.That(b.Shown, Is.EqualTo(new[] { 22 }));
        b.Banner();
        Assert.That(b.PhotoOpen, Is.False);
        Assert.That(b.Shown, Is.EqualTo(new[] { 22 }));
    }

    [Test]
    public void ASecondResultWhileTheWindowIsOpenClosesItAndOpensTheNewState()
    {
        var r = new Rig();
        r.W.OnPacket(Result(11));
        r.W.OnPacket(Result(22));
        Assert.That(r.Log, Is.EqualTo(new[] { "close", "open", "close", "open" }));
        Assert.That(r.Opened.Select(c => c.Seconds), Is.EqualTo(new[] { 11, 22 }));
        Assert.That(r.W.Stored, Is.Null);
    }

    /// <summary>The global client keeps a result that comes under the closing photo until the photo closes (GMS2 @0x14077f200); the newest
    /// one counts, and one after the photo opens at once.</summary>
    [Test]
    public void AResultUnderTheClosingPhotoWaitsForItsClose()
    {
        var r = new Rig();
        bool photo = true;
        r.W.HeldBack = () => photo;
        r.W.OnPacket(Result(11));
        r.W.OnPacket(Result(22));
        Assert.That(r.Log, Is.EqualTo(new[] { "close", "close" }));
        Assert.That(r.W.Stored?.Seconds, Is.EqualTo(22));
        photo = false;
        r.W.OnOpenRequested();
        Assert.That(r.Opened.Select(c => c.Seconds), Is.EqualTo(new[] { 22 }));
        Assert.That(r.W.Stored, Is.Null);
        r.W.OnPacket(Result(33));
        Assert.That(r.Opened.Select(c => c.Seconds), Is.EqualTo(new[] { 22, 33 }));
    }

    [Test]
    public void AModeTwoPacketOnlyStoresAndTheOpenRequestShowsThatState()
    {
        var r = new Rig();
        r.W.OnPacket(Pkt(2, w => { w.WriteInt(1); w.WriteByte(1); w.WriteInt(8); w.WriteInt(0); }));
        Assert.That(r.Opened, Is.Empty);
        Assert.That(r.W.Stored, Is.Not.Null);
        var stored = r.W.Stored;
        r.W.OnOpenRequested();
        Assert.That(r.Opened, Is.EqualTo(new[] { stored }));
        Assert.That((stored.Type, stored.Main.GetMeso()), Is.EqualTo((3, 8)));
        Assert.That(r.W.Stored, Is.Null);
        r.W.OnOpenRequested();
        Assert.That(r.Opened.Count, Is.EqualTo(1), "an open window stays");
    }

    [Test]
    public void AnUnknownModeResetsTheStoredStateAndTheOpenRequestShowsAnEmptyOne()
    {
        var r = new Rig();
        r.W.OnPacket(Pkt(2, w => { w.WriteInt(1); w.WriteByte(1); w.WriteInt(8); w.WriteInt(0); }));
        r.W.OnPacket(Pkt(9));
        Assert.That(r.W.Stored, Is.Null);
        r.W.OnOpenRequested();
        Assert.That(r.Opened.Single().Type, Is.EqualTo(0));
    }

    /// <summary>The window's owner hangs <see cref="DungeonRewardWindow.OnSceneLeft"/> on <see cref="SceneChange.SceneLeft"/>, as the HUD does.</summary>
    static void WithSceneLeft(Rig r, Action act)
    {
        SceneChange.SceneLeft += r.W.OnSceneLeft;
        try { act(); } finally { SceneChange.SceneLeft -= r.W.OnSceneLeft; }
    }

    [Test]
    public void ASceneStateChangeClosesTheOpenWindowOnceAndKeepsAStoredState()
    {
        var r = new Rig();
        r.W.OnPacket(Result(11));
        r.Log.Clear();
        WithSceneLeft(r, () =>
        {
            SceneChange.StateChanged();             // the GameToGame move: SetScene -> UISceneGame::vfunc_49 -> CloseClosableDialogs
            SceneChange.StateChanged();
        });
        Assert.That(r.Log, Is.EqualTo(new[] { "close" }));
        Assert.That(r.Open, Is.False);
    }

    [Test]
    public void TheGameScenesLeaveClosesTheOpenWindow()
    {
        var r = new Rig();
        r.W.OnPacket(Result(11));
        r.Log.Clear();
        WithSceneLeft(r, SceneChange.GameSceneLeft);
        Assert.That(r.Log, Is.EqualTo(new[] { "close" }));
    }

    [Test]
    public void AFieldUnloadRaisesNoSceneLeave()
    {
        // the field unload drops the boxes only (SceneChange.FieldUnloaded); the HUD closes the window itself there
        // (HudScene.CloseClosableDialogs), and the scene leave's other listeners (the party and guild clears) stay quiet
        var r = new Rig();
        r.W.OnPacket(Result(11));
        r.Log.Clear();
        WithSceneLeft(r, SceneChange.FieldUnloaded);
        Assert.That(r.Log, Is.Empty);
        Assert.That(r.Open, Is.True);
    }

    [Test]
    public void ASceneLeaveWithoutAnOpenWindowDoesNothingAndAModeTwoStateStays()
    {
        var r = new Rig();
        r.W.OnPacket(Pkt(2, w => { w.WriteInt(1); w.WriteByte(1); w.WriteInt(8); w.WriteInt(0); }));
        var stored = r.W.Stored;
        r.Log.Clear();
        WithSceneLeft(r, SceneChange.GameSceneLeft);
        Assert.That(r.Log, Is.Empty);
        Assert.That(r.W.Stored, Is.SameAs(stored));
    }

    [TestCase((byte)0)]
    [TestCase((byte)1)]
    [TestCase((byte)3)]
    public void TheStateOfAnOpeningModeIsKeptWhenTheWindowDoesNotOpen(byte mode)
    {
        var r = new Rig { CanOpen = false };
        var p = mode switch
        {
            0 => Result(33),
            1 => Pkt(1, w => { w.WriteInt(2); w.WriteInt(3); NoRewards(w); }),
            _ => Pkt(3, w => { w.WriteBool(false); NoRewards(w); }),
        };
        r.W.OnPacket(p);
        Assert.That(r.Log, Is.EqualTo(new[] { "close", "refused" }));
        var kept = r.W.Stored;
        Assert.That(kept, Is.Not.Null, "the client's dialog object holds the state with no window");
        Assert.That(kept.Type, Is.EqualTo(mode switch { 0 => 1, 1 => 2, _ => 4 }));
        r.CanOpen = true;
        r.W.OnOpenRequested();
        Assert.That(r.Opened, Is.EqualTo(new[] { kept }));
        if (mode == 0) Assert.That(kept.Seconds, Is.EqualTo(33));
        Assert.That(r.W.Stored, Is.Null);
    }
}
