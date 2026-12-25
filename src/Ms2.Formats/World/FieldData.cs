using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>
/// The camera and bloom parts of a field's entry in Xml.m2d : table/fielddata.xml (its selected &lt;environment&gt;).
/// Unset values keep the client's defaults (CFieldDataCli / CFieldData constructors).
/// </summary>
public sealed class FieldCamera
{
    public float Distance = 1100f;              // <camera distance>: the farthest zoom
    public float HAngleDeg = 45f;               // <camera hangle>: fixed yaw; the eye sits at hangle + 180 about the target
    public float VAngleDeg = 30f;               // <camera vangle>: angle from the up axis at the farthest zoom
    public float ZoomOutHeightOffset = 60f;     // target height above the player at the farthest zoom
    public float ZoomInHeightOffset = 95f;      // ... at the nearest zoom
    public float FovDeg = 40f;                  // <fov value>: vertical field of view
    /// <summary>&lt;camera useFileSetting&gt; (CFieldDataCli m_bUseFileSetting +0x24c, default false, fielddatacli.cpp:266): the
    /// field loads its camera from Xml camera/map/%08d.xml (CCameraMgr LoadMapCamera @0x140aebb30, camera.cpp:1859-1899).</summary>
    public bool UseFileSetting;
}

/// <summary>The &lt;hdr&gt; bloom settings (CFieldDataCli defaults when the entry has none).</summary>
public sealed class FieldHdr
{
    public float Threshold = 0.27f;             // bright pass: max(c - threshold, 0)
    public float Offset = 30f;                  // bright pass: x / (x + offset)
    public float BloomScale = 2f;               // final: scene + bloomscale * bloom
    public float GlowScale = 0.1f;              // glow-map share of the bright pass
    /// <summary>CFieldDataCli m_bHdr (+0x220): true in the ctor (fielddatacli.cpp:75) and set true again by &lt;hdr&gt;
    /// (fielddatacli.cpp:250-252), so no KMS field turns it off; on GMS2 data a field without &lt;hdr&gt; has it off.
    /// GraphicGates.IsHdrEnabled reads it.</summary>
    public bool Enabled = true;
}

public sealed class FieldData
{
    public const string Archive = "Xml";
    public const string Entry = "table/fielddata.xml";

