using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The Design Lab console's own English text (our feature: the client has no project row, so its string tables hold none): the button
/// labels, the notice for each answer code of the server's Ugd project reply, and the two confirm questions. Kept in one table so
/// the console, its tests and a later translation read the same place.
/// </summary>
public static class GameMakerText
{
    public const string Save = "Save", Load = "Load", Start = "Start", Stop = "Stop", Rename = "Rename", Delete = "Delete";

    /// <summary>The name box is empty where a name is needed (a first save, a rename): nothing is sent.</summary>
    public const string NameNeeded = "Type a project name in the box first.";
    /// <summary>Save between a Load and its answer: nothing is sent.</summary>
    public const string StillLoading = "The project is still loading. Try again in a moment.";
    /// <summary>The list line when the account holds no project.</summary>
    public const string NoProjects = "No projects saved yet.";
    /// <summary>The Start question when cubes were placed or removed since the last save or load.</summary>
    public const string StartDropsCubes = "Start puts the saved project back and removes the cubes you placed since the last save. Start anyway?";
    /// <summary>The Load question under the same condition.</summary>
    public const string LoadDropsCubes = "Loading replaces the cubes in this room, and the ones you placed since the last save are lost. Load anyway?";
    /// <summary>The Load question when the held project is loaded again over script text that was not saved, alone or with the cubes'.</summary>
    public const string LoadDropsText = "Loading this project again puts its saved script back, and the script text you did not save is lost. Load anyway?";
    public const string LoadDropsBoth = "Loading replaces the cubes in this room and puts the saved script back. The cubes and the script text you did not save are lost. Load anyway?";
    /// <summary>The question before a project is deleted.</summary>
    public const string DeleteAsk = "Delete this project? This cannot be undone.";

    /// <summary>The result codes the server's reply carries, with their notice. Ok is not here: its notice depends on the request.</summary>
    static readonly Dictionary<UgdCode, string> refusals = new()
    {
        [UgdCode.Name] = "That project name cannot be used. Use 1 to 30 letters or numbers.",
        [UgdCode.Script] = "The script is too long to keep in a project.",
        [UgdCode.Cubes] = "Too many cubes for one project.",
        [UgdCode.Full] = "You already have the most projects. Delete one first.",
        [UgdCode.NotFound] = "That project no longer exists.",
        [UgdCode.Failed] = "The project could not be stored. Try again.",
        [UgdCode.NotYourLab] = "Projects work only inside your own Design Lab.",
        [UgdCode.NoProject] = "Save or load a project first.",
        [UgdCode.ScriptError] = "The project's script did not start.",
        [UgdCode.TooSoon] = "Wait a moment, then try again.",
        [UgdCode.TooOften] = "You can publish once every 10 minutes.",
        [UgdCode.Description] = DescriptionRule,
        [UgdCode.NotCleared] = "Clear this version of the project first.",
        [UgdCode.AlreadyRated] = "You already rated this version.",
        [UgdCode.Score] = "A rating is 1-5.",
        [UgdCode.OwnEntry] = "That is your own project.",
        [UgdCode.AlreadyReported] = "You already reported this project.",
        [UgdCode.Reason] = "Give a report reason of 1-5.",
        [UgdCode.Hidden] = "This published project is hidden.",
        [UgdCode.NotGm] = "Only a GM may hide or unhide a published project.",
        [UgdCode.PublishedHeld] = "A published project is played, not saved. Load one of your own projects first.",
        [UgdCode.Search] = SearchRule,
    };

    // ---- Published projects (publish from the console, the browse dialog, the script editor) ----

    public const string Publish = "Publish", Browse = "Browse", Editor = "Script", Play = "Play", Rate = "Rate", Report = "Report",
        Withdraw = "Withdraw", Hide = "Hide", Unhide = "Unhide", Cancel = "Cancel", Search = "Search", Clear = "Clear";

