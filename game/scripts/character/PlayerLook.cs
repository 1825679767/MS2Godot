using Godot;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2Godot.Net;

namespace Ms2Godot.Look;

/// <summary>
/// The local player's body: the gender's body NIF and its idle / walk / run, dressed in the starter look (StarterLook)
/// through EquipApplier. Command line: --gender male|female (default female), --job &lt;job code&gt; (default 10, knight),
/// --skin-color, --hair-color, --eye-color &lt;palette row&gt; (defaults: row 0, the item model's default row).
/// </summary>
public static class PlayerLook
{
    /// <summary>The starter look the offline player wears (null before the body is built or with a live session), with its
    /// gender and job: the equipment window reads the same items, so the icons and the model agree.</summary>
    public static IReadOnlyList<EquipItem> OfflineWorn { get; private set; }
    public static int OfflineGender { get; private set; } = 1;
    public static int OfflineJob { get; private set; } = 10;

    /// <summary>
    /// The model in the live (or chosen, or starter) look. <paramref name="dress"/> changes the items the model is dressed in: the gacha
    /// shop's avatar puts its preview items over the player's own (null: the look as it is). <paramref name="other"/> is another
    /// character's look (the dungeon closing photo's copies of the party): its gender, items and skin instead of the own look, with
    /// none of the command line's or the flow's overrides. <paramref name="enchantGlow"/> hangs the weapons' enchant glow: the
    /// field's characters only, since a dialog avatar's equip models hang none (CEquipModel::FUN_141203cf0, equipmodel.cpp:1321-1335,
    /// on an AvatarPC model glows only a beauty item, which a weapon is not).
    /// </summary>
    public static (Node3D visual, AnimationPlayer anim, ModelData body, string bodyDir) Build(ModelBuilder builder, PackSet packs,
        Func<IReadOnlyList<EquipItem>, IReadOnlyList<EquipItem>> dress = null, CharacterLook other = null, SkinColor? skinOverride = null,
        bool enchantGlow = false)
    {
        int gender = 1, job = 10, skinRow = 0;
        var rows = new Dictionary<string, int>();
        var args = other != null ? Array.Empty<string>() : TestHooks.Args();
        for (int i = 0; i + 1 < args.Length; i++)
        {
            if (args[i] == Flag.GENDER) gender = args[i + 1].StartsWith("m", StringComparison.OrdinalIgnoreCase) ? 0 : 1;
            if (args[i] == Flag.JOB && int.TryParse(args[i + 1], out int j)) job = j;
            if (args[i] == Flag.SKIN_COLOR && int.TryParse(args[i + 1], out int sk)) skinRow = sk;
            if (args[i] == Flag.HAIR_COLOR && int.TryParse(args[i + 1], out int h)) rows["HR"] = h;
            if (args[i] == Flag.EYE_COLOR && int.TryParse(args[i + 1], out int e)) rows["FA"] = e;
        }
        if (other != null) { gender = other.Gender; job = other.Job; }
        else Flow.Session.ApplyLook(ref gender, ref job);   // the game flow's chosen character
        string dir = gender == 0 ? "male" : "female";
        ModelData md; Node3D visual; AnimationPlayer anim;
        try
        {
            md = builder.LoadModel($"{dir}/{(gender == 0 ? "m_body.nif" : "f_body.nif")}");
            visual = builder.Build(md, gender == 0 ? "Male" : "Female");
            EffectAttach.SetDummies(visual, Ms2.Formats.World.EffectDummyTable.Load(packs).Pc(gender), md.RootName);
            anim = visual.GetNode<AnimationPlayer>("Model/AnimationPlayer");
            var lib = anim.GetAnimationLibrary("");
            foreach (var (name, kf) in new[] { ("idle", "idle_a"), ("walk", "walk_a"), ("run", "run_a") })
                lib.AddAnimation(name, builder.KfAnimationFor($"{dir}/{kf}.kf", md));

            try
            {
                var palettes = ColorPalettes.Of(packs);
                var live = other != null ? (other.Items, (SkinColor?)other.Skin) : Live();
                var (items, skin) = live ?? StarterLook.Build(packs, gender, job, rows, skinRow);
                if (other == null && !LiveSession.Active)
                {
                    // the offline character's worn items, which the equipment window shows too (HudScene.OfflineMe)
                    for (int i = 0; i < items.Count; i++) if (items[i].Uid == 0) items[i].Uid = 2001 + i;
                    OfflineWorn = items; OfflineGender = gender; OfflineJob = job;
                }
                if (dress != null) items = dress(items);
                if (skinOverride != null) skin = skinOverride;
                var equip = new EquipApplier(packs, builder) { Palettes = palettes, EnchantGlow = enchantGlow };
                // the own PC's CanUseItem (MyPC, pc.cpp:4683) while a session dresses it; another character's copy keeps the expiry alone
                equip.Apply(visual, md, gender, items, skin?.Primary, skin?.Secondary,
                    rule: other == null && LiveSession.Active ? OwnRule : null);
                visual.SetMeta(FaceTexture.FaceItemMeta, equip.FaceItem(visual));
                dressers.AddOrUpdate(visual, new Dresser(equip, builder, packs));
                if (Array.IndexOf(args, Flag.BATTLE) >= 0)
                {
                    EquipApplier.RigOf(visual)?.SetState(true, true);
                    EquipApplier.SetBattleStance(visual, true);
                }
                GD.Print($"player look: {dir}, job {job}{(LiveSession.Active ? " (live)" : "")}, items {string.Join(" ", items.Select(i => $"{i.Slot}:{i.Id}"))}");
            }
            catch (Exception ex) { GD.PushWarning("player look: " + ex.Message); }
        }
        finally { builder.Trim(); }   // a failed load still leaves the builder holding one look
        return (visual, anim, md, dir);
    }

