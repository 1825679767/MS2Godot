using Ms2.Avm2;
using Ms2.Quest;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIManufactureStatus (ms2/client/ms2/uimaidrecipelistdialog.cpp:420-700; UI id 0x4ec9, GetTypeName "ManufactureStatus"):
/// the key row 400019 window listing the player's maids (CUserMaidManager in key order, those with m_n4c above 0) with what
/// each crafts and how far it is. A panel's recipe button opens UIMaidRecipeListDialog for the maid id at the button.
/// The user maid modes 1-3 and the manufacture modes 1-3 refill it (FUN_1412dc3c0).
/// The movie's OnItemGet (ManufactureStatusPanel.onItemGet) is not taken by vfunc_28 (@0x1412dc170).
/// </summary>
public sealed class ManufactureStatusController : UiController, IMessageBoxListener
{
    public const int UiId = 0x4ec9;

    public override string Movie => "uimanufacturestatus";
    protected override bool TweenEnabled => true;   // UIManufactureStatus ctor: SetTweenEnabled(1) (uimaidrecipelistdialog.cpp:429)
    protected override string EntityMethod => "destoryAll";
    public override string TypeName => "ManufactureStatus";

    readonly List<string> slotKeys = new();
    long lastTick;
    /// <summary>m_19c: a listed craft is still running, so the tick refreshes the gauges.</summary>
    public bool Working { get; private set; }

    public Func<MaidBook> Book = () => null;
    public Func<long> ServerTime = () => 0;
    public Func<long> TickMs = () => Environment.TickCount64;
    public Func<int, string> Common = MessageBoxData.Common;
    public Action NextBox = MessageBoxQueue.Next;
    /// <summary>The npc's portrait path (CNpcData::m_strPortrait) and name (FUN_1401aa6a0) of an npc id.</summary>
    public Func<int, string> NpcPortrait = _ => "";
    public Func<int, string> NpcName = _ => "";
    /// <summary>OnRecipe: UIMaidRecipeListDialog's FUN_1412db660 (maid id, x, y), then its refresh when open, else its open.</summary>
    public Action<int, double, double> OpenRecipeBook = (_, _, _) => { };

    string F(int id, params object[] args) => ClientFormat.Format(Common(id) ?? "", args);

