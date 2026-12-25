using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Ui;
using Ms2Godot.Ui;
using Ms2Godot.World;

namespace Ms2Godot.Net;

/// <summary>
/// The name tags of a live or replayed field's other players and npcs: the client's UINameTag (the uinametag movie's NameTag),
/// drawn in screen space like the offline npcs' tags (NpcPresence) and the own tag (PlayerNameTag).
/// <list type="bullet">
/// <item>Npcs (rows with nametag="1"): the name and, on the line above, the npc title; the colour NpcRow.TagColorKey picks,
/// NameTagColorDead once a hostile npc dies; shown by DisplayMonsterName (hostile rows, off by default) or DisplayNpcName.</item>
/// <item>Players (UINameTag::Entity::FUN_141a5ff60): the name, "{title name} {name}" with a title; the guild as
/// "&lt;guild&gt;" on the line above; the name tag item's symbol (FUN_141661e00 / FUN_141661e20, the packet's insignia
/// and its shown flag) with the level for "level" symbols; shown by DisplayFriendlyName. Colour per frame (PC::vfunc_53,
/// pc.cpp:4455-4466, <see cref="Ms2.Ui.Hud.PcTagColors.Of"/>): NameTagColorPC, NameTagColorMyPC for the local player,
/// NameTagColorPCHostile for a player the local player's vfunc_122 finds hostile (<see cref="Hostile"/>), NameTagColorParty for
/// a member of the local player's party.</item>
/// <item>Place (UIHudEntity::Entity::vfunc_6 / vfunc_10): the actor's Eff_UI dummy, its screen point in stage units, moved
/// down by OffsetNpcNametag or OffsetPcNametag and FUN_1412762d0 (the camera-pitch shift); fully opaque up to 700 from the
/// viewer, fading to 40% at 1500, hidden beyond (m_54) and behind the camera.</item>
/// </list>
/// </summary>
public sealed partial class LiveNameTags : CanvasLayer, IMovieLayer
{
    sealed class Tag
    {
        public Node3D Root; public Func<Vector3> Anchor; public MovieClipNode Node; public float Offset;
        public float Extra;                           // a pc's m_f170 (the emotion states' offsetNameTag)
        public NpcRow Row; public bool Dead;          // npcs
        public long MaidUid; public bool TitleDirty;  // npcs with a maid: CNpc m_nE48 and the entity's dirty flag (m_48) until its next drawn frame
        public bool Pet; public int PetId, PetOwner;  // pets: a CPet, the pet id (CPet::SetPetId) and the owner's object id
        public int? PetGrade;                         // pets: the grade of the owner's pet item the colour was last taken from
        public Node3D Model; public string Dummy;     // npcs: the model the tag hangs from and its dummy (UINameTag::Entity m_28)
        public bool Hidden;                           // the actor's hidden flag (m_unk_b0, its hide reasons)
        public bool BuffHidden;                       // its buff list's IsHidden (FUN_141674bc0)
        public long CharacterId; public bool Self;    // players
        public bool Foe;                              // players: the local player's vfunc_122 on it this frame (colour and DisplayEnemyName)
        public bool NameOn = true;                    // players: visibleName (m_78) last applied to m_name, m_guild and m_bgSkin
        public int ObjectId;                          // players: the FieldAddUser object id
        public Color Color;
        public byte Gender;                           // players: PC::GetGender (the title's form)
        public string Title = "", Name = "", GuildName = "";   // players: the title prefix ("{title} "), PC::vfunc_77's name, and guild name
        public Movement.RideData Ride;                 // players: the mount's row while riding
        public ushort Insignia; public bool InsigniaShown;   // players: PC m_n10f8 / m_n10fc (FUN_141661e00 / FUN_141661e20)
        public int Level, PrestigeLevel; public bool GuildLine;
        public byte Team, PvpMode; public int PvpPoint;      // players: m_unk_af8 and the PvP info (FieldAddUser)
        public readonly NameTagSymbolLine Symbol = new();   // players: m_symbol
        public readonly NameTagSkin SkinLine = new(); public string Skin = "";   // players: m_bgSkin and the name tag gem's skin id
        public (int Level, int Rarity)? BestEnchant;   // players: best qualifying shown game-layer item (the enchant symbol)
    }

