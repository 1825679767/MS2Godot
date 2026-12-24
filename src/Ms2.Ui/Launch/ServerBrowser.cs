using System.Globalization;
using Ms2.Formats.Options;

namespace Ms2.Ui.Launch;

public enum ServerState { Unasked, Asking, Up, Down }

/// <summary>What the page asks the player over its list.</summary>
public enum ServerAsk { None, Add, Edit, Remove, Down, Quit }

/// <summary>
/// The page before the login, without its looks: the saved servers and how they answered, the chosen one, what is asked, and what
/// each button does. The window, the phone page and the plain page (without the client's art) all show this one.
/// All of it runs on the thread that made it; only the asking of the servers does not.
/// </summary>
public sealed class ServerBrowser
{
    /// <summary>The longest name and address the fields take.</summary>
    public const int NameLength = 40, AddressLength = 253 + 6;        // a host name has at most 253 letters

    /// <summary>What is known of a server at the address it had then.</summary>
    sealed class Seen(string address) { public readonly string Address = address; public ServerState State; public int Ms; }

    readonly ServerList list;
    readonly string path;
    readonly Dictionary<int, Seen> seen = new();
    readonly CancellationTokenSource life = new();

    public ServerBrowser(ServerList list, string path)
    {
        (this.list, this.path) = (list, path);
        Chosen = -1;
        Follow(null);
    }

    // ---- what it is told and what it tells

    /// <summary>A text by its key (<see cref="LaunchText"/>).</summary>
    public Func<string, string> Text = key => LaunchText.Of(key);
    public Func<bool> Streaming = () => false;
    public Func<DateTime> Now = () => DateTime.UtcNow;
    public Func<string, int, CancellationToken, Task<ServerAnswer>> Probe = ServerProbe.Ask;
    /// <summary>Something that shows is different now.</summary>
    public Action Changed;
    /// <summary>A question came up or went.</summary>
    public Action Asked;
    public Action<string, int> Connecting;
    public Action SinglePlayer, Options, Quitting;
    /// <summary>What the system said when the list could not be written: for the log, the page has its own words.</summary>
    public Action<string> NotSaved;

    void Tell() => Changed?.Invoke();

    // ---- the list: the last used server stands first, the others as they were added

    int[] rows = Array.Empty<int>();
    int last = -1;
    public int Count => rows.Length;
    /// <summary>The chosen row, -1 for none.</summary>
    public int Chosen { get; private set; }

    void Order()
    {
        last = list.LastUsed;
        rows = new int[list.Count];
        int n = 0;
        if (last >= 0) rows[n++] = last;
        for (int i = 0; i < rows.Length; i++) if (i != last) rows[n++] = i;
    }

    /// <summary>
    /// The rows as the list has them now, with the entry of this number chosen, or the row that stands in its place when it is gone.
    /// Returns the entries nothing is known of. Another client's changes come in with each save, so any row can be another one after it.
    /// </summary>
    List<ServerEntry> Follow(int? chosen)
    {
        var fresh = new List<ServerEntry>();
        foreach (var e in list.Entries)
        {
            if (seen.TryGetValue(e.Id, out var s) && s.Address == e.Address) continue;
            seen[e.Id] = new Seen(e.Address);
            fresh.Add(e);
        }
        foreach (int id in seen.Keys.Where(id => list.Entries.All(e => e.Id != id)).ToList()) seen.Remove(id);
        Order();
        int at = chosen is { } wanted ? Array.FindIndex(rows, r => list.Entries[r].Id == wanted) : -1;
        Chosen = at >= 0 ? at : Math.Min(Math.Max(Chosen, 0), Count - 1);
        // the row a question was about is gone
        if (at < 0 && chosen != null && Question is ServerAsk.Edit or ServerAsk.Remove or ServerAsk.Down) Open(ServerAsk.None);
        return fresh;
    }

    int? ChosenId => Chosen < 0 ? null : At(Chosen).Id;

    /// <summary>Writes the list, and shows what another client changed in it.</summary>
    bool Save(int? chosen, out string problem)
    {
        bool saved = list.Save(path, out problem);
        foreach (var e in Follow(chosen)) Ask(e);
        return saved;
    }

    ServerEntry At(int row) => list.Entries[rows[row]];
    Seen SeenAt(int row) => seen[At(row).Id];

