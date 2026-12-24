namespace Ms2.Ui.Hud;

/// <summary>
/// UIKillCount (client/ms2/uikillcount.cpp, UI 0x4e51, "KillCount"), the C++ side of uikillcount: the kill combo counter of
/// the own player, a UIHeadUpDisplay on layer 20 (the ctor's m_2c = 0x14, :67) whose root is the entity (vfunc_41
/// @0x1419df510: CreateGameEntity), hidden at load (m_58 = 0, :65). It counts locally, from the hit records: no packet
/// carries the count.
/// - PCBase::vfunc_112 (@0x141674d80, pcbase.cpp:2867) of a hit target hands the target to <see cref="OnNpcKilled"/> when
///   the record's owner is the own PC's object id (no pet, summon or party member counts), before the npc's death block
///   (CNpc::vfunc_33/34/35, unit_14108e1e0_npcactorandvibrate.cpp:1843 then :1890).
/// - <see cref="KillCount.RegisterKill"/> counts it; a count to show goes to the movie's show(grade, count, bonusExpRate)
///   once it reaches ShowKillCountMin (constants.xml, 3), with the count's balloon.
/// - The tick (vfunc_15) hides it once the combo's window has passed; battle off (MyPC::vfunc_66(0), mypc.cpp:1059) hides it.
/// </summary>
public sealed class KillCountController : UiController
{
    public override string Movie => "uikillcount";
    protected override string EntityMethod => "initArrayNumber";   // a public method only KillCount declares
    protected override bool IsDialog => false;           // a UIHeadUpDisplay
    public override int LoadLayer => CommonDepth.KillCount;   // m_2c = 0x14 (uikillcount.cpp:67)
    /// <summary>m_58 = 0 in the ctor (uikillcount.cpp:65): hidden at load; the movie's show() makes itself visible.</summary>
    public override bool VisibleOnLoad => false;
    public override string TypeName => "KillCount";

    /// <summary>
    /// The combo's grade clips (killcount_ani_grade01-03, which the KillCount ctor looks up by getDefinitionByName) are
    /// defined only in CommonImage, which uikillcount does not import: the client finds them because uikillcount is loaded
    /// into the HUD root, where HUD movies that import CommonImage (uiupperhuddialog, uirewardnotify, on both data sets)
    /// put its classes in the root VM's class table.
    /// </summary>
    public override IEnumerable<string> Libraries => new[] { "commonimage" };

    /// <summary>
    /// The images a grade clip places from the 15th frame after a kill, and removes again, are the only ones it draws from
    /// CommonImage's second atlas (4.2 MB, past what the shared keep holds): with a garbage collection since the last kill,
    /// that frame read the atlas again (2-5 ms).
    /// </summary>
    public override bool KeepsAtlases => true;

    /// <summary>The ctor's default of ShowKillCountMin (Client::Constants m_c1e0, constantsblocks Define(.., 3)).</summary>
    public const int DefaultMinShow = 3;

    /// <summary>m_kill (CKillCount).</summary>
    public KillCount Kill { get; } = new();
    /// <summary>m_nShown: the count the movie shows, 0 while hidden.</summary>
    public int Shown { get; private set; }
    /// <summary>m_nMinShow: ShowKillCountMin.</summary>
    public int MinShow { get; }

    /// <summary>GetTickCountMs2.</summary>
    public Func<uint> TickMs = () => unchecked((uint)Environment.TickCount);
    /// <summary>math.random(4, 5) of calcKillCountMsg.</summary>
    public Func<int> Random45 = () => Random.Shared.Next(4, 6);
    /// <summary>ShowKillCountBalloon's PCBase::ShowChatBalloon of the local player, handed the string common key (the
    /// caller looks up GetStringCommonByKey); null drops the balloon.</summary>
    public Action<string> Balloon;

    public KillCountController(int minShow = DefaultMinShow) => MinShow = minShow;

    /// <summary>Where the counter's plate stands, measured on the running movie.</summary>
    const double FromRight = 681, Down = .525;

