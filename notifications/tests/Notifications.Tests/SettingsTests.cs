using Notifications.Settings;

using PlatformData;

// The two tests the card names are named as it names them, rather than in PascalCase, so its
// acceptance finds them by name.
#pragma warning disable CA1707

namespace Notifications.Tests;

/// <summary>
/// <see cref="NotificationsSettings"/>: unset is the default, a required one unset stops the
/// service, and a set value that does not parse stops it at startup, naming the setting and never
/// showing a secret's value. See "Settings" in notifications/README.md.
/// </summary>
public sealed class SettingsTests
{
    /// <summary>A P-256 key in SEC1 DER, base64, made for these tests alone with the command
    /// infra/hosted/.env.example gives; no secret.</summary>
    internal const string VapidKey =
        "MHcCAQEEIDCKZOkXgAo9zStC7NHCNKUaRLhN1/lG7nTeYdRAhr04oAoGCCqGSM49AwEHoUQDQgAE9QdkbHLACZLq3X5xh+4ulIzoHzkR/CiUJhm6eQmFqA2iwuFZ9supJsgz3buYEqSD138OQ7qyzHHW1vrhZJ6FHQ==";

    /// <summary>Its public key, as openssl derives it: the uncompressed point in base64url.</summary>
    private const string VapidPublicKey = "BPUHZGxywAmS6t1-cYfuLpSM6B85EfwolCYZunkJhagNosLhWfbLqSbIM927mBKkg9d_DkO6ssxx1tb64WSehR0";

    /// <summary>A key on P-384, which Web Push does not sign with.</summary>
    private const string P384Key =
        "MIGkAgEBBDCOAN8EAwE+vBzY+1gXLMcrMxzNPIyHK2WgfKxsN4ii67B41Uqp6VKF+p1Qu5dqUKKgBwYFK4EEACKhZANiAARXslZgJFrxP/f+m9KU1vuRy4YPCCmAg1O3bP2WclgGCyLsMFwvV+DYYiePFZCtWWSPAeeY3PTclBseSgf6bPzZQZhtQTVQQ9PPShpruDfmw8Qpd+ld6grmUZqKJXTZ98E=";

    /// <summary>The settings from the minimal environment with <paramref name="set"/> on top, a
    /// null value unsetting the variable.</summary>
    private static NotificationsSettings Load(params (string Name, string? Value)[] set)
    {
        var values = new Dictionary<string, string>(Harness.MinimalEnvironment);
        foreach (var (name, value) in set)
        {
            if (value is null)
            {
                values.Remove(name);
            }
            else
            {
                values[name] = value;
            }
        }

        return NotificationsSettings.Load(name => values.GetValueOrDefault(name));
    }

    [Fact]
    public void EachSettingParsesOrRefusesStartup()
    {
        var defaults = Load();
        Assert.Equal("127.0.0.1", defaults.ListenHost);
        Assert.Equal(8086, defaults.ListenPort);
        Assert.Equal(new Uri("http://127.0.0.1:8080"), defaults.CoreUrl);
        Assert.Equal("https://platform.test", defaults.PublicOrigin);
        Assert.False(defaults.ExposeOpenApi);
        Assert.Equal(PushMode.Fake, defaults.Push);
        Assert.Null(defaults.Vapid);
        Assert.Equal(["devflow", "backup", "release"], defaults.Sources.Sources);

        foreach (var (name, value) in Malformed)
        {
            var refused = Assert.Throws<StartupException>(() => Load((name, value)));
            Assert.StartsWith($"{name}: ", refused.Message, StringComparison.Ordinal);
        }
    }

