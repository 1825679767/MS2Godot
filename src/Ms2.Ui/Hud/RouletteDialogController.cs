using Ms2.Avm2;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// The roulette dialog, UIRouletteDialog (client/ms2/uirewardnotify.cpp:857-1112, 0x141ac4920-0x141ac6ad0; UI id 0x4e6d, type name "RouletteDialog", movie
/// uiroulettedialog) over <see cref="RouletteBoard"/>. An npc talk's RouletteDialog action sends BonusGame 0 and the server's mode 1 lists the twelve
/// slots and opens the dialog (queued behind the talk window); each slot is bound to the movie with its icon and amount (FUN_141ac5a30, "bind" and
/// selectedIndex 1). The server's mode 2 lists the spins: the movie is told the first one's slot ("spin", slot + 1) and answers "onSpinResult" (the
/// select sound) and "onSpinComplete" (the reward is announced, the next spin started or, after the last, BonusGame 3 sent and the dialog hidden);
/// "onHideComplete" closes the dialog and ends the talk (SendNpcTalkMode0). The movie's tooltips "resultItem" (a slot of the result) and "slot_N"
/// are the item tooltips of the slots (vfunc_49 @0x141ac5540).
/// vfunc_43 (@0x141ac4d70) puts the dialog under the talk window's lower cut: <see cref="Layout"/>.
/// </summary>
public sealed class RouletteDialogController : UiController
{
    public const int UiId = 0x4e6d;
    public const string Name = "RouletteDialog";
    public const string StartSound = "spin_Start", MultiStartSound = "spin_MultiStart", SelectSound = "spin_Select", MultiSelectSound = "spin_MultiSelect";
    /// <summary>CreateItemInfoSlot(strBind, item, i, 0x415, 0).</summary>
    public const int IconType = 0x415;

    public override string Movie => "uiroulettedialog";
    protected override string EntityMethod => "alignment";
    /// <summary>GetTypeName (@0x141ac4bd0).</summary>
    public override string TypeName => Name;
    /// <summary>The ctor's m_2c = 0xc: the Scene layer.</summary>
    public override int LoadLayer => CommonDepth.Scene;
    /// <summary>vfunc_13 returns 0: Esc passes the dialog.</summary>
    public override bool EscapeKey() => false;

    readonly RouletteBoard board;
    readonly List<string> binds = new();                // m_binds

    /// <summary>PlaySystemSound (the select sounds, no handle kept).</summary>
    public Action<string> PlaySound = _ => { };
    /// <summary>PlaySystemSound with its handle kept in m_hSound (the start sounds), and the stop by handle (CEffectService::FUN_1411a6060)
    /// vfunc_67 calls on close.</summary>
    public Func<string, long> PlayHandleSound = _ => 0;
    public Action<long> StopSound = _ => { };
    long sound;                                         // m_hSound
    /// <summary>UIRewardNotify::FUN_141abf6e0(item id, rarity) (the single spin's reward announcement).</summary>
    public Action<int, int> RewardNotice = (_, _) => { };
    /// <summary>SendNpcTalkMode0: the talk ends (the talk's NpcTalk 0).</summary>
    public Action SendTalkEnd = () => { };
    /// <summary>The talk window's page after a further spin: UITalkCinematic::ShowRewardPage(item, title) and ModifyScript(page name) (uirewardnotify.cpp:966-971).</summary>
    public Action<Item, string, string> ShowSpinPage = (_, _, _) => { };
    /// <summary>FindTalkCinematic(0x4e40)->GetLowerCutGlobalY (uitalkcinematic.cpp:731): -1 without the talk window or its entity.</summary>
    public Func<int> LowerCutGlobalY = () => -1;
    /// <summary>The height of the stage that line is on, the talk window's; 0 without the window.</summary>
    public Func<double> TalkStageH = () => 0;