    /// <summary>OnLoadComplete (@0x1412dbc70): UIDialog's, then the fill.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Fill();
    }

    /// <summary>FUN_1412dc3c0: the slots destroyed, "destoryAll", the fill again.</summary>
    public void Refresh()
    {
        if (IsClosed || Host?.Entity is not { } e) return;
        DestroySlots();
        Host.Invoke(e, "destoryAll");
        Fill();
    }

    void DestroySlots()
    {
        if (Model != null) foreach (var k in slotKeys) Model.UnregisterItemSlot(k);
        slotKeys.Clear();
    }

    /// <summary>
    /// FUN_1412dc480 (@0x1412dc480): "setData" with count and the arrays maidID, maidName, state, portrait, bindID, itemName,
    /// percent and remain, one entry per user maid with m_n4c above 0. A maid with a manufacture record is state 2 (else 0);
    /// with its recipe the product gets the slot "ManufactureStatusPanel_.{n+1}" (index n, 0x415) and, before the ready time,
    /// percent 100 - seconds left * 100 / the record's total and the remaining time (the working flag set), else 100 and
    /// common 0x7b8. The portrait and name come from the MaidInfo row's npc (the maid's profile name first).
    /// </summary>
    void Fill()
    {
        if (Host?.Entity is not { } e || Book() is not { } book) return;
        var t = Model?.Tables;
        var ids = new List<object>(); var names = new List<object>(); var states = new List<object>(); var portraits = new List<object>();
        var binds = new List<object>(); var items = new List<object>(); var percents = new List<object>(); var remains = new List<object>();
        int n = 0;
        foreach (var maid in book.UserMaids())
        {
            if (maid.Value4C <= 0) continue;
            int state = 0, percent = 0;
            string bind = "", itemName = "", remain = "";
            if (book.TryGetCraft(maid.Uid, out var craft))
            {
                state = 2;
                if (t?.MaidRecipe(craft.RecipeId) is { } recipe)
                {
                    itemName = t.ItemName(recipe.ProductItemId) ?? "";
                    if (Item.Create(t.Items, recipe.ProductItemId, recipe.ProductRank) is { } item)
                    {
                        item.SetCountClamped(recipe.ProductCount);
                        bind = $"ManufactureStatusPanel_.{n + 1}";
                        Model.ItemSlots[bind] = new ItemInfoSlot(bind, item, n, 0x415, 0x800);
                        slotKeys.Add(bind);
                    }
                    (percent, remain) = Progress(craft, true);
                }
            }
            string portrait = "", name = "";
            if (t?.MaidNpcId(maid.MaidId) is { } npcId)
            {
                portrait = NpcPortrait(npcId) ?? "";
                name = string.IsNullOrEmpty(maid.Profile?.Name) ? NpcName(npcId) ?? "" : maid.Profile.Name;
            }
            portraits.Add(portrait);
            ids.Add(maid.MaidId.ToString());
            names.Add(name);
            states.Add(state.ToString());
            binds.Add(bind);
            items.Add(itemName);
            percents.Add(percent.ToString());
            remains.Add(remain);
            n++;
        }
        AsArray A(List<object> v) => new(Host.RT, v);
        var data = Host.Obj(("count", n), ("maidID", A(ids)), ("maidName", A(names)), ("state", A(states)), ("portrait", A(portraits)),
            ("bindID", A(binds)), ("itemName", A(items)), ("percent", A(percents)), ("remain", A(remains)));
        Host.Invoke(e, "setData", data);
    }

    /// <summary>The percent and the remaining time of a craft; a running one sets the working flag when asked.</summary>
    (int Percent, string Remain) Progress(ManufactureRecord craft, bool mark)
    {
        long left = craft.ReadyTime - ServerTime();
        if (left <= 0) return (100, Common(0x7b8) ?? "");
        if (mark) Working = true;
        int total = craft.Value3C;
        if (left > 0 && total > 0) return ((int)(100 - left * 100 / total), TimeText(left));
        return (0, "");
    }

    /// <summary>FUN_1412e1e50(span, 0, 1): the long form with the 0x7b6 suffix.</summary>
    string TimeText(long seconds)
    {
        long hours = seconds / 3600, minutes = seconds / 60 % 60, secs = seconds % 60;
        string text = hours == 0 && minutes == 0 ? F(0x7b5, secs)
            : hours == 0 ? $"{F(0x7b4, minutes)} {F(0x7b5, secs)}"
            : $"{F(0x7b3, hours)} {F(0x7b4, minutes)} {F(0x7b5, secs)}";
        return text + (Common(0x7b6) ?? "");
    }

    /// <summary>vfunc_72 (@0x1412dbd00): while working, once a second, "updateProgress" (index, percent, remain) for every
    /// listed maid with a record and its recipe; no running craft left clears the flag.</summary>
    public void Tick()
    {
        if (IsClosed || Host?.Entity is not { } e || !Working) return;
        long now = TickMs();
        if (lastTick + 1000 > now) return;
        lastTick = now;
        if (Book() is not { } book) return;
        bool working = false;
        int n = 0;
        foreach (var maid in book.UserMaids())
        {
            if (maid.Value4C <= 0) continue;
            if (book.TryGetCraft(maid.Uid, out var craft) && Model?.Tables?.MaidRecipe(craft.RecipeId) is not null)
            {
                if (craft.ReadyTime - ServerTime() > 0) working = true;
                var (percent, remain) = Progress(craft, false);
                Host.Invoke(e, "updateProgress", n, percent, remain);
            }
            n++;
        }
        if (!working) Working = false;
    }

    /// <summary>vfunc_28 (@0x1412dc170): OnClose closes; OnRecipe (maid id, x, y) with a maid id opens the recipe book there.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        switch (name.ToLowerInvariant())
        {
            case "onclose": Close(); return true;
            case "onrecipe":
                if (args.Length < 3) return true;
                int book = (int)(uint)Rt.ToNumber(args[0]);
                if (book > 0) OpenRecipeBook(book, Rt.ToNumber(args[1]), Rt.ToNumber(args[2]));
                return true;
        }
        return false;
    }

    /// <summary>OnMessage (@0x1412dd450): a box's answer takes the next box.</summary>
    public bool OnMessageBox(MessageBoxController sender, int button, string tag)
    {
        NextBox();
        return true;
    }

    /// <summary>vfunc_43 (@0x1412dc340): align 5 at (100, 0x28).</summary>
    public override void Layout(double stageW, double stageH)
    {
        if (Host?.Entity is { } e) Host.Align(e, 5, 100, 0x28);
    }

    /// <summary>vfunc_67 (@0x1412dbbe0): the tick and the flag cleared, every slot destroyed.</summary>
    public override void Close()
    {
        if (IsClosed) return;
        lastTick = 0;
        Working = false;
        DestroySlots();
        base.Close();
    }
}
