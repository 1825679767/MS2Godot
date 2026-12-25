using System;
using System.Diagnostics;
using Godot;
using Ms2.Formats.Cache;
using Ms2.Formats.Pack;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless run (res://tests/data_cache_build.tscn, MS2_DATA = the data folder) of the setup step's build of the per-install files
/// (<see cref="DataCache.Build"/>: the archive indexes, the asset catalog, the layouts and the UI atlases) on the
/// install's real cache folder (put XDG_DATA_HOME on a folder of its own): prints what was built and the time, the way the
/// setup step does. Run it after a build, again after a build that changed only Ms2.Formats: the layouts, the atlases and the
/// archive indexes are keyed by their data and a format version (not by the library's build), so the second run builds none
/// of them (the asset catalog, keyed by the library's build, is built again).
/// </summary>
public partial class DataCacheBuildCheck : Node
{
    public override void _Ready()
    {
        int rc = 0;
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            CacheStore.CheckBodies = true;
            var sw = Stopwatch.StartNew();
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            string last = null;
            var built = DataCache.Build(packs, (phase, f) =>
            {
                if (phase != last) { GD.Print($"  {sw.Elapsed.TotalSeconds:F2} s: {phase}"); last = phase; }
            });
            GD.Print($"data cache build: {(built.Count == 0 ? "nothing built" : string.Join(", ", built))} in {sw.Elapsed.TotalSeconds:F2} s ({(Process.GetCurrentProcess().TotalProcessorTime - cpu0).TotalSeconds:F2} s of processor time)");
        }
        catch (Exception e) { GD.Print("data cache build FAILED: " + e); rc = 1; }
        finally { CacheStore.CheckBodies = false; }
        GetTree().Quit(rc);
    }
}
