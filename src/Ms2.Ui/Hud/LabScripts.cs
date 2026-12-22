using System.Text;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Design Lab's script texts, one for each project id (our feature; the retail client keeps none). The console and the script
/// editor share it, and it is the one place that knows which own project the room holds. For each project it keeps what the player
/// typed and has not saved, and the script the server stores, as far as this client has seen it: a script it saved itself, or one the
/// server sent (<see cref="OnStored"/>, the Design Lab script extension). A stored script the client has not seen is unknown, and
/// <see cref="SaveQuestion"/> then asks before a save replaces it.
/// <para>Id 0 is the text typed while the room holds no own project; its stored script is always empty.</para>
/// </summary>
public sealed class LabScripts
{
    sealed class Entry
    {
        public string Name = "";
        /// <summary>The unsaved text, '\n' line ends; null when the box shows the stored script.</summary>
        public string Typed;
        /// <summary>The server's script; null when unknown.</summary>
        public string Stored;
        public int Version;        // 0: unknown
        public int Bytes = -1;     // the stored script's size by the server's list; -1: unknown
        public bool Foreign;       // the stored script became another one under the typed text
    }

    /// <summary>A save that waits for its answer (the server answers in order).</summary>
    public sealed record PendingSave(long Id, string Name, string Script, bool FromEditor, string FilePath, long Held)
    {
        internal int Runs { get; init; }
        internal bool RoomWasProjects { get; init; }
    }

    sealed record PendingLoad(int Runs, bool Revert);

    readonly Dictionary<long, Entry> entries = new();
    readonly Queue<PendingSave> saves = new();
    readonly Queue<PendingLoad> loads = new();
    int runs;             // scripts sent to run: the room keeps the last one, and a save without a script stores that
    int cleanRuns = -1;   // the value of runs at which the room's script was the held project's

    public LabScripts() => Reset();

    /// <summary>The held project, its text or what is known of its stored script changed (not raised for typing).</summary>
    public event Action Changed;

    /// <summary>The own project the room holds, 0 for none.</summary>
    public long HeldId { get; private set; }
    public string HeldName => HeldId == 0 ? "" : Of(HeldId).Name;

    Entry Of(long id)
    {
        if (!entries.TryGetValue(id, out var e)) entries[id] = e = id == 0 ? new Entry { Stored = "", Bytes = 0 } : new Entry();
        return e;
    }

    Entry Held => Of(HeldId);

    /// <summary>The held project's script as the editor shows it: the unsaved text, else the stored script, else nothing.</summary>
    public string Text => Held.Typed ?? Lines(Held.Stored) ?? "";
    /// <summary>Whether the held project has text that was not saved.</summary>
    public bool Unsaved => Held.Typed != null;
    /// <summary>Whether the server holds a script for the held project that this client has not seen.</summary>
    public bool Unknown => Held.Stored == null;
    /// <summary>Whether the stored script became another one while the player had typed text.</summary>
    public bool Foreign => Held.Foreign;
    /// <summary>The stored script's size in bytes, -1 when unknown.</summary>
    public int StoredBytes => Held.Bytes;
    /// <summary>A load's answer is awaited: the room may hold the other project already, so a save now would put it into this one.</summary>
    public bool Loading => loads.Count > 0;

    /// <summary>What a save of <see cref="Text"/> must ask first: null when it loses nothing the player has not seen.</summary>
    public string SaveQuestion =>
        !Unsaved ? null
        : Unknown ? GameMakerText.ReplaceUnknownAsk(StoredBytes)
        : Foreign ? GameMakerText.ReplaceForeignAsk
        : EraseQuestion(Text);

    /// <summary>The question before an empty script replaces the held project's stored one; null when nothing is lost.</summary>
    public string EraseQuestion(string script) => script.Length == 0 && Held.Stored != "" ? GameMakerText.EraseAsk : null;

    /// <summary>The editor's line about the stored script; null when the box shows it (or the player's own change of it).</summary>
    public string Status =>
        Unknown ? (Unsaved ? GameMakerText.EditorForeign : GameMakerText.EditorUnknown(StoredBytes))
        : Foreign ? GameMakerText.EditorForeign
        : null;

    static string Lines(string s) => s == null || s.IndexOf('\r') < 0 ? s : s.Replace("\r\n", "\n").Replace('\r', '\n');

    /// <summary>The editor's text after a change of it. The stored script typed again is no change.</summary>
    public void Type(string text)
    {
        var e = Held;
        text = Lines(text ?? "");
        bool same = e.Stored == null ? text.Length == 0 : text == Lines(e.Stored);
        e.Typed = same ? null : text;
        if (same) e.Foreign = false;
    }

    // ---- what the console sends ----

    /// <summary>A save went out. <paramref name="script"/> null: the server stores the script its room holds.</summary>
    public void SaveSent(long id, string name, byte[] script, bool fromEditor = false, string filePath = "") =>
        saves.Enqueue(new PendingSave(id, name, script == null ? null : Encoding.UTF8.GetString(script), fromEditor, filePath, HeldId)
        {
            Runs = runs,
            // an unanswered load, or save of another project, changes the room's script before the server reads this save
            RoomWasProjects = cleanRuns == runs && loads.Count == 0 && saves.All(p => p.Id == HeldId),
        });

    /// <summary>A load went out. <paramref name="revert"/>: the player agreed to drop the project's unsaved text.</summary>
    public void LoadSent(bool revert) => loads.Enqueue(new PendingLoad(runs, revert));