    public int Id;
    public string XBlock;
    public FieldCamera Camera = new();
    public FieldHdr Hdr = new();
    /// <summary>&lt;shadow simpleshadow&gt;: the alpha of the simple ground shadows (CFieldDataCli default 0.5).</summary>
    public float SimpleShadow = 0.5f;
    /// <summary>&lt;shadow optionHighLevel&gt;: the shadow level the field forces at least (CFieldDataCli m_nShadowOptionHighLevel
    /// +0x258, default 0, fielddatacli.cpp:280); WorldService::FUN_141bbc4e0 hands it to FUN_141610450 (worldservice_1.cpp:626-633).</summary>
    public int ShadowOptionHighLevel;
    /// <summary>CFieldDataCli +0x1fc, the field's outer-glow switch: false in the ctor (fielddatacli.cpp:72) and not read from
    /// the xml; only the dev visual-effect dialog sets it (UIVisualEffectDialog::SetGlowEnabled @0x14135d4f0,
    /// uiupperhuddialog.cpp:1819-1826), so it stays false in every field. GraphicGates.IsOuterGlowEnabled reads it.</summary>
    public bool OuterGlow;
    /// <summary>&lt;optimize fastshimmer&gt;: CFieldDataCli m_nFastShimmer (+0x1dc, default 1, fielddatacli.cpp:71, read at :289), the
    /// shimmer pass mode FUN_14150ccc0 hands to MS2ShimmerSortProcessor (unit_14150c5e0.cpp:212): 0 = every shimmer mesh, with the
    /// scene's textured meshes as occluders; 1 = only shimmer meshes near the player (FastShimmerHeight / FastShimmerRadius), no
    /// occluders; 2 = every shimmer mesh, no occluders (PreRenderProcessList, unit_14150c5e0.cpp:86-185).</summary>
    public int FastShimmer = 1;
    /// <summary>&lt;property checkClimb&gt;: wall climbing allowed (CFieldData default 1).</summary>
    public bool CheckClimb = true;
    /// <summary>&lt;property checkFly&gt; (CFieldData default 0), &lt;ui useEPSkill useRidee usePet&gt; (CFieldDataCli, default 1;
    /// fielddatacli.cpp:228-230). useRidee is the map test of WorldService::FUN_141bcb210 (worldservice_1.cpp:5476).</summary>
    public bool CheckFly, UseEPSkill = true, UseRidee = true, UsePet = true;
    /// <summary>&lt;ui fallDamage&gt; (CFieldDataCli m_nFallDamage, fielddatacli.cpp:227; default 1): where it is 0
    /// PCBase::SendFallDamage sends no StateFallDamage (pcbase.cpp:4357).</summary>
    public bool FallDamage = true;
    /// <summary>&lt;ui showHitEffect&gt; (CFieldDataCli m_nShowHitEffect +0x1e4, default 1, fielddatacli.cpp:71,233): COptimizer's
    /// m_nUpdateOn2 at the field's load (WorldService::FUN_141bcda90 -&gt; COptimizer::FUN_141c1ca80, worldservice_1.cpp:6695).</summary>
    public bool ShowHitEffect = true;
    /// <summary>&lt;ui fieldName&gt; (CFieldDataCli m_nFieldName +0x1c4, default 1, fielddatacli.cpp:70,224): CUIService::GetFieldNameId
    /// (@0x141aec350, uiservice.cpp:1484-1492) returns this; non-zero shows the arrival banner via UISystemText::ShowMessage(name, 7, 0)
    /// (CUIService::FUN_141adba40, uiservice.cpp:1346-1356).</summary>
    public int FieldNameId = 1;
    /// <summary>&lt;property homeReturnable&gt; (CFieldData m_nHomeReturnable, fielddata.cpp:546,680; default 1): the game menu's home
    /// button is enabled in a field where it is not 0 (UIGameMenuDialog::UpdateContractAndHomeMenu, uigamemenudialog.cpp:1173).</summary>
    public bool HomeReturnable = true;
    /// <summary>&lt;ui autoFindTaxiStation&gt; (CFieldData m_nAutoFindTaxiStation +0xb8, default 1, fielddata.cpp:549; read at
    /// fielddatacli.cpp:237): CAutoFindTaxiStation::StartAutoFind runs only where it is not 0.</summary>
    public bool AutoFindTaxiStation = true;
    /// <summary>&lt;ui applyCameraOption&gt; (CFieldDataCli m_nApplyCameraOption, default 1, fielddatacli.cpp:71; read at
    /// fielddatacli.cpp:234): where it is 0 the camera option page's save leaves the camera's fov and loose as they are
    /// (CGameOptionCamera::vfunc_10, gameoption.cpp:507-509).</summary>
    public bool ApplyCameraOption = true;
    /// <summary>&lt;ui cameraExtraDistance&gt; (CFieldDataCli m_fCameraExtraDistance +0x1ec, default 0, fielddatacli.cpp:235): added
    /// to the constants' CameraExtraDistance by WorldService::GetPlayerHeight (@0x141bd4120, worldservice_1.cpp:7258-7267)
    /// only while the own pc is in cube mode.</summary>
    public float CameraExtraDistance;
    /// <summary>&lt;ui isNoSkipFrame&gt; (CFieldDataCli m_bNoSkipFrame +0x1f0, default false, fielddatacli.cpp:72,236): set, the
    /// field's actors update their pose every frame at any distance. WorldService::FUN_141bbc4e0 (worldservice_1.cpp:625-631)
    /// passes its negation to FUN_141bd3c00, which turns every GameObject's CMeshUpdateGate on or off (GameObject::vfunc_47).</summary>
    public bool NoSkipFrame;
    /// <summary>&lt;property skillUseDisable&gt;: a comma list of skill main types, each a bit of m_nSkillUseDisableMask (fielddata.cpp:707).</summary>
    public uint SkillUseDisableMask;
    /// <summary>&lt;property capacity&gt; (CFieldData m_nCapacity, default 0; fielddata.cpp:667, GetCapacity @0x1403757c0, :870).</summary>
    public int Capacity;
    /// <summary>&lt;ui instancingGrid&gt;: the hardware-instancing cell edge (CFieldDataCli m_nInstancingGrid, default 0 = one cell);
    /// WorldService::FUN_141bc72f0 hands it to HardwareInstancingService::SetCellSize before BuildInstancings.</summary>
    public int InstancingGrid;
    /// <summary>&lt;ui bgMask&gt;: the screen mask movie the field's UIScreenMask loads ("BG_mask_shadow.swf"; CFieldDataCli
    /// m_strBgMask, fielddatacli.cpp:220, the raw string); "" when absent.</summary>
    public string BgMask = "";
    /// <summary>&lt;ui vscroll hscroll&gt;: CFieldDataCli m_nVScroll / m_nHScroll (default 1, fielddatacli.cpp:70, read at :221-222), the
    /// background movie's camera and position flags (GFxMovieBackground(bg, vscroll, hscroll), uiservice.cpp:526).</summary>
    public int VScroll = 1, HScroll = 1;
    /// <summary>&lt;ui mapEffectId&gt;: the effect xml CEffectService::vfunc_1 starts as the field's area effect (CFieldDataCli
    /// m_strMapEffectId +0x1d0, fielddatacli.cpp:238; "BG/weather/Eff_Snow.xml"); "" when absent.</summary>
    public string MapEffectId = "";
    /// <summary>&lt;property mapType&gt;: CFieldDataCli::m_nMapType (3 home, 5 dungeon, ... ; uisystemmenudialog.cpp:173).</summary>
    public int MapType;
    /// <summary>CFieldData::m_nIndoorMask (vfunc_1 @0x140374530, fielddata.cpp:742-748): 1, or 1 &lt;&lt; &lt;indoor type&gt; when
    /// the field has an &lt;indoor&gt; element. The build validator tests an item's install space against it.</summary>
    public int IndoorMask = 1;
    /// <summary>CFieldData::IsIndoor (@0x140375130, fielddata.cpp:757): mask 2 or 4.</summary>
    public bool IsIndoor => IndoorMask is 2 or 4;
    /// <summary>&lt;property channelGroupID&gt;: the channel group whose name (string table 23, channelGroupName) prefixes the
    /// system menu's channel rows (UISystemMenuDialog::Notify, uisystemmenudialog.cpp:309-316).</summary>
    public int ChannelGroupId;
    /// <summary>m_nMapLevel (fielddata.h +0x74): &lt;drop maplevel&gt;.</summary>
    public int MapLevel;
    /// <summary>m_nRecallOtherUserProhibit: &lt;cashCall RecallOtherUserProhibit&gt; (fielddata.cpp:740); IsRecallOtherUserAllowed is 0 when set (:811).</summary>
    public bool RecallOtherUserProhibit;
    /// <summary>m_nGlobalSplit: &lt;split globalSplit&gt; (fielddata.cpp:731).</summary>
    public bool GlobalSplit;
    /// <summary>m_nCheckPartyObserve: &lt;property checkPartyObserve&gt; (fielddata.cpp:693).</summary>
    public bool CheckPartyObserve;
    /// <summary>m_bMinimapPing: &lt;property minimapPing&gt; (fielddata.cpp:704), false when absent (the ctor, :557);
    /// UIMinimapDialog::IsPingAllowed (uiminimapentity.cpp:2521).</summary>
    public bool MinimapPing;
    /// <summary>m_nMinimapInvisible: &lt;property minimapInvisible&gt; (fielddata.cpp:682), 0 when absent (the ctor, :546);
    /// nonzero forces the minimap minimized (UIMinimapDialog::BuildUIData, uiminimapentity.cpp:3459).</summary>
    public bool MinimapInvisible;
    /// <summary>m_bPopupMenu: &lt;property popupMenu&gt; (fielddata.cpp:705), true when absent (the ctor, :557).</summary>
    public bool PopupMenu = true;
    /// <summary>m_bGemSystem: &lt;property gemSystem&gt; (fielddata.cpp:706), true when absent (the ctor, :557).</summary>
    public bool GemSystem = true;
    /// <summary>m_nPkMode: &lt;property pkMode&gt; (fielddata.cpp:688), CFieldData::GetPkMode.</summary>
    public int PkMode;
    /// <summary>m_nContinentCode: &lt;property continentCode&gt; (fielddata.cpp:678), the MapContinentTable row of GetShadowContinent.</summary>
    public int ContinentCode;
    /// <summary>m_nRequireQuest: &lt;property requireQuest&gt; (fielddata.cpp:703), the quest a portal into the field needs rewarded
    /// (PortalAction FUN_140956370, actionkeyobject.cpp:1117).</summary>
    public int RequireQuest;
    /// <summary>m_nTutorialType: &lt;property tutorialType&gt; (fielddata.cpp:702, XmlGetTutorialType @0x140375ad0 reads a plain int, 0 when absent);
    /// CFieldData::HasTutorialType (fielddata.cpp:790) is m_nTutorialType != 0, behind WorldService::HasTutorial (worldservice_1.cpp:5448).</summary>
    public int TutorialType;
    public bool HasTutorialType => TutorialType != 0;

