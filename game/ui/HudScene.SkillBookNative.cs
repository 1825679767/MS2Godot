using Godot;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;

namespace Ms2Godot.Ui;

/// <summary>The skill book's own drawing (<see cref="Native.SkillCanvas"/>) and when the movie's window opens instead: with the option
/// "Original windows", without the rank 2 tree's movie, or when the player's UI packs lack a part. On a phone it is laid out for
/// fingers (<see cref="PhoneSkillWindow"/>).</summary>
public partial class HudScene
{
    Native.NativeWindowArt skillArt;
    Task<Native.NativeWindowArt> skillArtStarted;
    bool skillArtBroken;

    /// <summary>The window's pictures are flattened on a worker, so the first open only draws.</summary>
    void PrepareSkillArt()
    {
        if (!Settings.OriginalInventory && !skillArtBroken && assets != null && (skillPhoneBroken || !PhoneUi.Chosen(GetWindow())))
            skillArtStarted = Native.NativeWindowArt.Start(assets, Native.SkillCanvas.Movie, Native.SkillCanvas.Ask);
    }

    Native.NativeWindowArt SkillArt()
    {
        if (Settings.OriginalInventory || skillArtBroken) return null;
        try { skillArt ??= Native.NativeWindowArt.Finish(skillArtStarted, assets, Native.SkillCanvas.Movie, Native.SkillCanvas.Ask); }
        catch (Exception e) { RefuseSkillArt(e.Message); }
        skillArtStarted = null;
        if (skillArt?.Pictures.Broken is { } what) RefuseSkillArt(what);
        return skillArt;
    }

    void RefuseSkillArt(string what)
    {
        GD.PushWarning($"skill book: the original window opens, the UI packs lack a part of the new one ({what})");
        skillArt?.EndReads();
        skillArt = null;
        skillArtBroken = true;
    }

    /// <summary>The one place that picks the native skill window.</summary>
    static Ms2.Ui.INativeWindowHost NewSkillWindow(Ms2.Ui.Hud.SkillBookTreeController c) => new Ms2.Ui.Hud.SkillWindowHost(c);

    /// <summary>The skill book's view: drawn natively, else the movie.</summary>
    MovieDialog NewSkillBookView(Ms2.Ui.Hud.SkillBookTreeController c)
    {
        if (PhoneSkillSet(c) is { } set) return NewPhoneSkillView(c, set);
        var art = c.JobChange01 ? SkillArt() : null;
        var native = art == null ? null : NewSkillWindow(c);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: native);
        if (native is Ms2.Ui.Hud.SkillWindowHost window)
        {
            PadQuickSlots(window, c);
            m.View.ShowNative(new Native.SkillCanvas(window, assets, art, m.View.ResolveImage, what =>
            {
                RefuseSkillArt(what);
                if (skillBookMovie != m || !IsInsideTree()) return;
                var place = c.RestPosition();
                ReplaceSkillBookView();
                c.TakePlace(place);
            }));
        }
        return m;
    }

    // ---- on a phone

    bool skillPhoneBroken;               // the player's UI packs lack a picture that it draws
    PhoneSkillWindow skillPhoneBefore;   // the one that the window being made replaces

    /// <summary>What the phone skill window is made of when it is the one to open now, else null. The first job's tree alone, of the
    /// oldest data, has only its movie.</summary>
    PhoneSet PhoneSkillSet(SkillBookTreeController c) => c.JobChange01 && !skillPhoneBroken && assets != null && PhoneUi.Chosen(GetWindow())
        ? PhoneUi.For(assets, GetWindow(), PhoneSkillWindow.LayoutWidth) : null;

    /// <summary>The skill window for fingers while it is open.</summary>
    PhoneSkillWindow PhoneSkills => skillBook is { IsClosed: false } && skillBookMovie?.View?.Native is Native.PhoneSkillCanvas c ? c.Window : null;

    MovieDialog NewPhoneSkillView(SkillBookTreeController c, PhoneSet set)
    {
        touchReader ??= new TouchReader(touchLayout);     // the controls may never have been on: the windows have an option of their own
        RefreshTouchLayout(GetViewport(), TouchAreaSeconds);
        var win = new PhoneSkillWindow(set.Kit(), touchLayout)
        {
            SkillName = id => hudModel.Tables.SkillName(id) ?? "",
            SkillIcon = id => hudModel.Tables.Skills.GetSkillData(id)?.Icon,
            ButtonWord = TouchButtonWord,
        };
        if (skillPhoneBefore != null) win.Follow(skillPhoneBefore);
        if (playerInfo is { } keys)
        {
            win.QuickId = i => keys.ShownEntry(i) is var e && e.SkillId != 0 ? e.SkillId : e.ItemId != 0 ? -(long)e.ItemId : 0;
            win.QuickIcon = keys.SlotIconName;
            win.QuickName = keys.SlotDisplayName;
            win.QuickFree = i => !keys.IsFixedOrBound(i);
            // the same as dropping the skill, or one slot's icon, on a slot of the bar
            win.PutQuick = (skill, to) =>
            {
                if (win.Skills.IndexOf(skill) is >= 0 and var i) keys.SlotDroppedOn(QuickSlotName(to), SkillBookTreeController.SlotName(win.Skills.Skill(i).Index), c);
            };
            win.MoveQuick = (from, to) => keys.SlotDroppedOn(QuickSlotName(to), QuickSlotName(from), keys);
            win.ClearQuick = keys.RemoveSlot;
        }
        var host = new PhoneSkillHost(c, win);
        var m = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()), native: host);
        m.View.ShowNative(new Native.PhoneSkillCanvas(host, assets, set, m.View.ResolveImage, what =>
        {
            GD.PushWarning($"skill book: the desktop's window opens, the UI packs lack a part of the phone's ({what})");
            skillPhoneBroken = true;
            if (skillBookMovie == m && IsInsideTree()) ReplaceSkillBookView();
        }));
        return m;
    }

    static string QuickSlotName(int i) => FormattableString.Invariant($"{MainPlayerInfoController.SlotBag}.{i}");

    /// <summary>What the key settings call the button's action.</summary>
    string TouchButtonWord(TouchButton b) => b switch
    {
        TouchButton.Attack => hudModel.Keys?.ActionName(KeyActionAttack),
        TouchButton.Jump => hudModel.Keys?.ActionName(KeyActionJump),
        _ => null,
    };

    /// <summary>Lays the open window out for the screen as it is now, on the skill that it shows and with the levels not saved yet.</summary>
    void RelayoutPhoneSkills()
    {
        if (PhoneSkills is not { } open) return;
        if (skillBook.CloseRuns) { skillBook.CloseAtOnce(); return; }
        skillPhoneBefore = open;
        try { ReplaceSkillBookView(); }
        finally { skillPhoneBefore = null; }
    }

    /// <summary>The open skill book gets the view that is the one to open now; what it holds stays.</summary>
    void ReplaceSkillBookView()
    {
        if (skillBook is { IsClosed: false } c && skillBookMovie is { } shown) skillBookMovie = shown.ReplacedBy(() => NewSkillBookView(c));
    }
}
