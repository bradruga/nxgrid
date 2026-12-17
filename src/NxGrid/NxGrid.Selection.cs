using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;

namespace NxGrid;

public partial class NxGrid<T>
{
    private const int MouseButtonLeft = 0;
    private const int MouseButtonRight = 2;
    private const int MouseButtonsLeft = 1; // args.Buttons bitmask bit for left button

    private bool isResizing;

    private NxCharWidths? _charWidths;
    private double _normalAvgWidth;
    private double _boldAvgWidth;

    private int clickDownRow = -1;
    private int clickDownCol = -1;
    private bool clickWasDragged;
    private (int Row, int Col)? ctrlDeselectCell;

    /// <summary>
    /// Ends any in-progress header / row-number drag selection. Called from every mouse press that
    /// starts a different kind of drag, so the header and row-number mouseenter handlers stop
    /// extending the previous anchor once the pointer passes back over them.
    /// </summary>
    private void EndHeaderGutterDrag()
    {
        headerDragActive = false;
        rowNumberDragActive = false;
    }

    private async Task OnCellMouseDown(MouseEventArgs args, T row, NxGridColumn<T> column)
    {
        DismissTooltip();
        EndHeaderGutterDrag();
        // Cancel if column menu is open
        if (openColumn != null) return;
        if (SelectionMode == NxGridSelectionMode.None) return;

        var rowIndex = filteredData.IndexOf(row);
        var colIndex = visibleColumns.IndexOf(column);

        if (args.Button == MouseButtonRight)
        {
            // Right-click: preserve selection if cell is already selected, otherwise single-select
            if (selectedRanges.Any(r => r.IsCellInRange(rowIndex, colIndex))) return;

            if (isEditing) await CommitEdit();
            selectedRanges = [(SelectionMode == NxGridSelectionMode.MultiRow || SelectionMode == NxGridSelectionMode.SingleRow)
                ? new NxGridRange { StartRow = rowIndex, StartCol = 0, EndRow = rowIndex, EndCol = visibleColumns.Count - 1 }
                : new NxGridRange { StartRow = rowIndex, StartCol = colIndex, EndRow = rowIndex, EndCol = colIndex }];
            StateHasChanged();
            await RaiseSelectionChanged();
            return;
        }

        if (args.Button != MouseButtonLeft) return;

        clickDownRow = rowIndex;
        clickDownCol = colIndex;
        clickWasDragged = false;
        ctrlDeselectCell = null;

        // Formula ref-pick mode: clicking another cell starts a pick range; the event fires on mouseup
        // with the full range so click-and-drag produces a multi-cell reference (e.g. "A1:A4").
        if (IsEditPickMode && (rowIndex != editRow || colIndex != editCol))
        {
            isPickDragging = true;
            lastPickedRange = null;   // clear static range; live drag range takes over
            pickAnchorRow = rowIndex;
            pickAnchorCol = colIndex;
            pickCurrentEndRow = rowIndex;
            pickCurrentEndCol = colIndex;
            StateHasChanged();
            return;
        }

        if (isEditing) await CommitEdit();

        var ctrlHeld = isMac ? args.MetaKey : args.CtrlKey;

        if (SelectionMode == NxGridSelectionMode.SingleRow)
        {
            selectedRanges = [new NxGridRange { StartRow = rowIndex, StartCol = 0, EndRow = rowIndex, EndCol = visibleColumns.Count - 1 }];
            StateHasChanged();
            await RaiseSelectionChanged();
            // SingleRow never drag-extends; OnCellClicked fires from OnCellMouseUp for clean clicks.
            return;
        }

        if (SelectionMode == NxGridSelectionMode.MultiRow)
        {
            if (args.ShiftKey && ActiveRange != null)
            {
                ActiveRange.EndRow = rowIndex;
                ActiveRange.StartCol = 0;
                ActiveRange.EndCol = visibleColumns.Count - 1;
            }
            else if (ctrlHeld)
            {
                // Ctrl+click in Row mode: toggle the clicked row range
                var existing = selectedRanges.FindIndex(r =>
                    r.IsCellInRange(rowIndex, 0));
                if (existing >= 0)
                    selectedRanges.RemoveAt(existing);
                else
                    selectedRanges.Add(new NxGridRange { StartRow = rowIndex, StartCol = 0, EndRow = rowIndex, EndCol = visibleColumns.Count - 1 });
            }
            else
            {
                selectedRanges = [new NxGridRange { StartRow = rowIndex, StartCol = 0, EndRow = rowIndex, EndCol = visibleColumns.Count - 1 }];
            }
            StateHasChanged();
            await RaiseSelectionChanged();

            if (!args.ShiftKey && !ctrlHeld && jsInterop != null)
            {
                clickDownRow = -1;
                clickDownCol = -1;
                var result = await jsInterop.DragSelect(rowIndex, colIndex, true, visibleColumns.Count - 1);
                if (result != null && result.EndRow != rowIndex)
                {
                    clickWasDragged = true;
                    ActiveRange!.EndRow = result.EndRow;
                    StateHasChanged();
                    await RaiseSelectionChanged();
                }
                else if (OnCellClicked.HasDelegate)
                    await OnCellClicked.InvokeAsync(new NxGridCellClickArgs<T> { Row = row, Column = column });
            }
            else
            {
                leftMouseDown = true;
            }
            return;
        }

        // Cell mode
        if (args.ShiftKey && ActiveRange != null)
        {
            ActiveRange.EndRow = rowIndex;
            ActiveRange.EndCol = colIndex;
        }
        else if (ctrlHeld)
        {
            // The press always anchors a new range, so a Ctrl+drag starts where the user pressed.
            // On a selected cell, a release without a drag turns it into a deselect (OnCellMouseUp).
            if (selectedRanges.Any(r => r.IsCellInRange(rowIndex, colIndex)))
                ctrlDeselectCell = (rowIndex, colIndex);
            selectedRanges.Add(new NxGridRange
            {
                StartRow = rowIndex,
                StartCol = colIndex,
                EndRow = rowIndex,
                EndCol = colIndex
            });
        }
        else
        {
            if (selectedRanges.Count > 1 ||
                rowIndex != ActiveRange?.StartRow || rowIndex != ActiveRange?.EndRow ||
                colIndex != ActiveRange?.StartCol || colIndex != ActiveRange?.EndCol)
            {
                selectedRanges = [new NxGridRange
                {
                    StartRow = rowIndex,
                    StartCol = colIndex,
                    EndRow = rowIndex,
                    EndCol = colIndex
                }];
            }
        }

        ExpandSelectionToSpans();
        StateHasChanged();
        await RaiseSelectionChanged();

        if (!args.ShiftKey && !ctrlHeld && jsInterop != null)
        {
            clickDownRow = -1;
            clickDownCol = -1;
            // A click on a covered cell selected its span; the drag starts from the span's anchor.
            var dragRow = ActiveRange?.StartRow ?? rowIndex;
            var dragCol = ActiveRange?.StartCol ?? colIndex;
            var result = await jsInterop.DragSelect(dragRow, dragCol, false, visibleColumns.Count - 1);
            if (result != null && (result.EndRow != dragRow || result.EndCol != dragCol))
            {
                clickWasDragged = true;
                ActiveRange!.EndRow = result.EndRow;
                ActiveRange.EndCol = result.EndCol;
                StateHasChanged();
                await RaiseSelectionChanged();
            }
            else if (OnCellClicked.HasDelegate)
            {
                var (clickRow, clickCol) = ResolveSpanAnchor(row, column);
                await OnCellClicked.InvokeAsync(new NxGridCellClickArgs<T> { Row = clickRow, Column = clickCol });
            }
        }
        else
        {
            leftMouseDown = true;
        }
    }