    /// <summary>The number of the server in this row: it keeps it when the rows change.</summary>
    public int IdOf(int row) => At(row).Id;
    public bool IsLast(int row) => rows[row] == last;
    public ServerState StateOf(int row) => SeenAt(row).State;
    public int MsOf(int row) => SeenAt(row).Ms;
    public ServerKind KindOf(int row) => At(row).Kind;

    /// <summary>The name to show. While streaming every row has the same one and its number.</summary>
    public string NameOf(int row) => Streaming() ? StreamerMode.WorldName(At(row).Name, true) + " " + (row + 1).ToString(CultureInfo.InvariantCulture) : At(row).Name;
    public string AddressOf(int row) => StreamerMode.ServerAddress(At(row).Address, Streaming());
    public string KindText(int row) => At(row).Kind switch { ServerKind.Korean => Text(LaunchText.Korean), ServerKind.Global => Text(LaunchText.Global), _ => "" };
    public string StateText(int row) => StateOf(row) switch
    {
        ServerState.Up => Text(LaunchText.Up), ServerState.Down => Text(LaunchText.Down), ServerState.Asking => Text(LaunchText.Checking), _ => "",
    };
    public string MsText(int row) => StateOf(row) == ServerState.Up ? string.Format(CultureInfo.InvariantCulture, Text(LaunchText.Ms), Math.Max(1, MsOf(row))) : "";

    public const int Bars = 4;
    /// <summary>How many of the four bars of the signal are lit: all up to 80 ms, one from 250 on.</summary>
    public int BarsOf(int row) => StateOf(row) != ServerState.Up ? 0 : MsOf(row) switch { <= 80 => 4, <= 150 => 3, <= 250 => 2, _ => 1 };

    public void Choose(int row)
    {
        if (row < 0 || row >= Count || row == Chosen) return;
        Chosen = row;
        Say(null);
        Tell();
    }

    /// <summary>The next row that way; false at the list's end.</summary>
    public bool Step(int by)
    {
        int to = Math.Clamp(Chosen + by, 0, Count - 1);
        if (Count == 0 || to == Chosen) return false;
        Choose(to);
        return true;
    }

    // ---- the note under the list

    /// <summary>What went wrong or why something cannot be done, "" for nothing.</summary>
    public string Note { get; private set; } = "";
    void Say(string key) => Note = key == null ? "" : Text(key);

    // ---- asking the servers

    /// <summary>Servers that have not answered yet.</summary>
    public int Pending => open.Count;

    /// <summary>Asks every server again.</summary>
    public void Refresh()
    {
        foreach (var e in list.Entries.ToList()) Ask(e);
        Tell();
    }

    /// <summary>The addresses asked right now. A server gets one question at a time, however often it stands in the list or is asked for.</summary>
    readonly HashSet<string> open = new(StringComparer.OrdinalIgnoreCase);

    async void Ask(ServerEntry e)
    {
        if (!seen.TryGetValue(e.Id, out var s)) return;     // another client removed it while the others were asked
        // a server that is known to be up keeps its signal until the new one is there
        if (s.State != ServerState.Up) s.State = ServerState.Asking;
        if (!open.Add(e.Address)) return;       // the answer under way is for this row too
        var answer = await Probe(e.Host, e.Port, life.Token);
        open.Remove(e.Address);
        if (life.IsCancellationRequested) return;
        for (int i = 0; i < list.Count; i++)
        {
            var row = list.Entries[i];
            if (!string.Equals(row.Address, e.Address, StringComparison.OrdinalIgnoreCase) || !seen.TryGetValue(row.Id, out s)) continue;
            (s.State, s.Ms) = (answer.Up ? ServerState.Up : ServerState.Down, answer.Ms);
            learned |= list.Learn(i, answer.Kind);
        }
        if (Pending == 0 && learned) { learned = false; Save(ChosenId, out _); }
        Tell();
    }
    bool learned;

    /// <summary>The page goes: whatever still answers is not heard.</summary>
    public void Close()
    {
        life.Cancel();
        Changed = Asked = null;
    }

    // ---- the buttons

    /// <summary>To the chosen server. One that did not answer may still take the player: that is asked first.</summary>
    public void Connect()
    {
        if (Chosen < 0) { Say(LaunchText.Choose); Tell(); return; }
        if (StateOf(Chosen) == ServerState.Down) Open(ServerAsk.Down); else Join();
    }

