using DevFlow.Settings;

using PlatformData;

namespace DevFlow.Tests.Telling;

/// <summary>
/// <c>DEVFLOW_NOTIFICATIONS_URL</c> and <c>DEVFLOW_NOTIFICATIONS_KEY</c>, see "Settings" in
/// devflow/README.md.
/// </summary>
public sealed class TellingSettingsTests
{
    private const string Key = NotificationsAdapterTests.Key;

    private static DevFlowSettings Load(params (string Name, string Value)[] set)
    {
        var values = new Dictionary<string, string>(Harness.MinimalEnvironment);
        foreach (var (name, value) in set)
        {
            values[name] = value;
        }

        return DevFlowSettings.Load(name => values.GetValueOrDefault(name));
    }

    [Fact]
    public void Without_a_key_nothing_is_told()
    {
        Assert.Null(Load().Telling);
        // Set and empty, as the hosted copy passes it when its .env has none.
        Assert.Null(Load((TellingSettings.KeySetting, "")).Telling);
        // The address alone tells nothing either.
        Assert.Null(Load((TellingSettings.UrlSetting, "http://notifications:8086")).Telling);
    }

    [Fact]
    public void With_a_key_the_address_is_the_service_own()
    {
        Assert.Equal(new TellingSettings(new Uri("http://127.0.0.1:8086"), Key), Load((TellingSettings.KeySetting, Key)).Telling);
        Assert.Equal(
            new TellingSettings(new Uri("http://notifications:8086"), Key),
            Load((TellingSettings.KeySetting, Key), (TellingSettings.UrlSetting, "http://notifications:8086")).Telling);
    }

    [Theory]
    [InlineData("ntf_0123")]
    [InlineData("ntf_0123456789ABCDEF0123456789abcdef0123456789abcdef")]
    [InlineData("key_0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData(" ntf_0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void A_malformed_key_stops_Dev_flow_without_showing_it(string key)
    {
        var refused = Assert.Throws<StartupException>(() => Load((TellingSettings.KeySetting, key)));

        Assert.StartsWith($"{TellingSettings.KeySetting}: ", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key.Trim(), refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("notifications:8086")]
    [InlineData("http://127.0.0.1:8086/notifications")]
    [InlineData("ftp://127.0.0.1")]
    public void A_malformed_address_stops_Dev_flow(string url)
    {
        var refused = Assert.Throws<StartupException>(() => Load((TellingSettings.KeySetting, Key), (TellingSettings.UrlSetting, url)));

        Assert.StartsWith($"{TellingSettings.UrlSetting}: ", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_key_is_never_printed()
    {
        var settings = Load((TellingSettings.KeySetting, Key));

        Assert.DoesNotContain(Key, settings.ToString(), StringComparison.Ordinal);
        Assert.Contains("Telling = TellingSettings { Url = http://127.0.0.1:8086/ }", settings.ToString(), StringComparison.Ordinal);
    }
}