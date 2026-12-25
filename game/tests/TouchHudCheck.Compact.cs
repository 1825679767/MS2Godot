using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using Ms2Godot.Net;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>
/// The compact controls of a phone (<c>--part compact</c>), as a player's fingers use them: the help, the menu, the large map, all
/// buffs, then a fight with a boss (<c>--boss NPC</c>) with a skill of each page, the second item by a held button, and the fade
/// after it. In every state nothing lies under a button or on another part, every touch area has 7 mm and is inside the safe area.
/// At the end the option brings the full controls back and the compact ones again.
/// </summary>
public partial class TouchHudDriver
{
    const float LeastTouchMm = 7f;

    public int Boss;            // the npc of the fight, 0 for a boss bar alone
    NpcLayer npcs;
    TouchReader Reader => (TouchReader)Get("touchReader");

    string Open => Get("touchOpen").ToString();
    Rect2 MenuBox => (Rect2)Get("touchMenuBox");
    Rect2 HelpBox => (Rect2)Get("touchHelpBox");
    float Strength => ((TouchView)Get("touchView")).Strength;
    static bool ViewShown(MovieDialog m) => MovieDialog.IsViewShown(m);
    /// <summary>The slot whose key was pressed last, -1 for none since <see cref="Forget"/>.</summary>
    int UsedSlot
    {
        get
        {
            int key = (int)Get("tweenKey");
            for (int i = 0; key != 0 && i < TouchLayout.Slots; i++) if ((int)Call("TouchSlotKey", i) == key) return i;
            return -1;
        }
    }
    void Forget() => Set("tweenKey", 0);

    // ---- fingers ----

    ulong tapMs;        // how long the last tap was down

    IEnumerable<int> Tap(Vector2 at, int frames = 3)
    {
        ulong from = Time.GetTicksMsec();
        Finger(0, at, true);
        yield return frames;
        Finger(0, at, false);
        tapMs = Time.GetTicksMsec() - from;
        yield return 6;
    }

    /// <summary>The movies a finger counts as windows.</summary>
    IEnumerable<string> Windows() => GetTree().Root.FindChildren("*", "", true, false).OfType<MovieDialog>()
        .Where(m => !m.Released && ViewShown(m) && TouchRoute.IsWindow(m.TouchLayer)).Select(m => $"{m.Host?.Controller?.TypeName} {m.TouchLayer}");

    /// <summary>A skill goes from its window to a round button by finger: to one the window leaves free, and, with the window moved
    /// aside by its title, to one it lay on. The original bar shows for its slots where it reaches no skill button.</summary>
    IEnumerable<int> Assign(string hand)
    {
        Call("ToggleSkillBook");
        yield return Settle(1500);
        var info = (MainPlayerInfoController)Get("playerInfo");
        if (Get("skillBookMovie") is not MovieDialog { Released: false } book) { Check(false, "no skill window"); yield break; }
        var bar = (AsDisplayObject)info.SkillBar;
        var at = OnScreen((MovieDialog)Get("playerInfoMovie"), bar);
        var under = Skills().Where(b => Meets(at, Middle(b), layout.Radius(b))).ToList();
        Say($"{(layout.Mirrored ? "left" : "right")}-handed: with the skill window the original bar at {at} {(bar.EffectivelyVisible ? "shows" : "stays away")}, it reaches {List(under)}");
        Check(bar.EffectivelyVisible == (under.Count == 0), $"the original bar {(bar.EffectivelyVisible ? "shows over" : "is away and reaches")} {List(under)}");
        foreach (var b in Skills()) Check(layout.Shown(b), $"with the skill window {b} is not there for a skill");
        Check(Strength == 1f, $"with the skill window the skills show with {Strength:0.00}");

        var covered = Skills().Where(b => Covers(book, b)).ToList();
        var free = Skills().Except(covered).ToList();
        Say($"the skill window lies on {List(covered)}, free are {List(free)}");
        Check(free.Count > 0, "the skill window leaves no round button free");
        if (free.Count > 0) foreach (int w in DropOn(book, free.Contains(TouchButton.Slot3) ? TouchButton.Slot3 : free[0], "compact-assign" + hand)) yield return w;

        // without a server's answer that slot, and the one the skill came from, go back to what they were
        yield return Settle(QuickSlotPrediction.TimeoutMs + 500);
        foreach (var b in free.Where(b => info.ShownEntry(layout.SlotOf((int)b, Reader.Page)) is { } e && (e.SkillId != 0 || e.ItemId != 0)).Take(1))
            foreach (int w in TakeOff(info, b, hand)) yield return w;

        // the window by its title, away from the skills
        var box = OnScreen(book, (AsDisplayObject)book.Host.Entity);
        float away = (layout.Mirrored ? 1f : -1f) * GetViewport().GetVisibleRect().Size.X * .2f;
        Vector2 moved = default;
        for (float y = 12f; y <= 60f && Mathf.Abs(moved.X) < 1f; y += 8f)
        {
            var title = new Vector2(box.GetCenter().X, box.Position.Y + y * Scale(book));
            if (!book.View.HitsShapesAt(title)) continue;
            Finger(0, title, true);
            yield return 2;
            for (int i = 1; i <= 4; i++) { Drag(0, title + new Vector2(away * i / 4f, 0f)); yield return 2; }
            Finger(0, title + new Vector2(away, 0f), false);
            yield return 3;
            moved = OnScreen(book, (AsDisplayObject)book.Host.Entity).Position - box.Position;
        }
        var still = Skills().Where(b => Covers(book, b)).ToList();
        Say($"a finger on its title moves the skill window by {moved.X:0},{moved.Y:0} of {away:0}; it lies on {List(still)} then");
        Check(moved.X / away > .5f, $"a finger on its title moves the skill window by {moved.X:0} of {away:0}");      // it stops at the screen's edge
        Shot("compact-window-moved" + hand);
        yield return 1;
        foreach (var b in covered.Except(still).Take(1)) foreach (int w in DropOn(book, b, "compact-assign-moved" + hand)) yield return w;
        if (Get("skillBookMovie") is MovieDialog { Released: false }) Call("ToggleSkillBook");
        yield return Settle(300);
        Check(!bar.EffectivelyVisible, "the original bar stays after the skill window");
    }

