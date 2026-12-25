using System.Xml.Linq;
using System.Globalization;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CKeyTable's keyboard keys and their bound actions, as far as the HUD's key captions need them (ms2/client/ms2/keytable.cpp).
/// InitKeys (:622) makes a key for every id 1..0xcf that has a name in string table 5 (string/&lt;lang&gt;/keyname.xml;
/// CStringTable::FUN_1418125b0 sends a plain key id to FUN_141811980(5, id), stringtable.cpp:799, and table/string.xml row 5 is
/// keyName), plus the game pad combine keys. FUN_1414297e0 (:429) then reads table/default/DefaultKey.xml: each
/// &lt;key keyCode code type priority&gt; row fills the key's action code, type and priority, game pad keys skipped; and
/// RebuildActionKeyMaps (:2654) maps each action code to its keys. <see cref="Apply"/> takes the bindings the server keeps
/// for the player (the KeyTable packet).
/// </summary>
public sealed class KeyTable : IKeyTable
{
    sealed class Key { public string Name; public long Code; public int Type, Priority, Slot; }

    // keys in key order for the walks; byId for the lookups: on .NET 8, SortedDictionary<int, T>.TryGetValue allocates 24 B a
    // call where Dictionary allocates none, and the HUD looks keys up per frame (IsKeyOfSkill, GetKeySkillId).
    readonly SortedDictionary<int, Key> keys = new();
    readonly Dictionary<int, Key> byId = new();
    readonly Dictionary<long, List<int>> actionKeys = new();   // CKeyTable::m_actionKeys (keytable.cpp:2656)
    readonly Dictionary<int, List<int>> slotKeys = new();      // CKeyTable::m_d8 (keytable.cpp:2657)
    readonly Dictionary<int, (int Type, long Code, int Slot, int Priority)> backup = new();
    readonly Dictionary<string, string> names = new();
    byte[] defaultKeys;
    byte[] defaultMouseKeys;
    byte[] defaultPadKeysPs, defaultPadKeysXbox;
    // the files' rows, parsed on first use (the pad checks read them several times per table load)
    Dictionary<int, PadRow> padRowsPs, padRowsXbox;
    readonly Dictionary<int, List<KeySetting>> settings = new();
    readonly GameStrings strings;
    Dictionary<string, string> skillNames;

    public const string DefaultKeyPath = "table/default/defaultkey.xml";
    public const string DefaultMouseControlKeyPath = "table/default/defaultmousecontrolkey.xml";
    public const string DefaultPsKeyPath = "table/default/defaultpskey.xml";
    public const string DefaultXboxKeyPath = "table/default/defaultxboxkey.xml";

    /// <summary>CKeyTable::GetLocked (m_nLocked): when true, key sends and UIKeySettingSelectDialog buttons are disabled (keytable.cpp:380,405, uikeysettingselectdialog.cpp:87).</summary>
    public bool Locked { get; set; }
    /// <summary>m_bDirty: set when key bindings change; cleared by <see cref="SendKeysToServer"/> (keytable.cpp:403,424,492).</summary>
    public bool IsDirty { get; private set; }
    /// <summary>CKeyTable::SendKeyTableMode1 (@0x1414294e0, keytable.cpp:378): raised per changed key (and its pair key) in <see cref="SetKeyBindingAndSync"/>.</summary>
    public event Action<KeyBinding> KeyBindingChanged;
    /// <summary>CKeyTable::SendKeysToServer (@0x141429600, keytable.cpp:399): raised with the full m_keys table on mode 2 save.</summary>
    public event Action<IReadOnlyList<KeyBinding>> KeysSentToServer;

    /// <summary>InitKeys (:679): keys that take each other's binding (Alt, Shift, Ctrl and 0x82/0x83 left and right).</summary>
    static readonly Dictionary<int, int> PairKeys = new()
    {
        [0x82] = 0x83, [0x83] = 0x82, [0x38] = 0x76, [0x76] = 0x38, [0x2a] = 0x36, [0x36] = 0x2a, [0x1d] = 0x6b, [0x6b] = 0x1d,
    };

    /// <summary>CKeyTable::GetPairKey @0x14142c830 (keytable.cpp:1143-1146): the other key of a pair (<see cref="PairKeys"/>).</summary>
    public static bool GetPairKey(int key, out int pair) => PairKeys.TryGetValue(key, out pair);

    /// <summary>InitKeys (:653): the quick slot actions 500001..500025, slot i = action 0x7a121 + i.</summary>
    public const long FirstQuickSlotAction = 0x7a121;
    public const int QuickSlotActionCount = 25;

    /// <summary>Client-only Photo Mode action id (listed in key settings category 11 beside Screenshot 0x493ef; never sent to the server).</summary>
    public const long PhotoModeAction = 0x494ff;
    /// <summary>Key setting category 11 (Screenshot / Camera Zoom / Hide UI) where Photo Mode is listed.</summary>
    public const int PhotoModeCategory = 11;
    /// <summary>Default Photo Mode key: DIK_BACKSLASH (0x2b), unbound in both DefaultKey.xml and DefaultMouseControlKey.xml on KMS and GMS2.</summary>
    public const int DefaultPhotoModeKey = 0x2b;
    /// <summary>Display label of <see cref="PhotoModeAction"/> on the key settings page.</summary>
    public const string PhotoModeActionLabel = "Photo Mode";

    /// <summary>True for client-only actions stored locally in user://settings.cfg and never sent in KeyTable packets.</summary>
    public static bool IsLocalOnlyAction(long action) => action == PhotoModeAction;

    int photoModePrimary, photoModeSecondary;
    int photoModeBackupPrimary, photoModeBackupSecondary;
    bool photoModeCustom, photoModeBackupCustom, localDirty;

    /// <summary>Raised on <see cref="SendKeysToServer"/> when client-only Photo Mode bindings changed (primary, secondary DIK codes).</summary>
    public event Action<int, int> LocalKeysSaved;

    /// <summary>Loads saved client-only Photo Mode key bindings from local settings (0 = unbound).</summary>
    public void SetPhotoModeKeys(int primary, int secondary)
    {
        primary = ValidLocalKey(primary) ? primary : 0;
        secondary = ValidLocalKey(secondary) && secondary != primary ? secondary : 0;
        photoModePrimary = photoModeBackupPrimary = primary;
        photoModeSecondary = photoModeBackupSecondary = secondary;
        photoModeCustom = photoModeBackupCustom = true;
        localDirty = false;
    }

    bool ValidLocalKey(int key) => key != 0 && byId.ContainsKey(key) && IsKeyRebindable(key) && !IsGamepadKey(key);

    void ResetPhotoModeKeysToDefault(bool markDirty)
    {
        photoModePrimary = ValidLocalKey(DefaultPhotoModeKey) && (!byId.TryGetValue(DefaultPhotoModeKey, out var k) || k.Code == 0)
            ? DefaultPhotoModeKey : 0;
        photoModeSecondary = 0;
        photoModeCustom = false;
        if (markDirty) localDirty = true;
    }

    /// <summary>A table without packs: no keys, no names. Every call makes a new one (the table is mutable: <see cref="Locked"/>,
    /// <see cref="Apply"/>, the bindings), so no two readers share one and one cannot change what another reads.</summary>
    public static KeyTable CreateEmpty() => new(true);

    /// <summary>Whether this table was made without packs (<see cref="CreateEmpty"/>): it keeps no short keys.</summary>
    public bool IsEmpty => empty;

    readonly bool empty;
    KeyTable(bool empty) { this.empty = empty; }

    public KeyTable(PackSet packs, params string[] languages)
    {
        strings = new GameStrings(packs, languages);
        names = strings.Table("keyname", "name");
        LoadKeySettingTable(packs);
        AddNamedKeys();
        AddCombineKeys();
        if (packs.Exists("Xml", DefaultKeyPath)) defaultKeys = packs.Read("Xml", DefaultKeyPath);
        if (packs.Exists("Xml", DefaultMouseControlKeyPath)) defaultMouseKeys = packs.Read("Xml", DefaultMouseControlKeyPath);
        padRowsPs = padRowsXbox = null;
        if (packs.Exists("Xml", DefaultPsKeyPath)) defaultPadKeysPs = packs.Read("Xml", DefaultPsKeyPath);
        if (packs.Exists("Xml", DefaultXboxKeyPath)) defaultPadKeysXbox = packs.Read("Xml", DefaultXboxKeyPath);
        LoadDefaultKeys();
        ResetPhotoModeKeysToDefault(markDirty: false);
        photoModeBackupPrimary = photoModePrimary;
        photoModeBackupSecondary = photoModeSecondary;
        photoModeBackupCustom = photoModeCustom;
    }

    /// <summary>CKeyTable::MakeCombineKey (@0x141430e70, keytable.cpp:2339-2348).</summary>
    public static int MakeCombineKey(int first, int second, int mode) =>
        ((mode & 0xff) << 16) | (((first - 0x91) & 0xff) << 8) | ((second - 0x91) & 0xff);

    void AddKey(int id, Key key) { keys[id] = key; byId[id] = key; }

    /// <summary>InitKeys (keytable.cpp:622): a key for each id 1..0xcf the key name table names; then the modifier + wheel keys
    /// (our addition, <see cref="WheelKeys"/>) on their unnamed ids.</summary>
    void AddNamedKeys()
    {
        for (int k = 1; k < 0xd0; k++)
            if (names.TryGetValue(k.ToString(CultureInfo.InvariantCulture), out var n) && !string.IsNullOrEmpty(n))
                AddKey(k, new Key { Name = n });
        for (int k = WheelKeys.FirstId; k < WheelKeys.EndId; k++)
            if (!byId.ContainsKey(k)) AddKey(k, new Key { Name = WheelKeys.Name(k) });
    }

