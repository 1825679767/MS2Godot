using System.Buffers.Binary;
using System.Security.Cryptography;
using Ms2.Net.Wire;

namespace Ms2.Net;

/// <summary>
/// The client's half of the SessionResume extension's proof (docs/server-extensions.md, bit 5): from the server's public key and one of
/// its own it has a secret only the two of them know, and with it the code at the end of a reconnect request. The secret never goes over
/// the connection and is never logged. A code is good for one connection alone: it covers the numbers of that connection's hello.
/// </summary>
public sealed class ResumeSecret {
    /// <summary>A public key on the wire: X and Y of the P-256 point, 32 bytes each, big endian.</summary>
    public const int KeySize = 64;
    public const int CodeSize = 32;

    static ReadOnlySpan<byte> SecretLabel => "M2EX resume secret"u8;
    static ReadOnlySpan<byte> RequestLabel => "M2EX resume request"u8;

    readonly byte[] secret;
    public byte[] ServerKey { get; }
    /// <summary>This client's public key, the answer to the server's.</summary>
    public byte[] ClientKey { get; }

    ResumeSecret(byte[] serverKey, byte[] clientKey, byte[] secret) { ServerKey = serverKey; ClientKey = clientKey; this.secret = secret; }

    /// <summary>Draws a key and makes the secret with the server's. Throws when that is no key of the curve.</summary>
    public static ResumeSecret With(byte[] serverKey) {
        using var own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return With(own, serverKey);
    }

    internal static ResumeSecret With(ECDiffieHellman own, byte[] serverKey) {
        if (serverKey.Length != KeySize) throw new InvalidDataException($"a resume key of {serverKey.Length} bytes");
        using var peer = ECDiffieHellman.Create(new ECParameters {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = serverKey[..(KeySize / 2)], Y = serverKey[(KeySize / 2)..] },
        });
        using var key = peer.PublicKey;
        var q = own.ExportParameters(false).Q;
        byte[] clientKey = [.. q.X, .. q.Y];
        return new(serverKey, clientKey, own.DeriveKeyFromHash(key, HashAlgorithmName.SHA256, SecretLabel.ToArray(), [.. serverKey, .. clientKey]));
    }

    /// <summary>The code of a reconnect request on the connection that began with <paramref name="hello"/>.</summary>
    public byte[] Code(Handshake hello, long account, long character, int sequence) {
        Span<byte> text = stackalloc byte[RequestLabel.Length + 28];
        RequestLabel.CopyTo(text);
        var v = text[RequestLabel.Length..];
        BinaryPrimitives.WriteUInt32LittleEndian(v, hello.ServerRecvIv);
        BinaryPrimitives.WriteUInt32LittleEndian(v[4..], hello.ServerSendIv);
        BinaryPrimitives.WriteInt64LittleEndian(v[8..], account);
        BinaryPrimitives.WriteInt64LittleEndian(v[16..], character);
        BinaryPrimitives.WriteInt32LittleEndian(v[24..], sequence);
        return HMACSHA256.HashData(secret, text);
    }
}
