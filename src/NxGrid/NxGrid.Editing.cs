using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;

namespace NxGrid;

public partial class NxGrid<T>
{
    private const string KeyEscape     = "Escape";
    private const string KeyF2         = "F2";
    private const string KeyShiftEnter = "ShiftEnter";
    private const string KeyShiftTab   = "ShiftTab";

    // Set while StartEditing awaits OnEditing/OnUpdating; keys typed meanwhile are held (see DeferKey)
    private bool editStartInFlight;

    // raiseBlocked: false for programmatic opens (BeginEditAsync, new row), which stay silent
    private async Task StartEditing(int row, int col, string? initialChar, bool initiatedByF2 = false, bool raiseBlocked = true)
    {
        if (SelectionMode == NxGridSelectionMode.None) return;
        if (commitInFlight != null) return;   // no new editor until the host's OnUpdate returns
        if (editStartInFlight) return;   // the host is still deciding on the last one
        if (IsCoveredCell(row, col)) return;   // only a span's anchor opens an editor
        var column = visibleColumns[col];
        if (!OnUpdate.HasDelegate) return;

        var blockedReason = EditBlockedReason(filteredData[row], column);
        if (blockedReason != null)
        {
            if (raiseBlocked) await RaiseEditBlocked(filteredData[row], column, blockedReason.Value);
            return;
        }

        editStartInFlight = true;
        try
        {
            if (OnEditing.HasDelegate)
            {
                var editingArgs = new NxGridEditingArgs<T> { Row = filteredData[row], Column = column };
                await OnEditing.InvokeAsync(editingArgs);
                if (editingArgs.Cancel) { deferredKeys.Clear(); return; }   // they were typed into an editor that never opened
            }

            if (!await RaiseUpdating(NxGridUpdateKind.Edit, [filteredData[row]], [column])) { deferredKeys.Clear(); return; }
        }
        finally { editStartInFlight = false; }

        // Combo columns pre-populate the input with the display value so the inline filter
        // starts from the text the user sees. All other columns use the raw property value
        // so that formatted Display strings (e.g. "25 yrs") don't leak into the edit input.
        var getter = column.IsComboColumn ? column.EffectiveGetter : column.EffectiveValueGetter;
        var rawValue = getter != null ? getter(filteredData[row]) : null;
        string currentText;
        if (!string.IsNullOrEmpty(column.EffectiveFormat) && rawValue is IFormattable formattable)
        {
            currentText = formattable.ToString(column.EffectiveFormat, System.Globalization.CultureInfo.CurrentCulture);
        }
        else if (rawValue is DateTime dt)
        {
            var fmt = column.IsDatePickerColumn
                ? System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern
                : null;
            currentText = fmt != null ? dt.ToString(fmt) : dt.ToString();
        }
        else if (rawValue is TimeOnly to)
        {
            currentText = to.ToString("h:mm tt");
        }
        else
        {
            currentText = rawValue?.ToString() ?? "";
        }

        isEditing = true;
        editRow = row;
        editCol = col;
        editEnterMode = !initiatedByF2 && (initialChar != null || string.IsNullOrEmpty(currentText));
        // initialChar == null → F2/double-click mode (show existing value)
        // initialChar != null → typing mode (replace with first typed char)
        editValue = initialChar ?? currentText;

        if (OnEditValueChanged.HasDelegate)
            await OnEditValueChanged.InvokeAsync(new NxGridEditValueChangedArgs<T> { Row = filteredData[row], Column = column, Value = editValue });

        // Ensure the row is visible before the input renders
        _ = ScrollCellIntoView(row, col);

        StateHasChanged();

        if (visibleColumns[col].IsComboColumn)
        {
            LoadAllComboItems();
            RefreshComboFilteredOptions();
            if (initialChar != null)
            {
                comboHighlightIndex = DefaultComboHighlight();
                isComboOpen = true;
                comboNeedsPositioning = true;
            }
            else
            {
                comboHighlightIndex = -1;
                isComboOpen = false;
            }
        }
    }

    // Tracks the commit currently awaiting the host's OnUpdate handler. Blazor Server can
    // deliver a second commit trigger (e.g. CommitEditAsync racing a blur-triggered commit)
    // while the first is still awaiting; isEditing is still true at that point, so without
    // this guard OnUpdate would fire twice for the same edit.
    private Task? commitInFlight;

    private async Task CommitEdit(string? moveKey = null, bool refocusGrid = true)
    {
        if (commitInFlight != null)
        {
            await commitInFlight;
            return;
        }
        var commit = CommitEditCore(moveKey, refocusGrid);
        commitInFlight = commit;
        try { await commit; }
        finally { commitInFlight = null; }
    }