    /// <summary>InitKeys (keytable.cpp:632-652): 112 gamepad combine keys (4 modifiers 0x96..0x99 x 28 targets), each where both
    /// of its keys are named.</summary>
    void AddCombineKeys()
    {
        for (int first = 0x96; first <= 0x99; first++)
        {
            for (int second = 0x92; second < 0xa2; second++)
            {
                if (second >= 0x96 && second <= 0x99) continue;
                AddCombineKey(first, second, 0xf0);
            }
            for (int second = 0xa3; second < 0xb3; second++)
                AddCombineKey(first, second, 0xf1);
        }
    }

    /// <summary>CKeyTable::CreateCombineKeyString (@0x141430ee0, keytable.cpp:2352-2367) + InitKeys (:639-650).</summary>
    void AddCombineKey(int first, int second, int mode)
    {
        if (!byId.TryGetValue(first, out var f) || !byId.TryGetValue(second, out var s)) return;
        AddKey(MakeCombineKey(first, second, mode), new Key { Name = $"{f.Name},{s.Name}" });
    }

    /// <summary>FUN_1414297e0 (:429) on DefaultKey.xml: each row fills its key's type, code and priority (the last row of a key
    /// code wins; game pad keys skipped; the slot is left as it is).</summary>
    public void LoadDefaultKeys() => LoadDefaultXml(defaultKeys, sendToServer: false);

    /// <summary>
    /// CKeyTable::FUN_1414297e0 (@0x1414297e0, keytable.cpp:429-496): loads DefaultKey.xml or DefaultMouseControlKey.xml
    /// (called by UIKeySettingSelectDialog @0x140c58690, uikeysettingselectdialog.cpp:106,111), marks dirty and sends
    /// SendOp::KeyTable mode 2 when <paramref name="sendToServer"/> is true.
    /// </summary>
    public bool LoadDefaultKeys(string xmlPath, bool sendToServer = false)
    {
        byte[] bytes = string.Equals(xmlPath, DefaultMouseControlKeyPath, StringComparison.OrdinalIgnoreCase)
            ? defaultMouseKeys
            : defaultKeys;
        return LoadDefaultXml(bytes, sendToServer);
    }

    /// <summary>ResetKeysToDefault's FUN_1414297e0(DefaultKey.xml, 0) (gameoptioninputdefault.cpp:473): nothing sent.</summary>
    public void LoadDefaultKeyboardKeys()
    {
        LoadDefaultKeys(DefaultKeyPath, sendToServer: false);
        ResetPhotoModeKeysToDefault(markDirty: true);
    }

    /// <summary>
    /// CKeyTable::FUN_141429e60 (@0x141429e60, keytable.cpp:500-565) on DefaultPSKey.xml (pad kind 2) or DefaultXboxKey.xml (kinds 1
    /// and 3), as ResetKeysToDefault picks them (gameoptioninputdefault.cpp:451-461): only the game pad keys take the file's type, code
    /// and priority (a key the file lacks gets 0), then the table is dirty and sent to the server (unlike the keyboard reset).
    /// STILL-OPEN: FUN_141432360(code), the emotion skill bookkeeping per key (keytable.cpp:2674).
    /// </summary>
    public bool LoadDefaultPadKeys(int padKind)
    {
        var rows = DefaultPadRows(padKind);
        if (rows == null) return false;
        foreach (var (k, key) in keys)
        {
            if (!IsGamepadKey(k)) continue;
            var r = RowOf(rows, k);
            key.Type = r.Type; key.Code = r.Code; key.Priority = r.Priority;
        }
        IsDirty = true;
        RebuildActionKeyMaps();
        SendKeysToServer();
        return true;
    }

    /// <summary>
    /// CKeyTable::FUN_141431820 (@0x141431820, keytable.cpp:2478): the text of a game pad key on the HUD. Empty while the game pad
    /// option's Use byte is off; for pad kind 2 the four shoulder keys 0x96..0x99 read L1, L2, R1, R2 (any other key: empty);
    /// otherwise the key table's name for the key.
    /// </summary>
    public string GamepadKeyText(int key, bool gamepadUse, int padKind)
    {
        if (!gamepadUse) return "";
        if (padKind == 2)
            return key switch { 0x96 => "L1", 0x97 => "L2", 0x98 => "R1", 0x99 => "R2", _ => "" };
        return byId.TryGetValue(key, out var k) ? k.Name : "";
    }

    bool LoadDefaultXml(byte[] xmlBytes, bool sendToServer)
    {
        if (xmlBytes == null) return false;
        var rows = new Dictionary<int, XElement>();
        foreach (var e in GameStrings.Parse(xmlBytes).Descendants("KeyConfig").Descendants("key"))
            if (int.TryParse((string)e.Attribute("keyCode"), out var kc)) rows[kc] = e;     // byKey[nKeyCode] = pNode
        foreach (var (k, key) in keys)
        {
            if (IsGamepadKey(k)) continue;
            if (rows.TryGetValue(k, out var e))
            {
                key.Type = Atoi((string)e.Attribute("type"));
                key.Code = long.TryParse((string)e.Attribute("code"), out var c) ? c : 0;
                key.Priority = Atoi((string)e.Attribute("priority"));
            }
            else
            {
                // keytable.cpp:471-487: keys missing from the XML get empty attributes -> 0
                key.Type = 0; key.Code = 0; key.Priority = 0;
            }
        }
        IsDirty = true;
        RebuildActionKeyMaps();
        ClearConflictingPhotoModeKeys();
        if (sendToServer) SendKeysToServer();
        return true;
    }

    /// <summary>CKeyTable::SendKeysToServer (@0x141429600, keytable.cpp:399-425): emits mode 2 with all m_keys entries when
    /// dirty and unlocked. Note: the client also guards on GetCurrentSceneId() == 0x620000c (game scene, :401); in this port
    /// the only live callers run inside the field HUD.</summary>
    public bool SendKeysToServer()
    {
        bool savedLocal = false;
        if (localDirty)
        {
            localDirty = false;
            LocalKeysSaved?.Invoke(photoModePrimary, photoModeSecondary);
            savedLocal = true;
        }
        if (!IsDirty || Locked) return savedLocal;
        var snapshot = SnapshotBindings();
        KeysSentToServer?.Invoke(snapshot);
        IsDirty = false;
        sentSinceBackup = true;
        return true;
    }

    /// <summary>The keys bound to an action (code not 0), keyboard and pad; for the key table's log lines.</summary>
    public int BindingCount
    {
        get
        {
            int n = 0;
            foreach (var key in keys.Values) if (key.Code != 0) n++;
            return n;
        }
    }

    /// <summary>All key bindings in m_keys key-code order (the payload of SendKeysToServer mode 2, keytable.cpp:410-422).</summary>
    public List<KeyBinding> SnapshotBindings()
    {
        var list = new List<KeyBinding>(keys.Count);
        foreach (var (k, v) in keys)
            list.Add(new KeyBinding(k, v.Type, v.Code, v.Slot, v.Priority));
        return list;
    }

    /// <summary>Exports all keyboard and gamepad bindings in key-code order for settings backup/export.</summary>
    public List<KeyBindEntry> ExportBindings()
    {
        var list = new List<KeyBindEntry>(keys.Count);
        foreach (var (k, v) in keys)
            list.Add(new KeyBindEntry(k, v.Type, v.Code, v.Slot, v.Priority));
        return list;
    }

    /// <summary>
    /// Replaces all keyboard and gamepad bindings from an imported settings archive, rebuilds action lookup maps,
    /// refreshes the backup snapshot, and optionally syncs mode 2 to the server.
    /// </summary>
    public int ApplyImportedBindings(IReadOnlyList<KeyBindEntry> imported, bool sendToServer = true)
    {
        if (imported == null || imported.Count == 0) return 0;
        ClearAllBindings();
        int applied = 0;
        for (int i = 0; i < imported.Count; i++)
        {
            var b = imported[i];
            if (!byId.TryGetValue(b.Key, out var k)) continue;
            int slot = b.Code >= FirstQuickSlotAction && b.Code < FirstQuickSlotAction + QuickSlotActionCount ? 0 : b.Slot;
            k.Type = b.Type;
            k.Code = b.Code;
            k.Slot = slot;
            k.Priority = b.Priority;
            applied++;
        }
        IsDirty = true;
        RebuildActionKeyMaps();
        BackupKeys();
        if (sendToServer) SendKeysToServer();
        return applied;
    }

    public bool TryGetBinding(int key, out KeyBinding binding)
    {
        if (byId.TryGetValue(key, out var k))
        {
            binding = new KeyBinding(key, k.Type, k.Code, k.Slot, k.Priority);
            return true;
        }
        binding = default;
        return false;
    }

    /// <summary>CKeyTable::BackupKeys (@0x14142a510, keytable.cpp:568).</summary>
    public void BackupKeys()
    {
        backup.Clear();
        sentSinceBackup = false;
        foreach (var (k, v) in keys)
            backup[k] = (v.Type, v.Code, v.Slot, v.Priority);
        photoModeBackupPrimary = photoModePrimary;
        photoModeBackupSecondary = photoModeSecondary;
        photoModeBackupCustom = photoModeCustom;
    }

    /// <summary>The server got a newer table than the backup (the pad's default keys are sent at once).</summary>
    bool sentSinceBackup;

    /// <summary>CKeyTable::RestoreKeysFromBackup (keytable.cpp; gameoptioninputdefault.cpp:595). Ours: when the server already got the
    /// keys that are dropped here it gets the old ones again, else they would be back at the next login.</summary>
    public void RestoreKeysFromBackup()
    {
        if (backup.Count == 0) return;
        foreach (var (k, b) in backup)
            if (byId.TryGetValue(k, out var v)) { v.Type = b.Type; v.Code = b.Code; v.Slot = b.Slot; v.Priority = b.Priority; }
        photoModePrimary = photoModeBackupPrimary;
        photoModeSecondary = photoModeBackupSecondary;
        photoModeCustom = photoModeBackupCustom;
        localDirty = false;
        RebuildActionKeyMaps();
        if (!sentSinceBackup) return;
        IsDirty = true;
        SendKeysToServer();
        sentSinceBackup = false;
    }

