using System;
using Ms2.Net.Packets;

namespace Ms2.Ui.Skills;

/// <summary>
/// The quick slot edits sent and not yet answered, with the page the server is expected to answer. Not in the client: the
/// client changes only the slots' own copies at a send (skillslot.cpp:516-604, vfunc_11 :491) and shows a right click
/// append (FUN_14092fac0, unit_14092f420_accountsessionstate.cpp:418) only when the server's KeyTable mode 7 arrives
/// (keytable.cpp:285-370). Here each send keeps the slots the server is expected to change, so the bar shows them at once:
/// - <see cref="Move"/> follows the Maple2 server's HotBar.MoveQuickSlot for mode 3 and 4 (a target outside 0..21 takes the
///   first empty slot in the order 4..7, 0..3, 8..21, else slot 0; the slot already holding the skill and uid takes the
///   target's old entry); <see cref="Remove"/> follows HotBar.RemoveQuickSlot for mode 5 (the first slot with the skill
///   and uid empties). The server answers a taken edit with a mode 7 of every page and a refused one with nothing.
/// - <see cref="Reconcile"/>, at each page notify: the newest edit whose slots all show its result is confirmed, with every
///   older one; a later edit whose slots still show what it started from keeps waiting, unless the page now holds an
///   entry it places on another slot, outside the edit, that did not hold it (the upstream GMS2 server's Hotbar.AddToFirstSlot fills
///   0..21 in order, so an append predicted on 4 is answered on 0); any other is answered differently and dropped, so the
///   server's page shows.
/// - <see cref="Expire"/>: an edit without an answer after <see cref="TimeoutMs"/> is dropped and its slots show the page.
/// Nothing here writes the page (<see cref="ServerKeyTable"/>); it is a shown layer over it.
/// </summary>
public sealed class QuickSlotPrediction
{
    /// <summary>How long an edit waits for its answer before its slots show the server's page again.</summary>
    public const int TimeoutMs = 3000;
    /// <summary>The most edits kept; a further one drops the oldest.</summary>
    public const int MaxEdits = 8;
    /// <summary>The Maple2 server's hotbar: 25 slots, 0..21 assignable (HotBar MAX_SLOTS, ASSIGNABLE_SLOTS).</summary>
    const int Slots = 25, Assignable = 22;
    static readonly int[] FreeOrder = { 4, 5, 6, 7, 0, 1, 2, 3, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21 };

    /// <summary>A slot's change; <see cref="Had"/> is the bit mask of the slots that held <see cref="After"/>'s skill and uid on
    /// the expected page before the edit.</summary>
    struct Change { public int Slot; public QuickSlotEntry Before, After; public int Had; }
    struct Edit { public int Page; public long SentAt; public int Count; public Change A, B; }

    readonly Edit[] edits = new Edit[MaxEdits];
    int count;
    readonly Action<int, int> reshow;

    /// <param name="reshow">Called with (page, slot) for each slot of a dropped edit, after it is dropped.</param>
    public QuickSlotPrediction(Action<int, int> reshow) => this.reshow = reshow;

    /// <summary>The edits waiting for their answer.</summary>
    public int Pending => count;

    /// <summary>The newest waiting edit's result for the slot, if one changes it.</summary>
    public bool TryShown(int page, int slot, out QuickSlotEntry e)
    {
        for (int k = count - 1; k >= 0; k--)
        {
            ref var x = ref edits[k];
            if (x.Page != page) continue;
            if (x.A.Slot == slot) { e = x.A.After; return true; }
            if (x.Count > 1 && x.B.Slot == slot) { e = x.B.After; return true; }
        }
        e = default;
        return false;
    }

    /// <summary>The slot as the server is expected to hold it: the waiting edits' result, else the page.</summary>
    public QuickSlotEntry Expected(ServerKeyTable t, int page, int slot) => TryShown(page, slot, out var e) ? e : t.Entry(page, slot);

    /// <summary>
    /// A mode 3 (target 0..21) or mode 4 (target -1) send of <paramref name="q"/> on <paramref name="page"/>, as the server's
    /// HotBar.MoveQuickSlot changes it. Returns the target slot (-1 without a table); <paramref name="source"/> is the slot
    /// that takes the target's old entry, else -1.
    /// </summary>
    public int Move(ServerKeyTable t, int page, int target, QuickSlotEntry q, long now, out int source)
    {
        source = -1;
        if (t == null) return -1;
        if (target is < 0 or >= Assignable)
        {
            target = 0;                                                      // replace: slot 0 when none is free
            foreach (int s in FreeOrder)
                if (Expected(t, page, s).IsEmpty) { target = s; break; }
        }
        int src = Find(t, page, q.SkillId, q.ItemUid);
        var targetOld = Expected(t, page, target);
        var x = new Edit { Page = page, SentAt = now };
        if (src != -1 && src != target) { Add(ref x, src, Expected(t, page, src), targetOld, Holding(t, page, targetOld)); source = src; }
        Add(ref x, target, targetOld, q, Holding(t, page, q));
        Record(x);
        return target;
    }