    /// <summary>
    /// The dialog hangs from the talk window's cut line, 801 units up; on the client's smallest stage at the full UI option
    /// (1280 x 720 at GetMovieScale 1.43, 1032 high) the title is just inside. On the smaller stages of a UI scale above 100 % the
    /// title and the top of the wheel are off the window, so the dialog is drawn smaller there (deviation, see
    /// <see cref="UiController.StageScale"/>); its curtains are cut at the sides, as in the client.
    /// </summary>
    public override (float W, float H) MinStage => (700f, 1030f);
    /// <summary>UITalkManager::GetCurrentPageName.</summary>
    public Func<string> CurrentPageName = () => "";
    /// <summary>ReplaceObjectAndValueWords (the reserved words of a page text and a title).</summary>
    public Func<string, string> ReplaceWords = s => s;

    /// <summary>The sounds played since the dialog was made (tests).</summary>
    public List<string> Played { get; } = new();
    /// <summary>The names the slots were bound under ("RouletteDialog_1" ...).</summary>
    public IReadOnlyList<string> Binds => binds;
    /// <summary>The "spin" calls sent to the movie: the 1-based slots.</summary>
    public List<int> SpinCalls { get; } = new();
    public int Hidden { get; private set; }
    bool hidden;

    public RouletteDialogController(RouletteBoard board) { this.board = board; }
    public RouletteBoard Board => board;

    bool Loaded => !IsClosed && Host?.Entity != null;

    void Play(string name) { Played.Add(name); PlaySound(name); }
    void PlayStart(string name) { Played.Add(name); sound = PlayHandleSound(name); }

