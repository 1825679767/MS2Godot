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

    public override string Label => "Accessibility";
    public override string Tooltip => "Text size, speech and vision aids";
}
