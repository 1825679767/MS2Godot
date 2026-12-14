using Ms2.Formats.World;
using Ms2.Net.Packets;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The field's interact objects (WorldService m_678, worldservice_1.cpp:6871-6912) on the data: every map's
/// MS2InteractObject entities, by row kind and model, against what registers and the assets each state draws.</summary>
[DataFixture]
public class InteractObjectsDataTests
{
    static Ms2.Formats.Pack.PackSet Packs()
    {
        var d = DataSets.Dir();
        return new Ms2.Formats.Pack.PackSet(d);
    }

    static bool IsInteract(FieldEntity e) =>
        string.Equals(e.ModelName, "MS2InteractObject", StringComparison.OrdinalIgnoreCase) || e.HasMixin("MS2InteractObject");

    /// <summary>The guild poster rows (kind 7, CInteractGuildPosterObject): every one carries its house poster id from the
    /// row's guild element (interactobjectdata.cpp:382-383), distinct per row, and no other kind carries one.</summary>
    [Test]
    [GameData]
    public void EveryGuildPosterRowHasItsHousePosterId()
    {
        using var packs = Packs();
        var table = InteractObjectTable.Shared(packs);
        var posters = table.Rows.Where(r => r.Type == GuildPosterObjects.PosterKind).ToList();
        TestContext.WriteLine($"{posters.Count} poster rows: " + string.Join(", ", posters.Select(r => $"{r.Id}->{r.HousePosterId}")));
        Assert.That(posters, Is.Not.Empty);
        Assert.That(posters.Where(r => r.HousePosterId <= 0).Select(r => r.Id), Is.Empty);
        Assert.That(posters.Select(r => r.HousePosterId).Distinct().Count(), Is.EqualTo(posters.Count));
        Assert.That(table.Rows.Where(r => r.Type != GuildPosterObjects.PosterKind && r.HousePosterId != 0).Select(r => r.Id), Is.Empty);
    }

