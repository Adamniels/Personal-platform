using System.Buffers.Text;
using System.Security.Cryptography;

namespace Notifications.Settings;

/// <summary>
/// The key Web Push is signed with, by VAPID, the standard by which a push service knows which
/// server a message comes from: a P-256 private key, set as base64 of its SEC1 DER, as
/// <see cref="HowToMake"/> makes it. The public key, which a browser is given when it subscribes,
/// is derived from it and is no setting. See "Settings" in notifications/README.md.
/// </summary>
public sealed class VapidKey
{
    /// <summary>How the key is made, as the refusals and infra/hosted/.env.example say. macOS's own
    /// openssl, LibreSSL, can.</summary>
    public const string HowToMake = "openssl ecparam -name prime256v1 -genkey -noout -outform DER | base64 | tr -d '\\n'";

    private VapidKey(string publicKey, string privateKey)
    {
        PublicKey = publicKey;
        PrivateKey = privateKey;
    }

    /// <summary>The public key as Web Push gives it to a browser: the uncompressed point, 65 bytes,
    /// in base64url without padding.</summary>
    public string PublicKey { get; }

    /// <summary>The private scalar, 32 bytes, in base64url without padding, the form Web Push
    /// signing takes. A secret, which <see cref="ToString"/> leaves out.</summary>
    internal string PrivateKey { get; }

    /// <summary>The key from its setting's text.</summary>
    /// <exception cref="FormatException">It is not base64 of a P-256 key in SEC1 DER; the message
    /// never holds the text.</exception>
    public static VapidKey Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] der;
        try
        {
            der = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw new FormatException($"is not base64; make one with {HowToMake}");
        }

        using var key = ECDsa.Create();
        try
        {
            key.ImportECPrivateKey(der, out var read);
            if (read != der.Length)
            {
                throw new CryptographicException("trailing bytes");
            }
        }
        catch (CryptographicException)
        {
            throw new FormatException($"is not an EC private key in SEC1 DER; make one with {HowToMake}");
        }

        var parameters = key.ExportParameters(includePrivateParameters: true);
        if (parameters.Curve.Oid?.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
        {
            throw new FormatException($"is a key on another curve than P-256, prime256v1; make one with {HowToMake}");
        }

        var point = new byte[65];
        point[0] = 0x04;
        parameters.Q.X!.CopyTo(point, 1);
        parameters.Q.Y!.CopyTo(point, 33);
        return new VapidKey(Base64Url.EncodeToString(point), Base64Url.EncodeToString(parameters.D!));
    }

    /// <summary>A key made for this process alone, for <see cref="PushMode.Fake"/> without a key
    /// set: a browser still subscribes with a public key, and nothing is signed with it.</summary>
    public static VapidKey Generate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return Parse(Convert.ToBase64String(key.ExportECPrivateKey()));
    }

    /// <summary>The key as a signer, for VAPID's ES256 signature, disposed by its caller.</summary>
    internal ECDsa Signer()
    {
        var point = Base64Url.DecodeFromChars(PublicKey);
        return ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = point[1..33], Y = point[33..] },
            D = Base64Url.DecodeFromChars(PrivateKey),
        });
    }

    /// <summary>The public half only.</summary>
    public override string ToString() => $"VapidKey {{ PublicKey = {PublicKey} }}";
}