using System.Globalization;
using Ms2.Net.Wire;
using Ms2.Net.Packets;
using Ms2.Ui.Items;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIDarkStreamResultDialog (client/ms2/uidarkstreamresultdialog.cpp, "DarkStreamResultDialog", UI id 0x4ee5, movie
/// uidarkstreamresultdialog): the result window of the dark stream ranking dungeon. CSceneStateGame::OnDarkStream's mode 2 closes the
/// score dialog 0x4ee4, opens this one, calls <see cref="SetMode"/> (0) and <see cref="ReadResult"/> (the five numbers and the reward items,
/// <see cref="DarkStreamPacket"/>). The result is sent to the movie as setResult(v0..v4, bag, count) over an item bag of the rewards the item
/// table makes (<see cref="Bag"/>, icon type <see cref="IconType"/>, tooltip flags <see cref="Flags"/>), or kept until the movie has loaded
/// (m_bPending). The movie's OnOut closes the dialog, which tells the server (RequestMoveField mode 1: leave the dungeon) and drops the
/// bag; OnViewRanking opens the ranking dialog 0x4f24 on category 3 (feature 0x3f) or the web page <see cref="RankingUrl"/> (feature 0x3b).
/// </summary>
public sealed class DarkStreamResultDialogController : UiController
{
    public const int UiId = 0x4ee5;
    /// <summary>The bag's icon type (FUN_140f34d50: m_nIconType) and tooltip flags (m_nFlags).</summary>
    public const int IconType = 0xc15, Flags = 0x800;
    /// <summary>m_strBagId (the ctor @0x140f345b0).</summary>
    public const string Bag = "DarkStreamResult_Items";
    /// <summary>m_strRankingUrl (the ctor).</summary>
    public const string RankingUrl = "maview:/rank/darkstream";
    /// <summary>IsFeatureEnabled(0x3f): OnViewRanking opens the ranking dialog 0x4f24; (0x3b): without it, the web page.</summary>
    public const int RankingDialogFeature = 0x3f, RankPageFeature = 0x3b;
    /// <summary>SelectCategory's category for the dark stream ranks (OnViewRanking: SelectCategory(3, 0)).</summary>
    public const int RankingCategory = 3;

    public override string Movie => "uidarkstreamresultdialog";
    protected override string EntityMethod => "setResult";
    /// <summary>GetTypeName (@0x140f34760).</summary>
    public override string TypeName => "DarkStreamResultDialog";

    /// <summary>The server (packet 0x6c in vfunc_67).</summary>
    public Action<IOutPacket> Send = _ => { };
    /// <summary>CFeatureManager::IsFeatureEnabled.</summary>
    public Func<int, bool> FeatureEnabled = _ => false;
    /// <summary>The ranking dialog with feature 0x3f: SelectCategory(category, 0) and OpenDialog(0x4f24).</summary>
    public event Action<int> RankingRequested;
    /// <summary>The web browser 0x4e6a's Navigate(url, 1) with feature 0x3b only.</summary>
    public event Action<string> RankPageRequested;

    DarkStreamResult result = new(0, 0, 0, 0, 0, Array.Empty<GuildStorageItem>());   // m_nValue0..4, m_items
    bool pending;           // m_bPending
    bool mode;              // m_bMode
    readonly List<string> slots = new();
    readonly List<Item> items = new();

    public bool Pending => pending;
    public bool Mode => mode;
    public DarkStreamResult Result => result;
    /// <summary>The bag's items (the entities the item table makes).</summary>
    public IReadOnlyList<Item> Items => items;
    public IReadOnlyList<string> Slots => slots;

    /// <summary>OnLoadComplete (@0x140f347b0): UIDialog's, the pending result sent, then SetMode(m_bMode).</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (pending)
        {
            SendResult();
            pending = false;
        }
        SetMode(mode);
    }

    /// <summary>vfunc_43 (@0x140f34810): UIDialog's, then the entity's vfunc_2 (0, 0, 0): align 0 at the origin.</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity == null) return;
        Host.Align(Host.Entity, 0, 0, 0);
    }

    /// <summary>SetMode (@0x140f34cb0): the flag, then with the movie setMode(1 or 0).</summary>
    public void SetMode(bool value)
    {
        mode = value;
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "setMode", mode ? 1 : 0);
    }

    /// <summary>ReadResultPacket (@0x140f34ab0): the numbers and the items kept (the earlier list cleared), then FUN_140f34d50.</summary>
    public void ReadResult(DarkStreamResult read)
    {
        result = read;
        SendResult();
    }

    /// <summary>
    /// FUN_140f34d50 (@0x140f34d50): without the movie, pending. Else a CItem of each entity the item table makes (FUN_14052b130, with the
    /// entity's count), the old bag dropped, a new bag of the items' count and setResult(v0..v4, bag, count).
    /// </summary>
    void SendResult()
    {
        if (Host?.Entity == null)
        {
            pending = true;
            return;
        }
        ClearBag();
        foreach (var e in result.Items)
            if (Item.Create(Model.Tables.Items, e.ItemId, e.Rank) is { } item)
            {
                item.Count = (uint)e.Count;
                items.Add(item);
            }
        for (int i = 0; i < items.Count; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"{Bag}.{i}");
            Model.ItemSlots[name] = new ItemInfoSlot(name, items[i], i, IconType, Flags);
            slots.Add(name);
        }
        Host.Invoke(Host.Entity, "setResult", result.Value0, result.Value1, result.Value2, result.Value3, result.Value4, Bag, items.Count);
    }

    /// <summary>DestroyItemSlotBag: the bag's slots unregistered.</summary>
    void ClearBag()
    {
        if (Host?.Model != null)
            foreach (var n in slots) Model.UnregisterItemSlot(n);
        slots.Clear();
        items.Clear();
    }

    public override IEnumerable<string> GetBagSlotBindings(string bag) => bag == Bag ? slots : Array.Empty<string>();

    /// <summary>vfunc_67 (@0x140f348c0): RequestMoveField mode 1 sent, UIDialog's close, then the bag dropped.</summary>
    public override void Close()
    {
        Send(new RequestMoveFieldLeave());
        base.Close();
        ClearBag();
    }

    /// <summary>vfunc_28 (@0x140f34930): UIDialog's, then OnOut (close) and OnViewRanking (the ranking dialog or page).</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (base.OnCallback(name, args)) return true;
        switch (name.ToLowerInvariant())
        {
            case "onout":
                Close();
                return true;
            case "onviewranking":
                if (FeatureEnabled(RankingDialogFeature)) RankingRequested?.Invoke(RankingCategory);
                else if (FeatureEnabled(RankPageFeature)) RankPageRequested?.Invoke(RankingUrl);
                return true;
        }
        return false;
    }
}
