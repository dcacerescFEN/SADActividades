using System.Globalization;
using System.Security.Claims;
using Application.Activities.Commands.CreateActivity;
using Application.Activities.Queries.GetActivities;
using Application.Activities.Queries.GetActivity;
using Application.Activities.Queries.GetActivityCatalogs;
using Application.Common.Interfaces;
using Domain.Constants;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

/// <summary>Escrituras de ensayo; requieren lectura dedicada, entorno de desarrollo y autorización explícita.</summary>
public sealed class DedicatedActivityWriteEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        var environment = app.ServiceProvider.GetRequiredService<IWebHostEnvironment>();
        var config = app.ServiceProvider.GetRequiredService<IConfiguration>();
        if (!environment.IsDevelopment() || !config.GetValue<bool>("Activities:EnableDedicatedReads")
            || !config.GetValue<bool>("Activities:EnableDedicatedWrites")) return;

        // Cada ruta fija la categoría y su permiso: el cuerpo nunca decide la clasificación.
        MapCreate(app, "teaching", Permission.CREATE_TEACHING_ACTIVITY, true);
        MapCreate(app, "non-teaching", Permission.CREATE_NON_TEACHING_ACTIVITY, false);
    }

    private static void MapCreate(IEndpointRouteBuilder app, string segment, string permission, bool isTeaching)
    {
        app.MapPost($"/api/activities/dedicated/{segment}", async (CreateActivityPayload? payload, ClaimsPrincipal user,
            IRequestDispatcher dispatcher, CancellationToken ct) =>
        {
            if (payload is null) return Results.BadRequest(new { title = "La actividad enviada no es válida." });
            var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "La sesión no permite identificar al usuario que registra la actividad.");
            var problem = Validate(payload, isTeaching);
            if (problem is not null) return Results.BadRequest(new { title = problem });
            if (!DateOnly.TryParseExact(payload.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TimeOnly.TryParseExact(payload.Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !TimeOnly.TryParseExact(payload.End, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
                || end <= start)
                return Results.BadRequest(new { title = "La fecha u horario de la actividad no son válidos." });
            try
            {
                var result = await dispatcher.Send(new CreateActivity(payload.Type!.Trim(), payload.Title!.Trim(),
                    string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim(),
                    isTeaching, date, start, end, payload.Published, Key(payload.Period), Key(payload.CourseCode),
                    Key(payload.SectionCode), actor), ct);
                // El cuerpo conserva el envelope compartido, igual que las consultas.
                return result.Data!.Outcome == CreateActivityOutcome.CourseUnavailable
                    ? Results.BadRequest(new { title = "El curso y la sección indicados no están disponibles." })
                    : Results.Created($"/api/activities/dedicated/occurrences/{result.Data.Activity?.Activity.Id}", result);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "El registro de actividades no está disponible."); }
        }).RequireAuthorization(Permission.ACTIVITY_ACCESS, permission)
          .WithTags("Actividades (ensayo)");
    }

    private static string? Validate(CreateActivityPayload payload, bool isTeaching)
    {
        if (string.IsNullOrWhiteSpace(payload.Type) || payload.Type.Trim().Length > 30) return "El tipo de actividad no es válido.";
        if (string.IsNullOrWhiteSpace(payload.Title) || payload.Title.Trim().Length > 200) return "El título de la actividad no es válido.";
        if (payload.Description?.Length > 1000) return "La descripción supera el largo permitido.";
        var hasCourse = !string.IsNullOrWhiteSpace(payload.Period) || !string.IsNullOrWhiteSpace(payload.CourseCode)
            || !string.IsNullOrWhiteSpace(payload.SectionCode);
        if (!isTeaching && hasCourse) return "Una actividad no docente no admite curso ni sección.";
        if (isTeaching && (string.IsNullOrWhiteSpace(payload.Period) || string.IsNullOrWhiteSpace(payload.CourseCode)
            || string.IsNullOrWhiteSpace(payload.SectionCode)))
            return "Una actividad docente requiere período, curso y sección.";
        if (Key(payload.Period) is { Length: > 20 } || Key(payload.CourseCode) is { Length: > 30 }
            || Key(payload.SectionCode) is { Length: > 2 }) return "La referencia de curso no es válida.";
        return null;
    }

    private static string? Key(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal sealed record CreateActivityPayload(string? Type, string? Title, string? Description, string? Date,
        string? Start, string? End, bool Published, string? Period, string? CourseCode, string? SectionCode);
}
