using System.Diagnostics.CodeAnalysis;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevFlow.Setup;

/// <summary>
/// A project's <c>.devflow/project.json</c>: how a card's working copy is checked, how the project
/// is started for its screenshots or where its check leaves its pictures, and which paths outside
/// <c>.devflow/</c> the check runs. Read strictly by <see cref="TryRead"/>, with every field but
/// <c>check_paths</c> and <c>pictures</c> required and no other
/// allowed; contracts/devflow/project.schema.json says the same for people and editors, and a test
/// keeps the two in step. .NET can write a JSON Schema but not validate against one, so the rules
/// are here, written out. Dev flow's own, never sent to the worker, so the merge check may read it;
/// see "The format of .devflow/" in devflow/README.md.
/// </summary>
/// <param name="Version">The file's format, <see cref="Version1"/>, the one there is.</param>
/// <param name="Check">The command that checks a working copy, its packages installed first; never
/// empty.</param>
/// <param name="Start">The command that starts the project for its screenshots, empty when it has
/// none.</param>
/// <param name="Url">Where the started project answers, an <c>http</c> address on
/// <c>localhost</c>, empty when it has none.</param>
/// <param name="CheckPaths">The prefixes of the paths outside <c>.devflow/</c> the check runs, in
/// the file's order, empty when the file lists none; a card changing a file under one always waits
/// for the owner, see <c>MergeCheck</c>.</param>
/// <param name="Pictures">The folder, from the repository's top, that the check leaves its pictures
/// in, <c>&lt;name&gt;-desktop.png</c> and <c>&lt;name&gt;-phone.png</c>, such as
/// <c>e2e/screenshots/</c>, by the rule of a <see cref="CheckPaths"/> entry; empty when the file
/// names none, and then the project is started for its screenshots, as before it. See "Screenshots"
/// in devflow/README.md.</param>
/// <param name="Login">The made up account the project's <c>start</c> creates when <c>DEVFLOW=1</c>,
/// which a copy of a feature is tried with; null when the file names none. It is no secret, and
/// must never be one: it is shown to whoever tries the copy. See "Trying a feature" in
/// devflow/README.md.</param>
public sealed partial record ProjectFile(int Version, string Check, string Start, string Url, IReadOnlyList<string> CheckPaths, string Pictures = "", ProjectLogin? Login = null)
{
    /// <summary>Where the file is in a repository.</summary>
    public const string Path = ".devflow/project.json";

    /// <summary>The one version of the format.</summary>
    public const int Version1 = 1;

    /// <summary>What <see cref="Url"/> must match, the schema's own pattern: empty, or
    /// <c>http://localhost</c> with an optional port and path.</summary>
    public const string LocalUrlPattern = "^$|^http://localhost(:[0-9]{1,5})?(/[^\\s]*)?$";

    /// <summary>What each of <see cref="CheckPaths"/> must match, the schema's own pattern: a
    /// relative path of one or more folders or a file, with an optional trailing slash; no blank,
    /// no space at either end, no leading slash, no empty, <c>.</c> or <c>..</c> part, and no
    /// backslash or control character. Each rule keeps a prefix one that a changed file's path, as
    /// GitHub lists it, can start with, so none silently protects nothing.</summary>
    public const string CheckPathPattern = "^(?!\\s)(?!.*\\s$)(?:(?!\\.\\.?(?:/|$))[^/\\\\\\u0000-\\u001f]+/)*(?!\\.\\.?(?:/|$))[^/\\\\\\u0000-\\u001f]+/?$";

    private static readonly string[] Fields = ["version", "check", "start", "url", "check_paths", "pictures", "login"];

    private static readonly string[] Optional = ["check_paths", "pictures", "login"];

    /// <summary>The most characters of a login's user and of its password.</summary>
    public const int MostLogin = 200;

    /// <summary>An entry named as the file writes it, quotes and escapes included.</summary>
    private static readonly JsonSerializerOptions AsWritten = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Reads <paramref name="json"/>, the file's text. False, with <paramref name="error"/> naming
    /// the field first, or <c>the file</c> when it is not a JSON object, when anything is missing,
    /// of another type, against its rule, or not a field of the format.
    /// </summary>
    public static bool TryRead(string json, [NotNullWhen(true)] out ProjectFile? file, [NotNullWhen(false)] out string? error)
    {
        ArgumentNullException.ThrowIfNull(json);
        file = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            error = "the file is not JSON";
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                error = "the file is not a JSON object";
                return false;
            }

            foreach (var property in root.EnumerateObject())
            {
                if (!Fields.Contains(property.Name, StringComparer.Ordinal))
                {
                    error = $"{property.Name} is not a field of project.json";
                    return false;
                }
            }

            foreach (var field in Fields.Except(Optional, StringComparer.Ordinal))
            {
                if (!root.TryGetProperty(field, out _))
                {
                    error = $"{field} is missing; every field is written, empty where it may be";
                    return false;
                }
            }

