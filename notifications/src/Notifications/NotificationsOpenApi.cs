namespace Notifications;

/// <summary>
/// The OpenAPI document of the notification service's API, which
/// contracts/notifications/openapi.json holds and its callers are checked against. It is generated
/// only for the contract test and for regenerating the file, with
/// <c>NOTIFICATIONS_EXPOSE_OPENAPI=1</c>; the running service serves it nowhere. See
/// contracts/README.md and notifications/README.md.
/// </summary>
public static class NotificationsOpenApi
{
    public const string Path = "/notifications/api/openapi.json";

    public static IServiceCollection AddNotificationsOpenApi(this IServiceCollection services) =>
        services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "notifications";
            document.Info.Version = "0.1.0";
            // The server list is the address the document was asked at, which differs between a
            // test and a running service, and callers reach the service directly or through the
            // proxy anyway.
            document.Servers?.Clear();
            return Task.CompletedTask;
        }));
}