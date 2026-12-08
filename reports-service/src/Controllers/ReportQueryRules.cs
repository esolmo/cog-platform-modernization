namespace ReportsService.Controllers;

/// <summary>
/// Limits of the report queries' inputs, taken from the legacy procedures' parameters:
/// <c>@LoginId VARCHAR(20)</c>, <c>@Search VARCHAR(10)</c> and SQL Server <c>datetime</c>
/// (1753-01-01 to 9999-12-31). Longer text used to be cut silently and an out-of-range date
/// failed inside SqlClient (500); both are now refused with the reason.
/// </summary>
public static class ReportQueryRules
{
    public const int MaxLoginIdLength = 20;
    public const int MaxSearchLength  = 10;

    private static readonly DateTime SqlMin = new(1753, 1, 1);
    // Reports add a day to the end date (inclusive "to"), so the last day itself is out of reach.
    private static readonly DateTime SqlMaxTo = new(9999, 12, 30);

    /// <summary>An error message, or null when the range can be sent to SQL Server.</summary>
    public static string? DateRangeError(DateTime from, DateTime to)
    {
        if (from < SqlMin || to < SqlMin) return "from and to must be dates after 1753-01-01.";
        if (from > SqlMaxTo || to > SqlMaxTo) return "from and to must be dates before 9999-12-31.";
        if (from > to) return "from must not be after to.";
        return null;
    }

    public static string? SearchError(string? search) =>
        search is { Length: > MaxSearchLength } ? $"search can be at most {MaxSearchLength} characters." : null;
}