    readonly Dictionary<Node3D, Tag> tags = new();
    readonly ClientConstants constants;
    readonly PackSet packs;
    readonly UiMovie movie;
    readonly GameTables tables;
    readonly float npcOffset, pcOffset;
    readonly Color pcColor, myColor, partyColor, hostileColor;
    float u = 1;
    float tagScale = 1;
    int fontRev = Settings.UiFontRevision;
    Field field;
    Camera3D camera;
    /// <summary>The one the fade distance is measured from: the local player (found by its group when not set), else the camera.</summary>
    public Node3D Viewer;
    /// <summary>Whether a character is in the local player's party (CPartyManager::IsMemberByCharId with a party).</summary>
    public Func<long, bool> InParty;
    /// <summary>Whether the local player's PC::vfunc_122 finds the player of an object id hostile (pc.cpp:4461).</summary>
    public Func<int, bool> Hostile;
    /// <summary>Another player's tag by its object id and its buff list's hidden flag (<see cref="SetBuffHidden"/>): true when
    /// <see cref="Ms2.Ui.Hud.PcNameTagRules.Hidden"/> of the player's state, death and culling takes it away. One lookup per tag
    /// per frame; without it the buff flag alone hides the tag.</summary>
    public Func<int, bool, bool> PcHidden;
    /// <summary>The field's <see cref="Ms2.Ui.Skills.SurvivalFieldRules.Kind"/>, read once per frame; none when null.</summary>
    public Func<int> SurvivalKind;
    /// <summary>Another player's action state and whether the sight band hides it (hide reason 7), by object id.</summary>
    public Func<int, (int State, bool OutOfSight)> PcSight;
    /// <summary>The rarity of the pet item of the player with this object id (PC::GetPetItem), null without the player or the item.</summary>
    public Func<int, int?> PetItemGrade;
    /// <summary>A player's proxy trophy tally by object id, null without its proxy (GetIcon's trophy step,
    /// <see cref="Ms2.Ui.NametagSymbols.Icon"/>); without it a trophy symbol shows its bare icon.</summary>
    public Func<int, int?> ProxyTrophy;
    /// <summary>Best qualifying shown game-layer item of a worn list, for the enchant symbol (LiveSession.BestEnchant).</summary>
    public Func<IReadOnlyList<Ms2.Net.Packets.EquipItem>, NametagSymbols, (int Level, int Rarity)?> BestEnchant;
    public int Count => tags.Count;
    /// <summary>The tag colour of an actor root now (the live run's view); null without a tag.</summary>
    public Color? ColorOf(Node3D root) => tags.TryGetValue(root, out var t) ? t.Color : null;
    /// <summary>NameTagColorPCHostile as read, for checks.</summary>
    public Color HostileColor => hostileColor;

    public LiveNameTags(PackSet packs)
    {
        Name = "LiveNameTags";
        Layer = MovieLayerHost.WorldCanvasLayer(CommonDepth.NameTag);
        Offset = UiScale.MovieOrigin;
        MovieLayerHost.Bind(this, CommonDepth.NameTag);   // CUIService::HideWorldUI loads the name tag (0x4e5a) into layer 2
        this.packs = packs;
        constants = FieldContents.Constants(packs);
        npcOffset = constants.Float("OffsetNpcNametag", 5);
        pcOffset = constants.Float("OffsetPcNametag", 30);
        pcColor = Rgb("NameTagColorPC", (1f, 1f, 1f));
        myColor = Rgb("NameTagColorMyPC", (1f, 0.812f, 0.106f));
        partyColor = Rgb("NameTagColorParty", (0.549f, 0.686f, 1f));
        var (hr, hg, hb) = constants.Color("NameTagColorPCHostile", (pcColor.R, pcColor.G, pcColor.B));   // no key: the plain colour
        hostileColor = new Color(hr, hg, hb);
        tables = GameTables.Shared(packs, GameOptions.StringLanguage);
        MaidTitle = (uid, function) => LiveSession.Instance is { } s ? Ms2.Ui.MaidBook.NpcTitle(s.Maids.Find(uid), tables.MaidDesc, function) : function;
        MaidName = (uid, name) => LiveSession.Instance is { } s ? Ms2.Ui.MaidReservedWords.NpcName(s.Maids.Find(uid), name) : name;
        try { movie = new UiMovie(FieldContents.Ui(packs), "uinametag"); }
        catch (Exception e) { GD.PushWarning("live name tags: " + e.Message); }
    }

    public LiveNameTags() { }

    Color Rgb(string key, (float, float, float) def) { var (r, g, b) = constants.Color(key, def); return new Color(r, g, b); }

    /// <summary>The movies' draw scale (UiScale) for the window; the tags are built once the layer is in the tree.</summary>
    public override void _EnterTree()
    {
        u = UiScale.For(GetViewport().GetVisibleRect().Size);
        tagScale = NpcPresence.TagScale(u);
        fontRev = Settings.UiFontRevision;
        if (movie != null) kept ??= NpcPresence.BuildTag(movie, u, " ", " ", pcColor);
        AddToGroup(IMovieLayer.Group);
        AddToGroup(Group);
        Settings.StreamerModeChanged += OnStreamerModeChanged;
    }

    public override void _ExitTree()
    {
        Settings.StreamerModeChanged -= OnStreamerModeChanged;
        kept?.Free();
        kept = null;
    }

    /// <summary>A tag of no actor, never drawn: the movie's pictures are let go with the last tag that uses them, so without it
    /// the first player or npc in view after the last one left reads them again. Made with the layer, behind the loading
    /// screen.</summary>
    MovieClipNode kept;

    void OnStreamerModeChanged(bool _)
    {
        foreach (var t in tags.Values)
        {
            if (t.Row != null) continue;
            NameLine(t);
            GuildLineText(t);
        }
    }

    /// <summary>The field's tag layer, for the actors other layers make (the nest pets).</summary>
    public const string Group = "live_name_tags";

