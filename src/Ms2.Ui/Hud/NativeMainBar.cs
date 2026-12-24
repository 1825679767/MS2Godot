namespace Ms2.Ui.Hud;

/// <summary>
/// The main bar without its movie (ours), as its controller sees it: the middle with the values (<see cref="Info"/>), the quick
/// slots around it (<see cref="Slots"/>), their buttons and the gamepad's pictures.
/// </summary>
public sealed class NativeMainBar : IMainBarView
{
    public NativeMainInfo Info { get; }
    public NativeBarSlots Slots { get; }

    /// <summary>The buttons and the mouse.</summary>
    public NativeBarControls Controls { get; }
    /// <summary>The gamepad's pictures around the slots.</summary>
    public NativePad Pad { get; }

    public NativeMainBar(NativeMainInfo info, NativeBarSlots slots, NativeBarControls controls) =>
        (Info, Slots, Controls, Pad) = (info, slots, controls, new NativePad(slots));

    bool IMainBarView.HasInfo => true;
    bool IMainBarView.HasSlots => true;

    void IMainBarView.AppendMessage(string message, string type) => Info.AppendMessage(message, type);
    void IMainBarView.LiftMessage(double by) => Info.MessageLift = by;
    void IMainBarView.EnableRowToggles(bool on) => Controls.EnableRows(on);
    void IMainBarView.FoldRows(bool skills, bool common) => Controls.Fold(skills, common);
    void IMainBarView.EnablePages(bool on) => Controls.EnablePages(on);
    void IMainBarView.SetPage(int page) => Controls.SetPage(page);
    void IMainBarView.SetModifierCaptions(string first, string second, string third) => Pad.SetCaptions(first, second, third);
    void IMainBarView.ShowModifierSlots(int index, bool press, bool showNames, List<string> names) => Pad.Hold(index, press, showNames, names);
    void IMainBarView.SetPadSlots(int pad, bool showKeys)
    {
        Slots.Show(pad != 0);
        Pad.SetKind(letters: showKeys);
    }
    void IMainBarView.SetSlotMode(int mode) => Slots.SetForMount(mode == 1);
    void IMainBarView.BindSlots(bool pad) { }      // the slots are told by their views

    void IMainBarView.ShowInfo() { }               // stands from the start
    void IMainBarView.Init(in MainBarStatus s) => Info.Init(s);
    void IMainBarView.SetHideAndSeek(bool on) => Info.SetHideAndSeek(on);
    void IMainBarView.SetInfinity(bool shown) => Info.SetInfinity(shown);
    void IMainBarView.SetName(string name) => Info.SetName(name);
    void IMainBarView.SetJob(uint job, string name) => Info.SetJob(job, name);
    void IMainBarView.SetLevel(uint level) => Info.SetLevel(level);
    void IMainBarView.SetHp(int cur, int max) => Info.SetHp(cur, max);
    void IMainBarView.SetSp(uint cur, uint max) => Info.SetSp(cur, max);
    void IMainBarView.SetEp(uint before, uint cur, uint max) => Info.SetEp(before, cur, max);
    void IMainBarView.Hit() => Info.Hit();
    void IMainBarView.SetBattle(bool on) => Info.SetBattle(on);
    void IMainBarView.Ride(in MainBarRide r) => Info.Ride(r);
    void IMainBarView.LoadMountPicture() => Info.ShowPicture(true);
    void IMainBarView.UnloadMountPicture() => Info.ShowPicture(false);
    void IMainBarView.ShowTag(bool shown) => Info.ShowTag(shown);

    public void Step(double ms) => Step(ms, ms);

    /// <summary>Lets <paramref name="ms"/> pass, also while the bar is hidden. The cooldowns take what really <paramref name="passed"/>: the
    /// engine gives a frame after a long one less time than went by, and the movie's slots go by the clock.</summary>
    public void Step(double ms, double passed)
    {
        Info.Step(ms);
        Slots.Step(ms, passed);
        Pad.Step(ms);
    }
}
