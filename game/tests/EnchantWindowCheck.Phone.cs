using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ms2.Formats.Options;
using Ms2.Ui.Hud;
using Ms2.Ui.Phone;
using Ms2Godot.Ui;
using Ms2Godot.Ui.Native;

namespace Ms2Godot.Tests;

/// <summary>The same steps with a finger in the window's phone layout (--phone, --text PERCENT; the density and the safe edges come from
/// MS2_TOUCH_DPI and MS2_TOUCH_SAFE): a place is a part of the layout, and "align" measures the drawn picture.</summary>
public partial class EnchantWindowDriver
{
    static bool OnPhone => EnchantWindowCheck.Has("--phone");
    PhoneUpgradeCanvas Drawn => Movie?.View?.Native as PhoneUpgradeCanvas;
    PhoneUpgradeWindow Phone => Drawn?.Page;

    async Task Tap(PhoneArea area, string name, double hold = 0)
    {
        PhoneWindow page = Choice ?? (PhoneWindow)Phone;
        page.Settle();
        if (area.Find(name) is not { } p) { Check(false, name + " is not there"); return; }
        bool still = area.Parts.Contains(p);
        if (!still) { area.List.Show(p); page.Mark(area); await Frames(2); }
        var b = still ? p.Box : p.Box.Moved(area.List.View.X, area.List.View.Y - area.List.Scroll.Offset);
        Move(GetWindow().GetFinalTransform().AffineInverse() * new Vector2(b.X + b.W / 2f, b.Y + b.H / 2f)); await Frames(3);
        Button(MouseButton.Left, true);
        if (hold > 0) { await Frames(2); await Seconds(hold); }      // a tap is over in one frame: a slow machine's two are a long press
        Button(MouseButton.Left, false); await Frames(2);
    }

    /// <summary>The steps that name a place; false for the others.</summary>
    async Task<bool> PhoneStep(string[] a)
    {
        switch (a[0])
        {
            case "item": await Tap(Phone.Items, "items " + a[1]); return true;
            case "catalyst": await Tap(Phone.Materials, "materials " + a[1]); return true;
            case "press": await Tap(Phone.Materials, changing ? "change" : "enchant"); return true;
            case "part": await Tap(Phone.Areas.First(x => x.Name == a[1]), string.Join(' ', a.Skip(2))); return true;
            case "hold": await Tap(Phone.Areas.First(x => x.Name == a[1]), string.Join(' ', a.Skip(2)), 0.8); return true;
            case "back": Check(Window.EscapeKey(), "Back is taken"); return true;
            case "choice": await OpenChoice(a.Contains("marked")); return true;
            case "choose": await Tap(Choice.Popup, "choose " + a[1]); return true;
            case "chosen": Check(chosen == a[1] && Choice == null, $"the choice gives {a[1]} and is closed, not {chosen}"); return true;
            case "gone": Check(closed == 1, $"the window is closed once, not {closed} times"); return true;
            case "away": Move(new Vector2(3, GetViewport().GetVisibleRect().Size.Y - 2)); return true;
            case "align": await Measured(); return true;
            case "cost": return true;
            default: return false;
        }
    }

    // ---- the choice between the two enchants, which the bag's button opens first

    string chosen;
    MovieDialog ChoiceMovie => Field<MovieDialog>("enchantSelectMovie");
    PhoneEnchantSelectWindow Choice => (PhoneEnchantSelectWindow)typeof(HudScene).GetProperty("PhoneEnchantSelect", Private)!.GetValue(hud);

