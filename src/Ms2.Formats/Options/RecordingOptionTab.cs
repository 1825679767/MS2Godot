using System;
using System.Collections.Generic;

namespace Ms2.Formats.Options;

/// <summary>The writes a client page's fill makes, kept per control instead of reaching the movie; reads still come from
/// the real tab. A per-row reset fills the page from its defaults into this tab, then replays the writes for that row
/// on the real tab.</summary>
internal sealed class RecordingOptionTab : IOptionTab
{
    readonly IOptionTab inner;
    readonly List<(string Name, Action<IOptionTab> Write)> writes = new();
    public RecordingOptionTab(IOptionTab inner) => this.inner = inner;

    void Add(string name, Action<IOptionTab> write) => writes.Add((name ?? "", write));

    /// <summary>True when <paramref name="written"/> is control <paramref name="control"/> or a part of it ("clip.child").</summary>
    internal static bool SameRow(string written, string control) =>
        string.Equals(written, control, StringComparison.Ordinal)
        || written.StartsWith(control + ".", StringComparison.Ordinal)
        || control.StartsWith(written + ".", StringComparison.Ordinal);

    /// <summary>Replays the recorded writes for any of <paramref name="controls"/> on <paramref name="target"/>, in order;
    /// the number replayed.</summary>
    public int Replay(IOptionTab target, IReadOnlyCollection<string> controls)
    {
        int n = 0;
        foreach (var (name, write) in writes)
        {
            bool hit = false;
            foreach (var c in controls) if (SameRow(name, c)) { hit = true; break; }
            if (!hit) continue;
            write(target);
            n++;
        }
        return n;
    }

    public bool Wrote(string control)
    {
        foreach (var (name, _) in writes) if (SameRow(name, control)) return true;
        return false;
    }

    public bool? IsSelected(string name) => inner.IsSelected(name);
    public void SetSelected(string name, bool selected) => Add(name, t => t.SetSelected(name, selected));
    public float? GetValue(string name) => inner.GetValue(name);
    public void SetValue(string name, float value) => Add(name, t => t.SetValue(name, value));
    public void SetRange(string name, float minimum, float maximum) => Add(name, t => t.SetRange(name, minimum, maximum));
    public bool TakeOwnSliderChanged() => false;
    public int? GetSelectedIndex(string name) => inner.GetSelectedIndex(name);
    public void SetSelectedIndex(string name, int index) => Add(name, t => t.SetSelectedIndex(name, index));
    public string GetText(string name) => inner.GetText(name);
    public void SetText(string name, string text) => Add(name, t => t.SetText(name, text));
    public void SetEnabled(string name, bool enabled) => Add(name, t => t.SetEnabled(name, enabled));
    public bool SetItemRows(string name, IReadOnlyList<(string Label, int Index)> rows)
    {
        Add(name, t => t.SetItemRows(name, rows));
        return true;
    }
    public void SetMenuRowCount(string name, int rows) => Add(name, t => t.SetMenuRowCount(name, rows));
    public int? GetSelectedItemIndex(string name) => inner.GetSelectedItemIndex(name);
    public bool SetKeyRows(int category, int tabType, IReadOnlyList<KeyRow> rows) => true;
    public void SetKeyFilter(int tabType, string text) { }
    public bool SetClipShown(string name, bool shown)
    {
        Add(name, t => t.SetClipShown(name, shown));
        return true;
    }
    public bool SetResolutionRows(string name, IReadOnlyList<ResolutionRow> rows, int selected)
    {
        Add(name, t => t.SetResolutionRows(name, rows, selected));
        return true;
    }
    public int GetResolution(int tabType) => inner.GetResolution(tabType);
}
