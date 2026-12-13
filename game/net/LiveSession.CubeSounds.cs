using Godot;

namespace Ms2Godot.Net;

// The function cubes' state sounds (CFunctionCubeObject::vfunc_11) through the field's effect layer.
public partial class LiveSession
{
    /// <summary>The live run's count of the cube state sounds started and stopped, and the last name.</summary>
    internal int CubeSoundsPlayed, CubeSoundsStopped;
    internal string LastCubeSound;

    /// <summary>
    /// <see cref="Ms2.Ui.FunctionCubes.Sounds"/> of one field: CEffectService::FUN_1411a49c0 at the cube's point (the
    /// request's kind 0, functioncubeobject.cpp:663-667) and FUN_1411a6060. The kept ids are the field's effect layer's, so a
    /// play or a stop once another field's layer is up does nothing (that field's cubes are gone with it).
    /// </summary>
    sealed class CubeStateSounds : Ms2.Ui.ICubeSounds
    {
        readonly LiveSession s;
        readonly RemoteLayer layer;
        public CubeStateSounds(LiveSession s, RemoteLayer layer) { this.s = s; this.layer = layer; }

        bool Current => layer != null && ReferenceEquals(layer, s.remote) && IsInstanceValid(layer);

        public int Play(string effect, System.Numerics.Vector3 at)
        {
            if (!Current) return 0;
            int id = layer.SpawnKeptEffectAt(effect, at);
            s.CubeSoundsPlayed++;
            s.LastCubeSound = effect;
            if (LiveCheck) GD.Print($"live: function cube sound {effect} at {at}{(id == 0 ? " did not spawn" : $" id {id}")}");
            return id;
        }

        public void Stop(int handle)
        {
            if (!Current) return;
            layer.StopKeptEffect(handle);
            s.CubeSoundsStopped++;
        }
    }
}
