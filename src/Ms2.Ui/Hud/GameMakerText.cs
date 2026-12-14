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
    /// <summary>The list line when the account holds no project.</summary>
    public const string NoProjects = "No projects saved yet.";
    /// <summary>The Start question when cubes were placed or removed since the last save or load.</summary>
    public const string StartDropsCubes = "Start puts the saved project back and removes the cubes you placed since the last save. Start anyway?";
    /// <summary>The Load question under the same condition.</summary>
    public const string LoadDropsCubes = "Loading replaces the cubes in this room, and the ones you placed since the last save are lost. Load anyway?";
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
    };

    /// <summary>The pager under a list of more projects than one page holds.</summary>
    public const string PagePrev = "Prev", PageNext = "Next";
    public static string Page(int page, int pages) => $"Page {page} of {pages}";

    /// <summary>The notice for an answer that came with no known code (a newer server).</summary>
    public static string Unknown(byte code) => $"The Design Lab answered with an unknown result ({code}).";

    /// <summary>The notice an answer shows: null when it shows none. A list only refreshes the rows. The server already puts a notice of its
    /// own, with the details, in the chat for a saved, loaded, stopped, renamed or deleted project, so an Ok for those shows nothing here;
    /// an Ok for a start has no server notice, so it keeps ours. A refusal always shows our text.</summary>
    public static string For(UgdReply r)
    {
        if (r.Ok) return r.Sub == UgdSub.Start ? "Script started." : null;
        return refusals.TryGetValue((UgdCode)r.Code, out var text) ? text : Unknown(r.Code);
    }

    /// <summary>The line of one project in the list: its name, cubes and the script size.</summary>
    public static string Row(UgdProjectInfo p, bool held) =>
        $"{(held ? "> " : "")}{p.Name}  ({p.Cubes} cubes, {p.ScriptBytes} B)";
}