    /// <summary>
    /// <see cref="IMovieLayer"/>: the new viewport scale for the built tags and the ones to come; the built tags' glyphs are
    /// drawn again at it (<see cref="TextNode.RescaleTree"/>).
    /// </summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        float next = NpcPresence.TagScale(u);
        float factor = tagScale > 0f ? next / tagScale : 1f;
        tagScale = next;
        foreach (var t in tags.Values) { TextNode.RescaleTree(t.Node, factor); t.Node.Scale = new Vector2(tagScale, tagScale); }
    }

    void RefreshTagFonts()
    {
        fontRev = Settings.UiFontRevision;
        float next = NpcPresence.TagScale(u);
        float factor = tagScale > 0f ? next / tagScale : 1f;
        tagScale = next;
        bool scaled = MathF.Abs(factor - 1f) > 1e-4f;
        foreach (var t in tags.Values)
        {
            TextNode.RefreshFontTree(t.Node);
            if (scaled) { TextNode.RescaleTree(t.Node, factor); t.Node.Scale = new Vector2(tagScale, tagScale); }
        }
    }

    /// <summary>CNpc::GetTitle of an npc with a maid uid (<see cref="Ms2.Ui.MaidBook.NpcTitle"/>), given the function name it falls
    /// back to; the live session's maids by default.</summary>
    public Func<long, string, string> MaidTitle;
    /// <summary>CNpc::GetName of an npc with a maid uid (<see cref="Ms2.Ui.MaidReservedWords.NpcName"/>), given its name in the tables.</summary>
    public Func<long, string, string> MaidName;

    /// <summary>An npc's tag (FieldAddNpc), hung from its model's Eff_UI dummy. A pet's name is the packet's, or the pet name table's
    /// for its pet id when that is empty (CPet::FUN_140b10c80, <see cref="Ms2.Ui.Items.PetActor.TagText"/>); the pet's taming point
    /// is 0 when it is made, and CPet::SetTamingPoint (@0x140b10a10) builds the tag again with <paramref name="tamingPointMax"/>
    /// when the point reaches or leaves TamingPetMaxPoint.</summary>
    public void AddNpc(Node3D root, Node3D visual, NpcRow row, Ms2.Net.Packets.FieldAddPet pet = null, bool tamingPointMax = false,
        long maidUid = 0)
    {
        Remove(root);
        if (movie == null || row == null) return;
        string tableName = pet != null ? tables.StringTableText(Ms2.Ui.Items.PetActor.PetNameTable, pet.NpcId) : null;
        if (Ms2.Ui.Items.PetActor.TagName(row.Name, row.Nametag, pet != null, pet?.Name, tableName, pet?.OwnerId ?? 0, tamingPointMax,
                tables.Common) is not { } name) return;
        if (maidUid > 0 && MaidName != null) name = MaidName(maidUid, name);   // CNpc::vfunc_77
        var color = NpcPresence.TagColor(constants, row, false, pet != null);
        string guild = maidUid > 0 && MaidTitle != null ? MaidTitle(maidUid, row.NameTagGuild) : row.NameTagGuild;   // CNpc::GetTitle
        var node = NpcPresence.BuildTag(movie, u, name, guild, color);
        if (node == null) return;
        var model = visual?.GetNodeOrNull<Node3D>("Model");
        Add(new Tag
        {
            Root = root, Node = node, Offset = npcOffset, Row = row, Color = color, Model = model, Dummy = UiDummy,
            MaidUid = maidUid, TitleDirty = maidUid > 0,
            Pet = pet != null, PetId = pet?.NpcId ?? 0, PetOwner = pet?.OwnerId ?? 0,
            Anchor = () => DummyAnchor.Point(row.EffectDummies, UiDummy, model, "Scene Root") ?? root.GlobalPosition,
        });
    }

    /// <summary>
    /// The title an npc's tag shows: UIHudEntity::vfunc_15 (uihudentity.cpp:362-398) calls the entity's vfunc_5
    /// (UINameTag::Entity::FUN_141a5ff60, setData with CNpc::GetTitle, uinametag.cpp:540) for a dirty entity once it is in range
    /// and in view, so the tag shows the maid the field holds by then (FieldMaid, CFieldMaidManager::OnPacket). The dirty mark
    /// (m_48, FUN_140f48d80) is set again by UserMaid mode 4 for the npc (CUserMaidManager::OnPacket, maidmanager.cpp:162-178,
    /// <see cref="MarkNpcDirty"/>) and when the entity comes back into range or view (FUN_140f48e80(0), uihudentity.cpp:126-134,
    /// 380-399), so the title is read again on the next drawn frame in those two cases and not otherwise.
    /// </summary>
    void TitleOnShow(Tag t)
    {
        if (!t.TitleDirty) return;
        t.TitleDirty = false;
        if (t.Row == null || t.MaidUid <= 0 || MaidTitle == null) return;
        TitleReads++;
        string guild = MaidTitle(t.MaidUid, t.Row.NameTagGuild);
        if (guild != LineText(t.Node.FindClip("m_guild"))) NpcPresence.SetLabel(t.Node.FindClip("m_guild"), guild ?? "", null, t.Color);
        if (MaidName?.Invoke(t.MaidUid, t.Row.Name) is { Length: > 0 } name && name != LineText(t.Node.FindClip("m_name")))
            NpcPresence.SetLabel(t.Node.FindClip("m_name"), name, null, t.Color);
    }

    /// <summary>A drawn frame of the tag: coming back into range or view marks the entity dirty (FUN_140f48e80(0),
    /// uihudentity.cpp:126-134, 396-399), then the dirty tag reads its title.</summary>
    void OnDrawn(Tag t, bool wasOn)
    {
        if (!wasOn && t.MaidUid > 0) t.TitleDirty = true;
        TitleOnShow(t);
    }

    /// <summary>A drawn frame of the npc's tag (the test's view of <see cref="OnDrawn"/>).</summary>
    public void OnDrawn(Node3D root, bool wasOn)
    {
        if (root != null && tags.TryGetValue(root, out var t)) OnDrawn(t, wasOn);
    }

    /// <summary>The next drawn frame of the npc's tag (the test's view of <see cref="TitleOnShow(Tag)"/>).</summary>
    public void TitleOnShow(Node3D root)
    {
        if (root != null && tags.TryGetValue(root, out var t)) TitleOnShow(t);
    }

    /// <summary>UserMaid mode 4 for the npc: UIHudEntity::Entity::FUN_140f48d80 (m_48 = 1, maidmanager.cpp:171-177) marks its
    /// tag dirty, redrawn with the maid's present title on its next drawn frame.</summary>
    public void MarkNpcDirty(Node3D root)
    {
        if (root != null && tags.TryGetValue(root, out var t) && t.MaidUid > 0) t.TitleDirty = true;
    }

    /// <summary>The title reads since the tag was built (the test's counter; zero in a steady state).</summary>
    public int TitleReads { get; private set; }

    /// <summary>The owner's worn pet skin gem's pet id (PC::GetPetSkinGem), by the owner's object id; 0 for none.</summary>
    public Func<int, int> PetSkinOf = owner => Ms2Godot.World.NpcEmoticons.Live?.WornPetSkinId(owner) ?? 0;

    /// <summary>CPet::vfunc_89's row part (<see cref="Ms2.Ui.Items.PetActor.TagRowOffset"/>), read again each frame as the owner's
    /// gem may change.</summary>
    float PetRowOffset(Tag t) => Ms2.Ui.Items.PetActor.TagRowOffset(tables.Pets, t.PetId, t.PetOwner != 0 ? PetSkinOf(t.PetOwner) : 0);

    /// <summary>The npc's hidden flag (GameObject::FUN_14123c660, m_unk_b0): UIHudEntity::Entity::vfunc_8
    /// (uihudentity.cpp:200-210) hides the tag of a hidden actor that rides nothing.</summary>
    public void SetHidden(Node3D root, bool hidden)
    {
        if (tags.TryGetValue(root, out var t)) t.Hidden = hidden;
    }

    /// <summary>The actor's buff list is hidden (FUN_141674bc0, AdditionalCliList::IsHidden): UIHudEntity::Entity::vfunc_8
    /// (uihudentity.cpp:200-210) takes the tag away for it as for the hide reasons, whatever the body alpha.</summary>
    public void SetBuffHidden(Node3D root, bool hidden)
    {
        if (root != null && tags.TryGetValue(root, out var t)) t.BuffHidden = hidden;
    }

    const string UiDummy = "Eff_UI", BodyDummy = "Eff_Body";

    /// <summary>A hostile npc died: its tag turns NameTagColorDead (the tag stays with the body). A row with &lt;corpse hitAble&gt;
    /// moves its tag (CNpc::vfunc_125, unit_14108e1e0_npcactorandvibrate.cpp:2144-2147): the offset becomes the corpse's
    /// offsetNametag (m_f16c, in place of OffsetNpcNametag) and the tag hangs from the model's Eff_Body
    /// (UINameTag::Entity::FUN_141a5e540, uinametag.cpp: m_28 and its node m_20).</summary>
    public void Died(Node3D root)
    {
        if (!tags.TryGetValue(root, out var t) || t.Row == null || t.Dead) return;
        t.Dead = true;
        if (t.Row.CorpseHitAble)
        {
            var row = t.Row; var model = t.Model;
            t.Offset = row.CorpseOffsetNametag;
            t.Dummy = BodyDummy;
            t.Anchor = () => DummyAnchor.Point(row.EffectDummies, BodyDummy, model, "Scene Root") ?? root.GlobalPosition;
        }
        t.Color = NpcPresence.TagColor(constants, t.Row, true, t.Pet);
        NpcPresence.Recolor(t.Node, t.Color);
    }

    /// <summary>A player's tag (FieldAddUser), hung from the Eff_UI dummy of the pc table's row for its gender.</summary>
    public void AddPc(Node3D root, Node3D model, string rootName, Ms2.Net.Packets.FieldAddUser add, bool self)
    {
        Remove(root);
        if (movie == null) return;
        var user = add.User;
        string name = user.Name ?? "", prefix = TitlePrefix(add.Title, user.Gender);
        string rawGuild = user.GuildName ?? "";
        bool sm = Settings.StreamerMode;
        string displayName = Ms2.Formats.Options.StreamerMode.NameTagTitlePrefix(prefix, sm) + Ms2.Formats.Options.StreamerMode.NameTagPlayer(name, self, sm);
        string guild = GuildText(Ms2.Formats.Options.StreamerMode.NameTagGuild(rawGuild, sm));
        var color = self ? myColor : pcColor;
        var node = NpcPresence.BuildTag(movie, u, displayName, guild, color);
        if (node == null) return;
        var dummies = EffectDummyTable.Load(packs).Pc(user.Gender);
        var t = new Tag
        {
            Root = root, Node = node, Offset = pcOffset, CharacterId = user.CharacterId, ObjectId = add.ObjectId, Self = self, Color = color,
            Title = prefix, Gender = user.Gender, Name = name, GuildName = rawGuild,
            Insignia = (ushort)add.Insignia, InsigniaShown = add.InsigniaShown, Level = user.Level, PrestigeLevel = user.PrestigeLevel,
            GuildLine = guild.Length > 0,
            Team = add.Team, PvpPoint = add.PvpPoint, PvpMode = add.PvpMode,
            BestEnchant = BestEnchant?.Invoke(add.Equips, tables.NametagSymbols),
            Anchor = () => DummyAnchor.Point(dummies, "Eff_UI", model, rootName) ?? root.GlobalPosition,
        };
        Symbol(t);
        Add(t);
    }

    /// <summary>
    /// The Insignia packet (CSceneStateGame::OnNametag, scenestategame.cpp:7314-7331): PC::FUN_141661dc0 sets the player's
    /// symbol and shown flag, then FUN_141a60f00 has UINameTag refresh that actor's entity (UIHudEntity::FUN_140f49cb0 ->
    /// Entity::FUN_140f48d80 -> FUN_141a5ff60, setData again), so the symbol line is built anew. False when the player has no tag.
    /// </summary>
    public bool SetSymbol(Node3D root, ushort symbol, bool shown)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.Insignia = symbol; t.InsigniaShown = shown;
        Symbol(t);
        return true;
    }

    /// <summary>The Survival packet's name symbol (mode 0x24, the restored client's maplesurvival.cpp:702-714): PC::FUN_141661dc0
    /// with the symbol and the PC's own shown flag (FUN_141661e20) kept. False when the player has no tag.</summary>
    public bool SetSymbolKeepShown(Node3D root, ushort symbol) =>
        root != null && tags.TryGetValue(root, out var t) && SetSymbol(root, symbol, t.InsigniaShown);

    /// <summary>
    /// Another PC's worn items changed (PC::vfunc_127 / vfunc_128 -> FUN_141656710 -> FUN_141a60f00, pc.cpp:1458, and
    /// OnItemUpdate): the enchant insignia reads the updated worn items. False when the player has no tag.
    /// </summary>
    public bool SetGear(Node3D root, IReadOnlyList<Ms2.Net.Packets.EquipItem> equips)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.BestEnchant = BestEnchant?.Invoke(equips, tables.NametagSymbols);
        Symbol(t);
        return true;
    }

    /// <summary>
    /// Another PC's level or adventure level changed (OnLevelUp -> PC::vfunc_131, OnPrestige kind 2 -> vfunc_140, pc.cpp): each
    /// refreshes its UINameTag entity (FUN_141a60f00), so a level symbol's text follows. False when the player has no tag.
    /// </summary>
    public bool SetLevels(Node3D root, int level, int adventureLevel)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.Level = level; t.PrestigeLevel = adventureLevel;
        Symbol(t);
        return true;
    }

    /// <summary>
    /// A player's guild name changed (PC::vfunc_129, pc.cpp:1511: m_strNameDC8, then FUN_141a60f00 refreshes its UINameTag
    /// entity, setData again): the guild line "&lt;guild&gt;" above the name, empty for none, and the symbol line, which sits
    /// higher with a guild line. False when the player has no tag.
    /// </summary>
    public bool SetGuild(Node3D root, string guildName)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.GuildName = guildName ?? "";
        GuildLineText(t);
        return true;
    }

    void GuildLineText(Tag t)
    {
        string guild = GuildText(Ms2.Formats.Options.StreamerMode.NameTagGuild(t.GuildName, Settings.StreamerMode));
        NpcPresence.SetLabel(t.Node.FindClip("m_guild"), guild, null, t.Color);
        t.GuildLine = guild.Length > 0;
        Symbol(t);
    }

    /// <summary>setData's guild line (UINameTag::Entity::FUN_141a5ff60): StringFormat("&lt;{0}&gt;", GetGuildName()), "" for none.</summary>
    internal static string GuildText(string guildName) => string.IsNullOrEmpty(guildName) ? "" : "<" + guildName + ">";

    /// <summary>The text of a tag's guild line (the test's view), null without a tag.</summary>
    public string ShownGuild(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) ? LineText(t.Node.FindClip("m_guild")) : null;

    /// <summary>The first text field's text under a tag line, "" with none.</summary>
    internal static string LineText(MovieClipNode line)
    {
        foreach (var c in line?.AllClips() ?? [])
            foreach (var f in c.TextFields) return f.Text ?? "";
        return "";
    }

    /// <summary>The field's property 5 symbols (team 1, team 2), null without one: the field properties' view.</summary>
    public Func<(string Team1, string Team2)?> FieldSymbol = () => null;

    /// <summary>Field property 5 applied (WorldService::FUN_141bcabf0): every player's tag sets its symbol line again.</summary>
    public void RefreshFieldSymbols()
    {
        foreach (var t in tags.Values)
            if (t.Row == null) Symbol(t);
    }

    /// <summary>The mark class a player's symbol line shows (the test's view), null for none.</summary>
    public string ShownMark(Node3D root) => root != null && tags.TryGetValue(root, out var t) ? t.Symbol.ShownMark(t.Node) : null;

    /// <summary>The players' symbol lines set again when the Display Player Symbol option changed since they were set.</summary>
    public void RefreshSymbols()
    {
        foreach (var t in tags.Values)
            if (t.Row == null && t.Symbol.OptionChanged) t.Symbol.Refresh(t.Node, movie, u, tables.NametagSymbols);
    }

    /// <summary>The levels a player's symbol line was last set with; (-1, -1) without a tag. The test's view.</summary>
    public (int Level, int AdventureLevel) SymbolLevels(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) ? t.Symbol.SetLevels : (-1, -1);

    /// <summary>The symbol the player's tag shows (the test's view); 0 when none or no tag.</summary>
    public ushort ShownSymbol(Node3D root) => root != null && tags.TryGetValue(root, out var t) ? t.Symbol.Shown(t.Node) : (ushort)0;

    /// <summary>The marks under the tag's m_symbol.m_mark (the test's view; setSymbol keeps one at most).</summary>
    public int MarkCount(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) && t.Node.FindClip("m_symbol")?.FindClip("m_mark") is { } mark ? mark.GetChildCount() : -1;

    /// <summary>The tag's symbol line (<see cref="NameTagSymbolLine"/>).</summary>
    void Symbol(Tag t)
    {
        SymbolLine(t);
        SetSkinLine(t);
    }

    /// <summary>setSkin (uinametag.gfx): the skin built, then m_bgSkin.visible = visibleName (<see cref="Tag.NameOn"/>).</summary>
    void SetSkinLine(Tag t)
    {
        t.SkinLine.Set(t.Node, movie, u, t.Skin);
        if (!t.NameOn) t.Node.SetNamedVisible("m_bgSkin", false);
    }

    /// <summary>
    /// NameTag.setData's visibleName (uinametag.gfx): m_name and m_guild follow it, and setSkin sets m_bgSkin by it (the skin's
    /// m_bg stays hidden without a skin). FUN_141a60b90 (uinametag.cpp:594-603) marks the entity dirty only when the flag
    /// changes, so the clips are set on a change alone.
    /// </summary>
    static void ApplyName(Tag t, bool on)
    {
        if (t.NameOn == on) return;
        t.NameOn = on;
        t.Node.SetNamedVisible("m_name", on);
        t.Node.SetNamedVisible("m_guild", on);
        t.Node.SetNamedVisible("m_bgSkin", on && t.Skin.Length > 0);
    }

    /// <summary>
    /// The name tag gem's skin (CGemNametag -> UINameTag::Entity::FUN_141a5f040, uinametag.cpp:374): the gem id as text, empty when
    /// the gem comes off; setSkin builds the background behind the name line (<see cref="NameTagSkin"/>). False when the player has no tag.
    /// </summary>
    public bool SetSkin(Node3D root, string skin)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.Skin = skin ?? "";
        SetSkinLine(t);
        return true;
    }

    /// <summary>A tag's clip (the test's view), null without a tag.</summary>
    public MovieClipNode TagNode(Node3D root) => root != null && tags.TryGetValue(root, out var t) ? t.Node : null;

    /// <summary>The skin id a player's tag shows (the test's view), null without a tag.</summary>
    public string SkinOf(Node3D root) => root != null && tags.TryGetValue(root, out var t) ? t.Skin : null;

    void SymbolLine(Tag t) =>
        t.Symbol.Set(t.Node, movie, u, tables.NametagSymbols, t.Insignia, t.InsigniaShown, t.Level, t.PrestigeLevel, t.GuildLine,
                     NameTagSymbolLine.FieldOrTeam(FieldSymbol(), t.Team, t.PvpPoint, t.PvpMode), ProxyTrophy?.Invoke(t.ObjectId), t.BestEnchant);

    void Add(Tag t)
    {
        t.Node.Visible = false;
        AddChild(t.Node);
        tags[t.Root] = t;
    }

    /// <summary>
    /// The player's ride on (its mount's row) or off (null): PCBase::vfunc_120 / vfunc_121 refresh the tag
    /// (vfunc_82()->FUN_140f48d80, pcbase.cpp:3335-3339), whose name is PC::vfunc_77, the mount's name (string table 0x31)
    /// for a row with showRideeNameTag (pc.cpp:1528-1538). While riding the tag moves by the default rider's nameTagOffsetY
    /// (PCBase::vfunc_89, pcbase.cpp:2339-2346) and hides with its nameTagHide (UINameTag::Entity::vfunc_8,
    /// uinametag.cpp:327-333).
    /// </summary>
    public void Ride(Node3D root, Movement.RideData ride)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return;
        t.Ride = ride;
        NameLine(t);
    }

    /// <summary>setData's name line (UINameTag::Entity::FUN_141a5ff60): PC::vfunc_77's name (the mount's for a ride with
    /// showRideeNameTag, pc.cpp:1528-1538) after the title prefix.</summary>
    void NameLine(Tag t)
    {
        bool sm = Settings.StreamerMode;
        string name = t.Ride is { ShowRideeNameTag: true } ride
            ? tables.StringTableText(0x31, ride.Id)
            : Ms2.Formats.Options.StreamerMode.NameTagPlayer(t.Name, t.Self, sm);
        string prefix = Ms2.Formats.Options.StreamerMode.NameTagTitlePrefix(t.Title, sm);
        if (t.Node.FindClip("m_name") is { } clip) NpcPresence.SetLabel(clip, prefix + name, null, t.Color);
        if (t.Skin.Length > 0) SetSkinLine(t);      // setData ends with setSkin: the width follows the name
    }

    /// <summary>
    /// The point a player's tag hangs from: the field layer's UIHudEntity::Entity::vfunc_10 (@0x140f491e0,
    /// uihudentity.cpp:223-250), which takes the ridee's node for a hidden rider; UINameTag::Entity::vfunc_10 (@0x141a5edb0)
    /// starts from it.
    /// </summary>
    public void SetAnchor(Node3D root, Func<Vector3> anchor)
    {
        if (root != null && anchor != null && tags.TryGetValue(root, out var t) && t.Row == null) t.Anchor = anchor;
    }

    /// <summary>setData's title (UINameTag::Entity::FUN_141a5ff60): StringFormat("{0} {1}", FUN_141b720b0(title, pc), name) when
    /// FUN_141661c50 (the PC's m_n10f4) is not 0, the prefix "{title} "; "" for no title.</summary>
    internal string TitlePrefix(int title, int gender) => title != 0 && tables.TitleName(title, gender) is { Length: > 0 } name ? name + " " : "";

    /// <summary>
    /// UserEnv mode 1 on a player (CSceneStateGame::OnUserEnv, scenestategame.cpp:4414-4422): PC::FUN_141661c70 (pc.cpp:2651)
    /// sets m_n10f4, then FUN_141a60f00 refreshes its UINameTag entity (setData again), so the name line takes the new title
    /// prefix. False when the player has no tag.
    /// </summary>
    public bool SetTitle(Node3D root, int title)
    {
        if (root == null || !tags.TryGetValue(root, out var t) || t.Row != null) return false;
        t.Title = TitlePrefix(title, t.Gender);
        NameLine(t);
        return true;
    }

    /// <summary>The text of a tag's name line (the test's view), null without a tag.</summary>
    public string ShownName(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) ? LineText(t.Node.FindClip("m_name")) : null;

    /// <summary>PCBase m_f170 (FUN_141670330) of a player's tag: added to OffsetPcNametag (PCBase::vfunc_89).</summary>
    public void SetExtraOffset(Node3D root, float offset)
    {
        if (root != null && tags.TryGetValue(root, out var t)) t.Extra = offset;
    }

    /// <summary>A scripted live run's line: the tag's emotion offset (m_f170) and its last screen point.</summary>
    public string WatchLine(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) ? $"extra {t.Extra} at {t.Node?.Position.ToString() ?? "-"} shown {t.Node?.Visible}" : "none";

    /// <summary>An npc tag's offset and the dummy it hangs from; null when the actor has no tag (for the checks).</summary>
    public (float Offset, string Dummy)? NpcPlaceOf(Node3D root) =>
        root != null && tags.TryGetValue(root, out var t) && t.Row != null ? (t.Offset, t.Dummy) : null;

    /// <summary>The actor left the field: its tag goes with it.</summary>
    public void Remove(Node3D root)
    {
        if (root != null && tags.Remove(root, out var t)) t.Node.QueueFree();
    }

    /// <summary>UINameTag::Entity::FUN_141a60920: the game option that shows the tag (all on without the option store). A player's
    /// name line follows its name option, a player the local player's vfunc_122 finds hostile this frame (<see cref="Tag.Foe"/>) by
    /// DisplayEnemyName (<see cref="Ms2.Ui.Hud.PcNameTagRules.NameShown"/>, <see cref="ApplyName"/>); the tag stays while the name
    /// or DisplayPlayerSymbol is on (<see cref="Ms2.Ui.Hud.PcNameTagRules.TagShown"/>).</summary>
    static bool Shown(Tag t)
    {
        if (t.Row != null) return NpcPresence.NameShown(t.Row, t.Pet);
        var status = GameOptions.Current?.StatusOption;
        if (status == null) { ApplyName(t, true); return true; }
        ApplyName(t, Ms2.Ui.Hud.PcNameTagRules.NameShown(t.Self, t.Foe, status));
        return Ms2.Ui.Hud.PcNameTagRules.TagShown(t.Self, t.Foe, status);
    }

    /// <summary>UIHudEntity::Entity::vfunc_8's state, culled and buff tests (uihudentity.cpp:185-214): an npc's tag by its buff
    /// flag, another player's by <see cref="PcHidden"/> (uinametag.cpp:308-335).</summary>
    bool StateHidden(Tag t) =>
        t.Row != null ? t.BuffHidden : !t.Self && (PcHidden?.Invoke(t.ObjectId, t.BuffHidden) ?? t.BuffHidden);

    /// <summary>The tag's test on a Mushking Royale field (<see cref="Ms2.Ui.Hud.PcNameTagRules.SurvivalShown"/>); the name line is
    /// on whatever the options say.</summary>
    bool SurvivalShown(Tag t, int kind, bool inParty)
    {
        if (t.Row != null) return Ms2.Ui.Hud.PcNameTagRules.SurvivalShown(0, false, false, false, Ms2.Ui.Items.PetActor.TeamOf(t.Pet, t.Row.Friendly) != 1);
        ApplyName(t, true);
        var (state, outOfSight) = PcSight?.Invoke(t.ObjectId) ?? default;
        return Ms2.Ui.Hud.PcNameTagRules.SurvivalShown(state, t.Ride is { NameTagHide: true },
            Ms2.Ui.Skills.SurvivalFieldRules.SquadMate(kind, inParty), outOfSight, t.Foe);
    }

    public override void _Process(double delta)
    {
        if (fontRev != Settings.UiFontRevision) RefreshTagFonts();
        RefreshSymbols();
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
        if (Viewer == null || !IsInstanceValid(Viewer)) Viewer = GetTree().GetFirstNodeInGroup(Player.Group) as Node3D;
        var eye = Viewer != null && IsInstanceValid(Viewer) ? Viewer.GlobalPosition : camera.GlobalPosition;
        bool layer = MovieLayerHost.Layers.IsVisible(CommonDepth.NameTag);
        int survival = SurvivalKind?.Invoke() ?? 0;
        List<Node3D> gone = null;
        foreach (var t in tags.Values)
        {
            if (!IsInstanceValid(t.Root)) { (gone ??= new()).Add(t.Root); continue; }
            bool inParty = false;
            if (t.Row == null)
            {
                inParty = !t.Self && InParty != null && InParty(t.CharacterId);
                // PC::vfunc_53: the relation colour every frame
                t.Foe = !t.Self && Hostile != null && Hostile(t.ObjectId);
                var c = Ms2.Ui.Hud.PcTagColors.Of(t.Self, t.Foe, inParty) switch
                {
                    Ms2.Ui.Hud.PcTagColor.MyPc => myColor,
                    Ms2.Ui.Hud.PcTagColor.Hostile => hostileColor,
                    Ms2.Ui.Hud.PcTagColor.Party => partyColor,
                    _ => pcColor,
                };
                if (c != t.Color) { t.Color = c; NpcPresence.Recolor(t.Node, c); }
            }
            else if (t.PetOwner != 0 && PetItemGrade?.Invoke(t.PetOwner) is var grade && grade != t.PetGrade)
            {
                // the CNpc per-frame update for a CPet with an owner: the text colour of the owner's pet item's grade
                // (CItemDataTable::GetTextColor), the friendly colour while the owner has none
                t.PetGrade = grade;
                t.Color = grade is { } g ? Color.Color8((byte)(tables.Items.TextColor(g) >> 16), (byte)(tables.Items.TextColor(g) >> 8), (byte)tables.Items.TextColor(g))
                    : NpcPresence.TagColor(constants, t.Row, false, true);
                NpcPresence.Recolor(t.Node, t.Color);
            }
            var head = t.Anchor();
            float d = eye.DistanceTo(t.Root.GlobalPosition);
            bool on = layer && (survival != 0 ? SurvivalShown(t, survival, inParty)
                : !t.Hidden && Shown(t) && t.Ride is not { NameTagHide: true } && NpcPresence.InRange(d) && !StateHidden(t)) && !camera.IsPositionBehind(head);
            bool wasOn = t.Node.Visible;
            t.Node.Visible = on;
            if (!on) continue;
            OnDrawn(t, wasOn);
            t.Node.Modulate = new Color(1, 1, 1, NpcPresence.TagAlpha(d));
            var p = camera.UnprojectPosition(head);
            p.Y += (t.Offset + t.Extra + (t.PetId != 0 ? PetRowOffset(t) : 0) + (t.Ride?.NameTagOffsetY ?? 0) + (field == null ? 0 : PlayerNameTag.PitchShift(field, head))) * u;
            t.Node.Position = UiScale.StagePoint(p, u);
        }
        if (gone != null) foreach (var r in gone) if (tags.Remove(r, out var t)) t.Node.QueueFree();
    }
}
