namespace Ms2.Ui;

/// <summary>
/// UICommon::CMyPCKeyInputController (uicommon.cpp:1540-1682), the client's one s_keyInput: three input channels the
/// dialogs hold while they are up, each a set of layers (a dialog's type id) and a count. The first layer holds the channel,
/// the last release gives it back; a layer holds it once however often it asks (FUN_141901170).
/// <list type="bullet">
/// <item>move (FUN_141901070): state flag 0x20 on the local pc (PCBase::AddStateFlags / RemoveStateFlags), so
/// PCBase::vfunc_63 is 0 and Unk_PCMove::FUN_141683ef0 (@0x141683ef0) reads no move, jump, cast or pickup key
/// (<see cref="InputBlock.OwnKeysBlocked"/>), and the move gate is shut (<see cref="MoveGate"/>);</item>
/// <item>attack (FUN_141900ff0): CKeyTable::SetMode(0) (@0x14142bad0), the action keys (dialog toggles, quick slot items) are
/// off while the mode is 0 (<see cref="InputBlock.ActionKeys"/>);</item>
/// <item>skill (FUN_141900f70): CUIService::FUN_141adbdc0 (@0x141adbdc0, uiservice.cpp:1184), the UI service holds the
/// mouse wheel: MS2InputService::GetMouseDelta (@0x140d8b130, ms2inputservice.cpp:372-386) then reads it as 0, so the field
/// does not zoom (<see cref="WheelHeld"/>), and the camera edit window starts no turn (uicameraeditdialog.cpp:436,
/// <see cref="InputBlock.MouseHeld"/>). The flag's last two readers (customize.cpp:327, itemcustomizecontroller_1b.cpp:195)
/// gate the dragging of an item's 3D handles, which this client does not have.</item>
/// </list>
/// The callers: UIModalDialog::vfunc_47 (@0x141a556d0, uimodaldialog.cpp:84) is FUN_141901470 (move and attack), UIObject
/// vfunc_47 (@0x14131edb0) FUN_141901420 (move and skill), UIMessageBox::vfunc_47 (@0x1419f7f00) the move and the attack
/// channel each on its own gate, and the FUN_141901310 (channels 1 move, 2 skill, 4 attack) callers.
/// STILL-OPEN: the lift mount (HasLift: the pc's construction guide gets the same flag) is not ported.
/// </summary>
public sealed class KeyInputLayers
{
    /// <summary>The state flag the move channel holds on the local pc.</summary>
    public const uint MoveStateFlag = 0x20;

    readonly HashSet<int> move = new(), skill = new(), attack = new();
    int nMove, nSkill, nAttack;
    // The game changes the layers on its main thread only (a dialog's show or hide); the lock is uncontended there. Tests
    // that run side by side can show dialogs at once outside a test's own layers (a fixture's one-time setup).
    readonly object gate = new();
    /// <summary>The window that holds each layer, with its channels. The client has one dialog object per type id; ours can be two for a
    /// while (one closing or replaced, one just opened), which share the id: the one that took the layer last is that dialog.</summary>
    readonly Dictionary<int, (object Owner, uint Channels)> owners = new();

    /// <summary>m_nMode of the CKeyTable (SetMode, @0x14142bad0; 1 by default).</summary>
    public int ActionKeyMode { get; private set; } = 1;

    /// <summary>A layer holds the move channel (the local pc has state flag 0x20).</summary>
    public bool MoveHeld => nMove > 0;

    /// <summary>A layer holds the skill channel.</summary>
    public bool SkillBlocked => nSkill > 0;

    /// <summary>A layer other than the observe window's holds the skill channel: the mouse wheel does not zoom the field.
    /// Unlike the client, whose observe window (uiobservedialog.cpp:62) holds the wheel as every other, the one who watches
    /// another player can still zoom, on purpose.</summary>
    public bool WheelHeld { get; private set; }

    /// <summary>A layer holds the attack channel (the action keys' mode is 0).</summary>
    public bool AttackHeld => nAttack > 0;

    /// <summary>The local pc's state flags change: <c>true</c> adds <see cref="MoveStateFlag"/>, <c>false</c> removes it. The
    /// game sets it to its own pc's AddStateFlags / RemoveStateFlags; none without one (the client's pPC null).</summary>
    public Action<bool> LocalPcFlag = _ => { };

