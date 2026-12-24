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
    public const int NameLength = 40, AddressLength = 80;

    sealed class Seen { public ServerState State; public int Ms, Run; }

    readonly ServerList list;
    readonly string path;
    readonly List<Seen> seen = new();
    readonly CancellationTokenSource life = new();

    public ServerBrowser(ServerList list, string path)
    {
        (this.list, this.path) = (list, path);
        for (int i = 0; i < list.Count; i++) seen.Add(new Seen());
        Order();
        Chosen = list.Count > 0 ? 0 : -1;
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

    void ChooseEntry(int entry) => Chosen = Array.IndexOf(rows, entry);

    ServerEntry At(int row) => list.Entries[rows[row]];
    Seen SeenAt(int row) => seen[rows[row]];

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
    public int Pending { get; private set; }

    /// <summary>Asks every server again.</summary>
    public void Refresh()
    {
        for (int i = 0; i < seen.Count; i++) Ask(i);
        Tell();
    }

    async void Ask(int entry)
    {
        var s = seen[entry];
        var e = list.Entries[entry];
        int run = ++s.Run;
        // a server that is known to be up keeps its signal until the new one is there
        if (s.State != ServerState.Up) s.State = ServerState.Asking;
        Pending++;
        var answer = await Probe(e.Host, e.Port, life.Token);
        Pending--;
        if (life.IsCancellationRequested || s.Run != run) return;
        (s.State, s.Ms) = (answer.Up ? ServerState.Up : ServerState.Down, answer.Ms);
        int at = seen.IndexOf(s);
        if (at >= 0 && list.Learn(at, answer.Kind)) learned = true;
        if (Pending == 0 && learned) { learned = false; list.Save(path, out _); }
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
        list.Save(path, out _);         // only the mark of the last one is lost when this fails
        Connecting?.Invoke(e.Host, e.Port);
    }

    public void PlaySingle() => SinglePlayer?.Invoke();
    public void OpenOptions() => Options?.Invoke();

    // ---- what is asked

    public ServerAsk Question { get; private set; }
    /// <summary>What stands in the two fields.</summary>
    public string NameText = "", AddressText = "";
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
                seen.Add(new Seen());
                Kept(list.Count - 1);
                Ask(list.Count - 1);
                break;
            case ServerAsk.Edit:
                int entry = rows[Chosen];
                var was = list.Entries[entry];
                if (!list.Edit(entry, NameText, AddressText, out problem)) { Wrong(problem); return; }
                bool moved = was.Address != list.Entries[entry].Address;
                if (moved) seen[entry] = new Seen();
                Kept(entry);
                if (moved) Ask(entry);
                break;
            case ServerAsk.Remove:
                int gone = rows[Chosen], row = Chosen;
                list.RemoveAt(gone);
                seen.RemoveAt(gone);
                Kept(-1);
                Chosen = Math.Min(row, Count - 1);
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

    /// <summary>The list is saved and the question goes; the note says when it could not be saved.</summary>
    void Kept(int entry)
    {
        bool saved = list.Save(path, out string problem);
        Order();
        ChooseEntry(entry);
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
