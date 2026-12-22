using System;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

/// <summary>
/// A map for a test that goes over every map of the data. A map the data really cannot give (it fails every time) is left out,
/// as before. One that fails and then loads is a fault of the reader, not of the data: a sweep that skipped it would only see
/// a count that is off by one, so the test ends here with the map's name and the error.
/// </summary>
static class SweepMap
{
    public static bool TryLoad(PackSet packs, FlatLibrary flats, string name, out FieldMap map) =>
        Try(name, () => FieldMap.Load(packs, flats, name), out map);

    internal static bool Try(string name, Func<FieldMap> load, out FieldMap map)
    {
        Exception first;
        try { map = load(); return true; }
        catch (Exception e) { first = e; }
        try { load(); }
        catch (Exception) { map = null; return false; }
        throw new AssertionException($"map {name} did not load, and loaded on the second try: {first}");
    }
}
