using Godot;

namespace Ms2Godot.Net;

// The own pc's set effects (CEquipment::FUN_1411eaa00, equipment.cpp:2057-2070): the worn sets' effects kept on the own body,
// started and stopped by Ms2.Ui.Items.EquipmentSetName's refresh (ownSetName).
public partial class LiveSession
{
    /// <summary>The field's effect layer the kept set effects are of (a new field numbers its kept ids again).</summary>
    object ownSetFxScope;
    /// <summary>The own body is in, so a set effect can start on it (a new MyPC has none until OnAddUser builds it).</summary>
    bool ownSetFxReady;

    /// <summary>The effect service as the own CEquipment uses it: the PC's object kind is MyPC's.</summary>
    Ms2.Ui.Items.EquipmentSetName.EffectHost OwnSetEffectHost() => new()
    {
        Start = StartOwnSetEffect,
        Stop = StopOwnSetEffect,
        Alive = OwnSetEffectAlive,
    };

    int StartOwnSetEffect(string name, int group)
    {
        if (!ownSetFxReady || player == null || !IsInstanceValid(player) || player.Visual == null) return 0;
        int id = SpawnKeptEffect(name, player.Visual, Ms2.Audio.SoundMusicEffectState.CasterMyPc);
        if (id != 0) ownSetFxScope = KeptEffectScope;
        if (LiveCheck) GD.Print($"live: set effect {name} on layer {group}{(id == 0 ? " did not spawn" : "")}");
        return id;
    }

    void StopOwnSetEffect(int id)
    {
        if (id != 0 && ReferenceEquals(ownSetFxScope, KeptEffectScope)) StopKeptEffect(id);
    }

    bool OwnSetEffectAlive(int id) => ReferenceEquals(ownSetFxScope, KeptEffectScope) && IsKeptEffect(id);

    /// <summary>The own body is built: the set's effects play on it (the old body's are gone), and the ground attribute and the
    /// name's flag go to it.</summary>
    void ReplayOwnSetEffects()
    {
        ownSetFxReady = true;
        if (SetItemTable() is { } table) ownSetName.Replay(table);
        PushOwnSetName();
    }

    /// <summary>The set name, its flag and the ground attribute to the own body.</summary>
    void PushOwnSetName()
    {
        if (player == null || !IsInstanceValid(player)) return;
        player.SetName = ownSetName.Name;
        player.SetNameShowsEffect = ownSetName.HasName;
        player.SetGround = ownSetName.Ground;
    }
}
