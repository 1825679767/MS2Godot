using System;
using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// CubeMapInformationService's plot tables that LoadCubes modes 1-3 fill (CSceneStateGame::OnLoadCubes @0x141728110,
/// scenestategame.cpp:10902-10944):
/// <list type="bullet">
/// <item>fd8, the plots by number. Mode 1 (FUN_1410bbc00 @0x1410bbc00, cubemapinformationservice_3.cpp:1006-1013) adds
/// an empty entry for a plot that has none and drops the state it was sent.</item>
/// <item>f138, the owners by (plot, block), filled by SetCubeOwner @0x1408a10e0 (ugcmapdata_1.cpp:252-266): a new pair
/// gets a new owner, a known pair's owner is overwritten in place. f148 holds the same owners by owner id; AddOwner
/// @0x1410ce3f0 (:1334-1338) keeps the first owner of an id.</item>
/// <item>fe8, the sale states by (plot, block) (SetSaleState @0x1410c7a50, :2255-2265): the state and its value, made on
/// first use.</item>
/// </list>
/// fd8's cube set per plot lives with the cubes (<see cref="CubeCellMap"/>'s group keys, which the build cells and the own
/// plot boundary marks walk).
/// The sale sign each mode refreshes (FUN_1410bbcd0, :3160-3183) sets the group's sale post (ff8) NifAsset (0x770e5fc6) to
/// its ForSaleAsset (0x2472f50d, state 2 and the default), SoldOutAsset (0x811e9044, state 1) or WaitingAsset (0x46fed193,
/// state 4) by the sale state (FUN_1410c7c20). Every post of every field has all three and its NifAsset empty
/// (Ms2.Formats.Tests SalePostModelTests), so no state draws a post model and none is swapped here.
/// </summary>
public sealed class CubePlots
{
    /// <summary>A CubeOwner (ugcmapdata): the plot, the block, the owner's id and name.</summary>
    public sealed class Owner
    {
        public int Plot;
        public int Block;
        public long OwnerId;
        public string Name;
    }

    readonly HashSet<int> plots = new();
    readonly Dictionary<(int Plot, int Block), Owner> owners = new();
    readonly Dictionary<long, Owner> ownersById = new();
    readonly Dictionary<(int Plot, int Block), (byte State, long Value)> sales = new();

    /// <summary>Goes up whenever an owner is set or removed (<see cref="CubeCellMap.Revision"/>).</summary>
    public long Revision { get; private set; }

    public bool HasPlot(int plot) => plots.Contains(plot);
    public int PlotCount => plots.Count;

    /// <summary>FindCubeOwner @0x1408a0fa0 (ugcmapdata_1.cpp:241-247): the owner of the pair, or null.</summary>
    public Owner FindOwner(int plot, int block) => owners.TryGetValue((plot, block), out var o) ? o : null;

    /// <summary>SetOwnerName (cubemapinformationservice_3.cpp:1305-1311): ResponseCube 0x15 renames the pair's owner
    /// (scenestategame.cpp:10261); nothing without one.</summary>
    public void SetOwnerName(int plot, int block, string name)
    {
        var o = FindOwner(plot, block);
        if (o != null) o.Name = name;
    }

    /// <summary>
    /// The GMS2 apartment dialog's room lookup (@0x140cf58f2-@0x140cf59e5): the plot's owner map (FUN_140930040 @0x140930040,
    /// an empty map without the plot), walked in block order; the first block whose owner is <paramref name="ownerId"/>, else 0.
    /// </summary>
    public int FirstBlockOwnedBy(int plot, long ownerId)
    {
        int best = 0;
        bool found = false;
        foreach (var o in owners.Values)
        {
            if (o.Plot != plot || o.OwnerId != ownerId) continue;
            if (!found || o.Block < best) best = o.Block;
            found = true;
        }
        return found ? best : 0;
    }

    /// <summary>
    /// The owned count of GMS2's free room count (@0x1409308d0, @0x140930986-@0x140930a11): the plot's owner map walked,
    /// counting the entries with an owner (node +0x30 set); 0 without the plot (the walk does not run).
    /// </summary>
    public int OwnerCount(int plot)
    {
        int n = 0;
        foreach (var o in owners.Values) if (o.Plot == plot) n++;
        return n;
    }