    async Task OpenChoice(bool marked)
    {
        chosen = null;
        var c = new EnchantSelectDialogController { BeginTalk = _ => true, OpenTalkDialog = (_, mode) => chosen = mode };
        void Set(string name, object value) => typeof(HudScene).GetField(name, Private)!.SetValue(hud, value);
        c.Unloaded += () => Set("enchantSelectMovie", null);
        Set("enchantSelect", c);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var movie = (MovieDialog)Call("NewEnchantSelectView", c);
        Set("enchantSelectMovie", movie);
        Field<Node>("uiRoot").AddChild(movie);
        GD.Print(FormattableString.Invariant($"   the choice opened in {watch.Elapsed.TotalMilliseconds:0.0} ms"));
        await Frames(3);
        Check(Choice != null, "the choice is the one for fingers");
        Settings.OriginalInventory = true; Call("ShowNativeParts"); await Frames(2);
        Check(Choice == null && ChoiceMovie?.Loaded == true && c.Native == null, "\"Original windows\" shows the movie's choice");
        Settings.OriginalInventory = false; Call("ShowNativeParts"); await Frames(2);
        Check(Choice != null && !c.IsClosed, "and off again the one for fingers");
        Choice.Recommends = () => marked;      // the data says it by a feature
        Choice.Start();
    }

    async Task Measured()
    {
        var (page, set) = Choice is { } choice ? (choice, ((PhoneEnchantSelectCanvas)ChoiceMovie.View.Native).Set) : ((PhoneWindow)Phone, Drawn.Set);
        for (int i = 0; i < 300 && page.Counting && page.Note.Hidden; i++) await Frames(1);
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        var c = PhoneMeasure.Of(page, set.Ink, set.Art, image);
        GD.Print($"   {c.Buttons} buttons, {c.Texts} texts, {c.Pictures} pictures, {c.Rows} rows, {c.Faults.Count} faults");
        foreach (var fault in c.Faults) Check(false, fault);
    }

    static readonly string[] PhoneSurvey =
    {
        "choice", "away", "wait 0.3", "shot choice", "align", "choose 1", "chosen lottery", "choice marked", "away", "wait 0.3", "shot choice-marked", "align", "choose 2", "chosen expMode",
        "open ophelia 22 6", "away", "wait 0.6", "shot empty", "align", "item 2", "wait 0.4", "shot asked", "info 3 0 0", "away", "wait 1", "shot chosen", "align",
        "hold items items 3", "away", "wait 0.4", "shot details", "align", "back", "item 5", "info 4 2 0", "away", "wait 1", "shot stack", "align",
        "catalyst 0", "catalyst 1", "taken 1 1001", "away", "wait 0.4", "shot put", "align", "press", "success", "wait 0.8", "shot film-a", "wait 0.45", "shot film-b", "wait 0.4", "shot film-c",
        "wait 3", "away", "shot done", "align",
        "open ophelia 5 0", "item 1", "info 3 0 1", "wait 1", "press", "failure", "wait 3.4", "away", "wait 0.6", "shot failed", "align",
        "open peachy 5 3", "item 3", "info 3 0 0", "away", "wait 1", "shot peachy", "align", "charge 6000", "wait 0.3", "shot charging", "wait 1.2", "shot charged", "align", "back", "gone",
        "change 6", "first", "away", "wait 0.6", "shot c-empty", "align", "item 2", "accept", "away", "wait 1", "shot c-chosen", "align",
        "part item lock 1", "part item lock 2", "away", "wait 0.4", "shot c-lock", "align", "press", "no", "wait 0.2", "press", "yes", "wait 0.2", "away", "shot c-sent", "align",
        "roll 7", "wait 0.8", "shot c-film-a", "wait 0.45", "shot c-film-b", "wait 1.2", "away", "shot c-choice", "align",
        "part items set 1", "away", "wait 0.3", "shot c-new", "align", "press", "applied 7", "wait 1.5", "away", "shot c-kept", "align",
        "item 1", "accept", "wait 1", "press", "yes", "refused 1", "wait 0.6", "away", "shot c-refused", "align",
        "twice", "item 2", "accept", "away", "wait 1", "shot c-twice", "align", "open ophelia 5 0", "twice", "item 1", "info 3 0 0", "away", "wait 1", "shot twice", "align",
    };
}
