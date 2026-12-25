using System.Collections.Generic;

namespace Ms2.Formats.Options;

/// <summary>A page of ours (not the client's), shown as one more entry of the options dialog's page list. Its rows are
/// the port-added rows whose tab is <see cref="OwnOptionSlice.Tab"/>; they are kept in <see cref="Store"/>, never in the
/// client's option file.</summary>
public abstract class OwnOptionPage : OptionPage, IOwnOptionTab
{
    internal readonly IExperimentalStore Store;

    protected OwnOptionPage(int key, OwnOptionTab tab, IExperimentalStore store) : base(key, key)
    {
        Store = store;
        Extras = new OwnOptionSlice(tab, store);
    }

    public abstract string Label { get; }
    public abstract string Tooltip { get; }
    /// <inheritdoc cref="IOwnOptionTab.ParentGroup"/>
    public virtual int ParentGroup => -1;
    /// <inheritdoc cref="IOwnOptionTab.ListFirst"/>
    public virtual bool ListFirst => false;
    public IReadOnlyList<OwnRow> Rows => Extras.Rows;

    /// <summary>Whether this tab has a row for <paramref name="key"/>.</summary>
    public bool Has(string key) => Extras.Has(key);
    /// <summary>Whether this tab has a dropdown row for choice <paramref name="key"/>.</summary>
    public bool HasChoice(string key) => Extras.HasChoice(key);
    /// <summary>The page's value of boolean <paramref name="key"/> (what OK would keep).</summary>
    public bool Value(string key) => Extras.Value(key);
    /// <summary>The page's numeric value of slider <paramref name="key"/> (what OK would keep).</summary>
    public float SliderValue(string key) => Extras.SliderValue(key);
    /// <summary>The page's value of integer <paramref name="key"/> (what OK would keep).</summary>
    public int IntValue(string key) => Extras.IntValue(key);
    /// <summary>The page's selected value of multi-value choice <paramref name="key"/> (what OK would keep).</summary>
    public int ChoiceValue(string key) => Extras.ChoiceValue(key);
    /// <summary>The page's string value of dynamic choice <paramref name="key"/> (what OK would keep).</summary>
    public string ChoiceStringValue(string key) => Extras.ChoiceStringValue(key);
    /// <summary>The reason <paramref name="key"/>'s row is greyed, null when it is not.</summary>
    public string LockOf(string key) => Extras.LockOf(key);

    public override void FillControls() => Extras.FillControls(Tab);
    public override void ReadControls() => Extras.ReadControls(Tab);
    public override int HasChanges() => Extras.HasChanges();
    public override void ResetToDefaults()
    {
        base.ResetToDefaults();
        if (Active) FillControls();
    }
    public override void Save()
    {
        base.Save();
        Extras.Save();
    }
}

/// <summary>Our Accessibility page: reading, speech and vision aids gathered from the Interface and Battle tabs. The
/// rows keep their settings keys, so a settings file written before the page existed loads the same.</summary>
public sealed class AccessibilityOptionPage : OwnOptionPage
{
    public const int Key = ExperimentalOptionPage.Key + 1;

    public AccessibilityOptionPage(IExperimentalStore store) : base(Key, OwnOptionTab.Accessibility, store) { }

    public override string Label => OptionText.Text("Accessibility");
    public override string Tooltip => OptionText.Text("Text size, speech and vision aids");
}

/// <summary>Our Output page: one more entry in the Sound page list after the client's Basic Settings (the output device,
/// mono and headphone rows). The rows keep their settings keys.</summary>
public sealed class SoundOutputOptionPage : OwnOptionPage
{
    public const int Key = ExperimentalOptionPage.Key + 2;

    public SoundOutputOptionPage(IExperimentalStore store) : base(Key, OwnOptionTab.SoundOutput, store) { }

    public override string Label => OptionText.Text("Output");
    public override string Tooltip => OwnPages.CategoryTooltip("Output", "Where and how the game's sound plays.");
    public override int ParentGroup => 2;
}

/// <summary>One of our entries in a client button's side list (Game, Graphics, Controls): the rows of
/// <see cref="OwnOptionSlice.Tab"/> on a page of their own. The rows keep their settings keys.</summary>
public sealed class OwnEntryPage : OwnOptionPage
{
    readonly string label, tooltip;
    readonly int parentGroup;
    readonly bool listFirst;