    /// <summary>
    /// Called by JavaScript when the grid container itself receives keyboard focus (Tab or
    /// Shift+Tab). Selects the top-left cell — the whole first row in the row-selection modes —
    /// and scrolls it into view, so the keyboard has something to act on. No-op when a selection
    /// already exists or when there is nothing to select. Focus that follows a mouse press, and
    /// focus the grid gives itself (e.g. after committing an edit), are filtered out on the JS side.
    /// </summary>
    [JSInvokable]
    public async Task OnGridTabFocus()
    {
        if (SelectionMode == NxGridSelectionMode.None) return;
        if (isEditing || selectedRanges.Count > 0) return;
        if (filteredData.Count == 0 || visibleColumns.Count == 0) return;

        selectedRanges = [IsRowSelectionMode
            ? new NxGridRange { StartRow = 0, StartCol = 0, EndRow = 0, EndCol = visibleColumns.Count - 1 }
            : new NxGridRange { StartRow = 0, StartCol = 0, EndRow = 0, EndCol = 0 }];
        StateHasChanged();
        await RaiseSelectionChanged();
        pendingScrollIntoView = (0, 0);
    }

    private async Task OnCellMouseEnter(MouseEventArgs args, T row, NxGridColumn<T> column)
    {
        // Only clear here — never set true. Only OnCellMouseDown starts a drag; an overlay
        // click that reveals a cell underneath must not trigger a spurious drag selection.
        if ((args.Buttons & MouseButtonsLeft) == 0)
        {
            leftMouseDown = false;
            isPickDragging = false;
        }

        // During a pick drag, update the current end cell and re-render for live visual feedback.
        if (isPickDragging)
        {
            var rowIndex = filteredData.IndexOf(row);
            var colIndex = visibleColumns.IndexOf(column);
            if (rowIndex >= 0 && colIndex >= 0)
            {
                pickCurrentEndRow = rowIndex;
                pickCurrentEndCol = colIndex;
                StateHasChanged();
            }
            return;
        }

        if (!leftMouseDown)
            StartCellTooltipTimer(args, row, column);
        else
            DismissTooltip();

        if (ActiveRange != null && leftMouseDown && SelectionMode != NxGridSelectionMode.None && SelectionMode != NxGridSelectionMode.SingleRow)
        {
            var rowIndex = filteredData.IndexOf(row);
            var colIndex = visibleColumns.IndexOf(column);

            if (rowIndex != clickDownRow || colIndex != clickDownCol)
                clickWasDragged = true;

            var newEndRow = rowIndex;
            var newEndCol = SelectionMode == NxGridSelectionMode.MultiRow ? visibleColumns.Count - 1 : colIndex;

            // Skip re-render when the drag endpoint hasn't changed (mouse still on the same cell)
            if (newEndRow == ActiveRange.EndRow && newEndCol == ActiveRange.EndCol) return;

            ActiveRange.EndRow = newEndRow;
            if (SelectionMode == NxGridSelectionMode.MultiRow)
            {
                ActiveRange.StartCol = 0;
                ActiveRange.EndCol = visibleColumns.Count - 1;
            }
            else
            {
                ActiveRange.EndCol = newEndCol;
            }

            StateHasChanged();

            await RaiseSelectionChanged();
        }
    }

