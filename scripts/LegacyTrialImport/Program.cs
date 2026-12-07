using System.Text.Json;
using Infrastructure.Data.Import;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

const string usage = "Uso: LegacyTrialImport init <sufijo> | import <sufijo> <ruta-json> | history <directorio> [--apply]";
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return 0;
}
if (args is not ["init", _] and not ["import", _, _] and not ["history", _] and not ["history", _, "--apply"])
{
    Console.Error.WriteLine(usage);
    return 2;
}

try
{
    if (args[0] == "history")
        return await PilotHistory.RunAsync(args[1], apply: args.Length == 3);

    var connection = new SqlConnectionStringBuilder
    {
        DataSource = @"(localdb)\SadActivitiesTrial",
        InitialCatalog = $"Sad_Actividades_Trial_{args[1]}",
        IntegratedSecurity = true,
        ConnectTimeout = 8,
    }.ConnectionString;
    LegacyTrialImporter.ValidateDestination(connection);
    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(60));
    if (args[0] == "init")
    {
        await using var context = LegacyTrialImporter.Open(connection);
        if (await context.Database.CanConnectAsync(cancel.Token))
        {
            Console.Error.WriteLine("El catálogo de ensayo ya existe. Usa un sufijo nuevo.");
            return 1;
        }
        await context.Database.MigrateAsync(cancel.Token);
        Console.WriteLine("Esquema de ensayo inicializado en LocalDB.");
        return 0;
    }

    await using var file = File.OpenRead(args[2]);
    if (file.Length is 0 or > 262144) throw new InvalidDataException("Tamaño de muestra inválido.");
    var batch = await LegacyTrialImporter.ParseSnapshotAsync(file, cancel.Token);
    var result = await LegacyTrialImporter.ImportAsync(connection, batch, cancel.Token);
    Console.WriteLine($"Insertadas: {result.Inserted}; sin cambios: {result.Unchanged}; ocurrencias: {result.Occurrences}; vínculos de sala: {result.RoomLinks}.");
    return 0;
}
catch (InvalidDataException error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
catch (Exception error) when (error is IOException or InvalidDataException or JsonException or InvalidOperationException or SqlException
    or DbUpdateException or ArgumentException or UnauthorizedAccessException or OperationCanceledException)
{
    Console.Error.WriteLine($"No se completó la operación ({error.GetType().Name}). Revisa el destino, la migración y los lotes.");
    return 1;
}
