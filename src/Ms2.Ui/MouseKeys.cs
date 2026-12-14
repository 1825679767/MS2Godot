namespace Ms2.Ui;

/// <summary>
/// The client's mouse button keys. A key id 0xc9..0xcf is a mouse button (CKeyTable::IsMouseButtonKey, keytable.cpp:2527: id &gt; 0xc8 and
/// id &lt; 0xd0) and MS2InputService reads it as the NiInputMouse button id - 200 (GetMouseButtonIndex, ms2inputservice.cpp:415-423): 1
/// right, 2 middle, 3 and 4 the side buttons, 5 to 7 more extra buttons. InitKeys (keytable.cpp:622) makes a key for each id 1..0xcf
/// that string/&lt;lang&gt;/keyname.xml names, so the middle, side and extra buttons can be bound in the options' key editor, and
/// FindActiveKey(0) polls every one of them. The ids 0xc8 (the left button) and 0xc9 (the right) have no name, so no action takes them.
/// </summary>
public static class MouseKeys
{
    /// <summary>The first mouse button id after the left button's 0xc8 (IsMouseButtonKey's lower bound is exclusive).</summary>
    public const int FirstId = 0xc9;
    /// <summary>The end of the mouse button ids, exclusive.</summary>
    public const int EndId = 0xd0;
    /// <summary>The first id the key name table gives a name (the middle button).</summary>
    public const int FirstNamedId = 0xca;

    /// <summary>CKeyTable::IsMouseButtonKey (keytable.cpp:2527).</summary>
    public static bool IsMouseButtonKey(int id) => id >= FirstId && id < EndId;

    /// <summary>MS2InputService::GetMouseButtonIndex (ms2inputservice.cpp:415): the button id of a key id, -1 for one that is no mouse key.</summary>
    public static int ButtonIndex(int id) => IsMouseButtonKey(id) ? id - 200 : -1;

    /// <summary>The key id of a NiInputMouse button id (the inverse of <see cref="ButtonIndex"/>), 0 for the left button and any other id.</summary>
    public static int IdOfButtonIndex(int index) => index >= 1 && index <= 7 ? 200 + index : 0;
}
