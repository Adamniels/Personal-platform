using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Setup;
using DevFlow.Tests;

namespace DevFlow.Worker.Tests;

/// <summary>
/// A project's <c>.devflow/project.json</c>, read into <see cref="ProjectFile"/> strictly: every
/// field there but the optional <c>check_paths</c>, none other, each by its rule; and the type and
/// contracts/devflow/project.schema.json, which people and editors read, hold the same fields. See
/// "The format of .devflow/" in devflow/README.md.
/// </summary>
public sealed class ProjectFileTests
{
    private const string Valid = """
        {"version": 1, "check": "npm ci && npm test", "start": "npm run dev", "url": "http://localhost:5173"}
        """;

    [Fact]
    public void ProjectJsonIsReadStrictly()
    {
        Assert.True(ProjectFile.TryRead(Valid, out var file, out var error), error);
        Assert.Equal(new ProjectFile(1, "npm ci && npm test", "npm run dev", "http://localhost:5173", []), file);

        // A project with nothing to start leaves start and url empty.
        Assert.True(ProjectFile.TryRead("""{"version": 1, "check": "make test", "start": "", "url": ""}""", out file, out error), error);
        Assert.Equal(new ProjectFile(1, "make test", "", "", []), file);
        Assert.True(ProjectFile.TryRead("""{"version": 1, "check": "c", "start": "s", "url": "http://localhost:8080/app/"}""", out _, out error), error);

        foreach (var (json, field) in new[]
        {
            ("""{"version": 1, "start": "", "url": ""}""", "check"),
            ("""{"version": 1, "check": "", "start": "", "url": ""}""", "check"),
            ("""{"version": 1, "check": "  ", "start": "", "url": ""}""", "check"),
            ("""{"version": 1, "check": null, "start": "", "url": ""}""", "check"),
            ("""{"version": 2, "check": "c", "start": "", "url": ""}""", "version"),
            ("""{"version": "1", "check": "c", "start": "", "url": ""}""", "version"),
            ("""{"check": "c", "start": "", "url": ""}""", "version"),
            ("""{"version": 1, "check": "c", "url": ""}""", "start"),
            ("""{"version": 1, "check": "c", "start": "", "url": "", "env": {}}""", "env"),
            ("""{"version": 1, "check": "c", "start": "", "url": "http://example.com:5173"}""", "url"),
            ("""{"version": 1, "check": "c", "start": "", "url": "https://localhost:5173"}""", "url"),
            ("""{"version": 1, "check": "c", "start": "", "url": "http://localhost.example.com"}""", "url"),
            ("""{"version": 1, "check": "c", "start": "", "url": "http://user@localhost:5173"}""", "url"),
            ("""{"version": 1, "check": "c", "start": "", "url": "localhost:5173"}""", "url"),
            ("""{"version": 1, "check": "c", "start": ""}""", "url"),
            ("""{"version": 1, "check": "c", "start": "", "url": "", "check_paths": "scripts/"}""", "check_paths"),
            ("""[1]""", "the file"),
            ("""not json""", "the file"),
        })
        {
            Assert.False(ProjectFile.TryRead(json, out var refused, out var why), $"{json} was read as {refused}");
            Assert.Null(refused);
            Assert.StartsWith(field, why, StringComparison.Ordinal);
        }
    }

