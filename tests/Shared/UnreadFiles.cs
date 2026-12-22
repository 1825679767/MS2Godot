using NUnit.Framework;

namespace Ms2Godot.Tests;

/// <summary>
/// The files a sweep over the game data could not read, each with the reason. A sweep that only leaves such a file out passes
/// without having looked at it, so it ends with <see cref="Check"/>: no file was left out, or exactly the ones the data is
/// known to hold broken.
/// </summary>
public sealed class UnreadFiles
{
    readonly SortedDictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, string> Files => files;

    public void Add(string file, Exception why) => files[file] = $"{why.GetType().Name}: {why.Message}";

    /// <summary>What <paramref name="read"/> gives, or the type's default with the file noted when it throws.</summary>
    public T Read<T>(string file, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) { Add(file, e); return default; }
    }

    /// <summary>Fails with each file and its reason unless the files left out are exactly <paramref name="known"/>.</summary>
    public void Check(params string[] known) =>
        Assert.That(files.Keys, Is.EquivalentTo(known).IgnoreCase,
            "files the sweep could not read: " + string.Join("; ", files.Take(20).Select(f => $"{f.Key} ({f.Value})")));
}
