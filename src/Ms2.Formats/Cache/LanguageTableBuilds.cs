namespace Ms2.Formats.Cache;

/// <summary>
/// The builds of the languages' table files a session asks for, one at a time. The player can pick a language, another one and
/// the first again within a second: each build parses the same archive, so two of them side by side would take the memory of
/// both and write the same files. A build no longer wanted stops after the table it is at and the next one starts then; a build
/// asked for twice is the same task. Choosing a language again asks for its files again, so a build that failed (a full disk)
/// is tried once per choice, not on every look at it. The work itself is the caller's (a worker of its own); any thread.
/// </summary>
public sealed class LanguageTableBuilds
{
    readonly object gate = new();
    readonly Dictionary<(string Data, string Language), Task<bool>> builds = new();
    (string Data, string Language)? wanted;
    Task<bool> last = Task.FromResult(true);

    /// <summary>The player's choice: only this language's build goes on (null: none does). An ended build of it is forgotten, so
    /// the next <see cref="For"/> looks at its files again.</summary>
    public void Choose(string data, string language)
    {
        lock (gate)
        {
            if (data == null || language == null) { wanted = null; return; }
            var key = (data, language);
            wanted = key;
            if (builds.TryGetValue(key, out var known) && known.IsCompleted) builds.Remove(key);
        }
    }

    /// <summary>The wanted language's build, started by the first call after its choice, once the build before it has ended.
    /// <paramref name="start"/> gets the question "is it still wanted?", to be asked between two tables: after a no it must end. The result
    /// is <paramref name="start"/>'s; false for a build that was dropped.</summary>
    public Task<bool> For(string data, string language, Func<Func<bool>, Task<bool>> start)
    {
        lock (gate)
        {
            var key = (data, language);
            wanted = key;
            if (builds.TryGetValue(key, out var known)) return known;
            return last = builds[key] = After(last, key, start);
        }
    }

    async Task<bool> After(Task<bool> before, (string Data, string Language) key, Func<Func<bool>, Task<bool>> start)
    {
        // how the build before it ended is that build's caller's to know
        await ((Task)before).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        bool ended = false;
        bool Wanted()
        {
            lock (gate)
            {
                if (ended) return false;
                if (wanted == key) return true;
                // forgotten in the same step: the language chosen again from now on starts a build of its own
                ended = true;
                builds.Remove(key);
                return false;
            }
        }
        return Wanted() && await start(Wanted).ConfigureAwait(false);
    }
}