    void Join()
    {
        var e = At(Chosen);
        list.Use(rows[Chosen], Now());
        list.Save(path, out _);         // only the mark of the last one is lost when this fails; the page goes now
        Connecting?.Invoke(e.Host, e.Port);
    }

    public void PlaySingle() => SinglePlayer?.Invoke();
    public void OpenOptions() => Options?.Invoke();

    // ---- what is asked

    public ServerAsk Question { get; private set; }
    /// <summary>What stands in the two fields.</summary>
    public string NameText = "", AddressText = "";
    /// <summary>How long a name the field takes: one from the file can be longer than a new one, and is not cut by an edit.</summary>
    public int NameRoom { get; private set; } = NameLength;
    /// <summary>What is wrong with them, "" for nothing.</summary>
    public string Error { get; private set; } = "";
    public bool HasFields => Question is ServerAsk.Add or ServerAsk.Edit;

    public string QuestionTitle => Question switch { ServerAsk.Add => Text(LaunchText.AddTitle), ServerAsk.Edit => Text(LaunchText.EditTitle), _ => "" };
    public string QuestionText => Question switch
    {
        ServerAsk.Remove => string.Format(CultureInfo.InvariantCulture, Text(LaunchText.AskRemove), NameOf(Chosen)),
        ServerAsk.Down => string.Format(CultureInfo.InvariantCulture, Text(LaunchText.AskDown), NameOf(Chosen)),
        ServerAsk.Quit => Text(LaunchText.AskQuit), _ => "",
    };
    public string YesText => Text(Question switch { ServerAsk.Add => LaunchText.Add, ServerAsk.Edit => LaunchText.Save, ServerAsk.Remove => LaunchText.Remove, ServerAsk.Down => LaunchText.Connect, _ => LaunchText.Quit });
    public string NoText => Text(LaunchText.Cancel);

    void Open(ServerAsk what, string name = "", string address = "")
    {
        (Question, NameText, AddressText, Error) = (what, name, address, "");
        NameRoom = Math.Max(NameLength, name.Length);
        Say(null);
        Asked?.Invoke();
        Tell();
    }

    public void AskAdd() => Open(ServerAsk.Add);

    public void AskEdit()
    {
        if (Chosen < 0) { Say(LaunchText.Choose); Tell(); return; }
        // the dialog would show the address on a stream
        if (Streaming()) { Say(LaunchText.Streamer); Tell(); return; }
        Open(ServerAsk.Edit, At(Chosen).Name, At(Chosen).Address);
    }

    public void AskRemove()
    {
        if (Chosen < 0) { Say(LaunchText.Choose); Tell(); return; }
        Open(ServerAsk.Remove);
    }

    public void AskQuit() => Open(ServerAsk.Quit);

    /// <summary>Esc, a pad's B, the device's back button: a question gets its no, and the page asks whether to quit.</summary>
    public void Back() { if (Question != ServerAsk.None) No(); else AskQuit(); }

    public void No()
    {
        if (Question == ServerAsk.None) return;
        Open(ServerAsk.None);
    }

    public void Yes()
    {
        string problem = null;
        switch (Question)
        {
            case ServerAsk.Add:
                if (!list.Add(NameText, AddressText, out problem)) { Wrong(problem); return; }
                Kept(list.Entries[^1].Id);
                break;
            case ServerAsk.Edit:
                if (!list.Edit(rows[Chosen], NameText, AddressText, out problem)) { Wrong(problem); return; }
                Kept(ChosenId);
                break;
            case ServerAsk.Remove:
                list.RemoveAt(rows[Chosen]);
                Kept(null);
                break;
            case ServerAsk.Down:
                No();
                Join();
                return;
            case ServerAsk.Quit:
                No();
                Quitting?.Invoke();
                return;
        }
        Tell();
    }

    void Wrong(string problem) { Error = Text(problem); Tell(); }

    /// <summary>The list is saved and the question goes; the note says when it could not be saved. A server that is new, or has another
    /// address now, is asked.</summary>
    void Kept(int? chosen)
    {
        bool saved = Save(chosen, out string problem);
        Open(ServerAsk.None);
        if (saved) return;
        Say(problem);
        if (list.SaveError != null) NotSaved?.Invoke(list.SaveError);
    }

    /// <summary>Streamer mode went on or off.</summary>
    public void StreamingChanged()
    {
        if (Streaming() && Question == ServerAsk.Edit) No();
        Tell();
    }
}