    /// <summary>CKeyTable::SetKeyBindingAndSync (@0x14142b250, keytable.cpp:703-714): updates key (and its pair key) and sends mode 1 for each.</summary>
    public bool SetKeyBindingAndSync(int key, int type, long code, int slot, int priority)
    {
        if (!SetBinding(key, type, code, slot, priority)) return false;
        if (code != 0) ClearPhotoModeKey(key);
        IsDirty = true;
        if (!Locked && TryGetBinding(key, out var primary))
        {
            KeyBindingChanged?.Invoke(primary);
            if (PairKeys.TryGetValue(key, out var pair) && TryGetBinding(pair, out var paired))
                KeyBindingChanged?.Invoke(paired);
        }
        return true;
    }

    /// <summary>ClearAllBindings (:599): code, slot and type to 0 (the priority stays).</summary>
    public void ClearAllBindings()
    {
        foreach (var key in keys.Values) { key.Code = 0; key.Slot = 0; key.Type = 0; }
        RebuildActionKeyMaps();
    }

    /// <summary>FUN_141431c80 (bSave 0): binds <paramref name="key"/>; a quick slot action takes slot 0, an unchanged binding and a
    /// code with no name (<see cref="ActionName"/>: table 4 for skill ids, else table 5) are refused, and the key's pair key (left/right) gets the same binding.</summary>
    public bool SetBinding(int key, int type, long code, int slot, int priority)
    {
        if (!byId.TryGetValue(key, out var k)) return false;
        if (code >= FirstQuickSlotAction && code < FirstQuickSlotAction + QuickSlotActionCount) slot = 0;     // IsQuickSlotAction
        if (k.Type == type && k.Code == code && k.Slot == slot && k.Priority == priority) return false;    // stKeyData::FUN_1414287c0
        if (code != 0 && string.IsNullOrEmpty(ActionName(code))) return false;       // CStringTable::FUN_1418125b0: an emotion (skill) id's name is in string table 4
        foreach (var t in PairKeys.TryGetValue(key, out var pair) && byId.TryGetValue(pair, out var pk) ? new[] { k, pk } : new[] { k })
        {
            t.Type = type; t.Code = code; t.Priority = priority; t.Slot = slot;
        }
        RebuildActionKeyMaps();
        return true;
    }

    /// <summary>OnKeyTable mode 0 (keytable.cpp:285-350): ClearAllBindings, then DefaultKey.xml (use-default flag or no
    /// bindings) and, with feature 0xb5 (<paramref name="padKind"/> not null), the pad file of GetPadKind (kind 2 the PS file, else
    /// the Xbox one; keytable.cpp:296-303, 312-319), or each binding of the packet, followed by BackupKeys (:349).
    /// STILL-OPEN: FUN_141432360(code), the emotion bookkeeping per bound code (:331).</summary>
    public void Apply(ServerKeyTable t, Func<int> padKind = null)
    {
        if (t == null || !t.Loaded) return;
        ClearAllBindings();
        if (t.UsesDefaultKeys)
        {
            LoadDefaultKeys();
            if (padKind != null) LoadDefaultPadKeys(padKind() == 2 ? 2 : 1);
        }
        else foreach (var b in t.Bindings) SetBinding(b.Key, b.Type, b.Code, b.Slot, b.Priority);
        // Never allow a client-only Photo Mode binding (default or custom) to collide with a server binding
        // after character switch or server table apply.
        ClearConflictingPhotoModeKeys();
        BackupKeys();
    }

    void ClearConflictingPhotoModeKeys()
    {
        if (photoModePrimary != 0 && HasServerBinding(photoModePrimary)) photoModePrimary = 0;
        if (photoModeSecondary != 0 && HasServerBinding(photoModeSecondary)) photoModeSecondary = 0;
    }

    bool HasServerBinding(int key)
    {
        if (byId.TryGetValue(key, out var k) && k.Code != 0) return true;
        return PairKeys.TryGetValue(key, out int pair) && byId.TryGetValue(pair, out var pk) && pk.Code != 0;
    }

    /// <summary>OnKeyTable mode 0 in the game scene, at its build and for every later KeyTable packet alike: <see cref="Apply"/>, then
    /// with the pad option on (<paramref name="scenePadKind"/> not null) the scene's pad check, <see cref="LoadDefaultPadKeysIfUnset"/>
    /// with the pad kind of that moment. A later packet re-applies the saved rows, so without the check the Xbox rows of a table saved
    /// while no pad was found came back on a PlayStation pad (GitHub issue #128).</summary>
    public void ApplyInScene(ServerKeyTable t, Func<int> defaultsKind, Func<int> scenePadKind)
    {
        Apply(t, defaultsKind);
        if (scenePadKind != null && t != null && t.Loaded) LoadDefaultPadKeysIfUnset(scenePadKind());
    }

    /// <summary>The action the game pad's own keys carry (FindKeyByActionAndPriority(0x30d41, 2) == 0 means no pad key is set,
    /// SetGamePadEnabled @0x140d8b900, ms2inputservice.cpp:615).</summary>
    public const long PadMarkerAction = 0x30d41;

    /// <summary>The pad file load of SetGamePadEnabled's enable path (ms2inputservice.cpp:615-621): when no key carries
    /// <see cref="PadMarkerAction"/> at priority 2, kind 2 loads the PS file and every other kind the Xbox one.</summary>
    /// <remarks>Also (a fix beyond the client, GitHub issue #128): with a pad of a known kind (1 or 2) whose layout rows
    /// (<see cref="PadLayoutKind"/>) are the other kind's, the own kind's file gives those rows (<see cref="LoadPadLayoutRows"/>).
    /// The table's default load at login (OnKeyTable mode 0) follows GetPadKind, which is 0 while the pad option is off or no pad
    /// is found, so a PlayStation pad player who turned the pad on later kept the Xbox rows: read on the PlayStation layout, Cross
    /// cancelled, Square jumped, Circle interacted, and the interact prompt drew the Circle. The two files differ only by the face
    /// buttons' layout (DefaultXboxKey 0x9b jump / 0x9c interact / 0x9d cancel, DefaultPSKey 0x9d / 0x9b / 0x9c), so each file
    /// is right only for its own kind. Only those rows move: a change the player made to any other pad key stays, and layout rows
    /// the player changed (neither file's) are left as they are.</remarks>
    public bool LoadDefaultPadKeysIfUnset(int padKind)
    {
        bool padRows = FindKeyByActionAndPriority(PadMarkerAction, 2) != 0;
        int layout = padRows ? PadLayoutKind() : 0;
        bool untouched = layout != 0 && PadRowsAreDefault(layout);
        bool loaded = !padRows ? LoadDefaultPadKeys(padKind == 2 ? 2 : 1)
            : (padKind == 1 || padKind == 2) && layout == (padKind == 2 ? 1 : 2) && LoadPadLayoutRows(padKind);
        PadCheckLog?.Invoke(PadCheckLine(padKind, padRows, layout, untouched, loaded));
        return loaded;
    }

    /// <summary>The log of each pad row check (<see cref="LoadDefaultPadKeysIfUnset"/>, <see cref="PadCheckLine"/>); null: none.</summary>
    public Action<string> PadCheckLog { get; set; }

    /// <summary>The pad row check's log line (GitHub issue #128: it tells a table on the other kind's layout from one the player
    /// changed): the pad kind, what the pad rows held (none, the Xbox or PlayStation layout, changed) and whether a file's rows loaded.</summary>
    public static string PadCheckLine(int padKind, bool padRows, int layout, bool untouched, bool loaded) =>
        $"pad keys: pad kind {padKind} ({PadKinds.KindName(padKind)}), rows "
        + (!padRows ? "none" : layout == 1 ? "xbox layout" : layout == 2 ? "playstation layout" : "changed by the player")
        + (padRows && layout != 0 ? (untouched ? " (untouched)" : " (other keys changed)") : "")
        + (loaded ? ", the pad file's rows loaded" : ", kept");

    /// <summary>Whether every game pad key holds the type, code and priority of the default pad file of <paramref name="padKind"/>
    /// (a key the file lacks: unbound), as <see cref="LoadDefaultPadKeys"/> leaves them and the server gives them back.</summary>
    public bool PadRowsAreDefault(int padKind)
    {
        var rows = DefaultPadRows(padKind);
        if (rows == null) return false;
        foreach (var (k, key) in keys)
            if (IsGamepadKey(k) && !SamePadRow(key.Type, key.Code, key.Priority, RowOf(rows, k))) return false;
        return true;
    }

    /// <summary>The layout rows: the game pad keys whose rows differ between DefaultXboxKey.xml and DefaultPSKey.xml (the face
    /// buttons 0x9b, 0x9c, 0x9d and the 0xf005xx, 0xf006xx, 0xf008xx shoulder combinations of them, 12 keys); empty without both files.</summary>
    public List<int> PadLayoutKeys()
    {
        var list = new List<int>();
        var xbox = DefaultPadRows(1);
        var ps = DefaultPadRows(2);
        if (xbox == null || ps == null) return list;
        foreach (int k in keys.Keys)
            if (IsGamepadKey(k) && !SamePadRow(RowOf(xbox, k), RowOf(ps, k))) list.Add(k);
        return list;
    }