    /// <summary>What wants a look in the folded menu puts the mark on its icon, and takes it off again.</summary>
    IEnumerable<int> MenuMark()
    {
        var corner = (TouchCorner)Get("touchCorner");
        var signs = (HashSet<int>)typeof(GameMenuController).GetField("signs", Private)!.GetValue(Get("gameMenu"));
        int[] had = signs.ToArray();
        signs.Clear();
        yield return 3;
        var box = (Rect2I)(corner.GetNode<Node2D>("Menu").GetGlobalTransformWithCanvas() * corner.MarkBox).Abs();
        Check(box.Size is { X: > 12, Y: > 12 } && touchMenuBox().Grow(4f).Encloses(box), $"the menu's mark is at {box}, its icon at {touchMenuBox()}");
        if (box.Size.X > 0)
        {
            Image Grab() { using var all = GetViewport().GetTexture().GetImage(); return all.GetRegion(box); }
            using var without = Grab();
            signs.Add(8);
            yield return 3;
            using var with = Grab();
            int red = 0, n = box.Size.X * box.Size.Y;
            for (int y = 0; y < box.Size.Y; y++)
                for (int x = 0; x < box.Size.X; x++)
                    if (with.GetPixel(x, y) is var c && c.R > c.B + .15f && c != without.GetPixel(x, y)) red++;
            GD.Print($"touch hud: the menu's mark at {box}, {100 * red / n} % of it red");
            Check(red > n / 3, $"{red} of the {n} pixels of the menu's mark are red");
            Shot("compact-mark");
        }
        signs.Clear();
        signs.UnionWith(had);
        yield return 3;
        Rect2 touchMenuBox() => (Rect2)Get("touchMenuBox");
    }

