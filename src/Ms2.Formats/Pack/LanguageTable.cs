namespace Ms2.Formats.Pack;

/// <summary>
/// A table that holds translated text and is kept for the process: one value for the pack set and the string language it was read
/// with. The client reads its language once at the start (CGameOption::LoadLanguageOption, gameoption.cpp:1821) and builds each of
/// these tables once; ours can change the language in the session, so a table asks with the language in use and is read again when
/// that is another one.
/// <see cref="FollowAll"/> is the switch's step: every table that was in use is read in the new language on a worker, so its first
/// use after the switch finds it done (or waits for the rest of that read, never starts a second one).
/// </summary>
public abstract class LanguageTable
{
    static readonly List<LanguageTable> all = new();

    /// <summary>The table's name, for the logs and the test that walks every holder.</summary>
    public string Name { get; }

    private protected LanguageTable(string name)
    {
        Name = name;
        lock (all) all.Add(this);
    }

    /// <summary>Every holder made so far, in the order they were made.</summary>
    public static LanguageTable[] All { get { lock (all) return all.ToArray(); } }

    /// <summary>The string language of the value held (its read may still run), null while nothing is held.</summary>
    public abstract string Language { get; }

    /// <summary>The value for the pack set and language, as an object (the test that walks every holder).</summary>
    public abstract object Value(PackSet packs, string language);

    /// <summary>When a value of the same data in another language is held: puts one of <paramref name="language"/> in its place and
    /// gives the call that reads it; else null.</summary>
    private protected abstract Action Follow(PackSet packs, string language);

    /// <summary>
    /// The language is <paramref name="language"/> from now on: each table in use is replaced here, and all of them are read one after
    /// the other on one worker (one, so a scene change that runs at the same time keeps the other cores). A reader that took a value
    /// before keeps it whole; a value nobody holds goes. The task ends with the last read (a read that fails is tried again by the
    /// next reader); null when no table was in use.
    /// </summary>
    public static Task FollowAll(PackSet packs, string language)
    {
        List<Action> reads = null;
        foreach (var t in All)
            if (t.Follow(packs, language) is { } read) (reads ??= new()).Add(read);
        return reads == null ? null : Task.Run(() => { foreach (var read in reads) read(); });
    }
}

/// <inheritdoc cref="LanguageTable"/>
/// <param name="name">the table's name</param>
/// <param name="load">reads the table; it runs on whichever thread asks first, so it takes the language from its argument and calls no engine code</param>
public sealed class LanguageTable<T>(string name, Func<PackSet, string, T> load) : LanguageTable(name) where T : class
{
    // One read of one language. Immutable but for its Lazy, which runs the read once and gives the finished value to every asker,
    // so a reader sees the whole old table or the whole new one.
    sealed class Entry(PackSet packs, string language, Func<PackSet, string, T> load)
    {
        public readonly string Language = language;
        public readonly PackSet Packs = packs;
        public readonly Lazy<T> Table = new(() => load(packs, language), LazyThreadSafetyMode.ExecutionAndPublication);

        // the folder, not the object: a second pack set of the same data reads the same rows
        public bool Is(string dataDir, string language) =>
            string.Equals(Language, language, StringComparison.Ordinal) && string.Equals(Packs.DataDir, dataDir, StringComparison.Ordinal);
    }

    volatile Entry held;

    public override string Language => held?.Language;

    public override object Value(PackSet packs, string language) => Get(packs, language);

    /// <summary>The table of the language: the held one, else read here (a caller that asks while another reads it waits for that read).
    /// Nothing is allocated when it is held.</summary>
    public T Get(PackSet packs, string language)
    {
        if (held is { } e && e.Is(packs.DataDir, language))
        {
            if (e.Table.IsValueCreated) return e.Table.Value;
            // a read started ahead that failed is not this caller's: it reads again below
            try { return e.Table.Value; }
            catch { Interlocked.CompareExchange(ref held, null, e); }
        }
        return Read(Install(packs, language));
    }

    /// <summary>The held table when it is the one of this language and is read; false (nothing is read) otherwise. For a caller of the
    /// session's own data that runs often: it need not ask for the data folder and its pack set first.</summary>
    public bool TryGet(string language, out T table)
    {
        if (held is { } e && string.Equals(e.Language, language, StringComparison.Ordinal) && e.Table.IsValueCreated) { table = e.Table.Value; return true; }
        table = null;
        return false;
    }

    /// <summary>Starts the read on a worker unless the table is held or being read.</summary>
    public void Prefetch(PackSet packs, string language)
    {
        if (held is { } had && had.Is(packs.DataDir, language)) return;
        StartRead(Install(packs, language));
    }

    // its own method: the delegate's closure is made only when a read starts
    void StartRead(Entry e) => Task.Run(() => ReadAhead(e));

    private protected override Action Follow(PackSet packs, string language)
    {
        if (held is not { } had || had.Is(packs.DataDir, language)) return null;
        // another data folder's table is not in use any more
        if (!string.Equals(had.Packs.DataDir, packs.DataDir, StringComparison.Ordinal)) { Interlocked.CompareExchange(ref held, null, had); return null; }
        var e = Install(packs, language);
        return () => ReadAhead(e);
    }

    // The entry of this language: the held one, else a new one in its place (nothing is read yet).
    Entry Install(PackSet packs, string language)
    {
        while (true)
        {
            var had = held;
            if (had != null && had.Is(packs.DataDir, language)) return had;
            var e = new Entry(packs, language, load);
            if (ReferenceEquals(Interlocked.CompareExchange(ref held, e, had), had)) return e;
        }
    }

    // A failed read is not kept (a Lazy would give its error for good): the next caller reads again.
    T Read(Entry e)
    {
        try { return e.Table.Value; }
        catch { Interlocked.CompareExchange(ref held, null, e); throw; }
    }

    // on a worker: a language that changed again before its turn is not read at all
    void ReadAhead(Entry e)
    {
        if (!ReferenceEquals(held, e)) return;
        try { Read(e); } catch { }
    }
}