    /// <summary>GitHub issue #76, the whole list: every interact row's reactAni (the cast animation StateInteraction 0x8a plays
    /// with the row's reactTime bar) is a sequence both pc bodies have, so the hold has a clip to hold. Its kf cycle (0 loop, 1
    /// back and forth, 2 clamp) is counted: a clamped clip is the case the old once-only play ended early on; the cast holds
    /// every cycle until the bar ends or is cancelled.</summary>
    [Test]
    [GameData]
    public void EveryTimedInteractRowsReactAnimationsExistOnBothBodies()
    {
        using var packs = Packs();
        var table = InteractObjectTable.Shared(packs);
        var nx = CoupleEmotionTableTests.NifXmlPath();
        var spec = nx == null ? null : new Ms2.Formats.Nif.NifSpec(nx);
        var cycles = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        var checkedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int rows = 0, timed = 0, anims = 0;
        foreach (var row in table.Rows.OrderBy(r => r.Id))
        {
            rows++;
            if (row.ReactTimeMs == 0 && row.ReactAnis.Length == 0) continue;
            timed++;
            foreach (var name in row.ReactAnis)
            {
                if (string.IsNullOrEmpty(name) || !checkedNames.Add(name)) continue;
                anims++;
                foreach (var body in new[] { "male", "female" })
                {
                    if (!Ms2.Formats.Model.BodySequences.Exists(packs, body, name)) { missing.Add($"{body}/{name} (row {row.Id})"); continue; }
                    if (spec == null || body != "male") continue;
                    var kf = Ms2.Formats.Model.KfAnimation.Load(Ms2.Formats.Nif.NifFile.Load(spec,
                        packs.Read(Ms2.Formats.Model.BodySequences.Archive, Ms2.Formats.Model.BodySequences.Entry(body, name))));
                    string key = $"cycle {kf.Cycle}";
                    Assert.That(kf.Cycle, Is.InRange(0, 2), name);
                    cycles[key] = cycles.GetValueOrDefault(key) + 1;
                }
            }
        }
        TestContext.WriteLine($"{rows} interact rows, {timed} with a react time or reactAni, {anims} distinct reactAnis; male kf cycles: "
            + $"{(spec == null ? "no nif.xml" : string.Join(", ", cycles.Select(x => $"{x.Key}: {x.Value}")))}; "
            + $"missing on a body: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
        Assert.That(anims, Is.GreaterThan(0));
        // row 10000159's Axe_Attack_01_A is no body sequence (the client's lookup finds nothing and plays nothing): listed, not failed
        Assert.That(missing.Where(m => !m.Contains("/Axe_Attack_01_A ")), Is.Empty);
    }

    /// <summary>Every map: each interact entity with a row registers under its lowercase id, with the row's kind; a mesh-kind
    /// object (mesh, gathering, bill board, watch tower) takes its assets by its model (CInteractMeshObject::vfunc_1): an
    /// MS2InteractMesh NifAsset / reactableAssetName, an MS2InteractActor InitialSequence / reactableSequenceName. The other
    /// kinds have none.</summary>
    [Test]
    [GameData]
    public void EveryMapsInteractObjectsRegisterWithTheirModelsAssets()
    {
        var packs = Packs();
        var flats = new FlatLibrary(packs);
        var table = InteractObjectTable.Shared(packs);
        int maps = 0, failed = 0, entities = 0, noRow = 0, registered = 0, meshSwap = 0, actorSwap = 0, hiddenRows = 0;
        var byKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var kfmArchives = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var assets = Ms2.Formats.Pack.AssetIndex.For(packs);
        foreach (var entry in packs.List(XBlock.Archive).Where(n => n.StartsWith("xblock/") && n.EndsWith(".xblock")).OrderBy(n => n, StringComparer.Ordinal))
        {
            string name = entry["xblock/".Length..^".xblock".Length];
            FieldMap map;
            try { map = FieldMap.Load(packs, flats, name); } catch (Exception) { failed++; continue; }
            maps++;
            var live = new LiveInteractObjects(new LiveInteractObjectsTests.Host(), table);
            live.Attach(map.Entities);
            var seen = new HashSet<string>();
            foreach (var e in map.Entities)
            {
                if (!IsInteract(e)) continue;
                entities++;
                var row = table.Get((int)e.Number("interactID"));
                if (row == null) { noRow++; continue; }
                var (type, a, b) = LiveInteractObjects.MeshAssets(e);
                bool meshKind = LiveInteractObjects.IsMeshKind(row.Type);
                string key = e.Raw.Id.ToLowerInvariant();
                var o = live.ByName(key);
                if (meshKind && type == 0) { Assert.That(o, Is.Null, $"{name} {e.Raw.Id}: a mesh kind of another model"); continue; }
                if (!seen.Add(key)) continue;
                Assert.That(o, Is.Not.Null, $"{name} {e.Raw.Id}");
                Assert.That(o.Entity, Is.SameAs(e), $"{name} {e.Raw.Id}");
                Assert.That((o.Kind, o.RowId), Is.EqualTo(((byte)row.Type, row.Id)), $"{name} {e.Raw.Id}");
                if (meshKind)
                {
                    Assert.That((o.AssetType, o.AssetA, o.AssetB), Is.EqualTo((type, a, b)), $"{name} {e.Raw.Id}");
                    if (type == 1 && b.Length > 0 && b != a) meshSwap++;
                    if (type == 2 && b.Length > 0 && b != a) actorSwap++;
                    if (type == 2)
                    {
                        var (arc, _) = assets.Resolve(e.Get("KfmAsset"));
                        kfmArchives[arc ?? "(none)"] = kfmArchives.GetValueOrDefault(arc ?? "(none)") + 1;
                    }
                }
                else Assert.That((o.AssetType, o.AssetA, o.AssetB), Is.EqualTo(((byte)0, "", "")), $"{name} {e.Raw.Id}");
                if (row.NormalCollision != row.ReactableCollision) hiddenRows++;
                registered++;
                string k = $"kind {row.Type} {(type == 1 ? "mesh" : type == 2 ? "actor" : "other")}";
                byKind[k] = byKind.GetValueOrDefault(k) + 1;
            }
        }
        TestContext.Out.WriteLine($"{maps} maps ({failed} unreadable); {entities} interact entities, {noRow} without a row, {registered} registered; " +
                                  $"{meshSwap} meshes and {actorSwap} actors with another state-1 asset; {hiddenRows} whose collision differs by state");
        foreach (var (k, n) in byKind) TestContext.Out.WriteLine($"{k}: {n}");
        foreach (var (k, n) in kfmArchives) TestContext.Out.WriteLine($"actor kfm {k}: {n}");
        Assert.That(registered, Is.GreaterThan(0));
        Assert.That(byKind.Keys.Any(k => k.EndsWith("actor")), Is.True);
    }

    /// <summary>The first job's tutorial field (map 52000100): its trash objects' row carries a reactable state effect that waits on
    /// the quest its masks name. In state 1 none shows while the quest is not taken; once it is, the quest change's refresh
    /// (WorldService::FUN_141bc5e20(0), worldservice_1.cpp:9833-9839) shows the row's effect on each, and completing the
    /// quest clears it.</summary>
    [Test]
    [GameData]
    public void TheTutorialTrashShowsItsQuestEffectOnceTheQuestIsTaken()
    {
        var packs = Packs();
        var flats = new FlatLibrary(packs);
        var table = InteractObjectTable.Shared(packs);
        var map = FieldMap.Load(packs, flats, "52000100_qd");
        var host = new LiveInteractObjectsTests.Host();
        var live = new LiveInteractObjects(host, table);
        live.Attach(map.Entities);
        var trash = live.All.Where(o => o.RowId == 10001156).ToList();
        Assert.That(trash, Has.Count.GreaterThan(0), "the tutorial field's trash objects");
        var row = trash[0].Row;
        Assert.That(row.EffectReactable, Is.Not.Empty, "the row's reactable effect");
        Assert.That(row.MaskReactable.IsSatisfied && row.MaskUse.IsSatisfied, Is.True, "both masks wait on a quest");
        int quest = row.MaskReactable.Ranges[0].StartQuest;
        foreach (var o in trash)
        {
            live.Apply(new InteractObjectMessage { Mode = InteractObjectMessage.ModeState, Name = o.Name, State = 1, Kind = o.Kind });
            Assert.That(o.ShownState, Is.EqualTo((byte)3), $"{o.Name}: the quest is not taken");
        }
        host.Quests[quest] = QuestMaskTable.QuestStatus.Active;
        live.RefreshStateEffects(0);
        Assert.That(host.StateEffects.Where(x => trash.Any(o => o.Name == x.name)).ToList(),
            Is.EquivalentTo(trash.Select(o => (o.Name, row.EffectReactable))), "each trash object shows the row's effect");
        host.StateEffects.Clear();
        host.Quests[quest] = QuestMaskTable.QuestStatus.Completed;
        live.RefreshStateEffects(0);
        Assert.That(host.StateEffects.Where(x => trash.Any(o => o.Name == x.name)).ToList(),
            Is.EquivalentTo(trash.Select(o => (o.Name, ""))), "completing the quest clears them");
    }
}
