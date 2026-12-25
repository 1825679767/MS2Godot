using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>A house to choose: its small picture and its name.</summary>
public readonly record struct GuildHouseTheme(string Image, string Name);

/// <summary>The chosen house. <see cref="Offer"/>: what its button says, null where there is nothing to buy; <see cref="Allowed"/>: the
/// player may buy for the guild.</summary>
public sealed record GuildHouseShown(string Name, string Area, IReadOnlyList<(string One, string Two)> Facilities, string Image, string Offer, bool Allowed);

/// <summary>
/// What the window for a guild's house shows, for the desktop and the phone window alike, and what is chosen in it.
/// <see cref="GuildHouseUpgradeDialogController"/> fills it in the movie's place and hears of each choice.
/// </summary>
public sealed class GuildHouseModel
{
    public Func<UiHost, AsObject> Opening;
    public Func<(double Width, double Height)> Size = static () => (0, 0);
    public bool CoversStage { get; init; }
    /// <summary>Something else is to be seen; true: another house.</summary>
    public Action<bool> Changed = static _ => { };

    // ---- the controller's side

    /// <summary>Another level was chosen, another house, or the button was pressed.</summary>
    public Action LevelPicked, ThemePicked, BuyPicked;

    /// <summary>How many levels there are, and the places of the chosen one and of the chosen house, -1 for none.</summary>
    public int Levels { get; private set; }
    public int Level { get; private set; } = -1;
    public int Theme { get; private set; } = -1;
    public IReadOnlyList<GuildHouseTheme> Themes { get; private set; } = Array.Empty<GuildHouseTheme>();
    public GuildHouseShown House { get; private set; }
    /// <summary>The server was asked for something and has not answered yet.</summary>
    public bool Waiting { get; private set; }

    public void SetLevels(int count)
    {
        if (count == Levels) return;
        Levels = count;
        Changed(false);
    }

    /// <summary>The houses of the chosen level. The place that was chosen stays chosen, or the first one where there is none at it.</summary>
    public void SetThemes(IReadOnlyList<GuildHouseTheme> themes)
    {
        Themes = themes;
        if (Theme >= themes.Count) Theme = 0;
        Changed(false);
    }

    public void Show(GuildHouseShown house)
    {
        bool other = house.Image != House?.Image;
        House = house;
        Changed(other);
    }

    public void SetWaiting(bool waiting)
    {
        if (waiting == Waiting) return;
        Waiting = waiting;
        Changed(false);
    }

    // ---- the player's side

    public void PickLevel(int level)
    {
        if (level == Level || level < 0 || level >= Levels) return;
        Level = level;
        Changed(false);
        LevelPicked?.Invoke();
    }

    public void PickTheme(int theme)
    {
        if (theme == Theme || theme < 0 || theme >= Themes.Count) return;
        Theme = theme;
        Changed(false);
        ThemePicked?.Invoke();
    }

    /// <summary>The button can be pressed: for one who may, and not while an answer is out.</summary>
    public bool CanBuy => House is { Offer: not null, Allowed: true } && !Waiting;
    public void PickBuy() { if (CanBuy) BuyPicked?.Invoke(); }
}
