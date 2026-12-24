using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using Ms2.Avm2.Flash;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Touch;
using Ms2Godot.Ui;

namespace Ms2Godot.Tests;

/// <summary>What stays where it is while other parts come and go and while a finger is on the interface, and
/// (<c>--census on</c>) where every HUD movie that has no place in the table shows.</summary>
public partial class TouchHudDriver
{
    public bool Census, OwnOnly;

    /// <summary>Where a part's movie is put, by its loader.</summary>
    Vector2? Shift(TouchHudPart part) =>
        PartMovie(part)?.Player?.HostLoader is { } l ? new Vector2((float)l.Matrix.Tx, (float)l.Matrix.Ty) : null;

    Dictionary<TouchHudPart, Vector2> Shifts() =>
        Parts.Where(p => p != TouchHudPart.CastBar && Shift(p) != null).ToDictionary(p => p, p => Shift(p).Value);

    void CheckSame(Dictionary<TouchHudPart, Vector2> was, string when)
    {
        foreach (var (part, at) in was)
            if (Shift(part) is { } now) Check(now == at, $"{when}: {part} jumps from {at} to {now}");
    }

    /// <summary>One part after another goes and comes back: the rest stay, and it comes back to its place.</summary>
    IEnumerator<int> ComeAndGo()
    {
        foreach (var part in new[] { TouchHudPart.BossBar, TouchHudPart.Party, TouchHudPart.Quests, TouchHudPart.Chat, TouchHudPart.Minimap })
        {
            if (PartMovie(part) is not { } m || !MovieDialog.IsViewShown(m)) { Say($"{part} does not show"); continue; }
            var was = Shifts();
            m.View.Visible = false;
            yield return Settle();
            Check(!MovieDialog.IsViewShown(m), $"{part} did not go");
            CheckSame(was, $"{part} gone");
            m.View.Visible = true;
            yield return Settle();
            CheckSame(was, $"{part} back");
        }
        Say("parts came and went");
    }

    /// <summary>A part that has to be put right waits for the finger on the interface to go.</summary>
    IEnumerator<int> HeldStill()
    {
        var chat = PartMovie(TouchHudPart.Chat);
        var loader = PartMovie(TouchHudPart.Party)?.Player?.HostLoader;
        if (chat?.Host.Get(chat.Host.Child("m_textOutput"), "textField") is not AsTextField log || loader == null) { Check(false, "no chat or party"); yield break; }
        var at = OnScreen(chat, log).GetCenter();
        double place = loader.Matrix.Tx;
        Finger(0, at, true);
        yield return 3;
        var t = loader.Matrix;
        t.Tx = place + 7.0;
        loader.Matrix = t;
        loader.ScriptMoved();
        yield return Settle();
        Check(loader.Matrix.Tx == place + 7.0, "a part moves while a finger is on the interface");
        Finger(0, at, false);
        yield return Settle();
        Check(loader.Matrix.Tx == place, "a part is not put right after the finger went");
    }

    /// <summary>While the fishing float is up a finger anywhere, also on a button, is its action key.</summary>
    IEnumerator<int> FishingFinger()
    {
        var c = new FishingFloatDialogController();
        var m = new MovieDialog((UiAssets)Get("assets"), c, (UiModel)Get("hudModel"), ScreenMode.PixelSize(GetWindow()));
        ((Node)Get("uiRoot")).AddChild(m);
        Put("fishingFloat", c);
        Put("fishingFloatMovie", m);
        yield return 30;
        Shot("fishing");
        yield return 1;
        foreach (var at in new[] { new Vector2(layout.X(TouchButton.Slot1), layout.Y(TouchButton.Slot1)), new Vector2(layout.Width * .5f, layout.Height * .6f), new Vector2(layout.Width * .1f, layout.Height * .9f) })
        {
            if (c.IsClosed || !MovieDialog.IsViewShown(m)) { Check(false, "the fishing float is not up"); break; }
            Finger(0, at, true);
            yield return 3;
            Check((bool)Get("keyFishingHeld"), $"a finger at {at.X:0},{at.Y:0} does not hold the fishing float's key");
            Finger(0, at, false);
            yield return 3;
            Check(!(bool)Get("keyFishingHeld"), $"the fishing float's key stays held after the finger at {at.X:0},{at.Y:0} went");
        }
        Put("fishingFloat", null);
        Put("fishingFloatMovie", null);
        m.Host.Unload();
        if (IsInstanceValid(m)) m.QueueFree();
        yield return 3;
        Say("the fishing float takes a finger anywhere");
    }