    /// <summary><c>check_paths</c>, the paths outside <c>.devflow/</c> the check runs, which the
    /// merge check holds for the owner: absent is none, so a file from before it reads as it did; a
    /// list of relative path prefixes reads in its order; anything else is refused naming the entry
    /// as the file writes it, since a prefix that can never match a changed file would protect nothing.</summary>
    [Fact]
    public void CheckPathsIsOptionalAndReadStrictly()
    {
        Assert.True(ProjectFile.TryRead("""{"version": 1, "check": "c", "start": "", "url": ""}""", out var file, out var error), error);
        Assert.Empty(file.CheckPaths);

        Assert.True(ProjectFile.TryRead("""{"version": 1, "check": "c", "start": "", "url": "", "check_paths": []}""", out file, out error), error);
        Assert.Empty(file.CheckPaths);

        Assert.True(ProjectFile.TryRead("""{"version": 1, "check": "c", "start": "", "url": "", "check_paths": ["scripts/devflow/", "Makefile", "web/my tests/run.sh"]}""", out file, out error), error);
        Assert.Equal(["scripts/devflow/", "Makefile", "web/my tests/run.sh"], file.CheckPaths);
        Assert.Equal(new ProjectFile(1, "c", "", "", ["scripts/devflow/", "Makefile", "web/my tests/run.sh"]), file);
        Assert.NotEqual(new ProjectFile(1, "c", "", "", ["scripts/devflow/"]), file);

        foreach (var (paths, named) in new[]
        {
            ("""[""]""", "\"\""),
            ("""["   "]""", "\"   \""),
            ("""["/etc/check.sh"]""", "\"/etc/check.sh\""),
            ("""["scripts/../.github/"]""", "\"scripts/../.github/\""),
            ("""[".."]""", "\"..\""),
            ("""["../outside"]""", "\"../outside\""),
            ("""["./scripts/"]""", "\"./scripts/\""),
            ("""["scripts//devflow/"]""", "\"scripts//devflow/\""),
            ("""["scripts\\devflow\\"]""", """ "scripts\\devflow\\" """.Trim()),
            ("""[" scripts/"]""", "\" scripts/\""),
            ("""["scripts/\n"]""", """ "scripts/\n" """.Trim()),
            ("""["scripts/", "/abs"]""", "\"/abs\""),
        })
        {
            var json = $$"""{"version": 1, "check": "c", "start": "", "url": "", "check_paths": {{paths}}}""";
            Assert.False(ProjectFile.TryRead(json, out var refused, out var why), $"{json} was read as {refused}");
            Assert.Null(refused);
            Assert.StartsWith("check_paths", why, StringComparison.Ordinal);
            Assert.Contains(named, why, StringComparison.Ordinal);
        }

        foreach (var paths in new[] { "null", "{}", "\"scripts/\"", "[1]", "[null]", "[[\"scripts/\"]]" })
        {
            var json = $$"""{"version": 1, "check": "c", "start": "", "url": "", "check_paths": {{paths}}}""";
            Assert.False(ProjectFile.TryRead(json, out var refused, out var why), $"{json} was read as {refused}");
            Assert.StartsWith("check_paths must be a list of path prefixes", why, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheTypeAndTheSchemaHoldTheSameFields()
    {
        var schema = JsonNode.Parse(File.ReadAllText(Repository.Path("contracts", "devflow", "project.schema.json")))!;
        var properties = schema["properties"]!.AsObject().Select(pair => pair.Key).Order(StringComparer.Ordinal);
        var required = schema["required"]!.AsArray().Select(name => (string)name!).Order(StringComparer.Ordinal);
        var fields = typeof(ProjectFile).GetConstructors().Single().GetParameters()
            .Select(parameter => JsonNamingPolicy.SnakeCaseLower.ConvertName(parameter.Name!))
            .Order(StringComparer.Ordinal);

        Assert.Equal(fields, properties);
        // check_paths is the one field that may be left out, absent being no paths.
        Assert.Equal(fields.Where(field => field != "check_paths"), required);
        Assert.False((bool)schema["additionalProperties"]!);
        Assert.Equal("object", (string)schema["type"]!);
        Assert.Equal(ProjectFile.Version1, (int)schema["properties"]!["version"]!["const"]!);
        Assert.Equal(1, (int)schema["properties"]!["check"]!["minLength"]!);
        Assert.Equal(ProjectFile.LocalUrlPattern, (string)schema["properties"]!["url"]!["pattern"]!);
        Assert.Equal("string", (string)schema["properties"]!["check_paths"]!["items"]!["type"]!);
        Assert.Equal(ProjectFile.CheckPathPattern, (string)schema["properties"]!["check_paths"]!["items"]!["pattern"]!);

        // Each property's type is the parameter's.
        foreach (var parameter in typeof(ProjectFile).GetConstructors().Single().GetParameters())
        {
            var type = (string)schema["properties"]![JsonNamingPolicy.SnakeCaseLower.ConvertName(parameter.Name!)]!["type"]!;
            var expected = parameter.ParameterType == typeof(int) ? "integer"
                : parameter.ParameterType == typeof(IReadOnlyList<string>) ? "array"
                : "string";
            Assert.Equal(expected, type);
        }

        Assert.NotNull(typeof(ProjectFile).GetMethod(nameof(ProjectFile.TryRead), BindingFlags.Public | BindingFlags.Static));
    }
}