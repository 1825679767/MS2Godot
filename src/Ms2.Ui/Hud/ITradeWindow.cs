using Ms2.Avm2;

namespace Ms2.Ui.Hud;

/// <summary>What the trade's controller (<see cref="TradeDialogController"/>) needs of a window drawn by the engine instead of the
/// movie. What the player does in it comes back by the movie's callback names.</summary>
public interface ITradeWindow
{
    /// <summary>Makes the window on its host's stage and gives the clip the dialog's placing, layer and drag work on.</summary>
    AsObject Open(UiHost host);
    /// <summary>The size the window is centred on the stage by.</summary>
    (double Width, double Height) CentredSize { get; }
    /// <summary>The window covers the whole screen and stays at its corner.</summary>
    bool CoversStage => false;

    /// <summary>The two names, as they are to be drawn.</summary>
    void SetNames(string mine, string partner);
    /// <summary>The paths of the two profile pictures.</summary>
    void SetProfiles(string mine, string partner);
    /// <summary>The line about the fee under both sides.</summary>
    void SetFeeNotice(string html);
    /// <summary>A side's fee, and the line over it that says its mesos in words (empty where the feature is off).</summary>
    void SetFee(bool mine, string html);
    void SetMesoLine(bool mine, string html);
    /// <summary>What stands in my meso field, and the most characters it takes.</summary>
    string MesoText { get; set; }
    void SetMesoMax(int chars);
    /// <summary>The mesos the player has besides those laid in.</summary>
    void SetOwned(long mesos) { }
    /// <summary>The mesos the server says a side offers, grouped.</summary>
    void SetSideMeso(bool mine, string text);
    /// <summary>The server filled a slot or emptied it.</summary>
    void SlotChanged(bool mine, int slot);
    /// <summary>A slot is to be drawn again, with the same in it: no answer to anything.</summary>
    void SlotAgain(bool mine, int slot);
    /// <summary>A side has locked its offer, or no longer.</summary>
    void SetLatch(bool mine, bool on);
    /// <summary>The partner's offer became another one after I had locked: a slot of it, or its mesos (-1). <paramref name="again"/>:
    /// the player was told so before.</summary>
    void MarkChanged(int slot, bool again = false);
    /// <summary>The server refused what was asked for, or nothing was sent: the buttons take a press again.</summary>
    void AnswerCame();
    /// <summary>The confirm is on its way: neither button takes a press.</summary>
    void ConfirmWaits();
    /// <summary>An item of the bag is about to be sent in; false while the same one is on its way already.</summary>
    bool AddBegins(long uid);
    /// <summary>An item of mine is about to be asked back; false while it is on its way already, or cannot come back now.</summary>
    bool RemoveBegins(int slot);

    /// <summary>Back or Escape closed something inside the window.</summary>
    bool StepBack() => false;
    /// <summary>Enter: the mesos being typed are done with; false when none are.</summary>
    bool EndTyping();
}
