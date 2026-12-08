namespace Cog.Domain.Common;

/// <summary>One page of a longer list.</summary>
public class PagedResult<T>
{
    /// <summary>The items on this page.</summary>
    public IReadOnlyList<T> Items { get; init; } = [];

    /// <summary>The number of items on all pages together.</summary>
    public int TotalCount { get; init; }

    /// <summary>This page's number, from 1.</summary>
    public int Page { get; init; }

    /// <summary>The most items a page holds.</summary>
    public int PageSize { get; init; }

    /// <summary>0 when there is nothing to page: no items, or a page size that is not positive.</summary>
    public int TotalPages => PageSize <= 0 || TotalCount <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    /// <summary>Whether a page comes before this one.</summary>
    public bool HasPreviousPage => Page > 1;

    /// <summary>Whether a page comes after this one.</summary>
    public bool HasNextPage => Page < TotalPages;
}