    /// <summary>The pad kind whose default file the layout rows (<see cref="PadLayoutKeys"/>) hold: all as the Xbox file (1) or all
    /// as the PS file (2); 0 when they hold neither (the player changed one), or without both files.</summary>
    public int PadLayoutKind()
    {
        var layoutKeys = PadLayoutKeys();
        if (layoutKeys.Count == 0) return 0;
        var xbox = DefaultPadRows(1);
        var ps = DefaultPadRows(2);
        bool asXbox = true, asPs = true;
        foreach (int k in layoutKeys)
        {
            var key = keys[k];
            asXbox &= SamePadRow(key.Type, key.Code, key.Priority, RowOf(xbox, k));
            asPs &= SamePadRow(key.Type, key.Code, key.Priority, RowOf(ps, k));
        }
        return asXbox ? 1 : asPs ? 2 : 0;
    }

    /// <summary>The layout rows (<see cref="PadLayoutKeys"/>) take the rows of <paramref name="padKind"/>'s file; the table is dirty
    /// and sent to the server, as <see cref="LoadDefaultPadKeys"/>.</summary>
    bool LoadPadLayoutRows(int padKind)
    {
        var own = DefaultPadRows(padKind);
        var layoutKeys = PadLayoutKeys();
        if (own == null || layoutKeys.Count == 0) return false;
        foreach (int k in layoutKeys)
        {
            var key = keys[k];
            var row = RowOf(own, k);
            key.Type = row.Type; key.Code = row.Code; key.Priority = row.Priority;
        }
        IsDirty = true;
        RebuildActionKeyMaps();
        SendKeysToServer();
        return true;
    }

    /// <summary>A default pad file row: the type, code and priority of one keyCode. A class, not a tuple: a map over a tuple
    /// (a value type) is a generic instance no precompiled image holds, which the JIT compiled on the first table load.</summary>
    sealed class PadRow
    {
        public static readonly PadRow Unbound = new(0, 0, 0);
        public readonly int Type, Priority;
        public readonly long Code;
        public PadRow(int type, long code, int priority) { Type = type; Code = code; Priority = priority; }
    }

    static PadRow RowOf(Dictionary<int, PadRow> rows, int key) => rows.TryGetValue(key, out var r) ? r : PadRow.Unbound;

    /// <summary>Two pad rows bind the same: equal, or both unbound (ClearAllBindings keeps a stale priority).</summary>
    static bool SamePadRow(PadRow a, PadRow b) => SamePadRow(a.Type, a.Code, a.Priority, b);

    static bool SamePadRow(int type, long code, int priority, PadRow b) =>
        (code == 0 && b.Code == 0) || (type == b.Type && code == b.Code && priority == b.Priority);

    /// <summary>The rows of DefaultPSKey.xml (pad kind 2) or DefaultXboxKey.xml (any other kind) by keyCode; null without the file.</summary>
    Dictionary<int, PadRow> DefaultPadRows(int padKind)
    {
        bool ps = padKind == 2;
        var cached = ps ? padRowsPs : padRowsXbox;
        if (cached != null) return cached;
        byte[] bytes = ps ? defaultPadKeysPs : defaultPadKeysXbox;
        if (bytes == null) return null;
        var rows = new Dictionary<int, PadRow>();
        foreach (var e in GameStrings.Parse(bytes).Descendants("KeyConfig").Descendants("key"))
            if (int.TryParse((string)e.Attribute("keyCode"), out var kc))
                rows[kc] = new PadRow(Atoi((string)e.Attribute("type")), long.TryParse((string)e.Attribute("code"), out var c) ? c : 0,
                    Atoi((string)e.Attribute("priority")));
        if (ps) padRowsPs = rows; else padRowsXbox = rows;
        return rows;
    }

    static int Atoi(string s) => int.TryParse(s, out var v) ? v : 0;

    /// <summary>IsGamepadKey (:2536).</summary>
    public static bool IsGamepadKey(long k) => (k > 0x91 && k < 0xb3) || (k > 0xf00000 && k < 0xf10811);

    readonly HashSet<int> shortKeys = new();   // m_shortKeys

    /// <summary>CKeyTable::IsShortKey @0x14142e6f0 (keytable.cpp:1725): a key a dialog took for itself; the own player's cast
    /// key pick (MyPC::FUN_141526730, mypc.cpp:1779/1799/1819), the compact auto-cast (skillslot.cpp:2460) and the quick slot
    /// item keys (FUN_14142bb10, keytable.cpp:969, not ported) skip it.</summary>
    public bool IsShortKey(int key) => shortKeys.Contains(key);

    /// <summary>Whether any key is short, so a caller can skip the key lookup that would ask <see cref="IsShortKey"/>.</summary>
    public bool HasShortKeys => shortKeys.Count != 0;

    /// <summary>CKeyTable::AddShortKey @0x14142e730 (keytable.cpp:1733). A table made without packs (<see cref="IsEmpty"/>)
    /// keeps none.</summary>
    public void AddShortKey(int key) { if (!IsEmpty) shortKeys.Add(key); }

    /// <summary>CKeyTable::RemoveShortKey @0x14142e770 (keytable.cpp:1740).</summary>
    public void RemoveShortKey(int key) => shortKeys.Remove(key);

    /// <summary>Raised at the end of <see cref="RebuildActionKeyMaps"/> (ChromaSDK::GetChromaManager()->RefreshKeys, keytable.cpp:2669).</summary>
    public event Action ActionKeyMapsRebuilt;

    /// <summary>
    /// CKeyTable::RebuildActionKeyMaps (@0x1414321f0, keytable.cpp:2654-2670): clears m_actionKeys and m_d8, then
    /// indexes every key in m_keys with a non-zero code by both code (m_actionKeys) and slot (m_d8).
    /// </summary>
    public void RebuildActionKeyMaps()
    {
        actionKeys.Clear();
        slotKeys.Clear();
        foreach (var (k, key) in keys)
        {
            if (key.Code == 0) continue;
            if (!actionKeys.TryGetValue(key.Code, out var byAction)) actionKeys[key.Code] = byAction = new List<int>(2);
            byAction.Add(k);
            if (!slotKeys.TryGetValue(key.Slot, out var bySlot)) slotKeys[key.Slot] = bySlot = new List<int>(2);
            bySlot.Add(k);
        }
        ActionKeyMapsRebuilt?.Invoke();
    }

    /// <summary>FindKeyByActionAndPriority (:1160): a key bound to <paramref name="action"/> at that priority; 0 = none.</summary>
    public int FindKeyByActionAndPriority(long action, int priority)
    {
        if (action == PhotoModeAction) return priority == 0 ? photoModePrimary : priority == 1 ? photoModeSecondary : 0;
        if (action == 0 || !actionKeys.TryGetValue(action, out var list)) return 0;
        for (int i = 0; i < list.Count; i++)
        {
            int k = list[i];
            if (byId.TryGetValue(k, out var key) && key.Priority == priority) return k;
        }
        return 0;
    }

    /// <summary>The keys m_actionKeys holds for an action, any priority (CKeyTable::IsActionKeyDown walks them, keytable.cpp:1037).</summary>
    public IEnumerable<int> KeysOfAction(long action)
    {
        if (action == PhotoModeAction)
        {
            if (photoModePrimary != 0 && photoModeSecondary != 0) return new[] { photoModePrimary, photoModeSecondary };
            if (photoModePrimary != 0) return new[] { photoModePrimary };
            if (photoModeSecondary != 0) return new[] { photoModeSecondary };
            return Array.Empty<int>();
        }
        return action != 0 && actionKeys.TryGetValue(action, out var list) ? list : Array.Empty<int>();
    }

    /// <summary>The keys m_d8 holds for a slot after <see cref="RebuildActionKeyMaps"/> (keytable.cpp:2667).</summary>
    public IReadOnlyList<int> KeysOfSlot(int slot) =>
        slotKeys.TryGetValue(slot, out var list) ? list : Array.Empty<int>();

    /// <summary>FindKeyByQuickSlot (:1202).</summary>
    public int FindKeyByQuickSlot(int index, int priority)
        => index < 0 || index >= QuickSlotActionCount ? 0 : FindKeyByActionAndPriority(FirstQuickSlotAction + index, priority);

    /// <summary>GetQuickSlotActionCount (@0x14142cbb0).</summary>
    public int GetQuickSlotActionCount() => QuickSlotActionCount;

    /// <summary>GetQuickSlotAction (@0x14142cbe0): 0 past the end.</summary>
    public long GetQuickSlotAction(int index) => index < 0 || index >= QuickSlotActionCount ? 0 : FirstQuickSlotAction + index;

    /// <summary>A table of only the given keys and names (string table 5: key ids and action codes) and the pad's combine keys
    /// of named pad keys, no DefaultKey.xml.</summary>
    internal KeyTable(IReadOnlyDictionary<string, string> keyNames)
    {
        names = new Dictionary<string, string>(keyNames);
        AddNamedKeys();
        AddCombineKeys();
    }

    bool IsPhotoModeKey(int key) =>
        key != 0 && (photoModePrimary == key || photoModeSecondary == key
            || (PairKeys.TryGetValue(key, out var pair) && (photoModePrimary == pair || photoModeSecondary == pair)));

    /// <summary>IsKeyBoundToAction @0x14142cd50 (:1254): the key's binding is <paramref name="action"/> and its type is not 0.</summary>
    public bool IsKeyBoundToAction(int key, long action) =>
        action == PhotoModeAction ? IsPhotoModeKey(key) : byId.TryGetValue(key, out var k) && k.Type != 0 && k.Code == action;

    /// <summary>IsQuickSlotAction @0x14142cf10 (:1285): one of m_quickSlotActions (500001..500025, InitKeys :653).</summary>
    public static bool IsQuickSlotAction(long code) => code >= FirstQuickSlotAction && code < FirstQuickSlotAction + QuickSlotActionCount;

    /// <summary>FindQuickSlotActionIndex @0x14142e220 (:1616): the action's index in m_quickSlotActions, -1 when none.</summary>
    public static int FindQuickSlotActionIndex(long code) => IsQuickSlotAction(code) ? (int)(code - FirstQuickSlotAction) : -1;

