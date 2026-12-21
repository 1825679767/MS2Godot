namespace Ms2.Net;

/// <summary>
/// One protocol flavour: the version the handshake and cipher use, and the opcode numbers of both directions. The packet classes
/// name their opcode by the Inbound / Outbound enum member; the profile maps that name to the wire number, so a later profile
/// (another client version) changes the numbers here and no packet class. Per-packet layout differences stay in the packet classes.
/// KMS 2525 and GMS2 (version 12) are the profiles.
/// </summary>
public sealed class ProtocolProfile {
    public string Name { get; }
    /// <summary>The client version the server hello must carry (CNetworkService::OnRequestVersion checks it) and the cipher is keyed with.</summary>
    public uint Version { get; }
    readonly Dictionary<Inbound, ushort> inbound;
    readonly Dictionary<Outbound, ushort> outbound;
    readonly Dictionary<ushort, Inbound> inboundByNumber;

    public ProtocolProfile(string name, uint version, IReadOnlyDictionary<Inbound, ushort> inbound, IReadOnlyDictionary<Outbound, ushort> outbound) {
        Name = name; Version = version;
        this.inbound = new(inbound); this.outbound = new(outbound);
        inboundByNumber = this.inbound.ToDictionary(kv => kv.Value, kv => kv.Key);
    }

    /// <summary>The same opcode tables under another name, one dialect of the profile's servers.</summary>
    ProtocolProfile(string name, ProtocolProfile family, bool extendedValues) {
        Name = name; Version = family.Version; Family = family; ExtendedValues = extendedValues;
        inbound = family.inbound; outbound = family.outbound; inboundByNumber = family.inboundByNumber;
    }

    /// <summary>The stock profile this one is a dialect of; null for a stock profile.</summary>
    public ProtocolProfile Family { get; }

    /// <summary>
    /// True on the <see cref="ServerDialect.Extended"/> dialect: a server that widens some values and sends its own packets (0xE000 on). The
    /// readers that differ check this; every stock profile has it false, so a stock server reads and writes exactly as before.
    /// </summary>
    public bool ExtendedValues { get; }

    /// <summary>The numbers the enums carry.</summary>
    public static readonly ProtocolProfile Kms2525 = new("KMS2 2525", 2525,
        Enum.GetValues<Inbound>().ToDictionary(o => o, o => (ushort) o),
        Enum.GetValues<Outbound>().ToDictionary(o => o, o => (ushort) o));

    /// <summary>GMS2 (the server hello carries version 12): the numbers of the Maple2 upstream server's SendOp / RecvOp tables, see <see cref="Gms2Opcodes"/>.</summary>
    public static readonly ProtocolProfile Gms2 = new("GMS2 12", 12, Gms2Opcodes.InboundNumbers, Gms2Opcodes.OutboundNumbers);

    /// <summary>GMS2 from a server of the extended dialect (<see cref="ServerDialects"/>): the GMS2 numbers, <see cref="ExtendedValues"/> set.</summary>
    public static readonly ProtocolProfile Gms2Extended = new("GMS2 12 extended", Gms2, true);

    /// <summary>
    /// The profile of a server hello's version: 2525 is KMS2 (the one version CNetworkService::OnRequestVersion @0x14153ad10, networkservice.cpp:835, accepts: 0x9dd, else its message box), 12 is GMS2.
    /// Null for any other version, which the caller refuses.
    /// </summary>
    public static ProtocolProfile ForVersion(uint version) => version == Kms2525.Version ? Kms2525 : version == Gms2.Version ? Gms2 : null;

    /// <summary>True for the GMS2 profile: the packets whose layout differs from KMS2 branch on this (the upstream Maple2 server's layouts).</summary>
    public bool IsGms2 => this == Gms2 || Family == Gms2;

    /// <summary>
    /// The profile a server of the dialect speaks: GMS2 on <see cref="ServerDialect.Extended"/> is <see cref="Gms2Extended"/>; any other pair
    /// (KMS2, or the stock dialect) is the profile itself.
    /// </summary>
    public ProtocolProfile WithDialect(ServerDialect dialect) => dialect == ServerDialect.Extended && this == Gms2 ? Gms2Extended : this;

    /// <summary>The versions <see cref="ForVersion"/> knows, for messages.</summary>
    public static string KnownVersions => $"{Kms2525.Name}, {Gms2.Name}";

    /// <summary>The profile new channels use until the hello is read.</summary>
    public static ProtocolProfile Default => Kms2525;

    public ushort Number(Inbound op) => inbound.TryGetValue(op, out var n) ? n : throw new KeyNotFoundException($"{Name}: no inbound number for {op}");
    public ushort Number(Outbound op) => outbound.TryGetValue(op, out var n) ? n : throw new KeyNotFoundException($"{Name}: no outbound number for {op}");
    /// <summary>True when the profile has a number for the outbound op (Number throws otherwise).</summary>
    public bool Has(Outbound op) => outbound.ContainsKey(op);
    public bool TryInbound(ushort number, out Inbound op) => inboundByNumber.TryGetValue(number, out op);
    public bool Is(ushort number, Inbound op) => inbound.TryGetValue(op, out var n) && n == number;
}
