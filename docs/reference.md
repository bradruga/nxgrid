# NxGrid — Public API Design

This document is the authoritative reference for NxGrid's public surface. It drives the README quick-start and is updated whenever the API changes.

---

## Quick-start

The absolute minimum — no column declarations, no explicit type parameter. Blazor infers `T` from `Data`:

```razor
@using NxGrid

<NxGrid Data="@people" />

@code {
    List<Person> people = [ /* ... */ ];
}
```

When no `<NxGridColumn>` children are present, the grid auto-generates columns from the public readable properties of `T`. Property names are split on PascalCase word boundaries (`FirstName` → `"First Name"`); `[Display(Name = "...")]` attributes are respected. Numeric types (`int`, `long`, `double`, `decimal`, etc.) get right alignment. Auto-columns support sort and filter out of the box.

Add columns when you need titles, widths, alignment, editing, combo-boxes, or templates:

```razor
<NxGrid T="Person" Data="@people" OnSelectionChanged="@OnSelectionChanged">
    <NxGridColumn Property="@(x => x.Name)"       Width="200" />
    <NxGridColumn Property="@(x => x.Department)"              />
    <NxGridColumn Property="@(x => x.Age)"        Alignment="NxGridColumnAlignment.Right" />
</NxGrid>

@code {
    List<Person> people = [ /* ... */ ];

    void OnSelectionChanged(NxGridSelectionArgs<Person> args)
    {
        var selected = args.Ranges.SelectMany(r => r.Items).Distinct().ToList();
    }
}
```

If writing that felt painful, the API is wrong. It doesn't.

`@bind-SelectedItems` is a shorter alternative for the common case of tracking which rows are selected:

```razor
<NxGrid T="Person" Data="@people" @bind-SelectedItems="selectedPeople">
    <NxGridColumn Property="@(x => x.Name)"       Width="200" />
    <NxGridColumn Property="@(x => x.Department)" />
</NxGrid>

@code {
    List<Person> people = [ /* ... */ ];
    List<Person> selectedPeople = [];
}
```

This is equivalent to `OnSelectionChanged="@(args => selectedPeople = args.Ranges.SelectMany(r => r.Items).Distinct().ToList())"`.

---

## `NxGrid<T>` parameters

### Data