    /// <summary>IsQuickSlotKey @0x14142ce10 (keytable.cpp:1269-1281): a quick slot action's priority 0, 1 or 2 key is
    /// <paramref name="key"/> (no pair key, unlike <see cref="FindQuickSlotIndexByKey"/>).</summary>
    public bool IsQuickSlotKey(int key)
    {
        for (int i = 0; i < QuickSlotActionCount; i++)
            for (int priority = 0; priority < 3; priority++)
                if (FindKeyByActionAndPriority(FirstQuickSlotAction + i, priority) == key) return true;
        return false;
    }

    /// <summary>
    /// FindQuickSlotIndexByKey @0x14142dcb0 (:1488): the first quick slot whose priority 0, 1 or 2 key is <paramref name="key"/>
    /// or that key's pair key (GetPairKey); -1 when none.
    /// </summary>
    public int FindQuickSlotIndexByKey(int key)
    {
        for (int i = 0; i < QuickSlotActionCount; i++)
            for (int priority = 0; priority < 3; priority++)
            {
                int bound = FindKeyByActionAndPriority(FirstQuickSlotAction + i, priority);
                if (bound == key) return i;
                if (bound != 0 && PairKeys.TryGetValue(bound, out var pair) && pair == key) return i;
            }
        return -1;
    }

    /// <summary>CDynamicActionData::IsListed for an action code (korDynamicAction.xml lists the skill id). Set once by the host;
    /// null lists none. A call's own <c>dynamicActionListed</c> overrides it.</summary>
    public Func<long, bool> DynamicActionListed;

    /// <summary>CGuideManager::IsRestricted(8) (the guide's item / shortcut use limit). Set once by the host; null = never.</summary>
    public Func<bool> ShortcutsRestricted;

    /// <summary>FUN_141275260(0x888, 1, 1): the system notice of a refused type 1 key (common string s_tutorial_shortcutkey_limit).</summary>
    public Action ShortcutsRestrictedNotice;
    /// <summary>SkillDataTable::GetWeaponSkillId @gms 0x140463cb0 on a type 1 key's skill (keytable.cpp:1571, the global client
    /// only: <see cref="Skills.SlotWorld.WeaponSkill"/> changes no KMS skill); null = the skill itself.</summary>
    public Func<int, int> WeaponSkill;

    /// <summary>
    /// GetKeySkillId @0x14142d9b0 (:1418) on FindKeyData(key) (:1150): a quick slot action gives the skill of its slot on the
    /// current page (GetQuickSlotEntry, :1574; 0 for an empty slot); type 1 the key's slot, or 0 with the notice while the guide
    /// restricts limit 8 (<see cref="ShortcutsRestricted"/>; <paramref name="notify"/> false asks without the notice, for the
    /// per-frame polls); type 2 the action code when CDynamicActionData lists it (<paramref name="dynamicActionListed"/>, else
    /// <see cref="DynamicActionListed"/>, null = listed for none); else the key's slot.
    /// </summary>
    public int GetKeySkillId(int key, ServerKeyTable slots, Func<long, bool> dynamicActionListed = null, bool notify = true)
    {
        if (!byId.TryGetValue(key, out var k)) return 0;
        if (IsQuickSlotAction(k.Code))
        {
            int index = FindQuickSlotActionIndex(k.Code);
            if (index < 0 || slots == null) return 0;
            return slots.Entry(slots.CurrentPage, index).SkillId;
        }
        if (k.Type == 1)
        {
            if (ShortcutsRestricted?.Invoke() == true)
            {
                if (notify) ShortcutsRestrictedNotice?.Invoke();
                return 0;
            }
            return WeaponSkill?.Invoke(k.Slot) ?? k.Slot;
        }
        if (k.Type == 2)
        {
            var listed = dynamicActionListed ?? DynamicActionListed;
            return listed != null && listed(k.Code) ? (int)k.Code : 0;
        }
        return k.Slot;
    }

    /// <summary>
    /// CKeyTable::FUN_14142c6c0 @0x14142c6c0 (keytable.cpp:1125) for one key: the key is listed for the skill when its entry is
    /// valid (IsKeyEntryValid @0x14142cf60, :1292: a type and a code, a quick slot action's slot not empty, a type 1 key's slot
    /// not 0) and GetKeySkillId gives the skill (no dynamic action list, the one-argument form). Lookups only, no allocation.
    /// </summary>
    public bool IsKeyOfSkill(int key, int skillId, ServerKeyTable slots)
    {
        if (!byId.TryGetValue(key, out var k) || !IsKeyEntryValid(k, slots)) return false;
        return GetKeySkillId(key, slots, null, false) == skillId;
    }

    /// <summary>
    /// CKeyTable::FUN_14142c6c0 @0x14142c6c0 (keytable.cpp:1125-1139) walked by StateSkill::vfunc_8 (stateskill.cpp:651-660): some
    /// key of the table listed for the skill (<see cref="IsKeyOfSkill"/>) is down. The walk covers every key of the table, the
    /// pad's combined keys (<see cref="MakeCombineKey"/>, ids above the single keys) too. No allocation.
    /// </summary>
    public bool AnyKeyOfSkillDown(int skillId, ServerKeyTable slots, Func<int, bool> isDown)
    {
        foreach (var kv in byId)
            if (IsKeyEntryValid(kv.Value, slots) && GetKeySkillId(kv.Key, slots, null, false) == skillId && isDown(kv.Key)) return true;
        return false;
    }

    /// <summary>
    /// CKeyTable::IsSkillKeyPressed @0x14142c300 / IsSkillKeyDown @0x14142c0c0 (keytable.cpp:1010-1074) for one key: its entry is
    /// valid; a quick slot action key then counts when the current page has a quick slot of the skill with no item
    /// (FindQuickSlotBySkillAndItemUid(skill, 0): any slot of the page, not the key's own, and never an item's slot), any other
    /// key when its slot is the skill. Lookups only, no allocation.
    /// </summary>
    public bool IsSkillKey(int key, int skillId, ServerKeyTable slots)
    {
        if (!byId.TryGetValue(key, out var k) || !IsKeyEntryValid(k, slots)) return false;
        if (IsQuickSlotAction(k.Code)) return slots != null && slots.FindQuickSlotBySkillAndItemUid(skillId, 0) >= 0;
        return k.Slot == skillId;
    }

    /// <summary>IsKeyEntryValid @0x14142cf60 (keytable.cpp:1292-1314): a type and a code, a quick slot action's slot not empty
    /// on the current page, a type 1 key's slot not 0.</summary>
    bool IsKeyEntryValid(Key k, ServerKeyTable slots)
    {
        if (k.Type == 0 || k.Code == 0) return false;
        if (IsQuickSlotAction(k.Code))
        {
            int index = FindQuickSlotActionIndex(k.Code);
            return index >= 0 && slots != null && !slots.Entry(slots.CurrentPage, index).IsEmpty;
        }
        return k.Type != 1 || k.Slot != 0;
    }

    int[] boundIds = Array.Empty<int>();   // m_keys' keys and entries in order, copied once (the keys are made at load only)
    Key[] boundKeys = Array.Empty<Key>();

    /// <summary>
    /// CKeyTable::GetBoundKeys @0x14142c5d0 (keytable.cpp:1109-1121): the keys whose entry is valid and has a type, in the
    /// table's order, into <paramref name="into"/> (cleared first). 0 B once <paramref name="into"/> has grown.
    /// </summary>
    public void GetBoundKeys(List<int> into, ServerKeyTable slots)
    {
        into.Clear();
        EnsureBound();
        for (int i = 0; i < boundIds.Length; i++)
            if (IsKeyEntryValid(boundKeys[i], slots)) into.Add(boundIds[i]);
    }

    /// <summary>
    /// The game pad's keys (buttons, stick directions, combos: <see cref="IsGamepadKey"/>) that have an action, in the table's
    /// order, into <paramref name="into"/> (cleared first): the keys the per-frame pad read asks for a press (UISceneGame::vfunc_13's
    /// IsActionKeyPressed and MyPC's WasKeyPressed walk the same bindings). 0 B once <paramref name="into"/> has grown.
    /// </summary>
    public void GetBoundPadKeys(List<int> into)
    {
        into.Clear();
        EnsureBound();
        for (int i = 0; i < boundIds.Length; i++)
            if (boundKeys[i].Code != 0 && IsGamepadKey(boundIds[i])) into.Add(boundIds[i]);
    }

    void EnsureBound()
    {
        if (boundIds.Length == keys.Count) return;
        boundIds = new int[keys.Count];
        boundKeys = new Key[keys.Count];
        keys.Keys.CopyTo(boundIds, 0);
        keys.Values.CopyTo(boundKeys, 0);
    }

    /// <summary>
    /// CKeyTable::IsActionKeyDown @0x14142c270 (keytable.cpp:1037-1048): a key m_actionKeys holds for <paramref name="action"/>
    /// (a key bound to it, any priority) is down (<paramref name="isDown"/>, IsKeyDownGated). 0 B (the keys' entries are read
    /// in place, so a rebind is seen).
    /// </summary>
    public bool IsActionKeyDown(long action, Func<int, bool> isDown)
    {
        if (action == 0) return false;   // RebuildActionKeyMaps (:2663) leaves code 0 out
        EnsureBound();
        for (int i = 0; i < boundKeys.Length; i++)
            if (boundKeys[i].Code == action && isDown(boundIds[i])) return true;
        return false;
    }

