using System;
using System.Collections.Generic;

namespace Ms2.Avm2;

/// <summary>Array.sort of the movies for a list outside them. The client's quicksort is not stable, and some of the windows' compares
/// contradict themselves, so the same order as a movie's needs the same compares and swaps.</summary>
public static class ClientSort
{
    public static void Sort<T>(List<T> list, Comparison<T> by) => Builtins.Sort(list, by);
}
