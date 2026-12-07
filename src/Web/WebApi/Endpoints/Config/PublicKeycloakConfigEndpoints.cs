using WebApi.Authentication;
using WebApi.Endpoints.Activities;
using WebApi.Extension;

namespace WebApi.Endpoints.Config;

public sealed class PublicKeycloakConfigEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        var pilot = DedicatedActivityEndpoints.PilotEnabled(app);
        var writes = pilot && DedicatedActivityEndpoints.WritesEnabled(app);
        app.MapGet("/api/config/keycloak", (IConfiguration configuration) => GetKeycloakConfiguration(configuration, pilot, writes))
            .AllowAnonymous().WithTags("Config").WithSummary("Obtiene la configuración pública de Keycloak");
    }

    private static IResult GetKeycloakConfiguration(IConfiguration configuration, bool pilot, bool writes)
    {
        var result = new Dictionary<string, object?>
        {
            ["url"] = configuration["Keycloak:Url"]?.TrimEnd('/'),
            ["realm"] = configuration["Keycloak:Realm"],
            ["clientId"] = configuration["Keycloak:ClientId"],
        };
        if (pilot) result["activitiesPilot"] = new { writes };
        return Results.Ok(result);
    }
}
