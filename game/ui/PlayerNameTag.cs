using Godot;
using Ms2.Formats.World;
using Ms2Godot.World;

namespace Ms2Godot.Ui;

/// <summary>
/// The own player's name tag. PC::vfunc_82 creates the PC's UINameTag entity (CreateNameTagEntity) with font size 0x12 and
/// NameTagColorFriendly; every frame PC::vfunc_53 sets the colour by relation, NameTagColorMyPC for the local player.
/// <list type="bullet">
/// <item>Data (UINameTag::Entity::FUN_141a5ff60, setData): the name, the guild as "&lt;guild&gt;" (<see cref="SetGuild"/>), visibleSymbol
/// and visibleName from the game options, the name tag item's symbol (<see cref="SetSymbol"/>; no field symbol or PvP team),
/// font size and colour, no skin.</item>
/// <item>Anchor (UIHudEntity::Entity::vfunc_10): the world point of the actor's "Eff_UI" node, the player's row of
/// Table/pcEffectDummy.xml for its gender placed by DummyWorld (on Scene Root at (0, 0, 170) in the data, straight up the
/// world); the actor's position when it has no such node.</item>
/// <item>Place (vfunc_6): the anchor's screen point times the movie scale (into stage units), plus vfunc_9 =
/// PCBase::vfunc_89 = OffsetPcNametag (m_f16c) + m_f170 (the emotion states' offsetNameTag, else 0) down, plus FUN_1412762d0(anchor); the movie is drawn
/// at the UI scale (UiScale), so the shifts and the clip shrink with it on a window under 1920 wide.</item>
/// <item>FUN_1412762d0, while the camera is set up: floor((-40 + 70 x clamp(pitch in degrees, 0, 90) / 90) x r), with
/// pitch the camera mode's m_6c and r = min distance (m_58) / d once the ground distance d from the camera mode's position
/// to the anchor is past it, else 1.</item>
/// </list>
/// Fully opaque: an own tag is always within 700 of its viewer.
/// </summary>
public sealed partial class PlayerNameTag : CanvasLayer
{
    readonly MovieClipNode node;
    readonly UiMovie movie;
    readonly NameTagSymbolLine symbol = new();
    readonly float offset;
    readonly Ms2.Formats.Pack.PackSet packs;
    readonly Ms2.Ui.NametagSymbols symbols;
    IReadOnlyList<EffectDummy> dummies;  // the player's effect dummies (gender row of the pc table)
    Node3D model;                        // the player's model root node
    float u = 1;                         // the movies' draw scale (UiScale)
    float tagScale = 1;                  // u * accessibility text scale for this tag
    int fontRev = Settings.UiFontRevision;
    Field field;
    Player player;
    Camera3D camera;
    Color color;                         // NameTagColorMyPC
    bool guildLine;                      // a guild line is shown (the symbol line sits higher)
    string rawName = "", rawGuild = "";  // unredacted values kept so toggling streamer mode restores them cleanly
    (ushort Id, bool Shown, int Level, int AdventureLevel, string Special, int? Trophy, (int Level, int Rarity)? BestEnchant) symbolArgs;   // the last SetSymbol's

    public PlayerNameTag(UiAssets ui, ClientConstants constants, string name, Vector2 window)
    {
        Name = "PlayerNameTag";
        Layer = MovieLayerHost.WorldCanvasLayer(Ms2.Ui.CommonDepth.NameTag);
        MovieLayerHost.Bind(this, Ms2.Ui.CommonDepth.NameTag);   // CUIService::HideWorldUI loads the name tag (0x4e5a) into layer 2
        Offset = UiScale.MovieOrigin;    // the movie's viewport origin (GFxMovie::vfunc_7); vfunc_6 maps the screen point straight to stage units
        offset = constants.Float("OffsetPcNametag", 30);
        packs = ui.Packs;
        symbols = Ms2.Ui.GameTables.Shared(packs, GameOptions.StringLanguage).NametagSymbols;
        var (r, g, b) = constants.Color("NameTagColorMyPC", (1f, 0.812f, 0.106f));
        color = new Color(r, g, b);
        try
        {
            movie = new UiMovie(ui, "uinametag");
            u = UiScale.For(window);
            tagScale = NpcPresence.TagScale(u);
            fontRev = Settings.UiFontRevision;
            node = movie.BuildClass("NameTag", tagScale) ?? movie.BuildClass("UINameTag", tagScale);
        }
        catch (Exception e) { GD.PushWarning("player name tag: " + e.Message); }
        if (node == null) return;
        foreach (var hide in new[] { "m_symbol", "m_bgSkin" }) node.SetNamedVisible(hide, false);
        // setData: TextFieldEx.setVerticalAlign(m_name.textField, VALIGN_CENTER), then the name; the field is already size 0x12
        rawName = name ?? "";
        string displayName = Ms2.Formats.Options.StreamerMode.NameTagPlayer(rawName, isSelf: true, Settings.StreamerMode);
        var nameClip = node.FindClip("m_name");
        NpcPresence.SetLabel(nameClip, displayName, null, color);
        Shown = displayName;
        foreach (var c in nameClip?.AllClips() ?? []) foreach (var t in c.TextFields) t.AlignCenter();
        TextWidthCeil = NameTextWidth(nameClip);
        NpcPresence.SetLabel(node.FindClip("m_guild"), "", null, color);
        node.Scale = new Vector2(tagScale, tagScale);
        node.Visible = false;
        AddChild(node);
    }

