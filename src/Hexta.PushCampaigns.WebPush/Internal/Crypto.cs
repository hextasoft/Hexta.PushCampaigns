using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Hexta.PushCampaigns.WebPush.Internal;

/// <summary>URL-safe base64 without padding (RFC 4648 section 5), as Web Push and JWT use. Also accepts padding and the standard alphabet.</summary>
internal static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool TryDecode(string? text, [NotNullWhen(true)] out byte[]? bytes)
    {
        bytes = null;
        if (string.IsNullOrEmpty(text) || text.Length > 8192)
        {
            return false;
        }

        var builder = new StringBuilder(text.Length + 3);
        foreach (var character in text.TrimEnd('='))
        {
            builder.Append(character switch
            {
                '-' => '+',
                '_' => '/',
                _ => character,
            });
        }

        switch (builder.Length % 4)
        {
            case 1:
                return false;
            case 2:
                builder.Append("==");
                break;
            case 3:
                builder.Append('=');
                break;
        }

        var buffer = new byte[builder.Length / 4 * 3];
        if (!Convert.TryFromBase64String(builder.ToString(), buffer, out var written))
        {
            return false;
        }

        bytes = buffer.AsSpan(0, written).ToArray();
        return true;
    }
}

/// <summary>Conversions between .NET's <see cref="ECParameters"/> and the raw forms Web Push uses.</summary>
internal static class EcKeys
{
    public const int PublicKeyLength = 65;
    public const int PrivateKeyLength = 32;

    private static readonly BigInteger CurvePrime = BigInteger.Parse(
        "0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF", NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static readonly BigInteger CurveB = BigInteger.Parse(
        "05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B", NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    /// <summary>0x04 || X || Y, each coordinate 32 bytes.</summary>
    public static byte[] ToUncompressedPoint(ECPoint point)
    {
        var bytes = new byte[PublicKeyLength];
        bytes[0] = 0x04;
        FixedLength(point.X!).CopyTo(bytes, 1);
        FixedLength(point.Y!).CopyTo(bytes, 33);
        return bytes;
    }

    public static ECPoint FromUncompressedPoint(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != PublicKeyLength || bytes[0] != 0x04)
        {
            throw new CryptographicException("Expected an uncompressed P-256 point (65 bytes starting with 0x04).");
        }

        // Checked here because platforms report a point off the curve differently (Windows throws
        // PlatformNotSupportedException), and a browser key is untrusted input.
        if (!IsOnCurve(bytes.Slice(1, 32), bytes.Slice(33, 32)))
        {
            throw new CryptographicException("The point is not on the P-256 curve.");
        }

        return new ECPoint { X = bytes.Slice(1, 32).ToArray(), Y = bytes.Slice(33, 32).ToArray() };
    }

    /// <summary>y² = x³ − 3x + b (mod p), with 0 &lt;= x, y &lt; p (SEC 2, secp256r1).</summary>
    private static bool IsOnCurve(ReadOnlySpan<byte> xBytes, ReadOnlySpan<byte> yBytes)
    {
        var x = new BigInteger(xBytes, isUnsigned: true, isBigEndian: true);
        var y = new BigInteger(yBytes, isUnsigned: true, isBigEndian: true);
        if (x >= CurvePrime || y >= CurvePrime)
        {
            return false;
        }

        var left = BigInteger.ModPow(y, 2, CurvePrime);
        var right = ((BigInteger.ModPow(x, 3, CurvePrime) - (3 * x) + CurveB) % CurvePrime + CurvePrime) % CurvePrime;
        return left == right;
    }

    /// <summary>Left-pads a big-endian number to 32 bytes (export can drop leading zero bytes on some platforms).</summary>
    public static byte[] FixedLength(byte[] value)
    {
        if (value.Length == 32)
        {
            return value;
        }

        var padded = new byte[32];
        value.AsSpan(Math.Max(0, value.Length - 32)).CopyTo(padded.AsSpan(Math.Max(0, 32 - value.Length)));
        return padded;
    }
}

/// <summary>
/// Message encryption for Web Push (RFC 8291) with the aes128gcm content coding (RFC 8188): one record, no padding
/// beyond the 0x02 delimiter. Built only on the base class library (ADR 0012).
/// </summary>
internal static class WebPushEncryptor
{
    public const int SaltLength = 16;
    public const int AuthSecretLength = 16;
    public const int TagLength = 16;

    /// <summary>Salt (16) + record size (4) + key id length (1) + key id, the application server's public key (65).</summary>
    public const int HeaderLength = SaltLength + 4 + 1 + EcKeys.PublicKeyLength;

    /// <summary>RFC 8030 section 7.2: push services must accept at least 4,096 bytes of encrypted body.</summary>
    public const int MaxBodyLength = 4096;