| Parameter | Type | Default | Notes |
|---|---|---|---|
| `Data` | `List<T>` | required | Client-side data. Sorting and filtering operate on this list in place. |
| `KeyProperty` | `Func<T, object?>?` | — | Row identity function. When set, selection is preserved when `Data` is replaced by matching rows on key value instead of reference equality. Not needed for sort and filter — the selection follows its rows through those by reference. See [Selection stability (KeyProperty)](#selection-stability-keyproperty). |
| `RowHeight` | `int` | `28` | Row height in pixels. Passed to the virtualizer. |
| `RowHeightGetter` | `Func<T, int?>?` | — | Per-row height in pixels; return `null` for `RowHeight`. Values below 16 are raised to 16. Setting this turns virtualization off, as a `MultiLine` column does. Pair with `OnRowResized` for user-draggable rows. |

### Layout

| Parameter | Type | Default | Notes |
|---|---|---|---|
| `Class` | `string?` | — | Extra CSS class on the grid container. |
| `Style` | `string?` | — | Extra inline style on the grid container. |
| `ShowHeader` | `bool` | `true` | When `false`, the column header row is not rendered. Sort, filter, column resize, and `HasColumnMenu` are unavailable when the header is hidden. |
| `RowGutter` | `NxGridRowGutter` | `Blank` | Controls the leftmost gutter column. `Blank` — empty gutter (default). `Hidden` — gutter not rendered. `Numbers` — 1-based row numbers. `DragHandle` — drag handles for row reordering; requires `OnRowDrop`. The drag handle is suppressed (gutter goes blank) when an active sort or filter is applied. |
| `RowGutterTemplate` | `RenderFragment<T>?` | — | Renders each row's gutter content, receiving the row as `context`. Replaces the row number in `Numbers` mode and the empty cell in `Blank` mode; the cell itself, its row-select click, and the row-resize grip stay the grid's. Ignored for `Hidden` (no gutter) and `DragHandle` (grips own the cell). The header corner cell is unchanged. See [Row gutter](behavior.md#row-gutter). |
| `RowGutterWidth` | `int` | `32` | Width of the gutter column in pixels, applied to every mode except `Hidden`. Sets `--nx-grid-gutter-width` on the grid element and feeds the row `min-width` and frozen-column offsets. |
| `RowBanding` | `bool` | `true` | Alternates even/odd row background colors. |
| `HasColumnMenu` | `bool` | `true` | Shows the ▾ button in each column header for sort/filter. The button is omitted on a column whose menu would be empty — see [Column menu contents](#column-menu-contents). |
| `HeaderClickSelects` | `bool` | `false` | When true, clicking a column header selects the full column; clicking the row-number gutter selects the full row. |
| `Cursor` | `NxGridCursor` | `Default` | CSS cursor applied to body cells only (not column or row headers). `Default` → `default`, `Cell` → `cell`, `Pointer` → `pointer`. |
| `SelectionMode` | `NxGridSelectionMode` | `Cell` | `Cell` — rectangular cell-range selection (default). `MultiRow` — clicking any cell or using arrow keys selects the entire row; Shift extends to a contiguous row range; Ctrl adds independent ranges; left/right arrows are no-ops. `SingleRow` — clicking any cell or using arrow keys selects a single entire row; Shift and Ctrl are ignored (only one row at a time); left/right arrows are no-ops. `None` — no selection highlight or interaction; `OnSelectionChanged` never fires; `SelectRow()` is a no-op. `None` is incompatible with `Editable=true` — a warning is logged and editing is suppressed. |
| `AllowFocusCellMode` | `bool` | `true` | When `true` and `SelectionMode` is `Cell`, the right-click context menu shows a **Focus Cell** checkbox. When checked, all cells sharing the same row or column as the selection anchor receive the `--nx-grid-focus-cell-bg` background highlight (no selection border). The on/off state is stored in `localStorage` under the key `nx-grid-focus-cell` and shared across all NxGrid instances. |
| `ShowCopyWithHeaders` | `bool` | `true` | When `true`, the right-click context menu includes a **Copy with headers** item below **Copy**. Set to `false` to hide it — the plain **Copy** item and the `Ctrl+C` shortcut are unaffected. |
| `ShowCopyWithFormatting` | `bool` | `true` | When `true`, the right-click context menu includes a **Copy with formatting** item below **Copy with headers**. It writes the selection, with headers, as `text/plain` plus a `text/html` table carrying each cell's alignment and the colors and font from `CellStyle`, with `var()` resolved to literal colors. Set to `false` to hide it. See behavior.md, "Copy with formatting". |
| `ContextMenuTargets` | `NxGridContextMenuTarget` | `Cell` | Where `OnContextMenuShowing` is called from. Flags: add `ColumnHeader` and/or `RowGutter` (or use `All`) to put host items on the column menu and the row gutter. Headers and gutters never call the handler unless included here. |
| `StateKey` | `string?` | — | When set, the grid saves column widths (including manual-mode lock state), sort state, filter state, and per-column frozen and hidden state to `localStorage` under the key `nxgrid:{StateKey}` after every user change, and restores it on first render. Each grid instance on a page should use a unique key. Also renders as `data-state-key="..."` on the root element, useful as a Playwright locator (e.g. `page.Locator("[data-state-key='tickets']")`). |
| `PersistenceScope` | `NxGridPersistenceScope` | `All` | Controls which parts of the grid state are saved and restored when `StateKey` is set. Combine flags with `\|`: `NxGridPersistenceScope.Widths \| NxGridPersistenceScope.Sort`. Pre-built composites: `All` (default) and `Layout` (`Widths \| Frozen \| Hidden`). Has no effect when `StateKey` is not set. |
| `Virtualize` | `bool` | `true` | When `true` (default), rows are rendered with Blazor's `<Virtualize>` component so only the visible rows are in the DOM. Set to `false` to render all rows at once — useful for small grids where browser Ctrl+F search, accessibility tools, or print should see every row. Automatically overridden to `false` when any column has `MultiLine = true` or `RowHeightGetter` is set. |
| `EnableSelectionMath` | `bool` | `false` | When `true`, a status bar is rendered below the grid body (sticky, does not scroll vertically) showing **Sum**, **Avg**, and **Count** for the current selection. Non-numeric cells in the selection are excluded from Sum and Avg but included in Count. Sum and Avg are hidden when the selection contains no numeric cells. The bar disappears when there is no active selection. |
| `GroupBy` | `Func<T, object?>?` | — | When set, rows are grouped by the value of this function after filtering. Group order follows first-appearance in the filtered result. Sort operates within each group — it does not reorder groups. When `GroupBy` is set, virtualization is disabled regardless of the `Virtualize` parameter (same behavior as `MultiLine`). |
| `GroupHeaderTemplate` | `RenderFragment<NxGridGroupHeaderArgs<T>>?` | — | Custom markup for each group header row. When omitted, the header renders as `"{GroupValue} ({Count})"`. When this parameter is set alongside `ChildContent`, column declarations must be wrapped in explicit `<ChildContent>` tags (Blazor requirement for components with multiple named render fragments). |
| `GroupsCollapsible` | `bool` | `true` | When `true`, clicking a group header row collapses or expands that group. |
| `GroupCollapsedWhen` | `Func<object?, bool>?` | — | Called once per group at first render with the group's value. When `null`, all groups start expanded. Pass `_ => true` to start all groups collapsed, or a predicate for per-group control (e.g. `v => (DateTime)v! < DateTime.Today`). Has no effect when `GroupsCollapsible` is `false`. |


### Content

| Parameter | Type | Notes |
|---|---|---|
| `ChildContent` | `RenderFragment?` | Where `<NxGridColumn>` declarations go. When omitted, columns are auto-generated from `T`'s public readable properties (see [Auto-columns](#auto-columns)). |
| `EmptyTemplate` | `RenderFragment?` | Rendered centered in the grid body when `filteredData` is empty and `IsLoading` is `false`. Column headers remain visible. When not set the body is blank. |
| `LoadingTemplate` | `RenderFragment?` | Rendered when `IsLoading` is `true`. With no rows it fills the body; with rows present it is shown as an absolute-positioned overlay on top of the data (`pointer-events: none`). When not set the body is blank while loading. |
| `IsLoading` | `bool` | `false` | When `true`, suppresses `EmptyTemplate` and shows `LoadingTemplate` instead (if provided). With rows already present, rows stay visible and `LoadingTemplate` overlays them. Set this while your async data fetch is in-flight to prevent a premature empty-state flash. |
| `Overlays` | `RenderFragment?` | Rendered in an absolute-positioned, pointer-events-none layer above the grid. Useful for custom highlights. |

### Tooltips

| Parameter | Type | Notes |
|---|---|---|
| `CellTooltip` | `Func<T, NxGridColumn<T>, Task<object?>>?` | Called after a 500 ms hover delay on body cells. Return any value (string, model, etc.) to show a tooltip, or `null` to suppress. |
| `TooltipTemplate` | `RenderFragment<NxGridTooltipContext<T>>?` | Custom markup for body-cell tooltips. When set, `CellTooltip` still runs to load data and its result is available as `ctx.Data`. Return `null` from `CellTooltip` to suppress even when a template is set. |

### Events

| Parameter | Type | Notes |
|---|---|---|
| `OnSelectionChanged` | `EventCallback<NxGridSelectionArgs<T>>` | Fires on every selection change (mouse, keyboard, programmatic), and when a `Data` change or a filter drops a selected row. A sort that keeps the same rows selected does not fire it. See [Selection across sort and filter](behavior.md#selection-across-sort-and-filter). |
| `SelectedItems` | `List<T>?` | Two-way bindable list of the currently selected row objects (all ranges combined, deduplicated). Use `@bind-SelectedItems="@myList"` as a shorthand for `OnSelectionChanged`. `SelectedItemsChanged` fires in sync with `OnSelectionChanged`. Setting this from outside (e.g. `myList = []`) also updates the visual selection in the grid. |
| `OnKeyPressed` | `EventCallback<NxGridKeyPressedArgs>` | Fires for every key the grid receives while no cell editor is open, **before** the grid's own handling. Set `args.Handled = true` to claim the key and skip the built-in behaviour (e.g. to override Ctrl+A); leave it `false` and the grid handles the key as usual. Lets the host page react to custom hotkeys without losing focus. A handler may add or remove rows from `Data` in place — the grid re-runs its filter/sort pipeline after the callback. |
| `OnColumnResized` | `EventCallback<NxGridColumnResizedArgs>` | Fires when the user drags a resize grip **or double-clicks it to auto-size**. `args.ColumnIndex` and `args.NewWidth` (px). |
| `OnRowResized` | `EventCallback<NxGridRowResizedArgs<T>>` | Fires when the user drags a row's bottom edge in the gutter (`args.NewHeight` in px) or double-clicks it (`args.NewHeight = null`, back to default). Wiring this renders the grip; the gutter must be `Numbers` or `Blank`. When the row is inside a selection spanning every column, fires once per selected row. The grid stores nothing — keep the height and return it from `RowHeightGetter`. |
| `OnFilterChanged` | `EventCallback<NxGridFilterChangedArgs<T>>` | Fires after any column's filter state changes and `ApplyFilterAndSort` has run. `args.Column` is `null` when all filters are cleared at once (e.g. `ClearAllFilters()` or `ClearSavedState()`). Does not fire when `Data` is replaced externally. The selection is already reconciled when this runs — a selected row the filter hid has been dropped and `OnSelectionChanged` has fired. |
| `OnSortChanged` | `EventCallback<NxGridSortChangedArgs<T>>` | Fires after the sort column or direction changes and `ApplyFilterAndSort` has run. `args.Column` is `null` and `args.Direction` is `0` when sort is cleared. Does not fire when only filter state changes, or when state is restored from `localStorage` on first render. The selection has already followed its rows to their new positions when this runs. |
| `OnCellClicked` | `EventCallback<NxGridCellClickArgs<T>>` | Fires after a clean left-click on a body cell (mousedown and mouseup on the same cell, no drag-select). Fires for all cells regardless of editability. Does not fire on right-click, drag-select, header click, row-number gutter click, keyboard navigation, or `SelectRow()`. Fires after `OnSelectionChanged`. |
| `OnCellDoubleClicked` | `EventCallback<NxGridCellClickArgs<T>>` | Fires on double-click for columns that are not editable, in place of `OnEditBlocked`. `args.Row` and `args.Column`. |
| `OnContextMenuShowing` | `Action<NxGridContextMenuArgs<T>>?` | Called synchronously just before a context menu opens from a body cell — and, when `ContextMenuTargets` includes them, a column header or a row gutter cell. `args.Target` says which; `Row` is `null` for a header and `Column` is `null` for the gutter. Append `NxGridContextMenuItem` entries to the mutable `Items` list. **Cell:** custom items join the built-ins — **Cut** (only when `OnUpdate` is set), **Copy** (always), **Copy with headers** (unless `ShowCopyWithHeaders` is `false`), **Copy with formatting** (unless `ShowCopyWithFormatting` is `false`), **Paste** (only when the right-clicked cell is editable), **Focus Cell** checkbox (only when `SelectionMode` is `Cell` and `AllowFocusCellMode` is `true`). **Column header:** items are appended to the column menu, which the ▾ button and a header right-click both open; when that menu has nothing to show (or `HasColumnMenu` is `false`) a right-click opens a plain popup of the items instead. **Row gutter:** a right-click opens a plain popup of the items. Header and gutter menus have no built-in items and ignore `Section`; with no items added, nothing opens. |
| `OnContextMenuItemClicked` | `EventCallback<NxGridContextMenuItemArgs<T>>` | Fires when the user selects a custom context menu item. Receives the clicked `Item`, the `Target` the menu opened from, and the `Row` and `Column` that were right-clicked (`Row` is `null` for a header, `Column` for the gutter). A handler may add or remove rows from `Data` in place — the grid re-runs its filter/sort pipeline after the callback. |
| `OnRowDrop` | `EventCallback<NxGridRowDropArgs<T>>` | Fires after a successful row drag. The host must reorder `Data` in this handler. After the callback returns the grid calls `ApplyFilterAndSort()` and `StateHasChanged()` automatically. The active selection is cleared on drop. |
| `OnNewRow` | `EventCallback<NxGridNewRowArgs<T>>` | Fires when the user navigates forward off the last row — Tab in its last visible column (or Enter, when `NewRowTriggers` opts in). The host appends a row to `Data` in this handler. Any in-progress edit is committed (firing `OnUpdate`) first; after the callback completes the grid re-runs its filter/sort pipeline, moves the selection into the new row, and scrolls it into view. Requires `OnUpdate` and at least one editable visible column. See [New-row append](#new-row-append). |

### Styling

| Parameter | Type | Notes |
|---|---|---|
| `CellStyle` | `Func<T, NxGridColumn<T>, NxGridCellStyle?>?` | Return per-cell style overrides. Border properties are applied in CSS shorthand-then-specific order (`Border` first, then individual sides). The `Style` string is applied before border properties, so named properties win. Selection blending still applies to any `background-color` set in `Style`. |
| `CellSpanGetter` | `Func<T, NxGridColumn<T>, NxGridCellSpan?>?` | Merged cells. Return the `NxGridCellSpan` holding a cell — the same span for its anchor and every cell it covers — or `null`. A span draws as one box and selects, navigates, edits, pastes, fills and copies as one cell; covered cells are never written. Ignored in `MultiRow` / `SingleRow` and while `GroupBy` is set. The grid keeps no spans: call `ForceRerender()` after changing them. See [`NxGridCellSpan`](#nxgridcellspan) and behavior.md, "Cell spans". |

### Clipboard / editing

| Parameter | Type | Notes |
|---|---|---|
| `Editable` | `bool` | `false` | Default editability for all columns. Individual columns can override with their own `Editable` parameter. Has no effect without `OnUpdate`. |
| `CellEditableGetter` | `Func<T, NxGridColumn<T>, bool>?` | Grid-level per-cell editability guard. When supplied, cells where this returns `false` cannot enter edit mode regardless of column-level `Editable`. Evaluated after column editability. Direct edit attempts (F2, typing, double-click) on a blocked cell fire `OnEditBlocked` with `Reason = CellEditableGetter`; bulk operations (paste, delete, Ctrl+Enter, Ctrl+D) silently skip blocked cells. |
| `ShowReadOnlyStyling` | `bool` | `true` by default. Tints cells that cannot be edited — because their column isn't editable, or `CellEditableGetter` blocks them — with the `--nx-grid-readonly-bg` CSS variable, so users can tell which cells accept input without trial-and-error. Applied as a `background-image` overlay, so it composites naturally on top of row striping, custom `CellStyle` backgrounds are left alone (a cell's own background always takes precedence over the tint), and it blends correctly with the selection color when a readonly cell is selected. Skipped entirely when `OnUpdate` has no delegate, since no cell is editable then. |
| `OnEditing` | `EventCallback<NxGridEditingArgs<T>>` | Fires just before a cell enters edit mode (after all editability checks pass). Set `args.Cancel = true` to prevent the editor from opening. |
| `OnUpdating` | `EventCallback<NxGridUpdatingArgs<T>>` | Fires once before any operation that would raise `OnUpdate` — an editor opening, paste, cut-paste, Delete, Ctrl+Enter, Ctrl+D, drag-fill or checkbox toggle — with the operation's `Kind`, `Rows` and `Columns`. Awaited, so the host can take a lock or show a dialog; keys typed while an editor waits on it are replayed once it opens. `args.Cancel = true` stops the operation: no editor opens, no `OnUpdate` fires, and the selection and clipboard are left alone. Not raised when the operation would change nothing. See [OnUpdating](behavior.md#onupdating). |
| `OnEditBlocked` | `EventCallback<NxGridEditBlockedArgs<T>>` | Fires when a user directly tries to edit (typing, F2, double-click, checkbox click or Space) a cell in a read-only column or one blocked by `CellEditableGetter`. Receives `args.Row`, `args.Column` and `args.Reason` (`ColumnReadOnly` or `CellEditableGetter`). Fires once per keystroke when typing. Does **not** fire without `OnUpdate`, for `BeginEditAsync`, or for bulk operations (paste, delete, Ctrl+Enter, drag-fill) — those silently skip blocked cells. A double-click on a read-only column raises `OnCellDoubleClicked` instead when that has a handler. See [Editability](behavior.md#editability). |
| `OnEditValueChanged` | `EventCallback<NxGridEditValueChangedArgs<T>>` | Fires when the in-cell edit value changes — once when a cell first enters edit mode (initial value) and again on every subsequent keystroke. |
| `OnEditCancelled` | `EventCallback<NxGridEditCancelledArgs<T>>` | Fires when the user cancels an in-progress cell edit (e.g. Escape). |
| `EditPickPredicate` | `Func<string, bool>?` | When set, the grid enters edit-pick mode while editing whenever this returns `true` for the current edit value (e.g. `v => v.StartsWith("=")`). In that mode, clicking another cell fires `OnCellPickedWhileEditing` instead of committing the edit, mousedown on cells suppresses focus stealing, and in enter mode the arrow keys point at cells instead of committing (see [Edit-pick mode](behavior.md#edit-pick-mode-and-keyboard-pointing)). |
| `OnCellPickedWhileEditing` | `EventCallback<NxGridEditCellPickArgs<T>>` | Fires when the user clicks, click-drags, or arrows to a range while edit-pick mode is active. Args carry `StartRow`/`StartColumn`/`EndRow`/`EndColumn` (end equals start for a single cell) and `ReplacesPrevious`, `true` when the pick supersedes the one before it because nothing was typed in between — overwrite that reference rather than appending. Call `SetEditValue` from this handler to write the reference into the edit input. |
| `TransformPastedValue` | `Func<string, int, int, string>?` | `(rawValue, rowDelta, colDelta)` — lets the host rewrite pasted text before it is committed (e.g. formula adjustment). Both deltas are `0` when the paste completes a cut, since a move does not change what the content refers to. |
| `OnCopied` | `EventCallback<NxGridCopiedArgs<T>>` | Fires after the selection is written to the clipboard. `args` exposes `MinRow`, `MaxRow`, `MinCol`, `MaxCol` — the bounding box of the copied range. Use to capture side-channel data (e.g. cell styles) alongside the OS clipboard text. |
| `OnPasted` | `EventCallback<NxGridPastedArgs<T>>` | Fires after a paste completes (after `OnUpdate`). `args` exposes `OriginRow`/`OriginCol` (top-left of the paste destination), `SelectionEndRow`/`SelectionEndCol` (bottom-right of the active selection, for single-cell fill), and `ClipboardRows`/`ClipboardCols` (dimensions of the parsed clipboard), `WasCut` (`true` when the paste completed a cut and the grid cleared the source), and `AddedRows` (rows appended through `OnPasteNewRows`, empty otherwise). `SelectionEnd*` describe the selection at paste time; by the time `OnPasted` fires, a multi-cell paste has already selected the pasted block. Use alongside `OnCopied` to apply side-channel data (e.g. cell styles) to the paste destination. |
| `OnUpdate` | `EventCallback<NxGridUpdateArgs<T>>` | Fires after any edit — single-cell commit, paste, delete, Ctrl+Enter fill, Ctrl+D fill down, or drag-fill. `args.Rows` contains one `NxGridRowChange<T>` per affected row, each with the full list of cell changes. The host is responsible for applying changes to the model and persisting them. Required for editing to be enabled. |
| `CloseEditorBeforeUpdate` | `bool` | When `true`, a typed commit or Ctrl+Enter fill closes the editor, moves the selection and refocuses the grid *before* `OnUpdate` is awaited, so a confirm shown from `OnUpdate` isn't drawn over a live editor. The cell shows its old value until the handler applies the change, and no new editor opens until it returns; keys typed meanwhile are replayed then. `CommitEditAsync()` still completes only after `OnUpdate`. Default: `false`. See [Closing before OnUpdate](behavior.md#closing-before-onupdate). |
| `OnPasteNewRows` | `EventCallback<NxGridPasteNewRowsArgs<T>>` | Fires when a multi-row paste has more clipboard rows than exist from the paste origin down. The host appends `args.RowsNeeded` rows to `Data` and adds the same instances to `args.NewRows`; the grid pastes the overflow into them in clipboard order, in the same `OnUpdate` as the existing rows, then selects the block and scrolls its bottom into view. Adding fewer drops the rest; adding none refuses. Not raised for a single-value fill or a cut-paste. Requires `OnUpdate` and at least one editable visible column. See [Paste appends rows](#paste-appends-rows). |
| `NewRowTriggers` | `NxGridNewRowTrigger` | Which keystrokes fire `OnNewRow` from the last row. `Tab` (default), `Enter`, `Tab \| Enter`, or `None`. No effect without `OnNewRow`. See [New-row append](#new-row-append). |
| `EnableDragFill` | `bool` | `true` | Enables the fill handle — a small square at the bottom-right corner of the active selection. Drag it in any direction to fill adjacent editable cells. Auto-disabled when `SelectionMode` is `MultiRow`, `SingleRow`, or `None`. Only visible when exactly one selection range is active and `OnUpdate` is set. |

### Public properties

| Property | Type | Notes |
|---|---|---|
| `VisibleItems` | `IReadOnlyList<T>` | The grid's rows in display order — all column filters and the active sort already applied, and ordered by group when `GroupBy` is set. The same snapshot `OnFilterChanged`/`OnSortChanged` hand out, but readable at any time through a `@ref`. See [Reading the visible rows](#reading-the-visible-rows). |
| `VisibleColumns` | `IReadOnlyList<NxGridColumn<T>>` | The columns the grid renders, in display order: `Visible` and not hidden by the user. Index *i* is the column `StartCol`/`EndCol` and `GetColumnWidthsAsync()` refer to. See [Reading the columns and selection](#reading-the-columns-and-selection). |
| `SelectedRanges` | `IReadOnlyList<NxGridSelectionRange<T>>` | The current selection, built the same way as `OnSelectionChanged`'s `args.Ranges` (rows, columns and normalized indexes). Empty when nothing is selected. A new list on every read. |

### Public methods

```csharp
void  ForceRerender()                              // re-run filter/sort, reconcile the selection, and force a re-render after any external mutation of Data
void  Redraw()                                     // re-render every row and the footer without re-running filter/sort; rows stay where they are and VisibleItems is unchanged
Task  ScrollToEnd()                                // scroll to the last row; accounts for rows appended to Data in place
Task  ScrollToTop()                                // scroll to the first row; selection and horizontal scroll are left alone
Task  ScrollToRow(T row)                           // scroll the row into view by as little as needed; selection and horizontal scroll are left alone; rows resolve as in SelectRow; no-op when the row is filtered out
Task  SelectRow(T row)                             // programmatically select a row and scroll it into view; when KeyProperty is set, falls back to key-value match if reference is not found; re-pipes to find a row just added to Data
Task  SelectRows(IEnumerable<T> rows)              // replace the selection with these rows as whole-row ranges (adjacent rows merged), fire OnSelectionChanged once, scroll the topmost into view; rows resolve as in SelectRow; none found clears the selection
Task  SelectRowByKey(object? keyValue)             // select and scroll to the first row whose KeyProperty value equals keyValue; logs a warning and is a no-op when KeyProperty is not set or no match is found
Task  SelectCell(T row, NxGridColumn<T> column)    // select a single cell and scroll it into view; selects the whole row in the row-selection modes; no-op when the row is not in the filtered data or the column is hidden
Task  SelectRange(T startRow, NxGridColumn<T> startColumn, T endRow, NxGridColumn<T> endColumn)  // select the rectangle between two cells and scroll the end cell into view; rows resolve as in SelectCell; whole rows in the row-selection modes; focus is left where it is; no-op when either row is absent or either column is hidden
Task  BeginEditAsync(T row, NxGridColumn<T> col)   // open the inline editor on a specific cell, as if double-clicked; commits any other in-progress edit first; runs the full editability chain and no-ops silently when anything blocks it
Task  ClearAllFilters()                            // clear all column filters and re-apply sort; saves state when StateKey is set; fires OnFilterChanged; column widths/sort/frozen/hidden are preserved
Task  ClearSavedState()                            // remove the localStorage entry for StateKey and reset all columns to their declared defaults immediately
void  SetColumnHidden(string columnId, bool hidden) // show or hide a column programmatically; columnId matches Id ?? Title; no-op when hidden=false and column.Visible=false
void  ClearSelection()                              // clear the current selection; no-op when nothing is selected
void  SetEditValue(string value)                   // replace the active edit input's text; no-op when not editing. Use in an OnCellPickedWhileEditing handler
Task  CommitEditAsync()                            // commit any in-progress cell edit through the normal pipeline (math evaluation, parsing, OnUpdate) without moving the selection; no-op when not editing; if a commit is already in flight, awaits it instead of double-firing OnUpdate. Completes only after OnUpdate has finished — call it first in an external Save handler
Task  CancelEditAsync()                            // discard any in-progress cell edit as Escape does: OnUpdate never fires, OnEditCancelled does; focus is left where it is; no-op when not editing
Task  ResetColumnWidths()                          // clear all user-dragged widths, restoring every column to its declared Width parameter; also resets manualMode so flex columns resume auto-sizing; re-measures FitContent columns
Task  PrintAsync(string? title = null)             // open the print dialog; title renders as an <h1> above the table in the print output
Task  FitColumnsAsync()                            // re-measure and apply FitWidth for all columns whose effective FitContent is true; skips columns the user has manually resized
Task<double[]> GetColumnWidthsAsync()              // rendered width in px of each VisibleColumns entry, same order, measured from the header; [] before first render or with ShowHeader off
```

`PrintAsync` opens a modal dialog showing the current filtered/sorted data as a plain table with a live preview. The dialog offers two options:

- **Print everything** — all filtered/sorted rows, all visible columns.
- **Print selection** — the rows and columns intersected by the current selection (disabled when no selection exists).

Clicking **Print** triggers the browser print dialog. The output is isolated from the host app's CSS: only the title, date, and table are printed.

---

## Reading the visible rows

`VisibleItems` exposes the rows the grid is currently showing — filters applied, sort applied, in display order:

```razor
<NxGrid @ref="grid" T="Person" Data="@people">
    ...
</NxGrid>
<button @onclick="ExportVisible">Export what I see</button>

@code {
    NxGrid<Person>? grid;

    void ExportVisible()
    {
        var rows = grid!.VisibleItems;          // IReadOnlyList<Person>, filtered + sorted
        var csv  = string.Join("\n", rows.Select(p => $"{p.LastName},{p.Age}"));
        ...
    }
}
```

Use it for exports, print/report generation, totals, "select all visible" actions, or anything that needs the same rows and the same order the user is looking at. Before this property existed, the only access was `args.VisibleItems` on `OnFilterChanged` / `OnSortChanged`, which forced the host to cache a copy on every event.

Semantics:

| | |
|---|---|
| Filters | Applied, including filters on hidden columns (hidden columns still filter and sort). |
| Sort | Applied, including multi-column tiebreakers. |
| Grouping | When `GroupBy` is set, rows come back in group order, sorted within each group — the same order they render in. |
| Collapsed groups | **Included.** Collapsing a group only hides its rows visually; they remain part of the grid's row space (selection, copy, print). |
| Selection | Ignored. `VisibleItems` is the whole visible row set, not the selected subset — use `SelectedItems` for that. |
| Virtualization | Ignored. All matching rows are returned, not just the ones scrolled into view. |
| Empty grid | Returns an empty list, never `null`. |

The returned list is a read-only view over the grid's internal snapshot. That snapshot is replaced — never mutated — on the next filter, sort, or `Data` change, so hold it only for the duration of one operation, or call `ToList()` for a copy that survives:

```csharp
var frozen = grid.VisibleItems.ToList();
```

Adding or removing rows from the bound list in place does not update the snapshot either, until the grid next re-runs its pipeline (the next parameter set, one of the callbacks listed under [Mutating `Data` in place](behavior.md#mutating-data-in-place), or `ForceRerender()`). The snapshot is deliberately the grid's own list, not the host's — that is what keeps a shrinking list from producing stale-index errors mid-render — so read it after the grid has seen the change, not between the mutation and the next render.

Mutating `Data` elements in place does not re-run the filter or sort either. If a mutation could change which rows match or how they order, call `ForceRerender()` before reading:

```csharp
person.Department = "Sales";   // may no longer match the active Department filter
grid.ForceRerender();
var rows = grid.VisibleItems;  // now accurate
```

---

## Reading the columns and selection

`VisibleColumns`, `GetColumnWidthsAsync()` and `SelectedRanges` give a host what it needs to lay out its own print, PDF or export the way the grid looks on screen, without an `@ref` on every column or a cached copy of `OnSelectionChanged`:

```csharp
var columns = grid.VisibleColumns;                    // display order, hidden columns omitted
var widths  = await grid.GetColumnWidthsAsync();      // px, same order; [] before first render
var ranges  = grid.SelectedRanges;                    // same shape as OnSelectionChanged's args.Ranges
var rows    = ranges.Count > 0 ? ranges.SelectMany(r => r.Items).Distinct().ToList() : grid.VisibleItems;

for (var i = 0; i < columns.Count; i++)
{
    var width = widths.Length > 0 ? widths[i] : columns[i].UserWidth ?? columns[i].Width ?? 100;
    var text  = columns[i].EffectiveGetter?.Invoke(rows[0])?.ToString();  // what the cell shows
}
```

| | |
|---|---|
| `VisibleColumns` | Excludes columns with `Visible="false"` and columns hidden from the column menu or `SetColumnHidden`. Same order as the header. Replaced (never mutated) when the column layout changes — read it when you need it. |
| `GetColumnWidthsAsync()` | Measures the header cells, so flex, fit-content and dragged widths all come back as drawn. Returns `[]` before the first render, when `ShowHeader` is `false`, or if the header is mid-render (count doesn't match `VisibleColumns`). |
| `SelectedRanges` | In `MultiRow`/`SingleRow` modes each range spans every visible column, as the event's do. Hidden-column changes clear the selection, so `Columns` never names a hidden column. A range left out of bounds by a data change not yet reconciled is omitted. |

---

## `NxGridColumn<T>` parameters

Columns self-register with their parent grid on initialization and deregister on disposal. This means columns inside `@if` blocks or `@foreach` loops are fully supported — adding or removing a column at runtime takes effect immediately without any explicit grid refresh.

### Data binding

| Parameter | Type | Notes |
|---|---|---|
| `Property` | `Expression<Func<T, object?>>?` | Captures a member expression (e.g. `x => x.Age`). Used for display, sort/filter, and as the target for `change.Apply(row)`. When the member has a setter, `Apply` writes the correctly-parsed value back to the model. Get-only properties and computed expressions are fully supported for display, sort, and filter; `Apply` is a no-op for them, so set `Editable="false"` or apply the change in `OnUpdate`. A nested path (`x => x.Piece.ControlNumber`) is null-safe: when a link is `null` the cell is blank (even for a value type), sorts with the blanks, and `Apply` is a no-op. Title, `[Display]` and `[DisplayFormat]` come from the last member. |
| `Display` | `Func<T, object?>?` | Display value override. Takes priority over `Property` for rendering. Use when you need formatted output (e.g. `x => x.Age + " yrs"`). `Property` is still used for sort/filter when `Display` is set. Clipboard copy falls back to this when `CopyGetter` is not set. When not set and the property type is an enum, the grid automatically applies `[Display(Name)]` or `[Description]` attribute values for rendering (see [Enum display names](#enum-display-names)); a `bool` / `bool?` property renders `Yes` / `No` (see [Bool columns](behavior.md#bool-columns)). |
| `CopyGetter` | `Func<T, object?>?` | Override for the value placed on the clipboard during copy. Takes priority over `Display` and `Property` for copy only. Use when the rendered display value differs from what should be pasted (e.g. copy a raw formula string while displaying the evaluated result). |
| `SortValue` | `Func<T, object?>?` | Value to sort, filter and sum on (the selection status bar) instead of `Property`. Display, copy, editing and paste still use `Property`. Use when the edited text doesn't sort in its own order — e.g. `Property="@(x => x.LengthText)"` (feet and inches, whose setter parses) with `SortValue="@(x => x.Length)"` (inches), so `10'-6.25"` sorts before `10'-6.5"` and F2 opens on the text. The filter list groups by this value and labels each entry with the displayed text. See [Sort key](behavior.md#sorting). |
| `Editable` | `bool?` | Makes the column editable. When not set, falls back to the grid-level `Editable`. Requires `OnUpdate` on the grid. |

### Identity

| Parameter | Type | Notes |
|---|---|---|
| `Id` | `string?` | Stable identity used for state persistence. Falls back to `Title` when not set. Columns with neither `Id` nor `Title` are excluded from persistence. |

### Display

| Parameter | Type | Default | Notes |
|---|---|---|---|
| `Title` | `string?` | — | Column header text. When omitted, the header falls back to a `[Display(Name = "...")]` attribute on the property, then to the property name split on PascalCase word boundaries (e.g. `FirstName` → `"First Name"`). Explicit `Title` always wins. |
| `Width` | `int?` | — | Declared width in pixels. When set on a `Sizing="Fixed"` column, `FitContent="Auto"` automatically disables measurement and the column renders at exactly this width. When set on a `Sizing="Flex"` column, acts as the flex-basis / initial render placeholder while content measurement still runs. When `null` (default), the column auto-measures its content. Not a minimum — without `MinWidth`, the column can be dragged narrower. |
| `MinWidth` | `int?` | — | Hard floor in pixels. Enforced both in auto mode (CSS `min-width`) and during user drag. Active even after `UserWidth` is set. |
| `MaxWidth` | `int?` | — | Hard ceiling in pixels enforced during user drag-resize. Also applied as a CSS `max-width` in flex mode. Use `FlexMaxWidth` to cap automatic flex growth without restricting drag-resize. |
| `Alignment` | `NxGridColumnAlignment` | `Left` | `Left`, `Center`, or `Right`. |
| `Frozen` | `bool` | `false` | Pins the column using `position: sticky`. Columns are never reordered: a frozen column keeps its place in the column order and sticks there, so one frozen in the middle of the grid stays visible while the unfrozen columns before it scroll under it. Multiple frozen columns stack left-to-right in declaration order. Freezing a column at runtime (via the column menu) clears the active selection. |
| `Freezable` | `bool` | `true` | When `true`, the column menu shows a "Freeze column / Unfreeze column" toggle. Set to `false` to prevent the user from changing the frozen state. The user-toggled state is included in `StateKey` persistence. |
| `Hidden` | `bool` | `false` | Excludes the column from rendering. A hidden column still participates in sort and filter if it has a `Property` or `Display`, but it is never rendered and cannot be selected. Useful for including a field in sort/filter without showing it in the grid. |
| `Hideable` | `bool` | `true` | When `true`, the column menu shows a "Hide column" entry. A "Manage columns…" entry also appears (when at least one column is hideable) to let the user show hidden columns. Set to `false` to prevent the user from hiding a column. The user-toggled state is included in `StateKey` persistence. |
| `HasMenu` | `bool` | `true` | When `false`, the column shows no ▾ menu button and a right-click on its header opens no column menu. Host `ColumnHeader` items still open as a plain popup. Use it for narrow utility columns, such as a select-all checkbox or an action button. The grid-wide entries (Manage columns…, Clear All Filters, Reset all column widths) stay on the other columns. Sort, filter and hide are still governed by `Sortable`, `Filterable` and `Hideable`. |
| `Visible` | `bool` | `true` | Programmer-controlled gate that excludes the column from rendering entirely. When `false`, the column is not rendered, does not appear in the column chooser, and cannot be shown by the user. Unlike `Hidden`, this is not user-controllable and is never persisted — use it for authorization-based column visibility (e.g., show a column only to certain roles). A column with `Visible="false"` still participates in sort and filter if it has a `Property` or `Display`. |
| `Sortable` | `bool` | `true` | When `true`, clicking the header title cycles the sort and the column menu offers Sort Ascending / Sort Descending / Clear Sort. Set to `false` to make the column unsortable by the user — the header title loses its pointer cursor and the three sort entries are omitted from the column menu. A column with no `Property` or `Display` is unsortable regardless of this setting. A persisted sort for an unsortable column is ignored on restore. |
| `Resizable` | `bool` | `true` | When `true`, the column renders a resize grip on its right edge that can be dragged to resize and double-clicked to auto-size. Set to `false` to omit the grip entirely — the column cannot be drag-resized or auto-sized. A persisted width for a non-resizable column is ignored on restore. |
| `Filterable` | `bool` | `true` | When `true`, the column menu shows the filter panel (search box, value checklist, and "Clear Filter From"). Set to `false` to prevent the user from filtering this column — a `FilterState` set in code still applies, and the grid-wide "Clear All Filters" entry is unaffected. A column with no `Property` or `Display` is unfilterable regardless, since every row would group to a single "(Blanks)" entry. A persisted filter for an unfilterable column is ignored on restore. |
| `AutoSizable` | `bool` | `true` | When `true`, double-clicking the column's resize grip auto-sizes the column to fit its widest content across the current filtered dataset. Obeys `MinWidth`/`MaxWidth`. Set to `false` to disable double-click auto-size on a specific column — drag resize is unaffected. See [Column auto-sizing](#column-auto-sizing). |
| `FitContent` | `NxGridFitContent` | `Auto` | Controls automatic content measurement. `Auto` (default) — measurement is disabled when `Sizing="Fixed"` and `Width` is set (the declared width is the final answer); enabled in all other cases. `Always` — always measure regardless of `Sizing` or `Width`; `Width` serves as the initial render placeholder. `Never` — never measure; renders at `Width` (or 100 px when unset); with `Sizing="Flex"`, `Width` is the declared flex-basis. `FlexMinWidth`/`FlexMaxWidth` bound the measurement. Columns the user has manually resized are not re-measured. See [Column fit](#column-fit). |
| `Sizing` | `NxGridColumnSizing` | `Flex` | `Flex` (default) — the column participates in CSS flex layout; `Width` (or measured content width) is the flex-basis and proportional grow/shrink weight. `Fixed` — the column is pinned at an exact pixel width with no flex. When `Sizing="Fixed"` and `Width` is set, `FitContent="Auto"` automatically disables measurement. |
| `FlexMinWidth` | `int?` | — | Minimum width in pixels during automatic flex distribution. Only applies when `Sizing="Flex"` and the column has not been manually resized. Independent of `MinWidth`, which enforces the floor during drag-resize. When both are set the larger value applies. |
| `FlexMaxWidth` | `int?` | — | Maximum width in pixels during automatic flex distribution. Only applies when `Sizing="Flex"` and the column has not been manually resized. Also clamps the width computed by `FitContent`. Independent of `MaxWidth`, which enforces the ceiling during drag-resize. When both are set the smaller value applies. |
| `Template` | `RenderFragment<T>?` | — | Custom cell renderer. The cell container (padding, selection highlight) is still rendered by the grid; the template fills the inner content. `Alignment` is respected — `Center` and `Right` position the template content accordingly. When both `Template` and `CheckBox` are set, `Template` takes priority. |
| `CheckBox` | `bool` | `false` | Renders every body cell as a checkbox. `Property` must resolve to `bool` or `bool?`. When the column is not editable, the checkbox is disabled (read-only visual). When editable, clicking the checkbox or pressing Space on the focused cell toggles the value immediately and fires `OnUpdate` — no F2 or double-click required; typing a character does not open an editor. All editability guards (`CellEditableGetter`, `OnEditing`) apply; a blocked cell renders with reduced opacity and fires `OnEditBlocked` on click. Delete has no effect on `bool` columns; for `bool?` it clears to `null`. |
| `HeaderTemplate` | `RenderFragment?` | — | Custom markup rendered inside the column header cell instead of `Title`. Sort/filter icons and the menu button still appear. The resolved title (see `Title` fallback rules above) is still used as the `aria-label` and column menu label; state-persistence uses explicit `Title` only. Interactive elements inside the template (e.g. a checkbox) should include `@onmousedown:stopPropagation` (prevents column-range selection) and `@onclick:stopPropagation` (prevents opening the column menu). Multiline content — created with `<br />` or block-styled inline elements — is supported; the header row expands to fit the tallest cell. When any column in the grid has a `HeaderTemplate`, all header cells are bottom-aligned so single-line and multiline headers share a common baseline. |
| `HeaderTooltip` | `string?` | — | Static tooltip text shown immediately when hovering the column header. |
| `HeaderTooltipTemplate` | `RenderFragment?` | — | Custom tooltip markup for the column header. Takes priority over `HeaderTooltip`. |
| `FooterTemplate` | `RenderFragment<IReadOnlyList<T>>?` | — | Custom markup rendered in the footer cell for this column. Receives the current filtered dataset as `IReadOnlyList<T>`. A footer row appears when at least one visible column has a `FooterTemplate`; columns without one show an empty cell. The footer row is sticky at the bottom of the scroll area and uses the same column widths as the header. See [Footer row](#footer-row). |

### Editing

| Parameter | Type | Notes |
|---|---|---|
| `Nullable` | `bool` | When `true`, Delete clears the cell to `null` rather than `0`/`""`. Committing an emptied editor on a nullable value type (`int?`, `DateTime?`, …) also writes `null`. |
| `MathExpression` | `bool` | When `true` and the column is editable, the raw input string is evaluated as an arithmetic expression before being passed to `OnUpdate`. Supports `+`, `-`, `*`, `/`, parentheses, unary negation, and decimal literals. Whitespace is ignored. If evaluation fails (syntax error, division by zero, non-finite result), the raw string is passed unchanged — identical behavior to a column without `MathExpression`. Applies to typed commits, Ctrl+Enter fill, and paste (after `TransformPastedValue` runs). |
| `MultiLine` | `bool` | When `true`, the cell renders with `white-space: pre-wrap` so newlines and whitespace sequences are preserved. The inline editor is a `<textarea>` that grows with the content. **Shift+Enter** inserts a newline; Enter commits; Tab commits and moves right; Ctrl/⌘+Enter fills the selection. Silently ignored when `ComboBoxSource` is also set on the column. When any visible column has `MultiLine = true`, the grid disables row virtualization and uses `min-height` instead of a fixed row height so rows grow and shrink to fit their content. In this mode, all columns in the grid — including non-`MultiLine` ones — use a single-line `<textarea>` editor (fixed height, no wrapping) rather than a plain `<input>`, so text stays top-aligned regardless of row height. |
| `ComboBoxSource` | `NxGridComboSource?` | Turns the inline editor into a combo box. Use `NxGridComboSource.FixedList(source, id, text)` for a list that is the same every row — the column automatically resolves `Id`→`Text` for cell display, so no separate `Display` parameter is needed. Use `NxGridComboSource.FixedList(stringList)` when id and text are the same. Use `NxGridComboSource.VariableList((Row r) => …, id, text)` when the list depends on the row; type the lambda parameter so C# can infer the row type. The selected item's `Id` is committed via `Property`. An enum property gets a generated list of its members when this is not set, and a `bool` property a `Yes` / `No` list; see [Enum display names](#enum-display-names) and [Bool columns](behavior.md#bool-columns). |
| `ComboBoxItemTemplate` | `RenderFragment<NxGridComboItem>?` | Custom markup for each dropdown item. When set, replaces the plain `Text` string in the dropdown list. |
| `ComboBoxAllowCustom` | `bool` | When `true`, typed text that matches no option is committed as the raw value (through `OnUpdate`, as a paste would be) instead of being discarded. Partial matches are not auto-highlighted, and Up Arrow from the first option returns to the typed text. Text equal to an option's `Text` still commits that option's `Id`. Default: `false`. See [Free-text entry](behavior.md#free-text-entry). No effect on a column without a dropdown. |
| `ComboBoxMinWidth` | `int?` | Minimum width in pixels for the combo dropdown, independent of the column's own width — so a deliberately narrow column can still list long option text or a wide `ComboBoxItemTemplate`. The popup opens at `max(cell width, ComboBoxMinWidth)`, is still capped to the browser window, and still flips above the cell when there is no room below. Default: `150`. No effect without `ComboBoxSource`. |
| `ComboBoxVirtualizeThreshold` | `int` | Option count at which the dropdown renders through `<Virtualize>`, building only the rows in view — so open time no longer tracks option count and a 20,000-option list opens as fast as a five-option one. Set to `0` to always virtualize, or `int.MaxValue` to never. Default: `200`. A virtualized list scrolls by row index, so all of its rows are pinned to one uniform height (see `ComboBoxItemHeight`); when a `ComboBoxItemTemplate`'s rows must keep genuinely different heights, raise this above the option count so the list keeps rendering in full. No effect without `ComboBoxSource`. |
| `ComboBoxItemHeight` | `int?` | Uniform row height in pixels for a virtualized dropdown. When `null` the height is measured from the rendered rows the first time the dropdown opens, so a taller `ComboBoxItemTemplate` does not have to declare its height. A template whose rows differ in height (a subtitle on some items only) is pinned to the tallest measured row: shorter rows are padded, not clipped, and the measurement only ever grows. Set this explicitly to skip the measuring render, or to pin a height the measurement cannot discover — a tall variant that never appears in the measured batch. No effect on lists below `ComboBoxVirtualizeThreshold`, which are never virtualized. |
| `DatePicker` | `bool` | `false` | When `true` and the column is editable, the inline editor renders a free-text input alongside a calendar button that opens a month-view popup. The user can type a date directly or click a day to commit. `Property` should resolve to `DateTime` or `DateTime?`. |
| `Format` | `string?` | — | Standard or custom .NET format string (e.g. `"MM/dd/yyyy"`, `"#,0.00"`) applied to any property type that implements `IFormattable` — numbers as well as `DateTime`/`DateTime?` and `TimeOnly`/`TimeOnly?`. Governs cell display, editor pre-population on F2/double-click (so the input always starts from the same formatted text the cell shows), and — for `DateTime`/`TimeOnly` columns — the first parse attempt on commit. A `DateTime` format with no hour makes the column date-only: it then tries date shorthand (`0503`, `050327`, `wed 5/3`) before `TryParse`, never time shorthand, and commits no time of day. A format with an hour, or no format on a non-`DatePicker` column, falls back to `TryParse`, then time shorthand, then date shorthand. See [Date and time entry](behavior.md#date-and-time-entry). When not set, the property's `[DisplayFormat]` is used (see [DisplayFormat](#displayformat)). When `DatePicker="true"` and neither is set, the thread's current culture short-date pattern is used as a display fallback; other columns use the type's default `ToString()`. |

### Runtime state

| Property | Type | Notes |
|---|---|---|
| `UserHidden` | `bool?` | Set by the user at runtime via the column menu. `null` means the user has not overridden the declared `Hidden` value. Read `IsHidden` to get the effective visibility state. |
| `IsHidden` | `bool` | `UserHidden ?? Hidden` — the effective hidden state. Hidden columns are excluded from all rendering, selection, and index-based operations. |
| `PropertyName` | `string?` | The member `Property` binds to: `x => x.Weight` → `"Weight"`, `x => x.Piece.ControlNumber` → `"ControlNumber"`. `null` when `Property` is not set or is a computed expression. Compare it with `nameof(...)` to tell columns apart in `OnUpdate`, `CellEditable` and other callbacks without relying on `Title` or `Id`. |

---

## Selection model

Selection is one or more rectangular ranges. Hold **Ctrl** (⌘ on Mac) while clicking or dragging to add a new range without clearing existing ones; existing ranges remain highlighted. **Shift+click** or **Shift+Arrow** extends the most recent range. Any plain click or navigation key without Ctrl replaces all ranges with a single new one.

### Multi-range selection (Ctrl+click)

| Interaction | Effect |
|---|---|
| Ctrl/⌘ + click | Anchor a new range at the clicked cell; existing ranges are preserved |
| Ctrl/⌘ + drag | Extend the newly anchored range by dragging |
| Ctrl/⌘ + Shift + click | Extend the most recent range to the clicked cell (same as Shift+click, but other ranges are preserved) |

Ctrl+clicking a cell that is already selected deselects it: a single-cell range is removed, and a larger range is split into the rectangles around the cell. If the split range was the active one, the piece holding its anchor stays active and keeps that anchor. Ctrl+dragging from a selected cell still starts a new range.

Arrow keys, Tab, Enter, and Ctrl+A always collapse to a single range. Editing (F2, typing) also starts from the most recent range's anchor cell, with all other ranges cleared.

`args.Ranges` contains one `NxGridSelectionRange<T>` per range, in the order they were created. The last entry is the active (most recently anchored) range.

In `MultiRow` and `SingleRow` modes the range always spans all visible columns, so `StartCol = 0` and `EndCol = visibleColumns.Count - 1`. Use `args.Ranges[0].Items` to get the selected row objects — the `Columns` list will contain every visible column.

```csharp
public sealed class NxGridSelectionArgs<T>
{
    public List<NxGridSelectionRange<T>> Ranges { get; init; }
}

public class NxGridSelectionRange<T>
{
    public int StartRow { get; set; }
    public int EndRow   { get; set; }
    public int StartCol { get; set; }
    public int EndCol   { get; set; }

    public List<T>               Items   { get; set; }  // unique row objects in the range
    public List<NxGridColumn<T>> Columns { get; set; }  // column objects in the range
}
```

Typical patterns:

```csharp
// All selected rows across all ranges (regardless of which columns)
var rows = args.Ranges.SelectMany(r => r.Items).Distinct().ToList();

// The single selected row (single-row mode)
var row = args.Ranges.FirstOrDefault()?.Items.FirstOrDefault();

// Total count of ranges (> 1 when Ctrl+click multi-select is active)
var rangeCount = args.Ranges.Count;
```

---

## Selection stability (KeyProperty)

By default NxGrid identifies rows by object reference. When `Data` is replaced with a new list — the most common result of an API reload — the selection is lost even if the underlying records are identical.

`KeyProperty` solves this by specifying a function that extracts a stable identity value from each row:

```razor
<NxGrid T="ProjectDto" @ref="grid" Data="@projects"
        KeyProperty="@(x => x.ProjectId)"
        @bind-SelectedItems="selectedProjects">
    <NxGridColumn Property="@(x => x.ProjectNumber)" Width="100" />
    <NxGridColumn Property="@(x => x.ProjectName)"   Width="260" />
</NxGrid>

@code {
    NxGrid<ProjectDto>? grid;
    List<ProjectDto> projects = [];
    List<ProjectDto> selectedProjects = [];

    async Task OnSave()
    {
        await api.SaveAsync(selectedProjects.First());
        projects = await api.GetProjectsAsync();  // new list, new object references
        // Selection is automatically restored to the same project by key.
        // selectedProjects is updated to the new reference via @bind-SelectedItems.
    }
}
```

### Selection preservation on `Data` replacement

When `KeyProperty` is set and `Data` changes, the grid captures the key values of all currently selected rows before the swap, then restores the selection against the new list by matching on those values. Each range keeps its columns; see [Selection when data changes underneath it](behavior.md#selection-when-data-changes-underneath-it). Rows whose key is not found in the new data (deleted rows) are silently dropped from the selection. `OnSelectionChanged` and `SelectedItemsChanged` fire after restoration so the host's bound list is updated to the new references.

Without `KeyProperty`, behavior is unchanged: a new `Data` reference always leaves the selection pointing at whatever is now at the same row indices.

### Selection preservation across sort and filter

A sort or filter does not replace the row objects, so the selection follows its rows by reference whether or not `KeyProperty` is set: the same rows stay selected at their new positions, rows a filter hides are dropped, and `OnSelectionChanged` fires only when something was dropped. See [Selection across sort and filter](behavior.md#selection-across-sort-and-filter).

### `SelectRow(T row)` key fallback

When `KeyProperty` is set and `SelectRow(row)` cannot find the row by reference (the caller holds a pre-refresh reference), the grid falls back to key-value matching in the current filtered data. If a match is found it is selected and scrolled into view; otherwise the call is a no-op.

### Selecting a row that was just added

`SelectRow`, `SelectRows`, `SelectRowByKey`, `SelectCell`, and `BeginEditAsync` all resolve rows against the grid's filtered snapshot, which is rebuilt when the grid observes a `Data` change. If the lookup fails and `Data` has changed since the last pipeline run, they re-run the pipeline and look again rather than no-oping — so a host can add a row and place the cursor on it in one block:

```csharp
lines.Insert(index, newLine);
await grid!.SelectCell(newLine, itemColumn!);   // no StateHasChanged()/Task.Yield() needed
```

The selection moves exactly once, with no intermediate frame showing the previous selection over the new row set. A row that is genuinely not there — filtered out, or never added — is still a silent no-op.

### `SelectRows(IEnumerable<T> rows)`

Selects many rows at once, adjacent or not — for example, the rows behind an item clicked in a panel next to the grid. Unlike assigning `@bind-SelectedItems`, it scrolls to the selection and fires `OnSelectionChanged`.

```csharp
await grid!.SelectRows(pieces.Where(p => p.RunId == run.Id));
```

See [Selecting several rows](behavior.md#selecting-several-rows).

### `SelectRowByKey(object? keyValue)`

Selects the first row in the current filtered data whose `KeyProperty` value equals `keyValue`. Useful after creating a new row or navigating from a URL parameter where only the ID is known.

```csharp
// After creating a new row, select it by its new database ID
int newId = await api.CreateAsync(newProject);
projects = await api.GetProjectsAsync();
await grid!.SelectRowByKey(newId);
```

Keys are compared with `object.Equals`, so `int`, `Guid`, `string`, and any type with value equality work correctly. Calling `SelectRowByKey` without `KeyProperty` configured logs a warning and is a no-op.

### `@bind-SelectedItems` reconciliation

When `KeyProperty` is set and `Data` changes, `SelectedItemsChanged` fires with a rebuilt list using the new references. The host's bound list is automatically updated — no manual `SelectRow` call is needed.

When `KeyProperty` is set and `SelectedItems` is set externally with stale references (from before a reload), the grid falls back to key-value matching when syncing the visual selection.

### Key equality

Keys are compared with `object.Equals`. Duplicate key values in `Data` produce undefined behavior; the first match wins. Composite keys are not directly supported — expose a computed property (e.g. a value tuple with value equality, or a concatenated string) and point `KeyProperty` at that.

---

## Keyboard behaviour

| Key | Action |
|---|---|
| Arrow keys | Move selection one cell (navigation) / commit and move — when cell was empty at start of edit and editing was not started by F2 (editing) |
| Shift + Arrow | Extend selection |
| Ctrl/⌘ + Arrow | Jump to edge of data block (Excel-style) |
| Home / End | Jump to first/last column |
| Ctrl/⌘ + Home/End | Jump to first/last cell |
| Ctrl/⌘ + Click | Add a new selection range at the clicked cell (preserves existing ranges) |
| Ctrl/⌘ + Shift + Click | Extend the most recent range to the clicked cell (preserves other ranges) |
| Page Up / Down | Move by page height |
| Tab / Shift+Tab | Move right/left, wrapping rows |
| Tab (in the last visible column of the last row) | Commit, then fire `OnNewRow` and move into the appended row instead of wrapping to the first row — only when `OnNewRow` is registered (see [New-row append](#new-row-append)) |
| Enter | Move down one row (navigation) / commit edit and move down (editing) |
| Shift+Enter | Move up one row (navigation) / commit edit and move up (editing) |
| Shift+Enter (editing a `MultiLine` cell) | Insert a newline — does not commit |
| Ctrl/⌘+Enter | While editing: apply the current value to every editable cell in the selection |
| F2 | Edit cell in-place (shows existing value) |
| Printable char | Start editing, replacing value |
| Escape | Cancel edit; with no edit open, clear a pending cut mark |
| Ctrl/⌘+A | Select all cells |
| Ctrl/⌘+C | Copy selection as TSV |
| Ctrl/⌘+X | Cut selection: copies as TSV and marks the source; the next paste moves it (requires `OnUpdate`) |
| Ctrl/⌘+V | Paste TSV at selection origin; a multi-cell paste selects the pasted block |
| Delete | Clear selected cells |
| Ctrl/⌘+Delete | Not handled internally — forwarded to `OnKeyPressed` (bind a host action, e.g. delete row) |

Every key above reaches `OnKeyPressed` first; a handler that sets `args.Handled = true` replaces the built-in action for that press. See [How to override a built-in shortcut](howto.md#how-to-override-a-built-in-shortcut).

---

## Editing

A column is editable when `Editable` is set (column-level or via the grid-level `Editable`) and the grid has an `OnUpdate` handler. The grid enters edit mode on F2, double-click, or any printable keystroke.

Set `Editable="true"` on the grid (all columns editable) or on individual columns (column-level override), and subscribe to `OnUpdate`. The grid enters edit mode on F2, double-click, or any printable keystroke. `OnUpdate` fires once per operation — single-cell commit, paste, or delete — with all affected rows grouped by row. The host applies changes to the model and persists them.

### New-row append

`OnNewRow` turns Tab at the end of the last row into "give me a fresh line", so a line-item grid can be filled in without ever reaching for the mouse: type → Tab → Tab → a new row appears, cursor already in it.

```razor
<NxGrid T="LineItem" Data="@lines" Editable="true" OnUpdate="@HandleUpdate" OnNewRow="@HandleNewRow">
    <NxGridColumn Property="@(x => x.Description)" />
    <NxGridColumn Property="@(x => x.Quantity)" />
    <NxGridColumn Property="@(x => x.UnitPrice)" />
    <NxGridColumn Property="@(x => x.Amount)" Editable="false" />
</NxGrid>

@code {
    async Task HandleNewRow(NxGridNewRowArgs<LineItem> args)
    {
        var line = new LineItem();
        lines.Add(line);
        await SaveDraftAsync();
    }
}
```

**The trigger cell.** The **last visible column of the last row** — `Amount` above — editable or not. Hidden columns don't count, so hiding the trailing column moves the trigger to whatever becomes last.

That is the only cell where Tab changes meaning, and the only behavior it replaces is the wrap from the last row back to the first. Tab in the last column of any other row still wraps to the next row, and Tab everywhere else still moves right, so every cell stays reachable.

**Sequence.** On the trigger keystroke the grid:

1. commits any in-progress edit through the normal pipeline (math evaluation, parsing, `OnUpdate`), so the host sees committed data;
2. awaits `OnNewRow`;
3. re-runs `ApplyFilterAndSort()`;
4. moves the selection into the target row and returns keyboard focus to the grid.

**Landing cell.** The target row is `args.FocusRow` when the handler sets one, otherwise whatever row is last in the filtered data — set `FocusRow` explicitly when a sort is active and the appended row does not sort to the end. The target column is `args.FocusColumn` when set; otherwise it follows the keystroke — a **Tab** trigger starts at the first editable visible column, since Tab wrapped to a new line, while an **Enter** trigger stays in the column the user was already in, since Enter moved straight down. Set `args.BeginEdit = true` to open the editor on that cell; by default the cell is only selected and the user's next printable keystroke starts the edit.

**Enter as a second trigger.** `NewRowTriggers` defaults to `NxGridNewRowTrigger.Tab`. Set `NewRowTriggers="NxGridNewRowTrigger.Tab | NxGridNewRowTrigger.Enter"` to also append on Enter. Enter fires from **any** column on the last row (it navigates vertically, so there is no trigger column), replacing the usual clamp-at-last-row behavior, and the cursor lands in the same column on the new row — so Enter reads as "one more line of this column" the way it does everywhere else in the grid.

**Conditions.** The trigger cell does not itself have to be editable — a computed trailing column is a perfectly good place to Tab out of. But the feature is inert unless `OnNewRow` is registered, `OnUpdate` is registered, and at least one visible column is editable. Shift+Tab and Shift+Enter never trigger it. A held Tab appends at most one row per completed sequence — a repeat that arrives while an append is in flight is dropped. If the handler appends nothing (e.g. validation refused), the grid leaves the selection where it is and does not throw. An empty grid has no last row, so nothing fires — seed the first row from a toolbar button or context menu.

**Row-selection modes.** In `MultiRow` / `SingleRow` there is no column cursor, so Tab from any column on the last row triggers the append and the whole new row is selected. `BeginEdit` is ignored.

### Paste appends rows

`OnPasteNewRows` lets a multi-row paste that runs past the last row land in full. Without it the overflow is skipped, as always.

```razor
<NxGrid T="LineItem" Data="@lines" Editable="true" OnUpdate="@HandleUpdate"
        OnNewRow="@HandleNewRow" OnPasteNewRows="@HandlePasteNewRows">
    ...
</NxGrid>

@code {
    void HandlePasteNewRows(NxGridPasteNewRowsArgs<LineItem> args)
    {
        for (var i = 0; i < args.RowsNeeded; i++)
        {
            var line = new LineItem();
            lines.Add(line);
            args.NewRows.Add(line);
        }
    }
}
```

The grid awaits the handler, re-runs `ApplyFilterAndSort()`, and writes the remaining clipboard rows into `args.NewRows` in order — by instance, so it does not matter where a sort puts them or whether a filter hides them. New rows go through the same per-cell checks as existing ones (read-only columns stay blank), and every written cell arrives in **one** `OnUpdate`. `OnPasted` then reports the rows in `AddedRows`. Rows past `RowsNeeded` in `NewRows` stay blank.

Not raised for a single-value fill, a cut-paste (a move only relocates existing cells), or when the handler is already running.

### Multi-line editing

Set `MultiLine="true"` on a column to enable newline-preserving text editing. In view mode, cell content renders with `white-space: pre-wrap` so embedded newlines and leading/trailing whitespace are visible exactly as stored. In edit mode, the cell shows a `<textarea>` that grows with the content.

When any column in the grid has `MultiLine = true`, every editable column in that grid uses a `<textarea>` editor — `MultiLine` columns get the auto-growing variant; all other columns get a fixed single-line `<textarea>` (no wrapping, fills the row height) instead of the usual `<input>`. This keeps text top-aligned in all cells regardless of row height.

**Key bindings in a multi-line editor:**

| Key | Action |
|---|---|
| Shift+Enter | Insert a newline character |
| Enter | Commit and move down |
| Shift+Enter (single-line cell) | Commit and move up |
| Tab | Commit and move right |
| Shift+Tab | Commit and move left |
| Arrow keys | Commit and move — when cell was empty at start of edit and editing was not started by F2; otherwise move cursor in the text input |
| Ctrl/⌘+Enter | Fill the selection with the current value |
| Escape | Cancel and restore the original value |

Multi-line is silently ignored when `ComboBoxSource` is also set on the same column (combo boxes are always single-line).

**Row height:** when any visible column has `MultiLine = true`, the grid switches from `<Virtualize>` (uniform row height) to `@foreach` rendering. Rows expand and contract as their tallest multi-line cell grows or shrinks. The `RowHeight` parameter still sets the *minimum* row height. This change applies to the entire grid, so single-line cells in the same grid also get top-aligned text.

```csharp
async Task HandleUpdate(NxGridUpdateArgs<Person> args)
{
    foreach (var rowArgs in args.Rows)
    {
        foreach (var change in rowArgs.Changes)
            change.Apply(rowArgs.Row);  // writes typed NewValue back via Property setter; no-op without Property
        await db.SaveAsync(rowArgs.Row);
    }
}
```

**Fill selection with Ctrl+Enter.** While editing a cell, press Ctrl+Enter to write the current value to every editable cell in the selection — across all rows and columns in the range. Non-editable columns and cells blocked by `CellEditableGetter` are silently skipped. A single `OnUpdate` call is fired with all affected rows, identical to paste behavior.

**Fill down with Ctrl+D.** Without an editor open, Ctrl/⌘+D copies each selected column's cell in the row the selection was started on into the rest of the selection — down for a selection made top-down, up for one made bottom-up — or, with one row selected, copies the row above. Values are copied, not extended as a series. Skips the same cells as paste and fires one `OnUpdate`. See [Fill down](behavior.md#fill-down).

Combo-box editing activates when `ComboBoxSource` is set, and on enum and `bool` columns without one (see [Enum columns](behavior.md#enum-columns) and [Bool columns](behavior.md#bool-columns)). The dropdown filters as the user types (against `Text`) and highlights the first match — or an exact match anywhere in the list — so Enter or Tab commits it without arrowing first. Arrow keys move the highlight and scroll it into view. Typed text that matches no option is discarded unless the column sets `ComboBoxAllowCustom`, which commits it as typed and highlights nothing until the user arrows to an option. For fixed-list columns (`NxGridComboSource.FixedList`), the non-editing cell shows the `Text` of the item whose `Id` matches the stored property value (looked up from the built-in dictionary); if no match is found the raw stored value is shown as a fallback. Variable-list columns show the raw stored property value in non-editing cells; set `Display` on the column for a formatted view.

Dropdowns of `ComboBoxVirtualizeThreshold` options or more (200 by default) render through `<Virtualize>`, building only the rows in view — see [Combo box virtualization](behavior.md#virtualization) for how the uniform row height is arrived at.

---

## Drag to fill

When `EnableDragFill` is `true` (default) and `SelectionMode` is `Cell`, a small square handle
appears at the bottom-right corner of the active selection whenever exactly one range is selected
and `OnUpdate` is wired up. Dragging it fills adjacent editable cells in any of the four directions.

### Fill rules

The fill handle does what Excel's does; every rule below was checked against Excel's AutoFill.

| Source along the fill axis | Fill behavior |
|---|---|
| One number | Copy it (5 → 5, 5, 5) |
| 2+ numbers | Continue their least-squares trend line (10, 20 → 30, 40; 1, 2, 4 → 5.33, 6.83). Integer properties round. |
| One date | Add one day per step |
| 2+ dates | Continue a constant step (a week apart → +1 week); uneven dates repeat |
| One text ending in a number | Count the trailing number up by 1 (W101 → W102, W103) |
| 2+ texts ending in a number, same prefix | Continue a constant step (W101, W103 → W105, W107); uneven steps repeat |
| Other text, bool, or a combo column | Repeat the source cells in order (a, b → a, b, a, b) |

### Series detection

- **Groups.** The source splits into runs: consecutive numbers, consecutive dates, or consecutive
  texts with the same prefix before their trailing number (prefix compared ignoring case; the first
  cell's prefix is written). Blank cells don't break a run and fill as blank. The fill cycles through
  the source, each run continuing its own series: W101, X102 → W102, X103, W103, X104;
  1, a → 2, a, 3, a. A number in a run of one counts up by 1 unless it is the whole source.
- **Trailing number.** Only the digits at the very end count, up to 10 of them: A1.5 → A1.6,
  W-1 → W-2, Level 2 → Level 3; 10A and R12345678901 copy.
- **Leading zeros** keep the source's width (W009 → W010, W010 filled up → W009); without one the
  number takes its natural width (W99 → W100, W10 filled up → W9).
- **Filling up or left** runs the series backwards. Below zero a trailing number turns back up, as
  in Excel: W2 filled up → W1, W0, W1, W2. Numbers go negative (10, 20 filled up → 0, −10).
- Values are written through the column's parser; ones it rejects are skipped.
- Ctrl/⌘+D always copies; see [Fill down](behavior.md#fill-down).

### Constraints

- Requires `EnableDragFill = true` and `SelectionMode = Cell`.
- Only shows the handle when exactly **one** range is selected (Ctrl+click multi-range hides it).
- Respects `CellEditableGetter` — blocked cells are silently skipped.
- Fires a single `OnUpdate` after the drag completes, with all affected rows.
- Drag fill does not open edit mode and does not interact with the clipboard.

---

## Footer row

When at least one `NxGridColumn` has a `FooterTemplate`, a sticky footer row appears at the
bottom of the grid's scroll area. Columns without a `FooterTemplate` render empty cells in
the footer.

The template receives the current **filtered** dataset as `IReadOnlyList<T>`, so aggregates
automatically reflect any active filters and sorting.

```razor
<NxGrid T="Invoice" Data="@invoices" Style="height:400px">
    <NxGridColumn Property="@(x => x.Client)"   Width="200" />
    <NxGridColumn Property="@(x => x.Amount)"   Width="120" Alignment="NxGridColumnAlignment.Right">
        <FooterTemplate Context="rows">
            <strong>Total: @rows.Sum(r => r.Amount).ToString("C")</strong>
        </FooterTemplate>
    </NxGridColumn>
    <NxGridColumn Property="@(x => x.Quantity)" Width="80" Alignment="NxGridColumnAlignment.Right">
        <FooterTemplate Context="rows">
            @rows.Sum(r => r.Quantity)
        </FooterTemplate>
    </NxGridColumn>
</NxGrid>
```

### CSS theming

| Variable | Default | Notes |
|---|---|---|
| `--nx-grid-footer-bg` | `var(--nx-grid-header-bg)` | Background of footer cells. Override to visually distinguish the footer from the header. |
| `--nx-grid-footer-color` | `inherit` | Text color of footer cells. |

### Notes

- The footer context is `filteredData` — it reflects the currently filtered and sorted rows, not the full `Data` list.
- When the rows don't fill the grid, the footer sits directly under the last row and draws its own 1px bottom edge. When it is pinned to the bottom, the grid's border is the edge.
- Frozen columns retain their sticky-left position in the footer row.
- When `EnableSelectionMath` is also `true`, the status bar floats above the footer row while a selection is active. They do not overlap.
- Clicking the footer row does not affect the grid's selection state.
- The footer row is excluded from print output when using the built-in print dialog.

---

## Column auto-sizing

Double-click any column's resize grip to auto-size the column to its estimated best fit. The width is the larger of the widest cell value and the header; a header with a `HeaderTemplate` is measured from its rendered markup, so multi-line titles and icons are never clipped. When a full-column selection is active in `Cell` selection mode and you double-click any selected column's resize grip, all selected columns with `Resizable="true"` and `AutoSizable="true"` are auto-sized simultaneously.

Because NxGrid virtualizes rows, off-screen row content is never in the DOM. Auto-size uses a **character-width prediction model** instead of DOM measurement:

1. **Font measurement (once, at first use):** on the first auto-size operation the grid reads the computed `font` of the grid element and uses the browser Canvas `measureText` API to build a lookup table of pixel widths for printable ASCII characters and common extended Latin symbols. The table is cached for the lifetime of the grid instance.

2. **Data width estimation:** the grid iterates every row in the current **filtered dataset** and estimates the rendered pixel width of each cell's display string by summing character widths from the lookup table. A value containing newlines (e.g. a `MultiLine` column) is measured by its widest line. Characters absent from the table fall back to the average lowercase character width. The maximum across all rows is taken.

3. **Header consideration:** a plain `Title` is estimated the same way using bold character widths, plus 20 px of header padding, 28 px for the menu button (when `HasColumnMenu` is on and the column's `HasMenu` is not `false`) and 20 px per visible sort/filter icon. A `HeaderTemplate` header is measured from the DOM instead: the grid clones the header row (invisible, no layout impact), strips inline width constraints, and reads the cell's natural width, which already includes padding, icons and the menu button.

4. **Padding:** 20 px is added to the data estimate for cell padding, border and a small rendering buffer. The column gets the larger of the data and header widths.

5. **Constraints:** the result is clamped to `MinWidth`/`MaxWidth` before being applied.

The resulting width is treated identically to a drag resize: `UserWidth` is set, the grid enters manual mode, `OnColumnResized` fires, and (when `StateKey` is configured) the width is persisted to `localStorage`.

### Precision

The character-width model is an approximation. It is accurate for the fonts most grids use (system UI fonts, monospace fonts). Fonts with heavy kerning or complex shaping (Arabic, CJK, certain display fonts) may produce modestly imprecise estimates — the margin of error is bounded and visible content is never clipped.

### Column opt-out

Set `AutoSizable="false"` on a column to disable double-click auto-size. Drag resize is not affected.

---

## Column fit

`FitContent` is an enum (`NxGridFitContent`) that controls whether a column automatically measures its widest data value to determine its width. The fitted width is never narrower than the header: a plain `Title` is estimated from font metrics, and a `HeaderTemplate` is measured from its rendered markup. The default value is `Auto`, which infers the right behavior from the other sizing parameters — meaning most columns need no explicit `FitContent` attribute at all.

### Effective behavior by configuration

| `Sizing` | `Width` | `FitContent="Auto"` infers | Result |
|---|---|---|---|
| `Flex` | not set | measure | auto-fit flex — snaps to content, then flex-distributes remaining space |
| `Flex` | set (e.g. 150) | measure | auto-fit flex with 150 px as the initial render placeholder |
| `Fixed` | not set | measure | content-pinned — measures and locks to that width |
| `Fixed` | set (e.g. 60) | **skip** | exactly 60 px, no measurement |

Override the inference with `FitContent="Always"` (always measure) or `FitContent="Never"` (never measure).

### How it works

For each column whose effective `FitContent` is `true`:

1. **Content width:** the grid estimates the maximum data width across the current filtered dataset (up to 1 000 rows) using a character-width prediction model (see [Column auto-sizing](#column-auto-sizing)); a multi-line value counts its widest line. 20 px of cell padding is added.

2. **Header width:** the minimum width required by the column header is measured from the DOM.

3. **Ideal width:** `max(content width, header width)`, then clamped by `FlexMinWidth`/`FlexMaxWidth` (and `MinWidth`/`MaxWidth` when set).

4. **Applied as `FitWidth`:** with `Sizing="Flex"` this becomes the CSS flex-basis so the column snaps to content and then participates proportionally in distributing any remaining space. With `Sizing="Fixed"` the column is pinned at the measured width.

### Skipping user-resized columns

Any column the user has drag-resized or double-click auto-sized has a `UserWidth` set. Those columns are excluded from the fit — their widths are left unchanged.

### Automatic re-fit on data change

When `Data` changes (new list reference or different row count), the fit runs again automatically for all columns whose effective `FitContent` is `true`. `UserWidth` columns are skipped so manual resizes are preserved.

### Saved state wins

When `StateKey` is configured and persisted widths are loaded from `localStorage`, the initial fit is skipped. The saved widths take precedence. Once the user clears saved state (via `ClearSavedState()`), `FitWidth` is cleared and the fit runs again from scratch.

### Opting out

The simplest way to opt out is to set `Sizing="Fixed"` and a `Width` — `FitContent="Auto"` automatically disables measurement in that case. For a flex column that should render at a declared basis with no measurement, set `FitContent="Never"` alongside `Width`. Useful for fixed-width utility columns (checkboxes, action buttons) or when you manage column widths externally.

### Programmatic re-fit

Call `FitColumnsAsync()` on the grid reference to re-fit at any time:

```razor
<NxGrid T="Person" @ref="grid" Data="@people">
    <NxGridColumn Property="@(x => x.Name)" />
    <NxGridColumn Property="@(x => x.Department)" />
</NxGrid>

@code {
    NxGrid<Person>? grid;

    async Task OnDataRefreshed()
    {
        people = await LoadData();
        await grid!.FitColumnsAsync();
    }
}
```

---

## Enum display names

When a column's `Property` points to an `enum` type (or nullable enum), the grid automatically reads `[Display(Name = "...")]` attributes on enum members, else `[Description("...")]`, and uses them for all display purposes: cell rendering, filter checkbox labels, column fit measurement, and clipboard copy. No column configuration is needed.

```csharp
public enum Priority
{
    Low,

    [Display(Name = "In Progress")]
    InProgress,

    [Display(Name = "High Priority")]
    High
}
```

With the above, a cell containing `Priority.InProgress` renders as `"In Progress"`, the filter panel shows `"In Progress"` as the checkbox label, and the column auto-sizes to fit `"High Priority"` (the widest display name).

Enum members with neither attribute fall back to `ToString()` (e.g. `Priority.Low` → `"Low"`). With both, `[Display(Name)]` wins. Labels are read once per enum type.

Sort order and filter state are based on the raw enum value, not the display name, so sort order matches the enum's declared member order and persisted filter state remains stable across display name changes.

Setting an explicit `Display` parameter on the column takes full priority over automatic enum display name resolution.

**Editing.** An editable enum column gets a combo box of its members, labelled the same way, without a `ComboBoxSource`; typed and pasted text is parsed from the member name, the display name or a defined numeric value, ignoring case. `[Display(Order = n)]` sorts the generated list and `[Display(AutoGenerateField = false)]` leaves a member out of it; a hidden member still displays but can't be typed or pasted. `[Flags]` enums get no dropdown, and an explicit `ComboBoxSource` replaces the generated one. See [Enum columns](behavior.md#enum-columns).

---

## DisplayFormat

When a column's `Format` is not set and its `Property` member has `[DisplayFormat(DataFormatString = "...")]`, the grid uses the attribute. For a nested path (`x => x.Piece.Weight`) the attribute is read from the last member.

```csharp
[DisplayFormat(DataFormatString = "{0:#,0.00}")]
public double Weight { get; set; }

[DisplayFormat(DataFormatString = "{0} lb")]
public int Load { get; set; }
```

- **A lone `{0:...}`** (`{0:#,0.00}`, `{0:MM/dd/yy}`) becomes the column's format exactly as if `Format="#,0.00"` were set: cell display, copy, editor pre-fill, drag-fill and date/time parsing all use it. `Weight` shows `76,800.00` and F2 opens on `76,800.00`.
- **Anything else** (`{0} lb`, `{0:N1} ft`) is applied with `string.Format` for display only; the editor opens on the unformatted value. `Load` shows `5 lb` and F2 opens on `5`.
- **An explicit `Format`** replaces the attribute, and `Display` replaces both.
- **Auto-columns** apply the attribute's `DataFormatString` to their display.

`ApplyFormatInEditMode` and `NullDisplayText` are not read; `null` shows blank.

---

## `NxGridUpdateArgs<T>` / `NxGridRowChange<T>` / `NxGridCellChange<T>`

```csharp
public sealed class NxGridUpdateArgs<T>
{
    public IReadOnlyList<NxGridRowChange<T>> Rows { get; init; }
}

public sealed class NxGridRowChange<T>
{
    public T Row { get; init; }
    public IReadOnlyList<NxGridCellChange<T>> Changes { get; init; }
}

public sealed class NxGridCellChange<T>
{
    public NxGridColumn<T> Column { get; init; }   // Column.PropertyName names the bound member
    public object? OldValue { get; init; }   // value from Property / Display before the edit
    public object? NewValue { get; init; }   // typed value when Property is set; raw string otherwise
    public void Apply(T row);               // writes NewValue back to the row via the Property setter; no-op when Property is not set or is get-only
}
```

---

## `NxGridComboItem`

A single dropdown item.

```csharp
public sealed class NxGridComboItem
{
    public string? Id         { get; init; }   // written to Property on selection
    public string? Text       { get; init; }   // shown in the dropdown list
    public string? SearchText { get; init; }   // extra text the type-to-filter also matches; never rendered or committed
}
```

## `NxGridComboSource`

Abstract base class for combo-box item sources. Obtain via the static factory methods below and assign the result to `NxGridColumn.ComboBoxSource`. Fixed-list columns automatically resolve `Id`→`Text` for non-editing cell display from the built-in lookup dictionary; variable-list columns show the raw property value (use `Display` for a formatted view).

```csharp
// Fixed list — same items for every row; O(1) Id→Text cell display.
public static NxGridFixedComboSource FixedList<TItem, TId>(
    IEnumerable<TItem> source,
    Func<TItem, TId> id,
    Func<TItem, string?> text);

// Fixed list — searchText selects extra text the type-to-filter also matches
// (e.g. a description). Never rendered, never committed; null contributes nothing.
public static NxGridFixedComboSource FixedList<TItem, TId>(
    IEnumerable<TItem> source,
    Func<TItem, TId> id,
    Func<TItem, string?> text,
    Func<TItem, string?>? searchText);

// Fixed list — when Id and Text are the same value.
public static NxGridFixedComboSource FixedList<TItem, TId>(
    IEnumerable<TItem> source,
    Func<TItem, TId> id);

// String params — no collection literal needed when Id and Text are identical.
public static NxGridFixedComboSource FixedList(params string?[] source);

// Variable list — list differs per row; called fresh on each dropdown open.
// Type the lambda parameter so C# can infer T: (MyRow r) => …
public static NxGridVariableComboSource<T> VariableList<T, TItem, TId>(
    Func<T, IEnumerable<TItem>> rowItems,
    Func<TItem, TId> id,
    Func<TItem, string?> text);

// Variable list — searchText selects extra text the type-to-filter also matches.
public static NxGridVariableComboSource<T> VariableList<T, TItem, TId>(
    Func<T, IEnumerable<TItem>> rowItems,
    Func<TItem, TId> id,
    Func<TItem, string?> text,
    Func<TItem, string?>? searchText);

// Variable list — when Id and Text are the same value.
public static NxGridVariableComboSource<T> VariableList<T, TItem, TId>(
    Func<T, IEnumerable<TItem>> rowItems,
    Func<TItem, TId> id);
```

---

## `NxGridCellStyle`

```csharp
public sealed class NxGridCellStyle
{
    public string? Style        { get; init; }  // arbitrary inline CSS applied first
    public string? Border       { get; init; }  // all four sides, e.g. "1px solid #ccc"
    public string? BorderTop    { get; init; }  // overrides Border's top
    public string? BorderRight  { get; init; }  // overrides Border's right
    public string? BorderBottom { get; init; }  // overrides Border's bottom
    public string? BorderLeft   { get; init; }  // overrides Border's left
}
```

Border precedence mirrors CSS: `Border` (shorthand) is emitted first, then any set individual side
overrides it. Setting both `Border = "1px solid #ccc"` and `BorderLeft = "3px solid red"` produces
three thin gray sides and one thick red left side.

---

## `NxGridCellSpan`

```csharp
public readonly record struct NxGridCellSpan(int Row, int Column, int Rows, int Columns)
{
    public int EndRow    => Row + Rows - 1;
    public int EndColumn => Column + Columns - 1;
    public bool IsAnchor(int row, int column);
}
```

Returned by `CellSpanGetter`. `Row` and `Column` locate the anchor (top-left) cell in the same
coordinates `NxGridSelectionRange` uses: `Row` indexes `VisibleItems`, `Column` indexes the visible
columns. `Rows` and `Columns` are the extent, each at least 1.

The host keeps the contract: spans do not overlap, lie wholly inside the grid, are returned for every
cell they cover, and are translated to grid coordinates when the host's own row numbers differ (rows
filtered out of `Data`). The getter is called once per rendered cell per render, like `CellStyle`,
so index the spans once rather than searching a list.

---

## `NxGridTooltipContext<T>`

```csharp
public sealed class NxGridTooltipContext<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
    public object? Data { get; init; }   // whatever CellTooltip returned
}
```

---

## `NxGridGroupHeaderArgs<T>`

```csharp
public sealed class NxGridGroupHeaderArgs<T>
{
    public object? GroupValue { get; init; }      // the shared value for this group
    public IReadOnlyList<T> Items { get; init; }  // all rows in the group (including when collapsed)
    public bool IsCollapsed { get; init; }         // current collapsed state
}
```

---

## Event args types

```csharp
public sealed class NxGridEditingArgs<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
    public bool Cancel { get; set; }  // set to true to prevent the editor from opening
}

public sealed class NxGridUpdatingArgs<T>
{
    public NxGridUpdateKind Kind { get; init; }              // Edit, Paste, Cut, Clear, Fill, DragFill, FillDown, CheckBox
    public IReadOnlyList<T> Rows { get; init; }              // rows that would change; existing rows only when a paste appends
    public IReadOnlyList<NxGridColumn<T>> Columns { get; init; }  // distinct columns that would change
    public bool Cancel { get; set; }  // set to true to stop the operation
}

public sealed class NxGridKeyPressedArgs
{
    public KeyboardEventArgs KeyboardEvent { get; init; }  // Key, Code, CtrlKey, ShiftKey, …
    public bool ModifierPressed { get; init; }             // Ctrl (Windows/Linux) or ⌘ (Mac) held
    public bool Handled { get; set; }  // set to true to skip the grid's built-in handling for this key
}

public sealed class NxGridEditBlockedArgs<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
    public NxGridEditBlockedReason Reason { get; init; }  // ColumnReadOnly, CellEditableGetter
}

public enum NxGridEditBlockedReason
{
    ColumnReadOnly,      // column Editable is false (or unset while the grid's Editable is false)
    CellEditableGetter,  // CellEditableGetter returned false
}

public sealed class NxGridEditValueChangedArgs<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
    public string Value { get; init; }   // current text in the edit input
}

public sealed class NxGridEditCancelledArgs<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
}

public sealed class NxGridEditCellPickArgs<T>
{
    public T StartRow { get; init; }
    public NxGridColumn<T> StartColumn { get; init; }
    public T EndRow { get; init; }       // same as StartRow for a single cell
    public NxGridColumn<T> EndColumn { get; init; }  // same as StartColumn for a single cell
    public bool ReplacesPrevious { get; init; }      // picked again without typing in between: overwrite the previous reference
}

public sealed class NxGridCellClickArgs<T>
{
    public T Row { get; init; }
    public NxGridColumn<T> Column { get; init; }
}

public sealed class NxGridPasteNewRowsArgs<T>
{
    public int RowsNeeded { get; init; }           // clipboard rows that did not fit below the origin
    public int OriginRow { get; init; }            // same as NxGridPastedArgs.OriginRow
    public int OriginCol { get; init; }
    public IList<T> NewRows { get; }               // host fills, in clipboard order; fewer drops the rest
}

public sealed class NxGridNewRowArgs<T>
{
    public T Row { get; init; }                    // the last row — the one navigated out of
    public int RowIndex { get; init; }             // its index in the current filtered data
    public NxGridNewRowTrigger Trigger { get; init; }  // Tab or Enter
    public T? FocusRow { get; set; }               // where to move; default = last row after re-piping
    public NxGridColumn<T>? FocusColumn { get; set; }  // where to land; default = first editable column (Tab) / same column (Enter)
    public bool BeginEdit { get; set; }            // true = open the editor, not just select
}

[Flags]
public enum NxGridNewRowTrigger
{
    None  = 0,
    Tab   = 1,   // Tab in the last visible column of the last row (default)
    Enter = 2,   // Enter anywhere on the last row
}

public sealed class NxGridColumnResizedArgs
{
    public int ColumnIndex { get; init; }
    public int NewWidth { get; init; }
}

public sealed class NxGridRowResizedArgs<T>
{
    public T Row { get; init; }
    public int RowIndex { get; init; }      // index into the filtered data
    public int? NewHeight { get; init; }    // px after a drag; null after a double-click (default height)
}

public enum NxGridMenuSection
{
    Header,         // above Copy / Copy with headers / Copy with formatting / Paste
    BeforeFocusCell, // between Paste and Focus Cell
    Footer,         // below all built-ins (default)
}

[Flags]
public enum NxGridContextMenuTarget   // single value in args.Target; combinable in ContextMenuTargets
{
    None         = 0,
    Cell         = 1,   // Row and Column both set
    ColumnHeader = 2,   // Column set, Row null
    RowGutter    = 4,   // Row set, Column null
    All          = Cell | ColumnHeader | RowGutter,
}

public sealed class NxGridContextMenuArgs<T>
{
    public NxGridContextMenuTarget Target { get; init; }     // what was right-clicked
    public T? Row { get; init; }                             // null for a column header
    public NxGridColumn<T>? Column { get; init; }            // null for a row gutter cell
    public List<NxGridContextMenuItem> Items { get; init; }  // append custom items here
}

public sealed class NxGridContextMenuItem
{
    public string Id { get; init; }               // returned in OnContextMenuItemClicked
    public string Label { get; init; }            // text shown in the menu
    public bool Disabled { get; init; }           // renders the item grayed out and non-clickable
    public bool Separator { get; init; }          // renders a divider line above this item; not a standalone item — set this on the first item of a new group within a section
    public string? Shortcut { get; init; }        // optional shortcut hint shown on the right, e.g. "Ctrl+Z"
    public NxGridMenuSection Section { get; init; } // controls placement relative to built-ins; defaults to Footer
}

public sealed class NxGridContextMenuItemArgs<T>
{
    public NxGridContextMenuItem Item { get; init; }
    public NxGridContextMenuTarget Target { get; init; }
    public T? Row { get; init; }                   // null for a column header
    public NxGridColumn<T>? Column { get; init; }  // null for a row gutter cell
}

public sealed class NxGridFilterChangedArgs<T>
{
    // The column whose filter changed. Null when all filters are cleared (e.g. ClearAllFilters() or ClearSavedState()).
    public NxGridColumn<T>? Column { get; init; }

    // Post-filter, post-sort snapshot of currently visible rows. Not mutated after creation.
    public IReadOnlyList<T> VisibleItems { get; init; }
}

public sealed class NxGridSortChangedArgs<T>
{
    // The column now sorted. Null when sort is cleared (e.g. ClearSavedState()).
    public NxGridColumn<T>? Column { get; init; }

    // 1 = ascending, 2 = descending, 0 = cleared.
    public int Direction { get; init; }

    // Post-filter, post-sort snapshot of currently visible rows. Not mutated after creation.
    public IReadOnlyList<T> VisibleItems { get; init; }
}
```

---

## `NxGridRowDropArgs<T>`

```csharp
public sealed class NxGridRowDropArgs<T>
{
    public T   Row      { get; init; }  // the dragged row
    public int OldIndex { get; init; }  // index in Data before the drag
    public int NewIndex { get; init; }  // insertion index into Data after removal from OldIndex
}
```

`NewIndex` is the index to pass to `List<T>.Insert()` **after** calling `RemoveAt(OldIndex)`. Example — moving index 1 to after index 3 in a five-item list: `OldIndex = 1`, `NewIndex = 3`.

```csharp
void HandleDrop(NxGridRowDropArgs<RequisitionLineDto> args)
{
    lines.RemoveAt(args.OldIndex);
    lines.Insert(args.NewIndex, args.Row);
}
```

**Auto-scroll:** while dragging, the grid auto-scrolls when the cursor is within 40 px of the top or bottom edge of the scroll container.

---

## Auto-columns

When `ChildContent` is `null` (no `<NxGridColumn>` children), the grid reflects `T`'s public readable properties at startup and generates a column for each one. This is zero-configuration rendering — useful for quick prototyping and debugging.

**Generated column behaviour:**

| Aspect | Rule |
|---|---|
| Title | `[Display(Name = "...")]` attribute if present, otherwise the property name split on PascalCase word boundaries (`FirstName` → `"First Name"`) |
| Width | Not set (`null`); auto-measures content on first render and distributes remaining flex space proportionally |
| Alignment | `Right` for numeric types (`int`, `long`, `short`, `uint`, `ulong`, `ushort`, `byte`, `double`, `float`, `decimal`); `Left` for everything else |
| Sort / filter | Fully supported — clicking the column header cycles sort, column menu provides filter. State is persisted by `StateKey`. |
| Editing | Not enabled (auto-columns have no setter path) |

**No flash.** The discriminator is `ChildContent == null`. If you provide any `<NxGridColumn>` children, the grid uses those from the very first render and never generates auto-columns — there is no intermediate frame where auto-columns appear before real columns load.

**Column order** follows `Type.GetProperties()` — public instance properties in declaration order.

Auto-columns are cached for the lifetime of the component. `StateKey` persistence is fully supported — sort, filter, and column widths are saved and restored using the column's title (derived from the property name) as the identity key.

---

## Theming — CSS custom properties

All colors are overridable. Set these on `:root` or any ancestor element:

```css
:root {
    --nx-grid-fg:               inherit;  /* cell text color; inherits from parent when unset */
    --nx-grid-border:           #E0E0E0;
    --nx-grid-header-bg:        #F0F0F0;
    --nx-grid-header-border:    #999999;  /* header cell borders (darker than body) */
    --nx-grid-row-even-bg:      #f5f5f5;
    --nx-grid-row-odd-bg:       #ffffff;
    --nx-grid-surface:          #fff;
    --nx-grid-selection-bg:     #C7C7C7;  /* selected cell background */
    --nx-grid-focus-cell-bg:    #d6f5e3;  /* Focus Cell row/column highlight */
    --nx-grid-selected-border:  #AFAFAF;  /* border around selected cells */
    --nx-grid-selection-border: #217346;  /* border on the active selection range */
    --nx-grid-pick-border:      #0078d4;  /* border on the edit-pick range overlay */
    --nx-grid-cut-border:       #0078d4;  /* dashed marquee around a pending cut */
    --nx-grid-accent:           #0078d4;  /* focus rings, hover states */
    --nx-grid-accent-dark:      #005a9e;  /* active/pressed states */
    --nx-grid-row-number-fg:    #666;
    --nx-grid-icon-fg:          #000;
    --nx-grid-icon-muted-fg:    #555;
    --nx-grid-hover-bg:         #f0f0f0;
    --nx-grid-item-hover-bg:    #e8f4ff;
    --nx-grid-muted-fg:         #888;
    --nx-grid-shadow:           rgba(0, 0, 0, 0.15);
    --nx-grid-group-header-bg:  #E8E8E8;  /* group header row background */
    --nx-grid-group-header-fg:  #333333;  /* group header row text */
    --nx-grid-footer-bg:        #F0F0F0;  /* footer row cell background (defaults to header bg) */
    --nx-grid-footer-color:     inherit;  /* footer row cell text color */
    --nx-grid-font-family:      inherit;  /* grid font; inherits from parent by default */
    --nx-grid-font-size:        14px;     /* grid base font size */
    --nx-grid-menu-bg:          #fff;     /* background of column menu and context menu */
    --nx-grid-menu-icon:        #0078d4;  /* icon color in column menu (independent of accent and checkboxes) */
    --nx-grid-checkbox-border:  #c0c0c0;  /* border of unchecked checkbox */
    --nx-grid-checkbox-bg:      #fff;     /* background of unchecked checkbox */
    --nx-grid-checkbox-fill:    #0078d4;  /* background and border of checked checkbox; also accent-color for filter/chooser native checkboxes */
    --nx-grid-checkbox-check:   #ffffff;  /* checkmark color inside a checked checkbox */
    --nx-grid-readonly-bg:      rgba(128, 128, 128, 0.14);  /* tint on non-editable cells; see ShowReadOnlyStyling */
}
```

**Reserved variables — do not set these.** Popup placement uses six internal custom properties: `--nx-popup-x`/`--nx-popup-y` carry a popup's viewport coordinates, and `--nx-grid-fixed-x`/`--nx-grid-fixed-y` carry the offset of the containing block those coordinates must be corrected by (`0px` on an ordinary page; the dialog's origin when the grid is inside one). The `.nx-grid-popup` rule combines them into `top`/`left`. `--nx-popup-avail` carries the room left on the side the popup was placed on. Overriding any of them misplaces popups.

`--nx-popup-cap` is the one popup variable meant to be set: it is a popup's own height limit (200 px on `.nx-grid-combo-dropdown`, 80vh on the mobile column menu, `100vh - 20px` for anything that does not state one). The smaller of it and `--nx-popup-avail` becomes the popup's `max-height`, so overriding it on a popup class — `.nx-grid-combo-dropdown { --nx-popup-cap: 320px; }` for a taller dropdown — still leaves the popup capped to the space actually available on screen.

**Reserved classes.** `nx-grid-popup` (every floating popup) and `nx-grid-popup-backdrop` (every full-window backdrop) own popup geometry — position, offset correction, the "never taller than the window, nor than the room it was given" cap, and immunity to the UA `[popover]` defaults. `nx-grid-top-layer` is rendered on popups promoted to the browser's top layer (with `popover="manual"`) so they escape a dialog's clipping; it zeroes `--nx-grid-fixed-x/y` for that popup and does nothing else. Style the specific classes (`nx-grid-context-menu`, `nx-grid-tooltip`, …) rather than these, and if your host stylesheet targets `[popover]` globally, scope it so it does not restyle the grid's popups. See [Popups inside dialogs and transformed containers](behavior.md#popups-inside-dialogs-and-transformed-containers).

Things that cannot be changed through CSS variables (require a CSS override targeting the class names):

- Row height — controlled by the `RowHeight` parameter, or per row by `RowHeightGetter`
- Column widths — controlled by `Width`, `MinWidth`, `MaxWidth`

**Cell text whitespace:** all cell text renders with `white-space: pre`, so leading spaces, trailing spaces, and tab characters are preserved and visible exactly as stored. Multi-line columns additionally use `white-space: pre-wrap` so embedded newlines wrap inside the cell.

---