    /// <summary>A script went out to run. True when the server keeps it as the room's: one of several lines; a single line is a
    /// console command, which leaves the room's script.</summary>
    public bool RunSent(byte[] script)
    {
        if (Array.IndexOf(script, (byte)'\n') < 0) return false;
        runs++;
        return true;
    }

    // ---- what the server answers ----

    /// <summary>A List, Save, Load or Delete answer. Gives the save it answers, null for another answer.</summary>
    public PendingSave OnReply(UgdReply r)
    {
        PendingSave save = null;
        PendingLoad load = null;
        if (r.Sub == UgdSub.Save) saves.TryDequeue(out save);
        else if (r.Sub == UgdSub.Load) loads.TryDequeue(out load);
        if (!r.Ok || r.Malformed) return save;
        switch (r.Sub)
        {
            case UgdSub.List: Listed(r); break;
            case UgdSub.Save: Saved(r, save); break;
            case UgdSub.Load: Loaded(r, load); break;
            case UgdSub.Delete:
                entries.Remove(r.Id);
                if (r.Id == HeldId) Hold(0);
                break;
            default: return save;
        }
        Changed?.Invoke();
        return save;
    }

    void Hold(long id)
    {
        if (id == HeldId) return;
        HeldId = id;
        cleanRuns = -1;
    }

    void Listed(UgdReply r)
    {
        var keep = new HashSet<long> { 0, r.HeldId };
        foreach (var p in r.Projects)
        {
            keep.Add(p.Id);
            var e = Of(p.Id);
            e.Name = p.Name;
            if (e.Version != p.Version || (e.Stored != null && Encoding.UTF8.GetByteCount(e.Stored) != p.ScriptBytes)) Forget(e);
            e.Version = p.Version;
            e.Bytes = p.ScriptBytes;
            if (p.ScriptBytes == 0 && e.Stored == null) Store(e, "");
        }
        foreach (long id in entries.Keys.Where(id => !keep.Contains(id)).ToArray()) entries.Remove(id);
        Hold(r.HeldId);
    }

    void Saved(UgdReply r, PendingSave save)
    {
        var source = Of(save?.Id == 0 ? save.Held : r.Id);
        var e = Of(r.Id);
        if (source != e && e.Typed == null && source.Typed != null)
        {
            // a new project from this room: the unsaved text goes along (and leaves the text of no project)
            e.Typed = source.Typed;
            e.Foreign = source.Foreign;
            if (save.Held == 0) source.Typed = null;
        }
        if (save?.Script is { } script)
        {
            // the player went back to the text before this save while it was on its way: that text is the unsaved one now
            if (save.FromEditor && e.Typed == null && (Lines(e.Stored) ?? "") is var back && back != Lines(script)) e.Typed = back;
            Store(e, script, save.FromEditor);
        }
        else if (e.Stored == null || e.Version != r.Version)   // else the server sent the script it stored before this answer
        {
            if (save is { RoomWasProjects: true } && source.Stored is { } own) Store(e, own);
            else Forget(e);
        }
        e.Version = r.Version;
        if (save is { Name.Length: > 0 }) e.Name = save.Name;
        HeldId = r.Id;
        cleanRuns = save?.Runs ?? -1;
    }

    void Loaded(UgdReply r, PendingLoad load)
    {
        var e = Of(r.Id);
        if (e.Version != r.Version) Forget(e);
        e.Version = r.Version;
        if (load is { Revert: true } && e.Stored != null) { e.Typed = null; e.Foreign = false; }
        HeldId = r.Id;
        cleanRuns = load?.Runs ?? -1;
    }

    /// <summary>The server's script of a project (the Design Lab script extension; it comes before the answer it belongs to).</summary>
    public void OnStored(long id, int version, string script)
    {
        if (id == 0) return;
        var e = Of(id);
        Store(e, script);
        e.Version = version;
        Changed?.Invoke();
    }

    /// <summary>The stored script is <paramref name="script"/> now. Typed text over another stored script no longer follows from it.</summary>
    static void Store(Entry e, string script, bool fromTyped = false)
    {
        string old = e.Stored;
        e.Stored = script;
        e.Bytes = Encoding.UTF8.GetByteCount(script);
        if (fromTyped || script.Length == 0) e.Foreign = false;
        else if (e.Typed != null && old != script) e.Foreign = true;
        if (e.Typed != null && e.Typed == Lines(script)) { e.Typed = null; e.Foreign = false; }
    }

    /// <summary>The server stores another script than the known one: the known text stays in the box as unsaved text.</summary>
    static void Forget(Entry e)
    {
        if (e.Stored is { Length: > 0 } known) e.Typed ??= Lines(known);
        e.Stored = null;
        e.Bytes = -1;
        e.Foreign = false;
    }

    // ---- the ways out of a room ----

    /// <summary>The room holds no own project any more (a published entry came into it).</summary>
    public void HoldNone()
    {
        Hold(0);
        cleanRuns = -1;
        Changed?.Invoke();
    }

    /// <summary>The player left the room (another field, a lost link): nothing is held and no answer is awaited; the texts stay.</summary>
    public void LeaveRoom()
    {
        saves.Clear();
        loads.Clear();
        HoldNone();
    }

    /// <summary>The session ended: every text goes.</summary>
    public void Reset()
    {
        entries.Clear();
        LeaveRoom();
    }
}