    /// <summary>f148: the owner kept for an owner id, or null.</summary>
    public Owner FindOwnerById(long ownerId) => ownersById.TryGetValue(ownerId, out var o) ? o : null;
    public int OwnerIdCount => ownersById.Count;

    /// <summary>fe8: the pair's sale state and value, or null.</summary>
    public (byte State, long Value)? SaleState(int plot, int block) => sales.TryGetValue((plot, block), out var s) ? s : null;

    /// <summary>
    /// The owner half of CubeMapInformationService::FUN_1410c4240 (@0x1410c4240, cubemapinformationservice_3.cpp:2535-2551),
    /// ResponseCube 2: a pair that has an owner keeps it (false); else SetCubeOwner makes it and AddOwner keeps the first owner
    /// of the id. Its tail, the sale effect at the plot's post, is <see cref="SalePosts.EffectAt"/>.
    /// </summary>
    public bool SetOwner(int plot, int block, string name, long ownerId)
    {
        if (FindOwner(plot, block) != null) return false;
        var owner = new Owner { Plot = plot, Block = block, OwnerId = ownerId, Name = name };
        owners[(plot, block)] = owner;
        ownersById.TryAdd(ownerId, owner);
        Revision++;
        return true;
    }

    /// <summary>
    /// The owner half of FUN_1410c44b0 (@0x1410c44b0, :2553-2580), ResponseCube 5, in the client's order: the plot must be
    /// known (fd8), the pair owned and the plot's sale post there (ff8, <paramref name="hasPost"/>, :2566-2568), else nothing
    /// (false); then the plot's cubes clear (<paramref name="clearCubes"/> with the plot, FUN_1410c2a90 @0x1410c2a90 :2568-2569,
    /// <see cref="CubeCellMap.ClearPlotCubes"/>; the caller passes it only when the packet's flag byte is 0,
    /// scenestategame.cpp:9953), <paramref name="beforeRemove"/> with the owner (the own plot boundary marks hide,
    /// FUN_1410ccc00(group, 0, 0) for the local pc's account, :2570-2574) and RemoveCubeOwner and RemoveOwner (f148 erases the
    /// owner id's entry, :1340-1344). The caller then rebuilds the build cells (FUN_1410cd440, :2577) and plays the sale effect.
    /// </summary>
    public bool RemoveOwner(int plot, int block, Func<int, bool> hasPost, Action<Owner> beforeRemove = null,
        Action<int> clearCubes = null)
    {
        if (!plots.Contains(plot)) return false;
        var owner = FindOwner(plot, block);
        if (owner == null) return false;
        if (hasPost?.Invoke(plot) != true) return false;
        clearCubes?.Invoke(plot);
        beforeRemove?.Invoke(owner);
        owners.Remove((plot, block));
        ownersById.Remove(owner.OwnerId);
        Revision++;
        return true;
    }

    /// <summary>
    /// CubeMapInformationService::SetSaleState (@0x1410c7a50, :2255-2266), ResponseCube 0x16: the pair's record is made when
    /// missing, then its state and value are set. Its tail FUN_1410bbcd0 (:3160-3183) swaps the post's model by the state,
    /// which draws nothing on any field (the class doc).
    /// </summary>
    public void SetSaleState(int plot, int block, byte state, long value) => sales[(plot, block)] = (state, value);

    /// <summary>OnLoadCubes modes 1-3 (:10902-10944), in the packet's order.</summary>
    public void Apply(LoadCubesPlots m)
    {
        if (m == null) return;
        foreach (var (plot, _) in m.States) plots.Add(plot);
        foreach (var o in m.Owners)
        {
            var owner = FindOwner(o.Plot, o.Block);
            if (owner == null) owners[(o.Plot, o.Block)] = owner = new Owner();
            owner.Plot = o.Plot;
            owner.Block = o.Block;
            owner.OwnerId = o.OwnerId;
            owner.Name = o.Name;
            ownersById.TryAdd(owner.OwnerId, owner);
            Revision++;
        }
        foreach (var s in m.Sales) sales[(s.Plot, s.Block)] = (s.State, s.Value);
    }
}
