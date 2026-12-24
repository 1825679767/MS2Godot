using System.Collections.Generic;
using System.Reflection;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui.Skills;
using Ms2Godot.Net;
using Ms2Godot.World;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/tail_links.tscn, game data) that tail links spawn their NIF visuals via <see cref="PcTails"/>
/// and <see cref="EffectAttach"/> (CTailEffectObject::FUN_140acee90 @0x140acee90, taileffectobject.cpp:165-225;
/// CNifEffect::AttachToModelNode @0x14154bdd0, nifeffectparam.cpp:1079-1113):
/// - every row in Table/tailEffect.xml with an effectPath spawns at least one EffectInstance on its bare TailLink node and
///   increments RegionSkills.Spawned;
/// - a remote PC and viewer far from world origin (-900, -900, 3001 in client space; >3000 from origin)
///   with EffectSkipTable active spawns its tail EffectInstance without being culled at (0, 0, 0).
/// - every link and end effect is asked for at kind 0 (<see cref="PcTails.Kind"/>), so a tail past effectOption's PC view
///   distance from the viewer is still drawn, and the own tail link's effects read the own PC as their owner.
/// - a window avatar's (owner rooted) links go under the avatar's root, follow it, move with a re-dress and go with the close.
/// Quits 0 when all hold, else 1.
/// </summary>
public partial class TailLinksCheck : Node3D
{
    const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    readonly List<string> fails = new();
    void Check(bool ok, string what) { if (!ok) fails.Add(what); }

    public override void _Ready()
    {
        try { Run(); }
        catch (System.Exception ex) { Check(false, $"exception: {ex}"); Done(); }
    }

    static int CountEffectInstances(Node n)
    {
        if (n == null || !IsInstanceValid(n)) return 0;
        int count = n is EffectInstance ? 1 : 0;
        for (int i = 0; i < n.GetChildCount(); i++) count += CountEffectInstances(n.GetChild(i));
        return count;
    }

    void Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var spec = ModelBuilder.SharedSpec(Settings.NifXml);
        var builder = new ModelBuilder(spec, packs);
        var skills = new RegionSkills(packs, builder);
        AddChild(skills);

        var table = TailEffectTable.Load(packs);
        Check(table.Count > 0, "Table/tailEffect.xml loaded 0 rows");

        // 1. Whole-list check: every tailEffect.xml row with an effectPath spawns EffectInstances > 0 per link
        int checkedRows = 0;
        foreach (var row in table.All)
        {
            if (string.IsNullOrEmpty(row.EffectPath)) continue;
            checkedRows++;
            int spawnedBefore = skills.Spawned;
            var tails = new PcTails(skills, table);
            tails.Set.Add((uint)(10000 + row.Id), row.Id, 1);
            tails.Set.Update(new TailOwner(1, new System.Numerics.Vector3(100, 200, 0), 0f, 1f));
            var linkNode = tails.LinkNode(1);
            int fxCount = CountEffectInstances(linkNode);
            Check(linkNode != null && fxCount > 0, $"row {row.Id} ({row.EffectPath}): linkNode EffectInstances={fxCount}");
            Check(skills.Spawned > spawnedBefore, $"row {row.Id} ({row.EffectPath}): skills.Spawned did not increase ({spawnedBefore} -> {skills.Spawned})");
            tails.Set.Clear();
        }
        Check(checkedRows >= 2, $"checked too few tailEffect rows ({checkedRows})");
        GD.Print($"tail links: swept {checkedRows} rows from Table/tailEffect.xml");