    /// <summary>The longest description and search the server takes (UgdPublishRules.MaxDescriptionLength, MaxSearchLength).</summary>
    public const int MaxDescription = 200, MaxSearch = 30;
    /// <summary>The refusal of a description over <see cref="MaxDescription"/> or not one line (also shown before sending).</summary>
    public const string DescriptionRule = "A description is at most 200 characters on one line.";
    /// <summary>The refusal of a search over <see cref="MaxSearch"/> characters (also shown before sending).</summary>
    public const string SearchRule = "A search is at most 30 characters.";
    /// <summary>The line above the description box of a publish.</summary>
    public static string DescriptionOf(string name) => $"Description of {name} (one line, up to 200 characters):";

    /// <summary>The description the server keeps (UgdPublishRules.Description): trimmed, at most <see cref="MaxDescription"/>
    /// characters and no control character; null when it breaks the rule (nothing is sent then).</summary>
    public static string CleanDescription(string text)
    {
        string t = (text ?? "").Trim();
        if (t.Length > MaxDescription) return null;
        foreach (char c in t) if (char.IsControl(c)) return null;
        return t;
    }

    /// <summary>The search the server takes (UgdPublishRules.Search): trimmed, at most <see cref="MaxSearch"/> characters; null when longer.</summary>
    public static string CleanSearch(string text)
    {
        string t = (text ?? "").Trim();
        return t.Length > MaxSearch ? null : t;
    }

    /// <summary>The browse dialog's title and its column heads.</summary>
    public const string BrowseTitle = "Published Projects", AuthorHead = "Author", ProjectHead = "Project", RatingHead = "Rating";
    /// <summary>The sort tabs, in UgdBrowseSort order.</summary>
    public static readonly string[] Sorts = { "Newest", "Top Rated", "Friends", "Mine" };
    /// <summary>The report reasons, in UgdReportReason order (1-5).</summary>
    public static readonly string[] Reasons = { "Offensive", "Copied", "Broken", "Spam", "Other" };
    /// <summary>The page of the browse dialog when no entry is selected, and when the page is empty.</summary>
    public const string PickEntry = "Select a published project to see it here.";
    public const string NoEntries = "No published projects here.";
    /// <summary>The line above the score buttons, and above the reason buttons.</summary>
    public const string RateAsk = "Your rating for this version:", ReportAsk = "Why do you report this project?";

    /// <summary>The rating column: the average with one decimal and the count, or a dash with none.</summary>
    public static string Rating(int count, short average100) =>
        count <= 0 ? "-" : $"{(average100 / 100.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} ({count})";

    /// <summary>The list column of the project: its name, marked when hidden (only the own list shows hidden ones).</summary>
    public static string EntryName(UgdPublishedEntry e) => e.Hidden ? $"[Hidden] {e.Name}" : e.Name;

    /// <summary>The lines of the selected entry's page under its name and author: the description, then the facts.</summary>
    public static IEnumerable<string> EntryLines(UgdPublishedEntry e)
    {
        if (e.Hidden) yield return "Hidden: only you and GMs can see or play it.";
        yield return e.Description.Length > 0 ? e.Description : "(no description)";
        yield return "";
        yield return $"Version {e.Version}, {e.Cubes} cubes, script {e.ScriptBytes} B";
        yield return e.RatingCount <= 0 ? "Not rated yet" : $"Rating {Rating(e.RatingCount, e.Average100)}";
        yield return e.Clears == 1 ? "Cleared once" : $"Cleared {e.Clears} times";
        if (e.ClearedByMe)
            yield return e.MyScore > 0 ? $"You cleared this version and rated it {e.MyScore}." : "You cleared this version. You can rate it.";
        else
            yield return "Clear this version to rate it.";
    }

    /// <summary>The publish date of an entry (UTC, unix seconds), as the date column of the mail page.</summary>
    public static string Date(long unixSeconds) =>
        DateTimeOffset.FromUnixTimeSeconds(Math.Max(0, unixSeconds)).UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    // ---- Script editor ----