    /// <summary>
    /// Clamps every selection range to the current <see cref="filteredData"/> and
    /// <see cref="visibleColumns"/> bounds, dropping any range that no longer overlaps them at all
    /// (e.g. the data was reloaded shorter, or columns were hidden, while a selection was held).
    /// Selection is best-effort state, not critical data, so this quietly clamps/discards stale
    /// indices rather than letting a downstream lookup throw. Returns true if anything changed.
    /// </summary>
    private bool SanitizeSelectionRanges()
    {
        if (selectedRanges.Count == 0) return false;

        var maxRow = filteredData.Count - 1;
        var maxCol = visibleColumns.Count - 1;

        // Nothing left to point at — drop the whole selection.
        if (maxRow < 0 || maxCol < 0)
        {
            selectedRanges = [];
            return true;
        }

        var changed = false;
        var kept = new List<NxGridRange>(selectedRanges.Count);
        foreach (var range in selectedRanges)
        {
            // A range that starts entirely past the current bounds no longer refers to anything
            // real; drop it rather than snapping it onto an unrelated row/column.
            if (Math.Min(range.StartRow, range.EndRow) > maxRow
                || Math.Min(range.StartCol, range.EndCol) > maxCol)
            {
                changed = true;
                continue;
            }

            var sr = Math.Clamp(range.StartRow, 0, maxRow);
            var er = Math.Clamp(range.EndRow, 0, maxRow);
            var sc = Math.Clamp(range.StartCol, 0, maxCol);
            var ec = Math.Clamp(range.EndCol, 0, maxCol);

            if (sr != range.StartRow || er != range.EndRow || sc != range.StartCol || ec != range.EndCol)
                changed = true;

            range.StartRow = sr;
            range.EndRow = er;
            range.StartCol = sc;
            range.EndCol = ec;
            kept.Add(range);
        }

        if (changed) selectedRanges = kept;
        return changed;
    }

    private async Task RaiseSelectionChanged()
    {
        if (IsDragFillActive)
            _fillHandleUpdatePending = true;

        // Selection is not life-or-death: if the data or columns changed out from under a held
        // selection, clamp/drop stale ranges here so we never index past the current lists.
        SanitizeSelectionRanges();
        ExpandSelectionToSpans();

        if (!OnSelectionChanged.HasDelegate && !SelectedItemsChanged.HasDelegate)
            return;

        var selectionArgs = new NxGridSelectionArgs<T> { Ranges = BuildSelectionRanges() };

        await OnSelectionChanged.InvokeAsync(selectionArgs);

        if (SelectedItemsChanged.HasDelegate)
        {
            var items = selectionArgs.Ranges.SelectMany(r => r.Items).Distinct().ToList();
            lastRaisedSelectedItems = items;
            await SelectedItemsChanged.InvokeAsync(items);
        }
    }

