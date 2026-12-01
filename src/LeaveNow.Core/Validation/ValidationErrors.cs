namespace LeaveNow.Core.Validation;

/// <summary>Field name (camelCase, as the frontend sees it) → error messages. Passed directly to Results.ValidationProblem.</summary>
public sealed class ValidationErrors : Dictionary<string, string[]>
{
    public bool IsValid => Count == 0;

    public void Add(string field, string message) =>
        this[field] = TryGetValue(field, out var existing) ? [.. existing, message] : [message];
}