    /// <summary>
    /// The live character's look: the own FieldAddUser's equips and skin colour (CSceneStateGame::OnAddUser,
    /// scenestategame.cpp:11135, the user block and the equip list it reads into the PC) once it is in, before it the chosen
    /// character list entry's (CCharacterInfo::Read, the same user block and equip list). Null offline: the starter look.
    /// </summary>
    /// <summary>The own body's draw tests (PcItemUse.WornRule: the item's own tags and PC::CanUseItem pc.cpp:4683, MyPC) of the
    /// session now (<see cref="LiveSession.OwnItemUsePc"/>); with no session every item is drawn as before. Made once, 0 B per call.</summary>
    static readonly Ms2.Ui.Hud.PcItemUse.WornRule OwnRule = Ms2.Ui.Hud.PcItemUse.WornRule.Of(LiveSession.ItemDataOf, () => LiveSession.Instance?.OwnItemUsePc());

    static (IReadOnlyList<EquipItem> items, SkinColor? skin)? Live()
    {
        LiveLookOf = 0;
        if (!LiveSession.Active)    // offline: the chosen character's own items (stub list or a lobby-created one), else the starter look
            return Flow.Session.Chosen is { User: { } o } own && own.Equips.Count > 0 ? (own.Equips, o.Skin) : null;
        if (LiveSession.Instance.Me is { User: { } u, Equips: { } } && LiveSession.Instance.OwnLook() is { } worn)
        { LiveLookOf = u.CharacterId; return (worn, u.Skin); }
        if (Flow.Session.Chosen is { User: { } c } chosen) { LiveLookOf = c.CharacterId; return (chosen.Equips, c.Skin); }
        return null;
    }

    sealed record Dresser(EquipApplier Equip, ModelBuilder Builder, PackSet Packs);
    // the applier each body was dressed by, which keeps the worn parts of that body for a later put-on or put-off
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Node3D, Dresser> dressers = new();

