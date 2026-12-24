namespace Ms2.Ui.Hud;

/// <summary>What the skill tree shows of one skill, as <see cref="SkillBookTreeController"/> fills it (FillSkill @0x140ece300).</summary>
/// <param name="Index">The skill's slot in the book bag ("skillTreeSlot.&lt;Index&gt;").</param>
/// <param name="X">The column of the tree.</param>
/// <param name="Y">The row of the tree.</param>
/// <param name="Id">The skill.</param>
/// <param name="Passive">A passive skill: no drag, its own frame.</param>
/// <param name="New">The skill became learnable since the book was last looked at.</param>
/// <param name="Change">The preview differs from the book.</param>
/// <param name="Learn">The level and the needed skills allow it.</param>
/// <param name="Disable">Locked.</param>
/// <param name="Highlight">The table asks for the running light.</param>
/// <param name="Level">The level text ("3/10"), as the string table has it: a changed skill's carries a FONT colour.</param>
/// <param name="CanPrev">The minus button is enabled.</param>
/// <param name="CanNext">The plus button is enabled.</param>
/// <param name="LevelColor">The colour the level text's markup asks for, -1 for none; the window reads it out of <paramref name="Level"/>.</param>
public readonly record struct SkillSlotInfo(int Index, int X, int Y, uint Id, bool Passive, bool New, bool Change, bool Learn, bool Disable,
    bool Highlight, string Level, bool CanPrev, bool CanNext, int LevelColor = -1);

/// <summary>What a book slot shows (BookSlot::vfunc_8 @0x140a367a0).</summary>
public readonly record struct SkillSlotLook(string Icon, bool Upgrade, bool Learned, bool NoDrag);

/// <summary>
/// The window <see cref="SkillBookTreeController"/> drives when the skill book is not its movie: what the controller otherwise
/// sets on the movie's objects. The controller keeps the tree's rules, its preview and its packets; the window only shows them
/// and reports input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface ISkillWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>It covers the whole stage: nothing places or drags it.</summary>
    bool CoversStage => false;
    /// <summary>The back key's step inside the window; false when only the window itself is left to close.</summary>
    bool StepBack() => false;

    /// <summary>The preset tabs and which of them is shown.</summary>
    void SetTabs(long[] ids, string[] names, int selected);
    void RenameTab(long id, string name);
    /// <summary>The job whose tree is shown, its rank (1 or 2) and whether the rank buttons are there.</summary>
    void SetJob(int job, int rank, bool rankButtons);
    /// <summary>The remaining points; <paramref name="changed"/> when the preview's differ from the book's.</summary>
    void SetRemainPoint(int remain, bool changed);
    /// <summary>The buttons' states; <paramref name="current"/> null leaves the use-tab button as it is.</summary>
    void SetButtons(bool apply, bool reset, bool? current, bool distribute);
    void ResetTree();
    void SetSkill(in SkillSlotInfo skill);
    /// <summary>A shown skill changed; one that is not shown is left out.</summary>
    void UpdateSkill(in SkillSlotInfo skill);
    /// <summary>The book slot has to be read again.</summary>
    void SlotChanged(int slot);
    void PlayChangeEffect(uint skill);
    /// <summary>The mark over a skill that another one needs, with its text.</summary>
    void RequireEffect(uint skill, bool on, string text);
}