    /// <summary>The type id of the modal dialog shown, 0 for none (<see cref="ModalDialogController.ModalDialogId"/>). It lives with the layers so a scoped set of layers starts with none.</summary>
    public int ModalDialogId;

    /// <summary>FUN_141900ed0 (@0x141900ed0): the count up or down (not below 0); 0 while it holds, nDefault (1) once free.</summary>
    static int Count(bool release, ref int count, int nDefault)
    {
        count = release ? Math.Max(count - 1, 0) : count + 1;
        return count > 0 ? 0 : nDefault;
    }

    /// <summary>FUN_141901170 (@0x141901170): a release erases the layer, a block inserts it; true when the set changed.</summary>
    static bool Layer(bool release, int layer, HashSet<int> set) => release ? set.Remove(layer) : set.Add(layer);

    /// <summary>FUN_141901070 (@0x141901070): the move channel.</summary>
    public void Move(bool release, int layer)
    {
        int nBlock;
        lock (gate)
        {
            if (!Layer(release, layer, move)) return;
            nBlock = Count(release, ref nMove, 1);
        }
        LocalPcFlag(nBlock == 0);
    }

    /// <summary>FUN_141900f70 (@0x141900f70): the skill channel, CUIService::FUN_141adbdc0(nBlock).</summary>
    public void Skill(bool release, int layer)
    {
        lock (gate)
        {
            if (!Layer(release, layer, skill)) return;
            Count(release, ref nSkill, 1);
            WheelHeld = nSkill > (skill.Contains(Hud.ObserveDialogController.UiId) ? 1 : 0);
        }
    }

    /// <summary>FUN_141900ff0 (@0x141900ff0): the attack channel, CKeyTable::SetMode(nBlock).</summary>
    public void Attack(bool release, int layer)
    {
        lock (gate)
        {
            if (!Layer(release, layer, attack)) return;
            ActionKeyMode = Count(release, ref nAttack, 1);
        }
    }

    /// <summary>FUN_141901310 (@0x141901310): the channels of a mask, 1 move, 2 skill, 4 attack.</summary>
    public void Channels(bool release, uint channels, int layer)
    {
        if ((channels & 1) != 0) Move(release, layer);
        if ((channels & 2) != 0) Skill(release, layer);
        if ((channels & 4) != 0) Attack(release, layer);
    }

    /// <summary>FUN_141901420 (@0x141901420): move and skill (UIObject::vfunc_47).</summary>
    public void MoveAndSkill(bool release, int layer) { Move(release, layer); Skill(release, layer); }

    /// <summary>FUN_141901470 (@0x141901470): move and attack (UIModalDialog::vfunc_47).</summary>
    public void MoveAndAttack(bool release, int layer) { Move(release, layer); Attack(release, layer); }

    /// <summary>A window takes <paramref name="channels"/> (a mask) under <paramref name="layer"/>. A window that held the layer before is
    /// replaced: what it took is this one's to give back.</summary>
    public void Take(object owner, uint channels, int layer)
    {
        lock (gate) owners[layer] = (owner, channels | (owners.TryGetValue(layer, out var old) ? old.Channels : 0));
        Channels(false, channels, layer);
    }

    /// <summary>A window gives back the layer it took last (<see cref="Take"/>). Nothing for a window that holds none or was replaced by
    /// a newer one. True when no window is left on the layer.</summary>
    public bool Give(object owner, int layer)
    {
        uint free;
        lock (gate)
        {
            if (!owners.TryGetValue(layer, out var held)) return true;
            if (!ReferenceEquals(held.Owner, owner)) return false;
            free = held.Channels;
            owners.Remove(layer);
        }
        Channels(true, free, layer);
        return true;
    }

    /// <summary><paramref name="owner"/> holds <paramref name="layer"/> (<see cref="Take"/>); false after <see cref="ReleaseAll"/> or
    /// <see cref="Clear"/>, and once another window took it.</summary>
    public bool Holds(object owner, int layer)
    {
        lock (gate) return owners.TryGetValue(layer, out var held) && ReferenceEquals(held.Owner, owner);
    }

    /// <summary>The held layers by their dialog ids, for a log line: "move 0x4e48, attack 0x4e48".</summary>
    public string Describe()
    {
        lock (gate)
            return string.Join(", ", move.Select(l => $"move 0x{l:x}").Concat(skill.Select(l => $"skill 0x{l:x}")).Concat(attack.Select(l => $"attack 0x{l:x}")));
    }