    // Resolves selectedRanges to rows and columns. Skips a range left out of bounds by a data or
    // column change that RaiseSelectionChanged has not sanitized yet, so SelectedRanges never throws.
    private List<NxGridSelectionRange<T>> BuildSelectionRanges()
    {
        var result = new List<NxGridSelectionRange<T>>(selectedRanges.Count);

        foreach (var range in selectedRanges)
        {
            var startRow = Math.Min(range.StartRow, range.EndRow);
            var endRow = Math.Max(range.StartRow, range.EndRow);
            var startCol = Math.Min(range.StartCol, range.EndCol);
            var endCol = Math.Max(range.StartCol, range.EndCol);
            if (startRow < 0 || startCol < 0 || endRow >= filteredData.Count || endCol >= visibleColumns.Count)
                continue;

            var selectionRange = new NxGridSelectionRange<T>();

            for (var i = startRow; i <= endRow; i++)
            {
                selectionRange.Items.Add(filteredData[i]);
            }

            for (var i = startCol; i <= endCol; i++)
            {
                selectionRange.Columns.Add(visibleColumns[i]);
            }

            selectionRange.StartRow = startRow;
            selectionRange.StartCol = startCol;
            selectionRange.EndRow = endRow;
            selectionRange.EndCol = endCol;

            result.Add(selectionRange);
        }

        return result;
    }

    // Ctrl+click on a selected cell: drops the range the press added, then replaces the range the
    // cell sits in with the up-to-four rectangles around it (rows above, below, cells left, right).
    // When that range was the active one, the piece holding its anchor stays active, anchored there.
    private void DeselectCell(int row, int col)
    {
        selectedRanges.RemoveAt(selectedRanges.Count - 1);
        var hitIdx = selectedRanges.FindLastIndex(r => r.IsCellInRange(row, col));
        if (hitIdx < 0) return;

        var hit = selectedRanges[hitIdx];
        var wasActive = hitIdx == selectedRanges.Count - 1;
        var top = Math.Min(hit.StartRow, hit.EndRow); var bottom = Math.Max(hit.StartRow, hit.EndRow);
        var left = Math.Min(hit.StartCol, hit.EndCol); var right = Math.Max(hit.StartCol, hit.EndCol);
        var pieces = new List<NxGridRange>();
        if (row > top)    pieces.Add(new NxGridRange { StartRow = top,     StartCol = left,    EndRow = row - 1, EndCol = right });
        if (row < bottom) pieces.Add(new NxGridRange { StartRow = row + 1, StartCol = left,    EndRow = bottom,  EndCol = right });
        if (col > left)   pieces.Add(new NxGridRange { StartRow = row,     StartCol = left,    EndRow = row,     EndCol = col - 1 });
        if (col < right)  pieces.Add(new NxGridRange { StartRow = row,     StartCol = col + 1, EndRow = row,     EndCol = right });

        var anchorPiece = wasActive ? pieces.FirstOrDefault(p => p.IsCellInRange(hit.StartRow, hit.StartCol)) : null;
        if (anchorPiece != null)
        {
            // Orient the piece so its Start corner is the old anchor, then make it the active range
            var pTop = Math.Min(anchorPiece.StartRow, anchorPiece.EndRow); var pBottom = Math.Max(anchorPiece.StartRow, anchorPiece.EndRow);
            var pLeft = Math.Min(anchorPiece.StartCol, anchorPiece.EndCol); var pRight = Math.Max(anchorPiece.StartCol, anchorPiece.EndCol);
            anchorPiece.StartRow = hit.StartRow; anchorPiece.EndRow = hit.StartRow == pTop ? pBottom : pTop;
            anchorPiece.StartCol = hit.StartCol; anchorPiece.EndCol = hit.StartCol == pLeft ? pRight : pLeft;
            pieces.Remove(anchorPiece);
            pieces.Add(anchorPiece);
        }

        selectedRanges.RemoveAt(hitIdx);
        selectedRanges.InsertRange(hitIdx, pieces);
    }