    /// <summary>A mode 5 send (skill and uid) on <paramref name="page"/>, as the server's HotBar.RemoveQuickSlot changes it.
    /// Returns the emptied slot, or -1 when the server finds none.</summary>
    public int Remove(ServerKeyTable t, int page, int skillId, long itemUid, long now)
    {
        int k = t == null ? -1 : Find(t, page, skillId, itemUid);
        if (k == -1) return -1;
        var x = new Edit { Page = page, SentAt = now };
        Add(ref x, k, Expected(t, page, k), default, 0);
        Record(x);
        return k;
    }

    /// <summary>HotBar.FindQuickSlotIndex over the expected slots: the first with the skill id and item uid.</summary>
    int Find(ServerKeyTable t, int page, int skillId, long itemUid)
    {
        for (int i = 0; i < Slots; i++)
        {
            var e = Expected(t, page, i);
            if (e.SkillId == skillId && e.ItemUid == itemUid) return i;
        }
        return -1;
    }

    /// <summary>The bit mask of the expected slots with <paramref name="e"/>'s skill id and item uid (0 for an empty entry).</summary>
    int Holding(ServerKeyTable t, int page, QuickSlotEntry e)
    {
        if (e.IsEmpty) return 0;
        int m = 0;
        for (int i = 0; i < Slots; i++)
        {
            var o = Expected(t, page, i);
            if (o.SkillId == e.SkillId && o.ItemUid == e.ItemUid) m |= 1 << i;
        }
        return m;
    }

    static void Add(ref Edit x, int slot, QuickSlotEntry before, QuickSlotEntry after, int had)
    {
        if (before == after) return;
        var c = new Change { Slot = slot, Before = before, After = after, Had = had };
        if (x.Count == 0) x.A = c; else x.B = c;
        x.Count++;
    }

    void Record(in Edit x)
    {
        if (x.Count == 0) return;                                            // nothing changes: nothing to wait for
        if (count == MaxEdits) DropAt(0, true);
        edits[count++] = x;
    }

    /// <summary>The server's pages arrived (mode 0 / 7): confirm, keep or drop each waiting edit (see the class summary).</summary>
    public void Reconcile(ServerKeyTable t)
    {
        if (count == 0 || t == null) return;
        for (int k = count - 1; k >= 0; k--)
        {
            if (!Shows(t, k, after: true)) continue;
            for (int n = 0; n <= k; n++) DropAt(0, false);                   // confirmed: the page already shows them
            break;
        }
        for (int k = 0; k < count;)
        {
            if (Shows(t, k, after: false) && !AnsweredElsewhere(t, k)) { k++; continue; }   // not answered yet
            DropAt(k, true);                                                 // answered differently, or built on a dropped edit
        }
    }

    /// <summary>Whether every slot of edit <paramref name="k"/> holds its result (<paramref name="after"/>) or, over the
    /// older waiting edits, what it started from.</summary>
    bool Shows(ServerKeyTable t, int k, bool after)
    {
        ref var x = ref edits[k];
        if (!Holds(t, k, x.A, after)) return false;
        return x.Count < 2 || Holds(t, k, x.B, after);
    }

    bool Holds(ServerKeyTable t, int k, in Change c, bool after)
    {
        if (after) return t.Entry(edits[k].Page, c.Slot) == c.After;
        for (int n = k - 1; n >= 0; n--)                                     // the older edits' result, else the page
        {
            ref var o = ref edits[n];
            if (o.Page != edits[k].Page) continue;
            if (o.A.Slot == c.Slot) return o.A.After == c.Before;
            if (o.Count > 1 && o.B.Slot == c.Slot) return o.B.After == c.Before;
        }
        return t.Entry(edits[k].Page, c.Slot) == c.Before;
    }

    /// <summary>Whether the page holds an entry edit <paramref name="k"/> places on a slot outside the edit that did not hold
    /// it before the edit: the server put it there instead.</summary>
    bool AnsweredElsewhere(ServerKeyTable t, int k)
    {
        ref var x = ref edits[k];
        return Elsewhere(t, x, x.A) || x.Count > 1 && Elsewhere(t, x, x.B);
    }

    static bool Elsewhere(ServerKeyTable t, in Edit x, in Change c)
    {
        if (c.After.IsEmpty) return false;
        for (int i = 0; i < Slots; i++)
        {
            if (i == x.A.Slot || x.Count > 1 && i == x.B.Slot || (c.Had >> i & 1) != 0) continue;
            var o = t.Entry(x.Page, i);
            if (o.SkillId == c.After.SkillId && o.ItemUid == c.After.ItemUid) return true;
        }
        return false;
    }

    /// <summary>Drops the edits sent <see cref="TimeoutMs"/> or more before <paramref name="now"/>; their slots are shown again.</summary>
    public void Expire(long now)
    {
        while (count > 0 && now - edits[0].SentAt >= TimeoutMs) DropAt(0, true);
    }

    /// <summary>Drops every waiting edit; with <paramref name="show"/> their slots are shown again.</summary>
    public void Clear(bool show)
    {
        while (count > 0) DropAt(count - 1, show);
    }

    void DropAt(int k, bool show)
    {
        var x = edits[k];
        Array.Copy(edits, k + 1, edits, k, count - k - 1);
        edits[--count] = default;
        if (!show) return;
        reshow?.Invoke(x.Page, x.A.Slot);
        if (x.Count > 1) reshow?.Invoke(x.Page, x.B.Slot);
    }
}