    /// <summary>A skill dragged off its round button empties its slot, wherever beside the buttons it is let go (here on the window); one
    /// that is brought back stays.</summary>
    IEnumerable<int> TakeOff(MainPlayerInfoController info, TouchButton b, string hand)
    {
        var model = (UiModel)Get("hudModel");
        int slot = layout.SlotOf((int)b, Reader.Page);
        var fields = (QuickSlotEntry[])typeof(MainPlayerInfoController).GetField("slotFields", Private)!.GetValue(info)!;
        var (had, was) = (model.ServerKeys, info.ShownEntry(slot));
        if (had == null)
        {
            // the key table of the slots as they are, as the server sends it
            var keys = new ServerKeyTable();
            var entries = Enumerable.Range(0, TouchLayout.Slots).Select(i => (i, info.ShownEntry(i))).ToList();
            keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(0, true, null, 0, null)));
            keys.Apply(new Maple2.PacketLib.Tools.ByteReader(ServerKeyTable.Write(7, false, null, 0, new IReadOnlyList<(int, QuickSlotEntry)>[] { entries })));
            model.ServerKeys = keys;
        }
        var beside = new Vector2(layout.Width * .5f, layout.Height * .5f);
        Forget();
        foreach (bool back in new[] { true, false })
        {
            Finger(0, Middle(b), true);
            yield return 2;
            for (int i = 1; i <= 4; i++) { Drag(0, Middle(b).Lerp(beside, i / 4f)); yield return 2; }
            yield return Settle(300);
            Drag(0, beside);
            yield return 1;
            Check(Reader.TakenSlot == slot && Reader.TakenOff, $"a finger from {b} to {beside} carries slot {Reader.TakenSlot + 1}, not {slot + 1}, off {Reader.TakenOff}");
            Shot("compact-take-off" + hand);
            yield return 1;
            if (back) { Drag(0, Middle(b)); yield return 2; }
            Finger(0, back ? Middle(b) : beside, false);
            yield return 3;
            var now = info.ShownEntry(slot);
            Check(back ? now.Equals(was) : now is { SkillId: 0, ItemId: 0 }, $"{(back ? "brought back" : "let go beside the buttons")}, slot {slot + 1} has {now}, before {was}");
        }
        Check(UsedSlot < 0, $"taking a skill out uses slot {UsedSlot + 1}");
        Say($"{b} dragged to {beside} empties slot {slot + 1} of {was}");
        (model.ServerKeys, fields[slot]) = (had, was);
        yield return Settle(300);
    }

    static IEnumerable<TouchButton> Skills()
    {
        for (var b = TouchButton.Slot1; b <= TouchButton.Slot6; b++) yield return b;
    }
    static string List(List<TouchButton> l) => l.Count == 0 ? "no button" : string.Join(" ", l);
    static float Scale(MovieDialog m) => m.View.GetGlobalTransformWithCanvas().Scale.Y;
    Vector2 Middle(TouchButton b) => new(layout.X(b), layout.Y(b));
    /// <summary>A window lies on a round button, on its middle or a part of its rim.</summary>
    bool Covers(MovieDialog m, TouchButton b) => m.View.HitsShapesAt(Middle(b))
        || Enumerable.Range(0, 8).Any(i => m.View.HitsShapesAt(Middle(b) + Vector2.FromAngle(Mathf.Tau * i / 8f) * layout.Radius(b)));

    /// <summary>The first icon of the skill window that can be dragged goes to a round button.</summary>
    IEnumerable<int> DropOn(MovieDialog book, TouchButton b, string shot)
    {
        string Dragged() => (string)typeof(UiStage).GetField("dragBindId", Private)!.GetValue(hud.UiStage);
        var window = OnScreen(book, (AsDisplayObject)book.Host.Entity);
        string from = null, onto = null;
        var drop = hud.UiStage.OutsideSlot;
        for (int i = 0; i < 160 && string.IsNullOrEmpty(from); i++)
        {
            var at = window.Position + window.Size * new Vector2((i % 16 + .5f) / 16f, .1f + i / 16 * .08f);
            if (!book.View.HitsShapesAt(at)) continue;
            Finger(0, at, true);
            yield return 2;
            Drag(0, at + new Vector2(0f, 4f * layout.PxPerMm));
            yield return 2;
            from = Dragged();
            if (!string.IsNullOrEmpty(from))
            {
                Drag(0, Middle(b));
                yield return 3;
                Shot(shot);
                yield return 1;
                hud.UiStage.OutsideSlot = () => onto = drop();
                Finger(0, Middle(b), false);
                yield return 3;
                hud.UiStage.OutsideSlot = drop;
            }
            else Finger(0, at + new Vector2(0f, 4f * layout.PxPerMm), false);
            yield return 1;
        }
        Say($"a drag of {from} to {b} ends on {onto}");
        Check(onto == MainPlayerInfoController.SlotNameOf(layout.SlotOf((int)b, Reader.Page)), $"a skill dropped on {b} goes to {onto ?? "no slot"}, from {from ?? "no icon"}");
    }

    /// <summary>A flick along the arc from a place, up over the thumb.</summary>
    IEnumerable<int> TurnPage()
    {
        var from = new Vector2(layout.X(TouchButton.Slot4), layout.Y(TouchButton.Slot4));
        var away = (from - new Vector2(layout.PivotPxX, layout.PivotPxY)).Normalized();
        var along = (layout.Mirrored ? new Vector2(away.Y, -away.X) : new Vector2(-away.Y, away.X)) * 8f * layout.PxPerMm;
        Finger(0, from, true);
        yield return 1;
        Drag(0, from + along);      // within the frames that never count as a hold, however slow the run is
        Finger(0, from + along, false);
        yield return 3;
    }

    // ---- what is checked in every state ----

    /// <summary>The own pieces and the parts' boxes against each other and the round buttons; the touch areas' sizes and places.</summary>
    void CheckCompact(string when)
    {
        CheckClear(when);
        var insets = (Vector4)Get("touchInsets");
        float finger = LeastTouchMm * layout.PxPerMm - 1f, width = layout.Width;
        var boxes = new List<(string Name, Rect2 Box, bool Touch, bool Corner)>();
        void Add(string name, Rect2 r, bool touch = false, bool corner = false) { if (r.Size.X > 0f && r.Size.Y > 0f) boxes.Add((name, r, touch, corner)); }
        foreach (var p in Parts)
            if (p is not (TouchHudPart.MenuIcons or TouchHudPart.Minimap or TouchHudPart.Buffs or TouchHudPart.Debuffs)
                && (p != TouchHudPart.BossBar || hud.TargetBar is { BossBarShown: true }) && ViewShown(PartMovie(p))
                && PartMovie(p).Host.Entity is AsDisplayObject { EffectivelyVisible: true }) Add(p.ToString(), PlaceBox(p));
        Add("Buffs", PlaceBox(TouchHudPart.Buffs), Open != "Buffs");
        if (Open == "Map") Add("Map", OnScreen((MovieDialog)Get("minimap"), (AsDisplayObject)((MovieDialog)Get("minimap")).Host.Entity), true);
        else Add("Map", PlaceBox(TouchHudPart.Minimap), true, true);
        if (Get("compactOn") is true) foreach (var (name, r) in PanelBoxes()) Add("Panel " + name, r);
        Add("Menu", MenuBox, true, true);
        Add("Help", HelpBox, true);
        if (Open == "Menu")
        {
            int n = 0;
            foreach (var i in (System.Collections.IList)Get("touchNudges"))
                if (i.GetType().GetField("Cell")!.GetValue(i) is Rect2 { Size.X: > 0f } cell && ((AsDisplayObject)i.GetType().GetField("Object")!.GetValue(i))!.EffectivelyVisible)
                    Add($"Icon{++n}", cell, true, true);
            Check(n >= 6, $"{when}: only {n} icons in the menu");
        }
        foreach (var (name, r, touch, corner) in boxes)
        {
            Say($"box {when} {name} {r.Position.X:0.0} {r.Position.Y:0.0} {r.Size.X:0.0} {r.Size.Y:0.0}{(touch ? " touch" : "")}");
            Check(r.Position.X >= -1f && r.Position.Y >= -1f && r.End.X <= width + 1f && r.End.Y <= layout.Height + 1f, $"{when}: {name} leaves the window: {r}");
            // the camera is at half height: what stands in a corner is beside it
            if (name == "Notice") Check(insets.X <= 0f || r.End.Y <= (layout.Height - insets.X) * .5f || r.Position.Y >= (layout.Height + insets.X) * .5f, $"{when}: {name} lies on the camera: {r}");
            else if (!corner) Check(r.Position.X >= insets.X - 1f && r.End.X <= width - insets.Z + 1f, $"{when}: {name} is outside the safe area: {r}");
            if (touch) Check(Mathf.Min(r.Size.X, r.Size.Y) >= finger, $"{when}: {name} takes a finger on {r.Size.X / layout.PxPerMm:0.0} x {r.Size.Y / layout.PxPerMm:0.0} mm only");
            for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                if (layout.Radius(b) > 0f) Check(!Meets(r, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b) - 1f), $"{when}: {name} lies under {b}");
        }
        for (int i = 0; i < boxes.Count; i++)
            for (int k = i + 1; k < boxes.Count; k++)
                if (boxes[i].Box.Intersection(boxes[k].Box) is { Size: { X: > 1f, Y: > 1f } } on) Check(false, $"{when}: {boxes[i].Name} and {boxes[k].Name} share {on}");
        for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
            if (layout.Radius(b) is > 0f and var r)
            {
                Say($"box {when} {b} {layout.X(b) - r:0.0} {layout.Y(b) - r:0.0} {2f * r:0.0} {2f * r:0.0} touch{(layout.Shown(b) ? "" : " hidden")}");
                Check(2f * r >= finger, $"{when}: {b} is {2f * r / layout.PxPerMm:0.0} mm wide only");
                Check(layout.X(b) - r >= insets.X && layout.X(b) + r <= width - insets.Z, $"{when}: {b} is outside the safe area");
            }
    }

    /// <summary>What the menu folds away, by its movie.</summary>
    IEnumerable<MovieDialog> InMenu() => new[] { "gameMenuMovie", "upperHud", "notice" }.Select(f => Get(f) as MovieDialog).Where(m => m is { Released: false });

    void MakeBoss()
    {
        if (Boss != 0) SpawnBoss();
        var bar = hud.TargetBar.Track(77001);
        (bar.IsNpc, bar.NpcClass, bar.Tag4, bar.IsBoss) = (true, 4, true, true);
        (bar.Hp, bar.MaxHp, bar.PrevHp, bar.Name, bar.Level, bar.Race) = (7_400_000, 12_000_000, 12_000_000, "Boss", 60, 2);
        hud.TargetBar.Hit(bar, hud.TargetBar.LocalTargetId);
    }

    void SpawnBoss()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var table = new Ms2.Formats.World.NpcTable(packs);
        Check(table.Find(Boss) is { IsBoss: true }, $"npc {Boss} is no boss of this data");
        var player = (Player)Get("touchPlayer");
        var ahead = player.GlobalPosition - GetViewport().GetCamera3D().GlobalPosition;
        ahead.Y = 0f;
        ahead = ahead.Normalized();
        var spot = player.GlobalPosition + ahead * 420f + ahead.Cross(Vector3.Up) * 160f;
        var holder = new Node3D { Name = "Boss" };
        player.GetParent().AddChild(holder);
        npcs = new NpcLayer(packs, new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs), table, holder) { TargetBar = () => hud.TargetBar };
        var n = new Ms2.Net.Packets.FieldAddNpc { ObjectId = 77001, NpcId = Boss, Position = new System.Numerics.Vector3(spot.X, -spot.Z, spot.Y),
            Rotation = new System.Numerics.Vector3(0f, 0f, Mathf.RadToDeg(MathF.Atan2(-ahead.X, -ahead.Z))) };
        (n.Stats[0].Health, n.Stats[1].Health, n.Stats[2].Health) = (12_000_000, 12_000_000, 7_400_000);
        npcs.Add(new Ms2.Net.Replay.NpcAddedEvent(0, n));
    }

    void SetOpen(string what) => Call("SetTouchOpen", Enum.Parse(Get("touchOpen").GetType(), what));

    /// <summary>The places alone, with a fight's HUD: each hand with the menu in either corner, with everything closed and each thing open.</summary>
    IEnumerator<int> CompactPlaces()
    {
        Settings.TouchMode = TouchOptions.Mode.On;
        Settings.SaveTouchHelpRead();
        Buffs(9, 3);
        MakeBoss();
        for (int i = 1; i <= 12; i++) HudScene.ChatLog.AddSystemLine($"Line {i} of the chat log, long enough to fill a row of the window", 0);
        yield return Settle();
        Cast();
        foreach (bool left in new[] { false, true })
            foreach (var side in Enum.GetValues<TouchOptions.MenuSide>())
            {
                (Settings.TouchLeftHanded, Settings.TouchMenuSide) = (left, side);
                foreach (string open in new[] { "None", "Menu", "Map", "Buffs" })
                {
                    yield return 6;
                    SetOpen(open);
                    yield return Settle(1700);
                    string when = $"{(left ? "left" : "right")}-{side}-{open}".ToLowerInvariant();
                    CheckCompact(when);
                    Shot("places-" + when);
                    yield return 1;
                    if (open != "None") continue;
                    Cast();     // the last one may be over
                    // a combo beside the cast bar, the boss bar and the buttons
                    for (int i = 0; i < 34; i++) hud.KillCount.OnNpcKilled(true, 1, 0, false, 10, 10);
                    yield return Settle(900);
                    Check(ViewShown(PartMovie(TouchHudPart.KillCount)) && PartMovie(TouchHudPart.KillCount).Host.Entity is AsDisplayObject { EffectivelyVisible: true }
                        && ViewShown(PartMovie(TouchHudPart.CastBar)), $"{when}: the kill counter or the cast bar does not show");
                    CheckCompact(when + "-kills");
                    Shot("places-" + when + "-kills");
                    yield return Settle(6000);
                }
                SetOpen("None");
            }
    }

    /// <summary>A fight comes and goes: the chat and the tracker are where they were before it, the group chat shows, and none is ever on the player's character.</summary>
    IEnumerator<int> CompactAfter()
    {
        for (int i = 1; i <= 12; i++) HudScene.ChatLog.AddSystemLine($"Line {i} of the chat log, long enough to fill a row of the window", 0);
        Settings.SaveTouchHelpRead();
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle(4500);
        var info = (MainPlayerInfoController)Get("playerInfo");
        var effects = info.Effects;
        TouchHudPart[] held = { TouchHudPart.Chat, TouchHudPart.Quests, TouchHudPart.GroupChat };
        var before = held.Select(PlaceBox).ToArray();
        var steps = new (string Name, Action Go)[]
        {
            ("before", () => { }), ("buffs", () => Buffs(9, 3)), ("boss", MakeBoss), ("the stance", () => ((Player)Get("touchPlayer")).SetBattleStance(true, 9999f)), ("cast", Cast),
            ("all buffs", () => SetOpen("Buffs")), ("few buffs", () => SetOpen("None")),
            ("cast over", () => { if (Get("castingBar") is MovieDialog { Host.Controller: CastingBarController c }) c.RestartCasting(this, new CastingParam { Duration = 1200, ShowTime = true, Text = "Casting" }); }),
            ("no buffs", () => effects.Clear()), ("no stance", () => ((Player)Get("touchPlayer")).SetBattleStance(false)), ("no boss", () => hud.TargetBar.Untrack(77001)),
            ("menu", () => SetOpen("Menu")), ("no menu", () => SetOpen("None")),
            ("skill window", () => Call("ToggleSkillBook")), ("no skill window", () => Call("ToggleSkillBook")),
        };
        var player = new Rect2(layout.Width * .5f - 40f, layout.Height * .5f - 60f, 80f, 120f);
        double least = 1e9, tallest = 0, low = 1e9, high = 0;
        foreach (var (name, go) in steps)
        {
            go();
            for (int i = 0; i < 26; i++)
            {
                yield return Settle(100);
                if (PartMovie(TouchHudPart.CastBar) is { Host.Entity: AsContainer e }) (least, tallest) = (Math.Min(least, e.VisibleBounds().H), Math.Max(tallest, e.VisibleBounds().H));
                if (info.Host.Child("m_playerInfo") is AsContainer g) (low, high) = (Math.Min(low, g.VisibleBounds().H), Math.Max(high, g.VisibleBounds().H));
            }
            foreach (var p in held.Append(TouchHudPart.CastBar).Append(TouchHudPart.StatBar))
                Say($"after {name}: {p} {Places.X(p):0.0} {Places.Y(p):0.0} {Places.Width(p):0.0} {Places.Height(p):0.0} place {Places.HasPlace(p)}{(ViewShown(PartMovie(p)) ? "" : " away")}");
            foreach (var p in held)
                Check(!ViewShown(PartMovie(p)) || !PlaceBox(p).Intersects(player), $"after {name} the {p} is on the player's character");
        }
        // a part that had to go to another place stays there as long as it is free, so the group chat's tab moves once and not in each fight
        Check(ViewShown(PartMovie(TouchHudPart.GroupChat)) && Places.HasPlace(TouchHudPart.GroupChat), "after the fight the group chat has no place");
        for (int i = 0; i < 2; i++)
            Check(PlaceBox(held[i]).Position.DistanceTo(before[i].Position) < 2f, $"after the fight the {held[i]} is at {PlaceBox(held[i])}, before it at {before[i]}");
        Say($"the cast bar's movie was {least:0.0} to {tallest:0.0} high, the globe {low:0.0} to {high:0.0}");
        Shot("compact-after");
        yield return 1;
    }

    /// <summary>What a field brings for a while, at its own place: the stance gauge, the timers, the scores, the list of kills, the dances
    /// of the minigame and the duel's bars. None of it lies under a button or on a piece of the compact controls.</summary>
    IEnumerator<int> CompactGuests()
    {
        Settings.TouchMode = TouchOptions.Mode.On;
        Settings.SaveTouchHelpRead();
        Buffs(9, 3);
        yield return Settle();
        var model = (UiModel)Get("hudModel");
        var root = (Control)Get("uiRoot");
        var timer = new TimerDialogController();
        timer.SetTime(0, 90_000, 0);
        var gauge = new TimerGaugeDialogController();
        gauge.SetTime(0, 90_000, 0);
        var score = new DarkStreamScoreDialogController();
        var kills = new SurvivalKillLogDialogController(null) { MyName = () => "Player" };
        var dance = new MicroGameCoupleDanceController();
        var duel = new NpcDuelHpBarController();
        var guests = new List<(string Name, MovieDialog Movie, Action Go)>
        {
            ("Stance", Get("stanceBar") as MovieDialog, () => hud.StanceBar?.StartStance(60_000, 60_000)),
        };
        foreach (var (c, go) in new (UiController, Action)[] { (timer, null), (gauge, null), (score, () => { score.SetAlign(6); score.SetCur(1200); }),
                     (kills, () => { kills.OnGameStart(); for (int i = 0; i < 5; i++) kills.AddKill("Attacker", "Defender"); }),
                     (dance, () => dance.Show(1, 20)), (duel, () => duel.StartDuelBar(77001, 60_000, 3)) })
        {
            if (((UiAssets)Get("assets")).Movies.Movie(c.Movie) == null) { Say($"no {c.Movie} in this data"); continue; }
            var m = new MovieDialog((UiAssets)Get("assets"), c, model, ScreenMode.PixelSize(GetWindow()));
            root.AddChild(m);
            guests.Add((c.TypeName, m, go));
        }
        yield return Settle(300);
        foreach (var g in guests) g.Go?.Invoke();
        yield return Settle(900);
        foreach (bool left in new[] { false, true })
        {
            Settings.TouchLeftHanded = left;
            // the survival round has none of the others beside it; its list and the duel's bars are parts the places know
            foreach (bool survival in new[] { false, true })
            {
            foreach (var g in guests) if (g.Movie != null) g.Movie.Folded = survival != (g.Name == kills.TypeName);
            typeof(HudScene).GetField("survivalKillLogMovie", Private)!.SetValue(hud, survival ? guests.Find(g => g.Name == kills.TypeName).Movie : null);
            typeof(HudScene).GetField("duelBarMovie", Private)!.SetValue(hud, survival ? null : guests.Find(g => g.Name == duel.TypeName).Movie);
            yield return Settle(1700);
            var own = new List<(string Name, Rect2 Box)> { ("the menu", MenuBox) };
            foreach (var p in new[] { TouchHudPart.Minimap, TouchHudPart.Buffs, TouchHudPart.StatBar, TouchHudPart.Party, TouchHudPart.Quests, TouchHudPart.Chat, TouchHudPart.GroupChat }) if (ViewShown(PartMovie(p))) own.Add((p.ToString(), PlaceBox(p)));
            foreach (var (name, m, _) in guests)
            {
                if (survival != (name == kills.TypeName)) continue;
                if (m == null || !ViewShown(m) || m.Host.Entity is not AsDisplayObject { EffectivelyVisible: true } e || OnScreen(m, e) is not { Size.X: > 0f } r) { Say($"guest {name} shows nothing"); continue; }
                string on = string.Join(", ", own.Where(o => o.Box.Intersects(r)).Select(o => o.Name)
                    .Concat(Enumerable.Range((int)TouchButton.Slot1, TouchButton.Cancel - TouchButton.Slot1).Select(b => (TouchButton)b)
                        .Where(b => layout.Radius(b) > 0f && Meets(r, new Vector2(layout.X(b), layout.Y(b)), layout.Radius(b))).Select(b => b.ToString())));
                // the score lies on the minimap in the original too, and the couple dance is a game of its own beside the character
                Check(on == "" || (name, on) is ("DarkStreamScoreDialog", "Minimap") or ("MicroGameCoupleDance", "Chat"), $"guest {name} {(left ? "left" : "right")} lies on {on}");
                Say($"guest {name} {(left ? "left" : "right")} {r.Position.X:0} {r.Position.Y:0} {r.Size.X:0} {r.Size.Y:0}: {(on == "" ? "clear" : on)}");
            }
            Shot("guests-" + (left ? "left" : "right") + (survival ? "-survival" : ""));
            yield return 1;
            }
        }
    }

    IEnumerator<int> Compact()
    {
        Settings.TouchHelpRead = false;
        for (int i = 1; i <= 12; i++) HudScene.ChatLog.AddSystemLine($"Line {i} of the chat log, long enough to fill a row of the window", 0);
        string home = HomeText();
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        Check((bool)Get("touchUp") && layout.IsCompact, "a phone's window does not bring the compact controls up by itself");
        if (!layout.IsCompact) yield break;

        // the help: until it is tapped away
        yield return Settle(1700);      // the party's rows come after the first placing
        Check(HelpBox.Size.X > 0f && !Settings.TouchHelpRead, $"no help the first time: {string.Join(", ", Windows())} up, {Open}, read {Settings.TouchHelpRead}, stance {((Player)Get("touchPlayer")).InBattle}, box {HelpBox}");
        CheckCompact("help");
        Shot("compact-help");
        yield return 1;
        if (Get("phoneChat") is PhoneChat chat)
        {
            chat.Open();
            yield return Settle(400);
            Check(chat.IsOpen && HelpBox.Size.X <= 0f, $"the help at {HelpBox} lies over the open chat");
            chat.Close();
            yield return Settle(400);
            Check(HelpBox.Size.X > 0f && !Settings.TouchHelpRead, "the help is not back after the chat");
        }
        else Check(false, "the chat has no phone form");
        foreach (int w in Tap(HelpBox.GetCenter())) yield return w;
        yield return Settle(300);
        Check(HelpBox.Size.X <= 0f && Settings.TouchHelpRead, "a tap does not close the help");

        // the town: 3 s after the start the skills go faint
        yield return Settle(4200);
        Check(Mathf.IsEqualApprox(Strength, TouchFade.Least), $"outside a fight the skills show with {Strength:0.00}");
        foreach (var m in InMenu()) Check(!ViewShown(m), $"{m.Host.Controller.TypeName} shows with the menu closed");
        CheckCompact("town");
        Shot("compact-town");
        yield return 1;

        // the menu: a tap opens it, the icon, the world and a window close it
        foreach (int w in Tap(MenuBox.GetCenter())) yield return w;
        yield return Settle();
        Check(Open == "Menu", "a tap on the icon opens no menu");
        foreach (var m in InMenu()) Check(ViewShown(m), $"{m.Host.Controller.TypeName} stays away with the menu open");
        CheckCompact("menu");
        Shot("compact-menu");
        yield return 1;
        foreach (int w in Tap(MenuBox.GetCenter())) yield return w;
        Check(Open == "None", "a second tap on the icon does not close the menu");
        var free = new Vector2(layout.Width * .5f, layout.Height * .42f);
        foreach (int w in Tap(MenuBox.GetCenter())) yield return w;
        foreach (int w in Tap(free, 1)) yield return w;
        Check(Open == "None", "a tap into the world does not close the menu");
        foreach (int w in Tap(MenuBox.GetCenter())) yield return w;
        Call("ToggleInventory");
        yield return 6;
        Check(Open == "None", "a window that opens does not close the menu");
        Call("ToggleInventory");
        yield return Settle(600);
        // a drag that starts on the icon is the stick's or nothing's, and opens nothing
        Finger(0, MenuBox.GetCenter(), true);
        yield return 2;
        Drag(0, MenuBox.GetCenter() + new Vector2(0f, -9f * layout.PxPerMm));
        yield return 2;
        Finger(0, MenuBox.GetCenter() + new Vector2(0f, -9f * layout.PxPerMm), false);
        yield return 3;
        Check(Open == "None", "a drag from the icon opens the menu");

        // the map
        if (((MinimapController)Get("minimapSide")).Native is { } map)
        {
            var small = PlaceBox(TouchHudPart.Minimap);
            foreach (int w in Tap(small.GetCenter())) yield return w;
            yield return Settle();
            Check(Open == "Map" && map.Large && map.Width > 1.5 * small.Size.X / Mathf.Abs(((MovieDialog)Get("minimap")).View.GetGlobalTransformWithCanvas().Scale.X), $"a tap on the small map opens no large one: {Open}, {map.Width:0}");
            CheckCompact("map");
            Shot("compact-map");
            yield return 1;
            foreach (int w in Tap(OnScreen((MovieDialog)Get("minimap"), (AsDisplayObject)((MovieDialog)Get("minimap")).Host.Entity).GetCenter())) yield return w;
            yield return Settle();
            Check(Open == "None" && !map.Large && PlaceBox(TouchHudPart.Minimap) == small, "a tap on the large map does not bring the small one back to its place");
        }
        else Say("no native map");
        if (((MinimapController)Get("minimapSide")).Native is { } own)
        {
            // the large map's button closes it; a minimap the player has minimized is that again without the controls
            Call("SetTouchOpen", Enum.Parse(Get("touchOpen").GetType(), "Map"));
            yield return Settle(300);
            own.Press(NativeMinimap.MinMax);
            yield return 3;
            Check(Open == "None" && !own.Large && !own.Minimized, $"the large map's button does not close it: {Open}");
        }

        // with one item only, the button is that item's, whichever of the two it is
        var items = ((TouchView)Get("touchView")).ItemSlot;
        int only = items[0], set1 = Settings.TouchItem(0);
        Settings.SetTouchItem(0, TouchOptions.ItemOff);
        yield return Settle(600);
        Check(only >= 0 && items[0] == only && items[1] < 0 && layout.Shown(TouchButton.Item1), $"the first item off: the button has slots {items[0] + 1} and {items[1] + 1}, not {only + 1} alone, shown {layout.Shown(TouchButton.Item1)}");
        Settings.SetTouchItem(0, set1);

        // the controls made anew have the strength of before
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle(600);
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle(4200);
        for (int i = 0; i < 8 && !Mathf.IsEqualApprox(Strength, TouchFade.Least); i++) yield return Settle(1000);
        Check(layout.IsCompact && Mathf.IsEqualApprox(Strength, TouchFade.Least), $"off and on again the skills show with {Strength:0.00}");
        // a hit and little health bring them back without a battle stance
        var state = ((UiModel)Get("hudModel")).Player;
        long health = state.HpCur;
        state.HpCur = health - 1;
        yield return 3;
        Check(Strength == 1f, $"after a hit the skills show with {Strength:0.00}");
        for (int i = 0; i < 8 && !Mathf.IsEqualApprox(Strength, TouchFade.Least); i++) yield return Settle(1000);
        Check(Mathf.IsEqualApprox(Strength, TouchFade.Least), "3 s after the hit the skills are not faint");
        ((DamageEffect)Get("damageEffect")).Hp(state.HpMax / 10, state.HpMax);
        yield return 3;
        Check(Strength == 1f, $"with little health the skills show with {Strength:0.00}");
        yield return Settle(6000);
        Check(Strength == 1f, "with little health the skills fade");
        ((DamageEffect)Get("damageEffect")).Hp(health, state.HpMax);
        state.HpCur = health;

        foreach (bool left in new[] { true, false })
        {
            Settings.TouchLeftHanded = left;
            yield return Settle();
            foreach (int w in Assign(left ? "-left" : "")) yield return w;
            yield return Settle(600);
        }
        yield return Settle(600);

        foreach (int w in MenuMark()) yield return w;

        // the fight
        Buffs(9, 3);
        MakeBoss();
        ((Player)Get("touchPlayer")).SetBattleStance(true, 9999f);
        yield return Settle();
        Cast();
        yield return 60;
        Check(Strength == 1f, $"in a fight the skills show with {Strength:0.00}");
        var effects = ((MainPlayerInfoController)Get("playerInfo")).Effects;
        Check(effects.Active >= 12 && effects.BuffOverflow == effects.Active - 5, $"{effects.Active} buffs, {effects.BuffOverflow} in the count");
        CheckCompact("fight");
        Shot("compact-fight");
        yield return 1;

        // a skill of each page
        for (int page = 0; page < layout.PageCount; page++)
        {
            Check(Reader.Page == page, $"page {Reader.Page + 1} shows, not {page + 1}");
            int place = page * 2 % layout.PagePlaces;
            while (layout.SlotOf(place, page) < 0) place--;
            var at = new Vector2(layout.X((TouchButton)place), layout.Y((TouchButton)place));
            Forget();
            foreach (int w in Tap(at)) yield return w;
            Check(UsedSlot == layout.SlotOf(place, page), $"a tap on place {place + 1} of page {page + 1} used slot {UsedSlot + 1}, not {layout.SlotOf(place, page) + 1}");
            yield return Settle(1500);
            Shot($"compact-page{page + 1}");
            yield return 1;
            foreach (int w in TurnPage()) yield return w;
            yield return Settle(500);
        }
        Check(Reader.Page == 0, "the pages do not go round");

        // the item button held is the second item
        Forget();
        int second = ((TouchView)Get("touchView")).ItemSlot[1];
        Check(second >= 0, "no second item on the bars");
        var item = new Vector2(layout.X(TouchButton.Item1), layout.Y(TouchButton.Item1));
        Finger(0, item, true);
        yield return 1;
        yield return Settle((int)TouchReader.LongMs + 300);
        Check(UsedSlot == second, $"the item button held used slot {UsedSlot + 1}, not {second + 1}");
        Forget();
        Finger(0, item, false);
        yield return 3;
        Check(UsedSlot < 0, "the finger off the item button uses an item more");

        // all buffs
        foreach (int w in Tap(PlaceBox(TouchHudPart.StatBar).GetCenter())) yield return w;
        yield return Settle();
        Check(Open == "Buffs" && effects.BuffOverflow == 0, $"a tap on the health globe shows not every buff: {Open}, {effects.BuffOverflow} left");
        CheckCompact("buffs");
        Shot("compact-buffs");
        yield return 1;
        foreach (int w in Tap(PlaceBox(TouchHudPart.StatBar).GetCenter())) yield return w;
        yield return Settle();
        Check(Open == "None" && effects.BuffOverflow == effects.Active - 5, "a second tap on the health globe does not put them away");

        long idle = Measure(2000);
        Check(idle == 0, $"idle, 2000 ticks allocate {idle} B");

        // the last buff ends while all show: nothing is open any more
        SetOpen("Buffs");
        yield return 3;
        effects.Clear();
        yield return 3;
        Check(Open == "None", "without a buff the open buffs stay open");

        // the fight ends: the skills fade, a touch on a faint one counts at once
        hud.TargetBar.Untrack(77001);
        ((Player)Get("touchPlayer")).SetBattleStance(false);
        yield return Settle(1500);
        Check(Strength == 1f, "the skills fade too soon after the fight");
        for (int i = 0; i < 8 && !Mathf.IsEqualApprox(Strength, TouchFade.Least); i++) yield return Settle(1000);      // counted in frames' time, which a busy machine cuts
        Check(Mathf.IsEqualApprox(Strength, TouchFade.Least), $"after the fight the skills show with {Strength:0.00}");
        Shot("compact-faded");
        yield return 1;
        Forget();
        foreach (int w in Tap(new Vector2(layout.X(TouchButton.Slot2), layout.Y(TouchButton.Slot2)))) yield return w;
        Check(UsedSlot == 1, "a tap on a faint skill does not use it");
        Settings.TouchFade = false;
        yield return 3;
        Check(Strength == 1f, "with the fade off the skills stay faint");
        Settings.TouchFade = true;

        // the full controls and back, without a restart
        var side = (MinimapController)Get("minimapSide");
        side.Native?.Show(null);
        side.Native?.SetMinimized(true);
        yield return Settle(300);
        Check(side.Native is null or { Minimized: false } && side.Minimize == side.Native is not null, "the small map does not show a minimap the player has minimized, or changes that");
        Settings.TouchCompactControls = TouchOptions.Mode.Off;
        yield return Settle(300);
        Check(side.Native is null or { Minimized: true }, "the player's minimap is not minimized any more");
        side.Native?.SetMinimized(false);
        yield return Settle(2200);
        Check(!layout.IsCompact && layout.Shown(TouchButton.Slot8) && InMenu().All(ViewShown), "the option off does not bring the full controls back");
        Shot("compact-off");
        yield return 1;
        Settings.TouchCompactControls = TouchOptions.Mode.Auto;
        yield return Settle(2500);
        Check(layout.IsCompact && !InMenu().Any(ViewShown), "the option does not bring the compact controls back");
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle(600);
        Check(InMenu().All(ViewShown), "without the controls the menu stays away");
        CheckHome(home, "without the controls");
    }
}