    /// <summary>The map properties of the death state (CFieldData ctor/load, fielddata.cpp:544-556, :665-699, :729): revivalreturnid
    /// (the field's own id when 0 or missing), deathPenalty (1), autoRevivalType and autoRevivalTime (0), doNotRevivalHere (0),
    /// infinityMeratRevival (1).</summary>
    public int RevivalReturnId, DeathPenalty = 1, AutoRevivalType, AutoRevivalTime;
    public bool DoNotRevivalHere, InfiniteMeratRevival = true;
    /// <summary>CFieldData::HasAutoRevivalType1 / 2 (fielddata.cpp:827, :830): the type with a time above 0.</summary>
    public bool HasAutoRevivalType1 => AutoRevivalType == 1 && AutoRevivalTime > 0;
    public bool HasAutoRevivalType2 => AutoRevivalType == 2 && AutoRevivalTime > 0;

    /// <summary>The entry limits and the other C16 properties of CFieldData::vfunc_1 (@0x140374530, fielddata.cpp:651-750),
    /// with the ctor's defaults (all 0, fielddata.cpp:543-556): &lt;property enterAdminLevel&gt; (int, :668),
    /// enterMinLevel / enterMaxLevel (shorts read as an int and cut, XmlQueryInt @0x140876760, :673-674),
    /// massiveEventField (:676, UIItemBillBoardDialog::CanInstallBillboard refuses on 1, uiitembillboarddialog.cpp:385-386),
    /// recoveryFullHP (:677), limitContent (unsigned: QueryUnsignedAttribute, tinyxml.cpp:607, :697) and exploreType
    /// (XmlGetExploreType @0x140375a40: an int, kept on a failure, :701).</summary>
    public int EnterAdminLevel, MassiveEventField, RecoveryFullHP, ExploreType;
    public short EnterMinLevel, EnterMaxLevel;
    public uint LimitContent;
    /// <summary>&lt;drop dropRank&gt; (unsigned, fielddata.cpp:724) and globalDropBoxID (XmlTokenList into a vector of
    /// unsigned, :725: the value split at ',', empty tokens skipped, each token atoi'd, xmlattr.h:83).</summary>
    public uint DropRank;
    public uint[] GlobalDropBoxIds = Array.Empty<uint>();
    /// <summary>&lt;cashCall&gt; cashTaxiNotDeparture, cashTaxiNotDestination, cashCallMedicProhibit, cashCallMarketProhibit
    /// (ints, fielddata.cpp:736-739; the field keeps each as a set or clear flag here, as RecallOtherUserProhibit).</summary>
    public bool CashTaxiNotDeparture, CashTaxiNotDestination, CashCallMedicProhibit, CashCallMarketProhibit;

