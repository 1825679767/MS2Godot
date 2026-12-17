using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2Godot.Movement;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/action_anims.tscn): ActionAnims.Load on both player bodies of the data, male and female, with
/// the companion .xml and table/pcactiondata.xml read through PackXml. KMS2_DEV's female/female.xml starts with a UTF-8
/// byte-order mark, which stopped a field load ("Data at the root level is invalid") for a female character. Each body must
/// give an idle, a run and a hit sequence (HIT, action 53: PC::vfunc_123(0x35), the plain hit). The remote layer loads one
/// ActionAnims per body on its first PC and shares it: with that PC's body freed, a second body on the shared library still
/// resolves a sequence not asked for before (a walk) without touching the freed AnimationPlayer. A second load of a body (a
/// respawn) reads none of its files again: it allocates under 1 MB. Prints "action anims: ok",
/// quits 0, or 1.
/// </summary>
public partial class ActionAnimsCheck : Node
{
    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var fails = new List<string>();
        foreach (var dir in new[] { "male", "female" })
        {
            var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
            builder.TextureArchives = builder.TextureArchives.Prepend(ModelBuilder.ModelArchive).ToArray();
            try
            {
                var md = builder.LoadModel($"{dir}/{(dir == "male" ? "m_body.nif" : "f_body.nif")}");
                var visual = builder.Build(md, dir == "male" ? "Male" : "Female");
                var anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
                var aa = ActionAnims.Load(packs, builder, md, anim, dir);
                foreach (var act in new[] { ActionAnims.Act.Idle, ActionAnims.Act.Run, ActionAnims.Act.Hit })
                    if (aa.Name(act) == null) fails.Add($"{dir}: no sequence for {act}");
                GD.Print($"action anims: {dir} idle '{aa.Name(ActionAnims.Act.Idle)}' run '{aa.Name(ActionAnims.Act.Run)}' hit '{aa.Name(ActionAnims.Act.Hit)}'");
                CheckActionSequenceBuildsNothing(aa, anim.GetAnimationLibrary(""), dir, fails);
                CheckKfsShared(packs, builder, md, aa, dir, fails);
                CheckDroppedBodyReadsNoKeys(packs, builder, md, dir, fails);
                // a respawn (each field load) loads the body again on the same player: the KFM, the companion xml and the
                // action table are read once per pack set, so the second load allocates no large array (KMS2 female.kfm 35 MB)
                int names0 = LiveStringNames();
                if (names0 < 0) fails.Add("the engine's wrapper tracker was not found (StringName count)");
                long before = System.GC.GetAllocatedBytesForCurrentThread();
                var again = ActionAnims.Load(packs, builder, md, anim, dir);
                long reload = System.GC.GetAllocatedBytesForCurrentThread() - before;
                // the library asks name each key by a StringName let go at once: none is left to the finalizer
                int loadNames = LiveStringNames() - names0;
                aa.Prefetch(new[] { aa.Name(ActionAnims.Act.Idle), aa.Name(ActionAnims.Act.Run) });   // both in the library: skipped
                int prefetchNames = LiveStringNames() - names0 - loadNames;
                GD.Print($"action anims: {dir} second load {reload / 1024} KB, {loadNames} StringNames left; prefetch of loaded sequences {prefetchNames} left");
                if (loadNames > 0) fails.Add($"{dir}: a second load left {loadNames} StringName wrappers to the finalizer");
                if (prefetchNames > 0) fails.Add($"{dir}: a prefetch left {prefetchNames} StringName wrappers to the finalizer");
                if (reload > 1 << 20) fails.Add($"{dir}: a second load allocated {reload / 1024} KB (the body's files read again)");
                if (again.Name(ActionAnims.Act.Idle) != aa.Name(ActionAnims.Act.Idle) || again.DefaultTransition != aa.DefaultTransition)
                    fails.Add($"{dir}: the second load differs from the first");
                // the remote layer's sharing: a second body on the first one's library, the first body gone
                var lib = anim.GetAnimationLibrary("");
                var second = builder.Build(md, dir == "male" ? "Male" : "Female");
                var anim2 = second.GetNode<AnimationPlayer>("Model/AnimationPlayer");
                anim2.RemoveAnimationLibrary("");
                anim2.AddAnimationLibrary("", lib);
                visual.Free();
                string walk = aa.Name(ActionAnims.Act.Walk);
                if (walk == null || !anim2.HasAnimation(walk)) fails.Add($"{dir}: walk '{walk}' not on the shared library after the first body was freed");
                second.Free();
            }
            catch (System.Exception ex) { fails.Add($"{dir}: {ex.GetType().Name}: {ex.Message}"); }
        }
        GD.Print($"action anims: {(fails.Count == 0 ? "ok" : "FAIL\n  " + string.Join("\n  ", fails))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    /// <summary>The StringName wrappers GodotSharp's DisposablesTracker holds alive (one not disposed stays until its finalizer).</summary>
    static int LiveStringNames()
    {
        var tracker = typeof(GodotObject).Assembly.GetType("Godot.DisposablesTracker");
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
        if (tracker?.GetProperty("OtherInstances", F)?.GetValue(null) is not System.Collections.IDictionary dict) return -1;
        int live = 0;
        var args = new object[1];
        foreach (System.Collections.DictionaryEntry e in dict)
        {
            var m = e.Key.GetType().GetMethod("TryGetTarget");
            args[0] = null;
            if (m != null && (bool)m.Invoke(e.Key, args) && args[0] is StringName) live++;
        }
        return live;
    }

    /// <summary>
    /// The own player, each remote body and the avatar views each hold an ActionAnims of a body. A sequence loaded on demand
    /// that one of them read (the bores the check above played) another plays without reading its kf again, from the pack
    /// set's share. The share keeps at most <see cref="ActionAnims.KfShareCapBytes"/>: after more than that is read, the share
    /// is under it, the first kf read left (read again) and the last one stays.
    /// </summary>
    /// <summary>
    /// A body whose field left (<see cref="ActionAnims.DropPrefetch"/>) before its bore's text keys were read
    /// (<see cref="ActionAnims.ActTextKeys"/>, the field load's emotion preload) reads no kf for them: no field wants them.
    /// </summary>
    static void CheckDroppedBodyReadsNoKeys(PackSet packs, ModelBuilder builder, ModelData md, string dir, List<string> fails)
    {
        var view = builder.Build(md, dir == "male" ? "Male" : "Female");
        try
        {
            var body = ActionAnims.Load(packs, builder, md, view.GetNode<AnimationPlayer>("Model/AnimationPlayer"), dir);
            if (body.Count(ActionAnims.Act.Bore) == 0) { fails.Add($"{dir}: the body has no bore list"); return; }
            body.DropPrefetch();
            int read = ActionAnims.KfRead;
            var keys = body.ActTextKeys(ActionAnims.Act.Bore).Result;
            GD.Print($"action anims: {dir} dropped body's bore keys: {keys.Count} keys, {ActionAnims.KfRead - read} kf read");
            if (keys.Count != 0 || ActionAnims.KfRead != read)
                fails.Add($"{dir}: a dropped body still read its bore's keys ({keys.Count} keys, {ActionAnims.KfRead - read} kf read)");
        }
        finally { view.Free(); }
    }

    static void CheckKfsShared(PackSet packs, ModelBuilder builder, ModelData md, ActionAnims aa, string dir, List<string> fails)
    {
        string bore = null;
        for (int i = 0; i < aa.Count(ActionAnims.Act.Bore) && bore == null; i++)
            if (aa.Played(aa.EntryName(ActionAnims.Act.Bore, i), "") is { } k) bore = k;
        if (bore == null) { fails.Add($"{dir}: no bore to share"); return; }
        var view = builder.Build(md, dir == "male" ? "Male" : "Female");
        try
        {
            var other = ActionAnims.Body(packs, builder, md, view.GetNode<AnimationPlayer>("Model/AnimationPlayer"), dir);
            int read = ActionAnims.KfRead, shared = ActionAnims.KfShared;
            if (other.Sequence(bore) != bore) fails.Add($"{dir}: the second body does not play {bore}");
            GD.Print($"action anims: {dir} second body's {bore}: {ActionAnims.KfRead - read} kf read, {ActionAnims.KfShared - shared} shared");
            if (ActionAnims.KfRead != read) fails.Add($"{dir}: the second body read {bore}'s kf again");
            if (other.Kf[bore] != aa.Kf[bore]) fails.Add($"{dir}: the second body's {bore} is not the shared kf");
        }
        finally { view.Free(); }
        // past the cap: each kf of the body through KfOf (no clip)
        string prefix = dir + "/";
        var names = new List<string>();
        foreach (var e in packs.List(ModelBuilder.ModelArchive))
            if (e.StartsWith(prefix, StringComparison.Ordinal) && e.EndsWith(".kf", StringComparison.Ordinal) && e.IndexOf('/', prefix.Length) < 0)
                names.Add(e[prefix.Length..^3]);
        names.Sort(StringComparer.Ordinal);
        string firstNew = null, last = null;
        int readBefore = ActionAnims.KfRead;
        foreach (var n in names)
        {
            int r = ActionAnims.KfRead;
            if (ActionAnims.Body(packs, builder, md, null, dir).KfOf(n) == null) continue;   // a view of its own: the share alone keeps the kf
            if (ActionAnims.KfRead != r) { firstNew ??= n; last = n; }
            if (ActionAnims.KfShareBytes(packs) > ActionAnims.KfShareCapBytes) { fails.Add($"{dir}: the kf share holds {ActionAnims.KfShareBytes(packs)} bytes"); break; }
        }
        GD.Print($"action anims: {dir} {ActionAnims.KfRead - readBefore} of {names.Count} kfs read, share {ActionAnims.KfShareBytes(packs) / 1024} KB");
        if (firstNew == null) { fails.Add($"{dir}: no kf read past the share"); return; }
        int before = ActionAnims.KfRead;
        ActionAnims.Body(packs, builder, md, null, dir).KfOf(last);
        if (ActionAnims.KfRead != before) fails.Add($"{dir}: the last kf read ({last}) left the share");
        ActionAnims.Body(packs, builder, md, null, dir).KfOf(firstNew);
        if (ActionAnims.KfRead == before) fails.Add($"{dir}: the first kf read ({firstNew}) stayed past the cap");
    }

    /// <summary>
    /// A remote PC asks which action its current sequence belongs to (IsActionSequence) for action lists that name sequences
    /// it never plays (each bore, the ladder's ways). The answer must build no clip: the library holds as many clips after the
    /// asks as before. Each answer is still what Played gives (a name of the action, as played, is one; a key not there is
    /// not), checked after the count, when Played may build.
    /// </summary>
    static void CheckActionSequenceBuildsNothing(ActionAnims aa, AnimationLibrary lib, string dir, List<string> fails)
    {
        var acts = new[] { ActionAnims.Act.Bore, ActionAnims.Act.CharacterSelectBore, ActionAnims.Act.LadderLUp };
        int clips = lib.GetAnimationList().Count;
        var asked = new List<(ActionAnims.Act Act, string Name, bool Answer)>();
        foreach (var act in acts)
            for (int i = 0; i < aa.Count(act); i++)
            {
                string n = aa.EntryName(act, i);
                if (string.IsNullOrEmpty(n)) continue;
                asked.Add((act, n, aa.IsActionSequence(act, n.ToLowerInvariant(), "")));
            }
        if (aa.IsActionSequence(ActionAnims.Act.Bore, "no_such_sequence", "")) fails.Add($"{dir}: a key not in the bore list read as a bore");
        int built = lib.GetAnimationList().Count - clips;
        GD.Print($"action anims: {dir} {asked.Count} action-sequence asks, {built} clips built");
        if (asked.Count == 0) fails.Add($"{dir}: no bore or ladder entries to ask about");
        if (built != 0) fails.Add($"{dir}: asking which action a sequence belongs to built {built} clips");
        foreach (var (act, n, answer) in asked)
            if (answer != (aa.Played(n, "") != null))
                fails.Add($"{dir}: {act} '{n}' read {(answer ? "as" : "not as")} the action, Played says otherwise");
    }
}
