using System.Globalization;

namespace NxGrid;

// Sort and filter-list order. Strings compare like Windows Explorer: digit runs as numbers (W2 < W10),
// text case-insensitively in the current culture. Other values use their own comparison. See behavior.md#sorting.
internal sealed class NaturalOrderComparer : IComparer<object?>
{
    public static readonly NaturalOrderComparer Instance = new();

    public int Compare(object? x, object? y)
    {
        if (x is string a && y is string b) return CompareStrings(a, b);
        if (x == null || y == null || (x is IComparable && x.GetType() == y.GetType())) return Comparer<object?>.Default.Compare(x, y);

        // Values that can't be compared with each other (no IComparable, or mixed types) order by their text
        return CompareStrings(x.ToString() ?? "", y.ToString() ?? "");
    }

    internal static int CompareStrings(string x, string y)
    {
        var compareInfo = CultureInfo.CurrentCulture.CompareInfo;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            var xDigit = char.IsAsciiDigit(x[i]);
            var yDigit = char.IsAsciiDigit(y[j]);
            int startX = i, startY = j;
            while (i < x.Length && char.IsAsciiDigit(x[i]) == xDigit) i++;
            while (j < y.Length && char.IsAsciiDigit(y[j]) == yDigit) j++;
            var runX = x.AsSpan(startX, i - startX);
            var runY = y.AsSpan(startY, j - startY);

            // A number sorts before text, as in Explorer
            if (xDigit != yDigit) return xDigit ? -1 : 1;

            int result;
            if (xDigit)
            {
                // Any length: without leading zeros, the shorter run is the smaller number
                runX = runX.TrimStart('0');
                runY = runY.TrimStart('0');
                result = runX.Length != runY.Length ? runX.Length.CompareTo(runY.Length) : runX.SequenceCompareTo(runY);
            }
            else
            {
                result = compareInfo.Compare(runX, runY, CompareOptions.IgnoreCase);
            }
            if (result != 0) return Math.Sign(result);
        }

        if (i < x.Length) return 1;
        if (j < y.Length) return -1;

        // Equal as runs (case, leading zeros): fall back to the full culture compare so the order is stable
        return Math.Sign(compareInfo.Compare(x, y));
    }
}