    /// <summary>CFieldData::HasLimitContent @0x140375660 (fielddata.cpp:836): any bit of the mask in limitContent.</summary>
    public bool HasLimitContent(uint mask) => (LimitContent & mask) != 0;

    /// <summary>One row of the field table: its id, the element (a &lt;fieldData&gt; of table/fielddata.xml, or the root of the
    /// field's own file) and the environment the client loads of it (<see cref="SelectedEnvironment"/>; not there where none is available).</summary>
    public readonly record struct Row(int Id, TableXml.Node Element, TableXml.Node Environment);

    static readonly PackCache<IReadOnlyList<Row>> rows = new();

    /// <summary>
    /// The field table of the data, read once per pack set: table/fielddata.xml, or where the pack has none (GMS2) one row per
    /// map/&lt;id&gt;.xml (<see cref="PerFileTable"/>, whose files are read side by side). Empty when the data has neither.
    /// </summary>
    public static IReadOnlyList<Row> Rows(PackSet packs) => rows.GetValue(packs, ReadRows);

    static IReadOnlyList<Row> ReadRows(PackSet packs)
    {
        if (packs.Exists(Archive, Entry))
        {
            var list = new List<Row>();
            foreach (var fd in TableXml.Read(packs, Archive, Entry).Keep().Root.Elements("fieldData"))
                list.Add(new Row(QueryInt(fd, "id", 0), fd, SelectedEnvironment(packs, fd)));
            return list;
        }
        var files = PerFileTable.Read(packs, "map/");
        return files.Where(f => f.Environment.Exists).Select(f => new Row((int)f.Id, f.File, f.Environment)).ToList();
    }

