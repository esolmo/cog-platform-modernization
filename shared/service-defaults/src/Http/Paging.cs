namespace Cog.ServiceDefaults.Http;

/// <summary>
/// Normalizes client-supplied paging parameters. Without this, <c>page &lt;= 0</c> produced a
/// negative Skip (HTTP 500) and an unbounded <c>pageSize</c> let one request load a whole table.
/// </summary>
public readonly record struct PageRequest(int Page, int PageSize)
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize     = 200;

    public int Skip => (Page - 1) * PageSize;

    public static PageRequest Normalize(int page, int pageSize, int maxPageSize = MaxPageSize) =>
        new(Math.Max(1, page), pageSize <= 0 ? DefaultPageSize : Math.Min(pageSize, maxPageSize));
}