    private async Task OnCellMouseUp(T row, NxGridColumn<T> column)
    {
        if (isPickDragging)
        {
            isPickDragging = false;
            var endRow = filteredData.IndexOf(row);
            var endCol = visibleColumns.IndexOf(column);
            if (pickAnchorRow >= 0 && pickAnchorRow < filteredData.Count
                && pickAnchorCol >= 0 && pickAnchorCol < visibleColumns.Count
                && endRow >= 0 && endCol >= 0)
            {
                await RaisePick(pickAnchorRow, pickAnchorCol, endRow, endCol);
            }
            if (jsInterop != null) await jsInterop.FocusEditInput();
            clickDownRow = -1;
            clickDownCol = -1;
            return;
        }

        leftMouseDown = false;

        if (ctrlDeselectCell is { } deselect)
        {
            ctrlDeselectCell = null;
            if (!clickWasDragged)
            {
                DeselectCell(deselect.Row, deselect.Col);
                ExpandSelectionToSpans();
                await RaiseSelectionChanged();
            }
        }

        if (!clickWasDragged && OnCellClicked.HasDelegate && clickDownRow >= 0)
        {
            var rowIndex = filteredData.IndexOf(row);
            var colIndex = visibleColumns.IndexOf(column);
            if (rowIndex == clickDownRow && colIndex == clickDownCol)
            {
                var (clickRow, clickCol) = ResolveSpanAnchor(row, column);
                await OnCellClicked.InvokeAsync(new NxGridCellClickArgs<T> { Row = clickRow, Column = clickCol });
            }
        }

        clickDownRow = -1;
        clickDownCol = -1;
        StateHasChanged();
    }

    /// <summary>Whether the column menu's freeze / hide / manage / reset group has any entry.</summary>
    private bool HasMenuLayoutItems(NxGridColumn<T> column)
        => column.Freezable
           || column.Hideable
           || ActiveColumns.Any(c => c.Hideable && c.Visible)
           || ActiveColumns.Any(c => c.UserWidth != null);

    /// <summary>
    /// Whether the column menu would render anything for this column. When it would not, the
    /// header's menu button is not rendered and right-click does not open an empty popup.
    /// </summary>
    private bool HasMenuContent(NxGridColumn<T> column)
        => column.HasMenu
           && (column.CanSort
               || column.CanFilter
               || columns.Any(c => c.FilterState.Count > 0)
               || HasMenuLayoutItems(column));

    private void OnColumnButtonClick(NxGridColumn<T> column)
    {
        var index = visibleColumns.IndexOf(column);
        if (index == -1 || !HasMenuContent(column)) return;

        columnMenuItems = BuildContextMenuItems(NxGridContextMenuTarget.ColumnHeader, default, column);
        menuNeedsPositioning = true;
        openColumn = column;
        StateHasChanged();
    }

    private async Task OnColumnHeaderMouseDown(MouseEventArgs args, NxGridColumn<T> column)
    {
        if (isEditing) await CommitEdit();
        if (!HeaderClickSelects || isResizing || SelectionMode != NxGridSelectionMode.Cell) return;
        if (args.Button != MouseButtonLeft) return;

        var colIndex = visibleColumns.IndexOf(column);
        if (colIndex < 0) return;

        headerDragActive = true;
        rowNumberDragActive = false;

        int startCol, endCol;
        if (args.ShiftKey && headerAnchorCol.HasValue)
        {
            startCol = Math.Min(headerAnchorCol.Value, colIndex);
            endCol   = Math.Max(headerAnchorCol.Value, colIndex);
        }
        else
        {
            startCol = endCol = colIndex;
            headerAnchorCol = colIndex;
        }

        selectedRanges = [new NxGridRange { StartRow = 0, StartCol = startCol, EndRow = filteredData.Count - 1, EndCol = endCol }];
        StateHasChanged();
        await RaiseSelectionChanged();
    }

    private async Task OnColumnHeaderMouseEnter(MouseEventArgs args, NxGridColumn<T> column)
    {
        ShowHeaderTooltip(args, column);

        // Only clear here — never set true. A held button alone is not a header drag: the pointer
        // may be mid column-resize (or mid drag-fill / row drag) and just passing over the header.
        if ((args.Buttons & MouseButtonsLeft) != MouseButtonsLeft) headerDragActive = false;

        if (!headerDragActive) return;
        if (!HeaderClickSelects || SelectionMode != NxGridSelectionMode.Cell) return;
        if (!headerAnchorCol.HasValue) return;

        var colIndex = visibleColumns.IndexOf(column);
        if (colIndex < 0) return;

        selectedRanges = [new NxGridRange
        {
            StartRow = 0,
            StartCol = Math.Min(headerAnchorCol.Value, colIndex),
            EndRow   = filteredData.Count - 1,
            EndCol   = Math.Max(headerAnchorCol.Value, colIndex)
        }];
        StateHasChanged();
        await RaiseSelectionChanged();
    }

