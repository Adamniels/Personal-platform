using System.Text.Json.Nodes;

using DevFlow.Projects;

using Microsoft.OpenApi;

namespace DevFlow;

/// <summary>
/// The OpenAPI document of Dev flow's API, which contracts/devflow/openapi.json holds and the page's
/// types are generated from. It is generated only for the contract test and for regenerating the
/// file, with <c>DEVFLOW_EXPOSE_OPENAPI=1</c>; the running service serves it nowhere. See
/// contracts/README.md and devflow/README.md.
/// </summary>
public static class DevFlowOpenApi
{
    public const string Path = "/devflow/api/openapi.json";

    /// <summary>The settings' switches a save takes as any JSON value, see <see cref="SettingsRequest"/>.</summary>
    private static readonly string[] Switches = ["agents_change_ci", "rerun_failed_ci"];

    public static IServiceCollection AddDevFlowOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "devflow";
                document.Info.Version = "0.1.0";
                // The server list is the address the document was asked at, which differs between a
                // test and a running service, and callers reach Dev flow through the proxy anyway.
                document.Servers?.Clear();
                return Task.CompletedTask;
            });
            options.AddSchemaTransformer((schema, context, _) =>
            {
                // A project's preset is computed from its settings rather than given to the
                // constructor, so the generator takes it as optional and nullable; it is always
                // answered, and one of four names.
                if (context.JsonTypeInfo.Type == typeof(ProjectSettings) && schema.Properties?.ContainsKey("preset") == true)
                {
                    schema.Properties["preset"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum = [.. new[] { Presets.FullyAutomatic, Presets.Guided, Presets.OnlyIMerge, Presets.Custom }.Select(name => (JsonNode)name)],
                    };
                    schema.Required?.Add("preset");
                }

                // Whether GitHub granted what agents_change_ci needs is read as the settings are
                // answered, so the generator takes it as optional too; it is always answered, and
                // one of three words.
                if (context.JsonTypeInfo.Type == typeof(ProjectSettings) && schema.Properties?.ContainsKey("ci_grant") == true)
                {
                    schema.Properties["ci_grant"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum = [.. CiGrant.Values.Select(name => (JsonNode)name)],
                    };
                    schema.Required?.Add("ci_grant");
                }

                // Whether GitHub granted what rerun_failed_ci needs is read as ci_grant is, and
                // answered in its three words.
                if (context.JsonTypeInfo.Type == typeof(ProjectSettings) && schema.Properties?.ContainsKey("actions_grant") == true)
                {
                    schema.Properties["actions_grant"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Enum = [.. CiGrant.Values.Select(name => (JsonNode)name)],
                    };
                    schema.Required?.Add("actions_grant");
                }

                // "Agents may change CI" and "Run failed CI again once" are taken as any JSON value,
                // so the route names one when it is not a boolean rather than refusing the
                // request's shape; what each takes is a boolean, always given.
                foreach (var name in Switches)
                {
                    if (context.JsonTypeInfo.Type == typeof(SettingsRequest) && schema.Properties?.ContainsKey(name) == true)
                    {
                        schema.Properties[name] = new OpenApiSchema { Type = JsonSchemaType.Boolean };
                        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
                        schema.Required.Add(name);
                    }
                }

                return Task.CompletedTask;
            });
        });
}