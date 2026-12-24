using System.Numerics;

namespace Ms2.Ui.Skills;

/// <summary>The effect service and scene side of a tail's links (a link is the client's NiNode holding one kept effect).</summary>
public interface ITailLinks
{
    /// <summary>FUN_140acee90's new NiNode under the world effect root (CEffectService::GetLeastLoadedRoot), placed at
    /// (<paramref name="at"/>, <paramref name="turn"/>, <paramref name="scale"/>) before starting the link effect
    /// (FUN_1411a49c0, the request's node slot set, SetActor of the owner; EffectSkipMgr::IsOutOfView @0x1411b86e0 checks
    /// distance at the placement, not origin) and shown or hidden at once (FUN_1411a68f0(handle, <paramref name="visible"/>)):
    /// the link's id, never 0.</summary>
    int Spawn(string effect, int ownerId, bool visible, Vector3 at, float turn, float scale);
    /// <summary>SetWorldTranslate / SetWorldRotate / SetLocalFromWorldTransform: the link's node at <paramref name="at"/> (client
    /// space), turned by <paramref name="turn"/> radians about +z (right-handed), at <paramref name="scale"/>.</summary>
    void Place(int link, Vector3 at, float turn, float scale);
    /// <summary>SetNodeAlpha(node, alpha, false).</summary>
    void SetAlpha(int link, float alpha);
    /// <summary>FUN_1411a68f0(handle, visible).</summary>
    void SetVisible(int link, bool visible);
    /// <summary>FUN_1411a6060 (the kept effect stopped at once), then DetachFromParent of the node.</summary>
    void Stop(int link);
    /// <summary>InsertEffect of <paramref name="effect"/> at <paramref name="at"/> with no rotation and the link's scale, owned
    /// by nothing.</summary>
    void InsertAt(string effect, Vector3 at, float scale);
    /// <summary>The link node's world translate, its world rotate's turn and its own scale now (GetWorldTranslate,
    /// GetWorldTransform, GetScale), given what was last placed: a link under the world effect root keeps its placed values (nothing
    /// else moves it), a link under its owner's root (class 0x6200044) follows the owner.</summary>
    (Vector3 At, float Turn, float Scale) Current(int link, Vector3 at, float turn, float scale) => (at, turn, scale);
}

/// <summary>The owner's root (FUN_141b6ef70 of its entity) as the tail reads it each frame, in client space;
/// <paramref name="Dead"/> is its IsDead, which only the PC's own tail asks for.</summary>
public readonly record struct TailOwner(int ObjectId, Vector3 Position, float Turn, float Scale, bool Dead = false);

