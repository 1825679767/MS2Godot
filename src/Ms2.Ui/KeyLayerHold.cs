namespace Ms2.Ui;

/// <summary>
/// One dialog's hold on the key input layers (<see cref="KeyInputLayers"/>): the channels it takes while it is up and gives back
/// when it is hidden, closed or destroyed. <see cref="Take"/> and <see cref="Give"/> are idempotent per instance: the layer is a
/// set member in the client (FUN_141901170), so a second take changes nothing, and a hold that was never taken, or was given back
/// already, gives nothing back. An old instance of a dialog that is reopened under the same type id cannot erase the layer the new
/// one took, whichever of the two comes first (<see cref="KeyInputLayers.Give"/>).
/// </summary>
public sealed class KeyLayerHold
{
    /// <summary>Channel masks of FUN_141901310: 1 move, 2 skill, 4 attack.</summary>
    public const uint Move = 1, MoveAndSkill = 3, MoveAndAttack = 5;

    readonly uint channels;
    readonly int layer;

    /// <summary>A hold of <paramref name="channels"/> (a mask) under <paramref name="layer"/> (the dialog's type id).</summary>
    public KeyLayerHold(uint channels, int layer) { this.channels = channels; this.layer = layer; }

    /// <summary>This instance took the layer and has not given it back.</summary>
    public bool Held => KeyInput.Shared.Holds(this, layer);

    /// <summary>Takes the channels (the client's block call, release 0).</summary>
    public void Take()
    {
        if (Held) return;
        KeyInput.Take(this, channels, layer);
    }

    /// <summary>Gives the channels back (the client's release call, 1).</summary>
    public void Give()
    {
        if (!Held) return;
        KeyInput.Give(this, layer);
    }
}
