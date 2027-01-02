using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Notifications.Settings;

namespace Notifications.Push;

/// <summary>
/// Message encryption for Web Push, RFC 8291, in the <c>aes128gcm</c> content coding of RFC 8188,
/// the one every push service takes, Apple's included. Written on .NET's own ECDH, HKDF and
/// AES-GCM, since the WebPush package the card named sends only the older drafts' <c>aesgcm</c>,
/// see "Sending" in notifications/README.md. <c>PushTests</c> holds it to RFC 8291's own example.
/// </summary>
public static class WebPushCrypto
{
    /// <summary>The one record's size. A message is one record, so its text is at most
    /// <see cref="MaxPlaintext"/> bytes.</summary>
    public const int RecordSize = 4096;

    /// <summary>The record, less the padding delimiter and AES-GCM's 16 byte tag, and the header
    /// of 86 bytes, so the whole body stays within the 4096 bytes a push service must take.</summary>
    public const int MaxPlaintext = RecordSize - 86 - 16 - 1;

    /// <summary>The body of a push message carrying <paramref name="plaintext"/> to the browser
    /// whose public key and auth secret are given, with a new salt and a new key pair of the
    /// sender's for every message.</summary>
    public static byte[] Encrypt(byte[] plaintext, byte[] userAgentPublic, byte[] authSecret)
    {
        using var sender = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(plaintext, userAgentPublic, authSecret, RandomNumberGenerator.GetBytes(16), sender);
    }

    /// <summary><see cref="Encrypt(byte[], byte[], byte[])"/> with the salt and the sender's key
    /// pair given, for RFC 8291's example.</summary>
    internal static byte[] Encrypt(byte[] plaintext, byte[] userAgentPublic, byte[] authSecret, byte[] salt, ECDiffieHellman sender)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(userAgentPublic);
        ArgumentNullException.ThrowIfNull(authSecret);
        ArgumentNullException.ThrowIfNull(sender);
        if (plaintext.Length > MaxPlaintext)
        {
            throw new ArgumentException($"a push message holds at most {MaxPlaintext} bytes", nameof(plaintext));
        }

        if (userAgentPublic.Length != 65 || userAgentPublic[0] != 0x04 || authSecret.Length != 16 || salt.Length != 16)
        {
            throw new ArgumentException("not a subscription's keys");
        }

        using var browser = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = userAgentPublic[1..33], Y = userAgentPublic[33..] },
        });
        var point = sender.ExportParameters(includePrivateParameters: false).Q;
        byte[] senderPublic = [0x04, .. point.X!, .. point.Y!];
        var shared = sender.DeriveRawSecretAgreement(browser.PublicKey);

        // RFC 8291 section 3.4: the input keying material from the shared secret, keyed by the
        // auth secret and bound to both public keys.
        byte[] keyInfo = [.. "WebPush: info\0"u8, .. userAgentPublic, .. senderPublic];
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 32, authSecret, keyInfo);
        // RFC 8188 section 2.2 and 2.3: the content encryption key and the nonce, from the salt.
        var prk = HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt);
        var key = HKDF.Expand(HashAlgorithmName.SHA256, prk, 16, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.Expand(HashAlgorithmName.SHA256, prk, 12, "Content-Encoding: nonce\0"u8.ToArray());

        // The last and only record: the text, then the delimiter 2, with no more padding.
        byte[] record = [.. plaintext, 0x02];
        var body = new byte[16 + 4 + 1 + 65 + record.Length + 16];
        salt.CopyTo(body, 0);
        BinaryPrimitives.WriteUInt32BigEndian(body.AsSpan(16, 4), RecordSize);
        body[20] = 65;
        senderPublic.CopyTo(body, 21);
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, record, body.AsSpan(86, record.Length), body.AsSpan(86 + record.Length, 16));
        return body;
    }
}

/// <summary>
/// Voluntary Application Server Identification, RFC 8292: the <c>Authorization</c> header by which
/// a push service knows the message comes from the server the browser subscribed with, a JWT
/// signed with ES256 by <see cref="VapidKey"/> for the push service's origin, and the key itself.
/// Its subject is the platform's public origin, never the owner's email address, since it is sent
/// to Apple and the others.
/// </summary>
public static class Vapid
{
    /// <summary>How long a signature holds; RFC 8292 allows at most a day.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(12);

    /// <summary>The header's value, <c>vapid t=&lt;jwt&gt;, k=&lt;public key&gt;</c>, for a message
    /// to <paramref name="endpoint"/>.</summary>
    public static string Authorization(Uri endpoint, string subject, VapidKey key, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(key);
        var audience = endpoint.GetLeftPart(UriPartial.Authority);
        var header = Segment(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["typ"] = "JWT", ["alg"] = "ES256" }));
        var claims = Segment(JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["aud"] = audience,
            ["exp"] = (now + Lifetime).ToUnixTimeSeconds(),
            ["sub"] = subject,
        }));
        var signingInput = $"{header}.{claims}";
        using var signer = key.Signer();
        // JWS takes the signature as r and s, 32 bytes each, the form SignData gives by default.
        var signature = signer.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return $"vapid t={signingInput}.{Segment(signature)}, k={key.PublicKey}";
    }

    private static string Segment(byte[] bytes) => Base64Url.EncodeToString(bytes);
}