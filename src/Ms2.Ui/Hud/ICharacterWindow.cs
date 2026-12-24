namespace Ms2.Ui.Hud;

/// <summary>One button of the character window's tab bar: its label and tooltip (string table keys or plain texts), the tab
/// it opens (0 gear, 1 outfits, 2 badges, 3 the second outfit set) and whether it shows the badge slots.</summary>
public sealed record CharacterTab(string Label, string Tooltip, int Tab, bool Badges);

/// <summary>One line of the title list: the title's id (0 takes the title off) and its name.</summary>
public readonly record struct CharacterTitle(uint Id, string Name);

/// <summary>One line of the stat list: the group it stands in, its place there, its name, the value and how the value is made up.</summary>
public readonly record struct CharacterStat(int Group, int Index, string Name, string Value, string Detail);

/// <summary>The buttons and marks of the character window a feature, the shown player or a state takes away.</summary>
public enum CharacterPart { Screenshot, WebGuide, Closet, News, Wedding, Symbol, Count }

/// <summary>What the wedding mark shows.</summary>
public enum WeddingMark { None, Promise, Marriage, CoolingOff }

/// <summary>
/// The window <see cref="MyInfoController"/> drives when the character window is not its movie (<see cref="BagUiMode.Native"/>):
/// what the controller otherwise sets on the movie's objects. The controller keeps the content, the checks and the packets; the
/// window only shows them and reports input back through <see cref="UiController.OnCallback"/>.
/// </summary>
public interface ICharacterWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    Ms2.Avm2.AsObject Open(UiHost host);

    /// <summary>The window can be moved by its title bar (off in the tutorial's fixed place).</summary>
    void SetCanDrag(bool on);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;

    void SetTabs(IReadOnlyList<CharacterTab> tabs);
    /// <summary>Selects a tab button by its place in the row, as a click on it does.</summary>
    void SelectTab(int button);
    void SetPart(CharacterPart part, bool shown);

    /// <summary>No record: no name, trophy 0 and the title list off.</summary>
    void ClearProfile();
    void SetName(string name);
    void SetJob(int job, string name);
    void SetLevel(int level);
    void SetTrophy(uint trophy);
    /// <summary>The prestige level; 0 hides it and its mark.</summary>
    void SetPrestige(int level);
    void SetHome(string address, bool enabled);
    void SetGuild(string guild, bool enabled);
    void SetWedding(WeddingMark mark);
    void SetSymbol(string name, string icon, bool disabled);
    /// <summary>The title list, the row that is shown (-1 none) and how many rows are open at once.</summary>
    void SetTitles(IReadOnlyList<CharacterTitle> titles, int selected, int rows, bool enabled);
    /// <summary>Whether the motto can be changed, which only the own one can. The motto itself shows nowhere in the window.</summary>
    void SetMotto(bool own);
    /// <summary>The profile picture and the button that changes it.</summary>
    void SetPicture(string path, bool own, string label);

    void SetItemLevel(string value, string detail, string tooltip);
    /// <summary>The attack or the defense score: a null value leaves the shown one, a null label the layout's own.</summary>
    void SetScore(bool attack, string value, string label, string tooltip);
    void SetStats(IReadOnlyList<CharacterStat> stats);
    /// <summary>One line of the stat points: its name, the value, whether points are in it and whether it takes another one
    /// (null leaves the button).</summary>
    void SetStatPoint(int row, string name, string value, bool spent, bool? canAdd);
    /// <summary>The points left (null: not shown, another player) and whether there is something to take back.</summary>
    void SetStatPoints(uint? left, bool canReset);

    /// <summary>The slots of the shown tab, in the order they stand in: the binding of each and the name of its empty picture.</summary>
    void SetSlots(IReadOnlyList<(string Binding, string Kind)> slots);
    /// <summary>What a slot shows changed.</summary>
    void SlotChanged(string binding);
    /// <summary>A bag item is dragged that goes into the slots of this kind (its equip slot's name, "gem" for a badge): the slots
    /// are lit until the drag's end (null).</summary>
    void SetDragKind(string kind);
    /// <summary>The line under the slots about the outfit set's time ("" none); it can hold markup.</summary>
    void SetPeriod(string text);

    /// <summary>The 3D picture of the character is wanted, or not any more.</summary>
    void ShowAvatar(bool on);
}