        // 2. Remote PC far from world origin: viewer and remote PC both at client (-900, -900, 3001) (Godot (-900, 3001, 900)),
        // distance ~3260 from (0, 0, 0) > viewDistance 1500..3000 in effectOption.xml. Link must be placed before SpawnOn.
        var farClient = new System.Numerics.Vector3(-900f, -900f, 3001f);
        skills.ViewerOf = () => farClient;
        int outBefore = skills.PartsOutOfView;
        int remoteRow = table.Find(1001) != null ? 1001 : 101;
        var remoteTails = new PcTails(skills, table);
        remoteTails.Set.Add(10300262, remoteRow, 2);
        remoteTails.Set.Update(new TailOwner(42, farClient, 0f, 1f));
        for (int linkId = 1; linkId <= 2; linkId++)
        {
            var ln = remoteTails.LinkNode(linkId);
            int fxCount = CountEffectInstances(ln);
            Check(ln != null && fxCount > 0, $"remote far link {linkId} (row {remoteRow}): EffectInstances={fxCount}, PartsOutOfView={skills.PartsOutOfView - outBefore}");
        }
        Check(skills.PartsOutOfView == outBefore, $"remote far tail culled: PartsOutOfView +{skills.PartsOutOfView - outBefore}");
        remoteTails.Set.Clear();

        // 3. Kind 0: another PC's tail 4000 from the viewer (past effectOption's PC nif distance at every quality, 1500..3000)
        // is drawn, as the own PC's is: the link request writes kind 0 over the constructor's 9 (taileffectobject.cpp:179,
        // unit_140a52ef0_noticemessageaccessors.cpp:21-25), and
        // EffectSkipMgr::IsOutOfView never culls kind 0 (effectskipmgr.cpp:133-151)
        var pcAt = new System.Numerics.Vector3(-900f, -900f, 0f);
        skills.ViewerOf = () => pcAt + new System.Numerics.Vector3(4000f, 0f, 0f);
        outBefore = skills.PartsOutOfView;
        var farTails = new PcTails(skills, table);
        farTails.Set.Add(10300262, remoteRow, 1);
        farTails.Set.Update(new TailOwner(43, pcAt, 0f, 1f));
        int farFx = CountEffectInstances(farTails.LinkNode(1));
        Check(farFx > 0 && skills.PartsOutOfView == outBefore,
            $"tail 4000 from the viewer: EffectInstances={farFx}, PartsOutOfView +{skills.PartsOutOfView - outBefore}");
        farTails.Set.Clear();
        skills.ViewerOf = null;

        // 4. Every link and end effect is asked for at kind 0
        var rec = new KindLog(skills);
        var logged = new PcTails(rec, table);
        logged.Set.Add(10300262, remoteRow, 2);
        logged.Set.Update(new TailOwner(44, new System.Numerics.Vector3(100, 200, 0), 0f, 1f));
        logged.Set.Clear();
        var kinds = rec.Kinds;
        rec.Free();
        Check(kinds.Count >= 2 && kinds.TrueForAll(k => k == 0), $"tail request kinds: {string.Join(", ", kinds)}");

        if (OS.GetEnvironment("MS2_TAIL_CACHE_MEASURE") == "1")
            foreach (int kind in new[] { PcTails.Kind, SoundMusicEffectState.CasterMyPc, SoundMusicEffectState.CasterOtherPc, PcTails.Kind })
                MeasureCache(packs, builder, table, kind);

        CheckOwnerRootedLinks(skills, table, remoteRow);
        CheckOwnTailLifecycle(packs, builder);