    public OwnEntryPage(OwnPages.Entry entry, IExperimentalStore store) : base(entry.Key, entry.Tab, store)
    {
        label = entry.Label;
        tooltip = OwnPages.CategoryTooltip(entry.Label, entry.About);
        parentGroup = entry.Group;
        listFirst = entry.ListFirst;
    }

    public override string Label => OptionText.Text(label);
    public override string Tooltip => tooltip;
    public override int ParentGroup => parentGroup;
    public override bool ListFirst => listFirst;
}

/// <summary>Our side-list entries, in the order each list shows them (after the client's entries, unless
/// <see cref="Entry.ListFirst"/>). Group is the client button: 0 Game, 1 Graphics, 2 Sound, 3 Controls.</summary>
public static class OwnPages
{
    /// <summary>One side-list entry: its page key (the tab's own number, or <see cref="GamePadKey"/>), the tab whose rows
    /// it shows, its label, the line under the label in its hover tooltip, and its client button.</summary>
    public readonly record struct Entry(int Key, OwnOptionTab Tab, string Label, string About, int Group, bool ListFirst = false);

    /// <summary>The key of the Gamepad Settings entry that holds the pad rows when the client has no pad page (feature 0xb5
    /// off): with 0xb5 they sit on the client's own pad page (<see cref="OwnOptionTab.GamePad"/>).</summary>
    public const int GamePadKey = (int)OwnOptionTab.Lighting + 1;

    public static readonly Entry[] Entries =
    {
        new((int)OwnOptionTab.Movement, OwnOptionTab.Movement, "Movement", "Ground, stairs, ropes and movement keys.", 0),
        new((int)OwnOptionTab.Combat, OwnOptionTab.Combat, "Combat", "Hit feedback, combat cues and skill effects.", 0),
        new((int)OwnOptionTab.Windows, OwnOptionTab.Windows, "Windows", "Windows, the minimap, message boxes and NPC talk.", 0),
        new((int)OwnOptionTab.Chat, OwnOptionTab.Chat, "Chat", "Chat timestamps, copying and the chat log.", 0),
        new((int)OwnOptionTab.Notifications, OwnOptionTab.Notifications, "Notifications", "Taskbar and desktop alerts, and what raises them.", 0),
        new((int)OwnOptionTab.Privacy, OwnOptionTab.Privacy, "Privacy", "Streamer mode and the Discord status.", 0),
        new((int)OwnOptionTab.Screenshots, OwnOptionTab.Screenshots, "Screenshots", "Screenshot format, details and folder.", 0),
        new((int)OwnOptionTab.Housing, OwnOptionTab.Housing, "Housing", "Save, load and clear your house layout.", 0),
        new((int)OwnOptionTab.Backup, OwnOptionTab.Backup, "Backup & Support", "Settings backup, bug reports, logs and setup.", 0),
        new((int)OwnOptionTab.Performance, OwnOptionTab.Performance, "Performance", "Frame rate limits and render quality.", 1),
        new((int)OwnOptionTab.HdrMonitor, OwnOptionTab.HdrMonitor, "HDR Monitor", "HDR output and its brightness.", 1),
        new((int)OwnOptionTab.Lighting, OwnOptionTab.Lighting, "Lighting", "Day and night, ray traced shadows and path tracing.", 1),
        new(GamePadKey, OwnOptionTab.GamePad, "Gamepad Settings", "Sticks, camera, rumble and button prompts for a gamepad.", 3, ListFirst: true),
        new((int)OwnOptionTab.Touch, OwnOptionTab.Touch, "Touch", "On-screen stick, skill buttons and camera for a touch screen.", 3),
    };

    /// <summary>A side-list entry's hover tooltip, in the form of the client's own entries: the label in the yellow
    /// title font, a small gap, then <paramref name="about"/>.</summary>
    public static string CategoryTooltip(string label, string about) =>
        "<FONT color='#FFD200' size='15' >" + OptionText.Text(label) + "</FONT>\n<FONT size='3'> </FONT>\n" + OptionText.Text(about);
}