    /// <summary>Whether the data has a field table, of either layout.</summary>
    public static bool Exists(PackSet packs) => Rows(packs).Count > 0;

    /// <summary>The table as one tree, for a reader that takes a document (the lobby movies' tables, the tests); made on each
    /// call. A field's own file is its row with the environment the client loads alone, as the table has it.</summary>
    public static XDocument Document(PackSet packs) => packs.Exists(Archive, Entry)
        ? PackXml.Parse(packs.Read(Archive, Entry))
        : PerFileTable.Rows(packs, "map/", "fieldData") ?? new XDocument(new XElement("ms2"));

    /// <summary>
    /// The table's entries by id and by the selected environment's xblock, built once per pack set. The client keeps the loaded
    /// fields in a map by id (CFieldData::LoadFieldData @0x140373d50, fielddata.cpp:591 s_fields.SetAt(id, field)) and
    /// looks one up by key (FindField @0x140374140, fielddata.cpp:610 s_fields.Lookup); entries without a selected
    /// environment are skipped (:583), and a later entry of the same id replaces the earlier one. The client has no
    /// xblock lookup; ours keeps the first entry of a name (case-insensitive), as the old scan did.
    /// <para>STILL-OPEN: the client builds this table under its startup server type ("Dev" or the -env value; LoadFieldData
    /// runs before the server list), ours picks under LobbyFeatures' "Live" and the index is not rebuilt when the server
    /// type changes. On the client data both give the same pick on every field; a field split by features between the two
    /// types' levels would differ.</para>
    /// </summary>
    sealed class Index
    {
        public readonly Dictionary<int, Row> ById = new();
        public readonly Dictionary<string, Row> ByXBlock = new(StringComparer.OrdinalIgnoreCase);
    }

    static readonly PackCache<Index> indexes = new();

    static Index IndexOf(PackSet packs) => indexes.GetValue(packs, p =>
    {
        var ix = new Index();
        foreach (var row in Rows(p))
        {
            if (row.Environment.Element("xblock")["name"] is not { } xb) continue;
            if (row.Element.Has("id") || row.Id != 0) ix.ById[row.Id] = row;
            ix.ByXBlock.TryAdd(xb, row);
        }
        // the Design Lab's room has no usable row in any data set (its feature is closed): our own named row, only where the data has none
        if (!ix.ById.ContainsKey(DesignLabField.MapId))
        {
            var own = TableXml.Of(DesignLabField.Row()).Keep().Root;
            var row = new Row(DesignLabField.MapId, own, SelectedEnvironment(p, own));
            ix.ById[DesignLabField.MapId] = row;
            ix.ByXBlock.TryAdd(DesignLabField.XBlock, row);
        }
        return ix;
    });

