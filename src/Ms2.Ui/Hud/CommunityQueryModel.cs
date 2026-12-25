using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>What <see cref="CommunityQueryController"/> tells a drawn question window in the movie's place.</summary>
public interface ICommunityQueryWindow
{
    AsObject Open(UiHost host);
    bool CoversStage { get; }
    (double Width, double Height) CentredSize { get; }
    /// <summary>The question: the number the dialog's movie knows it by, the player it is about and the text in the second box.</summary>
    void Init(int mode, string name, string memo);
    /// <summary>The name was refused: it can be typed again.</summary>
    void Refuse();
    /// <summary>A request went out: OK rests until <see cref="Answered"/>.</summary>
    void Asked();
    void Answered();
    /// <summary>How long OK still rests, in seconds.</summary>
    double Rest { get; }
    /// <summary>OK goes on to rest in a window that took the place of another one.</summary>
    void Resume(double rest);
    AsTextField Field(bool name);
    void Enter();
    void Tab();
    string Name { get; set; }
    string Memo { get; set; }
    /// <summary>The player types the name; false when the question came with it.</summary>
    bool NameTyped { get; }
}

/// <summary>What the small friend window asks (<see cref="CommunityQueryModel.Question"/>).</summary>
public enum CommunityQuestion { AddFriend = 1, Block, BlockHome, EditNote, EditHomeNote }

/// <summary>
/// The window that asks for a player's name and a line of text (a friend request, a block, a note), for the desktop and the phone
/// window alike. It reports to <see cref="CommunityQueryController"/> under the names of the movie's callbacks.
/// </summary>
public sealed class CommunityQueryModel(bool homeBlocks) : ICommunityQueryWindow
{
    public const double AnswerSeconds = CommunityModel.AnswerSeconds;
    public const int NameMaxChars = 12, MemoMaxChars = CommunityModel.MemoMaxChars;

    int mode;
    double waits;

    public Func<UiHost, AsObject> Opening;
    public Func<(double, double)> Size = () => (0, 0);
    public Action<string, object[]> Report;
    public Action Changed;
    public AsTextField NameField { get; private set; }
    public AsTextField MemoField { get; private set; }
    Player player;

    public AsObject Open(UiHost host) => Opening(host);
    public bool CoversStage { get; init; }
    public (double Width, double Height) CentredSize => Size();

    /// <summary>The global client has no home blocks: its third question is the note.</summary>
    public CommunityQuestion Question => !homeBlocks && mode == 3 ? CommunityQuestion.EditNote : (CommunityQuestion)mode;
    public bool NameTyped { get; private set; } = true;
    public bool Waiting => waits > 0;
    /// <summary>The window has a warning under its boxes.</summary>
    public string WarningKey => Question switch
    {
        CommunityQuestion.Block => "$s_buddy_notice_ban",
        CommunityQuestion.BlockHome => "$s_buddy_notice_homeblock",
        _ => null,
    };
    public string TitleKey => Question switch
    {
        CommunityQuestion.AddFriend => "$s_buddy_input_userID_title",
        CommunityQuestion.Block or CommunityQuestion.BlockHome => "$s_buddy_input_banID_title",
        _ => "$s_buddy_input_memo_title",
    };
    /// <summary>What belongs into the empty name box is told until a letter stands there: the box has the keys from the start.</summary>
    public bool NameHinted => NameTyped && !NameField.IsComposing && Name.Length == 0;
    /// <summary>What the empty name box says.</summary>
    public string NameHintKey => Question == CommunityQuestion.AddFriend ? "$s_buddy_input_userID_defualt" : "$s_buddy_input_banID_default";

    public void TakeFields(Player from, AsTextField name, AsTextField memo) => (player, NameField, MemoField) = (from, name, memo);

    public string Name { get => NameField.text; set => NameField.text = value ?? ""; }
    public string Memo { get => MemoField.text; set => MemoField.text = value ?? ""; }

    public void Init(int question, string name, string memo)
    {
        (mode, waits) = (question, 0);
        (Name, Memo) = (name, memo);
        NameTyped = string.IsNullOrEmpty(name);
        // a name that came with the question can be read, not changed
        (NameField.type, NameField.selectable, NameField.mouseEnabled) = (NameTyped ? "input" : "dynamic", NameTyped, NameTyped);
        NameField.textColor = NameTyped ? Typed : Given;
        Changed?.Invoke();
        // the original's waits for a click: until then the letters of the name open other windows
        TakeKeys(NameTyped ? NameField : MemoField);
        // a note is written on, not typed over with the first letter
        if (!NameTyped && ReferenceEquals(player.Focus, MemoField)) MemoField.setSelection(Memo.Length, Memo.Length);
    }

    const uint Typed = 0xffffff, Given = 0xaaaaaa;

    void TakeKeys(AsTextField field)
    {
        if (Touched?.Invoke() == true) return;
        player.SetFocus(field, null);
        field.setSelection(0, field.text.Length);
    }

    /// <summary>A finger opens the keyboard itself, with a tap into a box.</summary>
    public Func<bool> Touched;

    public void Refuse()
    {
        waits = 0;
        if (NameTyped) TakeKeys(NameField);
        Changed?.Invoke();
    }

    public void Asked() { waits = AnswerSeconds; Changed?.Invoke(); }
    public void Answered() { waits = 0; Changed?.Invoke(); }
    public double Rest => waits;
    public void Resume(double rest) { waits = rest; Changed?.Invoke(); }
    public AsTextField Field(bool name) => name ? NameField : MemoField;
    public bool Counting => Waiting;

    /// <summary>A server that says nothing about the request does not hold the button for good.</summary>
    public void Advance(double dt)
    {
        if (Waiting && (waits -= dt) <= 0) Answered();
    }

    public void Ok()
    {
        if (!Waiting) Report?.Invoke("OnOk", [mode, Name, Memo]);
    }

    public void Cancel() => Report?.Invoke("OnCancel", []);

    public void Enter() => Ok();

    public void Tab() => TakeKeys(NameTyped && !ReferenceEquals(player.Focus, NameField) ? NameField : MemoField);
}
