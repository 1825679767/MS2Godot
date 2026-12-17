using System;
using Maple2.PacketLib.Tools;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Session packet boxes: CNetworkService::OnVersionResult (box 0x214 tagged "forcelogin", networkservice.cpp:854),
/// CSceneStateMulti::OnWaitingTicketUpdate (box 0xac0 / button 0xac1 / extra "waitingticketdialog", scenestatemulti.cpp:733),
/// and CNetworkService::OnRelocateWorld mode 2 error (box 0x227, networkservice.cpp:971).
/// </summary>
[DataFixture]
[NonParallelizable]
public class SessionBoxesTests
{
    Func<string, string> savedKeys;
    MessageBoxController savedLayer;

    [SetUp]
    public void SetUp()
    {
        savedKeys = MessageBoxData.CommonByKey;
        savedLayer = MessageBoxQueue.Layer;
        string waitKey = Ms2.Formats.Text.CommonStringIds.Key(SessionBoxes.WaitingTicketMessageId);
        string cancelKey = Ms2.Formats.Text.CommonStringIds.Key(SessionBoxes.WaitingTicketCancelButtonId);
        MessageBoxData.CommonByKey = k => k == waitKey ? "Queue: {0}" : k == cancelKey ? "Cancel Queue" : "<" + k + ">";
        MessageBoxQueue.Clear(0);
    }

    [TearDown]
    public void TearDown()
    {
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Layer = savedLayer;
        MessageBoxData.CommonByKey = savedKeys;
        KeyInput.ReleaseAll();
    }

    static (UiHost Host, MessageBoxController Layer) MountBoxLayer()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var c = new MessageBoxController();
        var (rt, p) = TestData.Movies(packs).Open(c.Movie, r => r.Budget = 20_000_000);
        p.StageW = 1280; p.StageH = 720;
        var h = new UiHost(p, c, new UiModel(tables));
        Assert.That(h.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 10; i++) p.Tick();
        MessageBoxQueue.Clear(0);
        MessageBoxQueue.Layer = c;
        return (h, c);
    }

    [Test, GameData]
    public void VersionResultHidesLoadingAndShowsForceLoginBox()
    {
        MountBoxLayer();
        bool hidLoading = false;
        var box = SessionBoxes.ShowVersionResult(() => hidLoading = true);
        Assert.That(hidLoading, Is.True);
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(box));
        Assert.That(box.Type, Is.EqualTo(0));
        Assert.That(box.Extra, Is.EqualTo(MessageBoxController.ForceLoginTag));
        Assert.That(box.Msg, Is.EqualTo("<" + Ms2.Formats.Text.CommonStringIds.Key(0x214) + ">"));
    }

    [Test, GameData]
    public void WaitingTicketOpensThenUpdatesInPlaceAndCancels()
    {
        var (_, layer) = MountBoxLayer();
        int cancelled = -1;
        string updatedText = null;

        var first = SessionBoxes.ShowWaitingTicketUpdate(42, (btn, _) => { cancelled = btn; return true; }, t => { updatedText = t; layer.UpdateMessage(t); });
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(first));
        Assert.That(first.Type, Is.EqualTo(0));
        Assert.That(first.Extra, Is.EqualTo(SessionBoxes.WaitingTicketTag));
        Assert.That(first.Msg, Does.Contain("42"));
        Assert.That(first.Btn0, Is.EqualTo("Cancel Queue"));

        // Second update must reuse the existing waitingticketdialog box instead of stacking another
        var second = SessionBoxes.ShowWaitingTicketUpdate(17, (btn, _) => { cancelled = btn; return true; }, t => { updatedText = t; layer.UpdateMessage(t); });
        Assert.That(second, Is.SameAs(first));
        Assert.That(MessageBoxQueue.Count, Is.EqualTo(0));
        Assert.That(updatedText, Does.Contain("17"));

        // Cancel button (0) invokes the cancel callback
        Assert.That(first.HasCallback, Is.True);
        first.Callback(0, first);
        Assert.That(cancelled, Is.EqualTo(0));

        // CloseWaitingTicket dismisses the active waitingticketdialog box and ignores other boxes
        Assert.That(SessionBoxes.CloseWaitingTicket(), Is.True);
        Assert.That(MessageBoxQueue.Current(), Is.Null);
        Assert.That(SessionBoxes.CloseWaitingTicket(), Is.False);
    }

    [Test, GameData]
    public void RelocateWorldErrorShowsFormattedCode()
    {
        MountBoxLayer();
        MessageBoxData.CommonByKey = k => k == Ms2.Formats.Text.CommonStringIds.Key(0x227) ? "Relocate err {0}" : "<" + k + ">";
        var box = SessionBoxes.ShowRelocateWorldError(99);
        Assert.That(MessageBoxQueue.Current(), Is.SameAs(box));
        Assert.That(box.Type, Is.EqualTo(0));
        Assert.That(box.Msg, Is.EqualTo("Relocate err 99"));
    }

    [Test]
    public void WaitingTicketCancelAndRelocateContinueWriteClientWireShape()
    {
        var w1 = new ByteWriter();
        new WaitingTicketCancelRequest().Write(w1);
        Assert.That(w1.ToArray(), Is.EqualTo(new byte[] { 1 }));

        var w2 = new ByteWriter();
        new RelocateWorldContinueRequest(new byte[] { 0xAA, 0xBB, 0xCC }).Write(w2);
        Assert.That(w2.ToArray(), Is.EqualTo(new byte[] { 5, 3, 0, 0, 0, 0xAA, 0xBB, 0xCC }));
    }
}
