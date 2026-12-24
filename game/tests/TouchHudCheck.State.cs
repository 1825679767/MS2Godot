using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ms2.Avm2;
using Ms2.Avm2.Flash;
using Ms2.Formats.Options;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary><c>--part state</c>: what a menu list or a buff's tooltip leaves behind when the HUD goes away, an option turns, the menu is
/// made new, the window changes its size or the buff ends while it is open.</summary>
public partial class TouchHudDriver
{
    (string Name, AsContainer Entry, AsContainer Button) ListEntry() => MenuEntries().First(e => Rt.ToBoolean(PartMovie(TouchHudPart.MenuIcons).Host.Get(e.Button, "dropdown")));

    int OpenLists() => MenuEntries().Count(e => PartMovie(TouchHudPart.MenuIcons).Host.GetSlot(e.Button, "_dropdownRef") is AsContainer);

    int Tips() => TooltipLayer.Instance?.Controller?.Open.Count ?? 0;

    IEnumerator<int> TapIcon(Vector2 at)
    {
        Finger(0, at, true);
        yield return 3;
        Finger(0, at, false);
        yield return Settle(700);
    }

    /// <summary>After <paramref name="change"/> and <paramref name="back"/> with a list open: a list that is gone opens with a tap and
    /// closes with the second; one that is still there closes with the first.</summary>
    IEnumerator<int> ListAfter(string what, Action change, Action back)
    {
        Check(OpenLists() == 0, $"{what}: a list is open before");
        for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        Check(OpenLists() == 1, $"{what}: a tap opens {OpenLists()} lists");
        change();
        yield return Settle();
        if (back != null)
        {
            back();
            yield return Settle();
        }
        Check((bool)Get("touchUp"), $"{what}: the controls are not up again");
        int left = OpenLists();
        Shot($"state-{what.Replace(' ', '-')}");
        yield return 1;
        for (int open = left, i = 0; i < 3 && (i < 2 || open != 0); i++)
        {
            for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
            Check(OpenLists() == 1 - open, $"{what}: {open} lists, and {OpenLists()} after a tap");
            open = OpenLists();
        }
        Say($"{what}: {left} lists left");
    }

    /// <summary>A thumb that stays on the ground beside the stick's place keeps the stick: there is no menu to open, and none is made.</summary>
    IEnumerator<int> HoldOnTheGround()
    {
        var at = new Vector2(layout.StickX, layout.StickY - 1.2f * layout.StickRadius);
        bool Held() => ((TouchReader)Get("touchReader")).StickHeld;
        Check(OwnerAt(at) == TouchOwner.Controls, $"a finger on the ground is the {OwnerAt(at)}'s");
        Check(Get("popupMenu") == null, "a menu was made before the finger");
        Finger(0, at, true);
        ulong until = Time.GetTicksMsec() + (ulong)TouchReader.FieldHoldMs + 300;
        while (Time.GetTicksMsec() < until) yield return 1;
        yield return 5;
        Check(Held(), "a thumb that stays on the ground loses the stick");
        Check(Get("popupMenu") == null, "a hold on the ground makes a menu");
        Finger(0, at, false);
        yield return 5;
        Say($"a thumb held on the ground at {at.X:0},{at.Y:0} keeps the stick");
    }