    private async Task OnRowNumberMouseDown(MouseEventArgs args, int rowIndex)
    {
        if (args.Button != MouseButtonLeft) return;
        if (SelectionMode == NxGridSelectionMode.None) return;

        rowNumberDragActive = true;
        headerDragActive = false;

        int startRow, endRow;
        if (args.ShiftKey && headerAnchorRow.HasValue && SelectionMode != NxGridSelectionMode.SingleRow)
        {
            startRow = Math.Min(headerAnchorRow.Value, rowIndex);
            endRow   = Math.Max(headerAnchorRow.Value, rowIndex);
        }
        else
        {
            startRow = endRow = rowIndex;
            headerAnchorRow = rowIndex;
        }

        selectedRanges = [new NxGridRange { StartRow = startRow, StartCol = 0, EndRow = endRow, EndCol = visibleColumns.Count - 1 }];
        StateHasChanged();
        await RaiseSelectionChanged();
    }

    private async Task OnRowNumberMouseEnter(MouseEventArgs args, int rowIndex)
    {
        // Only clear here — never set true; see OnColumnHeaderMouseEnter.
        if ((args.Buttons & MouseButtonsLeft) != MouseButtonsLeft) rowNumberDragActive = false;

        if (!rowNumberDragActive) return;
        if (SelectionMode == NxGridSelectionMode.None) return;
        if (SelectionMode == NxGridSelectionMode.SingleRow) return;
        if (!headerAnchorRow.HasValue) return;

        selectedRanges = [new NxGridRange
        {
            StartRow = Math.Min(headerAnchorRow.Value, rowIndex),
            StartCol = 0,
            EndRow   = Math.Max(headerAnchorRow.Value, rowIndex),
            EndCol   = visibleColumns.Count - 1
        }];
        StateHasChanged();
        await RaiseSelectionChanged();
    }

    private async Task OnCornerMouseDown(MouseEventArgs args)
    {
        if (!HeaderClickSelects || SelectionMode == NxGridSelectionMode.None) return;
        if (args.Button != MouseButtonLeft) return;
        EndHeaderGutterDrag();
        selectedRanges = [new NxGridRange { StartRow = 0, StartCol = 0, EndRow = filteredData.Count - 1, EndCol = visibleColumns.Count - 1 }];
        StateHasChanged();
        await RaiseSelectionChanged();
    }

    private void SyncSelectionFromItems(List<T>? items)
    {
        if (items == null || items.Count == 0)
        {
            selectedRanges = [];
            return;
        }

        var newRanges = new List<NxGridRange>();
        foreach (var item in items)
        {
            var rowIndex = filteredData.IndexOf(item);
            if (rowIndex < 0 && KeyProperty != null)
            {
                var key = KeyProperty(item);
                rowIndex = filteredData.FindIndex(r => Equals(KeyProperty(r), key));
            }
            if (rowIndex < 0) continue;
            newRanges.Add(new NxGridRange
            {
                StartRow = rowIndex,
                StartCol = 0,
                EndRow = rowIndex,
                EndCol = visibleColumns.Count > 0 ? visibleColumns.Count - 1 : 0
            });
        }
        selectedRanges = newRanges;
    }

    // Keys run from the range's StartRow (its anchor) toward EndRow; columns keep their direction.
    private readonly record struct CapturedRange(List<object?> Keys, bool Reversed, int StartCol, int EndCol);

    private List<CapturedRange> CaptureSelectedKeys(Func<T, object?> identity)
    {
        var captured = new List<CapturedRange>();
        foreach (var range in selectedRanges)
        {
            var step = range.EndRow >= range.StartRow ? 1 : -1;
            var keys = new List<object?>();
            for (var i = range.StartRow; i != range.EndRow + step; i += step)
            {
                if (i >= 0 && i < filteredData.Count)
                    keys.Add(identity(filteredData[i]));
            }
            if (keys.Count > 0)
                captured.Add(new CapturedRange(keys, step < 0, range.StartCol, range.EndCol));
        }
        return captured;
    }

    // Rebuilds each captured range from the rows that survived: rows still adjacent form one range,
    // with the anchor's piece last so the anchor stays in ActiveRange. See docs/behavior.md.
    // Returns false when at least one captured row is no longer in the filtered data.
    private bool RestoreSelectionByKeys(List<CapturedRange> captured, Func<T, object?> identity)
    {
        var indexOf = new Dictionary<object, int>();
        for (var i = 0; i < filteredData.Count; i++)
            if (identity(filteredData[i]) is { } key) indexOf.TryAdd(key, i);

        var allFound = true;
        var lastCol = Math.Max(0, visibleColumns.Count - 1);
        var newRanges = new List<NxGridRange>();
        foreach (var range in captured)
        {
            var rows = range.Keys
                .Select(k => k is not null && indexOf.TryGetValue(k, out var i) ? i : -1)
                .Where(i => i >= 0)
                .ToList();
            if (rows.Count < range.Keys.Count) allFound = false;
            if (rows.Count == 0) continue;
            var anchorRow = rows[0];
            rows.Sort();

            NxGridRange? anchorPiece = null;
            for (var r = 0; r < rows.Count; r++)
            {
                var top = rows[r];
                while (r + 1 < rows.Count && rows[r + 1] == rows[r] + 1) r++;
                var piece = new NxGridRange
                {
                    StartRow = range.Reversed ? rows[r] : top,
                    EndRow   = range.Reversed ? top : rows[r],
                    StartCol = IsRowSelectionMode ? 0 : Math.Min(range.StartCol, lastCol),
                    EndCol   = IsRowSelectionMode ? lastCol : Math.Min(range.EndCol, lastCol)
                };
                if (anchorRow >= top && anchorRow <= rows[r]) anchorPiece = piece;
                else newRanges.Add(piece);
            }
            newRanges.Add(anchorPiece!);
        }
        selectedRanges = newRanges;
        return allFound;
    }