    // Each value is set, and none parses.
    private static readonly (string Name, string? Value)[] Malformed =
    [
        ("NOTIFICATIONS_LISTEN_ADDR", ""),
        ("NOTIFICATIONS_LISTEN_ADDR", "127.0.0.1"),
        ("NOTIFICATIONS_LISTEN_ADDR", ":8086"),
        ("NOTIFICATIONS_LISTEN_ADDR", "127.0.0.1:"),
        ("NOTIFICATIONS_LISTEN_ADDR", "127.0.0.1:0"),
        ("NOTIFICATIONS_LISTEN_ADDR", "127.0.0.1:65536"),
        ("NOTIFICATIONS_LISTEN_ADDR", "127.0.0.1:+8086"),
        ("NOTIFICATIONS_LISTEN_ADDR", "http://127.0.0.1:8086"),
        ("NOTIFICATIONS_LISTEN_ADDR", " 127.0.0.1:8086"),
        ("NOTIFICATIONS_CORE_URL", ""),
        ("NOTIFICATIONS_CORE_URL", "127.0.0.1:8080"),
        ("NOTIFICATIONS_CORE_URL", "ftp://127.0.0.1:8080"),
        ("NOTIFICATIONS_CORE_URL", "http://127.0.0.1:8080/"),
        ("NOTIFICATIONS_CORE_URL", "http://127.0.0.1:8080/auth"),
        ("NOTIFICATIONS_CORE_URL", "http://user@127.0.0.1:8080"),
        ("NOTIFICATIONS_PUBLIC_ORIGIN", ""),
        ("NOTIFICATIONS_PUBLIC_ORIGIN", "https://platform.test/"),
        ("NOTIFICATIONS_PUBLIC_ORIGIN", "https://Platform.test"),
        ("NOTIFICATIONS_PUBLIC_ORIGIN", "https://platform.test:443"),
        ("NOTIFICATIONS_PUBLIC_ORIGIN", "platform.test"),
        ("NOTIFICATIONS_EXPOSE_OPENAPI", ""),
        ("NOTIFICATIONS_EXPOSE_OPENAPI", "true"),
        ("NOTIFICATIONS_EXPOSE_OPENAPI", " 1"),
        ("NOTIFICATIONS_APP_DATABASE_URL", ""),
        ("NOTIFICATIONS_PUSH", ""),
        ("NOTIFICATIONS_PUSH", "Web"),
        ("NOTIFICATIONS_PUSH", "ntfy"),
        ("NOTIFICATIONS_PUSH", " fake"),
        ("NOTIFICATIONS_VAPID_KEY", ""),
    ];

    /// <summary>For each secret setting, a value it refuses, or null for one that is required and
    /// unset. Each value holds the marker <c>c0ffee</c>, or is a key's real shape, so a message
    /// that repeats it is seen.</summary>
    public static TheoryData<string, string?> MissingOrMalformed() => new()
    {
        { "NOTIFICATIONS_KEY_DEVFLOW", null },
        { "NOTIFICATIONS_KEY_DEVFLOW", "" },
        { "NOTIFICATIONS_KEY_DEVFLOW", "ntf_c0ffee" },
        // A letter past f, upper case, a prefix of its own, one character short and one long.
        { "NOTIFICATIONS_KEY_DEVFLOW", "ntf_c0ffee000000000000000000000000000000000000000g" },
        { "NOTIFICATIONS_KEY_DEVFLOW", "ntf_C0FFEE000000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_DEVFLOW", "pak_c0ffee000000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_DEVFLOW", "ntf_c0ffee00000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_DEVFLOW", "ntf_c0ffee0000000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_DEVFLOW", " ntf_c0ffee000000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_BACKUP", null },
        { "NOTIFICATIONS_KEY_BACKUP", "ntf_c0ffee" },
        { "NOTIFICATIONS_KEY_BACKUP", "c0ffee000000000000000000000000000000000000000000" },
        { "NOTIFICATIONS_KEY_RELEASE", null },
        { "NOTIFICATIONS_KEY_RELEASE", "ntf_c0ffee" },
        { "NOTIFICATIONS_KEY_RELEASE", "ntf_c0ffee000000000000000000000000000000000000000000\n" },
        { "NOTIFICATIONS_PUSH", "c0ffee" },
        { "NOTIFICATIONS_VAPID_KEY", "c0ffee not base64" },
        { "NOTIFICATIONS_VAPID_KEY", "c0ffee00" },
        { "NOTIFICATIONS_VAPID_KEY", P384Key },
        { "NOTIFICATIONS_VAPID_KEY", VapidKey + "AA==" },
        { "NOTIFICATIONS_VAPID_KEY", VapidKey[..40] },
    };

