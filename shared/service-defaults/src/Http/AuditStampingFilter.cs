using System.Collections;
using System.Reflection;
using Cog.ServiceDefaults.Security;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Cog.ServiceDefaults.Http;

/// <summary>
/// Makes audit columns trustworthy: any action argument or request-body property named like an
/// audit field (<c>CreatedBy</c>, <c>UpdatedBy</c>, <c>EnteredBy</c>, <c>VerifiedBy</c>, ...) is
/// overwritten with the authenticated caller's login before the action runs, so a client can no
/// longer write someone else's name into the audit trail.
/// <para>Register globally: <c>services.AddControllers(o =&gt; o.Filters.Add&lt;AuditStampingFilter&gt;())</c>.</para>
/// </summary>
public sealed class AuditStampingFilter : IActionFilter
{
    public static readonly IReadOnlySet<string> AuditFieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "CreatedBy", "UpdatedBy", "EnteredBy", "IssuedBy", "VerifiedBy", "CalculatedBy",
        "ConfirmedBy", "AssignedBy", "ModifiedBy", "ChangedBy", "DeletedBy", "PerformedBy", "GradedBy"
    };

    private const int MaxDepth = 3;

    public void OnActionExecuting(ActionExecutingContext context)
    {
        var principal = CogPrincipal.FromClaims(context.HttpContext.User);
        if (!principal.IsAuthenticated)
            return;

        var auditName = principal.AuditName;

        foreach (var parameter in context.ActionDescriptor.Parameters)
        {
            if (parameter.ParameterType == typeof(string) && AuditFieldNames.Contains(parameter.Name))
            {
                context.ActionArguments[parameter.Name] = auditName;
                continue;
            }

            if (context.ActionArguments.TryGetValue(parameter.Name, out var value) && value is not null)
                Stamp(value, auditName, depth: 0);
        }
    }

    public void OnActionExecuted(ActionExecutedContext context) { }

    internal static void Stamp(object target, string auditName, int depth)
    {
        if (depth > MaxDepth || target is string)
            return;

        var type = target.GetType();
        if (type.IsPrimitive || type.IsEnum || type == typeof(decimal) || type == typeof(DateTime))
            return;

        if (target is IEnumerable items)
        {
            foreach (var item in items)
                if (item is not null)
                    Stamp(item, auditName, depth + 1);
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
                continue;

            if (property.PropertyType == typeof(string) && AuditFieldNames.Contains(property.Name))
            {
                if (property.CanWrite)
                    property.SetValue(target, auditName);
                continue;
            }

            if (property.PropertyType.IsClass && property.PropertyType != typeof(string))
            {
                var nested = property.GetValue(target);
                if (nested is not null)
                    Stamp(nested, auditName, depth + 1);
            }
        }
    }
}
