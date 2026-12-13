namespace Ms2.Ui;

/// <summary>
/// The layout of the connected pads (<see cref="PadKinds"/>) for <see cref="GamePadKeys"/>' face buttons, by the rule of
/// GameOptionHost.DetectPadKind (so the button read and the key icon agree): <see cref="PadKinds.XInput"/> when any pad's name says
/// Xbox or XInput, <see cref="PadKinds.Dual"/> when only other pads are there, XInput with none. The names are read once and kept
/// until <see cref="OnConnection"/>: any pad joining or leaving can change the answer (DetectGamePad runs again on every device
/// change), not only pad 0.
/// </summary>
public sealed class PadKindCache
{
    readonly System.Func<System.Collections.Generic.IEnumerable<string>> names;
    int kind = -1;

    public PadKindCache(System.Func<System.Collections.Generic.IEnumerable<string>> names) => this.names = names;

    public int Kind => kind < 0 ? kind = Read() : kind;

    /// <summary>A pad joined or left (<paramref name="device"/> any of them): read the names again at the next <see cref="Kind"/>.</summary>
    public void OnConnection(long device, bool on) => kind = -1;

    int Read()
    {
        bool other = false;
        foreach (string name in names())
        {
            string n = name.ToLowerInvariant();
            if (n.Contains("xbox") || n.Contains("xinput")) return PadKinds.XInput;
            other = true;
        }
        return other ? PadKinds.Dual : PadKinds.XInput;
    }
}
