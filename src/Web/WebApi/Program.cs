using Application;
using Infrastructure;
using Infrastructure.Configuration;
using Microsoft.AspNetCore.Authorization;
using Scalar.AspNetCore;
using WebApi;
using WebApi.Authentication;
using WebApi.Endpoints.Activities;
using WebApi.Endpoints.Config;
using WebApi.Extension;
using WebApi.OpenApi;
using WebApi.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddApplicationServices();
builder.Services.AddInfrastructureServices(builder.Configuration);
builder.Services.AddWebApiServices(builder.Configuration);
if (builder.Environment.IsStaging() && builder.Configuration.GetValue<bool>("Activities:DedicatedPilot")
    && builder.Configuration.GetValue<bool>("Activities:Notifications:Enabled"))
{
    builder.Services.AddHttpClient(nameof(ActivityNotificationWorker), client => client.Timeout = TimeSpan.FromSeconds(20))
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddHostedService<ActivityNotificationWorker>();
}
builder.Services.AddEndpoints(typeof(Program).Assembly);

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();


app.UseHttpsRedirection();

// Las rutas de API con separadores codificados no deben llegar a la SPA.
app.Use(async (context, next) =>
{
    var decodedPath = Uri.UnescapeDataString(context.Request.Path.Value ?? string.Empty);
    if (!context.Request.Path.StartsWithSegments("/api")
        && (decodedPath.Equals("/api", StringComparison.OrdinalIgnoreCase)
            || decodedPath.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    await next();
});

// La configuración de navegación se publica antes de autenticar: si AppConfig falla, el menú responde 503
// y el resto de la API sigue disponible.
await app.Services.InitialiseConfigurationAsync(builder.Configuration, app.Lifetime.ApplicationStopping);

app.UseAuthentication();
app.UseAuthorization();

// APIs mínimas asignadas automáticamente
app.MapEndpoints();

// Una ruta de API desconocida responde 404 y nunca recibe la SPA.
app.Map("/api/{**path}", () => Results.NotFound());

app.MapDevelopmentDocumentation();

app.MapFallbackToFile("/index.html");

app.Run();

public partial class Program;
