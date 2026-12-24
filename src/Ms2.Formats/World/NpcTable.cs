using System.Globalization;
using System.Xml.Linq;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;

namespace Ms2.Formats.World;

/// <summary>One &lt;nodeCollisions&gt; row of an npc (CNpcData::NodeCollision): the model node, the box's volume and its offset.</summary>
public readonly record struct NpcNodeCollision(string TargetNode, System.Numerics.Vector3 Volume, System.Numerics.Vector3 Offset);

/// <summary>One row of the npc table (Xml pack: npcdata/*.xml, npc/environment): the parts the client's packet readers and the model loader need.</summary>
public sealed class NpcRow
{
    public int Id;
    public int Friendly, Class = 1;
    public string[] PropertyTags = Array.Empty<string>();
    public string Kfm;                       // model name, e.g. 02010001_Stan
    public float Scale = 1f;
    public float ShadowScale;                // <model shadowScale>: radius of the simple ground shadow (0 = none)
    public float WalkSpeed, RunSpeed;
    public float AniSpeed = 1f;              // <model anispeed>: CNpcData m_model.m_fAniSpeed, 1 when absent (Unk_NpcModel ctor)
    /// <summary>&lt;model spawnAlphaAnimation&gt;: Unk_NpcModel m_nSpawnAlphaAnimation (npcdata.cpp:1522), 1 when absent (the
    /// ctor, :126); 0 keeps the npc from fading in at its creation and out at its removal.</summary>
    public int SpawnAlphaAnimation = 1;
    public float RotationSpeed;              // <model rotationSpeed>: CNpcData m_fRotationSpeed, the turn cap in degrees per second, 0 when absent
    public string[] IdleActions = Array.Empty<string>();
    /// <summary>&lt;skill ids&gt; (CNpcData::LoadXml, npcdata.cpp:1564-1569, m_skill.m_aIds): the skills the npc casts; empty
    /// without it.</summary>
    public int[] SkillIds = Array.Empty<int>();
    /// <summary>&lt;skill levels&gt; (m_skill.m_aLevels, npcdata.cpp:1568): the level of each of <see cref="SkillIds"/> by
    /// index; read through <see cref="SkillLevel"/>.</summary>
    public int[] SkillLevels = Array.Empty<int>();
    /// <summary>The level of the npc's i-th skill: its &lt;skill levels&gt; entry, 1 past the list's end
    /// (Unk_NpcSkill::GetSkill @0x1406c8f20, npcdata.cpp:286-293).</summary>
    public int SkillLevel(int i) => i < SkillLevels.Length ? SkillLevels[i] : 1;
    /// <summary>&lt;additionalEffect codes levels&gt; (CNpcData::LoadXml, npcdata.cpp:1571-1577, m_effect.m_aCodes and m_aLevels):
    /// the additional effects the npc has from its spawn, and their levels by index (read through <see cref="BuffLevel"/>);
    /// empty without it.</summary>
    public int[] BuffIds = Array.Empty<int>(), BuffLevels = Array.Empty<int>();
    /// <summary>The level of the npc's i-th spawn effect: its &lt;additionalEffect levels&gt; entry, 1 past the list's end.</summary>
    public int BuffLevel(int i) => i < BuffLevels.Length && BuffLevels[i] > 0 ? BuffLevels[i] : 1;
    public string[] MoveActions = Array.Empty<string>();
    public int Gender;
    public float CapsuleHeight = 150f;
    public float CapsuleRadius = 25f;            // capsule radius (the client's default capsule is 25 x 105)
    public bool CapsuleIgnore;                   // capsule ignore: the npc's body does not block characters
    /// <summary>
    /// The environment's &lt;collision shape width depth height&gt; (CNpcData::LoadXml, npcdata.cpp:1604-1610; 0 when absent):
    /// a "box" shape is the body box the skill area tests (CNpc::BuildCollision).
    /// </summary>
    public string CollisionShape = "";
    public float CollisionWidth, CollisionDepth, CollisionHeight;
    /// <summary>The collision's widthOffset, depthOffset and heightOffset (npcdata.cpp:1611-1613, ints; 0 when absent): CNpc::vfunc_51's
    /// offset (unit_14108e1e0_npcactorandvibrate.cpp:2215).</summary>
    public int CollisionWidthOffset, CollisionDepthOffset, CollisionHeightOffset;
    /// <summary>
    /// The environment's &lt;nodeCollisions&gt;&lt;collision targetNode volume offset&gt; rows (CNpcData::LoadXml, npcdata.cpp:1615-1626,
    /// m_aNodeCollision): CNpc::BuildCollision makes one box per row bound to the model node (m_arrE68, CNpc::vfunc_27's anchors).
    /// </summary>
    public NpcNodeCollision[] NodeCollisions = Array.Empty<NpcNodeCollision>();
    /// <summary>CNpcData::HasPropertyTag(0x1d) "collision_position" (npcdata.cpp:1387): a hit on the npc is placed by its anchors.</summary>
    public bool CollisionPosition => HasTag("collision_position");
    /// <summary>
    /// &lt;corpse hitAble&gt; (CNpcData::LoadXml, npcdata.cpp:1717; read by npcdata.cpp:814): a dead npc's corpse a hostile
    /// attack still hits (FilterTarget through FUN_1410930a0).
    /// </summary>
    public bool CorpseHitAble;
    /// <summary>&lt;corpse width height depth&gt; (npcdata.cpp:1712-1714, floats): the corpse box's size, which CNpc::vfunc_125
    /// (@0x141091210, unit_14108e1e0_npcactorandvibrate.cpp:2136-2143) puts in place of the body box of a corpse that can be hit.</summary>
    public float CorpseWidth, CorpseHeight, CorpseDepth;
    /// <summary>&lt;corpse added&gt; (npcdata.cpp:1715): the corpse box's offset along the npc's facing.</summary>
    public float CorpseAdded;
    /// <summary>&lt;corpse offsetNametag&gt; (npcdata.cpp:1716): the name tag's height offset over a hittable corpse (m_f16c).</summary>
    public float CorpseOffsetNametag;
    /// <summary>&lt;corpse rotation&gt; (XmlTokenList, npcdata.cpp:1718): degrees added to the npc's facing for the corpse box,
    /// one per death sequence Dead_A, Dead_B, Dead_C (CNpc::vfunc_50 @0x141095bd0, :2180-2197).</summary>
    public int[] CorpseRotation = Array.Empty<int>();
    /// <summary>&lt;corpse corpseEffect&gt; (npcdata.cpp:1719): kept on the npc while it is in its dead state (StateDeadNPC::vfunc_4,
    /// statedead.cpp).</summary>
    public string CorpseEffect;
    /// <summary>The environment's "attackDamage" (NpcDataCli::LoadXml, npcdatacli.cpp:182, m_bAttackDamage; false when absent): a
    /// friendly npc with it has its damage numbers shown whatever the battle options say (UIDamageText::FUN_141913bd0,
    /// uidamagetext.cpp:649-660).</summary>
    public bool AttackDamage;
    /// <summary>The environment's "defenceMaterial" (CNpcData m_nDefenceMaterial +0x70, npcdata.cpp:1455, 0 by the ctor): the
    /// hit sound's defence material (CEffectService::PlayHitSound).</summary>
    public int DefenceMaterial;
    /// <summary>
    /// The environment's damagedVibrateDuration and damagedVibrateAmp (CNpcData::LoadXml, npcdata.cpp:1465-1466; 0 when absent):
    /// how long and how far the npc's body shakes when the own PC hits it (CNpc::vfunc_33 @0x141097c40).
    /// </summary>
    public float DamagedVibrateDuration, DamagedVibrateAmp;
    /// <summary>
    /// The environment's damagedColorScale (CNpcData::LoadXml, npcdata.cpp:1464; 2 when absent, the ctor's m_fDamagedColorScale,
    /// :651): the colour boost the npc takes when the own PC hits it (CNpc::vfunc_33's AddColorBoost).
    /// </summary>
    public float DamagedColorScale = 2f;
    /// <summary>
    /// The environment's lookAtMyPCWhenTalking and useTalkMotion (CNpcData::LoadXml, npcdata.cpp:1496-1497, XmlGetAttr's bool;
    /// true when absent, the ctor's, :653): a talking npc turns to the own PC (CNpc::ApplySyncBlock's talk branch,
    /// unit_14108e1e0_npcactorandvibrate.cpp:998-1005) and plays its talk motion. GMS2's npc files keep them on
    /// &lt;lookattarget&gt;; the environment's own attribute wins.
    /// </summary>
    public bool LookAtMyPcWhenTalking = true, UseTalkMotion = true;
    /// <summary>The environment's talkAni (CNpcData m_bTalkAni +0x8a, CNpcData::LoadXml npcdata.cpp:1463, XmlGetAttr's bool;
    /// true when absent, the ctor's :650): StateTalk's enter plays the own PC's TALK_UP only with a talk npc that has it
    /// (statetalk.cpp:107).</summary>
    public bool TalkAni = true;
    /// <summary>The environment's npcAttackGroup and npcDefenseGroup (CNpcData m_nAttackGroup +0x34 / m_nDefenseGroup +0x38,
    /// CNpcData::LoadXml npcdata.cpp:1450-1451, 0 when absent; GetAttackGroup @0x1406ccfe0, GetDefenseGroup @0x1406cd000).
    /// STILL-OPEN: no caller of either getter is in the restored client.</summary>
    public int NpcAttackGroup, NpcDefenseGroup;
    /// <summary>The environment's hitImmune (CNpcData m_nHitImmune +0x74, npcdata.cpp:1456, 0 when absent).
    /// STILL-OPEN: no reader of the field is in the restored client.</summary>
    public int HitImmune;
    /// <summary>The environment's rotationDisabled (CNpcData m_bRotationDisabled +0x88, npcdata.cpp:1460, false when absent).
    /// STILL-OPEN: no reader of the field is in the restored client.</summary>
    public bool RotationDisabled;
    /// <summary>The environment's &lt;distance&gt; (CNpcData m_distance +0x210, npcdata.cpp:1553-1563, each a float, 0 when the
    /// element or the attribute is absent): avoid, sight, sightHeightUP, sightHeightDown and the custom last sight
    /// (customLastSightRadius / HeightUp / HeightDown). STILL-OPEN: no reader of m_distance outside the loader and the row
    /// compare (npcdata.cpp:736) is in the restored client; Unk_Vec7's own default is taken as 0.</summary>
    public float Avoid, Sight, SightHeightUp, SightHeightDown, CustomLastSightRadius, CustomLastSightHeightUp, CustomLastSightHeightDown;
    /// <summary>
    /// &lt;dead defaultaction upaction&gt; (CNpcData::LoadXml, npcdata.cpp:1651-1659): XmlTokenList, the attribute split at ','
    /// by CString::Tokenize (achievedata.cpp:501), which skips empty tokens and trims nothing.
    /// </summary>
    public string[] DeadDefaultActions = Array.Empty<string>(), DeadUpActions = Array.Empty<string>();
    /// <summary>
    /// The environment's &lt;push back up knockback&gt; (CNpcData::LoadXml m_push, npcdata.cpp:1662-1667; Unk_NpcPush, all 0 when absent,
    /// npcdata.cpp:386): the scales CNpc::MakeDeadPhysXActor (unit_14108e1e0_npcactorandvibrate.cpp:1713-1714) puts on the killing
    /// skill's push. The knockback scale has no reader in the death push.
    /// </summary>
    public float PushBack, PushUp, PushKnockback;
    public bool Nametag;                         // environment nametag: the npc shows a name tag
    public int Kind;                             // environment kind: function npcs (shop, storage, ...) are not 0