    /// <summary>A finger that stays on a character in the field opens the menu the right mouse button opens there.</summary>
    IEnumerator<int> HoldOnACharacter()
    {
        if (GetTree().GetFirstNodeInGroup(Player.Group) is not Player me || GetViewport().GetCamera3D() is not { } camera) { Check(false, "no character to hold a finger on"); yield break; }
        bool Open() => Get("popupMenu") is PopupMenuController { IsClosed: false };
        var at = camera.UnprojectPosition(me.GlobalPosition + new Vector3(0f, 60f, 0f));
        Check(OwnerAt(at) == TouchOwner.Controls, $"a finger on the character is the {OwnerAt(at)}'s");
        Check(!Open(), "a menu is open before the finger");
        Finger(0, at, true);
        yield return 2;         // fewer frames than a hold needs, however slow they are
        Finger(0, at, false);
        yield return 10;
        Check(!Open(), "a short tap on a character opens its menu");
        foreach (string fight in new[] { "beside a boss's bar", "in the battle stance" })
        {
            if (fight != "beside a boss's bar") { hud.TargetBar.Untrack(77001); me.SetBattleStance(true); }
            Finger(0, at, true);
            ulong until = Time.GetTicksMsec() + (ulong)TouchReader.FieldHoldMs + 300;
            while (Time.GetTicksMsec() < until) yield return 1;
            yield return 5;
            Check(!Open(), $"a hold {fight} opens a menu that takes the move and skill keys");
            Finger(0, at, false);
            (Get("popupMenu") as PopupMenuController)?.ClosePopup();
            yield return 10;
        }
        me.SetBattleStance(false);
        yield return 5;
        Finger(0, at, true);
        for (int i = 0; i < 240 && !Open(); i++) yield return 1;
        bool held = Open();
        Finger(0, at, false);
        yield return 10;
        Check(held, "a finger that stays on a character opens no menu");
        Check(Open(), "the menu closes as the finger lifts");
        if (PhoneWindows.Active)
        {
            var opened = (Vector2)typeof(PhoneWindows).GetField("menuAt", Private)!.GetValue(typeof(PhoneWindows).GetField("instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.GetValue(null))!;
            Check(opened.DistanceTo(at) < 1f, $"the menu of a hold at {at.X:0},{at.Y:0} opens at {opened.X:0},{opened.Y:0}");
        }
        Shot("hold-menu");
        yield return 1;
        (Get("popupMenu") as PopupMenuController)?.ClosePopup();
        MakeBoss();
        yield return 10;
        Say($"a finger held on the character at {at.X:0},{at.Y:0} opens its menu");
    }

    IEnumerator<int> State(string home)
    {
        var layers = MovieLayerHost.Layers;
        for (var each = HoldOnTheGround(); each.MoveNext();) yield return each.Current;
        for (var each = HoldOnACharacter(); each.MoveNext();) yield return each.Current;
        for (var each = BuffEnds(); each.MoveNext();) yield return each.Current;
        for (var each = ManyBuffs(); each.MoveNext();) yield return each.Current;
        // the client lays the HUD out again when its aspect limit changes: home is where that puts it
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle();
        CheckHome(home, "off at the start");
        UiScale.SetHudMaxAspect(16);
        yield return Settle();
        UiScale.SetHudMaxAspect(0);
        yield return Settle();
        home = HomeText();
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        for (var each = AspectLimit(); each.MoveNext();) yield return each.Current;
        var steps = new (string What, Action Change, Action Back)[]
        {
            ("HUD off and on", () => layers.SetHudHidden(true), () => layers.SetHudHidden(false)),
            ("menu hidden and shown", () => PartMovie(TouchHudPart.MenuIcons).View.Visible = false, () => PartMovie(TouchHudPart.MenuIcons).View.Visible = true),
            ("menu at the skills and back", () => Settings.TouchMenuSide = TouchOptions.MenuSide.Skills, () => Settings.TouchMenuSide = TouchOptions.MenuSide.Stick),
            ("left hand", () => Settings.TouchLeftHanded = true, null),
            ("right hand", () => Settings.TouchLeftHanded = false, null),
            ("option off and on", () => Settings.TouchMode = TouchOptions.Mode.Off, () => Settings.TouchMode = TouchOptions.Mode.On),
            ("menu made new", () => hud.GetType().GetField("gameMenu", Private)!.GetValue(hud)!.GetType().GetMethod("MarkDirty")!.Invoke(Get("gameMenu"), null), null),
        };
        foreach (var (what, change, back) in steps)
            for (var each = ListAfter(what, change, back); each.MoveNext();) yield return each.Current;

        // a list that the mouse opened, then a finger
        var icon = MenuMiddle(ListEntry().Button);
        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle();
        icon = MenuMiddle(ListEntry().Button);
        Input.ParseInputEvent(new InputEventMouseMotion { Position = GetViewport().GetFinalTransform() * icon, GlobalPosition = GetViewport().GetFinalTransform() * icon });
        yield return Settle(900);
        Say($"mouse at rest on the icon with the option off: {OpenLists()} lists, finger mouse {As3View.FingerMouse}");
        Check(As3View.FingerMouse == null, "a mouse alone leaves the finger's place");
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();
        int before = OpenLists();
        for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        int after = OpenLists();
        for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        Say($"a list of the mouse: {before}, after a tap {after}, after a second {OpenLists()}");
        Check(OpenLists() == (after == 0 ? 1 : 0), $"a list of the mouse: {before}, after a tap {after}, after a second {OpenLists()}");
        if (OpenLists() == 1) for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        Check(OpenLists() == 0, "a list stays open after the taps");

        for (var each = Leaves(); each.MoveNext();) yield return each.Current;
        for (var each = FirstTap(); each.MoveNext();) yield return each.Current;

        Settings.TouchMode = TouchOptions.Mode.Off;
        yield return Settle();
        CheckHome(home, "off after all that");
        Settings.TouchMode = TouchOptions.Mode.On;
        yield return Settle();

        // last: the client moves windows of its own when the window changes its size
        var size = GetTree().Root.Size;
        for (var each = ListAfter("smaller window", () => GetTree().Root.Size = size * 3 / 4, () => GetTree().Root.Size = size); each.MoveNext();) yield return each.Current;
    }

    /// <summary>What takes the controls away while a menu list is open and a finger is held on a quest: the list goes, the finger's
    /// place is not the mouse's any more once it is lifted, and a list opens and closes again afterwards.</summary>
    IEnumerator<int> Leaves()
    {
        var layers = MovieLayerHost.Layers;
        LineEdit field = null;
        var ways = new (string What, Action Away, Action Back)[]
        {
            ("HUD off", () => layers.SetHudHidden(true), () => layers.SetHudHidden(false)),
            ("cut scene", layers.EnterCutScene, layers.LeaveCutScene),
            ("screenshot scene", () => layers.EnterSubScene(SubSceneId.UiHidden), () => layers.LeaveUiHidden()),
            ("typing", () => { hud.AddChild(field = new LineEdit()); field.GrabFocus(); }, () => field.Free()),
            ("a key", () => Set("touchHidden", true), () => Set("touchHidden", false)),
        };
        foreach (var (what, away, back) in ways)
        {
            for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
            Check(OpenLists() == 1, $"{what}: a tap opens {OpenLists()} lists");
            // folded, the compact panel has its strip in place of the rows
            var rows = Rows();
            if (rows.Count == 0 && Guide.Part?.Strip is { } strip) rows.Add(QuestTouch(strip).GetCenter());
            Check(rows.Count > 0, $"{what}: neither a quest nor the strip is up");
            if (rows.Count == 0) yield break;
            var at = rows[0];
            Check(OwnerAt(at) == TouchOwner.Ui, $"{what}: a finger on a quest is {OwnerAt(at)}");
            Finger(0, at, true);
            yield return 3;
            away();
            yield return Settle();
            Check(!(bool)Get("touchUp"), $"{what}: the controls stay up");
            bool bar = ((MainPlayerInfoController)Get("playerInfo")).SkillBar is AsDisplayObject { EffectivelyVisible: true };
            if (what is "typing" or "a key") Check(bar == (what != "typing" || !layout.IsCompact), $"{what}: the bar of slots {(bar ? "comes up" : "stays away")}");
            Drag(0, at + new Vector2(3f, 2f));
            yield return 1;
            Check(As3View.FingerMouse != null, $"{what}: the held finger is no mouse");
            Finger(0, at + new Vector2(3f, 2f), false);
            yield return 3;
            Check(As3View.FingerMouse == null, $"{what}: the mouse stays at {As3View.FingerMouse}, where the lifted finger was");
            yield return Settle();
            Say($"{what}: {OpenLists()} lists, finger mouse {As3View.FingerMouse}, the engine's mouse from touch {Input.EmulateMouseFromTouch}");
            Check(Input.EmulateMouseFromTouch == (what != "a key"), $"{what}: while the controls are away a finger is {(Input.EmulateMouseFromTouch ? "the engine's mouse" : "no mouse")}");
            back();
            yield return Settle();
            Check((bool)Get("touchUp") && (uint)Get("touchDown") == 0, $"{what}: the controls are not up again");
            Check(OpenLists() == 0, $"{what}: {OpenLists()} lists afterwards");
            for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
            Check(OpenLists() == 1, $"{what}: a tap afterwards opens {OpenLists()} lists");
            for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
            Check(OpenLists() == 0, $"{what}: a second tap afterwards leaves {OpenLists()} lists");
        }
    }

    /// <summary>A key puts the controls away: the first tap brings them back and presses nothing of the HUD that stood there, a tap on
    /// a window is the window's, and the second tap is an icon's.</summary>
    IEnumerator<int> FirstTap()
    {
        var icon = MenuMiddle(ListEntry().Button);
        foreach (bool again in new[] { false, true })
        {
            // a phone's windows had the engine's mouse from touch turned off before the controls came up: it is off, and not by them
            if (again) { Set("touchMouseOff", false); Input.EmulateMouseFromTouch = false; }
            yield return 3;
            foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { Keycode = Key.F13, PhysicalKeycode = Key.F13, Pressed = down });
            yield return Settle(300);
            Check(!(bool)Get("touchUp"), "a key leaves the controls up");
            // where the icon is now, without the controls: the finger goes for what the player sees
            var at = again ? icon : MenuMiddle(ListEntry().Button);
            Finger(0, at, true);
            yield return 3;
            Check(((TouchOwner[])Get("touchOwner"))[0] == TouchOwner.Wakes, $"the first tap after a key is {((TouchOwner[])Get("touchOwner"))[0]}{(again ? ", with the mouse from touch turned off by the windows" : "")}");
            Finger(0, at, false);
            yield return Settle(700);
            Check((bool)Get("touchUp"), "the first tap does not bring the controls back");
            Check(OpenLists() == 0, $"the first tap after a key presses the menu's icon at {at}: {OpenLists()} lists");
            Check((uint)Get("touchDown") == 0 && As3View.FingerMouse == null, "the first tap leaves a finger");
        }
        for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        Check(OpenLists() == 1, $"the second tap opens {OpenLists()} lists");
        for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
        Call("ToggleSkillBook");
        yield return Settle(1500);
        if (Get("skillBookMovie") is not MovieDialog { Released: false } book) { Check(false, "no skill window"); yield break; }
        Set("touchHidden", true);
        yield return Settle(300);
        var close = GetViewport().GetVisibleRect().GetCenter();
        Finger(0, close, true);
        yield return 3;
        Check((TouchOwner)((TouchOwner[])Get("touchOwner"))[0] == TouchOwner.Ui, $"the first tap on a window is {((TouchOwner[])Get("touchOwner"))[0]}");
        Finger(0, close, false);
        yield return Settle(300);
        Check((bool)Get("touchUp"), "a tap on a window does not bring the controls back");
        if (Get("skillBookMovie") is MovieDialog { Released: false }) Call("ToggleSkillBook");
        yield return Settle(500);
    }

    /// <summary>The option "HUD aspect limit" cuts the HUD's movies off beside their part of a wide window. They stay in the HUD's layer:
    /// the buttons, the stick and the menu's icons take a finger as without it.</summary>
    IEnumerator<int> AspectLimit()
    {
        foreach (int aspect in new[] { 16, 21, 0 })
        {
            UiScale.SetHudMaxAspect(aspect);
            foreach (bool hand in new[] { false, true })
            {
                Settings.TouchLeftHanded = hand;
                string when = $"aspect limit {aspect}, {(hand ? "left" : "right")} hand";
                yield return 5;
                var early = MenuEntries().Select(e => MenuMiddle(e.Button)).ToList();
                yield return Settle();
                float late = early.Zip(MenuEntries(), (at, e) => at.DistanceTo(MenuMiddle(e.Button))).DefaultIfEmpty(0f).Max();
                Check(late <= 1.5f, $"{when}: five frames after the change an icon is {late:0} points from its place");
                var vp = GetViewport();
                int cut = PartMovie(TouchHudPart.MenuIcons).View.ClipRect == null ? 0 : 1, free = 0;
                for (var b = TouchButton.Slot1; b < TouchButton.Cancel; b++)
                {
                    if (!layout.Shown(b)) continue;
                    var owner = (TouchOwner)Call("TouchOwnerAt", vp, new Vector2(layout.X(b), layout.Y(b)));
                    Check(owner == TouchOwner.Controls, $"{when}: a finger on {b} is {owner}");
                    free++;
                }
                var stick = (TouchOwner)Call("TouchOwnerAt", vp, new Vector2(layout.StickX, layout.StickY));
                string over = string.Join(", ", Parts.Where(p => PartMovie(p)?.View is { } v && v.HitsShapesAt(new Vector2(layout.StickX, layout.StickY))));
                if (over != "") Say($"{when}: over the stick's middle: {over}");
                // from 125 % a HUD cut to 16:9 is too narrow for its parts beside the stick
                bool room = aspect != 16 || UiScale.ExtraScalePercent < 125;
                Check(!room || stick is TouchOwner.Controls or TouchOwner.Either, $"{when}: a finger on the stick is {stick}");
                foreach (var (name, _, button) in MenuEntries())
                {
                    int layer = As3View.TopLayerAt(vp, MenuMiddle(button));
                    Check(layer >= 0 && !TouchRoute.IsWindow(layer), $"{when}: {name} is in layer {layer}");
                }
                for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
                Check(OpenLists() == 1, $"{when}: a tap opens {OpenLists()} lists");
                for (var each = TapIcon(MenuMiddle(ListEntry().Button)); each.MoveNext();) yield return each.Current;
                Check(OpenLists() == 0, $"{when}: a second tap leaves {OpenLists()} lists");
                Say($"{when}: {free} buttons, the stick {stick}, the menu cut off {cut == 1}");
            }
        }
        Settings.TouchLeftHanded = false;
        yield return Settle();
    }

    /// <summary>The buff under a held finger ends, or the HUD goes: its tooltip goes, and nothing stays under the lifted finger.</summary>
    IEnumerator<int> BuffEnds()
    {
        foreach (string how in new[] { "ends", "HUD off" })
        {
            var icons = BuffRects(false);
            Check(icons.Count > 0, "no buff");
            if (icons.Count == 0) yield break;
            var at = icons[^1].GetCenter();
            Finger(0, at, true);
            for (int i = 0; i < 90 && Tips() == 0; i++) yield return 1;
            Check(Tips() == 1, $"a held finger on a buff opens {Tips()} tooltips");
            if (how == "ends") PlayerInfo.Effects.Clear();
            else MovieLayerHost.Layers.SetHudHidden(true);
            yield return Settle(1200);
            Check(Tips() == 0, $"a buff's tooltip stays when its buff goes ({how})");
            Finger(0, at, false);
            if (how != "ends") MovieLayerHost.Layers.SetHudHidden(false);
            yield return Settle();
            Check(Tips() == 0, $"a buff's tooltip is there after the finger ({how})");
            Check((bool)Get("touchUp") && (uint)Get("touchDown") == 0, $"a finger is still down ({how})");
            if (how == "ends") { Buffs(); yield return Settle(); }
        }
        Say("a buff that ends under a finger leaves nothing");
    }

    /// <summary>Thirty buffs, then an empty strip: every icon stays in its place, clear of the rest.</summary>
    IEnumerator<int> ManyBuffs()
    {
        int left = 30;
        var table = ((Ms2.Ui.UiModel)Get("hudModel")).Tables.Additional;
        foreach (uint id in BuffIds())
        {
            if (left == 0) break;
            if (table.GetLevel(id, 1) is not { IsHideBuffIcon: false, DurationTick: > 0, Icon.Length: > 0 }) continue;
            int had = PlayerInfo.Effects.Keys.Count();
            PlayerInfo.AddCustomBuffEffect((int)id, unchecked((int)(PlayerInfo.OwnBuffs.ServerTick() + 600_000)));
            if (PlayerInfo.Effects.Keys.Count() > had) left--;
        }
        foreach (bool hand in new[] { false, true })
        {
            Settings.TouchLeftHanded = hand;
            yield return Settle();
            string when = hand ? "many buffs, left hand" : "many buffs";
            CheckBuffs(when);
            CheckClear(when);
            Shot(when.Replace(", ", "-").Replace(' ', '-'));
            yield return 1;
        }
        Settings.TouchLeftHanded = false;
        PlayerInfo.Effects.Clear();
        yield return Settle();
        Check(BuffRects(false).Count + BuffRects(true).Count == 0, "icons stay without a buff");
    }
}
