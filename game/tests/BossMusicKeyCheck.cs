using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;
using Ms2.Audio;
using Ms2.Formats.Pack;
using Ms2.Net.Packets;
using Ms2.Net.Replay;
using Ms2Godot.Net;

namespace Ms2Godot.Tests;

/// <summary>
/// Headless check (res://tests/boss_music_key.tscn): NpcLayer's bosses in WorldService's boss music tracker, keyed by the body's
/// entity id as CNpc passes GetEntityID() (AddCombatBgmTracker at CNpc::vfunc_10, unit_14108e1e0_npcactorandvibrate.cpp:534;
/// RemoveCombatBgmTracker at vfunc_14 :613 and vfunc_125 :2150; worldservice_1.cpp:4899-4918).
/// Boss A is in range and the boss music plays. The server removes A: its body stays until the timed list frees it
/// (worldservice_1.cpp:9740-9750). A new boss B of the same object id comes during that stay, between bossSoundDistance and
/// bossSoundEndDistance, where nothing changes. B's entry is its own and not in range, A's goes at its body's expiry, and the
/// world's update gives the field music back (worldservice_1.cpp:9717-9731). Keyed by the object id, B took A's entry with its
/// in-range mark, the expiry kept it for B, and the boss music played on with no boss in range.
/// Then the party spectate: with the camera on a pc far from boss C and the own player beside it, the field music stays; with
/// the camera on a pc beside C and the own player far, the boss music plays (the distance is the camera target's).
/// Quits with 0 when all hold, else 1.
/// </summary>
public partial class BossMusicKeyCheck : Node3D
{
    const int Obj = 200;
    // field 2000004: <bgm id="59" param="5" boss="23" bossParam="5"/>
    static readonly FieldBgmSpec Field = new(BgmId: 59, BgmParam: 5, BgmValue: 0f, BossBgmId: 23, BossBgmParam: 5, BossBgmValue: 0f);

    public override void _Ready()
    {
        var packs = PackSet.Shared(Settings.DataDir);
        var builder = new ModelBuilder(ModelBuilder.SharedSpec(Settings.NifXml), packs);
        var table = new Ms2.Formats.World.NpcTable(packs);
        var npcs = new NpcLayer(packs, builder, table, this);
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }
        var music = new MusicController(SoundLibrary.Shared(Path.Combine(Settings.DataDir, "Sound")).Fev);
        Check(music.PlayFieldBgm(Field), "the field music does not start");
        var tracker = new BossBgmTracker(music, Field);
        var added = new List<ulong>();
        var removed = new List<ulong>();
        npcs.BossTrackerAdd = id => { added.Add(id); tracker.AddBoss(id); };
        npcs.BossTrackerRemove = id => { removed.Add(id); tracker.RemoveBoss(id); };
        npcs.BossTrackerDistance = (id, d, start, end) => tracker.Update(id, d, start, end);
        npcs.BossTrackerTick = () => tracker.Tick();
        // the boss rows with a hold band (bossSoundDistance below bossSoundEndDistance); the check takes the first
        var bosses = table.Rows.Where(r => r.IsBoss && r.BossSoundEndDistance - r.BossSoundDistance >= 200f).OrderBy(r => r.Id).ToList();
        GD.Print($"boss music key: {table.Rows.Count(r => r.IsBoss)} boss rows, {bosses.Count} with a hold band of 200 or more");
        Check(bosses.Count > 0, "no boss row with a hold band");
        if (bosses.Count == 0) { Done(fails); return; }
        var row = bosses[0];
        float near = row.BossSoundDistance / 2f, band = (row.BossSoundDistance + row.BossSoundEndDistance) / 2f;
        void Spawn(float x) => npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Obj, NpcId = row.Id, Position = new System.Numerics.Vector3(x, 0, 0) }));
        void Run(float seconds) { for (float t = 0; t < seconds; t += 0.05f) npcs.Process(0.05f); }

        Spawn(near);
        Run(0.5f);
        Check(added.Count == 1, $"boss A: {added.Count} tracker adds");
        Check(tracker.IsBossBgmActive && music.CurrentCueId == Field.BossBgmId, $"boss A at {near}: no boss music (cue {music.CurrentCueId})");

        npcs.Remove(Obj, false);                  // the server's removal: the body stays (WorldService m_178)
        Spawn(band);                              // a new boss of the object id during the stay, in the hold band
        Check(added.Count == 2 && added[0] != added[1], $"boss B: tracker keys {string.Join(",", added)}, not two");
        Check(tracker.Tracks(added[^1]) && tracker.Tracks(added[0]), "both bodies in the tracker during A's stay");
        Run(3f);                                  // A's body freed (NpcSpawnFade.RemovedStay), the world's tick
        Check(removed.Count == 1 && removed[0] == added[0], $"tracker removes {string.Join(",", removed)}, not A's {added[0]} alone");
        Check(tracker.Tracks(added[^1]), "boss B left the tracker");
        Check(!tracker.IsBossBgmActive && music.CurrentCueId == Field.BgmId,
            $"boss B at {band} (hold band {row.BossSoundDistance}-{row.BossSoundEndDistance}): boss music {tracker.IsBossBgmActive}, cue {music.CurrentCueId}");

        npcs.Remove(Obj, true);                   // B dies: its entry goes (CNpc::vfunc_125)
        Run(1f);
        Check(removed.Count == 2 && removed[1] == added[1] && !tracker.Tracks(added[1]), $"boss B's death: removes {string.Join(",", removed)}");
        // the party spectate: the camera follows another pc (Field.CameraTarget), the music's distance goes from it
        // (worldservice_1.cpp:9672-9700), not from the own player
        const float Far = 100000f;
        Vector3 own = new(Far - near, 0, 0), watched = Vector3.Zero;
        npcs.Viewer = () => own;
        npcs.CameraEye = () => new Vector3(0, 500, 500);
        npcs.CameraTarget = () => watched;
        npcs.Add(new NpcAddedEvent(0, new FieldAddNpc { ObjectId = Obj + 1, NpcId = row.Id, Position = new System.Numerics.Vector3(Far, 0, 0) }));
        Run(0.5f);
        Check(!tracker.IsBossBgmActive && music.CurrentCueId == Field.BgmId,
            $"spectating a pc far from boss C, the own player beside it: boss music {tracker.IsBossBgmActive}, cue {music.CurrentCueId}");
        watched = own;
        own = Vector3.Zero;
        Run(0.5f);
        Check(tracker.IsBossBgmActive && music.CurrentCueId == Field.BossBgmId,
            $"spectating a pc beside boss C, the own player far: no boss music (cue {music.CurrentCueId})");
        npcs.Remove(Obj + 1, true);
        Run(1f);

        GD.Print($"boss music key: npc {row.Id} (band {row.BossSoundDistance}-{row.BossSoundEndDistance}), adds {string.Join(",", added)}, " +
                 $"removes {string.Join(",", removed)}, cue {music.CurrentCueId}, {(fails.Count == 0 ? "ok" : $"{fails.Count} FAIL")}");
        Done(fails);
    }

    void Done(List<string> fails)
    {
        foreach (var f in fails) GD.Print("FAIL " + f);
        GetTree().Quit(fails.Count == 0 ? 0 : 1);
    }
}