    /// <summary>CNpcData::IsShopKind (@0x1406ccf80, npcdata.cpp:828): kind 1 and kinds 11-29 are shop npcs.</summary>
    public bool IsShopKind => Kind == 1 || (Kind > 10 && Kind < 30);

    /// <summary>
    /// CNpcData::GetNpcType (@0x1406cd0f0, npcdata.cpp:893): 1 for a shop kind, 4 for kinds 30-39, else the kind. This is what
    /// CNpc::GetTalkUiId (@0x141094170) and the minimap icon read, not the raw kind.
    /// </summary>
    public int NpcType => IsShopKind ? 1 : Kind >= 30 && Kind < 40 ? 4 : Kind;
    /// <summary>CNpcData::GetNpcTypeGroup (@0x1406cd150, npcdata.cpp:904): the talk button set of the npc's type, 3 for a plain one.</summary>
    public int NpcTypeGroup => NpcType switch { 0x50 => 11, 0x51 => 13, 0x52 or 0x55 => 14, 0x54 => 15, 4 => 10, 0x1f5 => 16, 0x57 => 2, _ => 3 };
    public bool Minimap = true;                  // environment minimap: shown on the minimap
    public string MinimapIcon;                   // environment minimapIconName: the minimap icon class suffix, when set
    public string Icon = "";                     // environment iconName (NpcDataCli m_strIcon, npcdatacli.cpp:169)
    public string ShopIcon = "";                 // environment shopIconName (NpcDataCli m_strShopIcon, npcdatacli.cpp:171)
    public string Illust;                        // environment illust: the talk portrait (Resource/Image quest/illust/<illust>.dds)
    public string Portrait;                      // environment portrait (CNpcData m_strPortrait, npcdata.cpp:1467): the dictionary's picture
    public string Title;                         // npctitle.xml (string table 19, $npcTitle, FUN_1401aa6a0 "<title> <name>"); not the name tag's row
    public string Function;                      // npcfunctionname.xml (string table 10, $npcFunction): what the npc does, the name tag's row above the name
    /// <summary>
    /// The row above an npc's name on its name tag (UINameTag::Entity::FUN_141a5ff60 setData "guild" for a CNpc,
    /// uinametag.cpp:540-542): CNpc::GetTitle (@0x141093980, unit_14108e1e0_npcactorandvibrate.cpp:1237) reads string table 10, the npc's
    /// function name, never npcTitle (table 19). "" when the table has no text for the row.
    /// A maid npc's own title, else its maid row's title, comes first in GetTitle (CNpc::GetMaid @0x141093800): that is
    /// MaidBook.NpcTitle, which the name tags apply with this as the fallback.
    /// </summary>
    public string NameTagGuild => Function ?? "";
    public string SoundStart, SoundEnd, SoundDead;   // npcSoundStart/End/Dead: sound event paths like ko/Npc/01000022
    /// <summary>
    /// The environment's bossSoundDistance and bossSoundEndDistance (CNpcData::LoadXml, npcdata.cpp:1470-1471; 2000 and 3000 when
    /// absent, the CNpcData ctor, npcdata.cpp:652-653): a boss within the first of the player starts the field's boss music, one at
    /// the second or farther lets it go (CNpc::vfunc_53, unit_14108e1e0_npcactorandvibrate.cpp:2354-2359).
    /// </summary>
    public float BossSoundDistance = 2000f, BossSoundEndDistance = 3000f;
    /// <summary>The environment's deadEffect and damageEffect (NpcDataCli::LoadXml, npcdatacli.cpp:176-177; null when absent):
    /// the effect xml CNpc::FUN_141098fb0 plays on the npc when it dies with its sound (0) or takes a hit below 0 (1).</summary>
    public string DeadEffect, DamageEffect;
    /// <summary>The environment's createEffect and keepEffect (NpcDataCli m_strCreateEffect +0x568 / m_strKeepEffect +0x570,
    /// npcdatacli.cpp:178-179; null when absent): CNpc::vfunc_10 (unit_14108e1e0_npcactorandvibrate.cpp:545-560) plays both on a
    /// living npc as it comes in, the create effect once (InsertEffect) and the keep effect kept (m_nE54) until the npc dies
    /// with its dead effect (FUN_141098fb0(0), :2020-2023) or goes (the dtor, :518-519).</summary>
    public string CreateEffect, KeepEffect;
    /// <summary>The environment's regenEffect (NpcDataCli m_strRegenEffect +0x550, npcdatacli.cpp:175; null when absent): the effect
    /// xml StateSpawn plays at the npc's place when the spawn state shows it (statespawn.cpp:114-127).</summary>
    public string RegenEffect;
    /// <summary>The environment's &lt;dropiteminfo&gt; throw values (CNpcData m_drop, Unk_NpcDrop; npcdata.cpp:1694-1705, defaults
    /// npcdata.cpp:482): the defaults stay for an attribute or a block that is absent.</summary>
    public float DropHeight, DropDistanceBase = 50f, FireVelocity = 100f;
    public int DropDistanceRandom = 100;
    public string Name;                      // from string/en/npcname.xml (or kr), null when absent
    public bool HpBar;                           // environment hpBar (NpcDataCli, default false): the npc has a head hp bar
    public int Level = 1;                        // environment level (CNpcData m_nLevel, 1 when absent)
    /// <summary>The environment's rankIcon (CNpcData m_strRankIcon, npcdata.cpp:1462, a string; empty when absent). No reader of
    /// m_strRankIcon is in the recovered client source.</summary>
    public string RankIcon = "";
    /// <summary>The environment's checkCameraDistance and extraCameraDistance (CNpcData m_fCheckCameraDistance / m_fExtraCameraDistance,
    /// npcdata.cpp:1468-1469, floats; 0 when absent, the ctor's :652). The world update reads both (worldservice_1.cpp:9690-9780):
    /// an own player within the check distance of the npc gives the camera the extra distance (<see cref="CameraExtraSources"/>).</summary>
    public float CheckCameraDistance, ExtraCameraDistance;
    /// <summary>The environment's bossNotify (CNpcData m_bBossNotify, npcdata.cpp:1491, false when absent): CSceneStateGame::OnWorldShareInfo
    /// (scenestategame.cpp:9766) drops a special npc's world share info unless it is set; the rest of that handler (the world map tile, the visited
    /// field, the option status and UIWorldShareInfoEventDispatcher -> UISidePopupTalk) is ported in Ms2.Ui.Hud.BossNotice and
    /// HudScene.WorldShareInfo.</summary>
    public bool BossNotify;
    /// <summary>The model's offset (CNpcData m_model.m_vOffset, npcdata.cpp:1523, a point; zero when absent): the only reader in the
    /// recovered source is CubeSpawnObject::vfunc_9 (cubespawnobject.cpp:329), a housing pet's spawn point, which is not ported.</summary>
    public System.Numerics.Vector3 ModelOffset;
    /// <summary>The environment's emotionID (CNpcData m_nEmotionId, CNpcData::LoadXml npcdata.cpp:1492, XmlGetAttr's int; 0 when
    /// absent, the ctor's :653).</summary>
    public int EmotionId;
    /// <summary>CNpc::vfunc_69 (@0x141094640, unit_14108e1e0_npcactorandvibrate.cpp:1427-1436): the id of the npc's face emotion
    /// group in the "Npc" library (CNpc::vfunc_70, :663), the row's emotionID when set, else the npc id.</summary>
    public int EmotionGroupId => EmotionId != 0 ? EmotionId : Id;
    public long Hp;                              // environment stat hp (CNpcData m_stat.m_aBase, NpcData::Load FirstChild("stat"); 0 when absent)
    public int Race;                             // environment raceString as CNpcData reads it (ParseRace), 0 when absent or unknown
    // environment <interact> (CNpcData::LoadXml m_interact, npcdata.cpp:1595-1602; defaults npcdata.cpp:593)
    public string InteractFunction = "";         // interactFunction: InteractNpcAction offers the npc only when set
    public string InteractCastingAnimation = ""; // interactCastingAnimation: StateInteractionNpc's player animation
    public int InteractCastingTime;              // interactCastingTime (ms): the casting bar duration
    public int InteractCoolTime;                 // interactCoolTime
    public bool InteractShowCastingBar = true;   // interactIsShowCastingBar: the casting gauge is drawn
    /// <summary>The npc's effect dummies: the default rows with the npc's &lt;effectdummy&gt; merged in (EffectDummyTable.MergeNpc).</summary>
    public IReadOnlyList<EffectDummy> EffectDummies = Array.Empty<EffectDummy>();

