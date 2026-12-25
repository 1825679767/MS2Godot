using Ms2.Avm2;
using Ms2.Formats.Model;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIMinimapDialog (ms2/client/ms2/uiminimapentity.cpp), the C++ side of uiminimapdialog: it sends the dialog's data and the
/// field image to the movie, and once the movie has loaded the image (onFieldLoadComplete) it creates an entity for each
/// proxy and place (createEntity with UIMinimapEntity::BuildData) and every 60 ms puts the player's entity and the map under
/// it. The movie's own MinimapDialogMax draws everything (icons, labels, guide arrows, zoom, the player row).
/// </summary>
public sealed partial class MinimapController : UiController, Ms2.Ui.Skills.IStormMarkers
{
    /// <summary>The ctor @0x141a35220 (uiminimapentity.cpp:1071) does not call SetTweenEnabled: m_c4 stays 0, so no
    /// startOpen / startClose.</summary>
    protected override bool TweenEnabled => false;

    public override string Movie => "uiminimapdialog";
    protected override string EntityMethod => "createEntity";

    /// <summary>UIMinimapDialog's ctor sets the flag 0 (uiminimapentity.cpp:1082): vfunc_56, an always-on one.</summary>
    public override bool AlwaysOn => true;
    /// <summary>FUN_141ad9e50 reopens it after a field move (0x4e29, the list's head).</summary>
    public override bool ReopenedAtFieldEnter => true;
    public override string TypeName => "MinimapDialog";     // GetTypeName @0x141a35ba0 (uiminimapentity.cpp:1099)
    public override bool KeysWhileTextFocused => true;   // FUN_1422dc3b0(1) in the ctor (uiminimapentity.cpp:1080)

    /// <summary>OnWorldMap: CUIService::ToggleDialog(0x4e42), the world map.</summary>
    public event Action WorldMap;

    /// <summary>The field's minimap image (field minimap table m_strImageName, e.g. map/minimap/02000001.dds); null = none.</summary>
    public string ImageName;
    /// <summary>The global data set's client: a dead monster keeps its mark and a boss never takes the quest target's (<see cref="UpdateNpc"/>).</summary>
    public bool Gms2;
    /// <summary>The field's minimap camera and image rectangles (CMinimap, read by MinimapViewport::InitFromFieldMinimap).</summary>
    public MinimapInfo Viewport;
    /// <summary>The field hides its minimap (m_nMinimapInvisible).</summary>
    public bool MinimapInvisible;
    /// <summary>FUN_1418fd2f0 (@0x1418fd2f0, uicommon.cpp:373-379): the field is a home (CFieldData::FUN_140374410, mapType 3); UIMinimapDialog::OnLoadComplete closes itself immediately in a home field so UIHomeInfoDialog takes the top-right slot.</summary>
    public bool InHomeField;
    /// <summary>BuildUIData's bForceMinimize (uiminimapentity.cpp:3455-3459): a field without a minimap block (no image
    /// name), with an empty image name, or with minimapInvisible keeps the window minimized and its min/max button off.</summary>
    public bool ForceMinimize => MinimapInvisible || string.IsNullOrEmpty(ImageName);
    public bool Minimize, FullMap;
    /// <summary>Opt-in QoL flag: persist and restore minimap zoom, mode (fullmap/minimize), size, alpha, and icon filters
    /// in MinimapDialog.xml across relog (UIMinimapDialog::vfunc_53 @0x141a37480, vfunc_54 @0x141a37db0,
    /// uiminimapentity.cpp:1449-1549). Default false keeps today's fresh-default behaviour.</summary>
    public bool RememberState;
    /// <summary>Saved minimap zoom/size/alpha values persisted when <see cref="RememberState"/> is enabled.</summary>
    public float SavedScale { get; private set; } = 1.0f;
    public int SavedWidth { get; private set; }
    public int SavedHeight { get; private set; }
    public int SavedBgAlpha { get; private set; } = 30;
    public int SavedMapAlpha { get; private set; } = 100;
    bool initializingUi, uiInitialized, saveDirty;
    /// <summary>The player's profile image (BuildPlayerData imgpath, FUN_141028be0) and character id.</summary>
    public string PlayerImage = "";
    public long CharacterId;

    /// <summary>vfunc_ugc_1 (@0x141a383b0), UIUGCEventDispatcher's profile picture: changePlayer("%I64u" id, path) once the
    /// movie is up. <paramref name="path"/> is GetProfileImagePath(key, 1).</summary>
    public void OnProfileImage(long characterId, string path)
    {
        if (characterId == CharacterId) PlayerImage = path ?? "";
        Host?.Invoke("changePlayer", new object[] { characterId.ToString(System.Globalization.CultureInfo.InvariantCulture), path ?? "" });
    }

    /// <summary>A proxy or place the field holds (WorldService's proxies, the taxi, named and map objects).</summary>
    public sealed class Mark
    {
        public MinimapIcons.Entity Entity;
        public Func<Vec3> Position;
        /// <summary>m_showGuide: a portal's guide arrow (UIMinimapEntity::SetFromPortal).</summary>
        public bool ShowGuide;
        /// <summary>The proxy moves (UpdateProxyPosition each refresh); places never do.</summary>
        public bool Moves;
        /// <summary>The field's taxi station (BuildTaxi's UIMinimapEntityTaxi, m_taxi).</summary>
        public bool IsTaxi;
        /// <summary>UIMinimapEntityTaxi::m_best (uiminimapentity.cpp:974, :991-995): best driver taxi tooltip.</summary>
        public bool IsBestTaxi;
        /// <summary>Explicit tooltip text for non-portal marks (UIMinimapEntityMapObject::GetText :943-951,
        /// UIMinimapEntity::GetText types 3/4/6 :546-559).</summary>
        public string TooltipText;
        /// <summary>A tooltip read when it is shown (UIMinimapEntityBuddyHome::GetText :932), before <see cref="TooltipText"/>.</summary>
        public Func<string> TooltipFunc;
        /// <summary>For a portal: the indoor field it leads to now (what BuildEntities lists in m_homes), else 0.</summary>
        public Func<int> PortalDest;
        /// <summary>For a portal: the field it leads to now (CPortal's target field), indoor or not.</summary>
        public Func<int> PortalTarget;
        /// <summary>For a portal: its name now (CPortal::GetName), for the tooltip; null = the entity's label.</summary>
        public Func<string> PortalName;
        /// <summary>A telescope's interact object id (BuildTelescope, uiminimapentity.cpp:2791), else 0.</summary>
        public int TelescopeId;
        /// <summary>The entity as BuildEntities would make it now, for a mark whose state is read from a list at the build; null = <see cref="Entity"/>
        /// stands.</summary>
        public Func<MinimapIcons.Entity> Remade;
        /// <summary>UIMinimapEntity::m_type (1 proxy, 2 taxi, 3 telescope, 4 home, 7 trigger, 8 map object, 10 ping).</summary>
        public int GroupType = 1;
        /// <summary>A trigger object's mark (AddTrigger, uiminimapentity.cpp:2818): <see cref="TriggerId"/> is its id, the key of
        /// m_triggers that SetTriggerVisible looks up.</summary>
        public bool IsTrigger;
        public int TriggerId;
        /// <summary>The proxy has a portal (CProxyGameObject::HasPortal): <see cref="PortalType"/> and <see cref="PortalId"/> are its CPortal's
        /// m_nType and m_nId.</summary>
        public bool HasPortal;
        public int PortalType, PortalId;
        /// <summary>The entity's userFunction (UIMinimapEntity::BuildData, uiminimapentity.cpp:391-393): handles "tooltip"
        /// (BuildTooltip @0x141a32260, GetText @0x141a32500) and "click" (OnUserFunction @0x141a32120, :495-504).</summary>
        public Func<object[], object> UserFunction { get; internal set; }
        /// <summary>The entity the movie made for it (null before the field image loads).</summary>
        public AsObject Clip { get; internal set; }
        internal bool Visible;
        /// <summary>For a portal: CPortal::FUN_14169d1d0 now (its minimap flag and IsShown), which RefreshPortal tests against the
        /// clip's visible.</summary>
        public Func<bool> PortalVisible;
        /// <summary>For a portal: UpdatePortal(false) (uiminimapentity.cpp:3275), the entity from the portal as it is now; null
        /// when the destination has no field data (UpdatePortal returns before it changes the entity).</summary>
        public Func<MinimapIcons.Entity> FromPortal;
        /// <summary>For a portal: a hash of everything <see cref="FromPortal"/> reads, so RefreshPortal rebuilds the entity only
        /// when one input moved (the client's UpdatePortal does the same work each turn for a housing portal).</summary>
        public Func<int> PortalInputs;
        internal int PortalSeen;
        internal bool PortalSeenSet;
    }

    /// <summary>The feature UIMinimapEntityProxy::vfunc_3 tests (IsFeatureEnabled(0x1a), uiminimapentity.cpp:682).</summary>
    public const int DungeonRoomFeature = 0x1a;

    /// <summary>UIDungeonRoomDialog::OpenDungeonOrRoom behind RequestCloseDialog(0x4ebd), true when it found a room: the host opens the
    /// dialog then (uiminimapentity.cpp:689-694).</summary>
    public Func<uint, bool> OpenDungeonOrRoomDialog;

    /// <summary>UIBossRewardPreviewDialog (0x4efb): RequestCloseDialog, then OpenDialog when SetNpcId(the npc) takes it
    /// (uiminimapentity.cpp:703-710).</summary>
    public Action<int> OpenBossRewardPreview;

    /// <summary>
    /// UIMinimapEntityProxy::vfunc_3 (@0x141a32ed0, uiminimapentity.cpp:680-715), reached by the entity's "click" (SendSetDebugMode
    /// @0x141a32330, :520-530): nothing without feature 0x1a; a proxy with a portal of type 8 opens the dungeon room dialog on the
    /// portal's id (OpenDungeonOrRoom; the dialog opens when it found a room). Other portal types do nothing. An npc's click is
    /// <see cref="ClickNpc"/>.
    /// STILL-OPEN: SendSetDebugMode's debug-mode packet (SendOp::SetDebugMode, mode 2 with the position) is not sent: the debug
    /// mode is not ported.
    /// </summary>
    public void ClickMark(Mark m)
    {
        if (m == null || !Model.IsFeatureEnabled(DungeonRoomFeature)) return;
        if (m.HasPortal && m.PortalType == 8) OpenDungeonOrRoomDialog?.Invoke((uint)m.PortalId);
    }

