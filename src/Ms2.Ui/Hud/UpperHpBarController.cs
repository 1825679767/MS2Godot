using System.Globalization;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUpperHpBar (ms2/client/ms2/uiupperhpbar.cpp, "UpperHpBar"), the C++ side of uiupperhpbar: the target HP bar at the
/// top of the screen. Four entities (accumulated damage, boss, elite, normal), each a clip the movie's createHpBar makes
/// on first use and fed through setHP / update / destroyEntity; the movie tweens, times out and hides them. Each entity
/// keeps a buff strip per actor (an ASEffectManager in the clip's m_gauge) that the actors' AdditionalCliLists fill
/// (<see cref="AddBuff"/>, <see cref="UpdateBuff"/>, <see cref="RemoveBuff"/>).
/// </summary>
public sealed class UpperHpBarController : UiController, Skills.IUpperBuffPanel
{
    public override string Movie => "uiupperhpbar";

    /// <summary>
    /// The strips' effect clip (export_additional_effect, which ASEffect::BindChildren makes with CreateObject, aseffect.cpp:99)
    /// is defined only in component_v1, which uiupperhpbar does not import: the client finds it because the bar is loaded into
    /// the HUD root, where uimainplayerinfo (which imports component_v1, on both data sets) put its classes in the root VM's
    /// class table.
    /// </summary>
    public override IEnumerable<string> Libraries => new[] { "component_v1" };
    protected override string EntityMethod => "createHpBar";
    protected override bool IsDialog => false;          // a UIHeadUpDisplay
    public override int LoadLayer => CommonDepth.UpperHpBar;   // m_2c = 18 (uiupperhpbar.cpp:249)
    /// <summary>m_58 = 0 in the UIUpperHpBar ctor (uiupperhpbar.cpp:249): hidden at load (vfunc_8(m_58)).</summary>
    public override bool VisibleOnLoad => false;

    /// <summary>What the bar reads from an actor (PCBase / CNpc / PC).</summary>
    public sealed class Actor
    {
        public int ObjectId;
        public bool IsNpc, IsPc, Dead;
        /// <summary>CNpcData GetClass (4/6 boss slot, 3/7 elite slot) and property tags 4 (boss: no timer) and 5 (accumulated damage).</summary>
        public int NpcClass;
        public bool Tag4, Tag5;
        /// <summary>CNpcData::IsBoss (npcdata.cpp:819: not friendly, class 3 or more), MyPC::vfunc_112's attacker check, and
        /// the row's corpseHitAble (CNpc::vfunc_112 drops a hit on such a corpse).</summary>
        public bool IsBoss, CorpseHitAble;
        /// <summary>Stat 4 (HP): FUN_141670a00 the current (m_unk_1c0[2]), FUN_141670a30 the total max (m_unk_1c0[0]) and
        /// FUN_141670a60 the current before its last change (m_unk_508, which PCBase::SetCurrentStat @0x141670700 saves when
        /// the value changes, pcbase.cpp:2375-2380; 0 on a new actor, pcbase.cpp:799).</summary>
        public long Hp, MaxHp, PrevHp;
        /// <summary>CNpc FUN_141095270: the damage accumulated on an accumulated-damage npc.</summary>
        public long AccumDamage;
        /// <summary>vfunc_77 the name, vfunc_79 the level (0 for an npc with property tag 3, CNpc::vfunc_79); the type text
        /// (FUN_141b4d710, uiupperhpbar.cpp:412) is string table 6 by <see cref="SubJob"/> for a PC, 17 by <see cref="Race"/> for an npc.</summary>
        public string Name = "";
        /// <summary>The name is not a player's: vfunc_77 of a PC on a mount that shows its own name (PC::vfunc_77, pc.cpp:1527-1535).</summary>
        public bool NameOfMount;
        public int Level, SubJob, NpcId, Race;
        /// <summary>CNpc IsClass4Or6 &amp;&amp; vfunc_65 (the m_delayHide case of UpdateHp). vfunc_65 reads PCBase m_unk_160
        /// (pcbase.cpp:1284), the battle emotion; the field sets it from the npc's stance events.</summary>
        public bool DelayHide;

        /// <summary>The npc's row as the bar reads it (CNpcData through CNpc): class, property tags 4 and 5, IsBoss,
        /// corpseHitAble, the name (CNpc::vfunc_77, unit_14108e1e0_npcactorandvibrate.cpp:821: GetName when no m_strW918 is
        /// set), the level (vfunc_79, 0 with tag 3) and the race. STILL-OPEN: m_strW918's writer is not recovered, so an npc
        /// given its own name shows the row's.</summary>
        public void FromRow(Ms2.Formats.World.NpcRow row)
        {
            IsNpc = true; IsPc = false; NpcId = row.Id; NpcClass = row.Class;
            Tag4 = row.AlwaysDisplayUpperHpBar; Tag5 = row.HasDamagedHpBarTag; IsBoss = row.IsBoss; CorpseHitAble = row.CorpseHitAble;
            Name = row.Name ?? ""; Level = row.HpBarLevel; Race = row.Race;
        }
    }

    /// <summary>The field's actors as the bar reads them, by object id: filled by the field (<see cref="Track"/>) from the
    /// add packet and its stat, hit and death events, dropped when the actor leaves (<see cref="Untrack"/>).</summary>
    readonly Dictionary<int, Actor> actors = new();

    /// <summary>WorldService::FindObjectById: the tracked actors unless a test hands its own.</summary>
    public Func<int, Actor> FindActor;