    /// <summary>The editor's title: the project it saves into.</summary>
    public static string EditorTitle(string project) => $"Script: {project}";
    /// <summary>The byte counter under the script (UTF-8 bytes, the limit the server and the console take).</summary>
    public static string Bytes(int used, int max) => $"{used} / {max} B";
    /// <summary>The script is over the limit: nothing is sent.</summary>
    public static string TooLarge(int max) => $"The script is over {max} bytes. Shorten it before saving.";
    /// <summary>The editor's line under the counter: no error yet, or the server's errors since the last save or start.</summary>
    public const string NoErrors = "No script errors.", ErrorsHead = "Script errors:";
    /// <summary>The editor opens on a project that is held: a first save needs a name (the console's box).</summary>
    public const string EditorNeedsProject = "Save or load a project in the console first, then open the script.";
    /// <summary>Save or Run while the console is closed (it opens again at the next entry of the lab): nothing is sent.</summary>
    public const string EditorNeedsConsole = "The console is closed, so nothing was sent. Enter your design lab again to open it.";
    /// <summary>Save with no change since the last save or load: nothing is sent.</summary>
    public const string EditorNothingChanged = "The script has no changes to save.";
    static string Size(int bytes) => bytes < 0 ? "" : $" ({bytes} bytes)";
    /// <summary>The editor's line for a project whose stored script this client has not seen.</summary>
    public static string EditorUnknown(int bytes) => $"The saved script of this project{Size(bytes)} is not loaded here, so the box is empty.";
    /// <summary>The editor's line when the stored script is another one than the text in the box was made from.</summary>
    public const string EditorForeign = "The project's saved script is not the text in the box.";
    /// <summary>The questions before a save replaces a stored script the player has not seen, or removes it.</summary>
    public static string ReplaceUnknownAsk(int bytes) => $"This project already has a saved script{Size(bytes)} that this window does not show. Replace it with the text in the box?";
    public const string ReplaceForeignAsk = "The project's saved script changed after you started typing. Replace it with the text in the box?";
    public const string EraseAsk = "The new script is empty. Remove the project's saved script?";
    /// <summary>The editor's Save and Open file buttons.</summary>
    public const string OpenFile = "Open file";
    /// <summary>The editor's button that runs the typed script now (the console's script path).</summary>
    public const string Run = "Run";

    /// <summary>The pager under a list of more projects than one page holds.</summary>
    public const string PagePrev = "Prev", PageNext = "Next";
    public static string Page(int page, int pages) => $"Page {page} of {pages}";

    /// <summary>The notice for an answer that came with no known code (a newer server).</summary>
    public static string Unknown(byte code) => $"The Design Lab answered with an unknown result ({code}).";

    /// <summary>The notice for an answer whose body does not fit its layout (it changes nothing).</summary>
    public const string Unreadable = "The Design Lab sent an answer this client cannot read.";

    /// <summary>The notice an answer shows: null when it shows none. A list only refreshes the rows. The server already puts a notice of its
    /// own, with the details, in the chat for a saved, loaded, stopped, renamed or deleted project, so an Ok for those shows nothing here;
    /// an Ok for a start has no server notice, so it keeps ours. A refusal always shows our text.</summary>
    public static string For(UgdReply r)
    {
        if (r.Malformed) return Unreadable;
        if (r.Ok) return r.Sub == UgdSub.Start ? "Script started." : null;
        return refusals.TryGetValue((UgdCode)r.Code, out var text) ? text : Unknown(r.Code);
    }

    /// <summary>The line of one project in the list: its name, cubes and the script size.</summary>
    public static string Row(UgdProjectInfo p, bool held) =>
        $"{(held ? "> " : "")}{p.Name}  ({p.Cubes} cubes, {p.ScriptBytes} B)";
}