    // Returns the range of column indices to resize. If the resized column is part of a full-row
    // column selection, returns all selected columns; otherwise just the single column.
    // Row selection modes cannot express a column selection, so a one-row grid with its row
    // selected (row 0..0, every column) must not read as "every column selected".
    private IEnumerable<int> GetEntireColumnSelection(int columnIndex)
    {
        var active = ActiveRange;
        if (!IsRowSelectionMode
            && active != null
            && active.StartRow == 0
            && active.EndRow == filteredData.Count - 1
            && columnIndex >= active.StartCol
            && columnIndex <= active.EndCol)
        {
            return Enumerable.Range(active.StartCol, active.EndCol - active.StartCol + 1);
        }
        return [columnIndex];
    }

    /// <summary>Called by JavaScript when a column or row grip drag starts. <see cref="OnColumnResizeEnd"/> / <see cref="OnRowResizeEnd"/> follow on release.</summary>
    [JSInvokable]
    public void OnResizeStart()
    {
        DismissTooltip();
        EndHeaderGutterDrag();
        isResizing = true;
    }

    /// <summary>Called by JavaScript when a column grip drag is released. <paramref name="allWidths"/> is <c>null</c> for a click without a drag.</summary>
    [JSInvokable]
    public async Task OnColumnResizeEnd(int dragId, int columnIndex, double[]? allWidths)
    {
        isResizing = false;
        if (allWidths == null || columnIndex < 0 || columnIndex >= visibleColumns.Count || columnIndex >= allWidths.Length)
        {
            if (dragId > 0 && jsInterop != null) await jsInterop.CleanupResizeStyle(dragId);
            return;
        }

        var newWidth = (int)allWidths[columnIndex];

        // Apply the new width to the dragged column (and any multi-selected columns),
        // clamping each to its own MinWidth/MaxWidth constraints
        var columnsToResize = GetEntireColumnSelection(columnIndex)
            .Where(i => visibleColumns[i].Resizable)
            .ToHashSet();
        foreach (var idx in columnsToResize)
        {
            var col = visibleColumns[idx];
            var w = newWidth;
            if (col.MinWidth.HasValue) w = Math.Max(w, col.MinWidth.Value);
            if (col.MaxWidth.HasValue) w = Math.Min(w, col.MaxWidth.Value);
            col.UserWidth = w;
            if (OnColumnResized.HasDelegate)
                await OnColumnResized.InvokeAsync(new NxGridColumnResizedArgs { ColumnIndex = idx, NewWidth = w });
        }

        // Freeze all other visible columns at their pre-drag rendered widths
        for (var i = 0; i < visibleColumns.Count && i < allWidths.Length; i++)
        {
            if (!columnsToResize.Contains(i))
                visibleColumns[i].UserWidth = (int)allWidths[i];
        }

        manualMode = true;
        pendingResizeCleanup = Math.Max(pendingResizeCleanup, dragId);
        _fillHandleUpdatePending = true;
        ComputeFrozenOffsets();
        renderToken++;
        StateHasChanged();
        await SaveStateAsync();
    }

