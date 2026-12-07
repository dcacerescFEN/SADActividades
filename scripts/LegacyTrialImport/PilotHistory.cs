using System.Security.Cryptography;
using Infrastructure.Data.Import;

internal static class PilotHistory
{
    public static async Task<int> RunAsync(string directory, bool apply)
    {
        var connection = Environment.GetEnvironmentVariable("SAD_ACTIVITIES_PILOT_CONNECTION");
        var server = Environment.GetEnvironmentVariable("SAD_ACTIVITIES_PILOT_SQL_SERVER");
        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(server))
            throw new InvalidOperationException("El historial requiere configurar explícitamente el destino de pruebas.");

        var paths = Directory.GetFiles(directory, "*.json", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0) throw new InvalidDataException("El directorio no contiene lotes de historial.");

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler cancel = (_, args) => { args.Cancel = true; cancellation.Cancel(); };
        Console.CancelKeyPress += cancel;
        var ct = cancellation.Token;
        try
        {
            var folios = new HashSet<long>();
            var courses = new Dictionary<(string, string, string), (string, bool)>();
            var rooms = new Dictionary<string, (string, string, bool, bool)>(StringComparer.OrdinalIgnoreCase);
            var totals = new Dictionary<(string Period, string Category), int>();
            var origins = new HashSet<(string Source, string Key)>();
            var hashes = new List<byte[]>();
            foreach (var path in paths)
            {
                var (batch, hash) = await Read(path, ct);
                hashes.Add(hash);
                if (batch.Folios.Any(id => !folios.Add(id))) throw new InvalidDataException("Hay folios repetidos entre lotes.");
                foreach (var row in batch.Activities)
                {
                    if (row.Origin is { } origin && !origins.Add((origin.Source, origin.Key)))
                        throw new InvalidDataException("Una ocupación externa está asociada a más de un folio.");
                    var category = row.Teaching switch { true => "DOCENCIA", false => "OTRO", null => "SIN_CLASIFICAR" };
                    var key = (row.CourseSection?.Period ?? "SIN_PERIODO", category);
                    totals[key] = totals.GetValueOrDefault(key) + 1;
                }
                var allCourses = batch.Activities.Select(x => x.CourseSection).OfType<LegacyTrialCourse>()
                    .Concat(batch.Catalogs?.Courses ?? []);
                foreach (var course in allCourses)
                    Register(courses, (course.Period.ToUpperInvariant(), course.Code.ToUpperInvariant(),
                        course.Section.ToUpperInvariant()), (course.Name, course.Active));
                foreach (var room in batch.Rooms)
                    Register(rooms, room.Code, (room.Name, room.Sector, room.Active, room.IsHybrid));
            }

            var inserted = 0;
            var unchanged = 0;
            for (var index = 0; index < paths.Length; index++)
            {
                var batch = await ReadUnchanged(paths[index], hashes[index], ct);
                var result = await LegacyTrialImporter.ImportHistoryBatchAsync(connection, server, batch, validateOnly: true, ct);
                inserted += result.Inserted;
                unchanged += result.Unchanged;
            }
            Console.WriteLine($"Validados: {folios.Count}; nuevos previstos: {inserted}; ya conciliados: {unchanged}.");
            foreach (var (key, count) in totals.OrderBy(x => x.Key))
                if (count > 0) Console.WriteLine($"{key.Period} {key.Category} {count}");
            if (!apply) return 0;

            for (var index = 0; index < paths.Length; index++)
            {
                var batch = await ReadUnchanged(paths[index], hashes[index], ct);
                var result = await LegacyTrialImporter.ImportHistoryBatchAsync(connection, server, batch, validateOnly: false, ct);
                Console.WriteLine($"Lote {index + 1}/{paths.Length}: {result.Inserted} insertados, {result.Unchanged} conciliados.");
            }
            return 0;
        }
        finally { Console.CancelKeyPress -= cancel; }
    }

    private static async Task<LegacyTrialBatch> ReadUnchanged(string path, byte[] expectedHash, CancellationToken ct)
    {
        var (batch, hash) = await Read(path, ct);
        if (!hash.AsSpan().SequenceEqual(expectedHash))
            throw new InvalidDataException("Un lote cambió durante la importación. Vuelve a validar el conjunto.");
        return batch;
    }

    private static async Task<(LegacyTrialBatch Batch, byte[] Digest)> Read(string path, CancellationToken ct)
    {
        await using var file = File.OpenRead(path);
        if (file.Length is 0 or > 4_194_304) throw new InvalidDataException("Tamaño de lote histórico inválido.");
        var digest = await SHA256.HashDataAsync(file, ct);
        file.Position = 0;
        return (await LegacyTrialImporter.ParseHistoryBatchAsync(file, ct), digest);
    }

    private static void Register<TKey, TValue>(Dictionary<TKey, TValue> values, TKey key, TValue value) where TKey : notnull
    {
        if (values.TryGetValue(key, out var existing) && !EqualityComparer<TValue>.Default.Equals(value, existing))
            throw new InvalidDataException("Los lotes declaran catálogos contradictorios.");
        values[key] = value;
    }
}