    /// <summary>FUN_1419012a0 (@0x1419012a0): every set and count cleared. The mode and the pc's flag are left as they are,
    /// as the client's does.</summary>
    public void Clear()
    {
        lock (gate)
        {
            move.Clear(); skill.Clear(); attack.Clear(); owners.Clear();
            nAttack = 0; nMove = 0; nSkill = 0;
            WheelHeld = false;
        }
    }

    /// <summary>The HUD leaves the tree (a logout or the way back to the lobby): every layer still held is given back through
    /// its channel, as the shown dialog's hide (UIModalDialog vfunc_8(0), uimodaldialog.cpp:32) would have. Unlike
    /// <see cref="Clear"/> the action keys' mode goes back to 1 and the pc's flag comes off, so no layer outlives the scene
    /// that took it.</summary>
    public void ReleaseAll()
    {
        int[] m, s, a;
        lock (gate) { m = move.ToArray(); s = skill.ToArray(); a = attack.ToArray(); owners.Clear(); }
        foreach (var l in m) Move(true, l);
        foreach (var l in s) Skill(true, l);
        foreach (var l in a) Attack(true, l);
    }
}

/// <summary>The client's one s_keyInput (<see cref="KeyInputLayers"/>) and its free functions (FUN_141901310 ... FUN_141901470).</summary>
public static class KeyInput
{
    static KeyInputLayers shared = new();
    static readonly AsyncLocal<KeyInputLayers> scoped = new();

    /// <summary>The layers the free functions use: the process-wide one, or the one of the current test scope
    /// (<see cref="BeginScope"/>). The game never opens a scope (it reads and writes the layers on its main thread only), so it
    /// always gets the process-wide one; setting it while a scope is open replaces the scope's.</summary>
    public static KeyInputLayers Shared
    {
        get => scoped.Value ?? shared;
        set { if (scoped.Value != null) scoped.Value = value; else shared = value; }
    }

    /// <summary>Gives the current execution flow (and what it starts) its own fresh layers until <see cref="EndScope"/>. For
    /// tests that run side by side: each sees only the layers its own dialogs hold, and no two threads touch one set.</summary>
    public static KeyInputLayers BeginScope() => scoped.Value = new KeyInputLayers();

    /// <summary>Back to the process-wide layers.</summary>
    public static void EndScope() => scoped.Value = null;

    /// <summary>True while a scope is open (<see cref="BeginScope"/>).</summary>
    public static bool InScope => scoped.Value != null;

    /// <summary>CKeyTable m_nMode: 1 the action keys read, 0 a layer holds them.</summary>
    public static int ActionKeyMode => Shared.ActionKeyMode;

    /// <summary>A window holds the mouse wheel from the field (<see cref="KeyInputLayers.WheelHeld"/>).</summary>
    public static bool WheelHeld => Shared.WheelHeld;

    /// <summary>FUN_141901390 (@0x141901390).</summary>
    public static void Move(bool release, int layer) => Shared.Move(release, layer);

    /// <summary>FUN_1419013c0 (@0x1419013c0).</summary>
    public static void Attack(bool release, int layer) => Shared.Attack(release, layer);

    /// <summary>FUN_1419013f0 (@0x1419013f0).</summary>
    public static void Skill(bool release, int layer) => Shared.Skill(release, layer);

    /// <summary>FUN_141901420 (@0x141901420).</summary>
    public static void MoveAndSkill(bool release, int layer) => Shared.MoveAndSkill(release, layer);

    /// <summary>FUN_141901470 (@0x141901470).</summary>
    public static void MoveAndAttack(bool release, int layer) => Shared.MoveAndAttack(release, layer);

    /// <summary>FUN_141901310 (@0x141901310).</summary>
    public static void Channels(bool release, uint channels, int layer) => Shared.Channels(release, channels, layer);

    /// <summary><see cref="KeyInputLayers.Take"/>.</summary>
    public static void Take(object owner, uint channels, int layer) => Shared.Take(owner, channels, layer);

    /// <summary><see cref="KeyInputLayers.Give"/>.</summary>
    public static bool Give(object owner, int layer) => Shared.Give(owner, layer);

    /// <summary>Every held layer given back (<see cref="KeyInputLayers.ReleaseAll"/>), at the HUD's teardown.</summary>
    public static void ReleaseAll() => Shared.ReleaseAll();
}
