using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The birthday card (uibirthdaycarddialog, UIBirthdayCardDialog @0x140bb9770), run by its own ActionScript on the restored data
/// (MS2_DATA) and the GMS2 data (MS2_GMS2_DATA): the movie loads, the load asks the server for the player's birthday, the month is
/// given to the movie only for a player whose birthday month is the server's, and closing sends the end of the npc talk.
/// </summary>
[DataFixture]
public class BirthdayCardDialogTests
{
    // 2023-11-15 12:00 UTC and 2001-11-03 12:00 UTC (the same month), 2001-05-03 12:00 UTC (another one)
    const long Now = 1_700_049_600, SameMonth = 1_004_788_800, OtherMonth = 988_891_200;

    static readonly PerDataSet<(PackSet, MovieSource)> dataBySet = new();

    /// <summary>The running data set's packs and movies, read once per set (the set argument names the case only).</summary>
    static (PackSet, MovieSource) Data(string set)
    {
        if (dataBySet.Value.Item1 == null)
        {
            var p = TestData.Packs(DataSets.Dir());
            dataBySet.Value = (p, TestData.Movies(p));
        }
        return dataBySet.Value;
    }

    /// <summary>The case of the data set whose fixture is being built (Restore: the restored KMS data, Gms2: the GMS2 data).</summary>
    static IEnumerable<TestCaseData> Sets()
    {
        yield return DataSets.Name != "gms2" ? new TestCaseData("restore").SetName("Restore") : new TestCaseData("gms2").SetName("Gms2");
    }

    sealed class Rig
    {
        public UiHost Host;
        public BirthdayCardDialogController C;
        public readonly List<byte[]> Sent = new();
        public readonly List<string> Sounds = new();
        public int TalkEnds;
        public bool Talking = true;
        public object Child(string n) => Host.Child(n);
    }

    static byte[] Bytes(IOutPacket p) { var w = new Maple2.PacketLib.Tools.ByteWriter(); p.Write(w); return w.ToArray(); }

    static Rig Open(string set, long? birthday)
    {
        var (packs, src) = Data(set);
        var r = new Rig();
        var model = new UiModel(GameTables.Shared(packs, "en")) { HasLocalPlayer = true };
        r.C = new BirthdayCardDialogController
        {
            Send = p => r.Sent.Add(Bytes(p)),
            LocalBirthday = () => birthday,
            ServerTime = () => Now,
            PlaySound = (g, n) => r.Sounds.Add(g + "/" + n),
            PlayerTalking = () => r.Talking,
            SendNpcTalkEnd = () => r.TalkEnds++,
        };
        var (rt, p) = src.Open(r.C.Movie, x => x.Budget = 40_000_000);
        p.StageW = 1280; p.StageH = 720;
        r.Host = new UiHost(p, r.C, model);
        Assert.That(r.Host.Load(), Is.True, "load: " + string.Join("; ", rt.Errors));
        for (int i = 0; i < 30; i++) p.Tick();
        return r;
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void TheMovieLoadsAndAsksTheServerForTheBirthday(string set)
    {
        var r = Open(set, null);
        Assert.That(r.C.Movie, Is.EqualTo("uibirthdaycarddialog"));
        Assert.That(r.C.TypeName, Is.EqualTo("BirthdayCardDialog"));
        Assert.That(r.Sent, Has.Count.EqualTo(1));
        Assert.That(r.Sent[0], Is.EqualTo(new byte[] { 0 }), "SendBirthdayCard: mode 0");
        Assert.That(r.Sounds, Is.Empty, "no birthday known: no greeting");
        Assert.That(r.C.ShownMonth, Is.EqualTo(0));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ABirthdayInTheServersMonthGivesTheMonthToTheMovieAndPlaysTheGreeting(string set)
    {
        var r = Open(set, SameMonth);
        Assert.That(r.C.ShownMonth, Is.EqualTo(11));
        Assert.That(r.Sounds, Is.EqualTo(new[] { "ms2sound/sound/system/02100303" }));
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ABirthdayInAnotherMonthOrNoneShowsNothing(string set)
    {
        Assert.That(Open(set, OtherMonth).C.ShownMonth, Is.EqualTo(0));
        Assert.That(Open(set, 0).C.ShownMonth, Is.EqualTo(0), "birthday 0 is not set");
        Assert.That(Open(set, OtherMonth).Sounds, Is.Empty);
    }

    [TestCaseSource(nameof(Sets))]
    [GameData]
    public void ClosingEndsTheNpcTalkOnlyWhileATalkIsOpen(string set)
    {
        var r = Open(set, SameMonth);
        Assert.That(r.C.DialogCallback("OnCloseDialog"), Is.True, "the movie's OnCloseDialog is UIDialog's close");
        Assert.That(r.TalkEnds, Is.EqualTo(1));
        var again = Open(set, SameMonth);
        again.Talking = false;
        again.C.Close();
        Assert.That(again.TalkEnds, Is.EqualTo(0), "no talk open: nothing is sent");
    }
}