    /// <summary>The largest plaintext that still fits in <see cref="MaxBodyLength"/>: 4,096 − 86 − 1 − 16 = 3,993 bytes.</summary>
    public const int MaxPlaintextLength = MaxBodyLength - HeaderLength - 1 - TagLength;

    private const int RecordSize = 4096;

    private static readonly byte[] KeyInfoPrefix = "WebPush: info\0"u8.ToArray();
    private static readonly byte[] ContentEncryptionKeyInfo = "Content-Encoding: aes128gcm\0"u8.ToArray();
    private static readonly byte[] NonceInfo = "Content-Encoding: nonce\0"u8.ToArray();

    /// <summary>Encrypts for one subscription with a new ephemeral key and a random salt.</summary>
    public static byte[] Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> userAgentPublicKey, ReadOnlySpan<byte> authSecret)
    {
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        Span<byte> salt = stackalloc byte[SaltLength];
        RandomNumberGenerator.Fill(salt);
        return Encrypt(plaintext, userAgentPublicKey, authSecret, ephemeral, salt);
    }

    /// <summary>Encrypts with a given application-server key and salt. Tests use it with the RFC 8291 test vector.</summary>
    public static byte[] Encrypt(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> userAgentPublicKey,
        ReadOnlySpan<byte> authSecret,
        ECDiffieHellman applicationServerKey,
        ReadOnlySpan<byte> salt)
    {
        ArgumentNullException.ThrowIfNull(applicationServerKey);
        if (plaintext.Length > MaxPlaintextLength)
        {
            throw new ArgumentException($"The payload is larger than {MaxPlaintextLength} bytes.", nameof(plaintext));
        }

        if (authSecret.Length != AuthSecretLength)
        {
            throw new CryptographicException("The authentication secret must be 16 bytes.");
        }

        if (salt.Length != SaltLength)
        {
            throw new ArgumentException("The salt must be 16 bytes.", nameof(salt));
        }

        var applicationServerPublicKey = EcKeys.ToUncompressedPoint(applicationServerKey.ExportParameters(false).Q);

        byte[] sharedSecret;
        using (var userAgentKey = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = EcKeys.FromUncompressedPoint(userAgentPublicKey),
        }))
        {
            sharedSecret = applicationServerKey.DeriveRawSecretAgreement(userAgentKey.PublicKey);
        }

        // key_info = "WebPush: info" || 0x00 || ua_public || as_public; IKM = HKDF(auth_secret, ecdh_secret, key_info, 32)
        var keyInfo = new byte[KeyInfoPrefix.Length + (2 * EcKeys.PublicKeyLength)];
        KeyInfoPrefix.CopyTo(keyInfo, 0);
        userAgentPublicKey.CopyTo(keyInfo.AsSpan(KeyInfoPrefix.Length));
        applicationServerPublicKey.CopyTo(keyInfo, KeyInfoPrefix.Length + EcKeys.PublicKeyLength);

        Span<byte> inputKeyingMaterial = stackalloc byte[32];
        Span<byte> pseudorandomKey = stackalloc byte[32];
        Span<byte> contentEncryptionKey = stackalloc byte[16];
        Span<byte> nonce = stackalloc byte[12];
        try
        {
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedSecret, inputKeyingMaterial, authSecret, keyInfo);
            HKDF.Extract(HashAlgorithmName.SHA256, inputKeyingMaterial, salt, pseudorandomKey);
            HKDF.Expand(HashAlgorithmName.SHA256, pseudorandomKey, contentEncryptionKey, ContentEncryptionKeyInfo);
            HKDF.Expand(HashAlgorithmName.SHA256, pseudorandomKey, nonce, NonceInfo);

            var body = new byte[HeaderLength + plaintext.Length + 1 + TagLength];
            salt.CopyTo(body);
            BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(SaltLength), RecordSize);
            body[SaltLength + 4] = EcKeys.PublicKeyLength;
            applicationServerPublicKey.CopyTo(body, SaltLength + 5);

            var padded = new byte[plaintext.Length + 1];
            plaintext.CopyTo(padded);
            padded[^1] = 0x02; // last-record delimiter, no further padding

            using var aes = new AesGcm(contentEncryptionKey, TagLength);
            aes.Encrypt(
                nonce,
                padded,
                body.AsSpan(HeaderLength, padded.Length),
                body.AsSpan(HeaderLength + padded.Length, TagLength));
            CryptographicOperations.ZeroMemory(padded);
            return body;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sharedSecret);
            CryptographicOperations.ZeroMemory(inputKeyingMaterial);
            CryptographicOperations.ZeroMemory(pseudorandomKey);
            CryptographicOperations.ZeroMemory(contentEncryptionKey);
        }
    }
}