    /// <summary>
    /// Unk_NpcDead::GetRandomDefaultAction (@0x1406c95b0, npcdata.cpp:442): "Dead_A" when the list is empty, else
    /// list[rand() % count]; <paramref name="rand"/> is drawn only for a non-empty list.
    /// </summary>
    public string RandomDeadDefaultAction(Func<int> rand) =>
        DeadDefaultActions.Length == 0 ? "Dead_A" : DeadDefaultActions[rand() % DeadDefaultActions.Length];

    /// <summary>
    /// Unk_NpcDead::GetRandomUpAction (@0x1406c9680, npcdata.cpp:452): "" when the list is empty, else list[rand() % count];
    /// <paramref name="rand"/> is drawn only for a non-empty list.
    /// </summary>
    public string RandomDeadUpAction(Func<int> rand) =>
        DeadUpActions.Length == 0 ? "" : DeadUpActions[rand() % DeadUpActions.Length];

    /// <summary>
    /// The sequence StateDeadNPC::vfunc_4 (statedead.cpp:224) plays: the boss flag of StateDeadNPCData, which CNpc::vfunc_125
    /// (@0x141091210) sets for a boss that dies without <paramref name="show"/>, plays "Dead_Idle_A"; otherwise
    /// CNpc::vfunc_123(0x34) (:760), the action <paramref name="picked"/> (m_strED0): the spawn pick (:539), or the one
    /// MakeDeadPhysXActor (:1777-1786) picks again for a killing hit that pushes the body (NpcDeathPush.PickDeadAction).
    /// </summary>
    public string DeadSequence(bool show, string picked) => !show && IsBoss ? "Dead_Idle_A" : picked;