    /// <summary>A side popup opens over the stick's part of the screen: the finger on the stick stays there, and another may start it.</summary>
    IEnumerator<int> PopupKeepsTheStick()
    {
        bool Held() => ((TouchReader)Get("touchReader")).StickHeld;
        var at = new Vector2(layout.Width * .1f, layout.Height * .9f);
        Finger(0, at, true);
        yield return 3;
        Drag(0, at + new Vector2(layout.Height * .08f, 0f));
        yield return 3;
        Check(Held(), "the stick does not take the finger");
        ((SidePopupTalkController)Get("sidePopup")).ShowPopup(new SidePopupTalkParam(4, "", "Neirin_normal", 3000, "", "", "A long line of the side popup."));
        MovieDialog Movie() => Get("sidePopupMovie") is MovieDialog m && IsInstanceValid(m) && !m.Released && m.Host?.Entity != null ? m : null;
        var points = new List<Vector2>();
        for (float x = 8f; x < layout.Width; x += 16f)
            for (float y = layout.Height * .45f + 8f; y < layout.Height; y += 16f)
                if (layout.InStickZone(x)) points.Add(new Vector2(x, y));
        int on = 0, ui = 0;
        for (ulong until = Time.GetTicksMsec() + 6000; Time.GetTicksMsec() < until && on < 50;)
        {
            yield return 5;
            on = Movie() is { } m ? points.Count(p => m.View.HitsShapesAt(p)) : 0;
        }
        Check(on >= 20, $"the side popup is on {on} of the stick's points");
        Check(Held(), "a side popup takes the finger off the stick");
        Finger(0, at, false);
        yield return 3;
        if (Movie() is { } up)
            ui = points.Count(p => up.View.HitsShapesAt(p) && (TouchPiece)Call("TouchPieceAt", p) == TouchPiece.None && OwnerAt(p) == TouchOwner.Ui);
        Check(ui == 0, $"{ui} of the stick's points under a side popup do not start it");
        Say($"a side popup on {on} of the stick's points leaves it alone");
        for (ulong until = Time.GetTicksMsec() + 12000; Time.GetTicksMsec() < until && Movie() is { } m && OnScreen(m, (AsDisplayObject)m.Host.Entity).HasArea();) yield return 5;
        yield return 3;
    }

    /// <summary>A kill combo is up: it stands at its place from its first frame, clear of the buttons and the other parts.</summary>
    IEnumerator<int> Kills(string when)
    {
        for (int i = 0; i < 6; i++) hud.KillCount.OnNpcKilled(true, 1, 0, false, 10, 10);
        bool Up() => PartMovies().Any(m => m == PartMovie(TouchHudPart.KillCount) && OnScreen(m, (AsDisplayObject)m.Host.Entity).HasArea());
        for (int i = 0; i < 120 && !Up(); i++) yield return 1;
        Check(Up(), $"{when}: no combo shows");
        var first = Shift(TouchHudPart.KillCount);
        yield return 12;
        Check(Up(), $"{when}: the combo is gone already");
        Check(Shift(TouchHudPart.KillCount) == first, $"{when}: the combo jumps from {first} to {Shift(TouchHudPart.KillCount)}");
        if (PartMovie(TouchHudPart.KillCount) is { } combo) Say($"{when}: {Where(combo)}");
        CheckClear(when);
        Shot(when.Replace(' ', '-'));
        yield return 1;
    }

    void Put(string field, object value) => typeof(HudScene).GetField(field, Private)!.SetValue(hud, value);

    /// <summary>Beside the tracker a finger turns the camera: nothing unseen of a quest row takes it.</summary>
    void CheckTrackerEdge(List<Vector2> rows)
    {
        float left = Places.X(TouchHudPart.Quests), right = left + Places.Width(TouchHudPart.Quests), first = float.MaxValue, last = 0f;
        foreach (var row in rows)
            for (float x = 2f; x < layout.Width; x += 4f)
                if (Call("TouchPieceAt", new Vector2(x, row.Y)) is TouchPiece.Taps && (TouchChatOver(new Vector2(x, row.Y)) == null)) (first, last) = (Mathf.Min(first, x), Mathf.Max(last, x));
        Say($"tracker: {left:0} to {right:0}, takes a finger from {first:0} to {last:0}");
        Check(first >= left - 8f && last <= right + 8f, "the tracker takes a finger beside its rows");
    }

    MovieDialog TouchChatOver(Vector2 at) => Call("TouchChatAt", at) as MovieDialog;

    sealed class MemoryFolder : ICharacterFolder
    {
        public readonly Dictionary<string, string> Files = new();
        public string Read(string file) => Files.GetValueOrDefault(file);
        public void Write(string file, string text) => Files[file] = text;
        public void Delete(string file) => Files.Remove(file);
    }