    /// <summary>
    /// The &lt;environment&gt; of a fieldData element the client loads (CFieldData::LoadFieldData, fielddata.cpp:583:
    /// FUN_14028f8d0, ported as <see cref="Ms2.Ui.FeatureElements.SelectEnvironment"/>): among the available ones (the
    /// data's locale or none, an enabled feature or none) the higher feature level wins, so a field whose data has a
    /// later feature's environment (the KMS frontier fields: Season3 then BattleField51to55) is built from that one's xblock.
    /// No node for an element that is not there or one with no available environment (the client skips that entry).
    /// </summary>
    public static TableXml.Node SelectedEnvironment(PackSet packs, TableXml.Node fd) =>
        !fd.Exists ? default : Ms2.Ui.FeatureElements.SelectEnvironment(packs, fd);

    /// <summary>The row whose selected environment uses the given xblock (case-insensitive), or null.</summary>
    public static Row? EntryByXBlock(PackSet packs, string xblockName) =>
        xblockName != null && IndexOf(packs).ByXBlock.TryGetValue(xblockName, out var row) ? row : null;

    /// <summary>The entry whose selected environment uses the given xblock (case-insensitive), or null.</summary>
    public static FieldData FindByXBlock(PackSet packs, string xblockName) =>
        EntryByXBlock(packs, xblockName) is { } row ? FromEntry(packs, row) : null;

    /// <summary>The entry of a field (map) id, or null when the table lacks it or the entry has no selected xblock.</summary>
    public static FieldData FindById(PackSet packs, int fieldId) =>
        IndexOf(packs).ById.TryGetValue(fieldId, out var row) ? FromEntry(packs, row) : null;

    /// <summary>One fieldData row of the table, read as CFieldData / CFieldDataCli load it from its selected environment
    /// (<see cref="SelectedEnvironment"/>); null without an xblock there.</summary>
    public static FieldData FromEntry(PackSet packs, TableXml.Node fd) => FromEntry(packs, new Row(QueryInt(fd, "id", 0), fd, SelectedEnvironment(packs, fd)));

