namespace Application.Activities.Commands.CreateActivity;

/// <summary>
/// Fechas de una serie semanal de ocurrencias: paso de siete días y fecha límite inclusiva,
/// con el tope propio de la migración. La zona horaria se mantiene como hora civil.
/// </summary>
public static class WeeklyOccurrences
{
    /// <summary>Máximo de ocurrencias que admite una serie.</summary>
    public const int MaximumCount = 52;

    /// <summary>
    /// Cuenta las ocurrencias de una serie con límite inclusivo; la fecha inicial siempre cuenta.
    /// Devuelve cero cuando el límite es anterior a la fecha inicial.
    /// </summary>
    public static int Count(DateOnly start, DateOnly repeatUntil) =>
        repeatUntil < start ? 0 : (repeatUntil.DayNumber - start.DayNumber) / 7 + 1;

    /// <summary>
    /// Construye las fechas de la serie en orden cronológico. Sin límite la serie tiene una sola
    /// ocurrencia; un límite anterior al inicio o una serie mayor que el tope no producen fechas.
    /// </summary>
    public static bool TryDates(DateOnly start, DateOnly? repeatUntil, out IReadOnlyList<DateOnly> dates)
    {
        dates = [];
        if (repeatUntil is not DateOnly limit) { dates = [start]; return true; }
        var count = Count(start, limit);
        if (count == 0 || count > MaximumCount) return false;
        dates = [.. Enumerable.Range(0, count).Select(index => start.AddDays(index * 7))];
        return true;
    }
}
