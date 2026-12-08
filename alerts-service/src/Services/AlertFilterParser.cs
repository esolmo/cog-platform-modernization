namespace AlertsService.Services;

/// <summary>Parses the legacy query-string filters of GET /api/alerts (COGLib ActionAlert.FilterWagers).</summary>
public static class AlertFilterParser
{
    /// <summary>
    /// "1,2,13" → the alert types to show. Entries that are not positive integers are ignored;
    /// an empty result means "every type".
    /// </summary>
    public static IReadOnlyList<int> ParseTypes(string? typesFilter)
    {
        if (string.IsNullOrWhiteSpace(typesFilter))
            return [];

        return typesFilter
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var n) ? n : -1)
            .Where(n => n > 0)
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// "NFL_GAME_1H,NBA_GAME_GAME" → the sport keys to hide. Each entry is
    /// <c>sporttype_subsporttype_period</c>; legacy joined the three parts upper-cased with no
    /// separator ("NFLGAME1H"), the form tickets carry in <c>SportKey</c>. Entries with fewer
    /// than three parts are ignored (legacy threw on them).
    /// </summary>
    public static IReadOnlyList<string> ParseExcludedSports(string? sportsFilter)
    {
        if (string.IsNullOrWhiteSpace(sportsFilter))
            return [];

        return sportsFilter
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('_'))
            .Where(parts => parts.Length >= 3)
            .Select(parts => string.Concat(parts.Take(3).Select(p => p.Trim().ToUpperInvariant())))
            .Where(key => key.Length > 0)
            .Distinct()
            .ToList();
    }
}
