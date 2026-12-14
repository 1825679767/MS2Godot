namespace Ms2.Ui;

/// <summary>
/// WorldService m_9d0 (an ATL CRBMap&lt;int, int&gt; of key to state): the keys a click presses. SkillSlot::vfunc_13
/// (skillslot.cpp:448) queues a clicked quick slot's key through WorldService::FUN_141bc9fd0 @0x141bc9fd0
/// (worldservice_1.cpp:724, SetAt(key, 0): a queued key goes back to 0). WorldService::OnTick runs FUN_141bcd960
/// @0x141bcd960 (worldservice_1.cpp:5722-5745) each tick (:9583), over the keys in ascending order: a key at 0 goes to 1
/// and is injected as a press (CInputKeyHandler::InjectKeyPress), unless it is down already and neither the print screen
/// key 0x75 nor a quick slot key (CKeyTable::IsQuickSlotKey), when it is dropped; a key at 1 is injected as a release and
/// dropped. So a clicked key is down from the tick after the click to the tick after that, as a press that lasts one tick.
/// The print screen key's queue (windowservice.cpp:751/761) is not ported (ours takes the shot elsewhere). 0 B per tick.
/// The injected press goes through CInputKeyHandler::InjectKeyPress @0x14116de30 (unit_14116d540_inputkeyhandler.cpp:310-316)
/// and MS2InputService::InjectKeyPress @0x140d8b200 (ms2inputservice.cpp:389-396): nothing while the window has no focus
/// (g_bAppActive 0, <see cref="AppActive"/>); a combo key is injected as its two pad keys (InjectComboKeyPress @0x140d8b7e0,
/// :558-573), else the key alone (InjectSingleKeyPress @0x140d8d840, :1179-1241, <see cref="InjectRecords"/>). The release
/// (InjectKeyRelease @0x14116de70 / @0x140d8b250) has no focus test.
/// </summary>
public sealed class ClickedKeyQueue
{
    struct Entry { public int Key; public int State; public bool Injected; }

    readonly List<Entry> keys = new(4);

    /// <summary>The queue holds no key.</summary>
    public bool Empty => keys.Count == 0;

    /// <summary>WorldService::FUN_141bc9fd0 @0x141bc9fd0 (worldservice_1.cpp:724): SetAt(key, 0).</summary>
    public void Queue(int key)
    {
        int i = 0;
        while (i < keys.Count && keys[i].Key < key) i++;
        if (i < keys.Count && keys[i].Key == key) keys[i] = keys[i] with { State = 0 };
        else keys.Insert(i, new Entry { Key = key });
    }

    /// <summary>
    /// WorldService::FUN_141bcd960 @0x141bcd960 (worldservice_1.cpp:5722-5745): one tick over the queue.
    /// <paramref name="keyDown"/> is CInputKeyHandler::IsKeyDown(key, false, 0) and <paramref name="isQuickSlotKey"/>
    /// CKeyTable::IsQuickSlotKey; <paramref name="press"/> and <paramref name="release"/> are InjectKeyPress and InjectKeyRelease.
    /// </summary>
    public void Tick(Func<int, bool> keyDown, Func<int, bool> isQuickSlotKey, Action<int> press, Action<int> release)
    {
        for (int i = 0; i < keys.Count;)
        {
            var e = keys[i];
            if (e.State != 0)
            {
                keys.RemoveAt(i);   // :5729-5733
                release(e.Key);
                continue;
            }
            keys[i] = e with { State = 1 };   // :5736
            bool quick = isQuickSlotKey(e.Key);
            if (keyDown(e.Key) && e.Key != PrintScreenKey && !quick)
            {
                keys.RemoveAt(i);   // :5738-5739
                continue;
            }
            // :5741 InjectKeyPress: the press is read (the cast) only when the inject records a key into the input state
            bool recorded = AppActive && InjectRecords(e.Key, PadPresent);
            keys[i] = keys[i] with { Injected = recorded };
            if (recorded) press(e.Key);
            i++;
        }
    }

    /// <summary>
    /// The key was injected as a press and not released yet: the input state CInputKeyHandler::IsKeyDown reads. A key queued
    /// again while it is down and dropped as down (not a quick slot key) is up here; the client's injected key stays down
    /// then. Every key ours queues is a quick slot's. An injected combo key holds its two pad keys down, and a combo key is
    /// down while both its keys are (IsComboKeyDown @0x140d8b600, :501-516).
    /// </summary>
    public bool Down(int key)
    {
        if (PadInput.IsComboKey(key, out int first, out int second)) return Down(first) && Down(second);
        for (int i = 0; i < keys.Count; i++)
        {
            var e = keys[i];
            if (!e.Injected) continue;
            if (e.Key == key) return true;
            if (PadInput.IsComboKey(e.Key, out first, out second) && (first == key || second == key)) return true;
        }
        return false;
    }

    /// <summary>g_bAppActive: the window has the focus. CInputKeyHandler::InjectKeyPress and MS2InputService::InjectKeyPress
    /// (ms2inputservice.cpp:391) inject nothing without it.</summary>
    public bool AppActive = true;

    /// <summary>m_spGamePad: a pad is there. InjectSingleKeyPress records a pad key into the pad's state only then.</summary>
    public bool PadPresent;

    /// <summary>
    /// MS2InputService::InjectKeyPress's record (ms2inputservice.cpp:389-396): a combo key (InjectComboKeyPress, :558-573)
    /// records its first pad key, then its second; any other key goes to InjectSingleKeyPress (:1179-1241), which records a
    /// keyboard key (CKeyTable::IsKeyboardKey, below 0x91, keytable.cpp:2518-2523; 0 and -1 never), and with a pad a pad
    /// button (0x92..0xa1, RecordButtonPress) or a stick direction (0xa3..0xaa, SetRawAxisValue); a mouse key or any other
    /// id records nothing. A combo's pad keys are never 0, so its first inject never fails; without a pad both record nothing.
    /// </summary>
    public static bool InjectRecords(int key, bool padPresent)
    {
        if (PadInput.IsComboKey(key, out int first, out int second))
            return InjectRecords(first, padPresent) && InjectRecords(second, padPresent);
        if (key == 0 || key == -1) return false;
        if (key < KeyboardKeys.Count) return true;   // GetKeyboardCode: RecordKeyPress
        return padPresent && ((key > 0x91 && key < 0xa2) || (key >= 0xa3 && key <= 0xaa));
    }

    /// <summary>The print screen key the window procedure queues (windowservice.cpp:751, :761).</summary>
    public const int PrintScreenKey = 0x75;
}
