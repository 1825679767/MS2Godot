using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Every message box listener of src/ and game/ that can answer "handled" (OnMessageBox returning true) also takes the next box
/// itself (the client's FUN_14151f200: MessageBoxQueue.Next or the dialog's NextBox or CloseBox). A handled box with buttons is not
/// closed by the message box (UIMessageBox::FUN_1419f9410, uimessagebox.cpp:826-850), so a listener that only returns true leaves
/// it on the screen: the bingo question and the cube's remove question did. A path that keeps the box on purpose is the client's
/// own, noted at the listener.
/// </summary>
public class MessageBoxListenerRuleTests
{
    /// <summary>Listeners that need no next box, with the reason.</summary>
    static readonly Dictionary<string, string> Reviewed = new()
    {
        ["CommunityController.cs"] = "its one box (a refused memo) is an OK box, which the message box always closes",
        ["GameOptionHost.cs"] = "passes on the options page's answer, which takes the next box",
        ["PartySearchDialogController.cs"] = "open fault, mended with the native party windows",
        ["PartySearchRegisterDialogController.cs"] = "open fault, mended with the native party windows",
    };

    [Test]
    public void AListenerThatHandlesAnAnswerTakesTheNextBox()
    {
        DirectoryInfo root = new(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "MS2Godot.sln"))) root = root.Parent;
        Assert.That(root, Is.Not.Null, "the source tree");
        int listeners = 0;
        var stuck = new List<string>();
        foreach (var dir in new[] { "src", "game" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root.FullName, dir), "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root.FullName, file).Replace('\\', '/');
                if (rel.StartsWith("game/tests/", StringComparison.Ordinal) || rel.Contains("/obj/") || rel.Contains("/.godot/")) continue;
                string text = File.ReadAllText(file);
                foreach (Match m in Regex.Matches(text, @"bool (?:IMessageBoxListener\.)?OnMessageBox\([^)]*\)\s*(=>|\{)"))
                {
                    listeners++;
                    string body = m.Groups[1].Value == "=>" ? text[m.Index..text.IndexOf(';', m.Index)] : Block(text, m.Index + m.Length - 1);
                    if (!Regex.IsMatch(body, @"(return|=>) (?!false\b)")) continue;
                    if (Regex.IsMatch(body, @"\b(Next|NextBox|CloseBox)(\?\.Invoke)?\(\)")) continue;
                    if (!Reviewed.ContainsKey(Path.GetFileName(file))) stuck.Add(rel + ":" + (text[..m.Index].Count(c => c == '\n') + 1));
                }
            }
        Assert.That(listeners, Is.GreaterThan(30), "the listeners are found");
        Assert.That(stuck, Is.Empty, "the box stays on the screen after its answer");
    }

    static string Block(string text, int open)
    {
        int depth = 0;
        for (int i = open; i < text.Length; i++)
            if (text[i] == '{') depth++;
            else if (text[i] == '}' && --depth == 0) return text[open..(i + 1)];
        return text[open..];
    }
}
