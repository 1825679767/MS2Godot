using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2Godot.Net;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Movement;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Items;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/equip_ugc_look.tscn, KMS and GMS2 game data) of the designed look on a worn template item
/// (GitHub issue #212: CEquipItem::RequestUgcDownload @0x1411dd9a0 and ApplyUgcImage @0x1411ddae0, equipitem.cpp:632-660;
/// CUgcManager::ApplyImageToPlayerItem @0x141886980, ugcmanager_4.cpp:2098-2205; CItemUgcMeshContainer, itemugcmesh.cpp):
/// - Whole list: every equip item with a &lt;ucc mesh&gt; (HasCubeTextureMesh) of the data, on a body of a gender it allows,
///   finds its UGC meshes (GetPartNames: the list split at ",", "SH" adds "SH_Ankle") and draws the look as decal map 0 on
///   every surface of them, through a per-node copy (the shared mesh material is not touched); per slot the counts print.
/// - The same item without a look, with look id 0 or with no url draws no decal and asks for no download.
/// - A look not loaded yet asks for its download (key, item uid) and keeps the template until it is in; then every wearer of
///   the key gets it and a wearer of the same item with no look does not.
/// - Reapply with the item unchanged puts the look on or takes it off (the item's look came or went); a rebuilt slot takes
///   the new item's look; a body dressed again (Apply: field change, relog, revive, a new FieldAddUser) starts clean, and a
///   late load for a key nobody wears any more, or for a freed body, does nothing.
/// - Another player on the baked pose route (RemoteBakes): a look that lands while the body is baked is still drawn after
///   the body leaves the bake (Unbake puts back the materials saved at the swap) and after the next swap onto it.
/// - The game path: the look file in the item download folder is read through ProfileImageService.Looks and lands on the
///   worn item after Looks.Ready.
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class EquipUgcLookCheck : Node3D
{
    readonly List<string> fails = new();

    void Expect(bool ok, string what) { if (!ok && fails.Count < 200) fails.Add(what); }

    public override async void _Ready()
    {
        try { await Run(); }
        catch (Exception e) { fails.Add(e.ToString()); }
        GD.Print($"equip ugc look: {(fails.Count == 0 ? "ok" : $"FAIL ({fails.Count})\n  " + string.Join("\n  ", fails.Take(60)))}");
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }

    static Texture2D DecalOf(Material m) =>
        m is ShaderMaterial sm && sm.GetShaderParameter(ShaderParam.HasDecal).AsBool()
            ? sm.GetShaderParameter(ShaderParam.DecalTex).AsGodotObject() as Texture2D : null;

    /// <summary>Every character-shader surface of the meshes draws <paramref name="want"/> as its decal (null: none of them
    /// draws a look texture of the check), and no shared mesh material carries one.</summary>
    static string CheckMeshes(IReadOnlyList<MeshInstance3D> meshes, Texture2D want, ISet<Texture2D> looks)
    {
        foreach (var n in meshes)
        {
            if (!GodotObject.IsInstanceValid(n) || n.Mesh == null) return $"mesh {n?.Name} freed";
            for (int s = 0; s < n.Mesh.GetSurfaceCount(); s++)
            {
                var own = n.Mesh.SurfaceGetMaterial(s) as ShaderMaterial;
                if (own != null && looks.Contains(DecalOf(own))) return $"{n.Name} surface {s}: the shared mesh material took the look";
                var sm = (n.GetSurfaceOverrideMaterial(s) as ShaderMaterial) ?? own;
                if (sm == null || !ModelBuilder.IsCharacterShader(sm.Shader)) continue;
                var d = DecalOf(sm);
                if (want == null ? looks.Contains(d) : d != want) return $"{n.Name} surface {s}: decal {d?.ResourcePath ?? d?.ToString() ?? "none"}, want {(want == null ? "no look" : "the look")}";
                if (want != null)
                {
                    if (sm.GetShaderParameter(ShaderParam.DecalTransform).AsVector4() != new Vector4(0f, 0f, 0f, 1f)) return $"{n.Name} surface {s}: decal transform";
                    if (sm.GetShaderParameter(ShaderParam.DecalTint).AsBool()) return $"{n.Name} surface {s}: decal tint";
                }
                else if (own != null && sm != own && sm.GetShaderParameter(ShaderParam.HasDecal).AsBool() != own.GetShaderParameter(ShaderParam.HasDecal).AsBool())
                    return $"{n.Name} surface {s}: the file's own decal stage was not put back";
            }
        }
        return null;
    }

    static List<int> DesignableEquipIds(PackSet packs, ItemDataTable items)
    {
        var ids = new HashSet<int>();
        foreach (var e in packs.List("Xml"))
        {
            if (e.StartsWith("itemdata/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                foreach (var it in PackXml.Parse(packs.Read("Xml", e)).Root.Elements("item"))
                    if (int.TryParse((string)it.Attribute("id"), out int id)) ids.Add(id);
            }
            else if (e.StartsWith("item/", StringComparison.Ordinal) && e.EndsWith(".xml", StringComparison.Ordinal))
            {
                if (int.TryParse(e[(e.LastIndexOf('/') + 1)..^4], out int id)) ids.Add(id);
            }
        }
        return ids.Where(id => items.Get(id) is { IsEquip: true, HasCubeTextureMesh: true }).Order().ToList();
    }

    static EquipItem Worn(int id, long uid, EquipSlot slot, string key, long lookId = 0) => new()
    {
        Id = id, Uid = uid, Slot = slot,
        HasUgc = key != null, Ugc = key == null ? null : new UgcLook { Uid = lookId == 0 ? uid + 500000 : lookId, Url = key, ItemName = "design" },
    };

    async Task Frames(int n) { for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

    async Task Run()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var mb = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var items = GameTables.Shared(packs, GameOptions.StringLanguage).Items;
        var bodies = new[] { mb.LoadModel("male/m_body.nif"), mb.LoadModel("female/f_body.nif") };
        string[] bodyNames = { "Male", "Female" };

        Expect(EquipApplier.UgcPartNames("SH").SequenceEqual(new[] { "SH", "SH_Ankle" }), "GetPartNames(SH) is not SH, SH_Ankle");
        Expect(EquipApplier.UgcPartNames("CL,PA").SequenceEqual(new[] { "CL", "PA" }), "GetPartNames(CL,PA) is not CL, PA");
        Expect(EquipApplier.UgcPartNames("SH,PA").SequenceEqual(new[] { "SH", "PA" }), "GetPartNames adds SH_Ankle to a list that is not just SH");

        Texture2D Tex(Color c)
        {
            var img = Image.CreateEmpty(4, 4, false, Image.Format.Rgba8);
            img.Fill(c);
            return ImageTexture.CreateFromImage(img);
        }
        var texA = Tex(new Color(0.9f, 0.2f, 0.1f));
        var texB = Tex(new Color(0.1f, 0.3f, 0.9f));
        var lookTex = new HashSet<Texture2D> { texA, texB };
        var cache = new Dictionary<string, Texture2D>();
        var downloads = new List<(string Key, long Uid)>();
        var applier = new EquipApplier(packs, mb)
        {
            UgcTexture = k => cache.TryGetValue(k, out var t) ? t : null,
            UgcDownload = (k, uid) => downloads.Add((k, uid)),
        };

        Node3D Body(int gender) { var v = mb.Build(bodies[gender], bodyNames[gender]); AddChild(v); return v; }

        // 1. the whole list
        var ids = DesignableEquipIds(packs, items);
        // the slot the item is worn in: its model's first slot (the equip record's slot byte in the session)
        EquipSlot SlotOf(int id) =>
            Enum.TryParse<EquipSlot>((string)applier.WornModel(id)?.Element("slots")?.Element("slot")?.Attribute("name"), true, out var s) ? s : EquipSlot.Unknown;
        Expect(ids.Count >= 20, $"expected >= 20 designable equip items, found {ids.Count}");
        GD.Print($"equip ugc look: data {Settings.DataDir}: {ids.Count} designable equip items, rows from " +
            (packs.Exists("Xml", "itemdata/114.xml") ? "itemdata/<prefix>.xml" : "item/<id>.xml"));
        var perSlot = new SortedDictionary<string, (int Items, int Drawn, int NoModel, SortedSet<string> Ucc)>(StringComparer.Ordinal);
        var firstOf = new Dictionary<EquipSlot, (int Id, int Gender)>();
        var noModel = new List<int>();
        long uid = 1000;
        foreach (int id in ids)
        {
            var d = items.Get(id);
            var slot = SlotOf(id);
            string slotName = slot.ToString();
            if (!perSlot.TryGetValue(slotName, out var row)) row = (0, 0, 0, new SortedSet<string>(StringComparer.Ordinal));
            row.Items++;
            row.Ucc.Add(d.UccMesh);
            if (slot == EquipSlot.Unknown) { Expect(false, $"item {id}: no model slot"); perSlot[slotName] = row; continue; }
            int gender = d.IsGenderAllowed(0) ? 0 : 1;
            string key = $"item/ms2/01/{id}/{uid}.m2u";
            cache[key] = texA;
            var it = Worn(id, ++uid, slot, key);
            var v = Body(gender);
            try
            {
                applier.Apply(v, bodies[gender], gender, new[] { it });
                if (applier.PartMeshCount(v, slot) == 0) { row.NoModel++; noModel.Add(id); continue; }
                var meshes = applier.UgcMeshesOf(v, slot);
                if (meshes.Count == 0) { Expect(false, $"item {id} ({slotName}, ucc '{d.UccMesh}'): no mesh of the worn model has the ucc name"); continue; }
                if (CheckMeshes(meshes, texA, lookTex) is { } bad) { Expect(false, $"item {id} ({slotName}): {bad}"); continue; }
                // the item's look went (OnItemUpdate with no look): Reapply with the item unchanged puts the template back
                applier.Reapply(v, new[] { Worn(id, it.Uid, slot, null) });
                if (CheckMeshes(applier.UgcMeshesOf(v, slot), null, lookTex) is { } off) { Expect(false, $"item {id} ({slotName}) look taken off: {off}"); continue; }
                applier.Reapply(v, new[] { it });
                if (CheckMeshes(applier.UgcMeshesOf(v, slot), texA, lookTex) is { } on) { Expect(false, $"item {id} ({slotName}) look put on again: {on}"); continue; }
                row.Drawn++;
                if (!firstOf.ContainsKey(slot)) firstOf[slot] = (id, gender);
            }
            finally { perSlot[slotName] = row; v.Free(); }
        }
        foreach (var (s, r) in perSlot)
            GD.Print($"equip ugc look: slot {s}: {r.Items} items, look drawn {r.Drawn}, no model {r.NoModel}; ucc {string.Join(" ", r.Ucc)}");
        if (noModel.Count > 0) GD.Print($"equip ugc look: no worn model: {string.Join(" ", noModel.Take(30))}{(noModel.Count > 30 ? " ..." : "")}");
        Expect(perSlot.Values.Sum(r => r.Drawn) > 0, "no designable equip item drew its look");
        Expect(downloads.Count == 0, $"a cached look asked for {downloads.Count} downloads");
        // a top is the issue's case: the data must have one that draws
        Expect(firstOf.ContainsKey(EquipSlot.CL), "no designable top (CL) drew its look");
        if (!firstOf.TryGetValue(EquipSlot.CL, out var top)) top = firstOf.Values.FirstOrDefault();
        if (top.Id == 0) return;
        int topId = top.Id, g = top.Gender;
        var topSlot = SlotOf(topId);

        // 2. no look, look id 0, no url: the template's own texture, no download
        foreach (var (what, it) in new[]
                 {
                     ("no look", Worn(topId, 7001, topSlot, null)),
                     ("look id 0", new EquipItem { Id = topId, Uid = 7002, Slot = topSlot, HasUgc = true, Ugc = new UgcLook { Uid = 0, Url = "item/ms2/01/x/7002.m2u" } }),
                     ("no url", new EquipItem { Id = topId, Uid = 7003, Slot = topSlot, HasUgc = true, Ugc = new UgcLook { Uid = 77, Url = "" } }),
                 })
        {
            if (it.Ugc is { Url.Length: > 0 } u) cache[u.Url] = texA;
            var v = Body(g);
            applier.Apply(v, bodies[g], g, new[] { it });
            Expect(applier.UgcMeshesOf(v, topSlot).Count > 0, $"{what}: the item's ucc meshes are not found");
            Expect(CheckMeshes(applier.UgcMeshesOf(v, topSlot), null, lookTex) == null, $"{what}: a look is drawn");
            v.Free();
        }
        Expect(downloads.Count == 0, $"no look / look id 0 / no url asked for {downloads.Count} downloads");

        // 2b. items that are not designable keep no per-dress lists and read their row once, not once per dress
        PlainItems(packs, mb, items, applier, topId, topSlot, g);

        // 3. a look not loaded yet: the download is asked for, the template stays; when it is in, every wearer of the key gets
        //    it and a wearer of the same item with no look (or another look) does not
        string late = $"item/ms2/01/{topId}/8001.m2u", other = $"item/ms2/01/{topId}/8002.m2u";
        cache[other] = texB;
        var w1 = Body(g); var w2 = Body(g); var w3 = Body(g); var w4 = Body(g);
        applier.Apply(w1, bodies[g], g, new[] { Worn(topId, 8101, topSlot, late) });
        applier.Apply(w2, bodies[g], g, new[] { Worn(topId, 8102, topSlot, late) });
        applier.Apply(w3, bodies[g], g, new[] { Worn(topId, 8103, topSlot, null) });
        applier.Apply(w4, bodies[g], g, new[] { Worn(topId, 8104, topSlot, other) });
        Expect(downloads.Contains((late, 8101)) && downloads.Contains((late, 8102)), $"a look not loaded asked for no download ({string.Join(", ", downloads)})");
        Expect(CheckMeshes(applier.UgcMeshesOf(w1, topSlot), null, lookTex) == null, "a look not loaded yet is drawn");
        cache[late] = texA;
        applier.UgcLookReady(late);
        Expect(CheckMeshes(applier.UgcMeshesOf(w1, topSlot), texA, lookTex) == null, "the loaded look did not land on its wearer");
        Expect(CheckMeshes(applier.UgcMeshesOf(w2, topSlot), texA, lookTex) == null, "the loaded look did not land on its second wearer");
        Expect(CheckMeshes(applier.UgcMeshesOf(w3, topSlot), null, lookTex) == null, "the loaded look landed on a wearer of the item with no look");
        Expect(CheckMeshes(applier.UgcMeshesOf(w4, topSlot), texB, lookTex) == null, "the loaded look replaced another wearer's look");
        applier.UgcLookReady(late);   // a second ready for a key no longer waited on does nothing
        Expect(CheckMeshes(applier.UgcMeshesOf(w3, topSlot), null, lookTex) == null, "a repeated ready drew on a wearer with no look");

        // 3b. a look that lands while a fade runs (the sight band's fade-in, a hide buff): an opaque mesh draws the fade's blended
        //     copy over its surfaces (NodeFade.SwapOverride); the look must show on it at once, and go when the look goes
        string fadeKey = $"item/ms2/01/{topId}/8051.m2u";
        var w6 = Body(g);
        applier.Apply(w6, bodies[g], g, new[] { Worn(topId, 8151, topSlot, fadeKey) });
        NodeFade.Set(w6, 0.5f, true);
        var fadeMeshes = applier.UgcMeshesOf(w6, topSlot).Where(n => NodeFade.SwapOverride(n) != null).ToList();
        Expect(fadeMeshes.Count > 0, "fade: none of the top's ucc meshes draws a fade copy (no opaque mesh to check)");
        cache[fadeKey] = texA;
        applier.UgcLookReady(fadeKey);
        foreach (var n in fadeMeshes)
            if (DecalOf(n.MaterialOverride) != texA) Expect(false, $"fade: {n.Name}: the look that landed during the fade is not drawn until it ends");
        applier.Reapply(w6, new[] { Worn(topId, 8151, topSlot, null) });
        foreach (var n in fadeMeshes)
            if (lookTex.Contains(DecalOf(n.MaterialOverride))) Expect(false, $"fade: {n.Name}: the look taken off during the fade is still drawn");
        applier.Reapply(w6, new[] { Worn(topId, 8151, topSlot, fadeKey) });
        NodeFade.Set(w6, 1f, true);
        Expect(CheckMeshes(applier.UgcMeshesOf(w6, topSlot), texA, lookTex) == null, "fade: the look is not drawn after the fade ended");
        GD.Print($"equip ugc look: fade: {fadeMeshes.Count} opaque ucc meshes draw the look on the fade copy");
        w6.Free();

        // 4. the look changed (OnItemUpdate): Reapply with the item unchanged swaps it; a new item in the slot takes its own
        applier.Reapply(w1, new[] { Worn(topId, 8101, topSlot, other) });
        Expect(CheckMeshes(applier.UgcMeshesOf(w1, topSlot), texB, lookTex) == null, "a changed look did not replace the old one");
        var top2 = ids.FirstOrDefault(i => i != topId && SlotOf(i) == topSlot && items.Get(i).IsGenderAllowed(g));
        if (top2 != 0)
        {
            string k2 = $"item/ms2/01/{top2}/8201.m2u";
            cache[k2] = texA;
            applier.Reapply(w1, new[] { Worn(top2, 8201, topSlot, k2) });
            var m2 = applier.UgcMeshesOf(w1, topSlot);
            if (applier.PartMeshCount(w1, topSlot) > 0 && m2.Count > 0)
                Expect(CheckMeshes(m2, texA, lookTex) == null, $"the rebuilt slot (item {top2}) did not take its look");
            applier.Reapply(w1, new[] { Worn(top2, 8201, topSlot, null) });
            Expect(CheckMeshes(applier.UgcMeshesOf(w1, topSlot), null, lookTex) == null, $"the rebuilt slot (item {top2}) kept a look it no longer has");
        }

        // 5. reset paths: a body dressed again (field change, relog, revive, a new FieldAddUser all Apply a fresh look) starts
        //    with the template, and a late load for a key it no longer wears does nothing
        string gone = $"item/ms2/01/{topId}/8301.m2u";
        applier.Apply(w2, bodies[g], g, new[] { Worn(topId, 8301, topSlot, gone) });
        applier.Apply(w2, bodies[g], g, new[] { Worn(topId, 8302, topSlot, null) });
        Expect(CheckMeshes(applier.UgcMeshesOf(w2, topSlot), null, lookTex) == null, "a body dressed again kept the old look");
        cache[gone] = texA;
        applier.UgcLookReady(gone);
        Expect(CheckMeshes(applier.UgcMeshesOf(w2, topSlot), null, lookTex) == null, "a late load drew on a body that no longer wears it");
        //    a freed body: a late load for it neither throws nor draws on anyone else
        string freed = $"item/ms2/01/{topId}/8401.m2u";
        var w5 = Body(g);
        applier.Apply(w5, bodies[g], g, new[] { Worn(topId, 8401, topSlot, freed) });
        w5.Free();
        cache[freed] = texA;
        applier.UgcLookReady(freed);
        Expect(CheckMeshes(applier.UgcMeshesOf(w3, topSlot), null, lookTex) == null, "a late load for a freed body drew on another one");
        w1.Free(); w2.Free(); w3.Free(); w4.Free();

        // 6. another player on the baked pose route (RemoteBakes): a look that lands while the body is baked must survive the
        //    body leaving the bake (Unbake puts back the materials it saved at the swap) and the next swap onto it
        await BakedRemote(packs, mb, ids, SlotOf, items, lookTex, texA);

        // 7. the game path: the look file in the item download folder, read through ProfileImageService.Looks
        await GamePath(packs, mb, bodies[g], bodyNames[g], g, topId, topSlot);
        GD.Print($"equip ugc look: {perSlot.Values.Sum(r => r.Drawn)} of {ids.Count} designable equip items draw their look ({noModel.Count} with no worn model)");
    }

    void PlainItems(PackSet packs, ModelBuilder mb, ItemDataTable items, EquipApplier applier, int topId, EquipSlot topSlot, int topGender)
    {
        int plain = 0;
        for (byte gender = 0; gender < 2; gender++)
        {
            var body = mb.LoadModel(gender == 0 ? "male/m_body.nif" : "female/f_body.nif");
            var (starter, _) = Look.StarterLook.Build(packs, gender, 10, new Dictionary<string, int>(), 0);
            var worn = starter.Where(i => items.Get(i.Id) is { HasCubeTextureMesh: false }).ToList();
            Expect(worn.Count >= 3, $"gender {gender}: the starter look has {worn.Count} items that are not designable");
            for (int pass = 0; pass < 3; pass++)
            {
                int reads = applier.UccRowReads;
                var v = mb.Build(body, gender == 0 ? "Male" : "Female"); AddChild(v);
                applier.Apply(v, body, gender, worn);
                if (pass > 0 && applier.UccRowReads != reads)
                    Expect(false, $"gender {gender} dress {pass + 1}: {applier.UccRowReads - reads} item row reads for items already looked up");
                foreach (var it in worn)
                {
                    var (models, ugc) = applier.PartListsOf(v, it.Slot);
                    if (models || ugc) { Expect(false, $"item {it.Id} ({it.Slot}, not designable) holds per-dress lists (models {models}, ugc meshes {ugc})"); continue; }
                    if (pass == 0) plain++;
                }
                v.Free();
            }
        }
        // a designable item still holds both
        var b = mb.LoadModel(topGender == 0 ? "male/m_body.nif" : "female/f_body.nif");
        var tv = mb.Build(b, topGender == 0 ? "Male" : "Female"); AddChild(tv);
        applier.Apply(tv, b, topGender, new[] { Worn(topId, 7101, topSlot, null) });
        Expect(applier.PartListsOf(tv, topSlot) == (true, true), $"designable item {topId}: its lists are {applier.PartListsOf(tv, topSlot)}");
        tv.Free();
        GD.Print($"equip ugc look: {plain} worn items that are not designable hold no lists");
    }

    async Task BakedRemote(PackSet packs, ModelBuilder mb, List<int> ids, Func<int, EquipSlot> slotOf, ItemDataTable items,
        ISet<Texture2D> lookTex, Texture2D tex)
    {
        const int Id = 5, Gender = 1, SettleFrames = 10;
        // a female top that draws its look (the starter look below is the female knight's)
        var probe = new EquipApplier(packs, mb);
        var fbody = mb.LoadModel("female/f_body.nif");
        int topId = 0;
        foreach (int id in ids)
        {
            if (slotOf(id) != EquipSlot.CL || !items.Get(id).IsGenderAllowed(Gender)) continue;
            var pv = mb.Build(fbody, "Female"); AddChild(pv);
            probe.Apply(pv, fbody, Gender, new[] { Worn(id, 1, EquipSlot.CL, null) });
            bool draws = probe.UgcMeshesOf(pv, EquipSlot.CL).Count > 0;
            pv.Free();
            if (draws) { topId = id; break; }
        }
        Expect(topId != 0, "baked remote: no designable female top with ucc meshes");
        if (topId == 0) return;

        bool savedBake = Settings.BakedRemoteAnimation;
        Settings.BakedRemoteAnimation = true;
        var field = new FieldStub(packs);
        AddChild(field);
        try
        {
            var layer = new RemoteLayer(field, mb, 1) { ItemExists = _ => true };
            var cache = new Dictionary<string, Texture2D>();
            var remote = layer.EquipForChecks;
            remote.UgcTexture = k => cache.TryGetValue(k, out var t) ? t : null;
            remote.UgcDownload = (_, _) => { };
            string key = $"item/ms2/01/{topId}/8501.m2u";
            var (starter, _) = Look.StarterLook.Build(packs, Gender, 10, new Dictionary<string, int>(), 0);
            var u = new FieldAddUser { ObjectId = Id, User = new UserBlock { Name = "r5", CharacterId = 105, Gender = Gender, Job = 10 } };
            u.Stats[0].Health = 100; u.Stats[2].Health = 100;
            for (int i = 0; i < starter.Count; i++)
            {
                if (starter[i].Slot == EquipSlot.CL) continue;
                if (starter[i].Uid == 0) starter[i].Uid = 2001 + i;
                u.Equips.Add(starter[i]);
            }
            u.Equips.Add(Worn(topId, 8501, EquipSlot.CL, key));
            layer.Tracker.Events.Enqueue(new UserAddedEvent(0, u, false));

            // on the bake, quiet for a few frames, the look still not in
            int bakedFor = 0;
            ulong started = Time.GetTicksMsec();
            RemoteBakes.Slot slot = null;
            while (bakedFor < SettleFrames)
            {
                if (Time.GetTicksMsec() - started > 300_000)
                {
                    Expect(false, $"baked remote: never on the bake (slots {layer.Bakes?.SlotCount ?? 0}, baked {layer.Bakes?.BakedNow ?? 0})");
                    return;
                }
                await Frames(1);
                slot = layer.PcOf(Id)?.Baked;
                bakedFor = slot is { Baked: true } ? bakedFor + 1 : 0;
            }
            var visual = layer.VisualOf(Id);
            var meshes = remote.UgcMeshesOf(visual, EquipSlot.CL);
            Expect(meshes.Count > 0, $"baked remote: item {topId} has no ucc meshes on the remote body");
            Expect(CheckMeshes(meshes, null, lookTex) == null, "baked remote: a look not loaded yet is drawn");

            // the look lands while the body is baked
            cache[key] = tex;
            remote.UgcLookReady(key);
            // it leaves the bake (a skill, an emote, a hit flash, a ride): the restored materials keep the look
            slot.Unbake();
            Expect(!slot.Baked, "baked remote: Unbake left the body on the bake");
            if (CheckMeshes(meshes, tex, lookTex) is { } bad) Expect(false, $"baked remote: after leaving the bake: {bad}");

            // the next swap onto the bake copies the materials as they are now: the look is on the baked ones too
            started = Time.GetTicksMsec();
            while (!slot.Baked && Time.GetTicksMsec() - started < 60_000) await Frames(1);
            if (!slot.Baked)
            {
                Expect(false, "baked remote: not back on the bake within 60 s (the look on the re-baked materials is not checked)");
                return;
            }
            int drawn = 0, surfaces = 0;
            foreach (var n in meshes)
                if (GodotObject.IsInstanceValid(n) && n.Mesh != null)
                    for (int s = 0; s < n.Mesh.GetSurfaceCount(); s++, surfaces++)
                        if (DecalOf(n.GetSurfaceOverrideMaterial(s) ?? n.MaterialOverride ?? n.Mesh.SurfaceGetMaterial(s)) == tex) drawn++;
            Expect(drawn > 0, $"baked remote: back on the bake, none of {surfaces} ucc surfaces draws the look");
            GD.Print($"equip ugc look: baked remote: item {topId}, look kept off the bake and back on it ({drawn} of {surfaces} surfaces)");
        }
        finally
        {
            field.QueueFree();
            Settings.BakedRemoteAnimation = savedBake;
        }
    }

    async Task GamePath(PackSet packs, ModelBuilder mb, Ms2.Formats.Model.ModelData body, string bodyName, int g, int topId, EquipSlot slot)
    {
        int pid = System.Environment.ProcessId;
        string key = $"item/ms2/01/{topId}/{pid}9001.m2u";
        string file = ProfileImageService.ItemDir + CubeLooks.FileName(key);
        DirAccess.MakeDirRecursiveAbsolute(ProfileImageService.ItemDir);
        File.WriteAllBytes(ProjectSettings.GlobalizePath(file), MakeValidM2u());
        var live = new LiveSession();
        AddChild(live);
        try
        {
            ProfileImageService.Attach(live);
            ProfileImageService.ReleaseLooks();
            ProfileImageService.Looks.Host = "";
            var applier = new EquipApplier(packs, mb);
            var v = mb.Build(body, bodyName); AddChild(v);
            applier.Apply(v, body, g, new[] { Worn(topId, 9101, slot, key) });
            Texture2D got = null;
            for (int i = 0; i < 240 && got == null; i++)
            {
                await Frames(1);
                got = applier.UgcMeshesOf(v, slot).Select(n => DecalOf(n.GetSurfaceOverrideMaterial(0))).FirstOrDefault(t => t != null);
            }
            var tex = ProfileImageService.LookTexture(CubeLooks.FileName(key));
            Expect(tex != null, "the look file was not decoded through ProfileImageService");
            Expect(got != null && got == tex, "the decoded look did not land on the worn item after Looks.Ready");
            // a second body with the look cached draws it at Apply
            var v2 = mb.Build(body, bodyName); AddChild(v2);
            applier.Apply(v2, body, g, new[] { Worn(topId, 9102, slot, key) });
            Expect(tex != null && CheckMeshes(applier.UgcMeshesOf(v2, slot), tex, new HashSet<Texture2D> { tex }) == null, "a cached look is not drawn at Apply");
            v.Free(); v2.Free();
        }
        finally
        {
            string g2 = ProjectSettings.GlobalizePath(file);
            if (File.Exists(g2)) File.Delete(g2);
            live.QueueFree();
        }
    }

    static byte[] MakeValidM2u()
    {
        // 8x8 DXT5 DDS (4 blocks of 16 bytes), opaque red, zlib-compressed as .m2u
        var pixels = new byte[4 * 16];
        for (int b = 0; b < 4; b++)
        {
            int o = b * 16;
            pixels[o] = 0xff; pixels[o + 1] = 0xff;
            pixels[o + 8] = 0x00; pixels[o + 9] = 0xf8;
            pixels[o + 10] = 0x00; pixels[o + 11] = 0xf8;
        }
        return UgcUploadFormat.CompressZlib(UgcUploadFormat.BuildDds(8, 8, 1, dxt5: true, pixels));
    }
}