    /// <summary>Streamer mode switched: the players on the bars again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities)
            if (e.Bar != null) { if (FindActor(e.Id) is { IsPc: true } pc) e.Bar.Rename(DrawnName(pc)); }
            else if (e.NameField != null && FindActor(e.Id) is { IsPc: true } a) Host.Set(e.NameField, "text", DrawnName(a));
    }

    /// <summary>A player's name as streamer mode draws it; an npc's and a mount's stay.</summary>
    string DrawnName(Actor a) => a.IsPc && !a.NameOfMount ? ShownName(a.Name) : a.Name;

    public UpperHpBarController() => FindActor = id => actors.TryGetValue(id, out var a) ? a : null;

    /// <summary>The tracked actor of the object id, made on first use (the field fills its fields).</summary>
    public Actor Track(int objectId)
    {
        if (!actors.TryGetValue(objectId, out var a)) actors[objectId] = a = new Actor { ObjectId = objectId };
        return a;
    }

    /// <summary>The tracked actor of the object id, or null.</summary>
    public Actor Tracked(int objectId) => actors.TryGetValue(objectId, out var a) ? a : null;

    /// <summary>The actor left the field (the entity event's slot 2, <see cref="Remove"/>), then it is no longer found.
    /// If the lapenshard shield bar still shows this owner's buff and no matching shield remains on the actor's list to play
    /// its end animation (worldservice_1.cpp:3215-3216), hide the bar immediately.</summary>
    public void Untrack(int objectId)
    {
        if (!actors.Remove(objectId, out var a)) return;
        Remove(a);
        if (Lapenshard is { IsLoaded: true } ui && ui.Buff?.OwnerId == objectId && ShieldOf(objectId) != ui.Buff)
            ui.Hide();
    }

    /// <summary>The field changed: every tracked actor leaves, each as <see cref="Untrack"/>, and UILapenshardShieldBar
    /// (0x4f73) unloads unconditionally as in CUIService::FUN_141adad20(0x620001d) (uiservice.cpp:896).</summary>
    public void UntrackAll()
    {
        foreach (var a in actors.Values) Remove(a);
        actors.Clear();
        Lapenshard?.Hide();
    }

    /// <summary>
    /// A damage record's hit on <paramref name="targetId"/> by <paramref name="attackerId"/> (vfunc_112 of the target):
    /// <list type="bullet">
    /// <item>the own PC (MyPC::vfunc_112, mypc.cpp:4914-4933): the attacker npc, when it is a boss and alive, with its own id;</item>
    /// <item>an npc (CNpc::vfunc_112, unit_14108e1e0_npcactorandvibrate.cpp:777-782): nothing on a dead corpse-hittable npc, else</item>
    /// <item>any other actor (PCBase::vfunc_112, pcbase.cpp:2867-2884): the bar's Hit with the attacker id.</item>
    /// </list>
    /// </summary>
    public void Damaged(int targetId, int attackerId, int selfId)
    {
        if (targetId == selfId)
        {
            if (FindActor(attackerId) is { IsNpc: true, IsBoss: true, Dead: false } boss) Hit(boss, attackerId);
            return;
        }
        if (FindActor(targetId) is not { } a) return;
        if (a.IsNpc && a.Dead && a.CorpseHitAble) return;
        Hit(a, attackerId);
    }

    /// <summary>CNpc spawn (unit_14108e1e0_npcactorandvibrate.cpp:578-580): a living npc with property tag 4 brings its bar up
    /// as a hit by <see cref="LocalTargetId"/>.</summary>
    public void Spawned(int objectId)
    {
        if (FindActor(objectId) is { IsNpc: true, Tag4: true, Dead: false } a) Hit(a, LocalTargetId);
    }
    /// <summary>g_upperTargetId: the attacker id a hit must come from to bring a new target up.</summary>
    public int LocalTargetId;
    /// <summary>CUIService IsDialogOpen(0x4e96) || IsDialogOpen(0x4ec4): no target bar while either is open.</summary>
    public Func<bool> BlockingDialogOpen = () => false;
    /// <summary>IsUpperHpBarHidden (@gms 0x140dff580): the own field is a Mushking Royale field of the global client, which shows no
    /// target bar (uinametag.cpp:673-680).</summary>
    public Func<bool> OnSurvivalField = () => false;
    /// <summary>CGameOption status m_hp: the HP number on the bar.</summary>
    public bool DisplayHpValue = true;
    /// <summary>FUN_1401aa6a0(npcId) (uiupperhpbar.cpp:80,85): the text the accumulated-damage tag formats, the npc's
    /// "title name" (<see cref="GameTables.NpcNameWithTitle"/>) unless a test hands its own.</summary>
    public Func<int, string> AccumTagName;

    /// <summary>Unk_AcFindUI(0x4f73): the lapenshard shield bar the hit and the remove drive; null for none.</summary>
    public Skills.ILapenshardShieldBar Lapenshard;
    /// <summary>The actor's AdditionalCliList::GetShield (PCBase FUN_1416749a0's list) by object id: its effect whose shield has a
    /// uiType; null for none.</summary>
    public Func<int, Skills.AdditionalBuff> ShieldOf = _ => null;

    /// <summary>GetTickCountMs2: the buff strips' clock.</summary>
    public Func<uint> TickMs = () => (uint)Environment.TickCount;
    /// <summary>CGameOption status m_buff (DisplayOnlyMyEffectToMonster, +9): an npc's strip shows only the effects
    /// IsOwnerAlive passes (ASEffectManager::SetFilter). Set before the load; <see cref="SetBuffFilter"/> after it.</summary>
    public bool BuffFilter;
    /// <summary>Optional 3-way boss debuff filter override (Experimental -> Combat, Default follows <see cref="BuffFilter"/>).</summary>
    public CombatOptions.BossDebuffFilterMode BuffFilterOverride;
    /// <summary>Optional expiring buff/debuff icon pulse under 3s remaining (Experimental -> Combat, off by default).</summary>
    public bool ExpiringPulse;
    /// <summary>Upper HP number formatting mode (Experimental Combat option). Intentional improvement over the original
    /// client's raw-digit <c>GetHpBarValues</c> (@0x141b4a150, uiupperhpbar.cpp:67,79,84): defaults to
    /// <see cref="BossHpFormat.CompactPercent"/>; switchable live via <see cref="SetHpFormat"/>.</summary>
    public BossHpFormat HpFormat = BossHpFormat.CompactPercent;
    /// <summary>Client language id for thousands/decimal separators (<see cref="NumberText"/>); defaults to
    /// <see cref="NumberText.DefaultLanguage"/> ("," thousands, "." decimal, matching both KMS KR and GMS2 EN).</summary>
    public int NumberLanguage = NumberText.DefaultLanguage;

    /// <summary>UpperHpBarEntity (uiupperhpbar.cpp:85-200): m_id, m_hp, m_kind, m_visible, m_name, m_clip, m_gauge, m_pending
    /// (the buffs given before the clip, by key) and m_buffs (one ASEffectManager per actor id).</summary>
    sealed class Entity
    {
        public string Name; public int Kind;
        public int Id; public long Hp;
        public bool Visible;
        /// <summary>The slot's bar when the engine draws it (<see cref="Drawn"/>), null for the movie's.</summary>
        public NativeTargetBar Bar;
        public object Clip, Gauge, HpField, NameField, TypeField, TagField;
        public double HpBaseX, HpBaseW, HpCurW, TypeBaseW, TypeCurW;
        /// <summary>The numbers the last HP text was made from (<see cref="Values"/>), so <see cref="FitHpField"/> can make
        /// a shorter text of the same value when the full one does not fit beside the name.</summary>
        public long TextCur, TextMax; public bool TextPercent;
        public readonly Dictionary<int, Skills.AdditionalBuff> Pending = new();
        public readonly Dictionary<int, Strip> Buffs = new();
    }

    /// <summary>One m_buffs value: the ASEffectManager and its MovieClip (FUN_140e6cd80(2, "flash.display.MovieClip")).</summary>
    sealed class Strip
    {
        public BuffEffectManager Manager;
        public object Clip;
        public int LastIcons;
        /// <summary>Taken out of the gauge (<see cref="RemoveBuffDisplays"/>): the actor's icons are not shown any more.</summary>
        public bool Out;
    }

    // the constructor (:203): FUN_141b4c4c0 per slot, by kind
    readonly Entity[] entities =
    {
        new() { Name = "m_accumDamage", Kind = 0 }, new() { Name = "m_boss", Kind = 1 },
        new() { Name = "m_elite", Kind = 2 }, new() { Name = "m_normal", Kind = 3 },
    };
    Entity current;            // m_current

    /// <summary>OnLoadComplete (:209): initData({displayHpValue}), no current entity, then FUN_141b4ceb0 with the buff option.</summary>
    public override void OnLoadComplete()
    {
        if (!Drawn) Host.Invoke("initData", Host.Obj(("displayHpValue", DisplayHpValue)));
        int shown = Shown;
        current = null;
        LetGo();
        SetBuffFilter(BuffFilter);
        if (shown != 0 && FindActor(shown) is { Dead: false } target) Hit(target, LocalTargetId);
    }

    /// <summary>Loaded again in the other form while it runs (<see cref="UiController.PartHost"/>): what the slots hold belongs to
    /// the host that is gone. Each starts empty, with the effects of the actors still there waiting for its next clip.</summary>
    void LetGo()
    {
        foreach (var e in entities)
        {
            if (e.Clip == null) continue;
            foreach (var (owner, s) in e.Buffs)
                if (!s.Out && FindActor(owner) != null)
                    foreach (var b in s.Manager.Held) e.Pending[b.Key] = b;
            e.Buffs.Clear();
            e.Bar = null;
            e.Clip = e.Gauge = e.HpField = e.NameField = e.TypeField = e.TagField = null;
            e.HpBaseX = e.HpBaseW = e.HpCurW = e.TypeBaseW = e.TypeCurW = 0;
            (e.Id, e.Hp, e.Visible) = (0, 0, false);
        }
        barTicks = false;
        BossLayoutVersion++;
    }

    /// <summary>FUN_141b4ceb0 (uiupperhpbar.cpp:361) through UpperHpBarEntity::FUN_141b4b950 (:206): every strip of an actor that
    /// is an npc (WorldService::FindNpcById) takes the filter.</summary>
    public void SetBuffFilter(bool filter)
    {
        BuffFilter = filter;
        if (Host?.Entity == null) return;
        foreach (var e in entities)
            foreach (var (id, s) in e.Buffs)
                if (FindActor(id) is { IsNpc: true }) s.Manager.SetFilter(filter);
        BossLayoutVersion++;
    }

    /// <summary>Applies the optional 3-way boss debuff filter override live to every NPC strip.</summary>
    public void SetBuffFilterOverride(CombatOptions.BossDebuffFilterMode mode)
    {
        BuffFilterOverride = mode;
        if (Host?.Entity == null) return;
        foreach (var e in entities)
            foreach (var (id, s) in e.Buffs)
                if (FindActor(id) is { IsNpc: true }) s.Manager.SetFilterOverride(mode);
    }

    /// <summary>Applies the optional expiring buff/debuff pulse live to every strip.</summary>
    public void SetExpiringPulse(bool on)
    {
        ExpiringPulse = on;
        if (Host?.Entity == null) return;
        foreach (var e in entities)
            foreach (var s in e.Buffs.Values)
                s.Manager.SetExpiringPulse(on);
    }

    /// <summary>vfunc_43 (:269): the root aligned top centre (vfunc_2(1, 0, 0)) and shown through vfunc_4, the display
    /// flag only (no AS3 show event).</summary>
    public override void Layout(double stageW, double stageH)
    {
        // the movie's clip measures 1.2 across, whatever bar it shows, and the bars stand about its zero: the native clip, as wide
        // as the bar it shows, would go half a bar to the left
        if (PartHost != null) Host.Align(Host.Entity, 1, 0, 0, 1, 0);
        else Host.Align(Host.Entity, 1, 0, 0);
        Host.SetDisplayVisible(Host.Entity, true);
    }

    /// <summary>GetEntity (@0x141b4d170, :375-378): accumulated damage (tag 5), boss class 4/6 or a PC, elite class 3/7, else normal.</summary>
    Entity EntityOf(Actor a)
    {
        if (a.IsNpc) return entities[NpcHpBarRules.UpperSlot(a.NpcClass, a.Tag5)];
        return a.IsPc ? entities[1] : entities[3];
    }

    /// <summary>FUN_141b4d710 (uiupperhpbar.cpp:412): a PC's job name (string table 6 by sub job), an npc's race name
    /// (table 17 by race), else empty.</summary>
    string TypeText(Actor a) =>
        a.IsPc ? Model.Tables.JobNameOrEmpty(a.SubJob) : a.IsNpc ? Model.Tables.RaceName(a.Race) ?? "" : "";

    static string IdText(int id) => id.ToString(CultureInfo.InvariantCulture);   // FUN_141b4d690

    /// <summary>
    /// GetHpBarValues (:47): max and current HP (0 when dead) with formatted HP text (<see cref="HpFormat"/>; original
    /// client emits raw digits via <c>StringFormat(L"{0}", *cur)</c> at uiupperhpbar.cpp:67,79,84); for the
    /// accumulated-damage slot a tag-5 npc shows the damage past one bar (or what is left of the first) and its stage.
    /// </summary>
    (int Stage, long Cur, long Max, string HpText, string Shield) Values(Entity e, Actor a)
    {
        bool accum = e.Kind == 0;
        // the same values as CurOf; the texts are made only here, when the bar is set or its HP changed
        // *max = FUN_141670a60(4) (uiupperhpbar.cpp:61): the HP before its last change, what setHP gets as "prev"
        long max = a.PrevHp, cur = a.Dead ? 0 : a.Hp;
        e.TextCur = cur; e.TextMax = a.MaxHp; e.TextPercent = true;
        string hp = FormatHp(cur, a.MaxHp, showPercent: true), shield = "";
        int stage = 0;
        if (accum && a.IsNpc && a.Tag5)
        {
            long total = a.AccumDamage, unit = a.MaxHp;   // FUN_141670a30(4), uiupperhpbar.cpp:71
            stage = unit == 0 ? 0 : (int)(total / unit + 1);
            if (total > unit)
            {
                long over = total - unit;
                cur = unit == 0 ? 0 : over % unit;
                hp = FormatHp(over, unit, showPercent: false);
                e.TextCur = over; e.TextMax = unit; e.TextPercent = false;
                shield = Format("s_upper_hp_bar_accum_damage", AccumTag(a.NpcId));
            }
            else
            {
                cur = unit - total;
                hp = FormatHp(cur, unit, showPercent: true);
                e.TextCur = cur; e.TextMax = unit;
                shield = Format("s_upper_hp_bar_accum_damage_shield", AccumTag(a.NpcId));
            }
            max = cur;
        }
        return (stage, cur, max, hp, shield);
    }

    string FormatHp(long cur, long max, bool showPercent) =>
        CombatNumberOptions.FormatUpperHp(cur, max, HpFormat, showPercent,
            NumberText.ThousandsSeparator(NumberLanguage), NumberText.DecimalSeparator(NumberLanguage));

    /// <summary>Updates <see cref="HpFormat"/> live and refreshes any currently displayed upper HP bar immediately.</summary>
    public void SetHpFormat(BossHpFormat format)
    {
        if (HpFormat == format) return;
        HpFormat = format;
        if (Host?.Entity == null) return;
        foreach (var e in entities)
        {
            if (e.Clip == null || e.Id == 0 || !e.Visible) continue;
            if (FindActor(e.Id) is not { } a) continue;
            var (stage, cur, _, hp, shield) = Values(e, a);
            ShowUpdate(e, a, cur, hp, stage, shield);
            e.Hp = cur;
        }
    }

    /// <summary>The space kept between the drawn end of the name / race / tag text and the drawn start of the HP text.</summary>
    const double HpTextGap = 6;

    /// <summary>The drawn HP width the race text is cut to leave when it would reach the HP box itself.</summary>
    const double MinHpRoom = 48;

    /// <summary>
    /// Keeps the right-aligned <c>m_hp</c> text clear of the name, race and tag texts on its left. The movie places them
    /// itself (UpperHPBarEntity.setNameAndType: <c>m_type.x = m_name.x + m_name.textWidth + 5</c>, the shrunk width of a
    /// long name; setTagName puts <c>m_name</c> after <c>m_tag</c>; <c>m_hp</c> and <c>m_name</c> are TEXTAUTOSZ_SHRINK in
    /// configUI) and never moves <c>m_hp</c>. The client writes plain digits only (GetHpBarValues @0x141B4A150) and only
    /// shrinks them; <see cref="BossHpFormat.Raw"/> is that text, and keeps the movie's box exactly unless the digits would
    /// reach the name, when the box is narrowed so the movie's own shrink draws them smaller. The percent formats are ours
    /// and wider: their full text is kept when it fits (the box widens to the left into free space for long values); when it
    /// would reach the name or race we drop the "(P%)", then (Commas + %) use the compact number, and only then narrow the
    /// box the same way. That fallback is our choice, not the client's; the full text returns on the next HP text that
    /// fits. The right edge never moves. A race text that reaches the HP box itself is cut to leave
    /// <see cref="MinHpRoom"/> (one GMS2 elite of the whole list). Runs only when the HP text is written; it allocates only
    /// when it writes a shorter text.
    /// </summary>
    void FitHpField(Entity e)
    {
        if (e.HpField == null || e.HpBaseW <= 0) return;
        double maxW = e.Kind switch
        {
            0 => Math.Max(e.HpBaseW, 520),   // m_accumDamage (base 400 at x=342)
            1 => Math.Max(e.HpBaseW, 460),   // m_boss (base 305.4 at x=410.6, right edge 716)
            2 => Math.Max(e.HpBaseW, 280),   // m_elite (base 173 at x=316.25)
            _ => Math.Max(e.HpBaseW, 240),   // m_normal (base 180 at x=164.25)
        };
        double rightEdge = e.HpBaseX + e.HpBaseW;
        double leftEnd = 0;
        if (e.NameField != null) leftEnd = DrawnTextEnd(e.NameField);
        if (e.TagField != null && IsShown(e.TagField)) leftEnd = Math.Max(leftEnd, XOf(e.TagField) + WidthOf(e.TagField));
        // last resort, when the race text itself reaches the HP box (a name filling its box on a bar whose name starts far
        // right): cut the race field so MinHpRoom is left; the field's own width again otherwise. m_type is not an auto size
        // field, so its textWidth does not depend on its width and the uncut end is computed, not laid out again.
        if (e.TypeField != null && e.TypeBaseW > 0)
        {
            double typeW = e.TypeBaseW;
            if (HasText(e.TypeField))
            {
                double typeX = XOf(e.TypeField), typeTw = TextWidthOf(e.TypeField), limit = rightEdge - 2 - HpTextGap - MinHpRoom;
                if (typeX + 2 + Math.Min(typeTw, Math.Max(0, e.TypeBaseW - 4)) > limit) typeW = Math.Max(4, limit - typeX + 2);
                leftEnd = Math.Max(leftEnd, typeX + 2 + Math.Min(typeTw, Math.Max(0, typeW - 4)));
            }
            if (typeW != e.TypeCurW) { SetWidth(e.TypeField, typeW); e.TypeCurW = typeW; }
        }
        // the widest drawn HP text whose start stays HpTextGap clear of leftEnd, right aligned at the right edge less the
        // 2 px gutter
        double room = maxW - 4;
        if (leftEnd > 0) room = Math.Min(room, rightEdge - 2 - HpTextGap - leftEnd);
        double tw = LaidOutWidth(e.HpField);
        double want;
        if (HpFormat == BossHpFormat.Raw)
            want = Math.Min(tw, e.HpBaseW - 4) <= room ? e.HpBaseW : Math.Max(room + 4, 8);
        else
        {
            if (tw > room && e.TextPercent)
            {
                SetText(e.HpField, FormatHp(e.TextCur, e.TextMax, showPercent: false));
                tw = LaidOutWidth(e.HpField);
            }
            if (tw > room && HpFormat == BossHpFormat.CommasPercent)
            {
                SetText(e.HpField, CombatNumberOptions.FormatCompactHp(e.TextCur,
                    NumberText.ThousandsSeparator(NumberLanguage), NumberText.DecimalSeparator(NumberLanguage)));
                tw = LaidOutWidth(e.HpField);
            }
            if (tw <= room) want = tw > e.HpBaseW - 6 ? Math.Min(maxW, Math.Ceiling(tw) + 12) : e.HpBaseW;
            else want = Math.Max(room + 4, 8);
        }
        if (want == e.HpCurW) return;
        e.HpCurW = want;
        SetWidth(e.HpField, want);
        SetX(e.HpField, rightEdge - want);
    }

    // the movie's fields are runtime objects: read and write them typed (no boxing, no guard closure), the host's
    // member access only for anything else
    double Num(object o, string member) => Ms2.Avm2.Rt.ToNumber(Host.Get(o, member));
    double XOf(object o) => o is Ms2.Avm2.Flash.AsDisplayObject d ? d.x : Num(o, "x");
    double WidthOf(object o) => o is Ms2.Avm2.Flash.AsTextField t ? t.width : o is Ms2.Avm2.Flash.AsDisplayObject d ? d.width : Num(o, "width");
    double TextWidthOf(object o) => o is Ms2.Avm2.Flash.AsTextField t ? t.textWidth : Num(o, "textWidth");
    bool HasText(object o) => o is Ms2.Avm2.Flash.AsTextField t ? t.text.Length > 0 : !string.IsNullOrEmpty(Ms2.Avm2.Rt.ToString(Host.Get(o, "text")));
    bool IsShown(object o) => o is Ms2.Avm2.Flash.AsDisplayObject d ? d.visible : Host.Get(o, "visible") is true;
    void SetWidth(object o, double w) { if (o is Ms2.Avm2.Flash.AsTextField t) t.width = w; else Host.Set(o, "width", w); }
    void SetX(object o, double x) { if (o is Ms2.Avm2.Flash.AsDisplayObject d) d.x = x; else Host.Set(o, "x", x); }
    void SetText(object o, string text) { if (o is Ms2.Avm2.Flash.AsTextField t) t.text = text; else Host.Set(o, "text", text); }

    /// <summary>The text's width before the shrink auto size: the AS textWidth of a TEXTAUTOSZ_SHRINK field is the drawn
    /// (shrunk) width, never more than its view, which cannot tell whether the text fits.</summary>
    double LaidOutWidth(object field) => field is Ms2.Avm2.Flash.AsTextField t ? t.TextW() : TextWidthOf(field);

    /// <summary>A text's drawn right end from its 2 px gutter: a TEXTAUTOSZ_SHRINK text is drawn no wider than its view, a
    /// longer plain text is cut at its field; 0 when it has no text.</summary>
    double DrawnTextEnd(object field)
    {
        if (!HasText(field)) return 0;
        return XOf(field) + 2 + Math.Min(TextWidthOf(field), Math.Max(0, WidthOf(field) - 4));
    }

    /// <summary>GetHpBarValues' current value alone (no text), what UpdateHp compares with the slot's m_hp.</summary>
    static long CurOf(Actor a, bool accum)
    {
        long cur = a.Dead ? 0 : a.Hp;
        if (accum && a.IsNpc && a.Tag5)
        {
            long total = a.AccumDamage, unit = a.MaxHp;   // FUN_141670a30(4), uiupperhpbar.cpp:71
            cur = total > unit ? (unit == 0 ? 0 : (total - unit) % unit) : unit - total;
        }
        return cur;
    }

    // m_delayHide is set every frame while the HP holds (UpdateHp :191): the movie clears it itself on each disappear tick
    // (UpperHPBarEntity.onDisappear: if m_delayHide, restart the timer and clear it), so a once-per-change set would let the
    // bar hide one tick later. The set goes through a cached name and the state Guard: no label string, no closure.
    static readonly Ms2.Avm2.Name DelayHideName = Ms2.Avm2.Name.Public("m_delayHide");

    void SetDelayHide(object clip) =>
        Host.RT.Guard("set", "m_delayHide", (Host.RT, clip), static s => s.RT.SetProperty(s.clip, DelayHideName, Ms2.Avm2.Rt.True));

    string AccumTag(int npcId) => AccumTagName != null ? AccumTagName(npcId) : Model.Tables.NpcNameWithTitle(npcId);

    string Format(string key, string arg) => (Model.Tables.Common(key) ?? "").Replace("{0}", arg);

    /// <summary>
    /// FUN_141b4c510 (:229): a hit on an actor. Nothing while dialog 0x4e96 or 0x4ec4 is open; a new target comes up only
    /// for a hit by <see cref="LocalTargetId"/>, else only the shown target is refreshed. The slot's clip is made by
    /// createHpBar on first use, then setHP gets the values (no timer for a tag-4 boss).
    /// </summary>
    public void Hit(Actor a, int attackerId)
    {
        if (Host?.Entity == null || a == null) return;
        if (BlockingDialogOpen() || OnSurvivalField()) return;
        var e = EntityOf(a);
        if (!(attackerId == LocalTargetId || (e.Visible && e.Id == a.ObjectId))) return;     // FUN_141b4d630
        if (!TryShowEntity(e)) return;
        if (e.Clip == null && Drawn) MakeBar(e);
        else if (e.Clip == null)
        {
            e.Clip = Host.Invoke(Host.Entity, "createHpBar", (object)e.Name);
            if (e.Clip is Ms2.Avm2.AsObject clip)
            {
                // SetClip (:92): the clip's visibility and its show / hide events
                e.Visible = Host.Get(clip, "visible") is bool v && v;
                Func<object[], object> onShow = _ => { e.Visible = true; BossLayoutVersion++; return null; };
                Func<object[], object> onHide = _ => { e.Visible = false; BossLayoutVersion++; return null; };
                Host.Invoke(clip, "addEventListener", "show", onShow, false, 0, false);
                Host.Invoke(clip, "addEventListener", "hide", onHide, false, 0, false);
                e.Gauge = Host.Get(clip, "m_gauge");
                e.HpField = e.Gauge != null ? Host.Get(e.Gauge, "m_hp") : null;
                e.NameField = e.Gauge != null ? Host.Get(e.Gauge, "m_name") : null;
                e.TypeField = e.Gauge != null ? Host.Get(e.Gauge, "m_type") : null;
                e.TagField = e.Gauge != null ? Host.Get(e.Gauge, "m_tag") : null;
                if (e.HpField != null)
                {
                    e.HpBaseX = Ms2.Avm2.Rt.ToNumber(Host.Get(e.HpField, "x"));
                    e.HpBaseW = e.HpCurW = Ms2.Avm2.Rt.ToNumber(Host.Get(e.HpField, "width"));
                }
                if (e.TypeField != null) e.TypeBaseW = e.TypeCurW = Ms2.Avm2.Rt.ToNumber(Host.Get(e.TypeField, "width"));
                foreach (var b in e.Pending.Values.ToList()) AddBuff(e, b);
                e.Pending.Clear();
            }
        }
        var (stage, cur, max, hp, shield) = Values(e, a);
        bool timer = !(a.IsNpc && a.Tag4);
        e.Id = a.ObjectId;
        e.Hp = cur;
        if (e.Bar != null)
        {
            e.Bar.Hit(new TargetBarValues
            {
                Id = a.ObjectId, Share = Share(cur, a.MaxHp), Before = Share(max, a.MaxHp), Empty = cur == 0, Name = DrawnName(a), Type = TypeText(a), Level = a.Level,
                Timer = timer, Mark = a.IsNpc, Title = shield, Job = a.IsPc ? a.SubJob : 0, Stage = stage, Hp = hp,
            });
            ShowStripOf(e);
        }
        else if (e.Clip != null)
        {
            var args = Host.Obj(("id", IdText(a.ObjectId)), ("prev", (double)max), ("cur", (double)cur), ("max", (double)a.MaxHp),
                ("strName", DrawnName(a)), ("strType", TypeText(a)), ("level", a.Level), ("timer", timer), ("isShowTag", a.IsNpc),
                ("tagName", shield), ("jobCode", (uint)(a.IsPc ? a.SubJob : 0)), ("step", stage), ("hpText", hp));
            Host.Invoke(e.Clip, "setHP", args);
            FitHpField(e);
            ShowStripOf(e);
        }
        LapenshardOf(a.ObjectId);
        current = e;
        BossLayoutVersion++;
    }

    /// <summary>
    /// FUN_141b4c510's end (uiupperhpbar.cpp:330-338): the lapenshard shield bar follows the hit actor's shield effect. A loaded
    /// bar holding another effect (or none while the actor has one, or one while it has none) is hidden (vfunc_3); then an
    /// effect whose uiTypeValue (+0x2b0) is set is handed to it (SetBuff, which loads the bar when it is not).
    /// </summary>
    void LapenshardOf(int objectId)
    {
        if (Lapenshard is not { } ui) return;
        var buff = ShieldOf(objectId);
        if (ui.IsLoaded && buff != ui.Buff) ui.Hide();
        if (buff?.LevelData is { ShieldUiTypeValue: not 0 }) ui.SetBuff(buff);
    }

    /// <summary>TryShowEntity (:333): a shown tag-4 boss keeps the bar; a normal target does not replace a shown boss or
    /// elite; else every slot hides and the target's shows.</summary>
    bool TryShowEntity(Entity target)
    {
        if (current != null && current.Visible && FindActor(current.Id) is { IsNpc: true, Tag4: true }) return false;
        if (target.Kind == 3)
        {
            if (entities[1].Visible && FindActor(entities[1].Id) is { IsNpc: true }) return false;
            if (entities[0].Visible && FindActor(entities[0].Id) is { IsNpc: true }) return false;
            if (entities[2].Visible) return false;
        }
        foreach (var e in entities) SetVisible(e, false);           // HideAllEntities
        SetVisible(target, true);
        return true;
    }

    /// <summary>UpperHpBarEntity::SetVisible (:213): the clip's display flag only (SetDisplayInfo). The entity's AS3
    /// visible setter would send its hide event, whose onClose clears the shown target id, so the next setHP would take
    /// the same mob as a new target and set the bar with no tween.</summary>
    void SetVisible(Entity e, bool show)
    {
        if (e.Clip == null) return;
        if (e.Visible != show)
        {
            Host.SetDisplayVisible(e.Clip, show);
            BossLayoutVersion++;
        }
        e.Visible = show;
    }

    /// <summary>
    /// The bar unloaded (CUIService::FUN_141add0b0 -> UIUpperHpBar::vfunc_3, UIHeadUpDisplay::vfunc_3 m_68 = 0 and the movie's
    /// unload; vfunc_26, uiupperhpbar.cpp:261): each entity is Reset (its buff displays taken out, clip and gauge dropped, the
    /// pending and per-actor strips emptied) and m_current is 0, so the shown target is gone when the bar loads again
    /// (vfunc_2, a fresh movie whose entity clips come up hidden). Here the movie stays and the clips are hidden. The npc duel
    /// bar (OnNpcDuelHpBar, triggerservice.cpp:740) and hide and seek (scenestategame.cpp:5271) unload it.
    /// </summary>
    public void Unloaded()
    {
        current = null;
        BossLayoutVersion++;
        if (Host?.Entity == null) return;
        foreach (var e in entities)
        {
            RemoveBuffDisplays(e);
            e.Buffs.Clear();
            e.Pending.Clear();
            SetVisible(e, false);
        }
    }

    /// <summary>vfunc_o70_2 (:221): an actor left the field; its slot's destroyEntity when it shows that actor.</summary>
    public void Remove(Actor a)
    {
        if (Host?.Entity == null || a == null) return;
        var e = EntityOf(a);
        if (e.Id != a.ObjectId) return;                            // DestroyEntity (:101)
        e.Id = 0; e.Hp = 0;
        if (e.Bar != null) e.Bar.Destroy(a.ObjectId);
        else if (e.Clip != null) Host.Invoke(e.Clip, "destroyEntity", IdText(a.ObjectId));
        current = null;
        BossLayoutVersion++;
    }

    /// <summary>vfunc_15 (:219) every frame: UpdateHp (:153) per shown slot, update(cur, hpText, stage, tag) when the HP changed.</summary>
    public void Process()
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities)
        {
            if (e.Clip == null || e.Id == 0 || !e.Visible) continue;
            var a = FindActor(e.Id);
            if (a == null) { e.Id = 0; e.Hp = 0; continue; }
            if (e.Buffs.TryGetValue(e.Id, out var strip))
            {
                // a strip taken out of its gauge has no place for icons when the engine draws them
                if (e.Bar == null || strip.Manager.Strip != null) strip.Manager.Update();
                int icons = IconCount(strip.Manager);
                if (icons != strip.LastIcons)
                {
                    strip.LastIcons = icons;
                    BossLayoutVersion++;
                }
            }
            long now = CurOf(a, e.Kind == 0);
            if (e.Hp == now)
            {
                if (a.IsNpc && now > 0 && a.DelayHide)
                    if (e.Bar != null) e.Bar.Delayed = true; else SetDelayHide(e.Clip);
                continue;
            }
            var (stage, cur, _, hp, shield) = Values(e, a);
            ShowUpdate(e, a, cur, hp, stage, shield);
            e.Hp = cur;
        }
        StepBars();
    }

    /// <summary>update(cur, hpText, stage, tag) of the slot's bar.</summary>
    void ShowUpdate(Entity e, Actor a, long cur, string hp, int stage, string shield)
    {
        if (e.Bar != null) { e.Bar.Update(Share(cur, a.MaxHp), cur == 0, hp, stage, shield); return; }
        Host.Invoke(e.Clip, "update", (double)cur, hp, stage, shield);
        FitHpField(e);
    }

    // ---- the bars drawn by the engine (ours) -----------------------------------------------------------------------------

    /// <summary>The engine draws the bar: there is no movie.</summary>
    bool Drawn => PartHost != null;

    /// <summary>A bar was made for the first target of its kind; the view adds its canvas.</summary>
    public Action<NativeTargetBar> BarMade;

    static double Share(long cur, long max) => max <= 0 ? 0 : (double)cur / max;

    /// <summary>What createHpBar is for the movie: the slot's bar, made for its first target.</summary>
    void MakeBar(Entity e)
    {
        var bar = NativeTargetBar.Make(Host, Host.Entity, e.Kind);
        (e.Bar, e.Clip, e.Gauge) = (bar, bar.Clip, bar.Gauge);
        bar.Showing = on => { e.Visible = on; BossLayoutVersion++; };
        bar.ShorterHp = i => ShorterHp(e, i);
        bar.PlainHp = () => HpFormat == BossHpFormat.Raw;
        bar.ShowHp(DisplayHpValue);
        e.Visible = false;
        BarMade?.Invoke(bar);
        foreach (var b in e.Pending.Values.ToList()) AddBuff(e, b);
        e.Pending.Clear();
    }

    /// <summary>The font of the effect icons' texts, for the number of the hidden ones: a bar without a movie has no icon to take it from.</summary>
    public string IconFont;

    /// <summary>The bars made so far, by kind.</summary>
    public IEnumerable<NativeTargetBar> Bars
    {
        get { foreach (var e in entities) if (e.Bar != null) yield return e.Bar; }
    }

    /// <summary>The shorter forms <see cref="FitHpField"/> tries, in its order.</summary>
    string ShorterHp(Entity e, int form)
    {
        if (HpFormat == BossHpFormat.Raw) return null;
        if (!e.TextPercent) form++;
        if (form == 1) return FormatHp(e.TextCur, e.TextMax, showPercent: false);
        return form == 2 && HpFormat == BossHpFormat.CommasPercent
            ? CombatNumberOptions.FormatCompactHp(e.TextCur, NumberText.ThousandsSeparator(NumberLanguage), NumberText.DecimalSeparator(NumberLanguage))
            : null;
    }

    uint barTick;
    bool barTicks;

    /// <summary>The time since the last frame passes for every bar, also one hidden by another target: its timer runs on.</summary>
    void StepBars()
    {
        if (!Drawn) return;
        uint t = TickMs();
        double ms = barTicks ? t - barTick : 0;
        (barTick, barTicks) = (t, true);
        if (ms > 0) StepBars(ms);
    }

    internal void StepBars(double ms)
    {
        foreach (var e in entities) e.Bar?.Step(ms);
    }

    // ---- the buff strips (UIUpperHpBar::AddBuff / UpdateBuff / RemoveBuff, uiupperhpbar.cpp:363-365) ---------------------

    /// <summary>UIUpperHpBar::AddBuff (:363): the owner's entity's AddBuff. STILL-OPEN: the client reaches the owner through the
    /// buff's pointer; here an owner the bar does not track (<see cref="FindActor"/>) has no entity, so its buff is dropped.</summary>
    public void AddBuff(Skills.AdditionalBuff buff)
    {
        if (buff == null || FindActor(buff.OwnerId) is not { } owner) return;
        AddBuff(EntityOf(owner), buff);
    }

    /// <summary>UIUpperHpBar::UpdateBuff (:364).</summary>
    public void UpdateBuff(Skills.AdditionalBuff buff)
    {
        if (buff == null || FindActor(buff.OwnerId) is not { } owner) return;
        var e = EntityOf(owner);
        // UpperHpBarEntity::UpdateBuff (:140): before the clip the buff waits in m_pending; else the owner's strip updates it
        if (e.Clip == null) { e.Pending[buff.Key] = buff; return; }
        if (e.Buffs.TryGetValue(buff.OwnerId, out var s)) s.Manager.UpdateEffect(buff);
    }

    /// <summary>UIUpperHpBar::RemoveBuff (:365) with the owner and the key.</summary>
    public void RemoveBuff(int ownerId, int key)
    {
        var e = EntityOfOwner(ownerId, key);
        if (e != null)
        {
            // UpperHpBarEntity::RemoveBuff (:155): before the clip the pending buff goes; else the owner's strip removes it
            if (e.Clip == null) { e.Pending.Remove(key); return; }
            if (e.Buffs.TryGetValue(ownerId, out var s)) { s.Manager.RemoveEffect(key); BossLayoutVersion++; }
        }
        else if (Lapenshard?.Buff?.OwnerId != ownerId)
        {
            // The client passes PCBase* to RemoveBuff before WorldService drops the object (worldservice_1.cpp:3216), so
            // GetEntity(actor) still finds the entity (whose m_clip was created before SetBuff, uiupperhpbar.cpp:298,336)
            // even when an untracked owner's shield effect has no icon in m_buffs.
            return;
        }
        // (:160-170) the owner's shield effect going ends the lapenshard shield bar that shows it
        if (ShieldOf(ownerId) is { } shield && shield.Key == key && Lapenshard is { IsLoaded: true } ui
            && ui.Buff is { } shown && shown.Key == shield.Key)
            ui.PlayEnd();
    }

    /// <summary>
    /// GetEntity(actor) for <see cref="RemoveBuff"/>. The client hands RemoveBuff the owner itself, so a list cleared after its
    /// owner left (FieldRemoveNpc untracks the npc before the list's ClearAll) still reaches the owner's strip; for an owner no
    /// longer tracked this is the entity that holds its strip, or its pending effect of the key; null for none.
    /// </summary>
    Entity EntityOfOwner(int ownerId, int key)
    {
        if (FindActor(ownerId) is { } owner) return EntityOf(owner);
        foreach (var e in entities)
            if (e.Buffs.ContainsKey(ownerId) || (e.Pending.TryGetValue(key, out var p) && p.OwnerId == ownerId)) return e;
        return null;
    }

    /// <summary>GetCurrentEntity: the id of m_current, the slot the last hit set; 0 without one.</summary>
    public int CurrentId => current?.Id ?? 0;

    /// <summary>
    /// UpperHpBarEntity::AddBuff (:110-133): before the clip the buff waits in m_pending by key. Else the owner's strip, made on
    /// first use: a MovieClip with an ASEffectManager over it, its containers at (0x5c, 0x5a) / (0x1a6, 0x5a) in 7 columns
    /// for the accumulated-damage entity (kind 0), (0x48, -32) / (0x48, 0x56) for the boss entity (kind 1), (0x2e, -42) /
    /// (0x2e, 0x34) for the elite and normal ones; 15 effects at most; an npc owner's strip takes the buff option as its
    /// filter (IsKindOf 0x6200028, CNpc); added to m_gauge. Then the effect is added.
    /// </summary>
    void AddBuff(Entity e, Skills.AdditionalBuff buff)
    {
        if (e.Clip == null) { e.Pending[buff.Key] = buff; return; }
        int ownerId = buff.OwnerId;
        if (!e.Buffs.TryGetValue(ownerId, out var s))
        {
            object clip = null;
            if (Host.RT.GetClass("flash.display.MovieClip") is { } cls)
                Host.RT.Guard("create MovieClip", () => clip = Host.RT.Construct(cls, Array.Empty<object>()));
            if (clip == null) return;
            var m = new BuffEffectManager(Host, Model, clip)
            {
                TickMs = () => TickMs(),
                IsUpperTargetId = id => id == LocalTargetId,
                IsPcCaster = id => FindActor(id) is { IsPc: true },
                IconFont = IconFont,
            };
            switch (e.Kind)
            {
                case 0: m.SetPosA(0x5c, 0x5a); m.SetPosB(0x1a6, 0x5a); m.Columns = 7; break;
                case 1: m.SetPosA(0x48, -32); m.SetPosB(0x48, 0x56); break;
                default: m.SetPosA(0x2e, -42); m.SetPosB(0x2e, 0x34); break;
            }
            m.Max = 0xf;
            m.SetExpiringPulse(ExpiringPulse);
            if (FindActor(ownerId) is { IsNpc: true })
            {
                m.SetFilter(BuffFilter);
                m.SetFilterOverride(BuffFilterOverride);
            }
            if (e.Gauge != null) Host.Invoke(e.Gauge, "addChild", clip);
            e.Buffs[ownerId] = s = new Strip { Manager = m, Clip = clip };
            if (e.Bar != null && ownerId == e.Id) m.SetStrip(e.Bar.Strip);
        }
        s.Manager.AddEffect(buff);
        BossLayoutVersion++;
    }

    /// <summary>UpperHpBarEntity::FUN_141b4b860 (:203), after setHP: only the shown actor's strip is visible (vfunc_4, the
    /// display flag).</summary>
    void ShowStripOf(Entity e)
    {
        foreach (var (id, s) in e.Buffs) Host.SetDisplayVisible(s.Clip, id == e.Id);
        if (e.Bar == null) return;
        // one strip for the slot: the last actor's icons leave it before the shown one's come
        foreach (var (id, s) in e.Buffs) if (id != e.Id) s.Manager.SetStrip(null);
        if (e.Buffs.TryGetValue(e.Id, out var shown) && !shown.Out) shown.Manager.SetStrip(e.Bar.Strip);
    }

    /// <summary>UpperHpBarEntity::RemoveBuffDisplays (:137): every strip taken out of m_gauge; the strips stay in m_buffs.</summary>
    void RemoveBuffDisplays(Entity e)
    {
        if (e.Gauge == null) return;
        foreach (var s in e.Buffs.Values)
        {
            s.Out = true;
            if (e.Bar != null) s.Manager.SetStrip(null);
            Host.Invoke(e.Gauge, "removeChild", s.Clip);
        }
        BossLayoutVersion++;
    }

    /// <summary>FUN_141b4d0a0 (:367), the field move (CUIService FUN_141adb900): each entity's RemoveBuffDisplays.</summary>
    public void RemoveAllBuffDisplays()
    {
        if (Host?.Entity == null) return;
        foreach (var e in entities) RemoveBuffDisplays(e);
    }

    /// <summary>The effect keys of the actor's strip on its entity, in no order (for checks); empty for none.</summary>
    public IEnumerable<int> BuffKeysOf(int ownerId) =>
        EntityOfOwner(ownerId, 0) is { } e && e.Buffs.TryGetValue(ownerId, out var s) ? s.Manager.Keys : Array.Empty<int>();
    /// <summary>The actor's strip manager (for checks), null for none.</summary>
    public BuffEffectManager StripOf(int ownerId) =>
        EntityOfOwner(ownerId, 0) is { } e && e.Buffs.TryGetValue(ownerId, out var s) ? s.Manager : null;
    /// <summary>The keys waiting for the actor's entity's clip (for checks).</summary>
    public IEnumerable<int> PendingKeysOf(int ownerId) => FindActor(ownerId) is { } a ? EntityOf(a).Pending.Keys : Array.Empty<int>();

    /// <summary>FUN_141b4ce20 (:315): the HP number on every slot (the option changed).</summary>
    public void SetHpTextVisible(bool show)
    {
        DisplayHpValue = show;
        foreach (var e in entities)
            if (e.Bar != null) e.Bar.ShowHp(show);
            else if (e.Clip != null && Host.Child("m_gauge", e.Clip) is { } g && Host.Child("m_hp", g) is { } hp) Host.SetVisible(hp, show);
    }

    /// <summary>The object id of the target the bar shows (m_current), or 0.</summary>
    public int Shown => current is { Visible: true } c ? c.Id : 0;
    /// <summary>The shown entry's movie entity (UpperHPBarEntity), or null.</summary>
    public object ShownClip => current is { Visible: true } c ? c.Clip : null;

    /// <summary>True while an upper HP bar for a boss (accumulated-damage slot, or boss/elite NPC slot) is visible.</summary>
    public bool BossBarShown => current is { Visible: true, Id: not 0 } c
        && (c.Kind == 0 || (c.Kind is 1 or 2 && FindActor(c.Id) is { IsNpc: true, IsBoss: true }));

    /// <summary>Monotonic managed counter bumped whenever the shown slot or its buff/debuff strip changes (0 B/frame).</summary>
    public int BossLayoutVersion { get; private set; }

    static int IconCount(BuffEffectManager m)
    {
        int n = m.Strip is { } drawn ? drawn.Buffs.Count + drawn.Debuffs.Count : 0;
        if (m.ContainerA is AsContainer ca) n += ca.Children.Count;
        if (m.ContainerB is AsContainer cb) n += cb.Children.Count;
        return n;
    }

    /// <summary>Stage-space bottom Y of the visible boss upper HP bar, or 0 when no boss bar is shown.</summary>
    public double BossBarBottom
    {
        get
        {
            if (!BossBarShown) return 0;
            if (current.Clip is AsDisplayObject d && d.GetBounds(null) is { H: > 0 } b)
                return b.Y + b.H;
            return RevivalDialogController.DefaultBossBarBottom;
        }
    }
}
