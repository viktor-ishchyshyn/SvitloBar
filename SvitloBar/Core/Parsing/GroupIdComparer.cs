namespace SvitloBar.Core.Parsing;

/// <summary>
/// Compares outage subgroup identifiers using natural numeric ordering
/// (e.g. <c>1.1</c> &lt; <c>1.2</c> &lt; <c>2.1</c> &lt; <c>10.1</c> &lt; <c>60.1</c>).
/// </summary>
public sealed class GroupIdComparer : IComparer<string>
{
    /// <summary>
    /// Shared singleton instance of <see cref="GroupIdComparer"/>.
    /// </summary>
    public static GroupIdComparer Instance { get; } = new();

    private GroupIdComparer()
    {
    }

    /// <inheritdoc />
    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        var partsX = x.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);
        var partsY = y.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries);

        int count = Math.Min(partsX.Length, partsY.Length);
        for (int i = 0; i < count; i++)
        {
            bool xIsNum = int.TryParse(partsX[i], out int numX);
            bool yIsNum = int.TryParse(partsY[i], out int numY);

            int comparison = (xIsNum, yIsNum) switch
            {
                (true, true) => numX.CompareTo(numY),
                (true, false) => -1,
                (false, true) => 1,
                _ => StringComparer.OrdinalIgnoreCase.Compare(partsX[i], partsY[i])
            };

            if (comparison != 0)
            {
                return comparison;
            }
        }

        if (partsX.Length != partsY.Length)
        {
            return partsX.Length.CompareTo(partsY.Length);
        }

        return StringComparer.OrdinalIgnoreCase.Compare(x.Trim(), y.Trim());
    }
}
