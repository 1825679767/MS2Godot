using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// A ranking board's picture with no decode on the main thread. The client loads the picture file where it applies the rank
/// row (FUN_1414017b0 -> CUgcManager::LoadUgcTexture); here a picture already in the texture cache is drawn at once, and a file
/// that is only on disk is decoded on a worker first (<see cref="Warm"/>), so the board keeps its own decal until that ends and
/// then draws it (<see cref="Picture"/>'s redraw). A file asked for by several boards is decoded once.
/// </summary>
/// <typeparam name="T">The texture type (the field's Texture2D).</typeparam>
public sealed class RankingBoardPictures<T> where T : class
{
    /// <summary>The cached texture of a picture file (true: a guild mark, false: a profile picture), or null.</summary>
    public Func<bool, string, T> Cached = (_, _) => null;

    /// <summary>Decodes a picture file off the main thread into the cache, then calls back on the main thread with whether a
    /// picture is now cached (false: no such file, or not a picture).</summary>
    public Action<bool, string, Action<bool>> Warm = (_, _, done) => done(false);

    readonly Dictionary<string, List<Action>> waiting = new(StringComparer.OrdinalIgnoreCase);
    int generation;

    /// <summary>The files being decoded now.</summary>
    public int Waiting => waiting.Count;

    /// <summary>The cached texture of a guild poster's file (GuildPosterObjects), or null.</summary>
    public Func<string, T> CachedPoster = _ => null;

    /// <summary>Decodes a guild poster's file off the main thread, as <see cref="Warm"/> does for the others.</summary>
    public Action<string, Action<bool>> WarmPoster = (_, done) => done(false);

    /// <summary>The texture to draw for a picture path now: a cached profile picture, guild mark or guild poster. Null for a
    /// default picture, a file not there, or a file being decoded; in that last case <paramref name="redraw"/> runs once it is cached.</summary>
    public T Picture(string path, Action redraw)
    {
        bool mark;
        string file;
        if (ProfileImages.FileOfPath(path) is { } profile) { mark = false; file = profile; }
        else if (GuildMarks.FileOfPath(path) is { } guildMark) { mark = true; file = guildMark; }
        else if (GuildPosterObjects.FileOfPath(path) is { Length: > 0 } poster)
            return Picture("s/" + poster, () => CachedPoster(poster), done => WarmPoster(poster, done), redraw);
        else return null;
        if (file.Length == 0) return null;
        return Picture((mark ? "m/" : "p/") + file, () => Cached(mark, file), done => Warm(mark, file, done), redraw);
    }

    T Picture(string key, Func<T> cached, Action<Action<bool>> warm, Action redraw)
    {
        if (cached() is { } t) return t;
        if (waiting.TryGetValue(key, out var redraws))
        {
            if (redraw != null) redraws.Add(redraw);
            return null;
        }
        waiting[key] = redraw != null ? new List<Action> { redraw } : new List<Action>();
        int g = generation;
        warm(ok =>
        {
            if (g != generation || !waiting.Remove(key, out var those) || !ok) return;
            foreach (var r in those) r();
        });
        return null;
    }

    /// <summary>The field leaves: decodes still running draw nothing when they end.</summary>
    public void Clear()
    {
        waiting.Clear();
        generation++;
    }
}
