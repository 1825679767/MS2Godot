using Godot;
using Ms2.Formats.Pack;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Net.Wire;
using Ms2.Ui;

namespace Ms2Godot.Net;

// Server extension BalanceTables (docs/server-extensions.md): the numbers of the connected server over the data files' ones.
public partial class LiveSession
{
    BalanceTablesClient balance;
    PackSet balancePacks;

    /// <summary>Main thread: the server's numbers came, changed or went. For what is on the screen already; the tables follow by themselves.</summary>
    public event Action BalanceNumbersChanged;

    /// <summary>The numbers' client over the session's pack set; null without data.</summary>
    BalanceTablesClient Balance()
    {
        try
        {
            var packs = PackSet.Shared(Settings.DataDir);
            if (balancePacks != null && balancePacks != packs) ResetBalance();       // the other data set shows its own numbers again
            if (balance == null || balancePacks != packs)
                (balance, balancePacks) = (new BalanceTablesClient(BalanceOverlay.Of(packs), ProjectSettings.GlobalizePath("user://balance")), packs);
            return balance;
        }
        catch (Exception ex) { GD.PushWarning("live: balance tables without data: " + ex.Message); return null; }
    }

    /// <summary>A login starts, or the session ends: no other server's numbers stay.</summary>
    void ResetBalance()
    {
        var client = balance;
        balance = null;
        if (client?.Reset() == true && balancePacks != null) BalanceChanged();
    }

    /// <summary>A game connection opened: one without the extension shows the data files' numbers.</summary>
    void BalanceConnected(TcpTransport g)
    {
        if (balance?.Connected(g.Session?.Extensions ?? ExtensionSet.Empty) == true) BalanceChanged();
    }

    void OnBalanceTables(ExtensionSet agreed, RawPacket p)
    {
        try
        {
            if (BalanceTablesMessage.Accept(agreed, p) is not { } message || Balance() is not { } client) return;
            var (send, changed) = client.Take(message);
            if (send != null) Send(send);
            if (LogPackets) GD.Print($"live: extension balance tables: {(send != null ? "asked" : changed ? "taken" : "no change")}");
            if (changed) BalanceChanged();
        }
        catch (Exception ex) { GD.PushWarning("live: extension balance tables does not read: " + ex.Message); }
    }

    /// <summary>The tables follow by themselves; this is for the places that keep a number.</summary>
    void BalanceChanged()
    {
        GameTables.RefreshBalance(balancePacks);
        ReadHomeCooltimes();
        var constants = Constants();
        if (constants != null && LiveTamingBars.Live is { } bars) bars.ReadMaxPoint(constants);
        BalanceNumbersChanged?.Invoke();
        if (LogPackets && !BalanceOverlay.Of(balancePacks).Current.IsEmpty) LogBalance(balancePacks, constants);
    }

    /// <summary>MS2_LIVE_PACKETS: which numbers the server has otherwise than the data files (none on a server with the same data).</summary>
    static void LogBalance(PackSet packs, ClientConstants constants)
    {
        string language = GameOptions.StringLanguage;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var other = constants?.ServerChanges().ToList() ?? new();
                EngineCalls.Print($"live: balance constants: {other.Count} differ" +
                    string.Concat(other.Take(40).Select(c => $"; {c.Key} {c.Own ?? "none"} -> {c.Server ?? "none"}")));
                var guild = Ms2Godot.Ui.WindowTables.GuildTables(packs, language);
                _ = (guild.Skills.Get(0, 0), guild.Houses.Get(0, 0), guild.Npcs.Get(0, 0));
                EngineCalls.Print("live: balance tables, rows differ/sent: " + string.Join(", ", GameTables.Shared(packs, language).CompareBalance()
                    .OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => $"{t.Key} {t.Value.Differ}/{t.Value.Sent}")));
            }
            catch (Exception ex) { EngineCalls.Warn("live: balance tables compare: " + ex.Message); }
        });
    }
}