    private async Task CommitEditCore(string? moveKey, bool refocusGrid)
    {
        if (!isEditing) return;

        var row = editRow;
        var col = editCol;
        var column = visibleColumns[col];
        var rowData = filteredData[row];

        // For combo columns: resolve the display text in editValue to the underlying key/id
        // that will be passed to ParseAndBuildApply. We keep editValue as the display text
        // so the input continues to show the human-readable label throughout the await.
        string valueToCommit = editValue;
        if (column.IsComboColumn)
        {
            if (comboItemSelected)
            {
                valueToCommit = comboSelectedId ?? editValue;
            }
            else
            {
                var match = comboAllItems.FirstOrDefault(i =>
                    string.Equals(i.Text, editValue, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                    valueToCommit = match.Id ?? editValue;
                // An enum or bool list (no ComboBoxSource) also takes text that parses: a member name, a number, true, 0
                else if (!column.ComboBoxAllowCustom
                         && (column.ComboBoxSource != null || column.ParseAndBuildApply(editValue).apply == null))
                {
                    deferredKeys.Clear();   // the selection did not move, so keys typed for the next cell would land here
                    await CancelEdit();
                    return;
                }
            }
        }

        if (OnUpdate.HasDelegate)
        {
            var oldValue = column.EffectiveValueGetter?.Invoke(rowData);
            var (typedValue, applyAction) = column.ParseAndBuildApply(valueToCommit, oldValue);
            var update = new NxGridUpdateArgs<T>
            {
                Rows = [new NxGridRowChange<T>
                {
                    Row = rowData,
                    Changes = [new NxGridCellChange<T> { Column = column, OldValue = oldValue, NewValue = typedValue, ApplyAction = applyAction }]
                }]
            };
            if (CloseEditorBeforeUpdate)
            {
                // The cell shows its old value until the host applies the change
                await CloseCommittedEditor(row, col, moveKey, refocusGrid);
                await Task.Yield();   // send the closed editor to the browser before host code runs
                await OnUpdate.InvokeAsync(update);
                renderToken++;
                StateHasChanged();
                return;
            }
            await OnUpdate.InvokeAsync(update);
            renderToken++;   // the host may have changed other rows too
        }

        await CloseCommittedEditor(row, col, moveKey, refocusGrid);
    }

    private async Task CloseCommittedEditor(int row, int col, string? moveKey, bool refocusGrid)
    {
        ClearEditState();

        // Compute the post-commit selection before rendering so that editing-end
        // and selection-move land in a single render frame, preventing a flash
        // where the just-edited cell briefly shows as the selection anchor.
        int newRow = row, newCol = col;
        if (moveKey == KeyEnter)
        {
            newRow = Math.Clamp(StepOverSpan(row, col, 1, 0).Row, 0, filteredData.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = col, EndRow = newRow, EndCol = col }];
        }
        else if (moveKey == KeyShiftEnter)
        {
            newRow = Math.Clamp(StepOverSpan(row, col, -1, 0).Row, 0, filteredData.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = col, EndRow = newRow, EndCol = col }];
        }
        else if (moveKey == KeyTab)
        {
            newCol = StepOverSpan(row, col, 0, 1).Col;
            if (newCol >= visibleColumns.Count) { newCol = 0; newRow = NearestVisibleRow(Math.Clamp(row + 1, 0, filteredData.Count - 1), 1); }
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = newCol, EndRow = newRow, EndCol = newCol }];
        }
        else if (moveKey == KeyShiftTab)
        {
            newCol = StepOverSpan(row, col, 0, -1).Col;
            if (newCol < 0) { newCol = visibleColumns.Count - 1; newRow = row - 1; if (newRow < 0) newRow = filteredData.Count - 1; newRow = WrapToVisibleRow(newRow, -1); }
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = newCol, EndRow = newRow, EndCol = newCol }];
        }
        else if (moveKey == KeyArrowUp)
        {
            newRow = Math.Clamp(StepOverSpan(row, col, -1, 0).Row, 0, filteredData.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = col, EndRow = newRow, EndCol = col }];
        }
        else if (moveKey == KeyArrowDown)
        {
            newRow = Math.Clamp(StepOverSpan(row, col, 1, 0).Row, 0, filteredData.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = newRow, StartCol = col, EndRow = newRow, EndCol = col }];
        }
        else if (moveKey == KeyArrowLeft)
        {
            newCol = Math.Clamp(StepOverSpan(row, col, 0, -1).Col, 0, visibleColumns.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = row, StartCol = newCol, EndRow = row, EndCol = newCol }];
        }
        else if (moveKey == KeyArrowRight)
        {
            newCol = Math.Clamp(StepOverSpan(row, col, 0, 1).Col, 0, visibleColumns.Count - 1);
            selectedRanges = [new NxGridRange { StartRow = row, StartCol = newCol, EndRow = row, EndCol = newCol }];
        }

        ExpandSelectionToSpans();
        StateHasChanged();

        if (jsInterop != null && refocusGrid) await jsInterop.FocusGrid();

        if (moveKey != null)
        {
            await RaiseSelectionChanged();
            await ScrollCellIntoView(newRow, newCol);
        }
    }

    private async Task CancelEdit(bool refocusGrid = true)
    {
        if (!isEditing) return;
        var cancelledRow = filteredData[editRow];
        var cancelledCol = visibleColumns[editCol];
        ClearEditState();
        StateHasChanged();
        if (refocusGrid && jsInterop != null) await jsInterop.FocusGrid();
        if (OnEditCancelled.HasDelegate)
            await OnEditCancelled.InvokeAsync(new NxGridEditCancelledArgs<T> { Row = cancelledRow, Column = cancelledCol });
    }

    private void OnEditInputChange(ChangeEventArgs args)
    {
        if (commitInFlight != null) return;   // typed into the closing editor; its keydown was deferred for the next cell
        editValue = args.Value?.ToString() ?? "";
        pickIsLive = false;   // typing anchors the last pick; the next one starts a new reference

        if (OnEditValueChanged.HasDelegate && isEditing && editRow >= 0 && editRow < filteredData.Count && editCol >= 0 && editCol < visibleColumns.Count)
            _ = OnEditValueChanged.InvokeAsync(new NxGridEditValueChangedArgs<T> { Row = filteredData[editRow], Column = visibleColumns[editCol], Value = editValue });

        if (EditPickPredicate != null)
        {
            var newMode = IsEditPickMode;
            if (newMode != prevEditPickMode)
            {
                prevEditPickMode = newMode;
                if (jsInterop != null)
                    _ = newMode ? jsInterop.EnableEditPickMode() : jsInterop.DisableEditPickMode();
                StateHasChanged();
            }
        }

        if (isEditing && editCol >= 0 && visibleColumns[editCol].IsComboColumn)
        {
            RefreshComboFilteredOptions();
            comboHighlightIndex = DefaultComboHighlight();
            comboScrollPending = comboHighlightIndex >= 0;
            if (!isComboOpen)
            {
                isComboOpen = true;
                comboNeedsPositioning = true;
            }
            StateHasChanged();
        }
        else if (isEditing && editCol >= 0 && visibleColumns[editCol].IsMultiLineColumn)
        {
            // Re-render so the hidden height-anchor span in NxGridRow gets the updated value,
            // allowing the row to grow/shrink in real time as the user types.
            StateHasChanged();
        }
        else if (isEditing && editCol >= 0 && visibleColumns[editCol].IsColorPickerColumn && isColorPickerOpen)
        {
            SetColorPickerFromText(editValue);
            StateHasChanged();
        }
    }

    private async Task CommitEditToSelection()
    {
        if (!isEditing || selectedRanges.Count == 0) return;

        if (OnUpdate.HasDelegate)
        {
            var rowChanges = new Dictionary<int, List<NxGridCellChange<T>>>();
            var visitedCells = new HashSet<(int, int)>();

            foreach (var range in selectedRanges)
            {
                var minRow = Math.Min(range.StartRow, range.EndRow);
                var maxRow = Math.Max(range.StartRow, range.EndRow);
                var minCol = Math.Min(range.StartCol, range.EndCol);
                var maxCol = Math.Max(range.StartCol, range.EndCol);

                for (var r = minRow; r <= maxRow; r++)
                {
                    for (var c = minCol; c <= maxCol; c++)
                    {
                        if (!visitedCells.Add((r, c))) continue;
                        if (IsCoveredCell(r, c)) continue;
                        if (!IsColumnEditable(visibleColumns[c])) continue;
                        if (CellEditableGetter != null && !CellEditableGetter(filteredData[r], visibleColumns[c])) continue;
                        var oldValue = visibleColumns[c].EffectiveValueGetter?.Invoke(filteredData[r]);
                        var (typedValue, applyAction) = visibleColumns[c].ParseAndBuildApply(editValue, oldValue);
                        if (!rowChanges.TryGetValue(r, out var changes))
                        {
                            changes = [];
                            rowChanges[r] = changes;
                        }
                        changes.Add(new NxGridCellChange<T> { Column = visibleColumns[c], OldValue = oldValue, NewValue = typedValue, ApplyAction = applyAction });
                    }
                }
            }

            if (rowChanges.Count > 0)
            {
                // Refused: the editor stays open, so Enter can still commit just this cell
                if (!await RaiseUpdating(NxGridUpdateKind.Fill, rowChanges, i => filteredData[i])) return;
                var rowArgs = rowChanges
                    .OrderBy(kvp => kvp.Key)
                    .Select(kvp => new NxGridRowChange<T> { Row = filteredData[kvp.Key], Changes = kvp.Value })
                    .ToList();
                if (CloseEditorBeforeUpdate)
                {
                    ClearEditState();
                    renderToken++;
                    StateHasChanged();

                    // Set before the first await so no editor opens until OnUpdate returns
                    commitInFlight = FocusThenUpdate();
                    try { await commitInFlight; }
                    finally { commitInFlight = null; }
                    renderToken++;
                    StateHasChanged();
                    return;

                    async Task FocusThenUpdate()
                    {
                        if (jsInterop != null) await jsInterop.FocusGrid();
                        await Task.Yield();   // send the closed editor to the browser before host code runs
                        await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });
                    }
                }
                await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });
            }
        }

        ClearEditState();
        renderToken++;
        StateHasChanged();

        if (jsInterop != null) await jsInterop.FocusGrid();
    }

    private async Task HandleEditKeyDown(KeyboardEventArgs args)
    {
        var isComboColumn        = isEditing && editCol >= 0 && visibleColumns[editCol].IsComboColumn;
        var isMultiLineColumn    = isEditing && editCol >= 0 && visibleColumns[editCol].IsMultiLineColumn;
        var isDatePickerColumn   = isEditing && editCol >= 0 && visibleColumns[editCol].IsDatePickerColumn;
        var isColorPickerColumn  = isEditing && editCol >= 0 && visibleColumns[editCol].IsColorPickerColumn;

        switch (args.Key)
        {
            case KeyEnter:
                if (args.CtrlKey)
                {
                    if (isComboColumn && isComboOpen)
                        TrySelectComboByHighlightOrExactMatch();
                    await CommitEditToSelection();
                    break;
                }
                if (isDatePickerColumn && isDatePickerOpen)
                {
                    if (datePickerHighlightDate.HasValue)
                        await OnDatePickerDayMouseDown(datePickerHighlightDate.Value);
                    else
                        await CommitEdit(args.ShiftKey ? KeyShiftEnter : KeyEnter);
                    break;
                }
                if (isMultiLineColumn && args.ShiftKey)
                    break; // let the browser insert the newline; oninput updates editValue
                if (isComboColumn && isComboOpen)
                    TrySelectComboByHighlightOrExactMatch();
                if (!args.ShiftKey && IsNewRowEnterTrigger(editRow))
                {
                    await CommitThenRunNewRowAsync(NxGridNewRowTrigger.Enter, editCol);
                    break;
                }
                await CommitEdit(args.ShiftKey ? KeyShiftEnter : KeyEnter);
                break;

            case KeyTab:
                if (isComboColumn && isComboOpen)
                    TrySelectComboByHighlightOrExactMatch();
                if (!args.ShiftKey && IsNewRowTabTrigger(editRow, editCol))
                {
                    await CommitThenRunNewRowAsync(NxGridNewRowTrigger.Tab, editCol);
                    break;
                }
                await CommitEdit(args.ShiftKey ? KeyShiftTab : KeyTab);
                break;

            case KeyEscape:
                if (isColorPickerColumn && isColorPickerOpen)
                {
                    isColorPickerOpen = false;
                    StateHasChanged();
                }
                else if (isDatePickerColumn && isDatePickerOpen)
                {
                    isDatePickerOpen = false;
                    datePickerHighlightDate = null;
                    StateHasChanged();
                }
                else if (isComboColumn && isComboOpen)
                {
                    isComboOpen = false;
                    comboHighlightIndex = -1;
                    StateHasChanged();
                }
                else
                {
                    await CancelEdit();
                }
                break;

            case KeyArrowLeft:
                if (isDatePickerColumn && isDatePickerOpen)
                    NavigateCalendar(-1);
                else if (IsPointMode)
                    await MovePick(0, -1, args.ShiftKey);
                else if (editEnterMode)
                    await CommitEdit(KeyArrowLeft);
                break;

            case KeyArrowRight:
                if (isDatePickerColumn && isDatePickerOpen)
                    NavigateCalendar(1);
                else if (IsPointMode)
                    await MovePick(0, 1, args.ShiftKey);
                else if (editEnterMode)
                    await CommitEdit(KeyArrowRight);
                break;

            case KeyArrowDown:
                if (isColorPickerColumn && !isColorPickerOpen)
                {
                    SetColorPickerFromText(editValue);
                    isColorPickerOpen = true;
                    colorPickerCustomView = false;
                    colorPickerNeedsPositioning = true;
                    StateHasChanged();
                }
                else if (isDatePickerColumn && isDatePickerOpen)
                {
                    NavigateCalendar(7);
                }
                else if (isDatePickerColumn && !isDatePickerOpen)
                {
                    var parsed = TryParseEditDate();
                    datePickerViewDate = parsed?.Date ?? DateTime.Today;
                    datePickerHighlightDate = parsed?.Date ?? DateTime.Today;
                    isDatePickerOpen = true;
                    datePickerNeedsPositioning = true;
                    StateHasChanged();
                }
                else if (isComboColumn)
                {
                    if (!isComboOpen)
                    {
                        isComboOpen = true;
                        comboHighlightIndex = -1;
                        RefreshComboFilteredOptions();
                        comboNeedsPositioning = true;
                        StateHasChanged();
                    }
                    else
                    {
                        comboHighlightIndex = comboFilteredOptions.Count == 0
                            ? -1
                            : Math.Min(comboHighlightIndex + 1, comboFilteredOptions.Count - 1);
                        comboScrollPending = true;
                        StateHasChanged();
                    }
                }
                else if (IsPointMode)
                    await MovePick(1, 0, args.ShiftKey);
                else if (editEnterMode)
                    await CommitEdit(KeyArrowDown);
                break;

            case KeyArrowUp:
                if (isDatePickerColumn && isDatePickerOpen)
                    NavigateCalendar(-7);
                else if (isComboColumn && isComboOpen)
                {
                    // A free-text column can arrow back past the first option to the typed text
                    var floor = visibleColumns[editCol].ComboBoxAllowCustom ? -1 : 0;
                    comboHighlightIndex = Math.Max(comboHighlightIndex - 1, floor);
                    comboScrollPending = true;
                    StateHasChanged();
                }
                else if (IsPointMode)
                    await MovePick(-1, 0, args.ShiftKey);
                else if (editEnterMode)
                    await CommitEdit(KeyArrowUp);
                break;

            case KeyF2:
                // Excel's F2: flip between enter mode (arrows act on the grid) and edit mode (arrows move the caret)
                editEnterMode = !editEnterMode;
                pickIsLive = false;
                StateHasChanged();
                break;

            case KeyPageUp:
                if (isDatePickerColumn && isDatePickerOpen)
                {
                    datePickerViewDate = datePickerViewDate.AddMonths(-1);
                    if (datePickerHighlightDate.HasValue)
                        datePickerHighlightDate = datePickerHighlightDate.Value.AddMonths(-1);
                    StateHasChanged();
                }
                break;

            case KeyPageDown:
                if (isDatePickerColumn && isDatePickerOpen)
                {
                    datePickerViewDate = datePickerViewDate.AddMonths(1);
                    if (datePickerHighlightDate.HasValue)
                        datePickerHighlightDate = datePickerHighlightDate.Value.AddMonths(1);
                    StateHasChanged();
                }
                break;
        }
    }

    // Keyboard pointing: an arrow picks the cell one step from the edited cell, or moves the live
    // pick; Shift extends the live pick from its anchor. Picks are clamped to the grid.
    private async Task MovePick(int rowDelta, int colDelta, bool extend)
    {
        int anchorRow, anchorCol, endRow, endCol;
        if (pickIsLive && lastPickedRange is { } live)
        {
            anchorRow = live.StartRow;
            anchorCol = live.StartCol;
            if (extend)
            {
                endRow = live.EndRow + rowDelta;
                endCol = live.EndCol + colDelta;
            }
            else
            {
                anchorRow += rowDelta;
                anchorCol += colDelta;
                endRow = anchorRow;
                endCol = anchorCol;
            }
        }
        else
        {
            anchorRow = endRow = editRow + rowDelta;
            anchorCol = endCol = editCol + colDelta;
        }

        anchorRow = Math.Clamp(anchorRow, 0, filteredData.Count - 1);
        endRow    = Math.Clamp(endRow,    0, filteredData.Count - 1);
        anchorCol = Math.Clamp(anchorCol, 0, visibleColumns.Count - 1);
        endCol    = Math.Clamp(endCol,    0, visibleColumns.Count - 1);

        await RaisePick(anchorRow, anchorCol, endRow, endCol);
        _ = ScrollCellIntoView(endRow, endCol);
    }

    // Shared by mouse and keyboard picks: records the pick box and reports it, flagging whether it
    // supersedes a pick the user has not typed since.
    private async Task RaisePick(int anchorRow, int anchorCol, int endRow, int endCol)
    {
        lastPickedRange = new NxGridRange { StartRow = anchorRow, StartCol = anchorCol, EndRow = endRow, EndCol = endCol };
        if (OnCellPickedWhileEditing.HasDelegate)
            await OnCellPickedWhileEditing.InvokeAsync(new NxGridEditCellPickArgs<T>
            {
                StartRow         = filteredData[anchorRow],
                StartColumn      = visibleColumns[anchorCol],
                EndRow           = filteredData[endRow],
                EndColumn        = visibleColumns[endCol],
                ReplacesPrevious = pickIsLive
            });
        pickIsLive = true;
        StateHasChanged();
    }

    private void ClearEditState()
    {
        if (prevEditPickMode && jsInterop != null)
            _ = jsInterop.DisableEditPickMode();
        isPickDragging = false;
        lastPickedRange = null;
        pickAnchorRow = -1;
        pickAnchorCol = -1;
        pickCurrentEndRow = -1;
        pickCurrentEndCol = -1;
        isComboOpen = false;
        comboNeedsPositioning = false;
        comboScrollPending = false;
        comboHighlightIndex = -1;
        comboItemSelected = false;
        comboSelectedId = null;
        comboAllItems = [];
        comboFilteredOptions = [];
        comboOptionIndices = [];
        isDatePickerOpen = false;
        datePickerNeedsPositioning = false;
        datePickerHighlightDate = null;
        isColorPickerOpen = false;
        colorPickerNeedsPositioning = false;
        colorPickerNeedsGradientSetup = false;
        isEditing = false;
        editEnterMode = false;
        pickIsLive = false;
        editRow = -1;
        editCol = -1;
        prevEditPickMode = false;
        pendingEditCursorPos = null;
    }

    private void SelectComboOption(int index)
    {
        if (index < 0 || index >= comboFilteredOptions.Count) return;
        comboSelectedId = comboFilteredOptions[index].Id ?? "";
        editValue = comboFilteredOptions[index].Text ?? comboSelectedId;
        isComboOpen = false;
        comboHighlightIndex = -1;
        comboItemSelected = true;
    }

    private void TrySelectComboByHighlightOrExactMatch()
    {
        if (comboHighlightIndex >= 0)
        {
            SelectComboOption(comboHighlightIndex);
            return;
        }
        var exactIndex = comboFilteredOptions.FindIndex(
            o => string.Equals(o.Text, editValue, StringComparison.OrdinalIgnoreCase)
              || string.Equals(o.Id,   editValue, StringComparison.OrdinalIgnoreCase));
        if (exactIndex >= 0)
            SelectComboOption(exactIndex);
    }

    /// <summary>
    /// The option a freshly filtered dropdown highlights: an exact <c>Text</c>/<c>Id</c> match,
    /// otherwise the first match (none on a <c>ComboBoxAllowCustom</c> column, so Enter keeps the
    /// typed text). <c>-1</c> while the edit value is empty, where no option is
    /// implied — Enter on a cleared cell never commits an arbitrary option.
    /// </summary>
    private int DefaultComboHighlight()
    {
        if (string.IsNullOrEmpty(editValue) || comboFilteredOptions.Count == 0) return -1;
        var exactIndex = comboFilteredOptions.FindIndex(
            o => string.Equals(o.Text, editValue, StringComparison.OrdinalIgnoreCase)
              || string.Equals(o.Id,   editValue, StringComparison.OrdinalIgnoreCase));
        if (exactIndex >= 0) return exactIndex;
        return visibleColumns[editCol].ComboBoxAllowCustom ? -1 : 0;
    }

    private async Task OnComboItemMouseDown(int optionIndex)
    {
        SelectComboOption(optionIndex);
        await CommitEdit();
    }

    private async Task DeleteSelection()
    {
        if (selectedRanges.Count == 0) return;

        // Collect all (row, col) pairs across every range, deduplicated, grouped by row
        var rowChanges = new Dictionary<int, List<NxGridCellChange<T>>>();
        var visitedCells = new HashSet<(int, int)>();

        foreach (var range in selectedRanges)
        {
            var minRow = Math.Min(range.StartRow, range.EndRow);
            var maxRow = Math.Max(range.StartRow, range.EndRow);
            var minCol = Math.Min(range.StartCol, range.EndCol);
            var maxCol = Math.Max(range.StartCol, range.EndCol);

            for (var r = minRow; r <= maxRow; r++)
            {
                for (var c = minCol; c <= maxCol; c++)
                {
                    if (!visitedCells.Add((r, c))) continue;
                    AccumulateClear(rowChanges, r, c);
                }
            }
        }

        if (!await RaiseUpdating(NxGridUpdateKind.Clear, rowChanges, i => filteredData[i])) return;

        if (OnUpdate.HasDelegate && rowChanges.Count > 0)
        {
            var rowArgs = rowChanges
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => new NxGridRowChange<T> { Row = filteredData[kvp.Key], Changes = kvp.Value })
                .ToList();
            await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });
        }

        renderToken++;
        StateHasChanged();
    }

    // Ctrl+D: each column's cell in the row the range was started on, copied to the rest of the range; a one-row range copies the row above. See behavior.md#fill-down.
    private async Task FillDownSelection()
    {
        var rowChanges = new Dictionary<int, List<NxGridCellChange<T>>>();
        var visitedCells = new HashSet<(int, int)>();

        foreach (var range in selectedRanges)
        {
            var minRow = Math.Min(range.StartRow, range.EndRow);
            var maxRow = Math.Min(Math.Max(range.StartRow, range.EndRow), filteredData.Count - 1);
            var minCol = Math.Min(range.StartCol, range.EndCol);
            var maxCol = Math.Min(Math.Max(range.StartCol, range.EndCol), visibleColumns.Count - 1);
            var sourceRow = minRow == maxRow ? minRow - 1 : Math.Min(range.StartRow, maxRow);
            if (sourceRow < 0 || maxRow < minRow) continue;

            for (var c = minCol; c <= maxCol; c++)
            {
                var column = visibleColumns[c];
                if (!IsColumnEditable(column) || column.EffectiveCopyGetter is not { } getter) continue;
                if (IsCoveredCell(sourceRow, c)) continue;
                var text = getter(filteredData[sourceRow])?.ToString() ?? "";

                for (var r = minRow; r <= maxRow; r++)
                {
                    if (r == sourceRow || !visitedCells.Add((r, c))) continue;
                    if (IsCoveredCell(r, c)) continue;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[r], column)) continue;
                    var value = TransformPastedValue != null ? TransformPastedValue(text, r - sourceRow, 0) : text;
                    AccumulateChange(rowChanges, r, filteredData[r], c, value);
                }
            }
        }

        if (rowChanges.Count == 0) return;
        if (!await RaiseUpdating(NxGridUpdateKind.FillDown, rowChanges, i => filteredData[i])) return;

        var rowArgs = rowChanges
            .OrderBy(kvp => kvp.Key)
            .Select(kvp => new NxGridRowChange<T> { Row = filteredData[kvp.Key], Changes = kvp.Value })
            .ToList();
        await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });

        renderToken++;
        StateHasChanged();
    }

    // Resets one cell to its column default (Delete-key semantics); skips non-editable and covered cells.
    private void AccumulateClear(Dictionary<int, List<NxGridCellChange<T>>> rowChanges, int r, int c)
    {
        if (IsCoveredCell(r, c)) return;
        var column = visibleColumns[c];
        if (!IsColumnEditable(column)) return;
        if (CellEditableGetter != null && !CellEditableGetter(filteredData[r], column)) return;

        var oldValue = column.EffectiveValueGetter?.Invoke(filteredData[r]);
        var (typedDefault, applyDefault) = column.BuildEnumClear() ?? column.ParseAndBuildApply(GetColumnDefaultString(column));

        if (!rowChanges.TryGetValue(r, out var changes))
        {
            changes = [];
            rowChanges[r] = changes;
        }
        changes.Add(new NxGridCellChange<T> { Column = column, OldValue = oldValue, NewValue = typedDefault, ApplyAction = applyDefault });
    }

    private string? GetColumnDefaultString(NxGridColumn<T> column)
    {
        // A combo column has no valid "empty" option — returning null produces a no-op
        // for non-nullable properties, so DEL leaves the cell unchanged.
        if (column.IsComboColumn) return null;

        var getter = column.EffectiveValueGetter;
        if (getter == null) return null;

        // Sample the first non-null value to learn the underlying type
        object? sample = null;
        foreach (var row in filteredData)
        {
            sample = getter(row);
            if (sample != null) break;
        }
        if (sample == null) return null;

        var type = Nullable.GetUnderlyingType(sample.GetType()) ?? sample.GetType();
        if (IsNumericType(type)) return column.Nullable ? null : "0";
        if (type == typeof(string)) return "";
        return null;
    }

    private static bool IsNumericType(Type t) =>
        t == typeof(int)     || t == typeof(long)    || t == typeof(short) ||
        t == typeof(decimal) || t == typeof(double)  || t == typeof(float);

    private async Task PasteFromClipboard()
    {
        if (ActiveRange == null || jsInterop == null) return;

        var text = await jsInterop.GetClipboardText();
        if (string.IsNullOrEmpty(text)) return;

        // A pending cut is a move only while the clipboard still holds what the cut wrote; a copy
        // made elsewhere in between turns this back into an ordinary paste. Line endings are
        // normalized because some browsers hand back CRLF for the LF that was written.
        var isMove = cutRange != null && text.Replace("\r", "") == cutClipboardText?.Replace("\r", "");

        // Parse TSV: rows split by newline, cells split by tab
        var clipRows = text.TrimEnd('\n', '\r').Split('\n');
        var clipCols = clipRows[0].TrimEnd('\r').Split('\t');

        var (originRow, originCol) = SpanAnchorOf(
            Math.Min(ActiveRange.StartRow, ActiveRange.EndRow),
            Math.Min(ActiveRange.StartCol, ActiveRange.EndCol));
        var selEndRow  = Math.Max(ActiveRange.StartRow, ActiveRange.EndRow);
        var selEndCol  = Math.Max(ActiveRange.StartCol, ActiveRange.EndCol);

        // rowIndex → list of changes, preserving row order
        var rowChanges = new Dictionary<int, List<NxGridCellChange<T>>>();

        // Display index of each multi-cell target row, in clipboard order; -1 = skip. An appended
        // row the view hides is keyed past the end of the view, into hiddenAdded.
        List<int> targetRows = [];
        List<T> addedRows = [];
        List<T> hiddenAdded = [];
        var askedBeforeAppend = false;
        T RowAt(int key) => key < filteredData.Count ? filteredData[key] : hiddenAdded[key - filteredData.Count];

        if (clipRows.Length == 1 && clipCols.Length == 1)
        {
            // Single copied cell: fill every cell in the selection
            var singleValue = clipCols[0];
            for (var tr = originRow; tr <= selEndRow; tr++)
                for (var tc = originCol; tc <= selEndCol; tc++)
                {
                    if (tr >= filteredData.Count || tc >= visibleColumns.Count) continue;
                    if (IsCoveredCell(tr, tc)) continue;
                    if (!IsColumnEditable(visibleColumns[tc])) continue;
                    if (CellEditableGetter != null && !CellEditableGetter(filteredData[tr], visibleColumns[tc])) continue;
                    // A move keeps the content's meaning, so its offset is zero
                    var value = TransformPastedValue != null
                        ? TransformPastedValue(singleValue, isMove ? 0 : tr - copyOrigin.row, isMove ? 0 : tc - copyOrigin.col)
                        : singleValue;
                    AccumulateChange(rowChanges, tr, filteredData[tr], tc, value);
                }
        }
        else
        {
            // Multi-cell: paste starting at top-left of selection with a fixed delta
            var rowDelta = isMove ? 0 : originRow - copyOrigin.row;
            var colDelta = isMove ? 0 : originCol - copyOrigin.col;

            // A move relocates existing cells, so it never appends rows
            if (!isMove && PasteNewRowsEnabled && clipRows.Length > filteredData.Count - originRow)
            {
                // Asked before the append so a refused paste adds no rows; Rows can only list existing ones
                if (!await RaiseUpdating(NxGridUpdateKind.Paste,
                        filteredData.GetRange(originRow, filteredData.Count - originRow),
                        visibleColumns.Skip(originCol).Take(clipCols.Length).Where(IsColumnEditable).ToList()))
                    return;
                askedBeforeAppend = true;
                (targetRows, addedRows, hiddenAdded) = await AppendPasteRowsAsync(originRow, originCol, clipRows.Length);
            }
            else
                targetRows = Enumerable.Range(originRow, Math.Min(clipRows.Length, filteredData.Count - originRow)).ToList();

            for (var r = 0; r < clipRows.Length && r < targetRows.Count; r++)
            {
                var targetRow = targetRows[r];
                if (targetRow < 0) continue;
                var cells = clipRows[r].TrimEnd('\r').Split('\t');
                for (var c = 0; c < cells.Length; c++)
                {
                    var targetCol = originCol + c;
                    if (targetCol >= visibleColumns.Count) continue;
                    if (targetRow < filteredData.Count && IsCoveredCell(targetRow, targetCol)) continue;   // dropped, not written
                    if (!IsColumnEditable(visibleColumns[targetCol])) continue;
                    if (CellEditableGetter != null && !CellEditableGetter(RowAt(targetRow), visibleColumns[targetCol])) continue;
                    var value = TransformPastedValue != null
                        ? TransformPastedValue(cells[c], rowDelta, colDelta)
                        : cells[c];
                    AccumulateChange(rowChanges, targetRow, RowAt(targetRow), targetCol, value);
                }
            }
        }

        if (isMove)
        {
            // Clear each cut cell whose destination was actually written, in the same OnUpdate
            // batch. A source cell the paste overwrote (overlapping move) keeps the pasted value.
            var cutMinRow = cutRange!.StartRow;
            var cutMinCol = cutRange.StartCol;
            for (var sr = cutMinRow; sr <= cutRange.EndRow; sr++)
                for (var sc = cutMinCol; sc <= cutRange.EndCol && sc < visibleColumns.Count; sc++)
                {
                    if (!cutSourceRanges.Any(range => range.IsCellInRange(sr, sc))) continue;
                    if (!HasChange(rowChanges, sr - cutMinRow + originRow, sc - cutMinCol + originCol)) continue;
                    if (HasChange(rowChanges, sr, sc)) continue;
                    AccumulateClear(rowChanges, sr, sc);
                }
        }
        // Refused before ClearCutMark, so a refused cut-paste can still be pasted later
        if (!askedBeforeAppend && !await RaiseUpdating(isMove ? NxGridUpdateKind.Cut : NxGridUpdateKind.Paste, rowChanges, RowAt))
            return;
        ClearCutMark();   // any paste ends the pending cut, foreign content included

        if (OnUpdate.HasDelegate)
        {
            var rowArgs = rowChanges
                .OrderBy(kvp => kvp.Key)
                .Select(kvp => new NxGridRowChange<T> { Row = RowAt(kvp.Key), Changes = kvp.Value })
                .ToList();
            if (rowArgs.Count > 0)
                await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowArgs });
        }

        // A multi-cell paste selects the target rows that sit contiguously below the origin,
        // clamped to the grid. No scroll, unless rows were appended for it.
        if (targetRows is [>= 0 and var top, ..])
        {
            var run = 1;
            while (run < targetRows.Count && targetRows[run] == top + run && top + run < filteredData.Count) run++;
            await SelectIndexRange(top, originCol, top + run - 1,
                Math.Min(originCol + clipCols.Length - 1, visibleColumns.Count - 1));
            if (addedRows.Count > 0)
                pendingScrollIntoView = (ActiveRange!.EndRow, IsRowSelectionMode ? 0 : ActiveRange.EndCol);
        }

        if (OnPasted.HasDelegate)
            await OnPasted.InvokeAsync(new NxGridPastedArgs<T>
            {
                OriginRow       = originRow,
                OriginCol       = originCol,
                SelectionEndRow = selEndRow,
                SelectionEndCol = selEndCol,
                ClipboardRows   = clipRows.Length,
                ClipboardCols   = clipCols.Length,
                WasCut          = isMove,
                AddedRows       = addedRows
            });

        renderToken++;
        StateHasChanged();
    }

    /// <summary>Raises <see cref="OnUpdating"/>; <c>true</c> when the operation may go ahead.</summary>
    private async Task<bool> RaiseUpdating(NxGridUpdateKind kind, IReadOnlyList<T> rows, IReadOnlyList<NxGridColumn<T>> columns)
    {
        if (!OnUpdating.HasDelegate) return true;
        var args = new NxGridUpdatingArgs<T> { Kind = kind, Rows = rows, Columns = columns };
        await OnUpdating.InvokeAsync(args);
        return !args.Cancel;
    }

    // Bulk operations: the rows and columns of the changes already built. Nothing to change raises nothing.
    private Task<bool> RaiseUpdating(NxGridUpdateKind kind, Dictionary<int, List<NxGridCellChange<T>>> rowChanges, Func<int, T> rowAt)
    {
        if (!OnUpdating.HasDelegate || rowChanges.Count == 0) return Task.FromResult(true);
        return RaiseUpdating(kind,
            rowChanges.Keys.Order().Select(rowAt).ToList(),
            rowChanges.Values.SelectMany(l => l).Select(ch => ch.Column).Distinct().ToList());
    }

    private bool HasChange(Dictionary<int, List<NxGridCellChange<T>>> rowChanges, int rowIdx, int colIdx) =>
        colIdx < visibleColumns.Count
        && rowChanges.TryGetValue(rowIdx, out var list)
        && list.Any(ch => ch.Column == visibleColumns[colIdx]);

    private void AccumulateChange(Dictionary<int, List<NxGridCellChange<T>>> rowChanges, int rowIdx, T row, int colIdx, string? newValue)
    {
        if (!rowChanges.TryGetValue(rowIdx, out var list))
        {
            list = [];
            rowChanges[rowIdx] = list;
        }
        var column = visibleColumns[colIdx];
        if (column.EffectiveComboSource != null && newValue != null)
            newValue = column.EffectiveComboSource.ResolveId(row!, newValue);
        var oldValue = column.EffectiveValueGetter?.Invoke(row);
        var (typedValue, applyAction) = column.ParseAndBuildApply(newValue, oldValue);
        list.Add(new NxGridCellChange<T> { Column = column, OldValue = oldValue, NewValue = typedValue, ApplyAction = applyAction });
    }

    // Set while a checkbox toggle awaits the host; keys typed meanwhile are held (see DeferKey)
    private bool checkboxToggleInFlight;

    private async Task OnCheckboxToggleCell(int row, int col)
    {
        checkboxToggleInFlight = true;
        try { await ToggleCheckboxCell(row, col); }
        finally { checkboxToggleInFlight = false; }
    }

    private async Task ToggleCheckboxCell(int row, int col)
    {
        var column = visibleColumns[col];
        if (!OnUpdate.HasDelegate) return;

        var rowData = filteredData[row];

        var blockedReason = EditBlockedReason(rowData, column);
        if (blockedReason != null)
        {
            await RaiseEditBlocked(rowData, column, blockedReason.Value);
            return;
        }

        if (OnEditing.HasDelegate)
        {
            var editingArgs = new NxGridEditingArgs<T> { Row = rowData, Column = column };
            await OnEditing.InvokeAsync(editingArgs);
            if (editingArgs.Cancel) return;
        }

        var currentValue = column.EffectiveValueGetter?.Invoke(rowData);
        var newBool = !(currentValue is true);

        var rowChanges = BuildCheckboxChanges(row, col, newBool);
        if (rowChanges.Count > 0)
        {
            if (!await RaiseUpdating(NxGridUpdateKind.CheckBox,
                    rowChanges.Select(r => r.Row).ToList(),
                    rowChanges.SelectMany(r => r.Changes).Select(ch => ch.Column).Distinct().ToList()))
                return;
            await OnUpdate.InvokeAsync(new NxGridUpdateArgs<T> { Rows = rowChanges });
        }

        renderToken++;
        StateHasChanged();
    }

    private List<NxGridRowChange<T>> BuildCheckboxChanges(int triggerRow, int triggerCol, bool newBool)
    {
        int minRow, maxRow, minCol, maxCol;

        // Expand to the full selection only when the trigger cell is inside any selected range
        if (selectedRanges.Any(r => r.IsCellInRange(triggerRow, triggerCol)))
        {
            minRow = selectedRanges.Min(r => Math.Min(r.StartRow, r.EndRow));
            maxRow = selectedRanges.Max(r => Math.Max(r.StartRow, r.EndRow));
            minCol = selectedRanges.Min(r => Math.Min(r.StartCol, r.EndCol));
            maxCol = selectedRanges.Max(r => Math.Max(r.StartCol, r.EndCol));
        }
        else
        {
            minRow = maxRow = triggerRow;
            minCol = maxCol = triggerCol;
        }

        var rowArgs = new List<NxGridRowChange<T>>();
        for (var r = minRow; r <= maxRow; r++)
        {
            var changes = new List<NxGridCellChange<T>>();
            for (var c = minCol; c <= maxCol; c++)
            {
                var col = visibleColumns[c];
                if (!col.IsCheckboxColumn || !IsColumnEditable(col)) continue;
                if (IsCoveredCell(r, c)) continue;
                // Non-trigger cells are silently skipped when blocked (same as paste/delete bulk behavior)
                if ((r != triggerRow || c != triggerCol) &&
                    CellEditableGetter != null && !CellEditableGetter(filteredData[r], col))
                    continue;

                var oldVal = col.EffectiveValueGetter?.Invoke(filteredData[r]);
                var (typedValue, applyAction) = col.ParseAndBuildApply(newBool.ToString());
                changes.Add(new NxGridCellChange<T> { Column = col, OldValue = oldVal, NewValue = typedValue, ApplyAction = applyAction });
            }
            if (changes.Count > 0)
                rowArgs.Add(new NxGridRowChange<T> { Row = filteredData[r], Changes = changes });
        }
        return rowArgs;
    }

    private async Task OnCellDoubleClick(T row, NxGridColumn<T> column)
    {
        (row, column) = ResolveSpanAnchor(row, column);
        if (column.IsCheckboxColumn) return;
        // A read-only column's double-click goes to OnCellDoubleClicked when handled, else to OnEditBlocked
        if (!IsColumnEditable(column) && OnCellDoubleClicked.HasDelegate)
        {
            await OnCellDoubleClicked.InvokeAsync(new NxGridCellClickArgs<T> { Row = row, Column = column });
            return;
        }
        var rowIndex = filteredData.IndexOf(row);
        var colIndex = visibleColumns.IndexOf(column);
        await StartEditing(rowIndex, colIndex, initialChar: null);
    }

    private NxGridEditBlockedReason? EditBlockedReason(T row, NxGridColumn<T> column) =>
        !IsColumnEditable(column) ? NxGridEditBlockedReason.ColumnReadOnly
        : CellEditableGetter != null && !CellEditableGetter(row, column) ? NxGridEditBlockedReason.CellEditableGetter
        : null;

    private Task RaiseEditBlocked(T row, NxGridColumn<T> column, NxGridEditBlockedReason reason) =>
        OnEditBlocked.HasDelegate
            ? OnEditBlocked.InvokeAsync(new NxGridEditBlockedArgs<T> { Row = row, Column = column, Reason = reason })
            : Task.CompletedTask;
}
