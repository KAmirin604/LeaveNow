namespace LeaveNow.Core.Settings;

public static class TextLists
{
    /// <summary>Trims each item, drops blanks, and removes case-insensitive duplicates, keeping the first spelling.</summary>
    public static List<string> Clean(IEnumerable<string> items) =>
        items.Select(item => item.Trim())
            .Where(item => item.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
