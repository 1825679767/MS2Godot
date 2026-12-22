using Ms2.Avm2;
using Ms2.Formats.Cache;

namespace Ms2.UiGen;

/// <summary>
/// The built UI code (<see cref="UiGenerator.Build"/>) as the game loads it: a damaged file is never loaded, a load that
/// fails is no error for the caller (the movies run in the interpreter), and either is built again by the next launch's
/// setup step, which builds what is not <see cref="Whole"/>.
/// </summary>
public static class UiCodeFile
{
    /// <summary>What the note of a failed load has after the assembly's name.</summary>
    public const string FailedSuffix = ".failed";

    /// <summary>The assembly is there and is the one that was built. One with no sum (built by an earlier version) is not
    /// known to be, so the setup step builds it again, once.</summary>
    public static bool Whole(string dll) => FileSum.Check(dll) == FileSum.State.Whole;

    /// <summary>
    /// Loads the UI code: the precompiled image of it (<paramref name="imageOf"/>) when there is one and it is not damaged,
    /// else the assembly <paramref name="dll"/>. Returns the blocks registered and the file they are <paramref name="from"/>;
    /// 0 when there is nothing to load or it does not load (<paramref name="warn"/> says why). It never throws.
    /// <paramref name="build"/> names the running game's build: code that fails to load is built again at the next launch,
    /// but once for each build of the game, so one that fails every time does not cost every launch its build.
    /// </summary>
    public static int Load(string dll, Func<string, string> imageOf, string build, Action<string> warn, out string from)
    {
        from = null;
        try
        {
            var state = FileSum.Check(dll);
            if (state == FileSum.State.Missing) return 0;
            if (state == FileSum.State.Damaged)
            {
                warn($"UI code: {dll} is damaged; the movies run interpreted, the next launch builds it again");
                return 0;
            }
            var image = imageOf(dll);
            if (image != null && FileSum.Check(image) == FileSum.State.Damaged)
            {
                warn($"UI code: {image} is damaged and not used; the next launch compiles it again");
                image = null;
            }
            bool failed = false;
            foreach (var file in new[] { image, dll })
            {
                if (file == null) continue;
                try
                {
                    int n = GeneratedCode.LoadAssembly(file);
                    from = file;
                    if (!failed) Delete(dll + FailedSuffix);
                    return n;
                }
                catch (Exception e)
                {
                    warn($"UI code: {file} does not load: {e.GetType().Name}: {e.Message}");
                    failed = true;
                    BuildAgain(file, dll, build);
                }
            }
        }
        catch (Exception e) { warn($"UI code: {dll}: {e.GetType().Name}: {e.Message}"); }
        return 0;
    }

    /// <summary>Has the next launch's setup step make <paramref name="file"/> again, unless this build of the game had it
    /// made again before.</summary>
    static void BuildAgain(string file, string dll, string build)
    {
        var note = dll + FailedSuffix;
        var line = Path.GetFileName(file) == Path.GetFileName(dll) ? build : build + " image";
        try
        {
            var had = File.Exists(note) ? File.ReadAllLines(note) : Array.Empty<string>();
            if (had.Contains(line)) return;
            File.WriteAllLines(note, had.Where(l => l.StartsWith(build, StringComparison.Ordinal)).Append(line));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        FileSum.Drop(file);
    }

    static void Delete(string f)
    {
        try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
