using Cog.Domain.Common;
using FluentAssertions;

namespace Cog.Domain.Tests;

public class PagedResultTests
{
    private static PagedResult<int> Page(int page, int pageSize, int totalCount) =>
        new() { Page = page, PageSize = pageSize, TotalCount = totalCount };

    [Theory]
    [InlineData(10, 100, 10)]
    [InlineData(10, 101, 11)]
    [InlineData(10, 1, 1)]
    [InlineData(1, 7, 7)]
    public void TotalPages_RoundsUp(int pageSize, int totalCount, int expected) =>
        Page(1, pageSize, totalCount).TotalPages.Should().Be(expected);

    [Theory]
    [InlineData(10, 0)]
    [InlineData(0, 50)]
    [InlineData(-5, 50)]
    [InlineData(10, -1)]
    public void NothingToPage_HasNoPages_AndNoNeighbours(int pageSize, int totalCount)
    {
        var paged = Page(1, pageSize, totalCount);

        paged.TotalPages.Should().Be(0);
        paged.HasNextPage.Should().BeFalse();
        paged.HasPreviousPage.Should().BeFalse();
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(2, true, true)]
    [InlineData(3, true, false)]
    [InlineData(4, true, false)]
    public void Neighbours_DependOnThePosition(int page, bool hasPrevious, bool hasNext)
    {
        var paged = Page(page, pageSize: 10, totalCount: 25);

        paged.HasPreviousPage.Should().Be(hasPrevious);
        paged.HasNextPage.Should().Be(hasNext);
    }

    [Fact]
    public void Items_DefaultToEmpty_AndKeepWhatIsGiven()
    {
        new PagedResult<string>().Items.Should().BeEmpty();
        new PagedResult<string> { Items = ["a", "b"] }.Items.Should().Equal("a", "b");
    }
}