    static readonly TouchHudPart[] Saved = { TouchHudPart.Party, TouchHudPart.Chat, TouchHudPart.Quests, TouchHudPart.Minimap };

    /// <summary>Windows the player moved, before the controls come up: their places as the character folder keeps them.</summary>
    Dictionary<TouchHudPart, string> MoveAndSave()
    {
        foreach (var part in Saved)
        {
            if (PartMovie(part)?.Host is not { Entity: not null } host) { Check(false, $"no {part}"); continue; }
            if (part is TouchHudPart.Party or TouchHudPart.Chat)
                foreach (string axis in new[] { "x", "y" })
                    host.Set(host.Entity, axis, Convert.ToDouble(host.Get(host.Entity, axis)) + (axis == "x" ? 37.0 : -23.0));
        }
        return SavedPlaces();
    }

    /// <summary>What each window writes to its file now, in a folder of its own.</summary>
    Dictionary<TouchHudPart, string> SavedPlaces()
    {
        var all = new Dictionary<TouchHudPart, string>();
        foreach (var part in Saved)
        {
            if (PartMovie(part)?.Host is not { Entity: not null } host) continue;
            var (kept, own) = (host.Folder, new MemoryFolder());
            host.Folder = own;
            host.Controller.SaveTransform();
            host.Folder = kept;
            all[part] = string.Join("\n", own.Files.Values);
        }
        return all;
    }

    void CheckSaved(Dictionary<TouchHudPart, string> was, string when)
    {
        var now = SavedPlaces();
        foreach (var part in Saved)
            Check(was.GetValueOrDefault(part) == now.GetValueOrDefault(part), $"{when}: {part} saves another place\n{now.GetValueOrDefault(part)}\nwas\n{was.GetValueOrDefault(part)}");
        Say($"{when}: {was.Values.Count(t => t.Length > 0)} windows save the place the player gave them");
    }

    // ---- the movies without a place ----

    public class NoHost : DispatchProxy
    {
        protected override object Invoke(MethodInfo m, object[] a) => m.ReturnType is { IsValueType: true } t && t != typeof(void) ? Activator.CreateInstance(t) : null;
    }

    object Argument(ParameterInfo p)
    {
        if (p.HasDefaultValue) return p.DefaultValue;
        if (p.ParameterType == typeof(UiModel)) return Get("hudModel");
        if (p.ParameterType.IsInterface) return DispatchProxy.Create(p.ParameterType, typeof(NoHost));
        return p.ParameterType.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(p.ParameterType) : null;
    }

    /// <summary>The HUD's controllers that place themselves on the screen, no windows.</summary>
    static readonly string[] Unnamed =
    {
        "GuideEvent", "ChaosDps", "StormBar", "RewardNotify", "ConstructHelpDialog", "TimerDialog", "MusicConcertDialog", "PerformanceDialog",
        "QuestNavigation", "FishingFloatDialog", "RevivalDialog", "SidePopupTalk", "SnowmanEventDialog", "UgcCubePaletteDialog", "ExpBar",
        "TriggerTimerDialog", "PvPTeamFlagGagueDialog", "SmartRecommendNotifyDialog", "SmartRecommendBillingDialog", "TimeRunEventDialog",
        "LapenshardSystem", "UpperHud", "MassiveEvent", "PartyDps", "BannerAdvertisingDialog", "PlayInstrumentDialog", "LapenshardShieldBar",
        "ReconnectTopLayerNotify", "AdventureLevelExpBar", "DungeonRoomDialog", "TypingGameDialog", "HomeMenuDialog", "DarkStreamScoreDialog",
        "SmartPushStrip", "ManufactureStatus", "ActionTooltip", "BurningEventWidget", "KillCount", "HousingPointDialog", "SurvivalKillLogDialog",
        "DynamicActionDialog", "OxQuizDialog", "AutoReviveCountDown", "PvPTeamScoreDialog", "TimerGaugeDialog", "StanceBar", "IndividualDps", "PvPKillLog",
    };