    /// <summary>
    /// CKeyTable::IsActionKeyPressed @0x14142c4b0 (keytable.cpp:1079-1090): a key m_actionKeys holds for <paramref name="action"/>
    /// (a key bound to it, any priority) went down this frame (<paramref name="wasPressed"/>, WasKeyPressedGated). The edge
    /// twin of <see cref="IsActionKeyDown"/>. 0 B.
    /// </summary>
    public bool IsActionKeyPressed(long action, Func<int, bool> wasPressed) => IsActionKeyDown(action, wasPressed);

    /// <summary>The move actions Unk_PCMove::GetMoveDirection asks for (guideentity moveUp .. ; GetMoveDirection reads
    /// 0x30d41-0x30d48: up, down, left, right, then up-left, up-right, down-left, down-right), the jump (0x493e1), the walk hold
    /// (walkPress 0x493ea), the crawl hold (0x493e5, StateCrawl::vfunc_8 and the idle / walk / emotion / furniture input steps),
    /// the action key (interact, talk, portal: 0x493e2, FieldContents' action poll), and the confirm/cancel
    /// actions (CInputKeyHandler::IsEnterPressed 0x49408 @0x14116d890, IsEscapePressed 0x49409 @0x14116d840).</summary>
    public const long MoveUpAction = 0x30d41, MoveDownAction = 0x30d42, MoveLeftAction = 0x30d43, MoveRightAction = 0x30d44,
        MoveUpLeftAction = 0x30d45, MoveUpRightAction = 0x30d46, MoveDownLeftAction = 0x30d47, MoveDownRightAction = 0x30d48,
        JumpAction = 0x493e1, WalkAction = 0x493ea, CrawlAction = 0x493e5, InteractAction = 0x493e2, ConfirmAction = 0x49408, CancelAction = 0x49409;

    /// <summary>
    /// Unk_PCMove::GetMoveDirection's key part (@0x141683290, unit_141682f80.cpp:313-338): the direction is the move actions'
    /// keys down (Unk_PCMove::IsActionKeyDown, so whatever the key table binds: DefaultKey.xml's arrows, or W, A, S, D after
    /// the input-mode dialog loads DefaultMouseControlKey.xml), left over right and up over down; a diagonal action's key then
    /// sets both axes (no shipped table binds them, a rebind can). X is right, Y forward (the client's x is the other way:
    /// 0x30d43 left is x = 1, so 0x30d45 up-left is x = 1, y = 1 there and (-1, 1) here).
    /// </summary>
    public static (int X, int Y) MoveDirection(Func<long, bool> actionDown)
    {
        int x = actionDown(MoveLeftAction) ? -1 : actionDown(MoveRightAction) ? 1 : 0;
        int y = actionDown(MoveUpAction) ? 1 : actionDown(MoveDownAction) ? -1 : 0;
        return Diagonal(actionDown, x, y);
    }

    /// <summary>
    /// <see cref="MoveDirection(Func{long, bool})"/> with the opposite keys' press order kept in <paramref name="order"/>:
    /// <paramref name="lastWins"/> false gives the original's direction; true lets the newer key of a held left+right or
    /// up+down pair win (<see cref="OppositeMoveKeys"/>). The diagonal actions are read as in the original.
    /// </summary>
    public static (int X, int Y) MoveDirection(Func<long, bool> actionDown, ref OppositeMoveKeys order, bool lastWins)
    {
        var (x, y) = order.Resolve(actionDown(MoveLeftAction), actionDown(MoveRightAction), actionDown(MoveUpAction),
            actionDown(MoveDownAction), lastWins);
        return Diagonal(actionDown, x, y);
    }

    static (int X, int Y) Diagonal(Func<long, bool> actionDown, int x, int y)
    {
        if (actionDown(MoveUpLeftAction)) return (-1, 1);
        if (actionDown(MoveUpRightAction)) return (1, 1);
        if (actionDown(MoveDownLeftAction)) return (-1, -1);
        if (actionDown(MoveDownRightAction)) return (1, -1);
        return (x, y);
    }

    /// <summary>The held item action (CKeyTable::GetSkillIdByKey, keytable.cpp:1466).</summary>
    public const long HeldItemAction = 0x493e2;

    /// <summary>
    /// GetSkillIdByKey @0x14142dad0 (:1452): none without a local player; a key bound to the attack (0x49401) gives
    /// <paramref name="attackSkill"/> (SkillCast.AttackKeySkill: riding, states 0x1b / 0x1c, GetNormalAttackSkillId); a key bound
    /// to 0x493e2 gives the held item's skill when <paramref name="heldItemSkill"/> has one (FUN_14165f150 and GetHeldItem;
    /// null = no held item, which falls through); else <see cref="GetKeySkillId"/>.
    /// </summary>
    public int GetSkillIdByKey(int key, bool hasPlayer, Func<int> attackSkill, Func<int?> heldItemSkill, ServerKeyTable slots,
                               Func<long, bool> dynamicActionListed = null, bool notify = true)
    {
        if (!hasPlayer) return 0;
        if (IsKeyBoundToAction(key, 0x49401)) return attackSkill();
        if (IsKeyBoundToAction(key, HeldItemAction) && heldItemSkill?.Invoke() is { } held) return held;
        return GetKeySkillId(key, slots, dynamicActionListed, notify);
    }

    /// <summary>
    /// GetQuickSlotItemUidByKey @0x14142ded0 (:1546): the item uid of the quick slot the key is bound to (FindQuickSlotIndexByKey,
    /// then the main player info's slot's item, SkillSlot::vfunc_25); 0 when the key is no quick slot key, there is no main player
    /// info (<paramref name="slotItemUid"/> null) or the slot finds no item. <paramref name="slotItemUid"/> gives the uid of the
    /// item the shown slot of an index finds (vfunc_25 by its uid, item id or skill), not the page entry's uid.
    /// </summary>
    public long GetQuickSlotItemUidByKey(int key, Func<int, long> slotItemUid)
    {
        int index = FindQuickSlotIndexByKey(key);
        if (index < 0 || slotItemUid == null) return 0;
        return slotItemUid(index);
    }

    /// <summary>
    /// GetQuickSlotItemIdByKey @0x14142dfb0 (:1562): the item id the quick slot the key is bound to holds (SkillSlot::GetItemId,
    /// its own m_nItemId), whether or not the bag still has that item; 0 when the key is no quick slot key or there is no main
    /// player info (<paramref name="slotItemId"/> null).
    /// </summary>
    public int GetQuickSlotItemIdByKey(int key, Func<int, int> slotItemId)
    {
        int index = FindQuickSlotIndexByKey(key);
        if (index < 0 || slotItemId == null) return 0;
        return slotItemId(index);
    }

    /// <summary>
    /// GetGamepadState(CGameOption)'s Use byte (gameoptiongamepad.cpp, @0x140a58500): the game pad option is on
    /// (SetGamepadEnabled). One for the game, as the client's option singleton; set once by the game, null = off. The
    /// on-screen key prompts read it through <see cref="GamepadInUse"/> and <see cref="PromptPriority"/>.
    /// </summary>
    public static Func<bool> GamepadUse;

    /// <summary><see cref="GamepadUse"/>: the key prompts name the pad's keys.</summary>
    public static bool GamepadInUse => GamepadUse?.Invoke() == true;

    /// <summary>
    /// CKeyTable::FUN_1414319f0 (@0x1414319f0, keytable.cpp:2508-2514): the binding priority a key prompt names, 2 (the pad's
    /// binding) with the game pad option on, else 0 (the main one).
    /// </summary>
    public static int PromptPriority => GamepadInUse ? 2 : 0;

    /// <summary>
    /// GetKeyTable(): the game's key table (the HUD's, with the player's bindings), for prompts made outside a dialog (the
    /// cut scene skip key, the telescope). Set by the HUD as it makes its table; null before.
    /// </summary>
    public static KeyTable Game;

    /// <summary>CKeyTable::GetActionKeyName (keytable.cpp:1395): the name (<see cref="GetKeyName"/>) of the key bound to
    /// <paramref name="action"/> at <paramref name="priority"/>; "" when none is.</summary>
    public string GetActionKeyName(long action, int priority) => GetKeyName(FindKeyByActionAndPriority(action, priority));

    /// <summary>
    /// The skip key cap of the cut scene panes (uicutscenecinematic.cpp:193, :720; uicutscenemovie.cpp:368), the telescope
    /// (interactobject.cpp:981) and the guide's sequence camera (guideaction.cpp:1167): <paramref name="keyboard"/>, or with
    /// the game pad option on the pad's cancel key, GetActionKeyName(0x49409, 2).
    /// </summary>
    public string SkipKeyCap(string keyboard) => GamepadInUse ? GetActionKeyName(CancelAction, 2) : keyboard;

    /// <summary>Feature 0xb5 (the game pad feature) for <see cref="GetKeyName"/>. Set once by the host; null = off.</summary>
    public Func<bool> PadFeature;

    /// <summary>MS2InputService::GetPadKind for <see cref="GetKeyName"/>'s icon layout. Set once by the host; null = no pad.</summary>
    public Func<int> PadKind;

    /// <summary>The player's pad prompt style (<see cref="Ms2.Formats.Options.PadPromptOptions"/>; our own option, the client has none) for
    /// <see cref="GetKeyName"/>'s icon set. Null = <see cref="Ms2.Formats.Options.PadPromptStyle.Original"/>, the client's own icons.</summary>
    public Func<Ms2.Formats.Options.PadPromptStyle> PadStyle;

    /// <summary>The make of the connected pad (<see cref="PadModels"/>), for the Auto style and the DualShock 4 Options / Share glyphs. Null = <see cref="PadModel.None"/>.</summary>
    public Func<PadModel> PadModelOf;

    Func<string, string> common;    // the common strings, loaded by the first game pad key name

    /// <summary>The key's name on a quick slot's key label: <see cref="GetKeyName"/>, short for a wheel key
    /// (<see cref="WheelKeys.SlotLabel"/>, our addition: the client has no key name past the slot label's width).</summary>
    public string GetSlotKeyLabel(int key) => WheelKeys.IsWheelKey(key) && byId.ContainsKey(key) ? WheelKeys.SlotLabel(key) : GetKeyName(key);

