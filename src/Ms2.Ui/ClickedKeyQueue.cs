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
            keys[i] = keys[i] with { Injected = true };
            press(e.Key);   // :5741
            i++;
        }
    }

    /// <summary>
    /// The key was injected as a press and not released yet: the input state CInputKeyHandler::IsKeyDown reads. A key queued
    /// again while it is down and dropped as down (not a quick slot key) is up here; the client's injected key stays down
    /// then. Every key ours queues is a quick slot's.
    /// </summary>
    public bool Down(int key)
    {
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Key == key) return keys[i].Injected;
        return false;
    }

    /// <summary>The print screen key the window procedure queues (windowservice.cpp:751, :761).</summary>
    public const int PrintScreenKey = 0x75;
}
