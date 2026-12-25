using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Replay;
using Ms2.Ui.Items;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Every OpenInstrument item of the data set against the effects of StatePlayInstrument (FUN_140ddfc00 @0x140ddfc00,
/// stateplayinstrumentdata.cpp:481-587): the START_MUSIC / STOP_MUSIC keys, the state effect key of each sub (cheap or EXPENSIVE, and
/// the MUTE_ variants) and the row's ready and play effects all resolve to an effect xml of the data, through the shared class.</summary>
[DataFixture]
public class PlayInstrumentEffectSweepTests
{
    static readonly int[] NoRowInChineseData = [34000111, 34000112];       // instruments 101 and 102: its table ends at 100
    static readonly int[] Subs = { PlayInstrumentState.SubIdle, PlayInstrumentState.SubNotes, PlayInstrumentState.SubScore, PlayInstrumentState.SubEnsemble, PlayInstrumentState.SubRemote };

    [Test, GameData]
    public void Every_instrument_item_resolves_its_start_stop_state_and_row_effects()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var tables = GameTables.Shared(packs, "en");
        var effects = new EffectTable(packs);
        var cache = new Dictionary<string, bool>();
        bool Resolves(string key) => !string.IsNullOrEmpty(key) && (cache.TryGetValue(key, out bool b) ? b : cache[key] = effects.Get(key).Count > 0);

        bool cn = LobbyFeatures.LocaleOf(packs) == "CN";
        int items = 0, rows = 0, missingRow = 0, readyEmpty = 0, playEmpty = 0;
        var unresolved = new List<string>();
        foreach (int id in ItemFunctionSweepTests.ItemIds(packs))
        {
            if (tables.Items.Get(id) is not { HasFunction: true } d || d.FunctionName != "OpenInstrument") continue;
            items++;
            if (tables.Instruments.FindInstrument(d.InstrumentId) is not { } row) { missingRow++; if (!(cn && NoRowInChineseData.Contains(id))) unresolved.Add($"item {id}: no instrument row {d.InstrumentId}"); continue; }
            rows++;
            if (row.ReadyEffect.Length == 0) readyEmpty++;
            if (row.PlayEffect.Length == 0) playEmpty++;
            if (row.ReadyEffect.Length > 0 || row.PlayEffect.Length > 0) TestContext.Out.WriteLine($"item {id} (instrument {d.InstrumentId}): ready '{row.ReadyEffect}', play '{row.PlayEffect}', expensive {row.IsExpensive}");
            foreach (string effect in new[] { row.ReadyEffect, row.PlayEffect })
                if (effect.Length > 0 && !Resolves(effect)) unresolved.Add($"item {id}: row effect '{effect}' has no parts");

            // the shared class on this row: each sub's state effect and row effect, muted or not
            foreach (bool muted in new[] { false, true })
            {
                var spawned = new List<string>();
                var fx = new PlayInstrumentEffects
                {
                    CommonResource = tables.CommonResource,
                    Insert = p => spawned.Add(p),
                    Spawn = p => { spawned.Add(p); return spawned.Count; },
                    Remove = _ => { },
                    Layer = () => spawned,
                    Muted = () => muted,
                };
                fx.Enter(new InstrumentEffectRow(row.IsExpensive, row.ReadyEffect, row.PlayEffect));
                foreach (int sub in Subs) fx.SubChanged(sub);
                fx.Exit();
                foreach (string p in spawned.Distinct())
                    if (!Resolves(p)) unresolved.Add($"item {id}: effect '{p}' has no parts");
                Assert.That(spawned, Does.Contain(tables.CommonResource(PlayInstrumentState.StartMusicKey)), $"item {id}: START_MUSIC");
                Assert.That(spawned.Last(), Is.EqualTo(tables.CommonResource(PlayInstrumentState.StopMusicKey)), $"item {id}: STOP_MUSIC last");
            }
        }
        TestContext.Out.WriteLine($"{DataSets.Var}: OpenInstrument items {items}, rows {rows}, no row {missingRow}, empty ready effect {readyEmpty}, empty play effect {playEmpty}, unresolved {unresolved.Count}");
        foreach (string u in unresolved.Take(20)) TestContext.Out.WriteLine(u);
        Assert.That(items, Is.GreaterThan(0));
        if (cn) Assert.That(missingRow, Is.EqualTo(NoRowInChineseData.Length), "items without an instrument row");
        Assert.That(tables.CommonResource(PlayInstrumentState.StartMusicKey), Is.Not.Empty, "CommonResource START_MUSIC");
        Assert.That(tables.CommonResource(PlayInstrumentState.StopMusicKey), Is.Not.Empty, "CommonResource STOP_MUSIC");
        Assert.That(unresolved, Is.Empty);
    }
}