    /// <summary>
    /// vfunc_43 (@0x141ac4d70, uirewardnotify.cpp:905-921): with the talk window's lower cut line (not -1) the entity is aligned
    /// (vfunc_2(1, 0, y)) with y = line - GetHeightCeil - 2, so the wheel sits right under the talk window's picture; without
    /// the window it is aligned at (1, 0, 0). The line is on the talk window's stage: where this dialog is drawn at another scale
    /// (<see cref="MinStage"/>) it is taken to this one's.
    /// </summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity == null) return;
        int line = LowerCutGlobalY();
        int y = 0;
        double talkH = TalkStageH();
        if (line != -1 && talkH > 0 && talkH != stageH) line = (int)(line * stageH / talkH);
        if (line != -1) y = line - (int)Math.Ceiling(Rt.ToNumber(Host.Get(Host.Entity, "height"))) - 2;
        Host.Align(Host.Entity, 1, 0, y);
    }

    /// <summary>OnLoadInit (@0x141ac4d40): UIObject's, then the slots are bound.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        BindSlots();
    }

    /// <summary>FUN_141ac5a30: with twelve slots, each item the data knows is bound (name, 1-based index, icon, amount); selectedIndex 1.</summary>
    void BindSlots()
    {
        if (Host?.Entity == null || board.Items.Count != RouletteBoard.SlotCount) return;
        for (int i = 0; i < RouletteBoard.SlotCount; i++)
        {
            var item = MakeItem(board.Items[i], Item.CreatePlain);
            if (item == null) continue;
            string bind = $"{TypeName}_{i + 1}";
            Model.ItemSlots[bind] = new ItemInfoSlot(bind, item, i, IconType, 0);   // CreateItemInfoSlot
            Host.Invoke(Host.Entity, "bind", bind, (uint)(i + 1), item.GetIconPath(Model.Tables) ?? "", (int)item.Count);
            binds.Add(bind);
        }
        Host.Set(Host.Entity, "selectedIndex", 1);
    }

    /// <summary>An item of the board, as the slots bind it (<see cref="Item.CreatePlain(ItemDataTable, int, int)"/>) or as its tooltip
    /// makes it (<see cref="Item.Create(ItemDataTable, int, int)"/>).</summary>
    Item MakeItem(RouletteItem r, Func<ItemDataTable, int, int, Item> make)
    {
        var item = make(Model.Tables.Items, r.ItemId, r.Rarity);
        if (item != null) item.Count = (uint)Math.Max(r.Count, 1);
        return item;
    }

    /// <summary>vfunc_67 (@0x141ac4c50): the slots destroyed; the movie asked to hide when it is loaded (its onHideComplete closes), else UIDialog's close.</summary>
    public override void Close()
    {
        foreach (var b in binds) Model?.UnregisterItemSlot(b);   // DestroyItemInfoSlot
        binds.Clear();
        if (Host?.Entity != null && !IsClosed) { Host.Invoke(Host.Entity, "hide"); Hidden++; }
        else base.Close();
        StopSound(sound);                               // FUN_1411a6060(m_hSound)
        sound = 0;
    }

    /// <summary>OnRoulettePacket mode 2 after <see cref="RouletteBoard.Apply"/>: the first spin is started and its start sound played.</summary>
    public void StartSpins()
    {
        if (board.Spins.Count == 0) return;
        board.SpinIndex = 0;
        Spin(board.Spins[0]);
        PlayStart(board.Spins.Count == 1 ? StartSound : MultiStartSound);
    }

    void Spin(RouletteSpin s)
    {
        SpinCalls.Add(s.Slot + 1);
        if (Host?.Entity != null) Host.Invoke(Host.Entity, "spin", (uint)(s.Slot + 1), false);   // the second argument is the debug mode of the input handler
    }

    /// <summary>vfunc_28 (@0x141ac4ec0).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onspinresult":
                Play(board.Spins.Count == 1 ? SelectSound : MultiSelectSound);
                return false;
            case "onspincomplete":
                SpinComplete();
                return false;
            case "onhidecomplete":
                if (hidden) return false;
                hidden = true;
                base.Close();
                SendTalkEnd();
                return false;
        }
        return false;
    }

    void SpinComplete()
    {
        int index = board.SpinIndex;
        if (index >= board.Spins.Count) return;
        var spin = board.Spins[index];
        if (board.Spins.Count == 1) RewardNotice(spin.ItemId, spin.Rarity);
        else PlayStart(MultiStartSound);
        var item = Item.CreatePlain(Model.Tables.Items, spin.ItemId, spin.Rarity);
        if (item != null) item.Count = (uint)Math.Max(spin.Count, 1);
        board.SpinIndex = ++index;
        if (index < board.Spins.Count)
        {
            Spin(board.Spins[index]);
            string page = ReplaceWords(CurrentPageName());
            string title = ReplaceWords(Model.Tables.Common("s_roulette_reward") ?? "");
            ShowSpinPage(item, title, page);
        }
        else
        {
            board.SendEnd();
            Close();
        }
    }

    /// <summary>vfunc_49 (@0x141ac5540): "resultItem" with a 1-based slot and "slot_N" give the item tooltip of that slot (ASTooltip(player, 0x800, 2)).</summary>
    public override IDictionary<string, object> GetTooltip(object[] args)
    {
        if (!Model.HasLocalPlayer || args is not { Length: > 0 }) return null;
        string name = Convert.ToString(args[0]) ?? "";
        int slot;
        if (name == "resultItem") slot = args.Length > 1 ? (int)Rt.ToUint32(args[1]) : 0;
        else if (name.Contains("slot_", StringComparison.Ordinal)) slot = Ms2.Formats.World.ReservedWords.Atoi(name.Length > 5 ? name.Substring(5) : "");   // Mid(5) whatever the Find position
        else return null;
        int index = slot - 1;
        if ((uint)index >= (uint)board.Items.Count) return null;
        var item = MakeItem(board.Items[index], Item.Create);
        if (item == null) return null;
        var book = new ItemTooltip(Model, 0x80) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        if (book.FillSkillBook(item)) return book.Data;    // GMS2: a skill book beside the skill it teaches (uirewardnotify.cpp:1058, :1079)
        var tip = new ItemTooltip(Model, 0x800) { Localize = k => Host.Player.Translate?.Invoke(k) ?? k };
        return tip.Fill(item) ? tip.Data : null;
    }
}
