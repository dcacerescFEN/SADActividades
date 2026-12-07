using System.Globalization;
using System.Security.Claims;
using Application.Activities;
using Application.Activities.Commands.ChangeActivitySuspension;
using Application.Activities.Commands.CreateActivity;
using Application.Activities.Commands.DeleteActivityOccurrence;
using Application.Activities.Commands.UpdateActivity;
using Application.Activities.Queries.GetActivities;
using Application.Activities.Queries.GetActivity;
using Application.Activities.Queries.GetActivityCatalogs;
using Application.Common.Interfaces;
using Domain.Constants;
using Microsoft.AspNetCore.Authorization;
using WebApi.Extension;

namespace WebApi.Endpoints.Activities;

/// <summary>Escrituras de ensayo; requieren lectura dedicada, entorno de desarrollo y autorización explícita.</summary>
public sealed class DedicatedActivityWriteEndpoints : IEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder app)
    {
        if (!DedicatedActivityEndpoints.WritesEnabled(app)) return;
        var pilot = DedicatedActivityEndpoints.PilotEnabled(app);

        // Cada ruta fija la categoría y su permiso: el cuerpo nunca decide la clasificación.
        MapCreate(app, "teaching", Permission.CREATE_TEACHING_ACTIVITY, true, pilot);
        MapCreate(app, "non-teaching", Permission.CREATE_NON_TEACHING_ACTIVITY, false, pilot);
        MapUpdate(app, "teaching", Permission.EDIT_TEACHING_ACTIVITY, true, pilot);
        MapUpdate(app, "non-teaching", Permission.EDIT_NON_TEACHING_ACTIVITY, false, pilot);
        MapSuspension(app, "teaching", Permission.EDIT_TEACHING_ACTIVITY_SUSPENSION_STATE, true);
        MapSuspension(app, "non-teaching", Permission.EDIT_NON_TEACHING_ACTIVITY_SUSPENSION_STATE, false);
        MapDelete(app, "teaching", Permission.DELETE_TEACHING_ACTIVITY, true);
        MapDelete(app, "non-teaching", Permission.DELETE_NON_TEACHING_ACTIVITY, false);
    }

    private static void MapCreate(IEndpointRouteBuilder app, string segment, string permission, bool isTeaching, bool pilot)
    {
        app.MapPost($"/api/activities/dedicated/{segment}", async (CreateActivityPayload? payload, ClaimsPrincipal user,
            IAuthorizationService authorization, IRequestDispatcher dispatcher, CancellationToken ct) =>
        {
            if (payload is null) return Results.BadRequest(new { title = "La actividad enviada no es válida." });
            var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "La sesión no permite identificar al usuario que registra la actividad.");
            var problem = Validate(payload, isTeaching);
            if (problem is not null) return Results.BadRequest(new { title = problem });
            if (!ValidSchedule(payload.ModuleCode, payload.LoanUsername))
                return Results.BadRequest(new { title = "El módulo o usuario de préstamo no es válido." });
            if (!DateOnly.TryParseExact(payload.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TimeOnly.TryParseExact(payload.Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !TimeOnly.TryParseExact(payload.End, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
                || end <= start || (pilot && date < SantiagoToday()))
                return Results.BadRequest(new { title = "La fecha u horario de la actividad no son válidos." });
            // El límite de la serie se valida aquí, antes de leer datos, igual que la fecha del alta.
            DateOnly? repeatUntil = null;
            if (Key(payload.RepeatUntil) is { } limitText)
            {
                if (!DateOnly.TryParseExact(limitText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var limit))
                    return Results.BadRequest(new { title = "La fecha límite de la repetición no es válida." });
                var count = WeeklyOccurrences.Count(date, limit);
                if (count == 0)
                    return Results.BadRequest(new { title = "La fecha límite de la repetición no puede ser anterior a la fecha de la actividad." });
                if (count > WeeklyOccurrences.MaximumCount)
                    return Results.BadRequest(new { title = "La repetición semanal no puede superar las 52 ocurrencias." });
                repeatUntil = limit;
            }
            CreateActivityRoomSelection? rooms = null;
            if (payload.RoomIds is { Length: > 0 } roomIds)
            {
                if (roomIds.Length > 50 || !RoomEndpoints.TrySelectionIds(roomIds, out var ids))
                    return Results.BadRequest(new { title = "La selección de salas no es válida." });
                var permissions = await RoomEndpoints.RoomPermissions(user, authorization);
                if (permissions.Count == 0) return Results.Forbid();
                rooms = new(ids, permissions);
            }
            long[] professors = [];
            if (payload.ProfessorIds is { Length: > 0 } professorIds
                && (!isTeaching || professorIds.Length > 50 || !RoomEndpoints.TrySelectionIds(professorIds, out professors)))
                return Results.BadRequest(new { title = "La selección de profesores no es válida." });

            try
            {
                var result = await dispatcher.Send(new CreateActivity(payload.Type!.Trim(), payload.Title!.Trim(),
                    string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim(),
                    isTeaching, date, start, end, payload.Published, Key(payload.Period), Key(payload.CourseCode),
                    Key(payload.SectionCode), actor, repeatUntil, rooms, professors,
                    new ActivityScheduleDetails(payload.ModuleCode, payload.LoanUsername)), ct);
                // El cuerpo conserva el envelope compartido, igual que las consultas.
                return result.Data!.Outcome switch
                {
                    CreateActivityOutcome.CourseUnavailable => Results.BadRequest(new { title = "El curso y la sección indicados no están disponibles." }),
                    CreateActivityOutcome.InvalidSeries => Results.BadRequest(new { title = "La repetición semanal enviada no es válida." }),
                    CreateActivityOutcome.RoomUnavailable => Results.BadRequest(new { title = "La selección contiene una sala inexistente o inactiva." }),
                    CreateActivityOutcome.RoomForbidden => Results.Forbid(),
                    CreateActivityOutcome.ProfessorUnavailable => Results.BadRequest(new { title = "Uno o más profesores ya no están disponibles." }),
                    CreateActivityOutcome.ScheduleUnavailable => Results.BadRequest(new { title = "El módulo o usuario de préstamo no está disponible." }),
                    CreateActivityOutcome.RoomConflict => Results.Problem(statusCode: 409,
                        title: "Una sala seleccionada está ocupada en el horario de una o más ocurrencias."),
                    _ => Results.Created($"/api/activities/dedicated/occurrences/{result.Data.Activity?.Activity.Id}", result),
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "El registro de actividades no está disponible."); }
        }).RequireAuthorization(Permission.ACTIVITY_ACCESS, permission)
          .WithTags("Actividades (ensayo)");
    }

    private static void MapUpdate(IEndpointRouteBuilder app, string segment, string permission, bool isTeaching, bool pilot)
    {
        app.MapPut("/api/activities/dedicated/" + segment + "/occurrences/{id:long}", async (long id,
            UpdateActivityPayload? payload, ClaimsPrincipal user, IRequestDispatcher dispatcher, CancellationToken ct) =>
        {
            if (payload is null || id <= 0)
                return Results.BadRequest(new { title = "La edición enviada no es válida." });
            var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "La sesión no permite identificar al usuario que edita la actividad.");
            var problem = ValidateUpdate(payload, isTeaching);
            if (problem is not null) return Results.BadRequest(new { title = problem });
            if (!ValidSchedule(payload.ModuleCode, payload.LoanUsername))
                return Results.BadRequest(new { title = "El módulo o usuario de préstamo no es válido." });
            if (!DateOnly.TryParseExact(payload.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TimeOnly.TryParseExact(payload.Start, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
                || !TimeOnly.TryParseExact(payload.End, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
                || end <= start || (pilot && date < SantiagoToday()))
                return Results.BadRequest(new { title = "La fecha u horario de la actividad no son válidos." });
            if (!RowVersion(payload.ActivityRowVersion, out var activityVersion)
                || !RowVersion(payload.OccurrenceRowVersion, out var occurrenceVersion))
                return Results.BadRequest(new { title = "La versión de la actividad enviada no es válida." });
            try
            {
                var result = await dispatcher.Send(new UpdateActivity(id, isTeaching, payload.Title!.Trim(),
                    string.IsNullOrWhiteSpace(payload.Description) ? null : payload.Description.Trim(), payload.Published,
                    date, start, end, Key(payload.Period), Key(payload.CourseCode), Key(payload.SectionCode),
                    activityVersion, occurrenceVersion, actor, new ActivityScheduleDetails(payload.ModuleCode, payload.LoanUsername)), ct);
                // El cuerpo conserva el envelope compartido, igual que las consultas y el alta.
                return result.Data!.Outcome switch
                {
                    UpdateActivityOutcome.Updated => Results.Ok(result),
                    UpdateActivityOutcome.NotFound => Results.NotFound(),
                    UpdateActivityOutcome.CategoryMismatch => Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                        title: "La categoría persistida de la actividad no corresponde a la ruta solicitada."),
                    UpdateActivityOutcome.CourseMismatch => Results.BadRequest(new { title = "El curso y la sección enviados no coinciden con el curso persistido de la actividad." }),
                    UpdateActivityOutcome.CourseUnavailable => Results.BadRequest(new { title = "El curso y la sección indicados no están disponibles." }),
                    UpdateActivityOutcome.RoomConflict => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                        title: "Una sala asignada está ocupada en el nuevo horario."),
                    UpdateActivityOutcome.ScheduleUnavailable => Results.BadRequest(new { title = "El módulo o usuario de préstamo no está disponible." }),
                    UpdateActivityOutcome.StaleVersion => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                        title: "La actividad cambió desde su lectura; vuelva a cargarla antes de editarla."),
                    _ => Results.BadRequest(new { title = "La edición de la actividad no es válida." }),
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "La edición de actividades no está disponible."); }
        }).RequireAuthorization(Permission.ACTIVITY_ACCESS, permission)
          .WithTags("Actividades (ensayo)");
    }

    private static void MapSuspension(IEndpointRouteBuilder app, string segment, string permission, bool isTeaching)
    {
        app.MapPost("/api/activities/dedicated/" + segment + "/occurrences/{id:long}/suspension", async (long id,
            SuspensionPayload? payload, ClaimsPrincipal user, IRequestDispatcher dispatcher, CancellationToken ct) =>
        {
            if (payload is null || id <= 0 || payload.Suspended is null)
                return Results.BadRequest(new { title = "El cambio de suspensión enviado no es válido." });
            var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "La sesión no permite identificar al usuario que cambia la suspensión.");
            // Las dos versiones se validan antes de leer la base, igual que en la edición.
            if (!RowVersion(payload.ActivityRowVersion, out var activityVersion)
                || !RowVersion(payload.OccurrenceRowVersion, out var occurrenceVersion))
                return Results.BadRequest(new { title = "La versión de la actividad enviada no es válida." });
            try
            {
                var result = await dispatcher.Send(new ChangeActivitySuspension(id, isTeaching, payload.Suspended.Value,
                    activityVersion, occurrenceVersion, actor), ct);
                // El cuerpo conserva el envelope compartido, igual que las consultas, el alta y la edición.
                return result.Data!.Outcome switch
                {
                    // Suspendida o reactivada, y sin cambio, responden el mismo envelope con el detalle.
                    ChangeActivitySuspensionOutcome.Updated or ChangeActivitySuspensionOutcome.Unchanged => Results.Ok(result),
                    ChangeActivitySuspensionOutcome.NotFound => Results.NotFound(),
                    ChangeActivitySuspensionOutcome.CategoryMismatch => Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "La categoría persistida de la actividad no corresponde a la ruta solicitada."),
                    ChangeActivitySuspensionOutcome.StaleVersion => Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "La actividad cambió desde su lectura; vuelva a cargarla antes de cambiar la suspensión."),
                    _ => Results.BadRequest(new { title = "El cambio de suspensión de la actividad no es válido." }),
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "El cambio de suspensión de actividades no está disponible."); }
        }).RequireAuthorization(Permission.ACTIVITY_ACCESS, permission)
          .WithTags("Actividades (ensayo)");
    }

    private static void MapDelete(IEndpointRouteBuilder app, string segment, string permission, bool isTeaching)
    {
        // DELETE no lleva cuerpo: las dos versiones leídas viajan como parámetros de consulta
        // obligatorios, escapados en base64, y se validan antes de leer la base.
        app.MapDelete("/api/activities/dedicated/" + segment + "/occurrences/{id:long}", async (long id,
            string? activityRowVersion, string? occurrenceRowVersion, ClaimsPrincipal user,
            IRequestDispatcher dispatcher, CancellationToken ct) =>
        {
            if (id <= 0) return Results.BadRequest(new { title = "La ocurrencia de actividad no es válida." });
            var actor = user.Identity?.Name ?? user.FindFirst("preferred_username")?.Value ?? user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(actor) || actor.Length > 256)
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                    title: "La sesión no permite identificar al usuario que da de baja la actividad.");
            // Las dos versiones se validan antes de leer la base, igual que en la edición y la suspensión.
            if (!RowVersion(activityRowVersion, out var activityVersion)
                || !RowVersion(occurrenceRowVersion, out var occurrenceVersion))
                return Results.BadRequest(new { title = "La versión de la actividad enviada no es válida." });
            try
            {
                var result = await dispatcher.Send(new DeleteActivityOccurrence(id, isTeaching,
                    activityVersion, occurrenceVersion, actor), ct);
                // El cuerpo conserva el envelope compartido, igual que las demás escrituras.
                return result.Data!.Outcome switch
                {
                    DeleteActivityOccurrenceOutcome.Deleted => Results.Ok(result),
                    // Una ocurrencia ya dada de baja no se lee: repetir la baja informa que no existe.
                    DeleteActivityOccurrenceOutcome.NotFound => Results.NotFound(),
                    DeleteActivityOccurrenceOutcome.CategoryMismatch => Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "La categoría persistida de la actividad no corresponde a la ruta solicitada."),
                    DeleteActivityOccurrenceOutcome.StaleVersion => Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "La actividad cambió desde su lectura; vuelva a cargarla antes de darla de baja."),
                    _ => Results.BadRequest(new { title = "La baja de la actividad no es válida." }),
                };
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "La baja de actividades no está disponible."); }
        }).RequireAuthorization(Permission.ACTIVITY_ACCESS, permission)
          .WithTags("Actividades (ensayo)");
    }

    private static string? ValidateUpdate(UpdateActivityPayload payload, bool isTeaching)
    {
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

    /// <summary>Decodifica una versión de fila enviada en base64; debe corresponder a exactamente ocho bytes.</summary>
    internal static bool RowVersion(string? value, out byte[] version)
    {
        version = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        var buffer = new byte[8];
        if (!Convert.TryFromBase64String(value, buffer, out var written) || written != 8) return false;
        version = buffer;
        return true;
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

    private static bool ValidSchedule(string? module, string? user) =>
        module is not { Length: > 50 } && module?.Any(char.IsControl) != true
        && user is not { Length: > 30 } && user?.Any(char.IsControl) != true;

    private static DateOnly SantiagoToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
        DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Santiago")));

    internal sealed record CreateActivityPayload(string? Type, string? Title, string? Description, string? Date,
        string? Start, string? End, bool Published, string? Period, string? CourseCode, string? SectionCode,
        string? RepeatUntil, string[]? RoomIds, string[]? ProfessorIds, string? ModuleCode, string? LoanUsername);

    // El tipo no forma parte del cuerpo editable: permanece inmutable en la actividad almacenada.
    internal sealed record UpdateActivityPayload(string? Title, string? Description, bool Published, string? Date,
        string? Start, string? End, string? Period, string? CourseCode, string? SectionCode,
        string? ActivityRowVersion, string? OccurrenceRowVersion, string? ModuleCode, string? LoanUsername);

    // Solo el estado solicitado y las dos versiones leídas: la categoría la fija la ruta.
    internal sealed record SuspensionPayload(bool? Suspended, string? ActivityRowVersion, string? OccurrenceRowVersion);
}