    IEnumerator<int> TakeCensus()
    {
        var root = (Node)Get("uiRoot");
        foreach (string name in OwnOnly ? Array.Empty<string>() : Unnamed)
        {
            MovieDialog m = null;
            try
            {
                var type = typeof(GuideEventController).Assembly.GetType($"Ms2.Ui.Hud.{name}Controller", true);
                var make = type.GetConstructors().OrderBy(c => c.GetParameters().Length).First();
                m = new MovieDialog((UiAssets)Get("assets"), (UiController)make.Invoke(make.GetParameters().Select(Argument).ToArray()),
                    (UiModel)Get("hudModel"), ScreenMode.PixelSize(GetWindow()));
                root.AddChild(m);
            }
            catch (Exception e) { Say($"census {name}: {(e.InnerException ?? e).Message}"); }
            if (m == null) continue;
            yield return 25;
            try { Say($"census {name}: {Where(m)}"); }
            catch (Exception e) { Say($"census {name}: {e.Message}"); }
            if (IsInstanceValid(m)) m.QueueFree();
            yield return 3;
        }

        // the HUD's own, shown with something to say
        var side = (SidePopupTalkController)Get("sidePopup");
        foreach (int kind in new[] { 0, 2, 3, 4 })
        {
            side.ShowPopup(new SidePopupTalkParam(kind, "", "Neirin_normal", 3000, "", "", "A long line of the side popup that says what to do next in this place."));
            for (var it = Measured($"side popup {kind}", "sidePopupMovie", $"side{kind}"); it.MoveNext();) yield return it.Current;
        }
        for (int i = 0; i < 6; i++) hud.KillCount.OnNpcKilled(true, 1, 0, false, 10, 10);
        for (var it = Measured("kill count", "killCount", "kills"); it.MoveNext();) yield return it.Current;
        ((MassiveEventController)Get("massiveEvent")).ShowMessage(2, "A banner in the middle", 4000);
        for (var it = Measured("banner", "massiveEventMovie", "banner"); it.MoveNext();) yield return it.Current;
        var toasts = (RewardNotifyController)Call("EnsureRewardNotify");
        toasts.ShowExp(12345, 0);
        toasts.ShowIconNotice("A reward line", "");
        for (var it = Measured("rewards", "rewardNotifyMovie", "rewards"); it.MoveNext();) yield return it.Current;
        yield return 1;
    }

    /// <summary>Waits until the HUD's movie draws something, says where it stands once it had a second to slide in, and waits until it is gone.</summary>
    IEnumerator<int> Measured(string what, string field, string shot)
    {
        bool Drawn() => Get(field) is MovieDialog m && IsInstanceValid(m) && !m.Released && m.Host?.Entity is AsDisplayObject e && OnScreen(m, e).HasArea();
        for (int i = 0; i < 90 && !Drawn(); i++) yield return 1;
        if (!Drawn()) { Say($"census {what}: draws nothing"); yield break; }
        for (ulong until = Time.GetTicksMsec() + 1000; Time.GetTicksMsec() < until;) yield return 1;
        Say($"census {what}: {Where((MovieDialog)Get(field))}");
        Shot(shot);
        for (ulong until = Time.GetTicksMsec() + 8000; Time.GetTicksMsec() < until && Drawn();) yield return 1;
    }

    /// <summary>A movie's box, the buttons it meets (with ! where it has a shape on the button) and the parts it lies on.</summary>
    string Where(MovieDialog m)
    {
        if (!IsInstanceValid(m) || m.Released || m.View == null || m.Host?.Entity is not AsDisplayObject e) return "closed itself";
        var r = OnScreen(m, e);
        string text = $"layer {m.TouchLayer}{(MovieDialog.IsViewShown(m) && e.EffectivelyVisible ? "" : " hidden")} {r.Position.X:0},{r.Position.Y:0} {r.Size.X:0}x{r.Size.Y:0}";
        if (r.Size == Vector2.Zero) return text;
        for (var b = TouchButton.None + 1; b < (TouchButton)TouchLayout.Buttons; b++)
        {
            var middle = new Vector2(layout.X(b), layout.Y(b));
            if (!layout.Shown(b) || !Meets(r, middle, layout.Radius(b))) continue;
            bool shape = false;
            for (int i = 0; i < 17 && !shape; i++) shape = m.View.HitsShapesAt(middle + (i == 0 ? Vector2.Zero : Vector2.FromAngle(Mathf.Tau * i / 16f) * layout.Radius(b) * .7f));
            text += $" {b}{(shape ? "!" : "")}";
        }
        // of the points where a finger starts the stick, those the movie has a shape on
        int stick = 0, on = 0;
        for (float x = 8f; x < layout.Width; x += 16f)
            for (float y = layout.Height * .45f + 8f; y < layout.Height; y += 16f)
                if (layout.InStickZone(x)) { stick++; if (m.View.HitsShapesAt(new Vector2(x, y))) on++; }
        if (on > 0) text += $" {on} of {stick} stick points!";
        foreach (var part in Parts)
            if (Places.Width(part) > 0f && r.Intersects(new Rect2(Places.X(part), Places.Y(part), Places.Width(part), Places.Height(part)))) text += $" on {part}";
        return text;
    }
}