    /// <summary>
    /// The own player's look after a put-on, put-off, worn item update or outfit layer change: PC::vfunc_127 / vfunc_128
    /// (@0x1416563c0 / @0x1416564a0, pc.cpp:1400-1426; MyPC's overrides call them first, mypc.cpp:4892-4915) equip or take
    /// off the item in the PC's CEquipment and then run FUN_141656710 (pc.cpp:1454): UpdateWeaponAction on the new hands,
    /// the alpha blending and the model refresh. Here the body <see cref="Build"/> dressed is rebuilt in the changed slots
    /// (EquipApplier.Reapply, as RemoteLayer does for the other players; <paramref name="force"/> also rebuilds that slot),
    /// the player takes the rebuilt weapon rig, and a changed face item gives the face its new emotion group (the face item
    /// test of PC::vfunc_69, pc.cpp:3096-3101). <paramref name="held"/> is the held item worn on layer 5 (HeldItem.WornEquip,
    /// PC::vfunc_127 from FUN_14165f1f0). <paramref name="tagged"/>: the worn items a Customize tag hides, left out of
    /// <paramref name="items"/> (EquipApplier.Reapply). <paramref name="reshaped"/>: an item was only moved, turned or sized.
    /// False when this body was not built here.
    /// </summary>
    public static bool Redress(Player player, IEnumerable<EquipItem> items, EquipSlot? force = null, EquipItem held = null,
        IReadOnlyList<EquipItem> tagged = null, bool reshaped = false) =>
        Dress(player, items, force, held, true, tagged, reshaped) >= 0;

    /// <summary>A window avatar's body (built by <see cref="Build"/>) dressed in <paramref name="items"/> with <paramref name="held"/>
    /// on layer 5, or back without it for null: PC::vfunc_127 / vfunc_128 of StatePlayInstrument's item (pc.cpp:1400-1426,
    /// EquipApplier.Reapply; only the changed slots are rebuilt). False when this body was not built here.</summary>
    public static bool HoldOn(Node3D visual, IEnumerable<EquipItem> items, EquipItem held) =>
        visual != null && GodotObject.IsInstanceValid(visual) && items != null && dressers.TryGetValue(visual, out var d)
        && d.Equip.Reapply(visual, items, null, held);

    /// <summary>The face item a body <see cref="Build"/> dressed wears now, else 0.</summary>
    public static int FaceItemOn(Node3D visual) =>
        visual != null && GodotObject.IsInstanceValid(visual) && dressers.TryGetValue(visual, out var d) ? d.Equip.FaceItem(visual) : 0;

    /// <summary>The applier a body <see cref="Build"/> dressed keeps its worn parts in, else null.</summary>
    internal static EquipApplier ApplierOf(Node3D visual) => visual != null && dressers.TryGetValue(visual, out var d) ? d.Equip : null;

    /// <summary>The cape wind's crawl gate (<see cref="Net.EquipApplier.SetWindStill"/>) of a body <see cref="Build"/> dressed.</summary>
    public static void SetWindStill(Node3D visual, Func<bool> still)
    {
        if (visual != null && dressers.TryGetValue(visual, out var d)) d.Equip.SetWindStill(visual, still);
    }

#if MS2_TESTHOOKS
    /// <summary>The item whose model is built in a slot of the body <see cref="Build"/> dressed, else 0.</summary>
    public static int BuiltItem(Player player, EquipSlot slot) =>
        player?.Visual is { } v && dressers.TryGetValue(v, out var d) ? d.Equip.BuiltItem(v, slot) : 0;

    /// <summary>The item whose model is built in a slot of a body <see cref="Build"/> dressed (a window avatar's), else 0.</summary>
    public static int BuiltItemOn(Node3D visual, EquipSlot slot) =>
        visual != null && dressers.TryGetValue(visual, out var d) ? d.Equip.BuiltItem(visual, slot) : 0;

    /// <summary>The model name built in a slot of the body <see cref="Build"/> dressed (the variant the worn cap picked), else null.</summary>
    public static string BuiltModelName(Player player, EquipSlot slot) =>
        player?.Visual is { } v && dressers.TryGetValue(v, out var d) ? d.Equip.WornModelName(v, slot) : null;
#endif

    /// <summary>
    /// A worn item read again in place (an enchant result): the worn items and their glows are brought up to date, and only a
    /// slot whose model changed is rebuilt (then the player takes the new rig and face as in <see cref="Redress"/>). The slots
    /// rebuilt: 0 when no model changed (UIItemEnchantDialog::RestoreItem, uiitemenchantdialog.cpp:1175-1182, sets the item
    /// and refreshes its glow, no model); -1 when this body was not built here. <paramref name="tagged"/>: the worn items a Customize
    /// tag hides, left out of <paramref name="items"/> (<see cref="Redress"/>): the refresh keeps the ear fold of a hidden cap.
    /// </summary>
    public static int RefreshWorn(Player player, IEnumerable<EquipItem> items, EquipItem held = null, IReadOnlyList<EquipItem> tagged = null) =>
        Dress(player, items, null, held, false, tagged);