    /// <summary>CNpcData::IsBoss: friendly 0 and class 3 or more.</summary>
    public bool IsBoss => Friendly == 0 && Class >= 3;
    /// <summary>Property tag 5.</summary>
    public bool HasDamagedHpBarTag => HasTag("damaged_hp_upper_hp_bar");
    /// <summary>Property tag 1: the head hp bar uses rank 10.</summary>
    public bool BigHpBar => HasTag("big_hp_bar");
    /// <summary>Property tag 2: the head hp bar is shown from spawn.</summary>
    public bool AlwaysDisplayHpBar => HasTag("always_display_hp_bar");
    /// <summary>CNpcData::HasPropertyTag(0x1a) "ignore_talk_distance" (npcdata.cpp:1381): CNpc::IsInTalkRange is always true.</summary>
    public bool IgnoreTalkDistance => HasTag("ignore_talk_distance");

    /// <summary>CNpcData::HasPropertyTag(0x13) "terrain_physx" (npcdata.cpp:1367).</summary>
    public bool TerrainPhysx => HasTag("terrain_physx");
    /// <summary>
    /// CNpc::NxTerrainPhsyx (unit_14108e1e0_npcactorandvibrate.cpp:2293) makes a terrain-group body box for an npc with
    /// <see cref="TerrainPhysx"/> and a "box" collision shape, and for no other npc.
    /// </summary>
    public bool HasTerrainBox => TerrainPhysx && CollisionShape == "box";

