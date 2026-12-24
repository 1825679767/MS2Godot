namespace Ms2.Ui.Hud;

/// <summary>What the main bar says about the own PC when it comes up (InitPlayerInfo, uimainplayerinfo.cpp:1394).</summary>
public readonly record struct MainBarStatus(bool Riding, uint Level, uint Job, string JobName, string Name, long Hp, long MaxHp,
    uint Sp, uint MaxSp, uint Ep, uint MaxEp, bool Battle);

/// <summary>The bar's change of look for a mount (vfunc_oa0_20, uimainplayerinfo.cpp:795-835). <see cref="Mount"/> is null without a
/// mount that has its own bar; <see cref="CanLeave"/> (enableRideOffUI) counts only with one.</summary>
public readonly record struct MainBarRide(bool Riding, long Hp, long MaxHp, uint Sp, uint MaxSp, string Mount, bool CanLeave);

/// <summary>
/// The main bar as <see cref="MainPlayerInfoController"/> sees it: what the client's UIMainPlayerInfo tells its movie. Drawn by the
/// movie (<see cref="MovieMainBar"/>) or by the engine; the controller holds the state and does not know which one is there. The slots
/// have their own view (<see cref="IQuickSlotView"/>).
/// </summary>
interface IMainBarView
{
    /// <summary>The part with the values, name and mount is there (m_playerInfo); without it the client leaves out its calls.</summary>
    bool HasInfo { get; }
    /// <summary>The part with the slots is there (m_slot).</summary>
    bool HasSlots { get; }

    void AppendMessage(string message, string type);
    /// <summary>Ours: the message line stands this many stage units above its place.</summary>
    void LiftMessage(double by);
    /// <summary>The two extra rows' fold buttons can be used.</summary>
    void EnableRowToggles(bool on);
    void FoldRows(bool skills, bool common);
    void EnablePages(bool on);
    /// <summary>The number between the page buttons, from 1.</summary>
    void SetPage(int page);
    void SetModifierCaptions(string first, string second, string third);
    /// <summary>The chooser of the eight slots of a held shoulder button.</summary>
    void ShowModifierSlots(int index, bool press, bool showNames, List<string> names);
    /// <summary>The pad's or the keyboard's arrangement of the slots.</summary>
    void SetPadSlots(int pad, bool showKeys);
    void SetSlotMode(int mode);
    void BindSlots(bool pad);

    void ShowInfo();
    void Init(in MainBarStatus s);
    void SetHideAndSeek(bool on);
    void SetInfinity(bool shown);
    void SetName(string name);
    void SetJob(uint job, string name);
    void SetLevel(uint level);
    void SetHp(int cur, int max);
    void SetSp(uint cur, uint max);
    void SetEp(uint before, uint cur, uint max);
    void Hit();
    void SetBattle(bool on);
    void Ride(in MainBarRide r);
    void LoadMountPicture();
    void UnloadMountPicture();
    void ShowTag(bool shown);
}

/// <summary>The bar drawn by its movie: each call as the client makes it, on the root, m_slot or m_playerInfo.</summary>
sealed class MovieMainBar(UiHost host) : IMainBarView
{
    public UiHost Host => host;
    object Info => host.Child("m_playerInfo");
    object Slots => host.Child("m_slot");

    public bool HasInfo => Info != null;
    public bool HasSlots => Slots != null;

    public void AppendMessage(string message, string type) => host.Invoke(host.Entity, "appendMessage", message, type);

    object message;         // the clip whose own place is messageY; another load brings another one
    double messageY;

    public void LiftMessage(double by)
    {
        if (host.Child("m_message") is not { } line) return;
        if (line != message) (message, messageY) = (line, Ms2.Avm2.Rt.ToNumber(host.Get(line, "y")));
        host.Set(line, "y", messageY - by);
    }

    public void EnableRowToggles(bool on) => host.Invoke("enabledExpansionSlotToggle", on);
    public void FoldRows(bool skills, bool common) => host.Invoke("expansionSlotActive", skills, common);
    public void EnablePages(bool on) => host.Invoke("enablePageButton", on);
    public void SetPage(int page) => host.Invoke("setShortkeyPageNumber", page);
    public void SetModifierCaptions(string first, string second, string third) => host.Invoke("setModifiedKey",
        new Dictionary<string, object> { ["modifiedKey1"] = first, ["modifiedKey2"] = second, ["modifiedKey3"] = third });
    public void ShowModifierSlots(int index, bool press, bool showNames, List<string> names) => host.Invoke("showModifiedKeySelect",
        host.Obj(("index", index), ("bPress", press ? 1 : 0), ("showSkillName", showNames), ("slotNames", names)));
    public void SetPadSlots(int pad, bool showKeys) => host.Invoke("changeSkillSlot", pad, showKeys);
    public void SetSlotMode(int mode) => host.Invoke(Slots, "onSlotModeChange", mode);
    public void BindSlots(bool pad) => host.Invoke(Slots, "updateBindSlot", pad);

    public void ShowInfo() => host.SetVisible(Info, true);
    public void Init(in MainBarStatus s) => host.Invoke(Info, "init", host.Obj(
        ("riding", s.Riding ? 1 : 0), ("level", s.Level), ("jobCode", s.Job), ("jobName", s.JobName), ("name", s.Name),
        ("curHP", s.Hp), ("curSP", s.Sp), ("curEP", s.Ep), ("maxEP", s.MaxEp), ("battle", s.Battle ? 1 : 0),
        ("maxHP", s.MaxHp), ("maxSP", s.MaxSp)));
    public void SetHideAndSeek(bool on) => host.Invoke(Info, "onHideAndSeek", on);
    public void SetInfinity(bool shown) => host.Invoke(Info, shown ? "onShowInfinity" : "onHideInfinity");
    public void SetName(string name) => host.Invoke(Info, "setName", name);
    public void SetJob(uint job, string name) => host.Invoke(Info, "setJob", job, name);
    public void SetLevel(uint level) => host.Invoke(Info, "setLevel", level);
    public void SetHp(int cur, int max) => host.Invoke(Info, "setHP", cur, max);
    public void SetSp(uint cur, uint max) => host.Invoke(Info, "setSP", cur, max);
    public void SetEp(uint before, uint cur, uint max) => host.Invoke(Info, "setEP", before, cur, max);
    public void Hit() => host.Invoke(Info, "hit");
    public void SetBattle(bool on) => host.Invoke(Info, "setBattle", on ? 1 : 0);

    public void Ride(in MainBarRide r)
    {
        var obj = host.Obj(("riding", r.Riding ? 1 : 0), ("curHP", r.Hp), ("maxHP", r.MaxHp), ("curSP", r.Sp), ("maxSP", r.MaxSp));
        if (r.Mount != null)
        {
            host.Set(obj, "rideOff", r.CanLeave ? 1 : 0);
            host.Set(obj, "rideeName", r.Mount);
        }
        host.Invoke(Info, "onRiding", obj);
    }

    public void LoadMountPicture() => host.Invoke(Info, "loadRenderTarget");
    public void UnloadMountPicture() => host.Invoke(Info, "unloadRenderTarget");
    public void ShowTag(bool shown) => host.Invoke(Info, "visibleTag", shown ? 1 : 0);
}