    public PlayerNameTag() { }

    public override void _EnterTree() => Settings.StreamerModeChanged += OnStreamerModeChanged;

    public override void _ExitTree() => Settings.StreamerModeChanged -= OnStreamerModeChanged;

    void OnStreamerModeChanged(bool _)
    {
        ApplyName();
        ApplyGuild();
    }

    /// <summary>
    /// The window was resized: the movie's new viewport scale (GFxManager::ResizeMovies, GFxMovie::vfunc_7,
    /// gfxmovie.cpp:146), kept alive with its state; the glyphs already built are drawn again at the new viewport scale, as
    /// Scaleform's glyph cache does (<see cref="TextNode.RescaleTree"/>).
    /// </summary>
    public void Resize(Vector2 window)
    {
        u = UiScale.For(window);
        float next = NpcPresence.TagScale(u);
        float factor = tagScale > 0f ? next / tagScale : 1f;
        tagScale = next;
        if (node != null) { TextNode.RescaleTree(node, factor); node.Scale = new Vector2(tagScale, tagScale); }
    }

    void RefreshTagFont()
    {
        fontRev = Settings.UiFontRevision;
        float next = NpcPresence.TagScale(u);
        float factor = tagScale > 0f ? next / tagScale : 1f;
        tagScale = next;
        if (node == null) return;
        TextNode.RefreshFontTree(node);
        if (MathF.Abs(factor - 1f) > 1e-4f) { TextNode.RescaleTree(node, factor); node.Scale = new Vector2(tagScale, tagScale); }
    }

    /// <summary>The field was swapped under the HUD (HudScene.SwapField): the old field's player, model and camera are
    /// dropped and found again in the new field; the tag hides until then.</summary>
    public void FieldChanged()
    {
        arcadeHidden = false;
        field = null; player = null; model = null; dummies = null; camera = null;
        if (node != null) node.Visible = false;
    }

    /// <summary>On a global session's Mushking Royale field whether the own player has a squad there; null elsewhere.</summary>
    public Func<bool?> SurvivalSquad;

    bool arcadeHidden;

    /// <summary>CSceneStateGame::OnPlayArcade mode 0 (scenestategame.cpp:8235-8242): pPC->vfunc_82() hidden (FUN_140f48dc0(0), vfunc_3).</summary>
    public void SetArcadeHidden(bool hidden)
    {
        arcadeHidden = hidden;
        if (hidden && node != null) node.Visible = false;
    }

    /// <summary>The PC's name changed (the own FieldAddUser, OnAddUser's SetName): setData's name line again.</summary>
    public void SetName(string name)
    {
        rawName = name ?? "";
        ApplyName();
    }

    void ApplyName()
    {
        string displayName = Ms2.Formats.Options.StreamerMode.NameTagPlayer(rawName, isSelf: true, Settings.StreamerMode);
        if (node?.FindClip("m_name") is { } nameClip)
        {
            NpcPresence.SetLabel(nameClip, displayName, null, color);
            Shown = displayName;
            TextWidthCeil = NameTextWidth(nameClip);
            if (skinId.Length > 0) SetSkinLine();
        }
    }

    readonly NameTagSkin skin = new();
    string skinId = "";

    /// <summary>The own PC's name tag gem skin (CGemNametag -> UINameTag::Entity::FUN_141a5f040, uinametag.cpp:374; setData's setSkin): the
    /// gem id as text, empty when it comes off (<see cref="NameTagSkin"/>).</summary>
    public void SetSkin(string gemId)
    {
        skinId = gemId ?? "";
        SetSkinLine();
    }

    /// <summary>setSkin (uinametag.gfx): the skin built, then m_bgSkin.visible = visibleName.</summary>
    void SetSkinLine()
    {
        skin.Set(node, movie, u, skinId);
        if (!nameOn) node?.SetNamedVisible("m_bgSkin", false);
    }

    bool nameOn = true;

