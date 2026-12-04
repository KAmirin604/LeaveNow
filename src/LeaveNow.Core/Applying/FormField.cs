namespace LeaveNow.Core.Applying;

public enum FieldKind
{
    Text,
    Number,
    LongText,
    Select,
    Radio,
    Checkbox,
    File,
}

/// <summary>One field of an apply form, as a site adapter read it (milestone 6 decision 1).</summary>
public sealed record FormField
{
    public static readonly IReadOnlyList<string> CheckboxChoices = ["Yes", "No"];

    /// <summary>How the adapter finds the field again on the page.</summary>
    public required string Id { get; init; }
    public required string Label { get; init; }
    public FieldKind Kind { get; init; }
    public bool Required { get; init; }
    /// <summary>The choices of a select or radio field.</summary>
    public IReadOnlyList<string> Options { get; init; } = [];
    /// <summary>What the field holds now, such as an email the site prefilled. Null or empty when blank.</summary>
    public string? Value { get; init; }

    public bool IsChoice => Kind is FieldKind.Select or FieldKind.Radio or FieldKind.Checkbox;

    /// <summary>The answers a choice field accepts. A checkbox is a yes or no question.</summary>
    public IReadOnlyList<string> Choices => Kind == FieldKind.Checkbox ? CheckboxChoices : Options;
}

/// <summary>One page of a multi-step apply form.</summary>
public sealed record FormStep
{
    public IReadOnlyList<FormField> Fields { get; init; } = [];
}