    [Theory]
    [MemberData(nameof(MissingOrMalformed))]
    public void A_missing_or_malformed_key_stops_the_service_naming_the_setting(string name, string? value)
    {
        var refused = Assert.Throws<StartupException>(() => Load((name, value)));

        Assert.StartsWith($"{name}: ", refused.Message, StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(value))
        {
            Assert.DoesNotContain(value.Trim(), refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("c0ffee", refused.Message, StringComparison.Ordinal);
        }

        // Nor any other key, of the sources that were set.
        foreach (var key in new[] { Harness.DevflowKey, Harness.BackupKey, Harness.ReleaseKey })
        {
            Assert.DoesNotContain(key, refused.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("NOTIFICATIONS_KEY_BACKUP", "NOTIFICATIONS_KEY_DEVFLOW", Harness.DevflowKey)]
    [InlineData("NOTIFICATIONS_KEY_RELEASE", "NOTIFICATIONS_KEY_DEVFLOW", Harness.DevflowKey)]
    [InlineData("NOTIFICATIONS_KEY_RELEASE", "NOTIFICATIONS_KEY_BACKUP", Harness.BackupKey)]
    public void Two_sources_with_one_key_are_refused(string name, string sameAs, string key)
    {
        var refused = Assert.Throws<StartupException>(() => Load((name, key)));

        Assert.StartsWith($"{name}: is the same as {sameAs}", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key, refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Web_push_without_a_vapid_key_is_refused()
    {
        var refused = Assert.Throws<StartupException>(() => Load(("NOTIFICATIONS_PUSH", "web")));

        Assert.StartsWith("NOTIFICATIONS_VAPID_KEY: is not set", refused.Message, StringComparison.Ordinal);
        Assert.Contains("NOTIFICATIONS_PUSH=web", refused.Message, StringComparison.Ordinal);

        // With the key, web is taken; without web, no key is needed.
        var web = Load(("NOTIFICATIONS_PUSH", "web"), ("NOTIFICATIONS_VAPID_KEY", VapidKey));
        Assert.Equal(PushMode.Web, web.Push);
        Assert.Equal(PushMode.Fake, Load(("NOTIFICATIONS_PUSH", "fake")).Push);
        Assert.Null(Load(("NOTIFICATIONS_PUSH", "fake")).Vapid);
    }

    [Fact]
    public void The_public_key_is_derived_from_the_vapid_key()
    {
        var settings = Load(("NOTIFICATIONS_PUSH", "web"), ("NOTIFICATIONS_VAPID_KEY", VapidKey));

        Assert.Equal(VapidPublicKey, settings.Vapid!.PublicKey);
        // With fake, a key that is set is read all the same, so a wrong one is found before it is
        // needed.
        Assert.Equal(VapidPublicKey, Load(("NOTIFICATIONS_VAPID_KEY", VapidKey)).Vapid!.PublicKey);
    }

    [Fact]
    public void A_source_is_known_by_its_key_alone()
    {
        var sources = Load().Sources;

        Assert.Equal("devflow", sources.SourceOf(Harness.DevflowKey));
        Assert.Equal("backup", sources.SourceOf(Harness.BackupKey));
        Assert.Equal("release", sources.SourceOf(Harness.ReleaseKey));
        Assert.Null(sources.SourceOf(""));
        Assert.Null(sources.SourceOf(Harness.DevflowKey.ToUpperInvariant()));
        Assert.Null(sources.SourceOf(Harness.DevflowKey[..^1] + "1"));
    }

    [Fact]
    public void The_settings_never_show_a_secret()
    {
        var settings = Load(("NOTIFICATIONS_PUSH", "web"), ("NOTIFICATIONS_VAPID_KEY", VapidKey));
        var text = settings.ToString();

        foreach (var secret in new[] { Harness.DevflowKey, Harness.BackupKey, Harness.ReleaseKey, VapidKey, "secret-a1b2", settings.Vapid!.PrivateKey })
        {
            Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
        }

        Assert.Contains("[devflow, backup, release]", text, StringComparison.Ordinal);
        Assert.Contains(VapidPublicKey, text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.0.0.0:8086", "0.0.0.0", 8086)]
    [InlineData("[::1]:8086", "[::1]", 8086)]
    public void TheListenAddressIsAHostAndAPort(string value, string host, int port)
    {
        var settings = Load(("NOTIFICATIONS_LISTEN_ADDR", value));

        Assert.Equal(host, settings.ListenHost);
        Assert.Equal(port, settings.ListenPort);
    }

    [Theory]
    [InlineData("https://platform.test")]
    [InlineData("http://localhost:8000")]
    [InlineData("https://try.example.ts.net")]
    public void ThePublicOriginIsAsABrowserSendsIt(string value)
    {
        Assert.Equal(value, Load(("NOTIFICATIONS_PUBLIC_ORIGIN", value)).PublicOrigin);
    }

    [Fact]
    public void TheAppDatabaseIsRequired()
    {
        var refused = Assert.Throws<StartupException>(() => NotificationsSettings.Load(_ => null));

        Assert.StartsWith("NOTIFICATIONS_APP_DATABASE_URL: ", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications", "127.0.0.1", 5432, "notifications_app", "secret-a1b2", "notifications")]
    [InlineData("postgresql://notifications_app:secret-a1b2@db.internal/notifications", "db.internal", 5432, "notifications_app", "secret-a1b2", "notifications")]
    [InlineData("postgres://notifications_app:p%40ss%3Aw%2Fd@[::1]:6543/notifications", "::1", 6543, "notifications_app", "p@ss:w/d", "notifications")]
    public void TheAppDatabaseIsAPostgresUrl(string value, string host, int port, string user, string password, string database)
    {
        var settings = Load(("NOTIFICATIONS_APP_DATABASE_URL", value)).AppDatabase;

        Assert.Equal((host, port, user, password, database), (settings.Host, settings.Port, settings.Username, settings.Password, settings.Database));
    }

    [Theory]
    [InlineData("notifications_app:secret-a1b2@127.0.0.1:5432/notifications")]
    [InlineData("http://notifications_app:secret-a1b2@127.0.0.1:5432/notifications")]
    [InlineData("POSTGRES://notifications_app:secret-a1b2@127.0.0.1:5432/notifications")]
    [InlineData("postgres://notifications_app@127.0.0.1:5432/notifications")]
    [InlineData("postgres://:secret-a1b2@127.0.0.1:5432/notifications")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432/")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications/more")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications?sslmode=disable")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications#here")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:0/notifications")]
    [InlineData("postgres://notifications_app:secret-a1b2@127.0.0.1:99999/notifications")]
    [InlineData(" postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications")]
    [InlineData("postgres://notifications_app:secret a1b2@127.0.0.1:5432/notifications")]
    public void AMalformedAppDatabaseStopsStartupWithoutShowingIt(string value)
    {
        var refused = Assert.Throws<StartupException>(() => Load(("NOTIFICATIONS_APP_DATABASE_URL", value)));

        Assert.StartsWith("NOTIFICATIONS_APP_DATABASE_URL: ", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("notifications_app", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSettingsNeverShowThePassword()
    {
        var settings = Load(("NOTIFICATIONS_APP_DATABASE_URL", "postgres://notifications_app:secret-a1b2@127.0.0.1:5432/notifications"));

        Assert.DoesNotContain("secret-a1b2", settings.ToString(), StringComparison.Ordinal);
        Assert.Contains("notifications_app@127.0.0.1:5432/notifications", settings.ToString(), StringComparison.Ordinal);
    }
}