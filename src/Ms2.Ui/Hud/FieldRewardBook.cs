using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>
/// The field rewards of the game server the character is on (<see cref="FieldRewardMessage"/>): the last snapshot with its updates.
/// It goes with the game connection; the next server sends its own.
/// </summary>
public sealed class FieldRewardBook
{
    /// <summary>The milliseconds the countdowns run on.</summary>
    public Func<long> Clock = () => Environment.TickCount64;

    FieldRewardMessage snapshot;
    long receivedAt;

    /// <summary>The list changed (a snapshot or a clear, map -1), or one map's amounts (an update).</summary>
    public event Action<int> Changed;

    public IReadOnlyList<FieldRewardField> Fields => snapshot?.Fields ?? (IReadOnlyList<FieldRewardField>)Array.Empty<FieldRewardField>();
    public int Rotation => snapshot?.Rotation ?? 0;
    public int Refills => snapshot?.Refills ?? 1;
    public int Refilled => snapshot?.Refilled ?? 1;
    public int SecondsLeft => Left(snapshot?.SecondsLeft ?? 0);
    public int NextRefillSeconds => Left(snapshot?.NextRefillSeconds ?? 0);

    /// <summary>The seconds less the time since the snapshot came, not below 0.</summary>
    int Left(int seconds) => (int)Math.Max(0, seconds - (Clock() - receivedAt) / 1000);

    public FieldRewardField Find(int mapId)
    {
        foreach (var f in Fields) if (f.MapId == mapId) return f;
        return null;
    }

    /// <summary>One message. An update of another rotation, or of a map or an item the snapshot does not list, changes nothing.</summary>
    public void Apply(FieldRewardMessage m)
    {
        switch (m.Kind)
        {
            case FieldRewardMessage.Snapshot:
                snapshot = m;
                receivedAt = Clock();
                Changed?.Invoke(-1);
                break;
            case FieldRewardMessage.Clear:
                Clear();
                break;
            case FieldRewardMessage.Update:
                if (snapshot == null || m.Rotation != snapshot.Rotation || Find(m.MapId) is not { } f) return;
                int i = f.Items.FindIndex(e => e.ItemId == m.ItemId);
                if (i < 0) return;
                f.Items[i] = f.Items[i] with { Amount = m.Amount };
                f.DropsLeft = m.DropsLeft;
                Changed?.Invoke(m.MapId);
                break;
        }
    }

    /// <summary>A clear message, or the game connection closed.</summary>
    public void Clear()
    {
        if (snapshot == null) return;
        snapshot = null;
        Changed?.Invoke(-1);
    }
}