/// <summary>
/// CTailEffectObject (taileffectobject.cpp) as CTailEffectObjectFromAdditional makes it (taileffectobjectfromadditional.cpp):
/// a row of link effects behind the owner, each <see cref="TailEffectData.Distance"/> times the owner's scale behind the one
/// before it, pulled after it when it falls more than one unit further back.
/// - <see cref="SetCount"/> (@0x140ad00e0) clamps the wanted count to 0..30; <see cref="Update"/> (@0x140ad0200) adds or
///   removes links to match it (FUN_140acf820 @0x140acf820), then moves them (FUN_140acf8f0 @0x140acf8f0). An additional
///   tail's vfunc_1 (@0x140ad5eb0) is false, so a dead owner keeps its links; the PC's own tail's (@0x140ad0250) is its
///   owner's IsDead, which removes them (<see cref="RemoveLinks"/>) until it lives again.
/// - A new link (FUN_140acee90 @0x140acee90) stands spacing behind the last link (or the owner's root when there is none),
///   along that node's forward axis (ToEulerAnglesXYZ times -57.2957764 into FUN_140a01250: (sin z, -cos z, 0)), with its
///   rotation and the owner's scale, at the tail's alpha and shown as the tail is.
/// - A removed link (FUN_140acf570 @0x140acf570) is the last one: its effect stopped, the end effect inserted where it stood
///   (not when the tail is being destroyed), the node detached.
/// - The move (FUN_140acf8f0): each link, from the first, against the node before it (the root for the first, the updated
///   node after that): a link farther than spacing + 1 steps (length - spacing) / spacing * speed toward it, turned to face it
///   (FUN_140a0b080's z: atan2 of the gap plus 90 degrees, as FromEulerAnglesXYZ(0, 0, -z)), at the owner's scale. The step
///   is per frame, not per second, as the client's is.
/// - The PC's default tail (PC ctor's TailEffectDefaultID 101, pc.cpp:734-737) gets a count and a row only on the window
///   avatar (AvatarPC::FUN_1409f4cf0's SetTailEffect, avatarpc.cpp:603-608, the Mushking skin preview; <see cref="SetData"/>);
///   a field PC's keeps count 0 on the Korean client and gets both from the server on the global one (<see cref="BuffTailSet.SetOwn"/>).
/// - An owner of class 0x6200044 (AvatarPC, the window avatar; <see cref="OwnerRooted"/>) has its link nodes attached under its
///   entity's root (FUN_141b6efc0, taileffectobject.cpp:166-169) instead of the effect root, still placed from the world
///   transform, and the move returns at once for it (taileffectobject.cpp:295): its links ride with the avatar and never follow.
///   The next link and a removed link's end effect read the node's place now (<see cref="ITailLinks.Current"/>), as the
///   client reads GetWorldTranslate (:197-204, :251).
/// </summary>
public sealed class TailEffectChain
{
    readonly ITailLinks links;
    TailEffectData data;
    struct Link { public int Id; public Vector3 At; public float Turn, Scale; }
    readonly List<Link> list = new();
    float alpha = 1f;
    bool visible = true, destroyed;
    int count;
    readonly bool ownerRooted;

    /// <param name="ownerRooted">The owner is of class 0x6200044 (AvatarPC): the links go under its root and never move.</param>
    public TailEffectChain(ITailLinks links, TailEffectData data, bool ownerRooted = false)
    {
        this.links = links;
        this.data = data;
        this.ownerRooted = ownerRooted;
    }

    /// <summary>The owner is of class 0x6200044 (GetClassID, taileffectobject.cpp:166 and :295).</summary>
    public bool OwnerRooted => ownerRooted;

    /// <summary>m_nCount, the wanted link count.</summary>
    public int Count => count;
    /// <summary>The links made now.</summary>
    public int LinkCount => list.Count;
    public bool Visible => visible;
    public float Alpha => alpha;
    /// <summary>A link's place, turn and scale, first link first (for the checks).</summary>
    public (Vector3 At, float Turn, float Scale) LinkAt(int i) => (list[i].At, list[i].Turn, list[i].Scale);

    /// <summary>SetCount @0x140ad00e0.</summary>
    public void SetCount(int n) => count = Math.Clamp(n, 0, 30);

    /// <summary>The row the links are made of now.</summary>
    public TailEffectData Data => data;

    /// <summary>
    /// FUN_140ad0120 @0x140ad0120 (taileffectobject.cpp:394-403), the row change PC::SetTailEffect makes after SetCount: nothing
    /// without a row (the old row and links stay, false); else every link removed (FUN_140acf7b0, each with its end effect),
    /// the new row kept and the wanted count of links made from it at once (FUN_140acee90 each, from <paramref name="owner"/>).
    /// </summary>
    public bool SetData(TailEffectData row, in TailOwner owner)
    {
        if (row == null) return false;
        RemoveLinks();
        data = row;
        for (int i = 0; i < count; i++) Append(owner);
        return true;
    }

    /// <summary>FUN_140ad01d0 @0x140ad01d0: the count 0 and every link removed.</summary>
    public void Clear()
    {
        count = 0;
        RemoveLinks();
    }

    /// <summary>~CTailEffectObject @0x140acee20: m_bDestroyed set, then FUN_140ad01d0 (the links go without their end effects).</summary>
    public void Destroy()
    {
        destroyed = true;
        Clear();
    }

    /// <summary>Update @0x140ad0200 for an additional tail (vfunc_1 false).</summary>
    public void Update(in TailOwner owner)
    {
        if (data == null) return;
        bool grow = count > list.Count;
        int steps = Math.Abs(count - list.Count);
        for (int i = 0; i < steps; i++)
        {
            if (grow) Append(owner);
            else RemoveLast();
        }
        Follow(owner);
    }

