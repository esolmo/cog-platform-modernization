namespace AlertsService.Services;

/// <summary>Keeps personal data out of logs while leaving enough to recognise an entry.</summary>
public static class LogRedaction
{
    /// <summary>"jsmith@example.com" → "j***@example.com"; anything else that is not blank → "***".</summary>
    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return "(none)";
        var at = email.IndexOf('@');
        return at > 0 && at < email.Length - 1 ? $"{email[0]}***{email[at..]}" : "***";
    }
}
