using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2.Net.Wire;
using NUnit.Framework;

namespace Ms2.Net.Tests;

/// <summary>
/// The retail sniffs of the running data test's set (MS2_SNIFFS kms2-sniffs from build 2520 on for the KMS data, gms2-sniffs for
/// the GMS2 data) with that set's npc table, so a census reads every FieldAddNpc: a boss carries its model name, effect, skills and
/// value (OnFieldAddNpc, scenestategame.cpp:3542-3578), which only the row's layout (<see cref="FieldTracker.NpcLayoutOf"/>) reads.
/// The test is ignored without MS2_SNIFFS or the set's sniff folder.
/// </summary>
sealed class RetailNpcSniffs : IDisposable
{
    readonly PackSet packs;
    readonly string dir;
    public readonly string Set;
    public readonly ProtocolProfile Profile;
    public readonly NpcTable Npcs;
    /// <summary>FieldAddNpc packets whose read threw: none when every row's layout is known.</summary>
    public int AddNpcFail;

    public RetailNpcSniffs()
    {
        string root = Environment.GetEnvironmentVariable("MS2_SNIFFS");
        if (string.IsNullOrEmpty(root)) Assert.Ignore("MS2_SNIFFS needed");
        Set = DataSets.Name == "gms2" ? "gms2" : "kms2";
        dir = Path.Combine(root, Set + "-sniffs");
        if (!Directory.Exists(dir)) Assert.Ignore($"MS2_SNIFFS has no {Set}-sniffs folder");
        Profile = Set == "gms2" ? ProtocolProfile.Gms2 : ProtocolProfile.Kms2525;
        packs = new PackSet(DataSets.Dir());
        Npcs = new NpcTable(packs);
    }

    public NpcLayout Layout(int npcId) { var r = Npcs.Find(npcId); return r == null ? default : new NpcLayout(r.IsBoss, r.HasDamagedHpBarTag); }

    public bool IsBoss(int npcId) => Npcs.Find(npcId)?.IsBoss == true;

    /// <summary>The set's sniffs in name order (the ones that do not read skipped).</summary>
    public IEnumerable<MsbFile> Files()
    {
        foreach (var path in Directory.GetFiles(dir, "*.msb", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
        {
            MsbFile f;
            try { f = MsbFile.Read(path); } catch (Exception) { continue; }
            if (Set == "kms2" && f.Build < 2520) continue;
            yield return f;
        }
    }

    /// <summary>A tracker for one sniff that reads the npc rows' layouts.</summary>
    public FieldTracker Tracker() => new() { Profile = Profile, NpcLayoutOf = Layout };

    /// <summary>Feeds a server packet to <paramref name="t"/>; false when its read threw (a FieldAddNpc counted in <see cref="AddNpcFail"/>).</summary>
    public bool Feed(FieldTracker t, MsbPacket p)
    {
        try { t.Inbound(new RawPacket(p.Opcode, p.Data)); return true; }
        catch (Exception)
        {
            if (Profile.TryInbound(p.Opcode, out var op) && op == Inbound.FieldAddNpc) AddNpcFail++;
            return false;
        }
    }

    public void Dispose() => packs.Dispose();
}