    /// <summary>
    /// UINameTag::Entity::FUN_141a60920 for the MyPC (uinametag.cpp:554-579): the name, guild and skin lines follow DisplayMyName
    /// (<see cref="Ms2.Ui.Hud.PcNameTagRules.NameShown"/>; setData's visibleName, set on a change alone) and the tag stays while the
    /// name or DisplayPlayerSymbol is on. A global session's Mushking Royale field reads neither (@gms 0x140dfd520).
    /// </summary>
    bool ShownByOptions(bool survival)
    {
        var status = survival ? null : GameOptions.Current?.StatusOption;
        bool on = status == null || Ms2.Ui.Hud.PcNameTagRules.NameShown(self: true, hostile: false, status);
        if (nameOn != on)
        {
            nameOn = on;
            node.SetNamedVisible("m_name", on);
            node.SetNamedVisible("m_guild", on);
            node.SetNamedVisible("m_bgSkin", on && skinId.Length > 0);
        }
        return status == null || Ms2.Ui.Hud.PcNameTagRules.TagShown(self: true, hostile: false, status);
    }

    /// <summary>The skin id the tag shows (the test's view).</summary>
    public string Skin => skinId;

    /// <summary>UINameTag::Entity's m_68 (vfunc_5, uinametag.cpp): ceil(getTextWidth()), the name line's text width in stage
    /// units, measured when the name is set.</summary>
    public float TextWidthCeil { get; private set; }

    static float NameTextWidth(MovieClipNode nameClip)
    {
        foreach (var c in nameClip?.AllClips() ?? []) foreach (var t in c.TextFields) return MathF.Ceiling(t.TextWidth);
        return 0;
    }

    /// <summary>UINameTag::Entity FUN_141a5e690: the tag's clip is shown this frame.</summary>
    public bool TagVisible => node != null && node.Visible;

    /// <summary>The tag clip's place on the stage this frame (GetPosition, in stage units, whole twips).</summary>
    public Vector2 StagePosition { get; private set; }

    /// <summary>
    /// The own PC's name tag symbol (the own FieldAddUser's insignia, then the Insignia packet: CSceneStateGame::OnNametag,
    /// scenestategame.cpp:7314-7331, refreshes the MyPC's UINameTag entity too, FUN_141a60f00): setData's symbol line
    /// (<see cref="NameTagSymbolLine"/>) with the PC's level, adventure level and own proxy trophy tally (null without the proxy),
    /// above the guild line when there is one.
    /// </summary>
    public void SetSymbol(ushort id, bool shown, int level, int adventureLevel, string special = null, int? trophy = null,
                          (int Level, int Rarity)? bestEnchant = null)
    {
        symbolArgs = (id, shown, level, adventureLevel, special, trophy, bestEnchant);
        symbol.Set(node, movie, u, symbols, id, shown, level, adventureLevel, guildLine, special, trophy, bestEnchant);
    }

    /// <summary>
    /// The own PC's guild name (PC::vfunc_129, pc.cpp:1511: the own FieldAddUser, then the guild packets' name over the
    /// head and OnPacketGuildRenamed; FUN_141a60f00 refreshes the MyPC's UINameTag entity): setData's guild line
    /// "&lt;guild&gt;", empty for none, and the symbol line again, which sits higher with a guild line.
    /// </summary>
    public void SetGuild(string guildName)
    {
        rawGuild = guildName ?? "";
        ApplyGuild();
    }

    void ApplyGuild()
    {
        string text = Ms2Godot.Net.LiveNameTags.GuildText(Ms2.Formats.Options.StreamerMode.NameTagGuild(rawGuild, Settings.StreamerMode));
        if (node == null || text == ShownGuild) return;
        NpcPresence.SetLabel(node.FindClip("m_guild"), text, null, color);
        ShownGuild = text;
        guildLine = text.Length > 0;
        var (id, shown, level, adventureLevel, special, trophy, bestEnchant) = symbolArgs;
        SetSymbol(id, shown, level, adventureLevel, special, trophy, bestEnchant);
    }

    /// <summary>The text the own tag's guild line shows.</summary>
    public string ShownGuild { get; private set; } = "";

    /// <summary>The mark class the own tag shows, null for none.</summary>
    public string ShownMark => symbol.ShownMark(node);

    /// <summary>The symbol the own tag shows; 0 when none.</summary>
    public ushort ShownSymbol => symbol.Shown(node);

    /// <summary>The name the tag's m_name line shows.</summary>
    public string Shown { get; private set; }

