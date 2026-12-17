using System.Globalization;
using Microsoft.AspNetCore.Components.Web;

namespace NxGrid;

public partial class NxGrid<T>
{
    private bool IsDragFillActive =>
        EnableDragFill && SelectionMode == NxGridSelectionMode.Cell;

    private bool ShowFillHandle =>
        IsDragFillActive && OnUpdate.HasDelegate && selectedRanges.Count == 1 && !isEditing
        && SelectionHasAnyEditableCell();

    private bool SelectionHasAnyEditableCell()
    {
        if (ActiveRange == null || visibleColumns.Count == 0 || filteredData.Count == 0) return false;
        var minRow = Math.Min(ActiveRange.StartRow, ActiveRange.EndRow);
        var maxRow = Math.Max(ActiveRange.StartRow, ActiveRange.EndRow);
        var minCol = Math.Min(ActiveRange.StartCol, ActiveRange.EndCol);
        var maxCol = Math.Max(ActiveRange.StartCol, ActiveRange.EndCol);
        for (var c = minCol; c <= maxCol; c++)
        {
            if (c >= visibleColumns.Count) break;
            if (!IsColumnEditable(visibleColumns[c])) continue;
            if (CellEditableGetter == null) return true;
            for (var r = minRow; r <= maxRow; r++)
            {
                if (r >= filteredData.Count) break;
                if (CellEditableGetter(filteredData[r], visibleColumns[c])) return true;
            }
        }
        return false;
    }

    // JS owns the fill handle's position and visibility. This flag signals that the
    // JS anchor needs to be refreshed (new selection, filter change, column resize, etc.)
    private bool _fillHandleUpdatePending;
    // Tracks the last ShowFillHandle value so we detect transitions to/from visible.
    private bool _prevShowFillHandle;

    // Tells the JS side where the fill handle should be, or clears it if the handle
    // should be hidden. Called from OnAfterRenderAsync — no StateHasChanged needed.
    private async Task SyncFillHandleAsync()
    {
        if (jsInterop == null) return;

        if (!ShowFillHandle || ActiveRange == null)
        {
            await jsInterop.ClearFillHandleAnchor();
            return;
        }

        var maxRow = Math.Min(Math.Max(ActiveRange.StartRow, ActiveRange.EndRow), filteredData.Count - 1);
        var maxCol = Math.Max(ActiveRange.StartCol, ActiveRange.EndCol);
        await jsInterop.UpdateFillHandle(maxRow, maxCol, RowHeight);
    }

    private async Task OnFillHandleMouseDown(MouseEventArgs args)
    {
        if (args.Button != MouseButtonLeft) return;
        if (ActiveRange == null || jsInterop == null) return;

        EndHeaderGutterDrag();

        // Hide immediately while dragging; JS will restore after fill completes.
        await jsInterop.ClearFillHandleAnchor();
        StateHasChanged();

        var minRow = Math.Min(ActiveRange.StartRow, ActiveRange.EndRow);
        var maxRow = Math.Max(ActiveRange.StartRow, ActiveRange.EndRow);
        var minCol = Math.Min(ActiveRange.StartCol, ActiveRange.EndCol);
        var maxCol = Math.Max(ActiveRange.StartCol, ActiveRange.EndCol);

        var result = await jsInterop.DragFill(minRow, maxRow, minCol, maxCol, RowHeight, filteredData.Count);

        var refused = result != null && !await ApplyDragFill(minRow, maxRow, minCol, maxCol, result.Direction, result.FillCount);

        // The selection grows to cover the filled cells, so a Ctrl+C or Delete that follows acts on the block
        if (!refused && result is { FillCount: > 0 })
        {
            var n = result.FillCount;
            if (result.Direction == "down")  maxRow = Math.Min(maxRow + n, filteredData.Count - 1);
            if (result.Direction == "up")    minRow = Math.Max(minRow - n, 0);
            if (result.Direction == "right") maxCol = Math.Min(maxCol + n, visibleColumns.Count - 1);
            if (result.Direction == "left")  minCol = Math.Max(minCol - n, 0);
            selectedRanges = [new NxGridRange { StartRow = minRow, StartCol = minCol, EndRow = maxRow, EndCol = maxCol }];
            await RaiseSelectionChanged();
        }

        renderToken++;
        _fillHandleUpdatePending = true;
        StateHasChanged();
    }