    /// <summary>
    /// UIMinimapDialog::SetTriggerVisible (@0x141a39d40, uiminimapentity.cpp:1868-1878), from a trigger actor event
    /// (TriggerObjectActor::vfunc_2, triggeractioncli.cpp:724-726) and a trigger mesh event whose fade started (:702-704):
    /// nothing in a house field (FUN_1418fd2f0, the map type 3), before the mark's entity is made, or for an id with no mark;
    /// else the entity's clip is shown or hidden (vfunc_3). The id map keeps the last mark of an id (CAtlMap::SetAt).
    /// <paramref name="entityFollows"/>: the event also set the entity's IsVisible (an actor's FUN_140b60e10, before and apart
    /// from the minimap call, so in a house field too), which the next BuildEntities reads back (AddTrigger); a mesh event does
    /// not, so a rebuild starts from the entity's own value.
    /// </summary>
    public void SetTriggerVisible(int id, bool visible, bool houseField, bool entityFollows = true)
    {
        for (int i = Marks.Count - 1; i >= 0; i--)
        {
            var m = Marks[i];
            if (!m.IsTrigger || m.TriggerId != id) continue;
            if (entityFollows) m.Entity = m.Entity with { Visible = visible };
            if (houseField || m.Clip == null || Host?.Entity == null) return;
            Show(m.Clip, visible);
            m.Visible = visible;
            return;
        }
    }

    /// <summary>Whether the trigger mark of <paramref name="id"/> shows on the movie; null without such a mark or before its entity is made.</summary>
    public bool? TriggerMarkShown(int id)
    {
        for (int i = Marks.Count - 1; i >= 0; i--)
            if (Marks[i].IsTrigger && Marks[i].TriggerId == id) return Marks[i].Clip is { } c ? ClipVisible(c) : null;
        return null;
    }

    /// <summary>The marks in BuildEntities' order: non-portal proxies, the portals, then the taxi, named and map objects.</summary>
    public readonly List<Mark> Marks = new();

    /// <summary>Whether the mark of the portal <paramref name="portalId"/> shows on the movie; null without such a mark or
    /// before its entity is made.</summary>
    public bool? PortalMarkShown(int portalId)
    {
        foreach (var m in Marks)
            if (m.HasPortal && m.PortalId == portalId && m.Clip != null) return ClipVisible(m.Clip);
        return null;
    }

    /// <summary>
    /// UIGuideEventArrowDialog::GetMinimapMarkerPosition (@0x14195eee0, uiguideeventarrow.cpp:796-816) and FUN_14195f7b0
    /// (:781-793): kind 7 ("minimapMyPc") locates the local player's clip, kind 8 ("minimapPortalID") locates the portal
    /// mark matching <paramref name="portalId"/>, and returns (getGlobalX(clip), getGlobalY(clip)); null when either is 0.
    /// </summary>
    public (double X, double Y)? GuideMarkerPosition(int kind, int portalId)
    {
        if (IsClosed || Host?.Entity == null) return null;
        AsObject clip = null;
        if (kind == 7) clip = playerClip;
        else if (kind == 8)
        {
            for (int i = 0; i < Marks.Count; i++)
                if (Marks[i].HasPortal && Marks[i].PortalId == portalId) { clip = Marks[i].Clip; break; }
        }
        if (clip == null) return null;
        double x = Rt.ToNumber(Host.Invoke("getGlobalX", clip));
        double y = Rt.ToNumber(Host.Invoke("getGlobalY", clip));
        if (x == 0 || y == 0 || double.IsNaN(x) || double.IsNaN(y)) return null;
        return (x, y);
    }

    /// <summary>The movie's m_forceMinimize and whether its min/max button is enabled, as initData set them; null before
    /// the movie.</summary>
    public (bool Forced, bool MinMaxEnabled)? MovieForceState()
    {
        if (Host?.Entity == null) return null;
        if (native != null) return (native.Forced, !native.Forced);
        bool forced = Rt.ToBoolean(Host.Get(Host.Entity, "m_forceMinimize"));
        bool enabled = Host.Get(Host.Entity, "m_minmax") is AsObject b && Rt.ToBoolean(Host.Get(b, "enabled"));
        return (forced, enabled);
    }

    /// <summary>
    /// EnableTaxiFrame (@0x141a3a780, uiminimapentity.cpp:1987), from OnTaxi's open branch: nothing in a house field
    /// (FUN_1418fd2f0, the field's map type 3), before the movie or without the taxi mark; else the mark's entity goes to the
    /// "enabled" frame (changeEntityFrame). OnTaxi passes the first found field; the body does not read it, so the current
    /// field's mark is enabled whichever field was found.
    /// </summary>
    public void EnableTaxiFrame(bool houseField)
    {
        if (houseField) return;
        if (Host?.Entity == null) return;
        foreach (var m in Marks)
        {
            if (!m.IsTaxi) continue;
            if (m.Clip != null) Host.Invoke("changeEntityFrame", m.Clip, "enabled");
            return;
        }
    }

    /// <summary>
    /// EnableTelescopeFrame (@0x141a3a890, uiminimapentity.cpp:1998), from the first use of a telescope: nothing in a house field or before
    /// the movie; else the telescope's entity goes to the "enabled" frame (changeEntityFrame). The client changes its last telescope
    /// (m_telescope), which in a field with several marks one that was not used; here the used one changes.
    /// </summary>
    public void EnableTelescopeFrame(int interactId, bool houseField)
    {
        if (houseField || interactId <= 0) return;
        foreach (var m in Marks)
        {
            if (m.TelescopeId != interactId) continue;
            m.Entity = MinimapIcons.Telescope(true);
            if (m.Clip != null && Host?.Entity != null) Host.Invoke("changeEntityFrame", m.Clip, "enabled");
        }
    }

    /// <summary>UpdateOtherPlayer's tiers (uiminimapentity.cpp:3193-3227), in its order of tests.</summary>
    public enum PlayerRelation { Normal, QuestTarget, PartyChief, Party, Guild, Buddy }

    /// <summary>Another pc's proxy (CProxyGameObject, IsOtherPlayer) as the minimap reads it.</summary>
    public sealed class OtherPlayer
    {
        /// <summary>The proxy's object id, m_proxies' key.</summary>
        public int ObjectId;
        public long CharacterId;
        public string Name = "";
        /// <summary>GetTodayMemo: the user block's motto.</summary>
        public string TodayMemo = "";
        /// <summary>FUN_141028be0(id, GetPortraitPath(), 1): the downloaded picture, else the default image.</summary>
        public string Image = "";
        public Func<Vec3> Position;
        /// <summary>The proxy's m_68: the pc is dead.</summary>
        public Func<bool> Dead = () => false;
        /// <summary>The entity the movie made for it, with its m_state, m_layer and m_visible.</summary>
        public AsObject Clip { get; internal set; }
        public string State { get; internal set; } = "";
        public string Layer { get; internal set; } = "";
        internal bool Visible;
        /// <summary>UIMinimapEntity::OnUserFunction for this pc proxy ("tooltip" -> BuildTooltip with m_text).</summary>
        public Func<object[], object> UserFunction { get; internal set; }
    }

    /// <summary>m_proxies' other pcs by object id, in the order they were added.</summary>
    readonly List<OtherPlayer> others = new();
    public IReadOnlyList<OtherPlayer> Others => others;

    /// <summary>The pc's tier for UpdateOtherPlayer: the party (leader or member), the guild by name, a buddy, else
    /// normal. The nearest quest target (m_460) is the caller's. Null when there is no own pc (GetLocalPlayer()==0):
    /// UpdateOtherPlayer then returns with the proxy's state as it was.</summary>
    public Func<long, string, PlayerRelation?> Relation = (_, _) => PlayerRelation.Normal;

    /// <summary>
    /// vfunc_3 (@0x141a38b90) -> AddProxy (uiminimapentity.cpp:3539) for another pc: nothing before the movie or for a pc
    /// it holds; createPlayer(BuildPlayerData), then a UIMinimapEntityProxy of kind 1: icon "other", shown, m_text the
    /// name, no text or guide, UpdateOtherPlayer's state and layer, then FUN_141a3e7d0.
    /// </summary>
    public void AddOtherPlayer(OtherPlayer p)
    {
        if (p == null) return;
        if (FindOther(p.ObjectId) >= 0) return;
        others.Add(p);
        if (Host?.Entity != null && fieldLoaded) CreateOther(p);
    }

    /// <summary>vfunc_4 (@0x141a38c20) -> RemoveProxy (uiminimapentity.cpp:3632): FUN_141a3f730 (removeEntity(clip, the
    /// "%I64d" character id)), then the proxy leaves m_proxies.</summary>
    public void RemoveOtherPlayer(int objectId)
    {
        int i = FindOther(objectId);
        if (i < 0) return;
        var p = others[i];
        others.RemoveAt(i);
        if (p.Clip != null && Host?.Entity != null) Host.Invoke("removeEntity", p.Clip, CharId(p.CharacterId));
        p.Clip = null;
    }

    int FindOther(int objectId)
    {
        for (int i = 0; i < others.Count; i++)
            if (others[i].ObjectId == objectId) return i;
        return -1;
    }

