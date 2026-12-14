using Godot;

namespace Ms2Godot.Net;

// Every other player's set effects (CEquipment::FUN_1411eaa00, equipment.cpp:2057-2070): kept on the PC's body, started and
// stopped by the PC's own Ms2.Ui.Items.EquipmentSetName refresh (Remote.SetNames).
public partial class RemoteLayer
{
    /// <summary>The effect service of one remote PC's CEquipment: its effects are of the OtherPC kind, on its visual, in this
    /// field's effect layer (a stale id from an older layer stops nothing).</summary>
    Ms2.Ui.Items.EquipmentSetName.EffectHost SetEffectHost(Remote r)
    {
        object scope = null;
        return new()
        {
            Start = (name, group) =>
            {
                if (r.Visual == null || !GodotObject.IsInstanceValid(r.Visual)) return 0;
                int id = SpawnKeptEffect(name, r.Visual, Ms2.Audio.SoundMusicEffectState.CasterOtherPc);
                if (id != 0) scope = KeptEffectScope;
                return id;
            },
            Stop = id => { if (id != 0 && ReferenceEquals(scope, KeptEffectScope)) StopKeptEffect(id); },
            Alive = id => ReferenceEquals(scope, KeptEffectScope) && IsKeptEffect(id),
        };
    }

    /// <summary>The PC leaves or is replaced: its CEquipment's set effects stop (PCBase::ClearEffects).</summary>
    static void ReleaseSetEffects(Remote r) => r.SetNames.Release();
}