    // False when OnUpdating refused the fill
    private async Task<bool> ApplyDragFill(int minRow, int maxRow, int minCol, int maxCol, string direction, int fillCount)
    {
        if (fillCount <= 0 || !OnUpdate.HasDelegate) return true;

        var rowChanges = new Dictionary<int, List<NxGridCellChange<T>>>();

        if (direction == "down")
        {
            for (var c = minCol; c <= maxCol; c++)
            {
                var col = visibleColumns[c];
                if (!IsColumnEditable(col)) continue;
                var src = GetVerticalSourceValues(col, minRow, maxRow, reverse: false);
                var vals = ComputeFillValues(src, fillCount, forceRepeat: col.IsComboColumn);
                for (var i = 0; i < fillCount; i++)
                {
                    var tr = maxRow + 1 + i;
                    if (tr >= filteredData.Count) break;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[tr], col)) continue;
                    AccumulateFillChange(rowChanges, tr, c, vals[i]);
                }
            }
        }
        else if (direction == "up")
        {
            for (var c = minCol; c <= maxCol; c++)
            {
                var col = visibleColumns[c];
                if (!IsColumnEditable(col)) continue;
                var src = GetVerticalSourceValues(col, minRow, maxRow, reverse: true);
                var vals = ComputeFillValues(src, fillCount, forceRepeat: col.IsComboColumn, backward: true);
                for (var i = 0; i < fillCount; i++)
                {
                    var tr = minRow - 1 - i;
                    if (tr < 0) break;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[tr], col)) continue;
                    AccumulateFillChange(rowChanges, tr, c, vals[i]);
                }
            }
        }
        else if (direction == "right")
        {
            for (var r = minRow; r <= maxRow; r++)
            {
                var src = GetHorizontalSourceValues(r, minCol, maxCol, reverse: false);
                var vals = ComputeFillValues(src, fillCount);
                for (var i = 0; i < fillCount; i++)
                {
                    var tc = maxCol + 1 + i;
                    if (tc >= visibleColumns.Count) break;
                    var col = visibleColumns[tc];
                    if (!IsColumnEditable(col)) continue;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[r], col)) continue;
                    AccumulateFillChange(rowChanges, r, tc, col.IsComboColumn ? src[i % src.Count] : vals[i]);
                }
            }
        }
        else if (direction == "left")
        {
            for (var r = minRow; r <= maxRow; r++)
            {
                var src = GetHorizontalSourceValues(r, minCol, maxCol, reverse: true);
                var vals = ComputeFillValues(src, fillCount, backward: true);
                for (var i = 0; i < fillCount; i++)
                {
                    var tc = minCol - 1 - i;
                    if (tc < 0) break;
                    var col = visibleColumns[tc];
                    if (!IsColumnEditable(col)) continue;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[r], col)) continue;
                    AccumulateFillChange(rowChanges, r, tc, col.IsComboColumn ? src[i % src.Count] : vals[i]);
                }
            }
        }

        if (!await RaiseUpdating(NxGridUpdateKind.DragFill, rowChanges, i => filteredData[i])) return false;

        if (rowChanges.Count > 0)
        {
            var rowArgs = rowChanges
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => new NxGridRowChange<T> { Row = filteredData[kvp.Key], Changes = kvp.Value })
                .ToList();
            await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });
        }
        return true;
    }

    // Prefer the typed value from EffectiveValueGetter. Fall back to the display value from
    // EffectiveGetter when the getter returns null — handles grids where row objects are thin
    // wrappers (e.g. the spreadsheet demo) and the real values live in an external store that
    // is only accessible through the Display lambda.
    private object? GetCellFillSource(NxGridColumn<T> col, T row) =>
        col.EffectiveValueGetter?.Invoke(row) ?? col.EffectiveGetter?.Invoke(row);

    private List<object?> GetVerticalSourceValues(NxGridColumn<T> col, int minRow, int maxRow, bool reverse)
    {
        var list = new List<object?>(maxRow - minRow + 1);
        if (reverse)
            for (var r = maxRow; r >= minRow; r--) list.Add(GetCellFillSource(col, filteredData[r]));
        else
            for (var r = minRow; r <= maxRow; r++) list.Add(GetCellFillSource(col, filteredData[r]));
        return list;
    }

    private List<object?> GetHorizontalSourceValues(int row, int minCol, int maxCol, bool reverse)
    {
        var list = new List<object?>(maxCol - minCol + 1);
        if (reverse)
            for (var c = maxCol; c >= minCol; c--) list.Add(GetCellFillSource(visibleColumns[c], filteredData[row]));
        else
            for (var c = minCol; c <= maxCol; c++) list.Add(GetCellFillSource(visibleColumns[c], filteredData[row]));
        return list;
    }

    // Excel's AutoFill, measured against Excel itself; see reference.md#drag-to-fill. The source splits into
    // groups (a run of numbers, of dates, or of text with the same prefix before a trailing number; blanks
    // don't break a run), and the fill cycles through the source with each group continuing its own series.
    // backward: filling up or left, where a lone date or text-with-number counts down.
    private static List<object?> ComputeFillValues(List<object?> sourceValues, int count, bool forceRepeat = false, bool backward = false)
    {
        var n = sourceValues.Count;
        if (n == 0)
            return Enumerable.Repeat<object?>(null, count).ToList();

        var cells = sourceValues.Select(ClassifyFillCell).ToArray();

        // A lone number copies; a lone date or text-with-number counts up
        if (forceRepeat || (n == 1 && cells[0].Kind == FillKind.Number))
            return Enumerable.Range(0, count).Select(t => sourceValues[t % n]).ToList();

        // Each position's group: its member positions and the value at a series index, or null to copy
        var groupOf = new (List<int> Members, Func<int, object?>? ValueAt)?[n];
        List<int>? run = null;
        for (var p = 0; p < n; p++)
        {
            if (cells[p].Kind == FillKind.Blank) continue;
            if (run == null || !SameFillSeries(cells[run[0]], cells[p]))
            {
                if (run != null) CloseFillRun(run, cells, groupOf, backward);
                run = [];
            }
            run.Add(p);
        }
        if (run != null) CloseFillRun(run, cells, groupOf, backward);

        var result = new List<object?>(count);
        for (var t = 0; t < count; t++)
        {
            var p = t % n;
            var cycle = t / n + 1;
            if (groupOf[p] is { ValueAt: { } valueAt, Members: var members })
                result.Add(valueAt(members.IndexOf(p) + cycle * members.Count));
            else
                result.Add(sourceValues[p]);
        }
        return result;
    }

    private enum FillKind { Blank, Text, Number, Date, TextNumber }

    private readonly record struct FillCell(FillKind Kind, double Number = 0, bool Integral = false,
        DateTime Date = default, string Prefix = "", string Digits = "");

    private static FillCell ClassifyFillCell(object? value)
    {
        switch (value)
        {
            case null:                  return new(FillKind.Blank);
            case DateTime dt:           return new(FillKind.Date, Date: dt);
            case DateOnly d:            return new(FillKind.Date, Date: d.ToDateTime(TimeOnly.MinValue));
            case bool:                  return new(FillKind.Text);
            case int or long or short or byte or sbyte or uint or ulong or ushort:
                                        return new(FillKind.Number, Convert.ToDouble(value), Integral: true);
            case double or float:       return new(FillKind.Number, Convert.ToDouble(value));
            case decimal dec:           return new(FillKind.Number, (double)dec);
        }

        // Formatted text such as "82,000" from a Display lambda is still a number
        var s = value.ToString();
        if (string.IsNullOrWhiteSpace(s)) return new(FillKind.Blank);
        if (double.TryParse(s, NumberStyles.Number, CultureInfo.CurrentCulture, out var number) ||
            double.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out number))
            return new(FillKind.Number, number);

        // Excel counts a trailing number of up to 10 digits; a longer one copies
        var start = s.Length;
        while (start > 0 && char.IsAsciiDigit(s[start - 1])) start--;
        var digits = s[start..];
        return digits.Length is > 0 and <= 10
            ? new(FillKind.TextNumber, Prefix: s[..start], Digits: digits)
            : new(FillKind.Text);
    }

    private static bool SameFillSeries(FillCell first, FillCell next) => first.Kind == next.Kind && first.Kind switch
    {
        FillKind.Number or FillKind.Date => true,
        FillKind.TextNumber              => string.Equals(first.Prefix, next.Prefix, StringComparison.OrdinalIgnoreCase),
        _                                => false
    };

    private static void CloseFillRun(List<int> run, FillCell[] cells, (List<int> Members, Func<int, object?>? ValueAt)?[] groupOf, bool backward)
    {
        var members = run.Select(p => cells[p]).ToList();
        var valueAt = members[0].Kind switch
        {
            FillKind.Number     => NumberSeries(members),
            FillKind.Date       => DateSeries(members, backward),
            FillKind.TextNumber => TextNumberSeries(members, backward),
            _                   => null
        };
        foreach (var p in run) groupOf[p] = (run, valueAt);
    }

    // One number counts up by 1; several follow their least-squares trend line (1, 2, 4 → 5.33, 6.83)
    private static Func<int, object?> NumberSeries(List<FillCell> members)
    {
        var ys = members.Select(c => c.Number).ToList();
        double slope = 1, intercept = ys[0];
        if (ys.Count > 1)
        {
            var meanX = (ys.Count - 1) / 2.0;
            var meanY = ys.Average();
            slope = ys.Select((y, x) => (x - meanX) * (y - meanY)).Sum() / ys.Select((_, x) => (x - meanX) * (x - meanX)).Sum();
            intercept = meanY - slope * meanX;
        }
        var integral = members.All(c => c.Integral);
        return x =>
        {
            // 15 significant digits, as Excel keeps, so 0.1 steps don't surface binary noise
            var v = double.Parse((intercept + slope * x).ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            return integral ? (long)Math.Round(v) : v;
        };
    }

    // One date counts up by a day; several continue only a constant step, otherwise they copy
    private static Func<int, object?>? DateSeries(List<FillCell> members, bool backward)
    {
        var step = members.Count == 1 ? TimeSpan.FromDays(backward ? -1 : 1) : members[1].Date - members[0].Date;
        for (var i = 2; i < members.Count; i++)
            if (members[i].Date - members[i - 1].Date != step) return null;
        var first = members[0].Date;
        return x => first + step * x;
    }

    // W101 → W102 (W100 going up); W101, W103 → W105; uneven steps copy. Counting below zero turns back up
    // (W1 ↑ W0, W1, W2), and leading zeros keep their width (W009 → W010, W010 ↑ W009) while W10 ↑ W9.
    private static Func<int, object?>? TextNumberSeries(List<FillCell> members, bool backward)
    {
        var numbers = members.Select(c => long.Parse(c.Digits, CultureInfo.InvariantCulture)).ToList();
        var step = members.Count == 1 ? (backward ? -1 : 1) : numbers[1] - numbers[0];
        for (var i = 2; i < numbers.Count; i++)
            if (numbers[i] - numbers[i - 1] != step) return null;
        var (prefix, digits, first) = (members[0].Prefix, members[0].Digits, numbers[0]);
        var width = digits.Length > 1 && digits[0] == '0' ? digits.Length : 1;
        return x => prefix + Math.Abs(first + step * x).ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
    }

    private void AccumulateFillChange(Dictionary<int, List<NxGridCellChange<T>>> rowChanges,
        int rowIdx, int colIdx, object? fillValue)
    {
        if (IsCoveredCell(rowIdx, colIdx)) return;
        if (!rowChanges.TryGetValue(rowIdx, out var list))
        {
            list = [];
            rowChanges[rowIdx] = list;
        }
        var col = visibleColumns[colIdx];
        var oldValue = col.EffectiveValueGetter?.Invoke(filteredData[rowIdx]);

        string? stringValue;
        if (!string.IsNullOrEmpty(col.EffectiveFormat) && fillValue is IFormattable formattable)
        {
            stringValue = formattable.ToString(col.EffectiveFormat, System.Globalization.CultureInfo.CurrentCulture);
        }
        else if (fillValue is DateTime dt)
        {
            var fmt = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern;
            stringValue = dt.ToString(fmt);
        }
        else
        {
            stringValue = fillValue?.ToString();
        }

        var (typedValue, applyAction) = col.ParseAndBuildApply(stringValue);
        list.Add(new NxGridCellChange<T> { Column = col, OldValue = oldValue, NewValue = typedValue, ApplyAction = applyAction });
    }
}
