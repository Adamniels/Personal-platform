using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using DevFlow.Protocol;

namespace DevFlow.Machine;

/// <summary>
/// The Tailscale node beside a copy of a feature, which gives the copy an address of its own: a
/// container of the image <see cref="Image"/> that shares the copy's network and nothing else,
/// joins the owner's network as <c>try</c>, tagged <c>tag:try</c>, in userspace, so the copy's own
/// code gets no route into that network, and serves HTTPS on 443 to the copy's url on the loopback
/// by a serve configuration, never by funnel. Its state is in <see cref="StateVolume"/>, kept on the
/// machine between copies, so its name and its certificate stay. What it is given, how its name is
/// read and how its last lines are told are here; <see cref="DockerWorkerHost"/> starts it. See "The
/// machine program" and "Trying a feature" in devflow/README.md.
/// </summary>
internal static partial class TailscaleNode
{
    /// <summary>The image, named by version and digest, the one place it is named: the newest
    /// stable release when it was chosen, an even minor version as Tailscale numbers them. A new
    /// release is taken by changing this line.</summary>
    public const string Image = "tailscale/tailscale:v1.106.6@sha256:b6f00ab1c0a8423591e587847c58ac21f64c043fc644a161a7f85791dbd94f45";

    /// <summary>The volume the node's state is in, one for the machine, never removed by the
    /// program: certificates for one name are limited in number each week, so a node made new for
    /// each copy could run out of them.</summary>
    public const string StateVolume = "devflow-try-tailscale";

    /// <summary>Where the state volume is mounted in the node.</summary>
    public const string StateFolder = "/var/lib/tailscale";

    /// <summary>The name the node asks for, which Tailscale gives a number at its end when it is
    /// taken.</summary>
    public const string Hostname = "try";

    /// <summary>The tag the node advertises, which the owner's OAuth client owns and Tailscale's
    /// access rule lets be reached and reach nothing.</summary>
    public const string Tag = "tag:try";

    /// <summary>The memory the node is given.</summary>
    public const string Memory = "256m";

    /// <summary>The variable the node reads the key from, which <c>docker run</c> is given by name
    /// alone.</summary>
    public const string KeyVariable = "TS_AUTHKEY";

    /// <summary>The socket of the node's daemon, which <c>tailscale status</c> asks.</summary>
    public const string Socket = "/tmp/tailscaled.sock";

    /// <summary>Where the serve configuration is written inside the node, from
    /// <see cref="ServeVariable"/>, as it starts: in no file shared with the machine.</summary>
    public const string ServeFile = "/tmp/serve.json";

    /// <summary>The variable the serve configuration is given in.</summary>
    public const string ServeVariable = "DEVFLOW_SERVE_CONFIG";

    /// <summary>What the node runs: the serve configuration written where the image's own start,
    /// <c>containerboot</c>, reads it, then that start.</summary>
    public const string Command = $"printf '%s' \"${ServeVariable}\" > {ServeFile} && exec /usr/local/bin/containerboot";

    /// <summary>How long a node may take to have a name before its copy fails.</summary>
    public static readonly TimeSpan NameWithin = TimeSpan.FromMinutes(2);

    /// <summary>How many of the node's last lines a failure says.</summary>
    public const int Lines = 12;

    /// <summary>The node's container, beside the copy's container <paramref name="copyName"/>.</summary>
    public static string Name(string copyName) => copyName + "-tailscale";

    /// <summary>
    /// The serve configuration: HTTPS on 443 at the node's own name, proxied to
    /// <paramref name="url"/>, the copy's project's url, on the loopback the two containers share;
    /// funnel never allowed. <c>${TS_CERT_DOMAIN}</c> is the node's name, which containerboot puts
    /// in. Null for a url that is no http or https address.
    /// </summary>
    public static string? ServeConfig(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https"))
        {
            return null;
        }

        // A project answering on https inside its container has a certificate of its own making.
        var scheme = parsed.Scheme == "https" ? "https+insecure" : "http";
        var target = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{scheme}://127.0.0.1:{parsed.Port}");
        const string Site = "${TS_CERT_DOMAIN}:443";
        return new JsonObject
        {
            ["TCP"] = new JsonObject { ["443"] = new JsonObject { ["HTTPS"] = true } },
            ["Web"] = new JsonObject { [Site] = new JsonObject { ["Handlers"] = new JsonObject { ["/"] = new JsonObject { ["Proxy"] = target } } } },
            ["AllowFunnel"] = new JsonObject { [Site] = false },
        }.ToJsonString();
    }

    /// <summary>The node's address from <paramref name="status"/>, what <c>tailscale status
    /// --json</c> printed: <c>https://</c> and <c>Self.DNSName</c> without its last dot, once its
    /// daemon is <c>Running</c>; null before, or for anything that is not such an answer.</summary>
    public static string? Address(string status)
    {
        try
        {
            using var parsed = JsonDocument.Parse(status);
            var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("BackendState", out var state) || state.ValueKind != JsonValueKind.String || state.GetString() != "Running"
                || !root.TryGetProperty("Self", out var self) || self.ValueKind != JsonValueKind.Object
                || !self.TryGetProperty("DNSName", out var name) || name.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return TryAddress.Of(name.GetString());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary><paramref name="text"/> with every Tailscale key in it, and <paramref name="key"/>
    /// itself when given, put as <c>tskey-…</c>, so no line said for a copy holds one.</summary>
    public static string Scrub(string text, string? key = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (key is { Length: > 0 })
        {
            text = text.Replace(key, "tskey-…", StringComparison.Ordinal);
            var secret = key.Split('?')[0];
            if (secret.Length > 0)
            {
                text = text.Replace(secret, "tskey-…", StringComparison.Ordinal);
            }
        }

        return KeyPattern().Replace(text, "tskey-…");
    }

    /// <summary>Whether the node's <paramref name="lines"/> say Tailscale refused its key: the
    /// secret unknown, revoked, or not allowed the tag.</summary>
    public static bool Refused(string lines) => RefusedPattern().IsMatch(lines);

    /// <summary>
    /// What a node that failed comes to, for its copy: in words first, a key Tailscale refused
    /// saying where to give another, then its last lines, scrubbed of the key, at most
    /// <see cref="CopyNodeFailedRequest.MostReason"/> characters, the end of the lines kept.
    /// </summary>
    public static string Failure(string lines, bool timedOut, string? key = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var scrubbed = Scrub(lines, key).Trim();
        var words = Refused(scrubbed)
            ? "Tailscale refused the key, so the copy has no address. Make an OAuth client whose tag is tag:try and give its secret under Connections on the Projects page."
            : timedOut
                ? "The Tailscale node beside the copy had no name after two minutes, so the copy has no address."
                : "The Tailscale node beside the copy stopped, so the copy has no address.";
        if (scrubbed.Length == 0)
        {
            return words;
        }

        var room = CopyNodeFailedRequest.MostReason - words.Length - " Its last lines: ".Length;
        return $"{words} Its last lines: {(scrubbed.Length > room ? scrubbed[^room..] : scrubbed)}";
    }

    [GeneratedRegex(@"tskey-[A-Za-z0-9_-]+(\?[^\s""']*)?", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"invalid key|not permitted|unauthori[sz]ed|status code 40[13]|does not exist|expired|revoked|oauth", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RefusedPattern();
}