    /// <summary>vfunc_43 (@0x1419df3a0): the entity's vfunc_25, Invoke("alignment").</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (PartHost != null)
        {
            Host.Set(PartHost.Entity, "x", Math.Floor(stageW - FromRight));
            Host.Set(PartHost.Entity, "y", Math.Floor(stageH * Down));
        }
        else if (Host?.Entity != null) Host.Invoke(Host.Entity, "alignment");
    }

    /// <summary>The counter the engine draws in place of the movie (<see cref="UiController.PartHost"/>), null with the movie.</summary>
    public NativeKillCount Counter { get; private set; }

    /// <summary>The client's counter has nothing to do here. Ours: loaded again in the other form while a combo is shown, that combo
    /// is shown again, without its balloon.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Counter = PartHost == null ? null : new NativeKillCount(Host, PartHost.Entity, () => TickMs());
        if (Shown > 0 && Host.Entity != null && Kill.IsComboAlive(TickMs())) Draw(true);
    }

    void Draw(bool arrived)
    {
        if (Counter != null) Counter.Show(Kill.CurrentGrade, Shown, Kill.CurrentBonusExpRate, arrived);
        else Host.Invoke(Host.Entity, "show", Kill.CurrentGrade, Shown, Kill.CurrentBonusExpRate);
    }

    /// <summary>
    /// PCBase::vfunc_112's first part (@0x141674d80, pcbase.cpp:2870-2875), for the target of a hit record: only a record
    /// whose owner id is the local player's object id goes on to <see cref="OnNpcKilled"/>; a pet's, a summon's or a party
    /// member's record has another owner. <paramref name="ownObjectId"/> 0: no local player.
    /// </summary>
    public void OnHitRecord(long recordOwnerId, long ownObjectId, bool isNpc, long prevHp, long curHp, bool dead, int playerLevel, int mobLevel)
    {
        if (ownObjectId == 0 || recordOwnerId != ownObjectId) return;
        OnNpcKilled(isNpc, prevHp, curHp, dead, playerLevel, mobLevel);
    }

    /// <summary>
    /// OnNpcKilled (@0x1419df2a0, uikillcount.cpp:105): an npc (DynamicCast&lt;CNpc&gt;) whose HP stat was above 0 before its
    /// last change (FUN_141670a60(4), m_unk_508) and is at 0 now (FUN_141670a00(4)), and that is not dead yet, counts, with
    /// the local player's and the npc's vfunc_78 levels; a count that changed is shown.
    /// </summary>
    public void OnNpcKilled(bool isNpc, long prevHp, long curHp, bool dead, int playerLevel, int mobLevel)
    {
        if (!isNpc || prevHp <= 0 || curHp != 0 || dead) return;
        if (Kill.RegisterKill(playerLevel, mobLevel, TickMs())) ShowKillCount();
    }

    /// <summary>
    /// ShowKillCount (@0x1419df580): without the entity nothing; a count below the shown one (the combo started again) hides
    /// the counter; below the minimum nothing; else the movie's show(grade, count, bonusExpRate) and the balloon.
    /// </summary>
    void ShowKillCount()
    {
        if (Host?.Entity == null) return;
        int count = Kill.Count;
        if (Shown > 0 && Shown > count) { Hide(); return; }
        if (count < MinShow) return;
        Shown = count;
        Draw(false);
        ShowKillCountBalloon();
    }

    /// <summary>ShowKillCountBalloon (@0x1419df6a0, uikillcount.cpp:186): the count's message key, when there is one.</summary>
    void ShowKillCountBalloon()
    {
        string key = KillCount.Message(Kill.Count, Random45);
        if (key.Length != 0) Balloon?.Invoke(key);
    }

    /// <summary>Hide (@0x1419df220): when shown, the movie's hide() and nothing shown.</summary>
    public void Hide()
    {
        if (Shown == 0) return;
        if (Counter != null) Counter.Hide();
        else if (Host?.Entity != null) Host.Invoke(Host.Entity, "hide");
        Shown = 0;
        HiddenAt = TickMs();
    }

    /// <summary>The tick (<see cref="TickMs"/>) of the last hide of a shown counter, 0 before one: not the client's, kept for
    /// the checks that read how long after the last kill the counter went away.</summary>
    public uint HiddenAt { get; private set; }

    /// <summary>vfunc_15 (@0x1419df490), every frame: a shown counter whose combo window passed hides.</summary>
    public void Process()
    {
        if (Shown > 0 && Host?.Entity != null && !Kill.IsComboAlive(TickMs())) Hide();
        Counter?.Step();
    }

    /// <summary>vfunc_3 (@0x1419df1f0): nothing shown. The combo itself (m_kill) is kept.</summary>
    public void Reset() => Shown = 0;

    /// <summary>
    /// CUIService::FUN_141add0b0(0x4e51) at a field's leave and an arcade's start (uiservice.cpp:875, scenestategame.cpp:8231):
    /// vfunc_3, then UIHeadUpDisplay::vfunc_3 (uiheadupdisplay.cpp:64) unloads the movie with its images. The movie stays
    /// loaded here: hidden, and its atlases let go.
    /// </summary>
    public void Unload()
    {
        Hide();
        ReleaseAtlases?.Invoke();
    }
}
