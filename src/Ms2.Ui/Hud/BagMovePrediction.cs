using System;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The bag moves sent and not yet answered, drawn over the bag's cells. Not in the client: InvenSlot::vfunc_18 (invenslot.cpp:1141)
/// sends the move (ItemInventory mode 3) and pushes the source slot again, so nothing moves until the server's Move answer
/// re-places the items (<see cref="ItemBook"/>, then the tab rebuild of <see cref="InventoryView"/>). Here a move to an empty cell,
/// or a swap with an item of another id, of the shown tab shows at its send:
/// - only those two: the Maple2 server's InventoryManager.Move tries a stack onto the target first (ItemCollection.Stack: same
///   id, rarity and transfer, room below the slot max), which changes amounts; a target of the same id waits for the answer.
/// - <see cref="Reconcile"/>, at each cell change the view shows: the newest move whose cells hold its result is confirmed, with
///   every older one of its tab; a later move whose cells still hold what it started from keeps waiting; any other is dropped.
/// - <see cref="Expire"/>: a move without an answer after <see cref="TimeoutMs"/> is dropped.
/// A dropped move's two cells are shown again. The view's cells are never written: this is only what the slots draw.
/// </summary>
public sealed class BagMovePrediction
{
    /// <summary>How long a move waits for its answer before its cells show the bag again.</summary>
    public const int TimeoutMs = 3000;
    /// <summary>The most moves kept; a further one drops the oldest.</summary>
    public const int MaxMoves = 8;

    struct Move { public int Tab, From, To; public long Uid, Other, SentAt; }

    readonly Move[] moves = new Move[MaxMoves];
    int count;
    readonly Action<int, int> reshow;

    /// <param name="reshow">Called with (tab, cell) for both cells of a dropped move, after it is dropped.</param>
    public BagMovePrediction(Action<int, int> reshow) => this.reshow = reshow;

    /// <summary>The moves waiting for their answer.</summary>
    public int Pending => count;

    /// <summary>The uid cell <paramref name="slot"/> of <paramref name="tab"/> shows: the newest waiting move's, else the view's.</summary>
    public long ShownUid(InventoryView v, int tab, int slot) => Shown(v, tab, slot, count);

    long Shown(InventoryView v, int tab, int slot, int upto)
    {
        for (int k = upto - 1; k >= 0; k--)
        {
            ref var m = ref moves[k];
            if (m.Tab != tab) continue;
            if (slot == m.To) return m.Uid;
            if (slot == m.From) return m.Other;
        }
        var c = v.Cells(tab);
        return slot >= 0 && slot < c.Count ? c[slot].Uid : 0;
    }

    /// <summary>
    /// A move of the shown item of cell <paramref name="from"/> to cell <paramref name="to"/>, about to be sent: kept and true
    /// when the target shows nothing or an item of another id; false (shown as before) for an empty source, the same cell, a
    /// cell past the tab, or a target the server may stack onto.
    /// </summary>
    public bool Predict(InventoryView v, int tab, int from, int to, long now)
    {
        int n = v.Cells(tab).Count;
        if (from == to || from < 0 || to < 0 || from >= n || to >= n) return false;
        long uid = ShownUid(v, tab, from);
        if (uid == 0 || v.FindByUid(uid) is not { } moved) return false;
        long other = ShownUid(v, tab, to);
        if (other != 0 && (v.FindByUid(other) is not { } there || there.Id == moved.Id)) return false;
        if (count == MaxMoves) DropAt(0, true);
        moves[count++] = new Move { Tab = tab, From = from, To = to, Uid = uid, Other = other, SentAt = now };
        return true;
    }

    /// <summary>The view's cells changed: confirm, keep or drop each waiting move (see the class summary).</summary>
    public void Reconcile(InventoryView v)
    {
        if (count == 0 || v == null) return;
        for (int k = count - 1; k >= 0; k--)
        {
            ref var m = ref moves[k];
            var c = v.Cells(m.Tab);
            if (Uid(c, m.To) != m.Uid || Uid(c, m.From) != m.Other) continue;
            int tab = m.Tab, same = 0;
            for (int n = k; n >= 0; n--)                                     // confirmed: the cells already hold them
                if (moves[n].Tab == tab) { DropAt(n, false); same++; }
            k = k + 1 - same;                                                // the older moves of other tabs left below
        }
        for (int k = 0; k < count;)
        {
            ref var m = ref moves[k];
            if (Shown(v, m.Tab, m.To, k) == m.Other && Shown(v, m.Tab, m.From, k) == m.Uid) { k++; continue; }
            DropAt(k, true);                                                 // answered otherwise, or built on a dropped move
        }
    }

    static long Uid(System.Collections.Generic.IReadOnlyList<BagCell> c, int slot) => slot >= 0 && slot < c.Count ? c[slot].Uid : 0;

    /// <summary>Drops the moves sent <see cref="TimeoutMs"/> or more before <paramref name="now"/>; their cells are shown again.</summary>
    public void Expire(long now)
    {
        while (count > 0 && now - moves[0].SentAt >= TimeoutMs) DropAt(0, true);
    }

    /// <summary>Drops every waiting move; with <paramref name="show"/> their cells are shown again.</summary>
    public void Clear(bool show)
    {
        while (count > 0) DropAt(count - 1, show);
    }

    void DropAt(int k, bool show)
    {
        var m = moves[k];
        Array.Copy(moves, k + 1, moves, k, count - k - 1);
        moves[--count] = default;
        if (!show) return;
        reshow?.Invoke(m.Tab, m.From);
        reshow?.Invoke(m.Tab, m.To);
    }
}
