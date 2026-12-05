using Cog.ServiceDefaults.Http;
using FluentAssertions;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

public class AuditStampingFilterTests
{
    private sealed class Line
    {
        public string EnteredBy { get; set; } = "forged";
        public decimal Amount { get; set; }
    }

    private sealed class Batch
    {
        public string CreatedBy { get; set; } = "forged";
        public string Description { get; set; } = "keep me";
        public List<Line> Lines { get; set; } = [new(), new()];
    }

    [Fact]
    public void Overwrites_audit_fields_recursively_and_leaves_other_fields()
    {
        var batch = new Batch();

        AuditStampingFilter.Stamp(batch, "alice", depth: 0);

        batch.CreatedBy.Should().Be("alice");
        batch.Description.Should().Be("keep me");
        batch.Lines.Should().OnlyContain(l => l.EnteredBy == "alice");
    }
}
