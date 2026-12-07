using System.Security.Claims;
using Cog.ServiceDefaults.Http;
using Cog.ServiceDefaults.Security;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace Cog.ServiceDefaults.Tests;

/// <summary>The filter as MVC runs it: action arguments and request bodies of a real request.</summary>
public class AuditStampingFilterActionTests
{
    private sealed class Request
    {
        public string? UpdatedBy { get; set; } = "forged";
        public string Note { get; set; } = "keep";
    }

    private static ActionExecutingContext Context(
        ClaimsPrincipal user, IDictionary<string, object?> arguments, params (string Name, Type Type)[] parameters)
    {
        var descriptor = new ActionDescriptor
        {
            Parameters = parameters.Select(p => new ParameterDescriptor { Name = p.Name, ParameterType = p.Type }).ToList(),
        };
        var action = new ActionContext(new DefaultHttpContext { User = user }, new RouteData(), descriptor);
        return new ActionExecutingContext(action, [], arguments, controller: new object());
    }

    private static ClaimsPrincipal SignedIn(string? login) => new(new ClaimsIdentity(
        login is null ? [] : [new Claim(CogClaimTypes.LoginName, login)], "Bearer"));

    [Fact]
    public void Replaces_an_audit_argument_and_stamps_a_request_body()
    {
        var body = new Request();
        var arguments = new Dictionary<string, object?> { ["confirmedBy"] = "forged", ["request"] = body, ["id"] = 7 };
        var context = Context(SignedIn("alice"), arguments,
            ("confirmedBy", typeof(string)), ("request", typeof(Request)), ("id", typeof(int)));

        new AuditStampingFilter().OnActionExecuting(context);

        context.ActionArguments["confirmedBy"].Should().Be("alice");
        body.UpdatedBy.Should().Be("alice");
        body.Note.Should().Be("keep");
        context.ActionArguments["id"].Should().Be(7);
    }

    [Fact]
    public void Fills_in_an_audit_argument_the_client_left_out()
    {
        var arguments = new Dictionary<string, object?>();
        var context = Context(SignedIn("alice"), arguments, ("createdBy", typeof(string)));

        new AuditStampingFilter().OnActionExecuting(context);

        arguments["createdBy"].Should().Be("alice");
    }

    [Fact]
    public void Leaves_a_string_argument_that_is_not_an_audit_field()
    {
        var arguments = new Dictionary<string, object?> { ["loginName"] = "bob" };

        new AuditStampingFilter().OnActionExecuting(Context(SignedIn("alice"), arguments, ("loginName", typeof(string))));

        arguments["loginName"].Should().Be("bob");
    }

    [Fact]
    public void Skips_bodies_that_were_not_bound()
    {
        var arguments = new Dictionary<string, object?> { ["request"] = null };

        var act = () => new AuditStampingFilter().OnActionExecuting(
            Context(SignedIn("alice"), arguments, ("request", typeof(Request)), ("missing", typeof(Request))));

        act.Should().NotThrow();
    }

    [Fact]
    public void Stamps_system_for_an_authenticated_caller_without_a_login_name()
    {
        var body = new Request();

        new AuditStampingFilter().OnActionExecuting(
            Context(SignedIn(null), new Dictionary<string, object?> { ["request"] = body }, ("request", typeof(Request))));

        body.UpdatedBy.Should().Be("system");
    }

    [Fact]
    public void Leaves_an_anonymous_request_alone()
    {
        var body = new Request();
        var arguments = new Dictionary<string, object?> { ["request"] = body, ["createdBy"] = "anon" };

        new AuditStampingFilter().OnActionExecuting(
            Context(new ClaimsPrincipal(new ClaimsIdentity()), arguments, ("request", typeof(Request)), ("createdBy", typeof(string))));

        body.UpdatedBy.Should().Be("forged");
        arguments["createdBy"].Should().Be("anon");
    }

    [Fact]
    public void Does_nothing_after_the_action()
    {
        var context = Context(SignedIn("alice"), new Dictionary<string, object?>());
        var executed = new ActionExecutedContext(context, [], controller: new object());

        var act = () => new AuditStampingFilter().OnActionExecuted(executed);

        act.Should().NotThrow();
    }
}

/// <summary>What Stamp leaves alone, and how deep it goes.</summary>
public class AuditStampingFilterStampTests
{
    private sealed class ReadOnlyAudit
    {
        public string CreatedBy => "fixed";
    }

    private sealed class WithIndexer
    {
        public string this[int i] => "x";
        public string ModifiedBy { get; set; } = "forged";
    }

    private sealed class Node
    {
        public string ChangedBy { get; set; } = "forged";
        public Node? Child { get; set; }
    }

    private sealed class Holder
    {
        public string DeletedBy { get; set; } = "forged";
        public List<Holder?> Items { get; set; } = [];
        public Holder? Empty { get; set; }
    }

    private enum Colour { Red }

    [Theory]
    [InlineData("text")]
    [InlineData(42)]
    [InlineData(Colour.Red)]
    public void Ignores_simple_values(object value)
    {
        var act = () => AuditStampingFilter.Stamp(value, "alice", depth: 0);
        act.Should().NotThrow();
    }

    [Fact]
    public void Ignores_decimals_and_dates()
    {
        AuditStampingFilter.Stamp(12.5m, "alice", depth: 0);
        AuditStampingFilter.Stamp(DateTime.UtcNow, "alice", depth: 0);
    }

    [Fact]
    public void Skips_read_only_audit_properties_and_indexers()
    {
        var readOnly = new ReadOnlyAudit();
        var indexed = new WithIndexer();

        AuditStampingFilter.Stamp(readOnly, "alice", depth: 0);
        AuditStampingFilter.Stamp(indexed, "alice", depth: 0);

        readOnly.CreatedBy.Should().Be("fixed");
        indexed.ModifiedBy.Should().Be("alice");
    }

    [Fact]
    public void Stops_four_levels_down_so_a_deep_or_cyclic_graph_cannot_run_away()
    {
        var root = new Node { Child = new Node { Child = new Node { Child = new Node { Child = new Node() } } } };
        var cycle = new Node();
        cycle.Child = cycle;

        AuditStampingFilter.Stamp(root, "alice", depth: 0);
        AuditStampingFilter.Stamp(cycle, "alice", depth: 0);

        root.Child.Child.Child.ChangedBy.Should().Be("alice");
        root.Child.Child.Child.Child.ChangedBy.Should().Be("forged");
        cycle.ChangedBy.Should().Be("alice");
    }

    [Fact]
    public void Skips_null_items_and_null_nested_objects()
    {
        var holder = new Holder { Items = [null, new Holder()] };

        AuditStampingFilter.Stamp(holder, "alice", depth: 0);

        holder.DeletedBy.Should().Be("alice");
        holder.Items[1]!.DeletedBy.Should().Be("alice");
    }

    [Fact]
    public void Matches_audit_field_names_in_any_case()
    {
        AuditStampingFilter.AuditFieldNames.Should().Contain("createdby").And.Contain("GRADEDBY");
    }
}