    private async Task OnResizeGripDoubleClick(NxGridColumn<T> column)
    {
        if (jsInterop == null) return;
        var columnIndex = visibleColumns.IndexOf(column);
        if (columnIndex < 0) return;

        var columnsToResize = GetEntireColumnSelection(columnIndex)
            .Where(i => visibleColumns[i].Resizable && visibleColumns[i].AutoSizable)
            .ToList();
        if (columnsToResize.Count == 0) return;

        await EnsureCharWidthsAsync();
        if (_charWidths == null) return;

        // Snapshot current rendered widths so non-auto-sized columns keep their visual width
        // when manualMode turns on (same as what drag-resize does for unresized columns).
        var currentWidths = await jsInterop.GetColumnWidths();
        var columnsToResizeSet = columnsToResize.ToHashSet();
        for (var i = 0; i < visibleColumns.Count && i < currentWidths.Length; i++)
        {
            if (!columnsToResizeSet.Contains(i) && visibleColumns[i].UserWidth == null)
                visibleColumns[i].UserWidth = (int)currentWidths[i];
        }

        const int cellPadding = 20; // 6px left + 6px right padding + 1px right border + 7px buffer for font rendering variation
        const int headerFixedOverhead = 20; // 6px left + 6px right + 1px border + 7px buffer for font rendering variation
        const int menuButtonWidth = 28;     // 24px svg + 4px margin-left
        const int iconWidth = 20;           // 16px svg + 4px margin-left, per icon

        // A HeaderTemplate can hold anything, so its header is measured from the DOM rather than
        // estimated from the title. Skipped on a count mismatch: the header row is mid-render.
        var headerMinWidths = columnsToResize.Any(i => visibleColumns[i].HeaderTemplate != null)
            ? await jsInterop.GetHeaderMinWidths()
            : [];
        if (headerMinWidths.Length != visibleColumns.Count) headerMinWidths = [];

        foreach (var idx in columnsToResize)
        {
            var col = visibleColumns[idx];
            double maxDataWidth = 0;

            foreach (var row in filteredData)
            {
                var val = col.EffectiveGetter?.Invoke(row)?.ToString();
                var w = EstimateStringWidth(val, _charWidths!.Normal, _normalAvgWidth);
                if (w > maxDataWidth) maxDataWidth = w;
            }

            var dataNeeded = (int)Math.Ceiling(maxDataWidth) + cellPadding;
            int headerNeeded;
            if (col.HeaderTemplate != null && headerMinWidths.Length > 0)
            {
                // Measured cell width already includes padding, icons and the menu button.
                headerNeeded = (int)Math.Ceiling(headerMinWidths[idx]);
            }
            else
            {
                var headerTextWidth = EstimateStringWidth(col.EffectiveTitle, _charWidths!.Bold, _boldAvgWidth);
                var iconCount = (col.SortState != 0 ? 1 : 0) + (col.FilterState.Count > 0 ? 1 : 0);
                headerNeeded = (int)Math.Ceiling(headerTextWidth) + headerFixedOverhead
                             + (HasColumnMenu && col.HasMenu ? menuButtonWidth : 0) + iconCount * iconWidth;
            }
            var newWidth = Math.Max(dataNeeded, headerNeeded);

            if (col.MinWidth.HasValue) newWidth = Math.Max(newWidth, col.MinWidth.Value);
            if (col.MaxWidth.HasValue) newWidth = Math.Min(newWidth, col.MaxWidth.Value);

            col.UserWidth = newWidth;
            if (OnColumnResized.HasDelegate)
                await OnColumnResized.InvokeAsync(new NxGridColumnResizedArgs { ColumnIndex = idx, NewWidth = newWidth });
        }

        manualMode = true;
        _fillHandleUpdatePending = true;
        ComputeFrozenOffsets();
        renderToken++;
        StateHasChanged();
        await SaveStateAsync();
    }

    private async Task OnResetAllColumnWidthsClick()
    {
        openColumn = null;
        await ResetColumnWidths();
        pendingResizeCleanup = int.MaxValue;
        await SaveStateAsync();
    }

    private async Task EnsureCharWidthsAsync()
    {
        if (_charWidths != null) return;
        var result = await jsInterop!.MeasureCharWidths();
        if (result == null) return;
        _charWidths = result;
        _normalAvgWidth = ComputeAverageWidth(_charWidths.Normal);
        _boldAvgWidth   = ComputeAverageWidth(_charWidths.Bold);
    }

    private static double ComputeAverageWidth(Dictionary<string, double> widths)
    {
        const string sample = "abcdefghijklmnopqrstuvwxyz";
        double total = 0;
        var count = 0;
        foreach (var ch in sample)
        {
            if (widths.TryGetValue(ch.ToString(), out var w)) { total += w; count++; }
        }
        return count > 0 ? total / count : 8.0;
    }

    private static double EstimateStringWidth(string? s, Dictionary<string, double> widths, double avgWidth)
    {
        if (s is null or { Length: 0 }) return 0;
        // Widest line: cells render with white-space pre/pre-wrap, so each newline starts a new line.
        double max = 0, line = 0;
        foreach (var ch in s)
        {
            if (ch == '\n') { max = Math.Max(max, line); line = 0; continue; }
            if (ch == '\r') continue;
            line += widths.TryGetValue(ch.ToString(), out var w) ? w : avgWidth;
        }
        return Math.Max(max, line);
    }
}