    /// <summary>A property tag, matched as the client's tag parser does (CompareNoCase). A plain loop: the open talk's range
    /// check asks it every frame, and a capturing lambda would allocate each time.</summary>
    public bool HasTag(string tag)
    {
        foreach (var t in PropertyTags)
            if (t.Equals(tag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
    /// <summary>Property tag 4: the target HP bar comes up at spawn and has no timer (UIUpperHpBar's boss form).</summary>
    public bool AlwaysDisplayUpperHpBar => HasTag("always_display_upper_hp_bar");
    /// <summary>
    /// Property tag 0x11 "fixed_big_monster" (CNpcData::HasPropertyTag(0x11)): a hit on this npc keeps the packet's hit point
    /// (FUN_14145e1a0's attach branch, magicdata.cpp:866) and the damage number appears there (CDamageRecord m_kPos,
    /// scenestategame.cpp:5645; UIDamageText::FUN_141911e90 uses a non-zero point over the Eff_Damage anchor).
    /// </summary>
    public bool FixedBigMonster => HasTag("fixed_big_monster");
    /// <summary>Property tag 3: the target frame shows "?" for the level.</summary>
    public bool HideHpBarLevel => HasTag("hide_hpbar_level");
    /// <summary>CNpc::vfunc_79, the level on the target frame: 0 (shown as "?") with <see cref="HideHpBarLevel"/>, else the level.</summary>
    public int HpBarLevel => HideHpBarLevel ? 0 : Level;
    /// <summary>
    /// NpcDataCli::GetClassConstant, the name tag colour of the row: NameTagColorFriendly for friendly rows, else by class:
    /// 1 NameTagColorMob, 3 and 7 NameTagColorNamed, 4 and 6 NameTagColorBoss; null for any other class (the colour 0).
    /// The global client (<paramref name="global"/>, @0x1403fd670) has a colour for class 2, NameTagColorLeader (named @0x14025eaf8);
    /// the Korean data has the row too, but the Korean client does not use it.
    /// </summary>
    public string ClassColorKey(bool global = false) => Friendly != 0 ? "NameTagColorFriendly" : Class switch
    {
        1 => "NameTagColorMob",
        2 when global => "NameTagColorLeader",
        3 or 7 => "NameTagColorNamed",
        4 or 6 => "NameTagColorBoss",
        _ => null,
    };

    /// <summary>
    /// CNpc's per-frame name tag colour: an npc hostile to the local player (CNpc::vfunc_122) shows NameTagColorDead once
    /// dead, else <see cref="ClassColorKey"/>; any other npc shows NameTagColorFriendly.
    /// </summary>
    public string TagColorKey(bool hostile, bool dead, bool global = false) =>
        !hostile ? "NameTagColorFriendly" : dead ? "NameTagColorDead" : ClassColorKey(global);

    /// <summary>The npc's effect dummy of this name (exact case), or null.</summary>
    public EffectDummy Dummy(string name) => EffectDummyTable.Find(EffectDummies, name);
}

/// <summary>All npc rows of the player's data, read lazily from the Xml pack.</summary>
public sealed class NpcTable
{
    readonly Dictionary<int, NpcRow> rows = new();
    public int Count => rows.Count;

    /// <summary>The npc rows, their names and titles read in <paramref name="language"/> (a string folder such as "kr",
    /// the client's g_strLocaleDir2) first, then en and kr as <see cref="GameStrings"/> does.</summary>
    public NpcTable(PackSet packs, string language = null) : this(packs, EffectDummyTable.Load(packs), language) { }

    /// <summary>The set's table in the language it was last asked in.</summary>
    sealed class Slot
    {
        public string Language;
        public Lazy<NpcTable> Table;
    }

    static readonly PackCache<System.Runtime.CompilerServices.StrongBox<Slot>> shared = new();

    /// <summary>The table build of <see cref="For"/> (<see cref="Cached"/>); a test may make it fail.</summary>
    internal static Func<PackSet, string, NpcTable> Build = Cached;

    const string CachePiece = "npctable";
    static string CacheBuild => Cache.CacheStore.Build(typeof(NpcTable).Assembly);

    /// <summary>The cache configuration: the string languages the names are read in, in order, and the feature levels the
    /// rows' environments are picked by.</summary>
    static string CacheConfig(PackSet packs, string language) =>
        $"{string.Join(",", new GameStrings(packs, language ?? "en").Languages)}|{Ms2.Ui.LobbyFeatures.Stamp(packs)}";

    /// <summary>
    /// The table from the install's file (<see cref="Cache.CacheStore"/>, keyed by the Xml archive's hashes, the languages,
    /// the feature levels and the build of this code), else parsed and the file written. Reading every npc file and the
    /// names took 126 MB (KMS) to 238 MB (GMS2) of allocations and 0.2 to 0.5 s of a worker on each session's first field;
    /// the file (2.3 MB for KMS, read in 50 to 70 ms) is the rows as the parse leaves them (their shared values stay
    /// shared). MS2_UICACHE=off parses; =check parses too and warns on the first difference.
    /// </summary>
    static NpcTable Cached(PackSet packs, string language) =>
        Cache.CacheStore.Load(packs, CachePiece, CacheConfig(packs, language), CacheBuild, () => new NpcTable(packs, language), _ => { });

    /// <summary>Writes the cache file of <paramref name="language"/>'s table when it is missing (the setup step); true when written.</summary>
    public static bool BuildCache(PackSet packs, string language, Cache.CacheStore cache) =>
        cache.Ensure(CachePiece, CacheConfig(packs, language), CacheBuild, () => new NpcTable(packs, language));

    /// <summary>
    /// The one table of a data set: the client reads its npc table once (the CNpcDataTable singleton, npcdata.h:385-392,
    /// LoadNpcCache @0x1406ce4a0, NeedsLoad @0x1406cedb0), not on each field enter, so the read of every npc file (GMS2's per-file
    /// set above all) is paid once per PackSet. Its names are in the client's one string locale (g_strLocaleDir2), so every user
    /// asks in the same language (the game's string language) and the set keeps only the table of the language last asked: a
    /// language change builds the new one and lets the old one go, never two resident. Nothing changes a table after its build,
    /// so the users (the field's npcs, the replay, the quest guide, the field contents) read the same one. A null language is
    /// en, as in the constructor; the table belongs to the PackSet object (compared by reference), so another Data folder has
    /// its own. A caller during the build waits for it (a field enter's prefetch may be building it); a build that throws is
    /// dropped, so the next call builds again instead of throwing the kept exception on every field enter.
    /// A second language's build runs in play only after the player changed the language (ours: GameOptions.SwitchLanguageNow, on
    /// login and character select; the client's is in use until a restart, CGameOption::LoadLanguageOption gameoption.cpp:1821-1849).
    /// Every game caller asks in the string language, so that build is the next field load's (FieldContents.Prefetch, the npc
    /// spawn) under the loading cover. A caller asking another language (the dev check scenes ask en) pays a whole build outside
    /// any cover: GMS2's npc/ fold alone is about 3 s once the load's collection has freed it.
    /// </summary>
    public static NpcTable For(PackSet packs, string language = null)
    {
        string lang = language ?? "en";
        var box = shared.GetValue(packs, _ => new System.Runtime.CompilerServices.StrongBox<Slot>());
        Slot slot;
        lock (box)
        {
            if (box.Value?.Language != lang)
                box.Value = new Slot { Language = lang, Table = new Lazy<NpcTable>(() => Build(packs, lang)) };
            slot = box.Value;
        }
        try { return slot.Table.Value; }
        catch
        {
            lock (box) if (box.Value == slot) box.Value = null;
            throw;
        }
    }

    /// <summary>
    /// The set's table as <see cref="For"/> holds it, in the language it was last asked in, or null when none was asked for (it
    /// builds nothing; a build in progress is waited for). For a reader of the columns no language changes (friendly, class):
    /// asking <see cref="For"/> in its own language would build a second table and drop the game's, and reading the rows itself
    /// reads GMS2's npc/ folder again once a collection freed that document (PerFileTable.Rows holds it weakly).
    /// </summary>
    public static NpcTable Held(PackSet packs)
    {
        if (!shared.TryGetValue(packs, out var box)) return null;
        Slot slot;
        lock (box) slot = box.Value;
        if (slot == null) return null;
        try { return slot.Table.Value; }
        catch { return null; }      // For drops a failed build; the caller reads the rows itself
    }

    public NpcTable(PackSet packs, EffectDummyTable effectDummies, string language = null) : this(packs, effectDummies, language, share: true) { }

    /// <summary>The table, its repeated values shared (<see cref="Share"/>) or, for a comparison, each row with its own.</summary>
    internal NpcTable(PackSet packs, EffectDummyTable effectDummies, string language, bool share)
    {
        var dummies = effectDummies?.Default ?? Array.Empty<EffectDummy>();
        Func<XElement, XElement> pick = n => Ms2.Ui.FeatureElements.SelectEnvironment(packs, n);
        var files = packs.List("Xml").Where(n => n.StartsWith("npcdata/", StringComparison.OrdinalIgnoreCase) && n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)).ToList();
        if (PerFileTable.Choose(files.Count > 0, () => null, () => PerFileTable.Rows(packs, "npc/", "npc")) is { } perFile)      // GMS2: npc/<aa>/<bb>/<id>.xml
            foreach (var n in perFile.Root.Elements("npc"))
                if (ParseRow(n, dummies, pick) is { } row) rows[row.Id] = row;
        foreach (var entry in files)
        {
            XDocument x;
            try { x = PackXml.Parse(packs.Read("Xml", entry)); } catch { continue; }
            foreach (var n in x.Descendants("npc"))
                if (ParseRow(n, dummies, pick) is { } row) rows[row.Id] = row;
        }
        LoadNames(new GameStrings(packs, language ?? "en"));
        if (share) Share(rows.Values);
    }

    /// <summary>
    /// One object per repeated value over the rows, once after the load: the attribute strings (portraits, models, effects,
    /// icons: KMS 8,295 rows hold ~5 MB of them, 0.7 MB distinct), the action and tag lists, the effect dummies and the dummy
    /// lists. Nothing reads a row's lists or dummies to change them (the dummy merge clones before it parses), so a shared
    /// value reads as the copy it replaces. The names and titles stay as the string tables hold them.
    /// </summary>
    internal static void Share(IEnumerable<NpcRow> rows)
    {
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        var lists = new Dictionary<string[], string[]>(SameStrings.Instance);
        var dummies = new Dictionary<EffectDummy, EffectDummy>(SameDummy.Instance);
        var dummyLists = new Dictionary<EffectDummy[], EffectDummy[]>(SameDummyList.Instance);
        string S(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(strings, v, out bool had);
            return had ? slot : slot = v;
        }
        string[] L(string[] v)
        {
            if (v == null || v.Length == 0) return v;
            for (int i = 0; i < v.Length; i++) v[i] = S(v[i]);
            ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(lists, v, out bool had);
            return had ? slot : slot = v;
        }
        foreach (var r in rows)
        {
            r.Kfm = S(r.Kfm); r.CollisionShape = S(r.CollisionShape); r.CorpseEffect = S(r.CorpseEffect);
            r.MinimapIcon = S(r.MinimapIcon); r.Icon = S(r.Icon); r.ShopIcon = S(r.ShopIcon); r.Illust = S(r.Illust); r.Portrait = S(r.Portrait);
            r.SoundStart = S(r.SoundStart); r.SoundEnd = S(r.SoundEnd); r.SoundDead = S(r.SoundDead);
            r.DeadEffect = S(r.DeadEffect); r.DamageEffect = S(r.DamageEffect); r.CreateEffect = S(r.CreateEffect); r.KeepEffect = S(r.KeepEffect);
            r.RegenEffect = S(r.RegenEffect); r.RankIcon = S(r.RankIcon); r.InteractFunction = S(r.InteractFunction);
            r.InteractCastingAnimation = S(r.InteractCastingAnimation);
            r.PropertyTags = L(r.PropertyTags); r.IdleActions = L(r.IdleActions); r.MoveActions = L(r.MoveActions);
            r.DeadDefaultActions = L(r.DeadDefaultActions); r.DeadUpActions = L(r.DeadUpActions);
            if (r.EffectDummies is not { Count: > 0 } ds) continue;
            var list = new EffectDummy[ds.Count];
            for (int i = 0; i < list.Length; i++)
            {
                var d = ds[i];
                ref var slot = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(dummies, d, out bool had);
                if (!had) { d.Name = S(d.Name); d.ParentNode = S(d.ParentNode); slot = d; }
                list[i] = slot;
            }
            ref var shared = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(dummyLists, list, out bool hadList);
            r.EffectDummies = hadList ? shared : shared = list;
        }
    }

    /// <summary>Two string lists with the same items in the same order (ordinal).</summary>
    internal sealed class SameStrings : IEqualityComparer<string[]>
    {
        public static readonly SameStrings Instance = new();
        public bool Equals(string[] a, string[] b) => a.AsSpan().SequenceEqual(b);
        public int GetHashCode(string[] a)
        {
            var h = new HashCode();
            foreach (var s in a) h.Add(s, StringComparer.Ordinal);
            return h.ToHashCode();
        }
    }

    /// <summary>Two effect dummies a reader cannot tell apart: every field, the floats by their bits.</summary>
    internal sealed class SameDummy : IEqualityComparer<EffectDummy>
    {
        public static readonly SameDummy Instance = new();
        static int B(float f) => BitConverter.SingleToInt32Bits(f);
        static bool V(System.Numerics.Vector3 a, System.Numerics.Vector3 b) => B(a.X) == B(b.X) && B(a.Y) == B(b.Y) && B(a.Z) == B(b.Z);
        public bool Equals(EffectDummy a, EffectDummy b) => ReferenceEquals(a, b) || a != null && b != null
            && string.Equals(a.Name, b.Name, StringComparison.Ordinal) && string.Equals(a.ParentNode, b.ParentNode, StringComparison.Ordinal)
            && a.ApplyWorldTransform == b.ApplyWorldTransform && a.ApplyLocalScale == b.ApplyLocalScale
            && V(a.Translate, b.Translate) && V(a.Rotation, b.Rotation) && B(a.Scale) == B(b.Scale);
        public int GetHashCode(EffectDummy d) => HashCode.Combine(d.Name, d.ParentNode, B(d.Translate.X), B(d.Translate.Y), B(d.Translate.Z), B(d.Scale));
    }

    /// <summary>Two dummy lists holding the same dummy objects in the same order.</summary>
    internal sealed class SameDummyList : IEqualityComparer<EffectDummy[]>
    {
        public static readonly SameDummyList Instance = new();
        public bool Equals(EffectDummy[] a, EffectDummy[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!ReferenceEquals(a[i], b[i])) return false;
            return true;
        }
        public int GetHashCode(EffectDummy[] a)
        {
            var h = new HashCode();
            foreach (var d in a) h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(d));
            return h.ToHashCode();
        }
    }

    /// <summary>A comma list of ints (XmlTokenList): skill ids, levels, buff codes, corpse rotations; the tokens that are not numbers are left out.</summary>
    static int[] SkillIdList(string ids)
    {
        if (string.IsNullOrWhiteSpace(ids)) return Array.Empty<int>();
        var list = new List<int>();
        foreach (var t in ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (int.TryParse(t, out int v)) list.Add(v);
        return list.ToArray();
    }

    /// <summary>
    /// One &lt;npc id&gt; element of an npcdata file: its &lt;environment&gt; read into a row, with the default effect dummies
    /// merged with the npc's own; null without an id or an environment.
    /// </summary>
    public static NpcRow ParseRow(XElement n, IReadOnlyList<EffectDummy> defaultDummies) => ParseRow(n, defaultDummies, null);

    /// <summary>
    /// <see cref="ParseRow(XElement, IReadOnlyList{EffectDummy})"/> with the client's environment pick: the npc file's several
    /// &lt;environment locale feature&gt; rows are folded by FUN_14028f8d0 (CNpcData::Load, npcdata.cpp:776), the client's locale
    /// and enabled features only, not the first row. <paramref name="pickEnvironment"/> null takes the first &lt;environment&gt;.
    /// </summary>
    public static NpcRow ParseRow(XElement n, IReadOnlyList<EffectDummy> defaultDummies, Func<XElement, XElement> pickEnvironment)
    {
        if (!int.TryParse((string)n.Attribute("id"), out int id)) return null;
        var env = pickEnvironment != null ? pickEnvironment(n) : n.Element("environment");
        if (env == null) return null;
        // the recorded GMS2 data keeps the npc's basic attributes (friendly, class, hpBar, defenceMaterial, level, portrait ...) in a child
        // <basic>; the npcdata rows carry them on <environment>. The environment's own attributes win. The row element may be in a
        // shared tree (PerFileTable.Rows is read only and read by several tables at once), so the merge goes on a copy.
        if (env.Element("basic") is { } basic && basic.Attributes().Any(at => env.Attribute(at.Name) == null))
        {
            env = new XElement(env);
            foreach (var at in basic.Attributes()) if (env.Attribute(at.Name) == null) env.SetAttributeValue(at.Name, at.Value);
        }
        var model = env.Element("model");
        var speed = env.Element("speed");
        var shadow = env.Element("shadow");
        var row = new NpcRow
        {
            Id = id,
            Friendly = Int(env, "friendly"),
            Class = (string)env.Attribute("class") is { } cls && int.TryParse(cls, out var c) ? c : 1,     // CNpcData m_nClass, 1 when absent
            Gender = Int(env, "gender"),
            PropertyTags = ((string)env.Attribute("propertyTags") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            SoundStart = (string)env.Attribute("npcSoundStart"), SoundEnd = (string)env.Attribute("npcSoundEnd"), SoundDead = (string)env.Attribute("npcSoundDead"),
            DeadEffect = (string)env.Attribute("deadEffect"), DamageEffect = (string)env.Attribute("damageEffect"),
            CreateEffect = (string)env.Attribute("createEffect"), KeepEffect = (string)env.Attribute("keepEffect"),
            RegenEffect = (string)env.Attribute("regenEffect"),
            DropHeight = Flt(env.Element("dropiteminfo"), "dropHeight", 0f), DropDistanceBase = Flt(env.Element("dropiteminfo"), "dropDistanceBase", 50f),
            DropDistanceRandom = (int)Flt(env.Element("dropiteminfo"), "dropDistanceRandom", 100f), FireVelocity = Flt(env.Element("dropiteminfo"), "fireVelocity", 100f),
            BossSoundDistance = Flt(env, "bossSoundDistance", 2000f), BossSoundEndDistance = Flt(env, "bossSoundEndDistance", 3000f),
            Kfm = (string)model?.Attribute("kfm"),
            SkillIds = SkillIdList((string)env.Element("skill")?.Attribute("ids")),
            SkillLevels = SkillIdList((string)env.Element("skill")?.Attribute("levels")),
            BuffIds = SkillIdList((string)env.Element("additionalEffect")?.Attribute("codes")),
            BuffLevels = SkillIdList((string)env.Element("additionalEffect")?.Attribute("levels")),
            Scale = Flt(model, "scale", 1f),
            // CNpcData::LoadXml reads these four off <model> (npcdata.cpp:1524-1527, 0 when absent). GMS2's npc files keep them in
            // <shadow scale> and <speed rotation walk run> (no GMS2 file has them on <model>, no KMS row has those children; over the
            // 10,641 npcs both sets hold, rotation agrees on all 10,266 the KMS rows set, walk, run and shadow on all but 2 or 3):
            // those are read when <model> has none.
            // Without them every GMS2 npc has rotationSpeed 0 and never turns toward a sync block's yaw (NpcLayer.Turn).
            // STILL-OPEN: the GMS2 client's npc reader is not in the restored source; the mapping is read from the data.
            ShadowScale = Flt(model, "shadowScale", Flt(shadow, "scale", 0f)),
            WalkSpeed = Flt(model, "walkSpeed", Flt(speed, "walk", 0)),
            RunSpeed = Flt(model, "runSpeed", Flt(speed, "run", 0)),
            AniSpeed = Flt(model, "anispeed", 1f),
            SpawnAlphaAnimation = int.TryParse((string)model?.Attribute("spawnAlphaAnimation"), out var spawnAlpha) ? spawnAlpha : 1,
            RotationSpeed = Flt(model, "rotationSpeed", Flt(speed, "rotation", 0)),
            CapsuleHeight = Flt(env.Element("capsule"), "height", 150f),
            CapsuleRadius = Flt(env.Element("capsule"), "radius", 25f),
            CapsuleIgnore = Int(env.Element("capsule"), "ignore") != 0,
            CollisionShape = (string)env.Element("collision")?.Attribute("shape") ?? "",
            CollisionWidth = Flt(env.Element("collision"), "width", 0),
            CollisionDepth = Flt(env.Element("collision"), "depth", 0),
            CollisionHeight = Flt(env.Element("collision"), "height", 0),
            CollisionWidthOffset = Int(env.Element("collision"), "widthOffset"),
            CollisionDepthOffset = Int(env.Element("collision"), "depthOffset"),
            CollisionHeightOffset = Int(env.Element("collision"), "heightOffset"),
            NodeCollisions = env.Element("nodeCollisions")?.Elements("collision")
                .Select(c => new NpcNodeCollision((string)c.Attribute("targetNode") ?? "", Vec(c, "volume"), Vec(c, "offset"))).ToArray()
                ?? Array.Empty<NpcNodeCollision>(),
            CorpseHitAble = Int(env.Element("corpse"), "hitAble") != 0,
            CorpseWidth = Flt(env.Element("corpse"), "width", 0),
            CorpseHeight = Flt(env.Element("corpse"), "height", 0),
            CorpseDepth = Flt(env.Element("corpse"), "depth", 0),
            CorpseAdded = Flt(env.Element("corpse"), "added", 0),
            CorpseOffsetNametag = Flt(env.Element("corpse"), "offsetNametag", 0),
            CorpseRotation = SkillIdList((string)env.Element("corpse")?.Attribute("rotation")),
            CorpseEffect = (string)env.Element("corpse")?.Attribute("corpseEffect"),
            AttackDamage = Int(env, "attackDamage") != 0,
            DefenceMaterial = Int(env, "defenceMaterial"),
            Nametag = Int(env, "nametag") != 0,
            Kind = Int(env, "kind"),
            Illust = (string)env.Attribute("illust"),
            Portrait = (string)env.Attribute("portrait"),
            Minimap = (string)env.Attribute("minimap") is not ("0" or "false" or "False"),      // CNpcData: true unless set off
            MinimapIcon = (string)env.Attribute("minimapIconName"),
            Icon = (string)env.Attribute("iconName") ?? "",
            ShopIcon = (string)env.Attribute("shopIconName") ?? "",
            HpBar = EffectDummy.Bool(env, "hpBar", false),
            Level = (string)env.Attribute("level") is { } lv && ushort.TryParse(lv, out var l) ? l : 1,
            Hp = long.TryParse((string)env.Element("stat")?.Attribute("hp"), out var hp) ? hp : 0,
            Race = ParseRace((string)env.Attribute("raceString")),
            EffectDummies = EffectDummyTable.MergeNpc(defaultDummies, env),
        };
        if (env.Element("interact") is { } ia)
        {
            row.InteractFunction = (string)ia.Attribute("interactFunction") ?? "";
            row.InteractCastingAnimation = (string)ia.Attribute("interactCastingAnimation") ?? "";
            row.InteractCastingTime = Int(ia, "interactCastingTime");
            row.InteractCoolTime = Int(ia, "interactCoolTime");
            row.InteractShowCastingBar = EffectDummy.Bool(ia, "interactIsShowCastingBar", true);
        }
        row.TalkAni = EffectDummy.Bool(env, "talkAni", true);
        row.EmotionId = Int(env, "emotionID");
        row.RankIcon = (string)env.Attribute("rankIcon") ?? "";
        row.CheckCameraDistance = Flt(env, "checkCameraDistance", 0f);
        row.ExtraCameraDistance = Flt(env, "extraCameraDistance", 0f);
        row.BossNotify = EffectDummy.Bool(env, "bossNotify", false);
        row.ModelOffset = Vec(model, "offset");
        row.NpcAttackGroup = Int(env, "npcAttackGroup");
        row.NpcDefenseGroup = Int(env, "npcDefenseGroup");
        row.HitImmune = Int(env, "hitImmune");
        row.RotationDisabled = EffectDummy.Bool(env, "rotationDisabled", false);
        if (env.Element("distance") is { } distance)                                   // CNpcData::LoadXml FirstChild("distance")
        {
            row.Avoid = Flt(distance, "avoid", 0);
            row.Sight = Flt(distance, "sight", 0);
            row.SightHeightUp = Flt(distance, "sightHeightUP", 0);
            row.SightHeightDown = Flt(distance, "sightHeightDown", 0);
            row.CustomLastSightRadius = Flt(distance, "customLastSightRadius", 0);
            row.CustomLastSightHeightUp = Flt(distance, "customLastSightHeightUp", 0);
            row.CustomLastSightHeightDown = Flt(distance, "customLastSightHeightDown", 0);
        }
        row.DamagedVibrateDuration = Flt(env, "damagedVibrateDuration", 0);
        row.DamagedVibrateAmp = Flt(env, "damagedVibrateAmp", 0);
        row.DamagedColorScale = Flt(env, "damagedColorScale", 2f);
        var look = env.Element("lookattarget");
        row.LookAtMyPcWhenTalking = EffectDummy.Bool(env, "lookAtMyPCWhenTalking", look == null || EffectDummy.Bool(look, "lookAtMyPCWhenTalking", true));
        row.UseTalkMotion = EffectDummy.Bool(env, "useTalkMotion", look == null || EffectDummy.Bool(look, "useTalkMotion", true));
        if (env.Element("dead") is { } dead)
        {
            row.DeadDefaultActions = ((string)dead.Attribute("defaultaction") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            row.DeadUpActions = ((string)dead.Attribute("upaction") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        }
        if (env.Element("push") is { } push)
        {
            row.PushBack = Flt(push, "back", 0);
            row.PushUp = Flt(push, "up", 0);
            row.PushKnockback = Flt(push, "knockback", 0);
        }
        var normal = env.Element("normal");
        row.IdleActions = ((string)normal?.Attribute("action") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return row;
    }

    /// <summary>The race names by <see cref="NpcRow.Race"/>, also the ids of the race name string table (racename.xml).</summary>
    public static readonly string[] RaceKeys = { null, "unknown", "plant", "animal", "bug", "mystic", "spirit", "fairy", "combine", "undead", "devil", "machine", "creature" };

    /// <summary>The npc data's raceString (FUN_14021c7c0): one of <see cref="RaceKeys"/> in any case, else 0.</summary>
    public static int ParseRace(string value)
    {
        if (value == null) return 0;
        for (int i = 1; i < RaceKeys.Length; i++) if (value.Equals(RaceKeys[i], StringComparison.OrdinalIgnoreCase)) return i;
        return 0;
    }

    /// <summary>
    /// The target frame's type text (UIUpperHpBar, string table 17 "raceName" by the npc's race): the race's name in
    /// racename.xml, or null for race 0 or a race the table lacks.
    /// </summary>
    public static string RaceName(IReadOnlyDictionary<string, string> raceNames, int race) =>
        race > 0 && race < RaceKeys.Length && raceNames != null && raceNames.TryGetValue(RaceKeys[race], out var n) ? n : null;

    /// <summary>
    /// Fills the row names, titles and function names from the npcName, npcTitle and npcFunctionName string tables, the first two being the tables <c>FUN_1401aa6a0</c> reads
    /// (arcademaindata.cpp:60-73): <see cref="GameStrings.Table"/>, so a row with no text or one the data does not offer (locale,
    /// feature) is not kept, a language's placeholder is replaced by the next language's text, and an empty row of the first
    /// language does not hide the text of a later one (stringtable.cpp:1102). A marker no language has real text for is no
    /// text, never the raw key. A row the tables lack keeps null.
    /// </summary>
    void LoadNames(GameStrings strings)
    {
        var names = strings.Shared("npcname");
        var titles = strings.Shared("npctitle");
        var functions = strings.Shared("npcfunctionname");
        foreach (var (id, row) in rows)
        {
            string key = id.ToString(CultureInfo.InvariantCulture);
            if (names.TryGetValue(key, out var name)) row.Name = name;
            if (titles.TryGetValue(key, out var title)) row.Title = title;
            if (functions.TryGetValue(key, out var function)) row.Function = function;
        }
    }

    /// <summary>XmlGetAttr of an efd::Point3: "x,y,z", zero when absent (the NodeCollision ctor's zero).</summary>
    static System.Numerics.Vector3 Vec(XElement e, string a)
    {
        var p = ((string)e?.Attribute(a) ?? "").Split(',', StringSplitOptions.TrimEntries);
        float F(int i) => i < p.Length && float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0f;
        return new System.Numerics.Vector3(F(0), F(1), F(2));
    }
    static int Int(XElement e, string a) => int.TryParse((string)e?.Attribute(a), out int v) ? v : 0;
    static float Flt(XElement e, string a, float def) => float.TryParse((string)e?.Attribute(a), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : def;

    public NpcRow Find(int id) => rows.GetValueOrDefault(id);

    /// <summary>Every row, in no set order.</summary>
    public IEnumerable<NpcRow> Rows => rows.Values;
}