            var version = root.GetProperty("version");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != Version1)
            {
                error = $"version must be the number {Version1}";
                return false;
            }

            if (Text(root, "check") is not { } check || check.Trim().Length == 0)
            {
                error = "check must be a command, text that is not empty";
                return false;
            }

            if (Text(root, "start") is not { } start)
            {
                error = "start must be text, empty when the project has nothing to start";
                return false;
            }

            // .NET's $ also matches before a last newline, which JSON Schema's does not.
            if (Text(root, "url") is not { } url || url.EndsWith('\n') || !LocalUrl().IsMatch(url))
            {
                error = "url must be empty or an http address on localhost, such as http://localhost:5173";
                return false;
            }

            if (!TryReadCheckPaths(root, out var checkPaths, out error))
            {
                return false;
            }

            if (!TryReadPictures(root, out var pictures, out error))
            {
                return false;
            }

            if (!TryReadLogin(root, out var login, out error))
            {
                return false;
            }

            file = new ProjectFile(number, check, start, url, checkPaths, pictures, login);
            error = null;
            return true;
        }
    }

    /// <summary>Equal when every field is, <see cref="CheckPaths"/> by its entries in order, which a
    /// record would compare by reference.</summary>
    public bool Equals(ProjectFile? other) =>
        other is not null
        && Version == other.Version
        && string.Equals(Check, other.Check, StringComparison.Ordinal)
        && string.Equals(Start, other.Start, StringComparison.Ordinal)
        && string.Equals(Url, other.Url, StringComparison.Ordinal)
        && CheckPaths.SequenceEqual(other.CheckPaths, StringComparer.Ordinal)
        && string.Equals(Pictures, other.Pictures, StringComparison.Ordinal)
        && Equals(Login, other.Login);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Version);
        hash.Add(Check, StringComparer.Ordinal);
        hash.Add(Start, StringComparer.Ordinal);
        hash.Add(Url, StringComparer.Ordinal);
        foreach (var path in CheckPaths)
        {
            hash.Add(path, StringComparer.Ordinal);
        }

        hash.Add(Pictures, StringComparer.Ordinal);
        hash.Add(Login);

        return hash.ToHashCode();
    }

    /// <summary><c>check_paths</c>: absent is none; otherwise a list of text, each entry by
    /// <see cref="CheckPathPattern"/>, the first that is not named.</summary>
    private static bool TryReadCheckPaths(JsonElement root, out IReadOnlyList<string> checkPaths, [NotNullWhen(false)] out string? error)
    {
        checkPaths = [];
        error = null;
        if (!root.TryGetProperty("check_paths", out var listed))
        {
            return true;
        }

        const string NotAList = "check_paths must be a list of path prefixes, each text, such as [\"scripts/devflow/\"]";
        if (listed.ValueKind != JsonValueKind.Array)
        {
            error = NotAList;
            return false;
        }

        var paths = new List<string>();
        foreach (var entry in listed.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.String)
            {
                error = NotAList;
                return false;
            }

            var path = entry.GetString()!;
            // As for url: .NET's $ also matches before a last newline.
            if (path.EndsWith('\n') || !CheckPath().IsMatch(path))
            {
                error = $"check_paths holds {JsonSerializer.Serialize(path, AsWritten)}, which is not a relative path prefix: "
                    + "not blank, no space at either end, no leading /, no empty, . or .. part, and no backslash";
                return false;
            }

            paths.Add(path);
        }

        checkPaths = paths;
        return true;
    }

    /// <summary><c>pictures</c>: absent is none, empty; otherwise a text by
    /// <see cref="CheckPathPattern"/>, a folder inside the repository, named when it is not.</summary>
    private static bool TryReadPictures(JsonElement root, out string pictures, [NotNullWhen(false)] out string? error)
    {
        pictures = "";
        error = null;
        if (!root.TryGetProperty("pictures", out var named))
        {
            return true;
        }

        if (named.ValueKind != JsonValueKind.String)
        {
            error = "pictures must be the folder the check leaves its pictures in, text, such as \"e2e/screenshots/\"";
            return false;
        }

        var folder = named.GetString()!;
        // As for url: .NET's $ also matches before a last newline.
        if (folder.EndsWith('\n') || !CheckPath().IsMatch(folder))
        {
            error = $"pictures is {JsonSerializer.Serialize(folder, AsWritten)}, which is not a folder inside the repository: "
                + "not blank, no space at either end, no leading /, no empty, . or .. part, and no backslash";
            return false;
        }

        pictures = folder;
        return true;
    }

    /// <summary><c>login</c>: absent is none; otherwise an object of <c>user</c> and <c>password</c>
    /// and nothing else, each text of 1 to <see cref="MostLogin"/> characters.</summary>
    private static bool TryReadLogin(JsonElement root, out ProjectLogin? login, [NotNullWhen(false)] out string? error)
    {
        login = null;
        error = null;
        if (!root.TryGetProperty("login", out var named))
        {
            return true;
        }

        var rule = $"login must be the made up account the start creates, {{\"user\": \"…\", \"password\": \"…\"}}, each text of 1 to {MostLogin} characters, and nothing else";
        if (named.ValueKind != JsonValueKind.Object || named.EnumerateObject().Any(property => property.Name is not ("user" or "password"))
            || Field(named, "user") is not { } user || Field(named, "password") is not { } password)
        {
            error = rule;
            return false;
        }

        login = new ProjectLogin(user, password);
        return true;

        static string? Field(JsonElement login, string name) =>
            login.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= MostLogin } text ? text : null;
    }

    private static string? Text(JsonElement root, string field) =>
        root.GetProperty(field) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    [GeneratedRegex(LocalUrlPattern, RegexOptions.CultureInvariant)]
    private static partial Regex LocalUrl();

    [GeneratedRegex(CheckPathPattern, RegexOptions.CultureInvariant)]
    private static partial Regex CheckPath();
}
/// <summary>The made up account a project's <c>start</c> creates when <c>DEVFLOW=1</c>, from
/// <c>.devflow/project.json</c>'s <c>login</c>: no secret, and never one.</summary>
/// <param name="User">The user's name or address, 1 to 200 characters.</param>
/// <param name="Password">Its password, 1 to 200 characters.</param>
public sealed record ProjectLogin(string User, string Password);