        Done();
    }

    /// <summary>
    /// 5. The window avatar's tail (the skin preview, AvatarView.SkinPreview.cs): an AvatarPC owner's links go under its
    /// entity root, not the effect root (taileffectobject.cpp:166-169, FUN_141b6efc0), and follow it; a re-dress moves them
    /// under the new root with their local transforms; the close (~CTailEffectObject, Destroy) frees them.
    /// </summary>
    void CheckOwnerRootedLinks(RegionSkills skills, TailEffectTable table, int rowId)
    {
        var root1 = new Node3D { Name = "AvatarRoot1" };
        AddChild(root1);
        var tails = new PcTails(skills, TailEffectTable.Empty, root1);
        var chain = new TailEffectChain(tails, table.Find(rowId), ownerRooted: true);
        chain.SetCount(2);
        var owner = new TailOwner(1, new System.Numerics.Vector3(100, 200, 0), 0f, 1f);
        chain.SetData(table.Find(rowId), owner);
        var a = tails.LinkNode(1);
        var b = tails.LinkNode(2);
        Check(tails.LinkNodes == 2 && a?.GetParent() == root1 && b?.GetParent() == root1,
            $"owner rooted: links={tails.LinkNodes}, parents {a?.GetParent()?.Name} / {b?.GetParent()?.Name}, want AvatarRoot1");
        Check(CountEffectInstances(a) > 0, $"owner rooted: link 1 EffectInstances={CountEffectInstances(a)}");
        var before = tails.Current(1, default, 0f, 1f).At;
        root1.Position += new Vector3(10f, 0f, 0f);
        var after = tails.Current(1, default, 0f, 1f).At;
        Check(System.MathF.Abs(after.X - before.X - 10f) < 0.01f, $"owner rooted: the link follows its root: x {before.X} -> {after.X}, want +10");

        var root2 = new Node3D { Name = "AvatarRoot2" };
        AddChild(root2);
        var local = a?.Position ?? default;
        tails.MoveOwnerRoot(root2);
        root1.Free();
        Check(IsInstanceValid(a) && IsInstanceValid(b) && a.GetParent() == root2 && b.GetParent() == root2 && a.Position.IsEqualApprox(local),
            $"re-dress: links valid {IsInstanceValid(a)}/{IsInstanceValid(b)}, parent {(IsInstanceValid(a) ? a.GetParent()?.Name : "freed")}, local kept {(IsInstanceValid(a) && a.Position.IsEqualApprox(local))}");

        chain.Destroy();
        Check(tails.LinkNodes == 0 && (!IsInstanceValid(a) || a.IsQueuedForDeletion()) && (!IsInstanceValid(b) || b.IsQueuedForDeletion()),
            $"close: links={tails.LinkNodes}, link nodes freed {!IsInstanceValid(a) || a.IsQueuedForDeletion()}/{!IsInstanceValid(b) || b.IsQueuedForDeletion()}");
        root2.QueueFree();
    }

    void CheckOwnTailLifecycle(PackSet packs, ModelBuilder builder)
    {
        var add = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).Additional;
        var ls = new LiveSession();
        AddChild(ls);
        ((System.Threading.CancellationTokenSource)typeof(LiveSession).GetField("exitCts", Private).GetValue(ls)).Cancel();
        var list = new AdditionalBuffList(add.GetLevel) { Body = ls.OwnBuffBody };
        ls.OwnBuffList = list;
        var remoteField = typeof(LiveSession).GetField("remote", Private);
        var playerField = typeof(LiveSession).GetField("player", Private);
        var tickBuffs = typeof(LiveSession).GetMethod("OwnBuffUpdate", Private);
        var dropOwnPc = typeof(LiveSession).GetMethod("DropOwnPc", Private);

        static BuffPacket AddBuff(int key, int count) =>
            new(BuffPacket.Add, 1, key, 1, 0, new BuffState(0, uint.MaxValue, 10300262, 1, count, 1), 0);

        // 3a. Early buff before remote/player bind: AddTail sets ownTailsAgain, attached at bind on next TickOwnBuffs
        list.Apply(AddBuff(1, 1));
        Check(ls.OwnTails == null, "early buff: OwnTails should be null before remote/player bind");

        var field1 = new FieldStub(packs);
        AddChild(field1);
        var layer1 = new RemoteLayer(field1, builder, 1);
        var visual = new Node3D { Name = "Visual" };
        var player = new Player { Name = "Player", Visual = visual };
        player.AddChild(visual);
        AddChild(player);
        player.SetProcess(false);
        player.SetPhysicsProcess(false);
        remoteField.SetValue(ls, layer1);
        playerField.SetValue(ls, player);

        tickBuffs.Invoke(ls, null);
        Check(ls.OwnTails != null && ls.OwnTails.Set.Of(10300262)?.Count == 1 && ls.OwnTails.LinkNodes == 1,
            $"early buff at bind: OwnTails={ls.OwnTails != null}, count={ls.OwnTails?.Set.Of(10300262)?.Count}, links={ls.OwnTails?.LinkNodes}");
        // the own tail link's effects are for the own PC (the request's actor, taileffectobject.cpp:180): the target is the own PC,
        // and its gender / job code are the owner's at any kind (GetOwnerGender / GetOwnerJobCode read the bound actor,
        // noticemessageaccessors.cpp:28-46, :193-194): the kind 0 link, a kind 3 request on the own PC; a non-PC node gets 2 / 2
        var ownLink = ls.OwnTails?.LinkNode(1);
        var instance = typeof(LiveSession).GetProperty("Instance")!;
        var wasInstance = instance.GetValue(null);
        var wasUser = ls.Me.User;
        ls.Me.User = new UserBlock { Name = "own", CharacterId = 101, Gender = 1, JobCode = 110 };
        instance.SetValue(null, ls);
        var linkOwner = ownLink != null ? EffectOwners.Of(PcTails.Kind, ownLink) : default;
        var otherOnMe = EffectOwners.Of(SoundMusicEffectState.CasterOtherPc, visual);
        var bare = new Node3D();
        var bareOwner = EffectOwners.Of(PcTails.Kind, bare);
        bare.Free();
        instance.SetValue(null, wasInstance);
        ls.Me.User = wasUser;
        Check(ownLink != null && linkOwner.TargetIsMyPc && !bareOwner.TargetIsMyPc, $"own tail link owner: link={ownLink != null}, target mine={linkOwner.TargetIsMyPc}, a bare node mine={bareOwner.TargetIsMyPc}");
        Check(linkOwner.Gender == 1 && linkOwner.JobCode == 110, $"own tail link (kind {PcTails.Kind}) owner gender/job: {linkOwner.Gender}/{linkOwner.JobCode}, want 1/110");
        Check(otherOnMe.Gender == 1 && otherOnMe.JobCode == 110 && otherOnMe.TargetIsMyPc, $"kind 3 request on the own PC owner gender/job: {otherOnMe.Gender}/{otherOnMe.JobCode}, target mine={otherOnMe.TargetIsMyPc}, want 1/110");
        Check(bareOwner.Gender == Ms2.Formats.World.EffectOwner.NonPcGender && bareOwner.JobCode == Ms2.Formats.World.EffectOwner.NonPcJobCode, $"bare node (kind {PcTails.Kind}) owner gender/job: {bareOwner.Gender}/{bareOwner.JobCode}, want 2/2");

        // 3b. ClearAll() removes own tails so re-adding the same buff id takes the new overlap count
        list.ClearAll();
        Check(ls.OwnTails == null, "ClearAll: OwnTails was not cleared");
        list.Apply(AddBuff(2, 3));
        tickBuffs.Invoke(ls, null);
        Check(ls.OwnTails != null && ls.OwnTails.Set.Of(10300262)?.Count == 3 && ls.OwnTails.LinkNodes == 3,
            $"after ClearAll re-add: count={ls.OwnTails?.Set.Of(10300262)?.Count}, links={ls.OwnTails?.LinkNodes}");

        // 3c. DropOwnPc() clears own tails (~PC / SetMyPC(0))
        dropOwnPc.Invoke(ls, new object[] { false });
        Check(ls.OwnTails == null, "DropOwnPc: OwnTails was not cleared");

        // 3d. Overlapping field exit: old field1 TreeExiting must not clear or duplicate new field2's ownTails
        var field2 = new FieldStub(packs);
        AddChild(field2);
        var layer2 = new RemoteLayer(field2, builder, 1);
        remoteField.SetValue(ls, layer2);
        playerField.SetValue(ls, player);
        list.ClearAll();
        list.Apply(AddBuff(3, 1));
        tickBuffs.Invoke(ls, null);
        var tails2 = ls.OwnTails;
        Check(tails2 != null && tails2.LinkNodes == 1, $"field2 setup: tails2={tails2 != null}, links={tails2?.LinkNodes}");
        ls.OnFieldTreeExiting(layer1);
        Check(ReferenceEquals(ls.OwnTails, tails2) && tails2.LinkNodes == 1,
            $"old field exit clobbered new field tails: same={ReferenceEquals(ls.OwnTails, tails2)}, links={ls.OwnTails?.LinkNodes}");
        tickBuffs.Invoke(ls, null);
        Check(ReferenceEquals(ls.OwnTails, tails2) && tails2.LinkNodes == 1,
            $"old field exit caused duplicate links on next tick: links={ls.OwnTails?.LinkNodes}");

        // Clean up
        ls.OnFieldTreeExiting(layer2);
        Check(ls.OwnTails == null, "current field exit: OwnTails was not cleared");
        playerField.SetValue(ls, null);
        remoteField.SetValue(ls, null);
    }

    /// <summary>
    /// MS2_TAIL_CACHE_MEASURE=1 (kinds 0 as a warm-up, then 1, 3, 0): every tail link, tail end and glide effect played at <paramref name="kind"/> on an empty model
    /// cache, twice. Prints the models loaded (misses) and the ms of each pass (the first pass's are the load stalls), the
    /// misses of the second (0 = every scene a hit) and the cache class of each loaded model.
    /// </summary>
    void MeasureCache(PackSet packs, ModelBuilder builder, TailEffectTable table, int kind)
    {
        var files = new SortedSet<string>(System.StringComparer.Ordinal);
        foreach (var row in table.All) { if (row.EffectPath != "") files.Add(row.EffectPath); if (row.EndEffectPath != "") files.Add(row.EndEffectPath); }
        foreach (var g in GlideDataTable.Shared(packs).Rows) { if (g.EffectIdle != "") files.Add(g.EffectIdle); if (g.EffectRun != "") files.Add(g.EffectRun); }
        NifCache.Clear();
        var layer = new RegionSkills(packs, builder);
        AddChild(layer);
        var actor = new Node3D { Name = "Glider" };
        layer.AddChild(actor);
        var line = new System.Text.StringBuilder();
        for (int pass = 1; pass <= 2; pass++)
        {
            int before = NifCache.Count.Models, played = 0, outBefore = layer.PartsOutOfView;
            double worst = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            foreach (var f in files)
            {
                long t0 = sw.ElapsedTicks;
                int h = layer.SpawnOn(f, actor, kind);
                worst = System.Math.Max(worst, (sw.ElapsedTicks - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                if (h != 0) { played++; layer.FadeOut(h, 0f); }
            }
            line.Append($" pass {pass}: files {files.Count}, played {played}, models loaded {NifCache.Count.Models - before}, parts out of view {layer.PartsOutOfView - outBefore}, {sw.Elapsed.TotalMilliseconds:F0} ms (worst {worst:F1} ms);");
        }
        var models = (Dictionary<(PackSet, string), NifCache.Entry>)typeof(NifCache).GetField("models", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
        var classes = new SortedDictionary<NifCache.CacheClass, int>();
        foreach (var e in models.Values) classes[e.Class] = classes.GetValueOrDefault(e.Class) + 1;
        // SwooshShape drops the kind 3/5 swoosh step only at <= 60 fps (EffectStrip.cs:120-127); inside _Ready the fps reads 0
        GD.Print($"tail links: cache at kind {kind}, fps {Engine.GetFramesPerSecond():F0}:{line} classes {string.Join(", ", System.Linq.Enumerable.Select(classes, c => $"{c.Key} {c.Value}"))}");
        layer.QueueFree();
    }

    /// <summary>The field's effect service, logging the kind of each request.</summary>
    sealed partial class KindLog : Node, ITailEffects
    {
        public KindLog() { }
        readonly RegionSkills fx;
        public readonly List<int> Kinds = new();
        public KindLog(RegionSkills fx) { this.fx = fx; }
        public Node3D LinkRoot => ((ITailEffects)fx).LinkRoot;
        public int SpawnOn(string effect, Node3D actor, int casterKind) { Kinds.Add(casterKind); return fx.SpawnOn(effect, actor, casterKind); }
        public void SetVisible(int handle, bool visible) => fx.SetVisible(handle, visible);
        public void FadeOut(int handle, float seconds) => fx.FadeOut(handle, seconds);
        public void Insert(string effect, Xform at, bool always, int randomIndex, int casterKind) { Kinds.Add(casterKind); fx.Insert(effect, at, always, randomIndex, casterKind); }
    }

    void Done()
    {
        foreach (var f in fails) GD.PrintErr("tail links: " + f);
        GD.Print(fails.Count == 0 ? "tail links: PASS" : $"tail links: FAIL ({fails.Count})");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