    public override void _Process(double delta)
    {
        if (node == null) return;
        if (fontRev != Settings.UiFontRevision) RefreshTagFont();
        if (symbol.OptionChanged) symbol.Refresh(node, movie, u, symbols);
        if (player == null || field == null)
        {
            field ??= GetTree().GetFirstNodeInGroup(Field.Group) as Field;
            player ??= GetTree().GetFirstNodeInGroup(Player.Group) as Player;
            if (player == null || field == null) return;
            dummies = EffectDummyTable.Load(packs).Pc(player.Gender);
            model = player.Visual?.GetNodeOrNull<Node3D>("Model");
        }
        camera ??= GetViewport().GetCamera3D();
        if (camera == null) return;
        var anchor = DummyAnchor.Point(dummies, "Eff_UI", model, player.RootName) ?? player.GlobalPosition;
        Anchor = anchor;
        var ride = Ride;
        var survivalSquad = SurvivalSquad?.Invoke();
        bool on = !arcadeHidden && !camera.IsPositionBehind(anchor) && (survivalSquad is { } squad
            ? Ms2.Ui.Hud.PcNameTagRules.SurvivalShown(player.ClientStateId, ride is { NameTagHide: true }, squad,
                player.HasHideReason(Ms2.Ui.FieldSightBand.HideReason), hostile: false)
            : ride is not { NameTagHide: true }   // vfunc_8 (uinametag.cpp:327-333)
                && !player.HidesNameTag);         // :320-334, uihudentity.cpp:195-213
        on &= ShownByOptions(survivalSquad != null);
        node.Visible = on;
        if (!on) return;   // the EP gauge takes the plain anchor then (uiepprogress.cpp:82-107)
        var p = camera.UnprojectPosition(anchor);
        // vfunc_6 works in stage units: screen point / u, then the shifts; m_f170 is the emotion states' offsetNameTag, and
        // vfunc_9 = PCBase::vfunc_89 adds the mount's default rider nameTagOffsetY (Ridee::vfunc_89, pcbase.cpp:2339-2346)
        p.Y += (offset + player.NameTagOffset + (ride?.NameTagOffsetY ?? 0) + HeightAdjust(anchor)) * u;
        node.Position = UiScale.StagePoint(p, u);
        StagePosition = node.Position / u;
    }

    /// <summary>The own mount's row while the player rides (PCBase::GetRidee()->GetData()), else null.</summary>
    public Movement.RideData Ride => player != null && IsInstanceValid(player) ? player.Mount?.Data : null;

    /// <summary>The own mount while the player rides, else null.</summary>
    public global::Ms2Godot.Mount Mount => player != null && IsInstanceValid(player) ? player.Mount : null;

    /// <summary>PCBase::IsHidden of the own PC: any hide reason.</summary>
    public bool AnyHidden => player != null && IsInstanceValid(player) && player.IsHidden;

    /// <summary>PCBase::vfunc_89 of the own PC: OffsetPcNametag (m_f16c) + m_f170 + the mount's default rider nameTagOffsetY,
    /// the offset a popup entity of the PC (vfunc_59) adds below its anchor.</summary>
    public float EntityOffset => offset + (player != null && IsInstanceValid(player) ? player.NameTagOffset : 0) + (Ride?.NameTagOffsetY ?? 0);

    /// <summary>m_f174 of the own PC (the emotion states' offsetNameTag, 0 otherwise), for the HP bar (FUN_141670390).</summary>
    public float HpBarOffset => player?.HpBarOffset ?? 0;

    /// <summary>UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:200-210): true while the own PC is culled by a hide reason
    /// without a visible ridee (matching <see cref="Player.HidesNameTag"/>).</summary>
    public bool BarCulled => player != null && IsInstanceValid(player) && player.Visual is { Visible: false } && player.Mount?.Visual is not { Visible: true };

    /// <summary>PCBase::FUN_141674bc0 (uihpbar.cpp:215-218, uihudentity.cpp:211-212): the own buff list's IsHidden.</summary>
    public bool BuffHidden => player != null && IsInstanceValid(player) && player.BuffHidden;

    /// <summary>UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:195-198): the own PC is in StateObserver (action state 0x3f).</summary>
    public bool InObserver => player != null && IsInstanceValid(player) && player.ClientStateId == 0x3f;

    /// <summary>The own PC's Eff_UI point this frame (its position when the dummy is missing), null before the player is found.</summary>
    public Vector3? Anchor { get; private set; }

    /// <summary>FUN_1412762d0: the zoom-dependent shift of a hud entity at <paramref name="anchor"/>.</summary>
    public float HeightAdjust(Vector3 anchor) => PitchShift(field, anchor);

    /// <summary>FUN_1412762d0 for any hud entity (name tags, HP bars, damage numbers) at <paramref name="anchor"/>.</summary>
    public static float PitchShift(Field field, Vector3 anchor)
    {
        if (field?.CameraEye is not { } eye) return 0;
        float pitch = Mathf.Clamp(Mathf.RadToDeg(field.CameraPitch), 0, 90);
        float d = new Vector2(anchor.X - eye.X, anchor.Z - eye.Z).Length();
        float r = d > Field.MinCameraDistance ? Field.MinCameraDistance / d : 1f;
        return Mathf.Floor((-40f + 70f * pitch / 90f) * r);
    }
}