    /// <summary>The field of a row of <see cref="Rows"/>; null without an xblock in its environment.</summary>
    public static FieldData FromEntry(PackSet packs, Row row)
    {
        TableXml.Node fd = row.Element, env = row.Environment;
        if (env.Element("xblock")["name"] is not { } xb) return null;
        var o = new FieldData { Id = row.Id, XBlock = xb };
        // the global client's one ctor (fielddata.h, fielddatacli.cpp:67-82) has its own defaults for what a row leaves out:
        // map level and drop rank 1, both shadow scales 1, hdr off with its values 0 (<hdr> turns it on), fastshimmer 0
        bool gms2 = packs != null && Ms2.Ui.LobbyFeatures.RegionOf(packs) == 2;
        if (gms2)
        {
            o.SimpleShadow = 1f;
            o.Hdr.Enabled = false;
            o.Hdr.Threshold = o.Hdr.Offset = o.Hdr.BloomScale = 0f;
        }
        var cam = env.Element("camera");
        if (cam.Exists)
        {
            Read(cam, "distance", ref o.Camera.Distance);
            Read(cam, "hangle", ref o.Camera.HAngleDeg);
            Read(cam, "vangle", ref o.Camera.VAngleDeg);
            Read(cam, "zoomOutHeightOffset", ref o.Camera.ZoomOutHeightOffset);
            Read(cam, "zoomInHeightOffset", ref o.Camera.ZoomInHeightOffset);
            o.Camera.UseFileSetting = BoolAttr(cam, "useFileSetting", false);
        }
        var prop = env.Element("property") is { Exists: true } own ? own : fd.Element("property");
        // every int property: XmlGetAttr of an int is QueryIntAttribute (tinyxmlhelper.cpp:151, sscanf "%d"), so a value with no
        // leading number keeps the ctor's default (CFieldData fielddata.cpp:543-556, CFieldDataCli fielddatacli.cpp:67-79)
        var ui = env.Element("ui");
        o.CheckClimb = QueryInt(prop, "checkClimb", 1) != 0;
        o.CheckFly = QueryInt(prop, "checkFly", 0) != 0;
        o.HomeReturnable = QueryInt(prop, "homeReturnable", 1) != 0;
        if (prop["skillUseDisable"] is { } sud)
            foreach (var t in sud.Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bit)) o.SkillUseDisableMask |= 1u << bit;
        o.UseEPSkill = QueryInt(ui, "useEPSkill", 1) != 0;
        o.UseRidee = QueryInt(ui, "useRidee", 1) != 0;
        o.FallDamage = QueryInt(ui, "fallDamage", 1) != 0;
        o.UsePet = QueryInt(ui, "usePet", 1) != 0;
        o.ShowHitEffect = QueryInt(ui, "showHitEffect", 1) != 0;
        o.FieldNameId = QueryInt(ui, "fieldName", 1);
        o.AutoFindTaxiStation = QueryInt(ui, "autoFindTaxiStation", 1) != 0;
        o.ApplyCameraOption = QueryInt(ui, "applyCameraOption", 1) != 0;
        if (ui.Exists) Read(ui, "cameraExtraDistance", ref o.CameraExtraDistance);
        o.NoSkipFrame = BoolAttr(ui, "isNoSkipFrame", false);
        o.MapType = QueryInt(prop, "mapType", 0);
        if (env.Element("indoor") is { Exists: true } indoor) o.IndoorMask = 1 << QueryInt(indoor, "type", 0);
        o.Capacity = QueryInt(prop, "capacity", 0);
        o.PkMode = QueryInt(prop, "pkMode", 0); o.ContinentCode = QueryInt(prop, "continentCode", 0);
        o.RequireQuest = QueryInt(prop, "requireQuest", 0); o.TutorialType = QueryInt(prop, "tutorialType", 0);   // XmlGetTutorialType: XmlQuery int (fielddata.cpp:918)
        o.ChannelGroupId = QueryInt(prop, "channelGroupID", 0);
        o.RecallOtherUserProhibit = QueryInt(env.Element("cashCall"), "RecallOtherUserProhibit", 0) != 0;
        o.GlobalSplit = QueryInt(env.Element("split"), "globalSplit", 0) != 0;
        o.CheckPartyObserve = QueryInt(prop, "checkPartyObserve", 0) != 0;
        o.MinimapPing = BoolAttr(prop, "minimapPing", false);
        o.MinimapInvisible = QueryInt(prop, "minimapInvisible", 0) != 0;
        // the death state's properties (GMS2 writes deathPenalty="" on 140 fields: the client keeps 1)
        o.RevivalReturnId = QueryInt(prop, "revivalreturnid", 0); if (o.RevivalReturnId == 0) o.RevivalReturnId = o.Id;
        o.DeathPenalty = QueryInt(prop, "deathPenalty", 1);
        o.AutoRevivalType = QueryInt(prop, "autoRevivalType", 0); o.AutoRevivalTime = QueryInt(prop, "autoRevivalTime", 0);
        o.DoNotRevivalHere = QueryInt(prop, "doNotRevivalHere", 0) != 0;
        o.InfiniteMeratRevival = QueryInt(prop, "infinityMeratRevival", 1) != 0;
        o.PopupMenu = BoolAttr(prop, "popupMenu", true);
        o.GemSystem = BoolAttr(prop, "gemSystem", true);
        o.MapLevel = QueryInt(env.Element("drop"), "maplevel", gms2 ? 1 : 0);
        o.EnterAdminLevel = QueryInt(prop, "enterAdminLevel", 0);
        o.EnterMinLevel = (short)QueryInt(prop, "enterMinLevel", 0); o.EnterMaxLevel = (short)QueryInt(prop, "enterMaxLevel", 0);
        o.MassiveEventField = QueryInt(prop, "massiveEventField", 0);
        o.RecoveryFullHP = QueryInt(prop, "recoveryFullHP", 0);
        o.LimitContent = QueryUnsigned(prop, "limitContent", 0);
        o.ExploreType = QueryInt(prop, "exploreType", 0);
        o.DropRank = QueryUnsigned(env.Element("drop"), "dropRank", gms2 ? 1u : 0u);
        if (env.Element("drop")["globalDropBoxID"] is { } gd)
            o.GlobalDropBoxIds = gd.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => (uint)ReservedWords.Atoi(t)).ToArray();
        var cash = env.Element("cashCall");
        o.CashTaxiNotDeparture = QueryInt(cash, "cashTaxiNotDeparture", 0) != 0;
        o.CashTaxiNotDestination = QueryInt(cash, "cashTaxiNotDestination", 0) != 0;
        o.CashCallMedicProhibit = QueryInt(cash, "cashCallMedicProhibit", 0) != 0;
        o.CashCallMarketProhibit = QueryInt(cash, "cashCallMarketProhibit", 0) != 0;
        if (env.Element("ui")["bgMask"] is { } bm) o.BgMask = bm;
        o.VScroll = QueryInt(ui, "vscroll", 1);
        o.HScroll = QueryInt(ui, "hscroll", 1);
        if (env.Element("ui")["mapEffectId"] is { } me) o.MapEffectId = me;
        o.InstancingGrid = QueryInt(ui, "instancingGrid", 0);
        var fov = env.Element("fov");
        if (fov.Exists) Read(fov, "value", ref o.Camera.FovDeg);
        var sh = env.Element("shadow");
        if (sh.Exists)
        {
            Read(sh, "simpleshadow", ref o.SimpleShadow);
            o.ShadowOptionHighLevel = QueryInt(sh, "optionHighLevel", 0);      // FUN_140a56ad0: XmlQuery int, kept on a failure
        }
        o.FastShimmer = QueryInt(env.Element("optimize"), "fastshimmer", gms2 ? 0 : 1);
        var hdr = env.Element("hdr");
        if (hdr.Exists)
        {
            Read(hdr, "threshold", ref o.Hdr.Threshold);
            Read(hdr, "offset", ref o.Hdr.Offset);
            Read(hdr, "bloomscale", ref o.Hdr.BloomScale);
            Read(hdr, "glowscale", ref o.Hdr.GlowScale);
            o.Hdr.Enabled = true;
        }
        return o;
    }

    /// <summary>The xblock name of a field id (its selected environment), or null.</summary>
    public static string XBlockOf(PackSet packs, int fieldId) =>
        IndexOf(packs).ById.TryGetValue(fieldId, out var row) ? row.Environment.Element("xblock")["name"] : null;

    /// <summary>TiXmlElement::QueryIntAttribute (sscanf "%d", tinyxml.cpp:1160): the leading signed digits after white space; no
    /// attribute, or a value with no leading number, keeps <paramref name="fallback"/>.</summary>
    static int QueryInt(TableXml.Node e, string name, int fallback)
    {
        if (e[name] is not { } s) return fallback;
        int i = 0;
        while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        int start = i;
        if (i < s.Length && (s[i] == '-' || s[i] == '+')) i++;
        int digits = i;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        if (i == digits) return fallback;
        return int.TryParse(s.AsSpan(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
    }

    /// <summary>XmlGetAttr of an unsigned: TiXmlElement::QueryUnsignedAttribute (tinyxml.cpp:607) stores the int reading cast
    /// to unsigned even when it fails (0 for a value with no leading number); no attribute keeps <paramref name="fallback"/>.</summary>
    static uint QueryUnsigned(TableXml.Node e, string name, uint fallback) =>
        !e.Has(name) ? fallback : unchecked((uint)QueryInt(e, name, 0));

    /// <summary>XmlGetAttr of a bool (tinyxmlhelper.cpp:141, TiXmlElement::QueryBoolAttribute, tinyxml.cpp:618): "true",
    /// "yes" or "1" in any case is true, "false", "no" or "0" false; any other value or none keeps
    /// <paramref name="fallback"/>.</summary>
    static bool BoolAttr(TableXml.Node e, string name, bool fallback) => e[name]?.ToLowerInvariant() switch
    {
        "true" or "yes" or "1" => true,
        "false" or "no" or "0" => false,
        _ => fallback,
    };

    static void Read(TableXml.Node e, string name, ref float v)
    {
        var a = e[name];
        if (a != null && float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) v = f;
    }
}