    static string CharId(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The text tooltip of another player's dot (s_tooltip_todayword of the name and the motto). The text tooltip
    /// draws html, so the two are another player's text shown as typed (<see cref="PlayerText.Escape"/>).</summary>
    internal static string OtherPlayerTip(GameTables tables, OtherPlayer p, bool streamerMode = false) =>
        Ms2.Quest.ClientFormat.Format(tables.Common("s_tooltip_todayword"),
            PlayerText.Escape(Ms2.Formats.Options.StreamerMode.PlayerName(p.Name, false, streamerMode)),
            PlayerText.Escape(Ms2.Formats.Options.StreamerMode.MemoOrAddress(p.TodayMemo, streamerMode)));

    void CreateOther(OtherPlayer p)
    {
        // BuildPlayerData @0x141a3bda0 (uiminimapentity.cpp:2205-2222)
        bool sm = IsStreamerMode;
        string tip = OtherPlayerTip(Model.Tables, p, sm);
        Host.Invoke("createPlayer", Host.Obj(("imgpath", p.Image ?? ""), ("charid", CharId(p.CharacterId)),
            ("tooltipData", Host.Obj(("className", "export_common_tooltip_tooltipText"), ("id", tip), ("align", "bottomLeft"),
                ("onDelay", 300), ("offDelay", 60000)))));
        p.Visible = true;
        UpdateOtherPlayer(p);
        var other = p;
        p.UserFunction ??= a => OnUserFunction(a, () => BuildTooltip(Host.Obj(),
            Ms2.Formats.Options.StreamerMode.PlayerName(other.Name, false, IsStreamerMode)));
        p.Clip = Create("other", p.State, p.Layer,
            Ms2.Formats.Options.StreamerMode.PlayerName(p.Name, false, sm),
            false, false, false, p.Position(), true, userFunction: p.UserFunction);
    }

    /// <summary>
    /// UpdateOtherPlayer @0x141a43440 (uiminimapentity.cpp:3193-3227): the nearest quest target, a party member
    /// (party_chief for the leader), a guild member, a buddy, else normal; "die" while the proxy is dead.
    /// </summary>
    void UpdateOtherPlayer(OtherPlayer p)
    {
        if (Relation(p.CharacterId, p.Name) is not { } relation) return;
        (p.State, p.Layer) = relation switch
        {
            PlayerRelation.QuestTarget => ("quest_target", "quest_target"),
            PlayerRelation.PartyChief => ("party_chief", "party"),
            PlayerRelation.Party => ("party", "party"),
            PlayerRelation.Guild => ("guild", "guild"),
            PlayerRelation.Buddy => ("buddy", "buddy"),
            _ => ("normal", "pc"),
        };
        if (p.Dead()) p.State = "die";
    }

    /// <summary>
    /// Result of UIMinimapDialog::RefreshOtherPlayer's visibility and frame rules (@0x141a41560, uiminimapentity.cpp:3127-3184):
    /// <see cref="Frame"/> is "rank" (with <see cref="RankText"/> "1".."3") or "redteam"/"blueteam", or null when unchanged.
    /// </summary>
    public readonly record struct OtherPlayerVisibilityResult(bool Visible, string Frame = null, string RankText = null);

    /// <summary>Evaluates another player's minimap visibility and optional PvP frame/rank text per refresh.</summary>
    public Func<long, int, OtherPlayerVisibilityResult> OtherPlayerVisibility;

    /// <summary>
    /// UIMinimapDialog::RefreshOtherPlayer (@0x141a41560, uiminimapentity.cpp:3127-3184):
    /// <list type="bullet">
    /// <item>PK field (pkMode != 0): visible only for party members (MyPC::FUN_1415278d0).</item>
    /// <item>Non-PK PvP mode 2 or 5 (one-punch): top 3 ranked players with HasRank show frame "rank" and rank text; others hidden.</item>
    /// <item>Non-PK PvP mode 3: same PvP point shows frame "redteam" (0xc9) or "blueteam"; others hidden.</item>
    /// <item>Non-PK PvP mode 1 or 10: visible when not buff-hidden (PCBase::FUN_141674bc0 == 0).</item>
    /// <item>Non-PK HasPoint: visible on same team (PC::vfunc_116) or when not buff-hidden.</item>
    /// <item>Non-PK Hide and Seek (own team != 0): visible only for party members.</item>
    /// <item>A global session's Mushking Royale field (<paramref name="survivalKind"/>), before all of these: the living squad mates of a
    /// squad field with frame "blueteam", and every living player with "redteam" while the own scan effect runs (<paramref name="scan"/>).</item>
    /// <item>Observer proxy (m_cc == 0x3f, in the global client too: @0x140df2cab): always hidden. A knocked-down player (the global 0x42) is not.</item>
    /// </list>
    /// </summary>
    public static OtherPlayerVisibilityResult EvaluateOtherPlayerVisibility(
        bool hasLocalPlayer, int fieldPkMode, bool isPartyMember, Skills.PvpInfo ownPvp, int ownHideAndSeekTeam,
        bool hasOtherPc, int otherStateId, Skills.PvpInfo otherPvp, bool otherBuffHidden, int otherRank, bool otherHasRank,
        int survivalKind = 0, bool scan = false, bool otherDead = false)
    {
        bool visible = true;
        string frame = null, rankText = null;
        if (hasLocalPlayer)
        {
            if (survivalKind != Skills.SurvivalFieldRules.None)
            {
                bool mate = survivalKind == Skills.SurvivalFieldRules.Squad && isPartyMember;
                visible = !otherDead && (mate || scan);
                if (visible) frame = mate ? "blueteam" : "redteam";
            }
            else if (fieldPkMode != 0)
            {
                visible = isPartyMember;
            }
            else
            {
                if (ownPvp.IsMode2 || ownPvp.IsOnePunchMode)
                {
                    if (hasOtherPc)
                    {
                        visible = false;
                        if (otherRank is > 0 and <= 3 && otherHasRank)
                        {
                            visible = true;
                            frame = "rank";
                            rankText = otherRank switch { 1 => "1", 2 => "2", 3 => "3", _ => null };
                        }
                    }
                }
                else if (ownPvp.IsMode3)
                {
                    if (hasOtherPc)
                    {
                        visible = otherPvp.Point == ownPvp.Point;
                        if (visible) frame = ownPvp.Point == 0xc9 ? "redteam" : "blueteam";
                    }
                }
                else if (ownPvp.IsMode1 || ownPvp.IsMode10)
                {
                    if (hasOtherPc) visible = !otherBuffHidden;
                }
                else if (ownPvp.HasPoint)
                {
                    if (hasOtherPc) visible = otherPvp.PcTeam == ownPvp.PcTeam || !otherBuffHidden;
                }
                if (ownHideAndSeekTeam != 0)
                    visible = isPartyMember;
            }
        }
        if (otherStateId == FieldSightBand.StateObserver)
            visible = false;
        return new OtherPlayerVisibilityResult(visible, frame, rankText);
    }

    /// <summary>
    /// RefreshOtherPlayer @0x141a41560 (uiminimapentity.cpp:3106-3190): UpdateOtherPlayer, and on a state change
    /// changeEntityData(clip, {frame, layer}), whose returned object is the clip from then on; then PK/PvP/HideAndSeek/0x3f
    /// visibility and optional rank/team frame, then shown when the point projects.
    /// </summary>
    void RefreshOtherPlayer(OtherPlayer p)
    {
        if (p.Clip == null) return;
        var state = p.State;
        UpdateOtherPlayer(p);
        if (!string.Equals(state, p.State, StringComparison.Ordinal))
        {
            if (Host.Invoke("changeEntityData", p.Clip, Host.Obj(("frame", p.State), ("layer", p.Layer))) is not AsObject clip) return;
            p.Clip = clip;
        }
        var vis = OtherPlayerVisibility != null ? OtherPlayerVisibility(p.CharacterId, p.ObjectId) : new OtherPlayerVisibilityResult(true);
        bool shown = vis.Visible;
        if (shown)
        {
            if (p.Clip is MinimapMarker mark) { if (vis.Frame != null) (mark.Frame, mark.Rank) = (vis.Frame, vis.RankText ?? mark.Rank); }
            else if (vis.Frame != null) Host.Invoke(p.Clip, "gotoAndStop", vis.Frame);
            if (p.Clip is not MinimapMarker && vis.RankText != null && Host.Child("textField", p.Clip) is { } tf) Host.Set(tf, "text", vis.RankText);
            shown = ProjectClip(p.Position(), p.Clip);
        }
        p.Visible = shown;
        Show(p.Clip, shown);
    }

    /// <summary>The local player: world position, GetPlayerHeading (degrees) and dead (GetCurStateId() == 12).</summary>
    public Func<(Vec3 Pos, float Heading, bool Dead)> LocalPlayer;
    /// <summary>WorldService::FUN_141bc80c0(channel): asks to change channel; false keeps the current one selected.</summary>
    public Func<int, bool> ChangeChannel = _ => false;
    /// <summary>Server extension ChannelLoad: the channel's load percent for the dropdown word, null (the default) keeps the client's label.</summary>
    public Func<int, int?> ChannelLoad = _ => null;
    /// <summary>Server extension ChannelLoad: the player opened the channel list (m_channel's "select" with selected true); the
    /// HUD asks the server for the load, and its answer rebuilds the open list through <see cref="Notify(bool)"/>.</summary>
    public Action ChannelListOpened;

    /// <summary>The field's channel group name (string table 0x17), Notify's last argument; "" when the client country is 2.</summary>
    public string ChannelGroupName = "";

    /// <summary>UIMinimapDialog::Notify @0x141a38b60 (FUN_141a42800): the server event after a DynamicChannel; the movie's buildChannelList(rows, selected, s_word_ch, group).</summary>
    public void Notify() => Notify(keepListOpen: false);

    /// <summary>
    /// <see cref="Notify()"/>; with keepListOpen (a server extension ChannelLoad answer) a channel list the player has open is opened
    /// again after the rebuild, since the movie's buildChannelList closes m_channel first and the answer comes right after the open
    /// that asked for it. The reopen does not ask again.
    /// </summary>
    public void Notify(bool keepListOpen)
    {
        if (Host?.Entity == null) return;
        if (native != null) { native.KeepList(keepListOpen, BuildChannelList); return; }
        var list = keepListOpen ? Host.Get(Host.Entity, "m_channel") as AsObject : null;
        bool wasOpen = list != null && Host.Get(list, "selected") is true;
        BuildChannelList();
        if (!wasOpen || Host.Get(list, "visible") is not true) return;
        reopeningChannelList = true;
        try { Host.Invoke(list, "open"); }
        finally { reopeningChannelList = false; }
    }

    void BuildChannelList()
    {
        var rows = ChannelRows(out int selected);
        Host.Invoke("buildChannelList", rows, selected, ChannelPrefix, Ms2.Formats.Options.StreamerMode.ChannelGroup(ChannelGroupName, IsStreamerMode));
    }

    /// <summary>The channel word drawn before the channel ("s_word_ch"); empty in streamer mode, whose label carries its own.</summary>
    string ChannelPrefix => IsStreamerMode ? "" : Model.Tables.Common("s_word_ch") ?? "";

    /// <summary>The channel rows of the first build (BuildUIData) and of every refresh (BuildChannelList, uiserverlistdialog.cpp):
    /// StringFormat("{0} {1}", GetStringCommon(0x579), id); the number is hidden in streamer mode, the row's id is not drawn.</summary>
    List<object> ChannelRows(out int selected)
    {
        var f = Model.Field;
        bool sm = IsStreamerMode;
        string word = Model.Tables.Common("s_word_ch") ?? "";
        var rows = new List<object>();
        selected = 0;
        foreach (var id in f.Channels)
        {
            string label = Ms2.Formats.Options.StreamerMode.ChannelLabel($"{word} {id}", sm);
            if (id == f.Channel) selected = rows.Count;
            rows.Add(new Dictionary<string, object> { ["id"] = id, ["label"] = label, ["labelDropdown"] = ChannelLoadLabel.Decorate(label, ChannelLoad(id)) });
        }
        return rows;
    }

    public override void OnStreamerModeChanged()
    {
        Notify();
        if (Host?.Entity == null) return;
        if (Model.Field.HouseName.Length > 0) BuildUIData();
        bool sm = IsStreamerMode;
        for (int i = 0; i < others.Count; i++)
        {
            var p = others[i];
            if (p.Clip != null)
            {
                Host.Invoke("removeEntity", p.Clip, CharId(p.CharacterId));
                p.Clip = null;
                CreateOther(p);
            }
        }
    }

    /// <summary>UIMinimapDialog::ApplySelectedChannel @0x141a44ed0: the movie's setSelectedChannel with m_channel.</summary>
    public void ApplySelectedChannel()
    {
        if (Host?.Entity != null) Host.Invoke("setSelectedChannel", Model.Field.Channel);
    }

    public AsObject FieldClip { get; private set; }      // m_clip228
    internal AsObject PlayerClip => playerClip;
    AsObject playerClip, arrow;                          // m_player's clip, m_clip238
    string playerState;
    bool fieldLoaded;                                    // m_1fc
    double viewScale = 1;                                // MinimapViewport m_fScale
    double centerX, centerY, scale = 1;                  // m_208, m_scale (OnUpdateCenter)
    ulong lastRefresh;                                   // m_timer474
    int refreshKind = 1;                                 // m_47c
    bool entitiesInvalid, namedInvalid;                  // m_210, m_211 (InvalidateEntities)
    /// <summary>m_210: the next kind 4 pass refreshes every portal mark.</summary>
    public bool EntitiesInvalid => entitiesInvalid;

    /// <summary>
    /// OnLoadComplete (uiminimapentity.cpp:1104): UIDialog's, then BuildUIData and BuildField; last (:1127-1131), when the
    /// field allows pings, the dialog root's "click" (FUN_1422c2a70, asmovieclip.cpp:236) sends a red ping and its
    /// "rightClick" (FUN_1422c2c30, asmovieclip.cpp:268) a blue one. The client adds them to m_90, which UIDialog::vfunc_41
    /// (uidialog.cpp:930-935) makes from m_30's own value, so it is the same AS object as m_30: the dialog root, which is
    /// Host.Entity. The client loads a movie once per OnLoadComplete; here the listeners are added once per root object,
    /// because each Invoke wraps the delegates anew and AS3 would not see a second add as the same listener.
    /// </summary>
    public override void OnLoadComplete()
    {
        uiInitialized = false;
        base.OnLoadComplete();
        StartForm();
        if (InHomeField)
        {
            Close();                                 // UIMinimapDialog::OnLoadComplete (uiminimapentity.cpp:1107-1110): vfunc_8(0)
            return;
        }
        BuildUIData();
        BuildField();
        UpdatePlayerVisibility();
        FormStarted();
        if (native == null && Host.Get(Host.Entity, "m_channel") is AsObject channelList && !ReferenceEquals(channelListenerOn, channelList))
        {
            channelListenerOn = channelList;
            Host.Invoke(channelList, "addEventListener", "select", channelSelect ??= _ => { OnChannelListSelect(); return null; }, false, 0, false);
        }
        if (PingAllowed && Host.Entity != null && !ReferenceEquals(pingListenersOn, Host.Entity))
        {
            pingListenersOn = Host.Entity;
            Host.Invoke(Host.Entity, "addEventListener", "click", redPing ??= _ => { if (native is not { PinPress: true }) RedPing(); return null; }, false, 0, false);
            Host.Invoke(Host.Entity, "addEventListener", "rightClick", bluePing ??= _ => { BluePing(); return null; }, false, 0, false);
        }
    }

    /// <summary>UpdatePlayerVisibility @0x141a42a70 (uiminimapentity.cpp:2395-2408): visiblePlayers(false) while the own
    /// mount's hidePCInfo is set, else true; OnLoadComplete (:1126) and the riding status event (vfunc_oa0_20, :1695-1698).</summary>
    void UpdatePlayerVisibility() => Host.Invoke(Host.Entity, "visiblePlayers", PlayersVisible = RidingUi.PcInfoShown(Pc.Riding ? Pc.Ridee : null));

    /// <summary>The last visiblePlayers argument UpdatePlayerVisibility sent (for the tests).</summary>
    public bool PlayersVisible { get; private set; } = true;

    /// <summary>
    /// The status events the dialog listens to (UIStatusEventListener):
    /// - riding (vfunc_oa0_20): UpdatePlayerVisibility.
    /// - level (vfunc_oa0_9 @0x141a38a10, uiminimapentity.cpp:1676): with the movie up, m_210 set and the taxi mark re-read
    ///   (<see cref="RefreshTaxi"/>).
    /// - job (vfunc_oa0_7 @0x141a38a70, :1686): with the movie up, m_210 set.
    /// Only m_210 is set, not the whole InvalidateEntities.
    /// </summary>
    public override void OnStatus(StatusEvent e)
    {
        if (e == StatusEvent.Riding) UpdatePlayerVisibility();
        else if (e == StatusEvent.Level || e == StatusEvent.Job)
        {
            if (Host?.Entity == null) return;
            entitiesInvalid = true;
            if (e == StatusEvent.Level) RefreshTaxi();
        }
    }

    /// <summary>The local player's level (MyPC vfunc_78), read on a level change (FUN_141a3a200).</summary>
    public Func<int> PlayerLevel = () => 0;
    /// <summary>Client::Constants TaxiCallBestDriverLevel (+0x2b28), FUN_141b71c00's limit.</summary>
    public int TaxiCallBestDriverLevel = int.MaxValue;

    /// <summary>
    /// FUN_141a3a200 (uiminimapentity.cpp:1918): with the movie up and the taxi mark drawn, best = FUN_141b71c00(level) (the level
    /// reaches TaxiCallBestDriverLevel); the mark's text and icon follow it (s_word_besttaxistation / taxibest, else
    /// s_word_taxistation / taxi) and SetBest; then changeEntityData(clip, {name, mcname}), whose returned object is the clip
    /// from then on.
    /// </summary>
    void RefreshTaxi()
    {
        if (Host?.Entity == null) return;
        foreach (var m in Marks)
        {
            if (!m.IsTaxi) continue;
            if (m.Clip == null) return;
            bool best = PlayerLevel() >= TaxiCallBestDriverLevel;
            m.IsBestTaxi = best;
            m.Entity = m.Entity with { Icon = best ? "taxibest" : "taxi" };
            var data = Host.Obj(("name", MarkTooltipText(m)), ("mcname", m.Entity.Icon));
            if (Host.Invoke("changeEntityData", m.Clip, data) is AsObject clip) m.Clip = clip;
            return;
        }
    }

    Func<object[], object> redPing, bluePing;
    object pingListenersOn;
    Func<object[], object> channelSelect;
    object channelListenerOn;
    bool reopeningChannelList;

    /// <summary>m_channel's "select" (Button.set_selected, also on close): the DropDownMenu's open() sets selected true.</summary>
    void OnChannelListSelect()
    {
        if (reopeningChannelList || Host?.Entity == null) return;
        if (Host.Get(Host.Get(Host.Entity, "m_channel"), "selected") is true) ChannelListOpened?.Invoke();
    }

    // ---- pings ---------------------------------------------------------------------------------------------------------

    /// <summary>IsPingAllowed @0x141a45ce0 (uiminimapentity.cpp:2521): the field data's m_bMinimapPing (&lt;property minimapPing&gt;).</summary>
    public bool PingAllowed;
    /// <summary>The ping send (MinimapPing 0xB1); null = not connected, nothing is sent.</summary>
    public Action<IOutPacket> Send;
    /// <summary>
    /// GetCharacterName @0x141a45d50 (uiminimapentity.cpp:2620): the name of the field pc with that character id
    /// (WorldService::FUN_141bd1530, vfunc_77), else "".
    /// Then the proxies' m_name (:2625-2629, <see cref="PingName"/>).
    /// </summary>
    public Func<long, string> CharacterName = _ => "";

    /// <summary>GetCharacterName @0x141a45d50: <see cref="CharacterName"/>, else the name of the held pc proxy with that
    /// character id, else "".</summary>
    string PingName(long characterId)
    {
        var name = CharacterName(characterId);
        if (!string.IsNullOrEmpty(name)) return name;
        for (int i = 0; i < others.Count; i++)
            if (others[i].CharacterId == characterId) return others[i].Name ?? "";
        return "";
    }
    /// <summary>PlaySystemSound(key, ""); null = no sound player.</summary>
    public Action<string> SystemSound;

    /// <summary>A UIMinimapEntityPing: its clip, userFunction and m_text / m_guideName.</summary>
    sealed class Ping
    {
        public AsObject Clip;
        public string Text = "";
        public int Color;
        public Vec3 Pos;
        public Func<object[], object> UserFunction;
    }

    /// <summary>m_pings: the pings by uid.</summary>
    readonly Dictionary<long, Ping> pings = new();

    /// <summary>The ping with that uid has a clip on the movie; its m_text (the sender's name) when it does.</summary>
    public bool TryGetPing(long uid, out AsObject clip, out string text)
    {
        clip = null; text = null;
        if (!pings.TryGetValue(uid, out var p)) return false;
        clip = p.Clip; text = p.Text;
        return true;
    }

    /// <summary>The ping's userFunction (for tooltip verification in tests).</summary>
    public Func<object[], object> PingUserFunction(long uid) => pings.TryGetValue(uid, out var p) ? p.UserFunction : null;

    public const string RedPingSound = "System_RedPing_01", BluePingSound = "System_BluePing_01";   // :338, :337

    /// <summary>FUN_141a456c0 (uiminimapentity.cpp:2471): GetCursorClientPos, then SendMinimapPing(0). The cursor point is
    /// only read by GetPingPosition's world path, which SendMinimapPing does not take; a click on the movie has the cursor
    /// in the client area.</summary>
    public void RedPing() => SendMinimapPing(0);
    /// <summary>FUN_141a45720 (uiminimapentity.cpp:2481): SendMinimapPing(1).</summary>
    public void BluePing() => SendMinimapPing(1);

    /// <summary>
    /// SendMinimapPing @0x141a45020 (uiminimapentity.cpp:2545-2564): nothing without a local pc, the movie or IsPingAllowed;
    /// then, when the movie's mouseContains() is true and GetPingPosition(true) has the point, MinimapPing 0xB1 with the
    /// pc's character id, the kind and the point.
    /// </summary>
    public void SendMinimapPing(int kind)
    {
        if (LocalPlayer == null || Host?.Entity == null || !PingAllowed) return;
        var contains = Host.Invoke("mouseContains");
        if (contains is true && GetPingPosition(out var pos))
            Send?.Invoke(new MinimapPingRequest(CharacterId, (byte)kind, pos));
    }

    /// <summary>GetPingPosition @0x141a451b0, bLocal true (uiminimapentity.cpp:2641-2653): the movie's getLocal(); when it is
    /// an object, its x and y (z stays 0) and true.</summary>
    bool GetPingPosition(out System.Numerics.Vector3 pos)
    {
        pos = default;
        if (Host.Invoke("getLocal") is not AsObject local) return false;
        if (Host.Get(local, "x") is { } x) pos.X = (float)Num(x);
        if (Host.Get(local, "y") is { } y) pos.Y = (float)Num(y);
        return true;
    }

    /// <summary>
    /// AddPing @0x141a3b130 (uiminimapentity.cpp:2127-2143), from OnMinimapPing: only when IsPingAllowed. A known uid is
    /// updated; a new one is a UIMinimapEntityPing (SetPing @0x141a34f40: icon "ping", layer player, frame red_flag, guide
    /// and text shown, group type 10) made through FUN_141a3e7d0, and once its clip is in, the movie's onTabKeyDown and
    /// onTabKeyUp, then it is kept and updated.
    /// </summary>
    public void AddPing(long uid, int color, Vec3 pos)
    {
        if (!PingAllowed) return;
        if (pings.TryGetValue(uid, out var p)) { UpdatePing(uid, color, p, pos); return; }
        if (Host?.Entity == null) return;
        p = new Ping();
        p.UserFunction = a => OnUserFunction(a, () => BuildTooltip(Host.Obj(), ShownName(p.Text, uid == CharacterId)));
        var clip = Create("ping", "red_flag", "player", "", true, true, false, pos, true, 10, p.UserFunction);
        if (clip == null) return;
        if (native == null)      // the movie shows a new mark's guide arrow only after it was laid out again
        {
            Host.Invoke("onTabKeyDown");
            Host.Invoke("onTabKeyUp");
        }
        p.Clip = clip;
        pings[uid] = p;
        UpdatePing(uid, color, p, pos);
    }

    sealed class StormMarker { public AsObject Clip; public int Radius; public Vec3 Pos; }
    // GMS minimap dialog +0x1d4 (CAtlMap<CStringW, entity>); the restore keeps it per minimap dialog instance (survivalstormfx.cpp:124-135),
    // as this controller is. BuildEntities' RemoveAllEntities does not reach them (they are in no entity container).
    readonly Dictionary<string, StormMarker> stormMarkers = new();

    /// <summary>The storm marker clips by name, for checks.</summary>
    public IReadOnlyCollection<string> StormMarkerNames => stormMarkers.Keys;
    /// <summary>A storm marker's clip, radius and position, for checks.</summary>
    public (AsObject Clip, int Radius, Vec3 Pos)? StormMarkerOf(string name) => stormMarkers.TryGetValue(name, out var m) ? (m.Clip, m.Radius, m.Pos) : null;

    /// <summary>
    /// GMS 0xd5e7f0 (survivalstormfx.cpp:166-182): a storm marker once per name, a UIMinimapEntityStorm (uiminimapentity.cpp:998-1011:
    /// type 9, icon = the name, layer interact, visible, no text or guide) through FUN_141a3e7d0; nothing when the movie is not loaded.
    /// Its clip is shown (vfunc_4(true)), then sized and placed (SetMarker).
    /// </summary>
    public void AddStormMarker(string name, int radius, Vec3 pos)
    {
        if (stormMarkers.ContainsKey(name) || Host?.Entity == null) return;
        var clip = Create(name, "", "interact", "", false, false, false, pos, true, 9);
        if (clip == null) return;
        Show(clip, true);
        var m = new StormMarker { Clip = clip };
        SetStormMarker(m, radius, pos);
        stormMarkers[name] = m;
    }

    /// <summary>GMS 0xd57f90 (survivalstormfx.cpp:185-191): a known marker's new radius and position.</summary>
    public void UpdateStormMarker(string name, int radius, Vec3 pos)
    {
        if (Host != null && stormMarkers.TryGetValue(name, out var m)) SetStormMarker(m, radius, pos);
    }

    /// <summary>GMS 0xd57e60 (survivalstormfx.cpp:194-203): the stored radius (m_id) and position again.</summary>
    public void RefreshStormMarker(string name)
    {
        if (Host != null && stormMarkers.TryGetValue(name, out var m)) SetStormMarker(m, m.Radius, m.Pos);
    }

    /// <summary>GMS 0xd5e910 (survivalstormfx.cpp:206-215): RemoveEntity and the name goes.</summary>
    public void RemoveStormMarker(string name)
    {
        if (!stormMarkers.Remove(name, out var m)) return;
        if (Host != null && m.Clip != null) Host.Invoke("removeEntity", m.Clip, "");
    }

    /// <summary>
    /// GMS 0xd55600 (survivalstormfx.cpp:139-163): the clip's width and height are the radius in minimap units, |p(x, y, 0) -
    /// p(x + r*0.1, y + r*0.1, 0)| * 14.1 (GMS 0xd52d90), 100 when either point does not project; then it goes to the projected
    /// position (ProjectClip), with a viewport.
    /// </summary>
    void SetStormMarker(StormMarker m, int radius, Vec3 pos)
    {
        m.Radius = radius;
        m.Pos = pos;
        if (m.Clip == null) return;
        int size = StormMarkerSize(radius, pos);
        if (m.Clip is MinimapMarker mark) mark.Size = size;
        else Host.Set(m.Clip, "width", (double)size);
        if (m.Clip is not MinimapMarker) Host.Set(m.Clip, "height", (double)size);
        if (Viewport != null) ProjectClip(pos, m.Clip);
    }

    /// <summary>The storm marker's clip size (GMS 0xd55600 / 0xd52d90).</summary>
    public int StormMarkerSize(int radius, Vec3 pos)
    {
        float r = radius * 0.1f;
        if (Viewport == null || !WorldToMinimap(new Vec3(pos.X, pos.Y, 0), out var ax, out var ay)
            || !WorldToMinimap(new Vec3(pos.X + r, pos.Y + r, 0), out var bx, out var by)) return 100;
        float dx = (float)(ax - bx), dy = (float)(ay - by);
        return (int)(MathF.Sqrt(dx * dx + dy * dy) * 14.1f);
    }

    /// <summary>UIMinimapEntityPing::UpdatePing @0x141a35000 (uiminimapentity.cpp): with a clip, color 0 is OnNotice, 1 is
    /// OnAlert, each then SetPositionFloat(x, y) and its sound; m_guideName and m_text become GetCharacterName(uid).</summary>
    void UpdatePing(long uid, int color, Ping p, Vec3 pos)
    {
        if (p.Clip == null) return;
        if (color is 0 or 1)
        {
            (p.Color, p.Pos) = (color, pos);
            if (p.Clip is MinimapMarker mark) (mark.Frame, mark.X, mark.Y) = (color == 0 ? "red_flag" : "blue_flag", (float)pos.X, (float)pos.Y);
            else
            {
                Host.Invoke(p.Clip, color == 0 ? "OnNotice" : "OnAlert");
                Host.Set(p.Clip, "x", (float)pos.X);
                Host.Set(p.Clip, "y", (float)pos.Y);
            }
            SystemSound?.Invoke(color == 0 ? RedPingSound : BluePingSound);
        }
        p.Text = PingName(uid);
    }

    /// <summary>Do not overwrite MinimapDialog.xml during a home-field close or before <see cref="BuildUIData"/>
    /// initializes the movie with saved state; otherwise <see cref="UiController.Close"/> on home-field entry would
    /// clobber saved zoom, mode, and icon filters with uninitialized movie defaults.</summary>
    public override void SaveTransform()
    {
        if (RememberState && (!uiInitialized || InHomeField)) return;
        base.SaveTransform();
    }

    /// <summary>UIMinimapDialog::vfunc_53 (@0x141a37480, uiminimapentity.cpp:1449-1503): reads the movie's getSaveData()
    /// and writes width, height, scale (zoom), bgAlpha, mapAlpha, fullmap, minimize, and iconCheck filters when
    /// <see cref="RememberState"/> is enabled.</summary>
    protected override void SaveSettings(DialogSettings s)
    {
        if (!RememberState || !uiInitialized || InHomeField) return;
        float zoom = SavedScale;
        int width = SavedWidth, height = SavedHeight, bgAlpha = SavedBgAlpha, mapAlpha = SavedMapAlpha;
        bool fullmap = FullMap, minimize = Minimize;
        if (Host?.Entity != null && Host.Invoke("getSaveData") is AsObject save)
        {
            double sc = Num(Host.Get(save, "scale"));
            if (sc > 0 && !double.IsNaN(sc) && !double.IsInfinity(sc)) zoom = (float)sc;
            width = Rt.ToInt32(Host.Get(save, "width"));
            height = Rt.ToInt32(Host.Get(save, "height"));
            bgAlpha = Rt.ToInt32(Host.Get(save, "bgAlpha"));
            mapAlpha = Rt.ToInt32(Host.Get(save, "mapAlpha"));
            fullmap = Rt.ToBoolean(Host.Get(save, "fullmap"));
            minimize = Rt.ToBoolean(Host.Get(save, "minimize"));
        }
        SavedScale = zoom;
        SavedWidth = width;
        SavedHeight = height;
        SavedBgAlpha = bgAlpha;
        SavedMapAlpha = mapAlpha;
        FullMap = fullmap;
        Minimize = minimize;
        s.Set("transform", "width", width);
        s.Set("transform", "height", height);
        s.Set("transform", "scale", zoom);
        s.Set("transform", "bgAlpha", bgAlpha);
        s.Set("transform", "mapAlpha", mapAlpha);
        s.Set("transform", "fullmap", fullmap);
        s.Set("transform", "minimize", minimize);
        foreach (var (layer, _, _) in DefaultShowAttrs)
            s.Set("iconCheck", layer, showAttrs[layer]);
    }

    /// <summary>UIMinimapDialog::vfunc_54 (@0x141a37db0, uiminimapentity.cpp:1506-1549): restores fullmap, minimize, zoom
    /// scale, size, alpha, and iconCheck filters before <see cref="BuildUIData"/> passes them to initData.</summary>
    protected override void LoadSettings(DialogSettings s)
    {
        if (!RememberState) return;
        bool fullmap = FullMap, minimize = Minimize;
        float zoom = SavedScale;
        int width = SavedWidth, height = SavedHeight, bgAlpha = SavedBgAlpha, mapAlpha = SavedMapAlpha;
        s.Get("transform", "fullmap", ref fullmap);
        s.Get("transform", "minimize", ref minimize);
        s.Get("transform", "scale", ref zoom);
        s.Get("transform", "width", ref width);
        s.Get("transform", "height", ref height);
        s.Get("transform", "bgAlpha", ref bgAlpha);
        s.Get("transform", "mapAlpha", ref mapAlpha);
        FullMap = fullmap;
        Minimize = minimize;
        if (zoom > 0f && !float.IsNaN(zoom) && !float.IsInfinity(zoom)) SavedScale = zoom;
        SavedWidth = Math.Max(0, width);
        SavedHeight = Math.Max(0, height);
        SavedBgAlpha = Math.Clamp(bgAlpha, 0, 100);
        SavedMapAlpha = Math.Clamp(mapAlpha, 0, 100);
        if (s.Root.Element("iconCheck") != null)
        {
            foreach (var (layer, _, _) in DefaultShowAttrs)
            {
                int state = showAttrs[layer];
                s.Get("iconCheck", layer, ref state);
                showAttrs[layer] = state;
            }
        }
    }

    /// <summary>The character's options, for an import (<see cref="ReloadAfterImport"/>); null leaves the quest layers as they are.</summary>
    public Func<Ms2.Formats.Options.GameOption.Etc> QuestDisplay;

    /// <summary>With <see cref="RememberState"/> the mode, zoom, size and filters read back go to the movie; the imported quest
    /// display settings go to the quest layers, and the npcs' quest states, which leave a type out that is off, are read again.</summary>
    public override void ReloadAfterImport()
    {
        LoadTransform();
        saveDirty = false;      // a zoom waiting to be saved is the replaced file's
        if (RememberState && uiInitialized && Host?.Entity != null) BuildUIData();
        if (QuestDisplay == null) return;
        questStamp++;
        RefreshQuestIconChecks(QuestDisplay());
    }

    /// <summary>BuildUIData (uiminimapentity.cpp:3456): initData(obj).</summary>
    void BuildUIData()
    {
        bool force = ForceMinimize;
        var f = Model.Field;
        var channels = ChannelRows(out int selected);
        bool saved = RememberState || carries;
        int initW = saved ? SavedWidth : 0;
        int initH = saved ? SavedHeight : 0;
        float initScale = saved ? SavedScale : 1.0f;
        bool initFullMap = FullMap;
        int initBgAlpha = saved ? SavedBgAlpha : 30;
        int initMapAlpha = saved ? SavedMapAlpha : 100;
        initializingUi = true;
        try
        {
            Host.Invoke("initData", Host.Obj(
                ("fieldname", FieldLabel),
                ("minimize", Minimize),
                ("fullmap", FullMap),
                ("forceMinimize", force),
                ("reportVisible", ReportVisible),
                ("width", initW), ("height", initH), ("scale", initScale), ("bgAlpha", initBgAlpha), ("mapAlpha", initMapAlpha),
                ("showentity", ShowEntities()),
                ("channel", channels),
                ("selectedchannel", selected),
                ("channelprefix", ChannelPrefix),
                ("channelgroup", ""),
                ("mapAlphaPrefix", Model.Tables.Common("s_word_minimap_alpha") ?? ""),
                ("bgAlphaPrefix", Model.Tables.Common("s_word_mapbg_alpha") ?? "")));
        }
        finally { initializingUi = false; }
        uiInitialized = true;
        maxPanel = Host.Child("m_maxpanel") as AsObject;     // m_maxPanel = GetChild("m_maxpanel") (uiminimapentity.cpp:3471)
        guideTimer = null;
        AttachWheelZoomAfterInit(initScale, initFullMap);
    }

    /// <summary>BuildShowAttributes' default entries (uiminimapentity.cpp:2190-2198): layer, default state, textKey.</summary>
    static readonly (string Layer, int State, string TextKey)[] DefaultShowAttrs =
    {
        ("shop", 1, "$s_minimap_shop"),
        ("friendly", 0, "$s_minimap_friendly_npc"),
        ("taming_pet", 1, "$s_minimap_taming_pet"),
        ("portal", 1, "$s_minimap_portal"),
        ("buddy", 1, "$s_minimap_buddy"),
        ("pc", 1, "$s_minimap_other_pc"),
        ("text", 1, "$s_minimap_text"),
    };

    /// <summary>m_showAttrs (uiminimapentity.cpp:2190-2198, :1264-1273): layer -> checked state (0/1).</summary>
    readonly Dictionary<string, int> showAttrs = InitShowAttrs();

    static Dictionary<string, int> InitShowAttrs()
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (layer, state, _) in DefaultShowAttrs) d[layer] = state;
        return d;
    }

    /// <summary>Current checked state (0/1) of a minimap icon filter layer in m_showAttrs, or -1 if unknown.</summary>
    public int IconFilterState(string layer) => layer != null && showAttrs.TryGetValue(layer, out int s) ? s : -1;

    /// <summary>
    /// m_showAttrs as BuildUIData sends it (uiminimapentity.cpp:3500-3516): the layers the icon options toggle, with
    /// BuildShowAttributes' default state and textKey (the friendly npc layer starts off).
    /// </summary>
    List<object> ShowEntities()
    {
        var l = new List<object>();
        int order = 0;
        foreach (var (layer, _, textKey) in DefaultShowAttrs)
            l.Add(new Dictionary<string, object> { ["layer"] = layer, ["state"] = showAttrs[layer], ["textKey"] = textKey, ["displayOrder"] = order++, ["iconSuffix"] = layer });
        return l;
    }

    /// <summary>m_1fa: when set, OnPopupMenu does nothing (uiminimapentity.cpp:1283).</summary>
    public bool PopupDisabled;
    /// <summary>Whether the house report button is visible in BuildUIData (uiminimapentity.cpp:3467-3470: owner != 0 &amp;&amp; owner != ownAccountId).</summary>
    public bool ReportVisible;
    /// <summary>UIMinimapDialog::BuildUIData (uiminimapentity.cpp:3468-3470) &amp; OnReport (uicommon.cpp:312-315): a plot is
    /// reportable when its owner account id is non-zero and differs from the local account id.</summary>
    public static bool IsPlotReportable(long ownerAccountId, long ownAccountId) => ownerAccountId != 0 && ownerAccountId != ownAccountId;

    /// <summary>Updates <see cref="ReportVisible"/> and re-runs <see cref="BuildUIData"/> when the movie is loaded so the
    /// house report button reflects a late LoadUgcMap / UgcMapHomeSet update.</summary>
    public void SetReportVisible(bool visible) => SetHouse(Model.Field.HouseName, visible);

    /// <summary>The house of the field, its name and its report button, when it comes after the window (a late LoadUgcMap).</summary>
    public void SetHouse(string name, bool reportVisible)
    {
        name ??= "";
        if (ReportVisible == reportVisible && Model.Field.HouseName == name) return;
        (ReportVisible, Model.Field.HouseName) = (reportVisible, name);
        if (Host?.Entity != null) BuildUIData();
    }

    /// <summary>The name over the map: the house's, else the map's (CubeMapInformationService::FUN_1410c3330). A house is named by
    /// a player, so streamer mode shows the map's name.</summary>
    string FieldLabel => !IsStreamerMode && Model.Field.HouseName is { Length: > 0 } house ? house : Model.Field.Name;
    /// <summary>OnToggleMode (uiminimapentity.cpp:1239-1245, FUN_141a458d0 -> vfunc_63): fired after Minimize changes.</summary>
    public event Action<bool> ToggleModeChanged;
    /// <summary>OnCheckIcon (uiminimapentity.cpp:1264-1273): fired after a known m_showAttrs entry changes.</summary>
    public event Action<string, bool> IconFilterChanged;
    /// <summary>OnMorePlayers (uiminimapentity.cpp:1256-1263): sets CommunityDialog (0x4e4d) tab 0 when closed and toggles it.</summary>
    public event Action MorePlayers;
    /// <summary>OnPopupMenu (uiminimapentity.cpp:1282-1292, ShowPlayerMenu @0x141a45790 :2589-2600): (x, y, characterId).</summary>
    public event Action<float, float, long> PopupMenu;
    /// <summary>OnReport (uiminimapentity.cpp:1301-1302, uicommon.cpp:310-328): returns true when plot-owner report opened.</summary>
    public Func<bool> Report;

    /// <summary>BuildField (uiminimapentity.cpp:2697): removeField, then createFieldEntity(0, image name).</summary>
    void BuildField()
    {
        Host.Invoke("removeField");
        fieldLoaded = false;
        if (string.IsNullOrEmpty(ImageName)) return;
        FieldClip = Host.Invoke("createFieldEntity", 0, ImageName) as AsObject;
    }

    /// <summary>
    /// MinimapViewport::WorldToMinimap (minimapviewport.cpp FUN_141486450 / ProjectPoint): the point on the field image in
    /// its loaded pixels; false outside the minimap camera's view.
    /// </summary>
    MinimapInfo axesOf;
    Vec3 axesRot, axesRight, axesUp;

    bool WorldToMinimap(Vec3 p, out double x, out double y)
    {
        x = y = 0;
        if (Viewport is not { } v) return false;
        // the camera's axes, kept while the viewport and its rotation stay: Axes() builds its matrices as arrays
        if (!ReferenceEquals(v, axesOf) || v.CamRotDeg.X != axesRot.X || v.CamRotDeg.Y != axesRot.Y || v.CamRotDeg.Z != axesRot.Z)
        {
            (axesRight, _, axesUp) = v.Axes();
            (axesOf, axesRot) = (v, v.CamRotDeg);
        }
        var (right, up) = (axesRight, axesUp);
        var d = new Vec3(p.X - v.CamPos.X, p.Y - v.CamPos.Y, p.Z - v.CamPos.Z);
        double fx = (right.X * d.X + right.Y * d.Y + right.Z * d.Z - v.FrLeft) / (v.FrRight - v.FrLeft);
        double fy = (up.X * d.X + up.Y * d.Y + up.Z * d.Z - v.FrBottom) / (v.FrTop - v.FrBottom);
        if (fx < 0 || fx > 1 || fy < 0 || fy > 1) return false;
        x = (fx * (v.ScrRight - v.ScrLeft) - v.ImgLeft) * viewScale;
        y = ((1 - fy) * (v.ScrBottom - v.ScrTop) - v.ImgTop) * viewScale;
        return true;
    }

    /// <summary>MinimapViewport::InitFromFieldMinimap(nScale): m_fScale = nScale / the image rectangle's width.</summary>
    void InitViewport(int width)
    {
        viewScale = 1;
        if (Viewport is { } v && v.ImgRight - v.ImgLeft > 0 && width > 0) viewScale = width / (v.ImgRight - v.ImgLeft);
    }

    /// <summary>
    /// BuildEntities (uiminimapentity.cpp:2900): every mark through FUN_141a3e7d0 (createEntity with BuildData), the local
    /// player's entity first (AddProxy's IsSelf, with createPlayer for the player row), then buildPlayers.
    /// </summary>
    void BuildEntities()
    {
        // RemoveAllEntities: removeEntity for each entity the dialog made
        if (playerClip != null) Host.Invoke("removeEntity", playerClip);
        foreach (var m in Marks) if (m.Clip != null) { Host.Invoke("removeEntity", m.Clip); m.Clip = null; }
        RemovePins();
        ClearBuddyHomes();
        RemoveReturn();
        // RemoveProxyEntities: FUN_141a3f730 with the proxy, so a pc's clip goes with its character id
        foreach (var o in others) if (o.Clip != null) { Host.Invoke("removeEntity", o.Clip, CharId(o.CharacterId)); o.Clip = null; }
        // RemovePingEntities @0x141a47190 (FUN_141a3f730: removeEntity(clip, "")), then ClearEntityContainers' m_pings.RemoveAll
        foreach (var p in pings.Values) if (p.Clip != null) Host.Invoke("removeEntity", p.Clip, "");
        pings.Clear();
        // the npc proxies (FUN_141a3f730: no character id) and RemoveNamedEntities ("")
        RemoveNpcAndNamedEntities();
        playerClip = arrow = null;
        playerState = "idle";
        if (LocalPlayer != null)
        {
            // AddProxy (uiminimapentity.cpp:3539): createPlayer(BuildPlayerData), then the entity: player / layer player / idle
            Host.Invoke("createPlayer", Host.Obj(("imgpath", PlayerImage ?? ""), ("charid", CharacterId.ToString())));
            var pos = LocalPlayer().Pos;
            playerClip = Create("player", playerState, "player", "", false, false, false, pos, true);
        }
        // the proxies without a portal (WorldService's CAtlMap order; here the order they were added), before the portals
        foreach (var o in others) CreateOther(o);
        foreach (var n in npcs) CreateNpc(n);
        foreach (var p in pets) CreatePet(p);
        // the portals' indoor destinations are listed, then the friends' homes (BuildBuddyHomes), then each portal is made again
        // from its state now (AddProxy -> UpdatePortal(true)), so its icon sees the homes
        ListPortalHomes();
        BuildBuddyHomes();
        foreach (var m in Marks)
        {
            if (m.Remade?.Invoke() is { } now) m.Entity = now;
            if (m.HasPortal && m.PortalDest?.Invoke() > 0 && m.FromPortal?.Invoke() is { } e) { m.Entity = e; m.Visible = e.Visible; }
            CreateMark(m);
        }
        BuildReturn();      // after the taxi (BuildTaxi, BuildTelescope, BuildReturn); its own layer, so the order is not drawn
        BuildNamed();
        BuildPins();        // ours
        Host.Invoke("buildPlayers");
        CarryPings();
    }

    /// <summary>UIMinimapEntity::GetText (@0x141a32500, uiminimapentity.cpp:546-559), UIMinimapEntityProxy::vfunc_5 (:718),
    /// UIMinimapEntityTaxi::GetText (@0x141a34c30, :991-995), UIMinimapEntityMapObject::GetText (@0x141a34700, :943-951).</summary>
    string MarkTooltipText(Mark m)
    {
        if (m.IsTaxi)
            return Model.Tables.Common(m.IsBestTaxi ? "s_word_besttaxistation" : "s_word_taxistation") ?? "";
        if (m.TooltipFunc != null) return m.TooltipFunc() ?? "";
        if (m == home)      // type 4: FormatStringId(0x70f, GetHomeAddress())
            return Ms2.Quest.ClientFormat.Format(Model.Tables.Common("s_worldmap_tooltip_myhome") ?? "", ShownAddress(HomeAddress()));
        if (!string.IsNullOrEmpty(m.TooltipText))
            return m.TooltipText;
        if (m.HasPortal)
            return PortalText(m);
        return "";
    }

    /// <summary>A mark's entity made (AddProxy's FUN_141a3e7d0), with OnUserFunction for tooltip and portal click.</summary>
    void CreateMark(Mark m)
    {
        m.Visible = m.Entity.Visible;
        var mark = m;
        mark.UserFunction = a => OnUserFunction(a, () => BuildTooltip(Host.Obj(), MarkTooltipText(mark)), mark.HasPortal ? () => ClickMark(mark) : null);
        m.Clip = Create(m.Entity.Icon, m.Entity.Frame, m.Entity.Layer, m.Entity.Label ?? "", !string.IsNullOrEmpty(m.Entity.Label),
            m.ShowGuide && m.Visible, m.Entity.InFieldNpc, m.Position(), m.Visible, m.GroupType, userFunction: mark.UserFunction, guideName: m.Entity.Guide ?? "");
    }

    /// <summary>
    /// A portal's proxy added (WorldService::RegisterPortal's AddProxyObject, whose ShowNotice is the dialog's vfunc_3 ->
    /// AddProxy, uiminimapentity.cpp:3539-3590): a portal id already marked is skipped; the mark goes after the other portals
    /// (BuildEntities' order on the next build) and, once the field image is in, its entity is made at once.
    /// </summary>
    public void AddPortal(Mark m)
    {
        if (m == null || !m.HasPortal || FindPortal(m.PortalId) >= 0) return;
        int at = 0;
        for (int i = 0; i < Marks.Count; i++) if (Marks[i].HasPortal) at = i + 1;
        Marks.Insert(at, m);
        if (Host?.Entity != null && fieldLoaded) CreateMark(m);
    }

    /// <summary>A portal's proxy removed (RemoveFieldObject's RemoveProxyObject, HideNotice -> vfunc_4 -> RemoveProxy,
    /// uiminimapentity.cpp:3632): removeEntity(clip, "") (no character id), then the mark goes.</summary>
    public void RemovePortal(int portalId)
    {
        int i = FindPortal(portalId);
        if (i < 0) return;
        var m = Marks[i];
        Marks.RemoveAt(i);
        if (m.Clip != null && Host?.Entity != null) Host.Invoke("removeEntity", m.Clip, "");
        m.Clip = null;
    }

    int FindPortal(int portalId)
    {
        for (int i = 0; i < Marks.Count; i++)
            if (Marks[i].HasPortal && Marks[i].PortalId == portalId) return i;
        return -1;
    }

    /// <summary>
    /// FUN_141a3e7d0 (uiminimapentity.cpp:3590): createEntity with UIMinimapEntity::BuildData (uiminimapentity.cpp:373): the
    /// icon, frame, layer, label and guide, and x / y from WorldToMinimap, visible only when the point projects.
    /// </summary>
    AsObject Create(string icon, string frame, string layer, string text, bool showText, bool showGuide, bool inFieldNpc, Vec3 pos, bool visible,
        int groupType = 1, Func<object[], object> userFunction = null, string guideName = "")
    {
        if (string.IsNullOrEmpty(icon)) return null;
        return Host.Invoke("createEntity", Data(icon, frame, layer, text, showText, showGuide, inFieldNpc, pos, visible, groupType, userFunction, guideName)) as AsObject;
    }

    /// <summary>UIMinimapEntity::BuildData (uiminimapentity.cpp:373).</summary>
    AsObject Data(string icon, string frame, string layer, string text, bool showText, bool showGuide, bool inFieldNpc, Vec3 pos, bool visible,
        int groupType, Func<object[], object> userFunction, string guideName = "")
    {
        bool inView = WorldToMinimap(pos, out var x, out var y);
        var data = Host.Obj(("mcname", icon ?? ""), ("frame", frame ?? ""), ("layer", layer ?? ""), ("showtext", showText),
            ("showguide", showGuide), ("name", text), ("guideName", guideName ?? ""), ("inFieldNpc", inFieldNpc), ("groupType", groupType),
            ("x", (float)x), ("y", (float)y), ("visible", inView && visible));
        if (userFunction != null) Host.Set(data, "userFunction", userFunction);
        return data;
    }

    /// <summary>
    /// InvalidateEntities (uiminimapentity.cpp:2078): m_210, m_211 and m_212 set, so the next kind-4 refresh redraws every
    /// portal (RefreshPortal), the next refresh the named objects (RefreshNamed) and its tail the overlap pass.
    /// </summary>
    public void InvalidateEntities() => entitiesInvalid = namedInvalid = overlapInvalid = true;

    /// <summary>
    /// RefreshQuestIconChecks (@0x141a3add0, uiminimapentity.cpp:2100-2124), from the quest log's onOkSetting with the minimap
    /// open: m_maxpanel.checkIcons shows or hides the layers of the epic, world and repeatable quest marks by the display
    /// options, and m_210 is set. The npcs keep the quest state they have until the next quest event.
    /// </summary>
    public void RefreshQuestIconChecks(Ms2.Formats.Options.GameOption.Etc options)
    {
        if (maxPanel == null || options == null || IsClosed) return;
        static Dictionary<string, object> Check(string layer, bool on) => new() { ["layer"] = layer, ["check"] = on };
        Host.Invoke(maxPanel, "checkIcons", (object)new object[]
        {
            Check("quest_epic", options.DisplayEpicQuest),
            Check("quest_world", options.DisplayWorldQuestV2),
            Check("quest_repeat", options.DisplayRepeatQuest),
        });
        entitiesInvalid = true;
    }

    /// <summary>
    /// UIQuestEventListener vfunc_o178_1 / _2 / _3 / _5 (@0x141a38cb0, @0x141a38de0, @0x141a38f10, @0x141a390c0,
    /// uiminimapentity.cpp:1737-1789): a quest taken, rewarded, updated or given up (types 3, 4, 5, 7 and 10 go to other
    /// slots for the first three): when the dialog is open and the quest has data, InvalidateEntities.
    /// </summary>
    public void OnQuestEvent(bool hasData)
    {
        questStamp++;      // m_978: the npcs' quest states are read again
        if (IsClosed) return;
        if (hasData) InvalidateEntities();
    }

    /// <summary>vfunc_o178_7 @0x141a39060: a quest result; when the dialog is open, InvalidateEntities.</summary>
    public void OnQuestResult()
    {
        questStamp++;
        if (IsClosed) return;
        InvalidateEntities();
    }

    /// <summary>
    /// RefreshPortal @0x141a407c0 (uiminimapentity.cpp:3017): when the entities are invalid or the clip's visible is not the
    /// portal's FUN_14169d1d0, UpdatePortal(false); when that moved the entity's visible, icon or state, changeEntityData(clip,
    /// BuildData), whose returned object is the clip from then on, shown by the entity's visible.
    /// </summary>
    void RefreshPortal(Mark m)
    {
        if (Host?.Entity == null || m.Clip == null || !m.HasPortal || m.PortalVisible == null || m.FromPortal == null) return;
        if (!entitiesInvalid && ClipVisible(m.Clip) == m.PortalVisible()) return;
        int inputs = m.PortalInputs?.Invoke() ?? 0;
        if (!entitiesInvalid && m.PortalInputs != null && m.PortalSeenSet && m.PortalSeen == inputs) return;
        m.PortalSeen = inputs;
        m.PortalSeenSet = true;
        var was = m.Entity;
        bool wasVisible = m.Visible;
        if (m.FromPortal() is not { } e) return;
        m.Entity = e;
        m.Visible = e.Visible;
        if (wasVisible == m.Visible && string.Equals(was?.Icon, e.Icon, StringComparison.Ordinal) && string.Equals(was?.Frame, e.Frame, StringComparison.Ordinal) && string.Equals(was?.Guide, e.Guide, StringComparison.Ordinal))
            return;
        var data = Data(e.Icon, e.Frame, e.Layer, e.Label ?? "", !string.IsNullOrEmpty(e.Label), m.ShowGuide && m.Visible, e.InFieldNpc,
            m.Position(), m.Visible, 1, m.UserFunction, e.Guide ?? "");
        if (Host.Invoke("changeEntityData", m.Clip, data) is not AsObject clip) return;
        Show(clip, m.Visible);
        m.Clip = clip;
    }

    bool ClipVisible(AsObject clip) => clip is MinimapMarker m ? m.Visible : clip is Ms2.Avm2.Flash.AsDisplayObject d ? d.visible : Rt.ToBoolean(Host.Get(clip, "visible"));

    /// <summary>
    /// vfunc_15 (uiminimapentity.cpp:1173): once the field image is in and the dialog is not minimized, every 60 ms
    /// (m_timer474.Check(60)): RefreshLocalPlayer, then each proxy of the turn's kind (m_47c 1..4: pc, npc, pet, portal)
    /// through RefreshProxy and every other one through UpdateProxyPosition; then m_210 cleared after a portal turn, m_211
    /// through RefreshNamed and the overlap pass (FUN_141a42bb0). Call each frame with the time in ms.
    /// </summary>
    public void Process(ulong nowMs)
    {
        native?.Advance(nowMs);
        if (saveDirty)
        {
            saveDirty = false;
            if (RememberState) SaveTransform();
        }
        if (!fieldLoaded || Minimize && native is not { View: not null }) return;     // a view from outside shows a minimized map too
        if (lastRefresh != 0 && nowMs - lastRefresh < 60) return;
        lastRefresh = nowMs;
        if (guideTimer == null) WatchGuideTimer();
        RefreshLocalPlayer();
        // m_47c (1..4): the proxies of that kind are refreshed (RefreshProxy), the others only moved (UpdateProxyPosition);
        // kind 1 is another pc
        for (int i = 0; i < others.Count; i++)
        {
            var o = others[i];
            if (refreshKind == 1) RefreshOtherPlayer(o);
            else if (o.Visible && o.Clip != null && !ProjectClip(o.Position(), o.Clip)) { o.Visible = false; Show(o.Clip, false); }
        }
        for (int i = 0; i < npcs.Count; i++)
        {
            // kind 2 is an npc (RefreshProxy -> RefreshNpc)
            var n = npcs[i];
            if (!n.Kept) continue;
            if (refreshKind == 2) RefreshNpc(n);
            else if (n.Visible && !ProjectClip(n.Position(), n.Clip)) { n.Visible = false; Show(n.Clip, false); }
        }
        for (int i = 0; i < pets.Count; i++)
        {
            // kind 3 is a pet (RefreshProxy -> RefreshPet)
            var p = pets[i];
            if (p.Clip == null) continue;
            if (refreshKind == 3) RefreshPet(p);
            else if (p.Visible && !ProjectClip(p.Position(), p.Clip)) { p.Visible = false; Show(p.Clip, false); }
        }
        foreach (var m in Marks)
        {
            // kind 4 is a portal (RefreshProxy -> RefreshPortal); UpdateProxyPosition returns for one
            if (m.HasPortal) { if (refreshKind == 4) RefreshPortal(m); continue; }
            // UpdateProxyPosition (uiminimapentity.cpp:2963): a shown entity that no longer projects is hidden
            if (!m.Moves || !m.Visible || m.Clip == null) continue;
            if (!ProjectClip(m.Position(), m.Clip)) { m.Visible = false; Show(m.Clip, false); }
        }
        if (entitiesInvalid && refreshKind == 4) entitiesInvalid = false;
        if (++refreshKind >= 5) refreshKind = 1;
        if (namedInvalid) { namedInvalid = false; RefreshNamed(); }
        Overlap();
    }

    static readonly Name GuideTimerName = Name.Public("m_timer");
    Ms2.Avm2.Flash.AsTimer guideTimer;

    /// <summary>
    /// The panel's own 80 ms timer places the edge guides and the names again each time, moved or not: its fires that would
    /// repeat the last result are not sent (<see cref="MinimapGuideInputs"/>). The panel makes the timer once, at its first
    /// name (MinimapDialogMax.initTimer), and keeps it.
    /// </summary>
    void WatchGuideTimer()
    {
        if (maxPanel is not Ms2.Avm2.Flash.AsDisplayObject panel || Host.RT.GetProperty(panel, GuideTimerName) is not Ms2.Avm2.Flash.AsTimer t) return;
        t.Inputs = new MinimapGuideInputs(panel);
        guideTimer = t;
    }

    /// <summary>ProjectClip (uiminimapentity.cpp:2424): shown at the projected point; false when it does not project.</summary>
    bool ProjectClip(Vec3 pos, AsObject clip)
    {
        if (clip == null || !WorldToMinimap(pos, out var x, out var y)) return false;
        Place(clip, (float)x, (float)y);
        return true;
    }

    /// <summary>Shown at (x, y). On DisplayObject's own visible / x / y when the clip is one (the entity classes do not
    /// override them): Host.Set boxes each value and makes a closure, and this runs for every proxy each 60 ms.</summary>
    void Place(AsObject clip, float x, float y)
    {
        if (clip is MinimapMarker m) { (m.Visible, m.X, m.Y) = (true, x, y); return; }
        if (clip is MinimapPicture p) { p.Place(x, y); return; }
        if (clip is Ms2.Avm2.Flash.AsDisplayObject d) { d.visible = true; d.x = x; d.y = y; return; }
        Host.SetVisible(clip, true);
        Host.Set(clip, "x", x);
        Host.Set(clip, "y", y);
    }

    /// <summary>The clip's vfunc_3 / vfunc_4 (SetDisplayInfo visible), on DisplayObject's own field when it is one.</summary>
    void Show(AsObject clip, bool visible)
    {
        if (clip is MinimapMarker m) m.Visible = visible;
        else if (clip is Ms2.Avm2.Flash.AsDisplayObject d) d.visible = visible;
        else Host.SetVisible(clip, visible);
    }

    /// <summary>
    /// RefreshLocalPlayer (uiminimapentity.cpp:2978): the player's entity at its projected point, and (player-centred mode)
    /// the field clip at m_208 - point * m_scale; frame die / idle, where the clip stops (ASMovieClip::vfunc_15 @0x1422c2290
    /// is GotoAndStop, asmovieclip.cpp:125-128: played, the die frames run on into idle); m_arrow shown while alive, turned to
    /// GetPlayerHeading.
    /// </summary>
    void RefreshLocalPlayer()
    {
        if (playerClip == null || LocalPlayer == null) return;
        var (pos, heading, dead) = LocalPlayer();
        double x = 0, y = 0;
        if (WorldToMinimap(pos, out x, out y)) Place(playerClip, (float)x, (float)y);
        if (!FullMap && FieldClip != null) Place(FieldClip, (float)(centerX - (float)x * scale), (float)(centerY - (float)y * scale));
        string state = dead ? "die" : "idle";
        if (playerClip is MinimapMarker me)
        {
            (playerState, me.Frame, me.Alive) = (state, state, !dead);
            if (!dead) me.Turn = heading;
            return;
        }
        if (state != playerState) { playerState = state; Host.Invoke(playerClip, "gotoAndStop", state); }
        arrow ??= Host.Get(playerClip, "m_arrow") as AsObject;
        if (arrow != null)
        {
            Show(arrow, !dead);
            if (!dead && arrow is Ms2.Avm2.Flash.AsDisplayObject a) a.rotation = heading;
            else if (!dead) Host.Set(arrow, "rotation", heading);
        }
    }

    /// <summary>vfunc_28 (uiminimapentity.cpp:1235): the movie's calls.</summary>
    /// <summary>
    /// vfunc_49 @0x141a37150 (uiminimapentity.cpp:1397): "m_fieldname" gets s_minimap_tooltip_field_info with the map's name
    /// (string table 3) and m_nMapLevel, plus "\n" and CFishingManager::GetSpotDescription for a fishing spot (the player's
    /// fishing mastery against the spot's); a text tooltip with onDelay 300, offDelay 60000, align 7.
    /// No field data = no tooltip.
    /// </summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (Rt.ToString(args.ElementAtOrDefault(0)) != "m_fieldname") return null;
        if (Model.Field.MapLevel is not int level) return null;
        var tip = new AsTooltip();
        tip["tooltip"] = "export_common_tooltip_tooltipText";
        tip["onDelay"] = 300;
        tip["offDelay"] = 60000;
        tip.SetTooltipAlign(7);
        var text = Ms2.Quest.ClientFormat.Format(Model.Tables.Common("s_minimap_tooltip_field_info"), Model.Field.Name, (uint)level);
        var extra = Model.Tables.Fishing.Description(Model.Field.MapId, Pc.FishingMastery, Model.Tables.Common);
        if (extra.Length > 0) text += "\n" + extra;
        tip["text"] = text;
        return tip;
    }

    /// <summary>UIMinimapDialog::vfunc_28 (@0x141a366d0, uiminimapentity.cpp:1235-1318): every method name matches case-insensitively (_stricmp).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (Is(name, "onFieldLoadComplete"))
        {
            // InitFromFieldMinimap(clip.GetWidthCeil()); m_1fc = true; BuildEntities (uiminimapentity.cpp:1306)
            if (args.Length > 0 && args[0] is AsObject clip)
            {
                InitViewport((int)Math.Ceiling(clip is MinimapPicture p ? p.Width : Num(Host.Get(clip, "width"))));
                fieldLoaded = true;
                BuildEntities();
            }
            return true;
        }
        if (Is(name, "OnUpdateCenter"))
        {
            // m_208.x, m_208.y, m_scale (uiminimapentity.cpp:1293)
            if (args.Length >= 3) { centerX = (float)Num(args[0]); centerY = (float)Num(args[1]); scale = (float)Num(args[2]); }
            return true;
        }
        if (Is(name, "OnChangeMode"))
        {
            if (args.Length > 0)
            {
                FullMap = Rt.ToBoolean(args[0]);
                overlapInvalid = true;
                if (RememberState && !initializingUi) saveDirty = true;
            }     // m_fullmap, m_212 (:1246)
            return true;
        }
        if (Is(name, "OnWheelStepChange"))
        {
            overlapInvalid = true;
            if (RememberState && !initializingUi) saveDirty = true;
            return true;
        }     // m_212 (:1303)
        if (Is(name, "OnWorldMap")) { DismissToggledTab(); WorldMap?.Invoke(); return true; }      // ToggleDialog(0x4e42) (uiminimapentity.cpp:1252)
        if (Is(name, "OnChangeChannel"))
        {
            // PopInt; WorldService::FUN_141bc80c0(channel) false: ApplySelectedChannel (uiminimapentity.cpp:1274)
            if (args.Length > 0 && !ChangeChannel(Rt.ToInt32(args[0]))) ApplySelectedChannel();
            return true;
        }
        if (Is(name, "OnToggleMode"))
        {
            // uiminimapentity.cpp:1239-1245 -> FUN_141a458d0 (:2491-2494) -> UIDialog::vfunc_63(bEnabled)
            if (args.Length > 0)
            {
                Minimize = Rt.ToBoolean(args[0]);
                if (Minimize) DismissToggledTab();
                ToggleModeChanged?.Invoke(Minimize);
                if (RememberState && !initializingUi) SaveTransform();
            }
            return true;
        }
        if (Is(name, "OnCheckIcon"))
        {
            // uiminimapentity.cpp:1264-1273: lookup layer in m_showAttrs and store checked state (0/1)
            if (args.Length >= 2)
            {
                string layer = Rt.ToString(args[0]);
                bool on = Rt.ToBoolean(args[1]);
                if (showAttrs.ContainsKey(layer))
                {
                    showAttrs[layer] = on ? 1 : 0;
                    IconFilterChanged?.Invoke(layer, on);
                    if (RememberState) SaveTransform();
                }
            }
            return true;
        }
        if (Is(name, "OnMorePlayers"))
        {
            // uiminimapentity.cpp:1255-1263: SetTab(0) when 0x4e4d closed, then ToggleDialog(0x4e4d)
            DismissToggledTab();
            MorePlayers?.Invoke();
            return true;
        }
        if (Is(name, "OnPopupMenu"))
        {
            // uiminimapentity.cpp:1282-1292 -> ShowPlayerMenu(x, y, _atoi64(id)) when !m_1fa
            if (!PopupDisabled && args.Length >= 3
                && long.TryParse(Rt.ToString(args[2]), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long charId))
                PopupMenu?.Invoke((float)Num(args[0]), (float)Num(args[1]), charId);
            return true;
        }
        if (Is(name, "OnReport"))
            // uiminimapentity.cpp:1301-1302 -> OnReport() (uicommon.cpp:310-328)
            return Report?.Invoke() ?? false;
        return false;
    }

    static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    static double Num(object o) => o switch { double d => d, int i => i, float f => f, uint u => u, _ => 0 };
}