    /// <summary>
    /// CKeyTable::GetKeyName @0x14142d220 (keytable.cpp:1339-1369): "" for no key; the key's name while feature 0xb5 is off or
    /// for a key that is no game pad key (<see cref="IsGamepadKey"/>). A game pad key with the feature on gives the pad icon
    /// html: its name made lower case (MakeLower lowers the key's own name, so later reads of it see the lower case one too),
    /// split at "," (FUN_14025a680, empty parts skipped), the layout MS2InputService::GetPadKindName (<see cref="PadKinds.KindName"/>)
    /// and common string s_gamepad_key_icon_combine (layout, first part, layout, second part) for a combine key, else
    /// s_gamepad_key_icon (layout, name). The action tooltip hides its key box for such a name (ActionTooltip.show, "Img Src").
    /// With a <see cref="PadStyle"/> other than Original the icon is the Kenney glyph of the same button
    /// (<see cref="PadPrompts.Glyph"/>), the data icon where the Kenney set has none; the client has no such option. A combine key's Kenney
    /// glyphs are drawn smaller (<see cref="PadPrompts.FitCombo"/>) so both fit the key box.
    /// </summary>
    public string GetKeyName(int key)
    {
        const int PadStart = 0xa0, PadBack = 0xa1;
        if (!byId.TryGetValue(key, out var k)) return "";
        if (PadFeature?.Invoke() != true || !IsGamepadKey(key)) return k.Name;
        // the icon symbols are named after the English key names; the Chinese key table translates these two, and the client then asks
        // for a symbol that no movie has
        string name = k.Name = key switch { PadStart => "start", PadBack => "back", _ => (k.Name ?? "").ToLowerInvariant() };
        int padKind = PadKind?.Invoke() ?? PadKinds.None;
        var model = PadModelOf?.Invoke() ?? PadModel.None;
        var style = PadPrompts.Resolve(PadStyle?.Invoke() ?? Ms2.Formats.Options.PadPromptStyle.Original, model);
        common ??= strings?.Common() ?? (_ => null);
        string[] parts = name.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1)
        {
            var (l1, n1) = PadPrompts.Glyph(style, padKind, parts[0], model);
            var (l2, n2) = PadPrompts.Glyph(style, padKind, parts[1], model);
            string combo = Ms2.Quest.ClientFormat.Format(common("s_gamepad_key_icon_combine") ?? "", l1, n1, l2, n2);
            return style == Ms2.Formats.Options.PadPromptStyle.Original ? combo : PadPrompts.FitCombo(combo);
        }
        var (layout, icon) = PadPrompts.Glyph(style, padKind, name, model);
        return Ms2.Quest.ClientFormat.Format(common("s_gamepad_key_icon") ?? "", layout, icon);
    }

    /// <summary>The name of the exported picture <see cref="GetKeyName"/> draws for a pad button, null for a key that is none or is a combo.</summary>
    public string PadGlyph(int key)
    {
        if (!IsGamepadKey(key) || !byId.TryGetValue(key, out var k) || k.Name is not { Length: > 0 } name || name.Contains(',')) return null;
        var model = PadModelOf?.Invoke() ?? PadModel.None;
        var (layout, icon) = PadPrompts.Glyph(PadPrompts.Resolve(PadStyle?.Invoke() ?? Ms2.Formats.Options.PadPromptStyle.Original, model),
            PadKind?.Invoke() ?? PadKinds.None, name.ToLowerInvariant(), model);
        return $"export_icon_key_{layout}_{icon}";
    }

    /// <summary>CKeyTable::GetKeyDisplayName @0x14142d580 (client/ms2/keytable.cpp:1372-1391): short display label for
    /// modifier keys (LCtrl/RCtrl/LWindow/RWindow/LAlt/RAlt/LShift/RShift), falling back to <see cref="GetKeyName"/>.</summary>
    public string GetKeyDisplayName(int key) => key switch
    {
        0x1d => "LCtrl",
        0x6b => "RCtrl",
        0x82 => "LWindow",
        0x83 => "RWindow",
        0x38 => "LAlt",
        0x76 => "RAlt",
        0x2a => "LShift",
        0x36 => "RShift",
        _ => GetKeyName(key),
    };

    /// <summary>LoadKeySettingTable (:2148): table/keySetting.xml's &lt;key&gt; rows that pass IsElementAvailable and whose
    /// locale is in the list, appended to their category's list.</summary>
    void LoadKeySettingTable(PackSet packs)
    {
        const string path = "table/keysetting.xml";
        if (!packs.Exists("Xml", path)) return;
        var root = GameStrings.Parse(packs.Read("Xml", path)).Root;
        if (root?.Name != "ms2") return;
        foreach (var e in root.Elements("key"))
        {
            if (!LobbyFeatures.IsLocaleInList(packs, (string)e.Attribute("locale") ?? "") || !LobbyFeatures.IsEnabledByName(packs, (string)e.Attribute("feature")))
                continue;   // IsElementAvailable, then IsLocaleInList on the same attribute
            int category = Atoi((string)e.Attribute("category"));
            if (!settings.TryGetValue(category, out var list)) settings[category] = list = new();
            list.Add(new KeySetting(Atoi((string)e.Attribute("keyGuid")), Atoi((string)e.Attribute("type")),
                Atoi((string)e.Attribute("disableprimary")), Atoi((string)e.Attribute("disablesecondary")),
                Atoi((string)e.Attribute("disablethirdly"))));
        }
        if (!settings.TryGetValue(PhotoModeCategory, out var photoList)) settings[PhotoModeCategory] = photoList = new();
        photoList.Add(new KeySetting(PhotoModeAction, 2, 0, 0, 1));
    }

    /// <summary>GetKeyAction: the code bound to <paramref name="key"/> (0 for none or an unknown key).</summary>
    public long GetKeyAction(int key) =>
        IsPhotoModeKey(key) ? PhotoModeAction : keys.TryGetValue(key, out var k) ? k.Code : 0;

    /// <summary>FUN_141430b10 @0x141430b10 (keytable.cpp:2269-2278): the action is in m_1e0, the three actions
    /// FUN_1414307a0 (:2241-2243) lists (0xc3501..0xc3503): a pad shoulder key bound to one is not a key of its own.</summary>
    public static bool IsPrefixOnlyAction(long action) => action >= 0xc3501 && action <= 0xc3503;

    /// <summary>FUN_141430b90 @0x141430b90 (:2281-2290): <paramref name="key"/>'s action is <see cref="IsPrefixOnlyAction"/>.</summary>
    public bool IsPrefixOnlyKey(int key) => keys.TryGetValue(key, out var k) && IsPrefixOnlyAction(k.Code);

    /// <summary>FUN_141430cb0 @0x141430cb0 (:2306-2314): <paramref name="key"/> is in m_240, the combine keys (mode 0xf0) of a
    /// shoulder key (m_220: 0x96..0x99) with a d-pad or face button (m_200: 0x92..0x95, 0x9a..0x9d), FUN_1414307a0 (:2244-2264).</summary>
    public static bool IsShoulderPadCombo(int key)
    {
        if ((key >> 16) != 0xf0) return false;
        int first = ((key >> 8) & 0xff) + 0x91, second = (key & 0xff) + 0x91;
        return first >= 0x96 && first <= 0x99 && ((second >= 0x92 && second <= 0x95) || (second >= 0x9a && second <= 0x9d));
    }

    /// <summary>FindActiveComboPrefixKey(0) @0x14142e470 (:1670-1687): the first held shoulder key 0x96..0x99
    /// (IsKeyDownGated(key, 1) is the plain IsKeyDown for them), else 0.</summary>
    public static int FindActiveComboPrefixKey(Func<int, bool> isDown)
    {
        for (int key = 0x96; key <= 0x99; key++)
            if (isDown(key)) return key;
        return 0;
    }

    /// <summary>
    /// FindActiveKey(0) @0x14142e340 (:1646-1667) over the pad's keys: the key table walked from its highest id down (m_keys is
    /// ordered by key id), the first one IsKeyDownGated(key, 0) (ms2inputservice.cpp:234-257) holds down:
    /// - a combine key (mode 0xf0 / 0xf1) is down while both its keys are (IsComboKeyDown @0x140d8b600);
    /// - a pad key 0x92..0xa1 while a shoulder key is held is down only when it is the first held shoulder key, bound, and not
    ///   <see cref="IsPrefixOnlyAction"/>; else a pad key is down as it is.
    /// Keyboard keys are left out (the keyboard's come as key events). No allocation.
    /// </summary>
    public int FindActivePadKey(Func<int, bool> isDown)
    {
        for (int mode = 0xf1; mode >= 0xf0; mode--)
            for (int first = 0x99; first >= 0x96; first--)
            {
                if (!isDown(first)) continue;
                int lo = mode == 0xf1 ? 0xa3 : 0x92, hi = mode == 0xf1 ? 0xb2 : 0xa1;
                for (int second = hi; second >= lo; second--)
                {
                    int combo = MakeCombineKey(first, second, mode);
                    if (keys.ContainsKey(combo) && isDown(second)) return combo;
                }
            }
        int shoulder = FindActiveComboPrefixKey(isDown);
        for (int key = 0xa1; key >= 0x92; key--)
        {
            if (!keys.TryGetValue(key, out var k)) continue;
            if (shoulder != 0)
            {
                if (key == shoulder && k.Code != 0 && !IsPrefixOnlyAction(k.Code)) return key;
                continue;
            }
            if (isDown(key)) return key;
        }
        return 0;
    }

    /// <summary>IsKeyRebindable @0x14142cc40 (keytable.cpp:1227): every key but 1, 0x1c, 0x82, 0x83 and 0xa3..0xa6.</summary>
    public static bool IsKeyRebindable(int key) => key != 1 && key != 0x83 && key != 0x82 && key != 0x1c && !(key >= 0xa3 && key <= 0xa6);

    /// <summary>@0x141430470 (keytable.cpp:2191): <paramref name="action"/> has a row in key setting category 12.</summary>
    public bool IsListedInCategory12(long action) =>
        settings.TryGetValue(12, out var l) && l.Any(s => s.Action == action);

    /// <summary>FindSettingParam (@0x141430590, keytable.cpp:2209-2223): the first setting row of any category with the action; null
    /// for none.</summary>
    public KeySetting FindSettingParam(long action)
    {
        foreach (var list in settings.Values)
            foreach (var s in list)
                if (s.Action == action) return s;
        return null;
    }

    /// <summary>IsGamepadShoulderKey (@0x141430c30, keytable.cpp:2294-2303): 0x96..0x99 (m_220).</summary>
    public static bool IsShoulderKey(int key) => key >= 0x96 && key <= 0x99;

    // The interface's views of the static helpers.
    bool IKeyTable.IsKeyRebindable(int key) => IsKeyRebindable(key);
    bool IKeyTable.IsQuickSlotAction(long action) => IsQuickSlotAction(action);
    bool IKeyTable.IsPrefixOnlyAction(long action) => IsPrefixOnlyAction(action);
    bool IKeyTable.IsShoulderKey(int key) => IsShoulderKey(key);
    bool IKeyTable.IsGamepadKey(long key) => IsGamepadKey(key);
    bool IKeyTable.IsShoulderPadCombo(int key) => IsShoulderPadCombo(key);

    /// <summary>FUN_14142b1c0 (@0x14142b1c0, keytable.cpp:690-700), the bind of a key edit: the shoulder move of a pad shoulder key
    /// (<see cref="MoveShoulderCombos"/>), then the binding (slot 0), and the table is dirty (sent on save). Client-only actions
    /// (<see cref="PhotoModeAction"/>) stay out of <see cref="keys"/> and mark <see cref="localDirty"/> instead so the server
    /// never sees them.</summary>
    public bool BindEdited(int key, int type, long action, int priority, int oldKey)
    {
        if (action == PhotoModeAction)
        {
            if (priority is not (0 or 1) || !byId.ContainsKey(key)) return false;
            ClearPhotoModeKey(key);
            if (byId[key].Code != 0 && SetBinding(key, 0, 0, 0, 0)) IsDirty = true;
            if (priority == 0) photoModePrimary = key;
            else photoModeSecondary = key;
            photoModeCustom = true;
            localDirty = true;
            return true;
        }
        if (action == 0 && IsPhotoModeKey(key))
        {
            ClearPhotoModeKey(key);
            photoModeCustom = true;
            localDirty = true;
            return true;
        }
        if (IsPhotoModeKey(key))
        {
            ClearPhotoModeKey(key);
            photoModeCustom = true;
            localDirty = true;
        }
        MoveShoulderCombos(action, key, priority, oldKey);
        if (!SetBinding(key, type, action, 0, priority)) return false;
        IsDirty = true;
        return true;
    }

    void ClearPhotoModeKey(int key)
    {
        if (key == 0) return;
        int pair = PairKeys.TryGetValue(key, out var p) ? p : 0;
        if (photoModePrimary == key || (pair != 0 && photoModePrimary == pair)) photoModePrimary = 0;
        if (photoModeSecondary == key || (pair != 0 && photoModeSecondary == pair)) photoModeSecondary = 0;
    }

    /// <summary>The first quick slot action a prefix-only action (0xc3501..0xc3503) stands for (FUN_1414317b0 @0x1414317b0); 0 for
    /// any other.</summary>
    static long ShoulderActionBase(long action) => action switch { 0xc3501 => 0x7a121, 0xc3502 => 0x7a129, 0xc3503 => 0x7a131, _ => 0 };

    /// <summary>FUN_141430d30 (@0x141430d30, keytable.cpp:2318-2336): a pad shoulder key (priority 2) bound to a prefix-only action
    /// from another key takes the action's combo keys along (<see cref="SwapShoulderCombos"/>); a shoulder key that held another
    /// prefix-only action hands it to the key it leaves.</summary>
    void MoveShoulderCombos(long action, int key, int priority, int oldKey)
    {
        if (priority != 2 || !IsPrefixOnlyAction(action) || !IsShoulderKey(key) || key == oldKey) return;
        if (!byId.TryGetValue(key, out var held)) return;
        long heldAction = held.Code;
        SwapShoulderCombos(oldKey, key, heldAction, action);
        if (IsPrefixOnlyKey(key)) SetBinding(oldKey, 2, heldAction, 0, 2);
    }

    /// <summary>FUN_1414310f0 (@0x1414310f0, keytable.cpp:2381-2448): the combo keys (shoulder + d-pad or face button, priority 2) of
    /// <paramref name="otherAction"/> (the action being bound to <paramref name="otherKey"/>) are collected, and those of
    /// <paramref name="action"/> (the prefix action <paramref name="otherKey"/> held) when it held one; the combos of both shoulder
    /// keys are cleared (FUN_1414316e0); then the first set rebinds under <paramref name="otherKey"/> and the second under
    /// <paramref name="key"/>. The slot of a quick slot binding is 0 (SetBinding), so the client's GetSkillIdByKey read is not needed.</summary>
    void SwapShoulderCombos(int key, int otherKey, long action, long otherAction)
    {
        bool otherHeld = IsPrefixOnlyKey(otherKey);
        var moved = CollectShoulderCombos(otherAction, otherKey);
        List<(int Combo, long Action)> back = null;
        if (otherHeld)
        {
            back = CollectShoulderCombos(action, key);
            ClearShoulderCombos(otherKey);
        }
        ClearShoulderCombos(key);
        foreach (var (combo, comboAction) in moved) SetBinding(combo, 2, comboAction, 0, 2);
        if (back != null) foreach (var (combo, comboAction) in back) SetBinding(combo, 2, comboAction, 0, 2);
    }

    /// <summary>The loop of FUN_1414310f0: each quick slot action of the prefix action's block (8, or 6 for 0x7a131) with a priority 2
    /// key gives (that key's second key under <paramref name="newPrefix"/>, the action).</summary>
    List<(int Combo, long Action)> CollectShoulderCombos(long prefixAction, int newPrefix)
    {
        var list = new List<(int, long)>();
        long start = ShoulderActionBase(prefixAction);
        int count = start == 0x7a131 ? 6 : 8;
        for (long a = start; a < start + count && start != 0; a++)
        {
            int combo = FindKeyByActionAndPriority(a, 2);
            if (combo == 0) continue;
            list.Add((MakeCombineKey(newPrefix, (combo & 0xff) + 0x91, 0xf0), a));
        }
        return list;
    }

    static readonly int[] ShoulderSecondKeys = { 0x94, 0x92, 0x95, 0x93, 0x9c, 0x9a, 0x9d, 0x9b };

    /// <summary>FUN_1414316e0 (@0x1414316e0, keytable.cpp:2451-2461): the combos of <paramref name="prefix"/> with each of m_200 get no
    /// action (type 2, priority 2).</summary>
    void ClearShoulderCombos(int prefix)
    {
        foreach (int second in ShoulderSecondKeys) SetBinding(MakeCombineKey(prefix, second, 0xf0), 2, 0, 0, 2);
    }

    /// <summary>GetSettingList (:2226): the category's rows; null for none.</summary>
    public IReadOnlyList<KeySetting> GetSettingList(int category) => settings.TryGetValue(category, out var l) ? l : null;

    /// <summary>Optional lookup for closet tab names (0xdbba1..0xdbbaa, stringtable.cpp:816-824).</summary>
    public Func<long, string> ClosetTabName;

    /// <summary>CGameOptionInputDefault::IsKeyUnassigned (uiclosetdialog.cpp:549): true when no action is bound to key.</summary>
    public bool IsKeyUnassigned(int key) => GetKeyAction(key) == 0;

    /// <summary>CKeyTable::GetKeyActionLabel (@0x14142d7e0, keytable.cpp:1404-1414): display label of the action bound
    /// to <paramref name="key"/> (for quick slot keys, "{action}[{keyName}]").</summary>
    public string GetKeyActionLabel(int key)
    {
        long action = GetKeyAction(key);
        if (action == 0) return "";
        string label = ActionName(action);
        if (action >= FirstQuickSlotAction && action < FirstQuickSlotAction + QuickSlotActionCount)
            return Ms2.Quest.ClientFormat.Format("{0}[{1}]", label, GetKeyName(key) ?? "");
        return label;
    }

    /// <summary>CStringTable::FUN_1418125b0 (stringtable.cpp:799-825) for an action id: ids 0x56057c1..90299999 from table 4
    /// (skillName), closet ids 0xdbba1..0xdbbaa formatted with <see cref="ClosetTabName"/>, the rest from table 5 (keyName).</summary>
    public string ActionName(long id)
    {
        if (id == PhotoModeAction) return PhotoModeActionLabel;
        var key = id.ToString(CultureInfo.InvariantCulture);
        if (id >= 0x56057c1 && id < 90300000)
        {
            skillNames ??= strings?.Table("skillname", "name") ?? new();
            return skillNames.TryGetValue(key, out var s) ? s : "";
        }
        if (id >= 0xdbba1 && id <= 0xdbbaa)
        {
            string extra = ClosetTabName?.Invoke(id) ?? "";
            if (names.TryGetValue(key, out var fmt) && !string.IsNullOrEmpty(fmt))
                return Ms2.Quest.ClientFormat.Format(fmt, extra);
            return extra.Length > 0 ? extra : key;
        }
        return names.TryGetValue(key, out var n) ? n : "";
    }
}
