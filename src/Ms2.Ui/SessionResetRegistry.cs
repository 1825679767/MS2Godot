using System;
using System.Collections.Generic;

namespace Ms2.Ui;

/// <summary>
/// Central registry of session-scoped reset actions (timers, sockets, caches, books, and UI input locks)
/// executed together when returning to the Login screen so no state leaks across relogs or account/character switches.
/// </summary>
public sealed class SessionResetRegistry
{
    readonly List<(string Name, Action Reset)> entries = new();
    readonly HashSet<string> names = new(StringComparer.Ordinal);

    /// <summary>Registers a named reset step; duplicate names are rejected so every field has one clear owner.</summary>
    public void Register(string name, Action reset)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Reset entry name is required.", nameof(name));
        if (reset == null) throw new ArgumentNullException(nameof(reset));
        if (!names.Add(name)) throw new InvalidOperationException($"Duplicate session reset entry '{name}'.");
        entries.Add((name, reset));
    }

    /// <summary>Number of registered reset entries.</summary>
    public int Count => entries.Count;

    /// <summary>True when <paramref name="name"/> is registered.</summary>
    public bool Contains(string name) => name != null && names.Contains(name);

    /// <summary>Runs every registered reset step in registration order.</summary>
    public void ResetAll()
    {
        for (int i = 0; i < entries.Count; i++)
            entries[i].Reset();
    }
}
