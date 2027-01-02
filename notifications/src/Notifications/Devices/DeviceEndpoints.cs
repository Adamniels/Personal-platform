using System.Buffers.Text;
using System.Security.Cryptography;

using Dapper;

using Microsoft.AspNetCore.Http.HttpResults;

using Notifications.Api;
using Notifications.Settings;

using Npgsql;

using PlatformData;

namespace Notifications.Devices;

/// <summary>A device notifications are sent to, as the API answers it. Its endpoint and keys stay
/// in the service.</summary>
/// <param name="Name">Made from the browser and the system, see <see cref="DeviceName"/>.</param>
/// <param name="LastSentAt">When a push service last took a notification for it, null before
/// the first.</param>
/// <param name="OffAt">When its push service said the subscription is gone, null while it
/// receives notifications.</param>
public sealed record Device(Guid Id, string Name, DateTime AddedAt, DateTime? LastSentAt, DateTime? OffAt);

/// <summary>A browser's push subscription, as <c>PushSubscription.toJSON()</c> gives it.</summary>
public sealed record SubscriptionInput(string? Endpoint, SubscriptionKeys? Keys);

/// <summary>The subscription's keys, base64url, RFC 8291.</summary>
/// <param name="P256dh">The browser's P-256 public key, the uncompressed point.</param>
/// <param name="Auth">The browser's 16 byte auth secret.</param>
public sealed record SubscriptionKeys(string? P256dh, string? Auth);

/// <summary>The public key a browser subscribes with, base64url, the application server key of
/// the Push API.</summary>
public sealed record PushKey(string PublicKey);

/// <summary>
/// <c>/notifications/api/devices</c>: the user's devices, each one browser's subscription, turned
/// on from that browser and listed. See "Devices" in notifications/README.md.
/// </summary>
public static class DeviceEndpoints
{
    // A device as answered. The columns are in the order of Device's parameters, which Dapper
    // matches them by.
    internal const string Select = "SELECT id AS Id, name AS Name, added_at AS AddedAt, last_sent_at AS LastSentAt, off_at AS OffAt FROM devices";

    public static IEndpointRouteBuilder MapDevices(this IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);

        routes.MapGet("/notifications/api/push-key", (VapidKey key) => TypedResults.Ok(new PushKey(key.PublicKey)))
            .UserRoute("pushKey", "The key a browser subscribes with",
                "The public VAPID key, base64url, which the Push API takes as its applicationServerKey.");

        var devices = routes.MapGroup("/notifications/api/devices");

        devices.MapGet("", List)
            .UserRoute("listDevices", "The user's devices", "Those turned on first, first; one that is off still shows, with when it went off.");

        devices.MapPost("", TurnOn)
            .UserRoute("turnOnDevice", "Turn on notifications on a device",
                "From the browser's push subscription. 201 with the device when it is new, 200 when the endpoint is a device already, which is then on again with the keys given. 422 for an endpoint that is no push service's or keys that are not a subscription's.",
                StatusCodes.Status422UnprocessableEntity);

        return routes;
    }

    private static async Task<Ok<Device[]>> List(HttpContext context, UserDb db, CancellationToken cancellationToken)
    {
        var devices = await db.InUserTransaction(context.UserId(), transaction => transaction.Connection!.QueryAsync<Device>(new CommandDefinition(
            $"{Select} ORDER BY added_at, id", transaction: transaction, cancellationToken: cancellationToken)), cancellationToken);
        return TypedResults.Ok(devices.ToArray());
    }

    private static async Task<Results<Created<Device>, Ok<Device>, ProblemHttpResult>> TurnOn(
        SubscriptionInput input, HttpContext context, UserDb db, TimeProvider time, CancellationToken cancellationToken)
    {
        var broken = new Dictionary<string, string>(StringComparer.Ordinal);
        if (PushAddress.Refusal(input.Endpoint) is { } refused)
        {
            broken["endpoint"] = refused;
        }

        var p256dh = Key(input.Keys?.P256dh, 65, IsPoint);
        if (p256dh is null)
        {
            broken["keys.p256dh"] = "must be a P-256 public key, the uncompressed point in base64url";
        }

        var auth = Key(input.Keys?.Auth, 16, _ => true);
        if (auth is null)
        {
            broken["keys.auth"] = "must be 16 bytes in base64url";
        }

        if (broken.Count > 0)
        {
            return Problems.Invalid(broken);
        }

        var user = context.UserId();
        var now = time.GetUtcNow();
        var id = Guid.CreateVersion7(now);
        var name = DeviceName.From(context.Request.Headers.UserAgent.ToString());
        var (device, inserted) = await db.InUserTransaction(user, async transaction =>
        {
            // One endpoint is one device: turning it on again takes the keys the browser gives
            // now and clears off_at, keeping its id, name and when it was first added.
            var row = await transaction.Connection!.QuerySingleAsync<(Guid Id, bool Inserted)>(new CommandDefinition(
                """
                INSERT INTO devices (user_id, id, name, endpoint, p256dh, auth, added_at)
                VALUES (@user, @id, @name, @endpoint, @p256dh, @auth, @now)
                ON CONFLICT (user_id, endpoint) DO UPDATE SET p256dh = EXCLUDED.p256dh, auth = EXCLUDED.auth, off_at = NULL
                RETURNING id, xmax = 0
                """,
                new { user, id, name, endpoint = input.Endpoint, p256dh, auth, now }, transaction, cancellationToken: cancellationToken));
            return (await Read(transaction, row.Id, cancellationToken), row.Inserted);
        }, cancellationToken);
        return inserted ? TypedResults.Created((string?)null, device) : TypedResults.Ok(device);
    }

    internal static Task<Device> Read(NpgsqlTransaction transaction, Guid id, CancellationToken cancellationToken) =>
        transaction.Connection!.QuerySingleAsync<Device>(new CommandDefinition(
            $"{Select} WHERE id = @id", new { id }, transaction, cancellationToken: cancellationToken));

    /// <summary>The key in canonical base64url without padding, the form the table holds, or null
    /// when it is not base64url of <paramref name="length"/> bytes that pass
    /// <paramref name="valid"/>.</summary>
    private static string? Key(string? text, int length, Func<byte[], bool> valid)
    {
        if (text is null || text.Length > 200)
        {
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = Base64Url.DecodeFromChars(text.TrimEnd('='));
        }
        catch (FormatException)
        {
            return null;
        }

        return bytes.Length == length && valid(bytes) ? Base64Url.EncodeToString(bytes) : null;
    }

    /// <summary>Whether the bytes are an uncompressed point on P-256, which a message can be
    /// encrypted to.</summary>
    private static bool IsPoint(byte[] point)
    {
        if (point[0] != 0x04)
        {
            return false;
        }

        try
        {
            using var key = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..] },
            });
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}