    /// <summary>Reapply on the body <see cref="Build"/> dressed, then the new rig and face (<paramref name="always"/>: even when no
    /// slot was rebuilt). The slots rebuilt, -1 when this body was not built here.</summary>
    static int Dress(Player player, IEnumerable<EquipItem> items, EquipSlot? force, EquipItem held, bool always,
        IReadOnlyList<EquipItem> tagged = null, bool reshaped = false)
    {
        var visual = player?.Visual;
        if (visual == null || !GodotObject.IsInstanceValid(visual) || items == null || !dressers.TryGetValue(visual, out var d)) return -1;
        int faceBefore = d.Equip.FaceItem(visual);
        if (!d.Equip.Reapply(visual, items, force, held, tagged, reshaped)) return -1;
        int rebuilt = d.Equip.SlotsRebuilt;
        if (rebuilt == 0 && !always) return 0;
        player.SetWeapons(EquipApplier.RigOf(visual));
        player.DyeCycles = EquipApplier.DyeCyclesOf(visual);
        int face = d.Equip.FaceItem(visual);
        if (face != faceBefore)
        {
            visual.SetMeta(FaceTexture.FaceItemMeta, face);
            player.SetFace(FaceTexture.For(visual, d.Builder, d.Packs, player.Gender));
        }
        return rebuilt;
    }

    /// <summary>The own body's worn item effects across PC::vfunc_23's equipment tag (pc.cpp:4633-4638: CEquipment::FUN_1411e8eb0
    /// on the hide, FUN_1411e9020 on the show, equipment.cpp:1865-1896): a tagged model stops its effects and the untag starts
    /// them again (CEquipModel::vfunc_17, equipmodel.cpp:434-441; EquipApplier.SetItemEffectsShown). False when this body was
    /// not built here.</summary>
    public static bool SetItemEffectsShown(Player player, bool shown)
    {
        var visual = player?.Visual;
        if (visual == null || !GodotObject.IsInstanceValid(visual) || !dressers.TryGetValue(visual, out var d)) return false;
        d.Equip.SetItemEffectsShown(visual, shown);
        return true;
    }

    /// <summary>The enchant glow option's toggle on every body <see cref="Build"/> dressed that is still alive
    /// (WorldService FUN_141bd41d0 / FUN_141bd4260, worldservice_1.cpp:7271-7292, over the field's PCs; EquipApplier.RefreshEnchantGlow).</summary>
    public static int RefreshEnchantGlows(bool on)
    {
        int n = 0;
        foreach (var (visual, d) in dressers)
            if (GodotObject.IsInstanceValid(visual) && d.Equip.RefreshEnchantGlow(visual, on)) n++;
        return n;
    }

    /// <summary>PC::FUN_1416591e0 / FUN_141656780 (pc.cpp:1836-1905): updates the own player's 3D skin colour pair live.</summary>
    public static bool SetSkinColor(Player player, SkinColor skin)
    {
        var visual = player?.Visual;
        if (visual == null || !GodotObject.IsInstanceValid(visual) || !dressers.TryGetValue(visual, out var d)) return false;
        return d.Equip.SetSkinColor(visual, skin.Primary, skin.Secondary);
    }

    /// <summary>The character whose items and skin the last live look was built with (0 offline or with none).</summary>
    public static long LiveLookOf { get; private set; }

    /// <summary>
    /// The offline character's user block for the equipment window: the fixture's, with what the chosen list entry carries
    /// (CCharacterInfo::Read's user block: ids, name, gender, level, job, skin, gear score, HP) taken from the entry, as the
    /// worn items are. The fixture stays for what the entry does not carry (stats, bag, titles, ...).
    /// </summary>
    public static void TakeChosen(UserBlock into, UserBlock entry)
    {
        if (into == null || entry == null) return;
        into.AccountId = entry.AccountId; into.CharacterId = entry.CharacterId; into.Name = entry.Name;
        into.Gender = entry.Gender; into.Level = entry.Level; into.JobCode = entry.JobCode; into.Job = entry.Job;
        into.Skin = entry.Skin; into.GearScore = entry.GearScore;
        into.HpMax = entry.HpMax; into.HpCurrent = entry.HpCurrent;
    }
}