    /// <summary>FUN_140acfda0 (show) / FUN_140acfeb0 (hide): nothing when already so.</summary>
    public void SetVisible(bool on)
    {
        if (visible == on) return;
        visible = on;
        foreach (var l in list) links.SetVisible(l.Id, on);
    }

    /// <summary>SetAlpha @0x140acffc0: nothing when nearly equal (IsNearlyEqual, 1e-6).</summary>
    public void SetAlpha(float a)
    {
        if (MathF.Abs(alpha - a) <= 1e-6f) return;
        alpha = a;
        foreach (var l in list) links.SetAlpha(l.Id, a);
    }

    /// <summary>The client's forward axis of a turn (FUN_140a01250: (sin z, -cos z, 0)).</summary>
    public static Vector3 Forward(float turn) => new(MathF.Sin(turn), -MathF.Cos(turn), 0f);

    void Append(in TailOwner owner)
    {
        float spacing = data.Distance * owner.Scale;
        Vector3 basePos = owner.Position;
        float baseTurn = owner.Turn;
        if (list.Count > 0)
        {
            var last = list[^1];
            (basePos, baseTurn, _) = links.Current(last.Id, last.At, last.Turn, last.Scale);
        }
        Vector3 at = basePos + Forward(baseTurn) * spacing * -1f;
        int id = links.Spawn(data.EffectPath, owner.ObjectId, visible, at, baseTurn, owner.Scale);
        var l = new Link { Id = id, At = at, Turn = baseTurn, Scale = owner.Scale };
        links.Place(id, l.At, l.Turn, l.Scale);
        links.SetAlpha(id, alpha);
        list.Add(l);
    }

    void RemoveLast()
    {
        if (list.Count == 0) return;
        var l = list[^1];
        // the end effect at the node's place before it is detached (taileffectobject.cpp:246-258)
        var (at, _, scale) = links.Current(l.Id, l.At, l.Turn, l.Scale);
        links.Stop(l.Id);
        if (!destroyed && data != null) links.InsertAt(data.EndEffectPath, at, scale);
        list.RemoveAt(list.Count - 1);
    }

    /// <summary>FUN_140acf7b0 @0x140acf7b0: every link removed, the wanted count kept.</summary>
    public void RemoveLinks()
    {
        for (int i = list.Count; i > 0; i--) RemoveLast();
    }

    void Follow(in TailOwner owner)
    {
        if (ownerRooted) return;        // taileffectobject.cpp:295: GetClassID() == 0x6200044
        float dist = data.Distance * owner.Scale;
        // CTailEffectObject::FUN_140acf8f0 @0x140acf8f0 (taileffectobject.cpp:289-337): guard zero spacing/scale
        if (dist <= 0f) return;
        float speed = data.Speed;
        Vector3 prev = owner.Position;
        for (int i = 0; i < list.Count; i++)
        {
            var cur = list[i];
            var gap = prev - cur.At;
            float length = gap.Length();
            if (dist - length >= -1f) { prev = cur.At; continue; }
            var dir = gap / length;
            float step = (length - dist) / dist * speed;
            cur.Turn = MathF.Atan2(gap.Y, gap.X) + MathF.PI / 2f;
            cur.At += dir * step;
            cur.Scale = owner.Scale;
            list[i] = cur;
            links.Place(cur.Id, cur.At, cur.Turn, cur.Scale);
            prev = cur.At;
        }
    }
}

/// <summary>
/// PC::m_mapTail1280, the PC's tails from its additional effects by effect id (pc.cpp):
/// - <see cref="Add"/>: AddAdditionalTailEffect @0x141663ef0 (:2422-2437): nothing without the level's tail row or when the
///   id has one; else a new tail at the effect's overlap count.
/// - <see cref="SetCount"/>: FUN_1416640d0 (:2440-2446), the modify's new overlap count.
/// - <see cref="Remove"/>: RemoveAdditionalTailEffect @0x141664160 (:2449-2458): FUN_140ad01d0 and the entry gone.
/// - <see cref="Update"/>: PC::Update's loop (:4480-4484); <see cref="SetAlpha"/>: vfunc_42's (:4564-4568);
///   <see cref="SetVisible"/>: vfunc_23's (!hidden, :4647-4653); <see cref="Clear"/>: ~PC's (:785-789).
/// </summary>
public sealed class BuffTailSet
{
    readonly ITailLinks links;
    readonly Func<int, TailEffectData> rowOf;
    readonly Dictionary<uint, TailEffectChain> tails = new();
    float alpha = 1f;
    bool visible = true;

    public BuffTailSet(ITailLinks links, Func<int, TailEffectData> rowOf)
    {
        this.links = links;
        this.rowOf = rowOf;
    }

    TailEffectChain own;
    int ownSkin;                 // the skin (SurvivalSkins.TailSkin) the own tail was given last
    TailEffectData nextRow;      // the row the next Update builds the own tail's links again from; null for none

    /// <summary>The PC's own tail (m_spTailEffect1270), which only the global client gives a length (PC::ReadTailCount
    /// @gms 0x140ba8020) and a skin's row (PC::ApplySkin); null until it has had a length.</summary>
    public TailEffectChain Own => own;

    /// <summary>The length and the row of <paramref name="skins"/>: SetCount, and for a skin given since the last call the row change
    /// (FUN_140ad0120), which makes every link again, of the same row too; an id without a row keeps the one before.</summary>
    public void SetOwn(SurvivalSkins skins)
    {
        if (own == null)
        {
            if (skins.TailCount <= 0 || (rowOf(skins.TailId) ?? rowOf(SurvivalSkins.DefaultTail)) is not { } first) return;
            own = new TailEffectChain(links, first);
            own.SetAlpha(alpha);
            own.SetVisible(visible);
        }
        else if (ownSkin != skins.TailSkin && rowOf(skins.TailId) is { } row) nextRow = row;
        ownSkin = skins.TailSkin;
        own.SetCount(skins.TailCount);
    }

    /// <summary>The buffs' tails.</summary>
    public int Count => tails.Count;
    /// <summary>Whether there is a tail to update: a buff's or the PC's own.</summary>
    public bool Any => own != null || tails.Count > 0;
    public TailEffectChain Of(uint additionalId) => tails.GetValueOrDefault(additionalId);

    public void Add(uint additionalId, int tailId, int overlapCount)
    {
        if (tailId == 0 || rowOf(tailId) is not { } row || tails.ContainsKey(additionalId)) return;
        var t = new TailEffectChain(links, row);
        // a tail made while the PC is faded or hidden: the client's new tail starts at 1 and shown and takes the PC's alpha and
        // hide on the next vfunc_42 / vfunc_23; the port hands the last ones on at once
        t.SetAlpha(alpha);
        t.SetVisible(visible);
        t.SetCount(overlapCount);
        tails[additionalId] = t;
    }

    public void SetCount(uint additionalId, int overlapCount)
    {
        if (tails.TryGetValue(additionalId, out var t)) t.SetCount(overlapCount);
    }

    public void Remove(uint additionalId)
    {
        if (!tails.Remove(additionalId, out var t)) return;
        t.Clear();
    }

    public void Update(in TailOwner owner)
    {
        if (own != null)
        {
            if (nextRow != null) { own.SetData(nextRow, owner); nextRow = null; }
            if (owner.Dead) own.RemoveLinks();     // CTailEffectObject::vfunc_1 @0x140ad0250
            else own.Update(owner);
        }
        foreach (var t in tails.Values) t.Update(owner);
    }

    public void SetAlpha(float a)
    {
        alpha = a;
        own?.SetAlpha(a);
        foreach (var t in tails.Values) t.SetAlpha(a);
    }

    public void SetVisible(bool on)
    {
        visible = on;
        own?.SetVisible(on);
        foreach (var t in tails.Values) t.SetVisible(on);
    }

    public void Clear()
    {
        own?.Clear();
        own = null;
        nextRow = null;
        foreach (var t in tails.Values) t.Clear();
        tails.Clear();
    }
}
