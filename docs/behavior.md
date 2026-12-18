# NxGrid — Runtime Behavior Reference

This document describes how NxGrid behaves at runtime. It covers the mechanics behind the public API — the rules, edge cases, and algorithms that are not obvious from the parameter list alone. See `reference.md` for the parameter reference.

---

## Empty and loading state

When the grid body has no rows to render, `EmptyTemplate` and `LoadingTemplate` fill that space. Column headers remain visible in both states.

### Conditions

| State | Condition | Template shown |
|---|---|---|
| Loading (no data) | `IsLoading == true` and `filteredData.Count == 0` | `LoadingTemplate` fills the body (blank if not set) |
| Loading (with data) | `IsLoading == true` and `filteredData.Count > 0` | Rows render normally; `LoadingTemplate` is shown as an overlay on top |
| Empty | `IsLoading == false` and `filteredData.Count == 0` | `EmptyTemplate` fills the body (blank if not set) |
| Has rows | `IsLoading == false` and `filteredData.Count > 0` | Normal row rendering |

`IsLoading` always takes priority over `EmptyTemplate`. When `IsLoading` is `true` and rows are already present (e.g. a background refresh while stale data is still displayed), the rows remain visible and `LoadingTemplate` is rendered as an absolute-positioned overlay on top of them. The overlay uses `pointer-events: none` so the grid remains interactive. To add a dimming backdrop, apply a semi-transparent background inside your `LoadingTemplate` content or override the `.nx-grid-loading-overlay` CSS class.

### Preventing the loading flash

Without `IsLoading`, setting `EmptyTemplate` causes it to flash briefly during the initial data fetch, because `Data` starts as `[]`. The fix is to drive `IsLoading` from the same flag that controls whether the fetch is in-flight:

```csharp
private List<ProjectDto> projects = [];
private bool isLoading = true;

protected override async Task OnInitializedAsync()
{
    projects = await api.GetProjectsAsync();
    isLoading = false;
}
```

```razor
<NxGrid T="ProjectDto" Data="@projects" IsLoading="@isLoading">
    <LoadingTemplate><span>Loading…</span></LoadingTemplate>
    <EmptyTemplate><span>No projects found.</span></EmptyTemplate>
    <ChildContent>
        ...
    </ChildContent>
</NxGrid>
```

While the fetch is in-flight, `LoadingTemplate` is shown in the body (no rows yet). Once it completes: if `projects` is non-empty, the rows render normally; if it is empty, `EmptyTemplate` is shown.

For a **background refresh** (refreshing data that is already loaded), keep `IsLoading = true` while the new fetch runs. The stale rows remain visible and `LoadingTemplate` appears as an overlay on top until the new data arrives.

---

## Data pipeline

`Data` is the source of truth. The grid maintains a separate `filteredData` list that is what actually renders. The pipeline runs in this order:

1. **Filter** — each column's `FilterState` is applied sequentially (AND logic).
2. **Sort** — the active sort column is applied to the filtered result.
3. **Render** — rows are rendered from `filteredData`:
   - **Virtualized (default):** `<Virtualize>` renders only the visible rows with 12-row overscan and uniform `ItemSize = RowHeight`. Rows outside the viewport are not in the DOM.
   - **Non-virtualized:** a plain `@foreach` loop renders all rows at once. This mode is active when `Virtualize = false` is set explicitly, or automatically when any visible column has `MultiLine = true` or `RowHeightGetter` is set. In multiline mode rows use `min-height: RowHeight` so they can grow to fit content; in non-multiline non-virtualized mode rows use a fixed `height: RowHeight`.

The pipeline re-runs (`ApplyFilterAndSort`) when:
- `OnParametersSet` detects that `Data` has a different reference or a different count than the last render.
- Sort or filter state changes via the column menu.
- `ForceRerender()` is called explicitly.

Every run reconciles the selection against the new row set — see [Selection when data changes underneath it](#selection-when-data-changes-underneath-it) and [Selection across sort and filter](#selection-across-sort-and-filter).

`ForceRerender()` also increments an internal render token to force every row to re-render, which is necessary when cells have been mutated externally without changing `Data.Count`.

**Observing the pipeline result.** The post-filter, post-sort list is readable at any time as `VisibleItems` on the grid (`IReadOnlyList<T>`, in display order), and is also handed to `OnFilterChanged`/`OnSortChanged` as `args.VisibleItems`. Both expose the same snapshot the grid renders from. It reflects the pipeline as of its last run — so after an in-place mutation that could change matching or ordering, call `ForceRerender()` before reading it. When `GroupBy` is set, the list is in group order, and rows in collapsed groups are still included (collapsing only hides them visually).

---

## Auto-columns

When the grid has no `ChildContent` (no `<NxGridColumn>` children declared), it generates columns automatically by reflecting `T`'s public readable instance properties. The generated columns are cached in a private `_autoColumns` list for the lifetime of the component and are never re-generated.

**`ActiveColumns`** is an internal property that the data pipeline (`ApplyFilterAndSort`, `ComputeFrozenOffsets`) uses instead of the raw `columns` list:

- `ChildContent != null` OR `columns.Count > 0` → returns `columns` (the real registered columns)
- Otherwise → returns `_autoColumns` (the reflection-generated list)

**No flash guarantee.** The discriminator is evaluated before the first render. Because `ChildContent` is non-null for any grid that has column children, `ActiveColumns` returns `columns` immediately — auto-columns are never generated and never shown, even for the one frame before `NxGridColumn.OnInitialized` fires and the real columns register.

**Limitations of auto-columns:**
- Read-only: `Display` is set via `PropertyInfo.GetValue`, so there is no compiled setter path. Editing is not supported.
- Not customisable at runtime: width, alignment, title, and visibility are fixed at generation time. To change any of these, declare explicit `<NxGridColumn>` children.

---

## Sorting

**Sort states:** `0` = unsorted, `1` = ascending, `2` = descending. Multiple columns can be sorted simultaneously. The grid maintains a sort history — the order in which columns were sorted determines their priority.

**Multi-column sort (Excel-style cumulative sort):** each column click adds that column to the sort stack as the new primary sort. Earlier sorts become tiebreakers. This is equivalent to a stable sort applied sequentially: clicking column A then column B produces the same result as a compound sort with primary=B, secondary=A. Cycling a column back to unsorted (`0`) removes it from the stack.

**Priority:** the most recently sorted column is always the primary sort (highest priority). All prior sorts remain active as tiebreakers in the order they were applied, oldest first. The sort arrow is shown only on the primary sort column; secondary and lower columns show no arrow.

**Text sorts in natural order**, as Windows Explorer sorts file names: runs of digits compare as numbers, so `W2` comes before `W10` and `2` before `10`, and letters compare case-insensitively in the current culture. Applies to `string` sort keys only; numbers, dates and enums compare as their own types.

**Null/empty values sort to the bottom** regardless of ascending or descending direction. The sort predicate pushes rows where the cell value is null or whitespace-only to the end before applying the primary comparison. This blank-pushing applies at every level of the sort stack.

**Sort key:** `SortValue` when the column sets it, otherwise `Property`, otherwise `Display`. If none is set, the column cannot be sorted. The same value drives filtering and the selection status bar's sum and average.

`SortValue` is for a column whose edited text doesn't sort in its own order. `Property` stays the text the user sees, edits and pastes; `SortValue` supplies the order:

```razor
<NxGridColumn Property="@(x => x.LengthText)" SortValue="@(x => x.Length)" />
```

`10'-6"` displays, copies and opens in the editor as text, and the text is written back through `LengthText`'s setter; sorting compares `Length`, so `10'-6.25"` comes before `10'-6.5"`, which the text alone, even in natural order, would put the other way round. Compare `Display`, which is the opposite split — `Property` is the number that sorts and is edited, `Display` only changes what the cell shows.

**Per-column opt-out:** `Sortable="false"` makes a column unsortable by the user. The header title stops responding to clicks and the column menu omits Sort Ascending / Sort Descending / Clear Sort. The same applies to a column with no sort key. A sort saved under `StateKey` for a column that is no longer sortable is ignored on restore.

**Two ways to change sort:**
- Click the column title (cycles 0 → 1 → 2 → 0, promoting the column to primary on each non-zero state). Available regardless of `HasColumnMenu`.
- Use the column menu (Sort Ascending / Sort Descending / Clear Sort), which sets the state directly. Requires `HasColumnMenu = true`.

When `HeaderClickSelects = true`, clicking a column header selects the full column instead of cycling sort. Sort cycling via title click is disabled in that mode.

The column title shows a pointer cursor only when clicking it can change sort — i.e. `HeaderClickSelects = false`, `Sortable = true`, and the column has a sort key (see above). Otherwise the cursor is the default arrow.

A sort icon (↑ or ↓) appears in the column header of the primary sort column only. A filter icon appears when FilterState is non-empty.

A sort never changes which rows are selected — the selection follows its rows to their new positions and `OnSelectionChanged` does not fire. See [Selection across sort and filter](#selection-across-sort-and-filter).

---

## Filtering

`FilterState` is a list of **included** values (a whitelist). An empty list means no filter. Rows are included only when the cell value appears in `FilterState`.

The filter key is `Property ?? Display` (same priority as sort). The value is normalized before comparison: a string that is null or whitespace-only is treated as `null`. This means filtering for `null` will match both actual `null` and whitespace-only strings.

**Per-column opt-out:** `Filterable="false"` removes the filter panel from that column's menu. The same applies to a column with no filter key, whose value list would hold a single "(Blanks)" entry covering every row. A `FilterState` assigned in code still applies either way, and the grid-wide "Clear All Filters" entry still appears. A filter saved under `StateKey` for a column that is no longer filterable is ignored on restore.

Multiple columns can be filtered simultaneously; each filter is applied in column order (AND).

Filters are applied before sort, so the sort operates on the already-filtered dataset.

The column menu's filter panel populates itself from the current `Data` list (not `filteredData`), showing all distinct values. Values are obtained via the same `Property ?? Display` key used for sort/filter.

**Value list order.** The list follows the column's ascending sort: numbers numerically (1, 2, 10), dates oldest first, enums in declared order, bools No then Yes, text in natural order (W1, W2, W10). `(Blanks)` is always last. The counts in the labels play no part in the order.

**Date-only columns list one value per day.** A `DateTime` column whose format has no hour (see [Date and time entry](#date-and-time-entry)) filters by the date alone, so values whose hidden times differ are one entry, and ticking it keeps every row on that day.

**Shift+click** ticks or unticks a range: click one value, then Shift+click another, and every listed value between them, inclusive, takes the state of the one Shift+clicked. Only values the search is showing are touched.

**Unique count.** `(n unique)` beside `(Select All)` is the number of values listed: it follows the search box and reflects the other columns' filters.

A filter that hides a selected row drops that row from the selection and fires `OnSelectionChanged`; clearing the filter does not bring it back. See [Selection across sort and filter](#selection-across-sort-and-filter).

---

## Selection

The internal selection is a single `NxGridRange` with `StartRow/StartCol` (anchor) and `EndRow/EndCol` (cursor). The anchor and cursor can be in any order — Start is not guaranteed to be ≤ End.

The `NxGridSelectionRange<T>` exposed through `OnSelectionChanged` always has normalized coordinates (`StartRow ≤ EndRow`, `StartCol ≤ EndCol`) and fully populated `Items` and `Columns` lists.

**No selection:** the grid starts with no selection. Tabbing into it selects the top-left cell (see below), and many keyboard actions create a selection at (0, 0) if none exists.

### Selection on tab focus

The grid container carries `tabindex="0"`, so it is a single stop in the page's tab order. When it receives focus **from the keyboard** (Tab or Shift+Tab) and nothing is selected, the top-left cell is selected — the whole first row in `MultiRow` / `SingleRow` — and scrolled into view, so arrow keys, typing, `Ctrl+C`, and `F2` act on something immediately instead of on the first press being consumed to create a selection.

- An existing selection is never disturbed: tabbing away and back returns to where the user was.
- Only keyboard focus counts. Focus that follows a mouse press is ignored (the click makes its own selection), as is focus the grid gives itself — for example the refocus after committing an edit.
- No-op when `SelectionMode` is `None`, while a cell is being edited, or when there are no rows or no visible columns.
- `OnSelectionChanged` fires for the new selection, exactly as it would for a click.

The keyboard/mouse distinction is made in JavaScript from the browser's own `:focus-visible` signal plus a mouse-press guard; nothing fires when a pointer press is what moved focus.

### Mouse selection

| Interaction | Behavior |
|---|---|
| Left-click a cell | Single-cell selection (anchor = cursor = clicked cell) |
| Shift+left-click | Extends selection: anchor stays, cursor moves to clicked cell |
| Left-drag | Extends selection live as the mouse moves; selection highlight, border, and fill handle all update on every mousemove with no Blazor renders during the drag |
| Right-click a selected cell | Preserves existing selection |
| Right-click an unselected cell | Single-selects that cell first, then shows context menu |

**Drag implementation.** Mouse drag-select is handled entirely in JavaScript via a `dragSelect` JS method (same pattern as column resize and drag-fill). On mousedown, C# starts a JS Promise and suspends; the JS handler attaches a `mousemove` listener that directly toggles `nx-grid-cell-selected` / `nx-grid-cell-anchor` CSS classes and sets `box-shadow` inline styles on cells to render the live border. The fill handle is repositioned on each move via `_repositionFillHandle()`. On mouseup the Promise resolves with the final row/column, the JS listeners are removed, and Blazor performs one final render to commit the selection state — since JS has maintained the correct DOM throughout, there is no visual flash on release.

### Header and row-number selection (requires `HeaderClickSelects = true`)

| Interaction | Behavior |
|---|---|
| Click column header | Selects full column (rows 0 to last) |
| Shift+click column header | Extends from the last header-click anchor |
| Drag across column headers | Selects all spanned columns |
| Click row number | Selects full row (columns 0 to last) |
| Shift+click row number | Extends from the last row-number-click anchor |
| Click top-left corner | Selects all cells |

When `HeaderClickSelects = false`, clicking row numbers has no effect, and clicking the corner has no effect.

Dragging across headers (or row numbers) extends the selection only while the drag that started on that header (or row number) is still in progress. A held button alone is not enough: a column resize, drag-fill, or row drag whose pointer passes back over the header or gutter leaves the selection untouched, and does not extend the last header/row-number anchor.

### Programmatic selection

`SelectRow(T row)` finds the row in `filteredData`, selects it spanning all columns (like a row-number click), scrolls it into view, and fires `OnSelectionChanged`. If the row is not present in `filteredData` (e.g. filtered out), the call is a no-op.

`SelectRows`, `SelectCell`, `SelectRowByKey`, and `BeginEditAsync` resolve their rows the same way. When a lookup fails **and** `Data` has changed since the last pipeline run, all five re-run `ApplyFilterAndSort()` and look again before giving up — so a row the host just added to `Data` is found without an intervening render, and an insert-then-select block moves the selection exactly once instead of painting the old selection over the new row set first. The scroll that follows is deferred until after that render, so the target row is in the DOM when the grid measures it.

#### Selecting several rows

`SelectRows(IEnumerable<T> rows)` replaces the selection with every listed row that is in `filteredData`:

- Each row is selected across all columns, in every selection mode. Adjacent rows merge into one range, so three consecutive rows are one range and three scattered rows are three.
- The topmost selected row is the anchor, and its range is the active range — where the keyboard picks up. `OnSelectionChanged` lists that range last, as it does for the active range everywhere.
- `SingleRow` keeps only the topmost row.
- Rows not found by reference fall back to `KeyProperty`, then are skipped. Listing a row twice selects it once.
- When no listed row is found, or the list is empty, the selection is cleared.
- `OnSelectionChanged` and `SelectedItemsChanged` fire once, and the topmost selected row is scrolled into view.
- The filtered data is indexed once per call, so a list of thousands of rows costs no more than a few lookups each.
- No-op when `SelectionMode` is `None`.

Assigning `@bind-SelectedItems` from the host selects the same rows, but neither scrolls nor fires `OnSelectionChanged`.

### Selection when data changes underneath it

Selection is treated as best-effort, not critical state, so changing `Data` (or hiding columns) while a selection is held never throws — even if the new data is shorter than the range that was selected.

- If `KeyProperty` is set, the selection is remapped by key value: rows that still exist stay selected, rows that are gone are dropped. Each range keeps its columns and its anchor corner. Rows that are still adjacent stay one range; a range whose rows were separated (a delete in the middle, a re-sort) splits into one range per adjacent group, and the group holding the anchor becomes the active range.
- If `KeyProperty` is not set, the selection is clamped to the new bounds — ranges that partially overlap the smaller data set are trimmed to what still exists, and ranges that fall entirely off the end are dropped. If nothing remains selectable, the selection is cleared. When this changes the selection, `OnSelectionChanged` fires with the reconciled selection.

A host page is no longer required to call `ClearSelection()` after refreshing the grid's data to avoid stale-index errors, though doing so is still a valid way to reset selection explicitly.

### Selection across sort and filter

A sort or filter change — a title click, the column menu, `ClearAllFilters()`, `ClearSavedState()`, or a saved state restored under `StateKey` — rebuilds the visible rows the same way a `Data` change does, and the selection is remapped onto the new row set before anything else happens. The rows are the same objects before and after, so this works with or without `KeyProperty` (with it, rows are matched by key; without it, by reference).

- Every selected row that is still visible stays selected at its new position, with the same columns. A block whose rows the sort separates splits into one range per adjacent group, and the group holding the anchor stays the active range — the same rules as a `Data` change.
- A selected row that the filter hides is dropped. If nothing is left, the selection is empty. Clearing the filter later does not re-select it.
- `OnSelectionChanged` (and `SelectedItemsChanged`) fires once, and only when a row was dropped. A pure reorder is silent — the same items are selected, so a host that binds a selected item from the event sees nothing. It fires before `OnSortChanged` / `OnFilterChanged`, so inside those handlers the grid's selection and `VisibleItems` already agree.
- Nothing scrolls. Only `SelectRow`, `SelectRows`, `SelectCell`, `SelectRange`, and `SelectRowByKey` scroll.

Collapsing a group is not a filter: its rows stay in the row set and stay selected. Keyboard navigation does not enter a collapsed group, though. An arrow, Enter or row-mode Tab step lands on the next visible row, and stays put when there is none in that direction. Tab's wrap to the next or previous row skips collapsed rows, wrapping past the end if it has to. A jump (Ctrl+Arrow, Ctrl+Home/End, Page Up/Down, Home/End in the row-selection modes) that lands inside a collapsed group moves to the nearest visible row, looking in the jump's direction first. Changing `GroupBy` itself does not re-run the pipeline until `Data` changes or `ForceRerender()` is called.

### Mutating `Data` in place

Rows are addressed by index into the grid's own filtered snapshot, and nothing outside the grid controls when a render happens — so a host that removes rows from the list bound to `Data` can leave those indices describing a list that no longer exists, for one frame. Two things make that harmless:

- **The snapshot is the grid's own list.** With no filter and no sort the pipeline is a pass-through, and the grid copies the list rather than aliasing it. A host removal cannot shrink the snapshot out from under the row indices mid-render; at worst the grid paints one stale frame still showing the removed rows.
- **Row rendering is bounds-checked.** An index past the end of the snapshot renders nothing rather than throwing. This matters because a throw inside `BuildRenderTree` cannot be caught by the host page — on Blazor Server it tears down the circuit and takes the user's unsaved work with it.

The grid re-runs the pipeline itself as soon as it notices the new row count. That happens on the next parameter set, and immediately after these callbacks return:

| Callback | Re-pipes after the handler |
|---|---|
| `OnNewRow` | Yes — then moves the selection into the new row |
| `OnPasteNewRows` | Yes — then pastes the overflow into the new rows |
| `OnRowDrop` | Yes |
| `OnContextMenuItemClicked` | Yes |
| `OnKeyPressed` | Yes |
| `OnUpdate`, `OnPasted`, `OnSelectionChanged`, … | No — these do not change which rows exist |

So a "Delete Line(s)" or "Insert Line" handler on the context menu, or a Ctrl+Delete hotkey through `OnKeyPressed`, can mutate `Data` in place and stop there. In every case the selection is reconciled the same way a `Data` replacement reconciles it (remapped by `KeyProperty`, otherwise clamped), and `OnSelectionChanged` fires when that changed anything.

Outside those callbacks, any of the three supported ways to change the rows works:

- assign a new list to `Data` (reference change);
- mutate the bound list in place and let your own `StateHasChanged()` flow the parameter down (count change);
- mutate the bound list in place and call `ForceRerender()` to update the grid immediately — the only option that also catches values changed on existing rows, and the one to use before reading `VisibleItems`.

### JS interop during teardown

On Blazor Server the circuit's JS runtime is disposed the moment the browser goes away — before the components on it stop calling into it. Every interop call the grid makes (scrolling a cell into view, saving state to `localStorage`, positioning a popup, reading the clipboard) swallows `JSDisconnectedException` and `ObjectDisposedException` and returns a neutral result, so navigating away mid-operation is silent rather than an "Unhandled exception in circuit" in the host's logs. Real JS errors are not swallowed. If the circuit dies before the grid finishes initializing, the interop bridge is simply absent and every call site treats that as "do nothing".

---

## Keyboard navigation

Key events are handled at the grid container level. **All key handling is suppressed while a cell is being edited** — the edit input's `@onkeydown:stopPropagation` ensures editing keys never reach the grid handler. The same applies to the search and date boxes inside a column filter menu: keys typed there stay in the menu and never navigate or edit the grid behind it.

Key events that carry no key — browser autofill and password managers dispatch synthetic `keydown` events without one — are ignored entirely.

If there is no active selection when a navigation key is pressed, a selection is created at (0, 0) and the key has no further effect for that press.

### Navigation keys

| Key | Behavior |
|---|---|
| Arrow keys | Move selection one cell in that direction |
| Shift + Arrow | Extend selection (cursor moves, anchor stays) |
| Ctrl/⌘ + Arrow | Jump to edge of data block (see below) |
| Home | Jump to column 0 (row unchanged) |
| End | Jump to last column (row unchanged) |
| Ctrl/⌘ + Home | Jump to (0, 0) |
| Ctrl/⌘ + End | Jump to last cell |
| Shift + Home/End/Ctrl+Home/End | Extend selection to that target |
| Ctrl/⌘ + A | Select all cells (all rows and columns) |
| Ctrl/⌘ + D | Fill down — see [Fill down](#fill-down) |
| Page Up / Page Down | Move by the visible page height in rows; column unchanged |
| Tab | Move right; wraps to column 0 of the next row at the last column; wraps from last row back to first row. **Exception:** in the last visible column of the last row with `OnNewRow` registered, appends a row instead of wrapping — see [New-row append](#new-row-append). |
| Shift+Tab | Move left; wraps to last column of the previous row at column 0; wraps from first row back to last row. Never triggers `OnNewRow`. |
| Enter | Move down one row; **clamped at last row, no wrap**. While editing any cell: commit and move down. **Exception:** on the last row when `NewRowTriggers` includes `Enter`, appends a row instead. |
| Shift+Enter | Move up one row; clamped at row 0. While editing any cell: commit and move up. **Exception:** while editing a `MultiLine` cell, Shift+Enter inserts a newline and does not commit. Never triggers `OnNewRow`. |

All navigation scrolls the target cell into view via JS interop.

**.NET 11.** The .NET 11 `<Virtualize>` ignores scrolls it did not start, so a row outside its rendered window stays blank when the grid scrolls to it. This happens, for example, when the host appends a row while the grid is scrolled to the bottom and then calls `SelectCell` on it. On .NET 11, when the target row is not in the DOM after the scroll, the grid calls `Virtualize.ScrollToItemAsync` to render the row, then scrolls again for the header and the horizontal axis. Such a jump leaves the target row at the top of the view, or at the bottom when it is among the last rows. A scroll to a row that is already rendered is unchanged. .NET 8 and .NET 10 keep the plain JS scroll.

Page size is queried from JS (based on actual container height and `RowHeight`). If JS is not yet initialized, page size defaults to 10.

### Ctrl+Arrow edge-jumping

The algorithm matches Excel's behavior:

1. **On data (current cell is non-empty):** walk in the direction to the last contiguous non-empty cell in the block. If the current cell is already at the trailing edge of its block, fall through to step 2.
2. **On empty (or at trailing edge):** skip forward to the first non-empty cell found in that direction.
3. **If no non-empty cell found:** jump to the absolute edge (row 0 / last row / column 0 / last column).

A cell is "empty" if its value (from `Property ?? Display`) is null or its `ToString()` is whitespace-only.

### OnKeyPressed and unhandled keys

Every key the grid element receives while no cell editor is open is passed to the `OnKeyPressed` callback, if one is registered, **before** the grid's own handling. The callback may set `args.Handled = true` to claim the key: the grid then skips its built-in action for that press (so a host can give Ctrl+A Excel's block-then-sheet behaviour, or take over Ctrl+C). With `Handled` left `false`, the grid handles the key exactly as the table above describes.

Keys typed into an open cell editor never reach `OnKeyPressed`; they belong to the editor.

The browser default is suppressed the same way in both cases — the grid's document-level capture handler already prevents it for every key while the grid element is focused — so a claimed Ctrl+A does not select the page.

For a key the grid does not match (and that is not a printable character that would start editing) nothing else happens; the grid just re-renders so any side effects from the host are reflected. The same re-render follows a claimed key.

Delete with Ctrl/⌘ held is intentionally *not* handled internally (plain Delete clears the selection — see [Delete](#delete)), so `Ctrl/⌘+Delete` reaches `OnKeyPressed` with nothing to override, letting the host bind it to a custom action such as deleting the selected row.

---

## Editing

A column is editable when `Editable` is set (either at the column level or via the grid-level `Editable` parameter) and the grid has an `OnUpdate` handler. A get-only `Property` does not make a column read-only: the editor opens and `OnUpdate` receives the change, but `NxGridCellChange.Apply` is a no-op, so the host applies it. Set `Editable="false"` on columns the user must not edit.

### Editability

**Evaluation order for a direct edit attempt (F2, typing, double-click, checkbox click or Space):**

1. `OnUpdate` must be registered. Without it nothing is editable and nothing is raised.
2. Column `Editable` (or grid-level `Editable`) must be `true`, else the edit is blocked and `OnEditBlocked` fires with `Reason = ColumnReadOnly`.
3. `CellEditableGetter(row, column)` — if supplied and returns `false`, the edit is blocked and `OnEditBlocked` fires with `Reason = CellEditableGetter`.
4. `OnEditing` — fires if all prior checks passed. If `args.Cancel` is set to `true`, the edit is cancelled silently.

`OnEditBlocked` fires once per attempt, so typing into a blocked cell raises it on every keystroke; debounce in the host if needed. Double-clicking a read-only column raises `OnCellDoubleClicked` instead when that has a handler, and `OnEditBlocked` only when it doesn't. `BeginEditAsync` and new-row `BeginEdit` are silent no-ops on a blocked cell.

For bulk operations (paste, delete, Ctrl+Enter, Ctrl+D, drag-fill), editability is evaluated but `OnEditing` and `OnEditBlocked` are not — blocked cells are silently skipped.

### OnUpdating

`OnUpdating` is raised once before every operation that would raise `OnUpdate`, so one handler can guard them all — taking an edit lock, say, and refusing the change when it can't be had. It is awaited, and `args.Cancel = true` stops the operation.

| `Kind` | Raised | Refused |
|---|---|---|
| `Edit` | When an editor is about to open, after `OnEditing`. The commit does not raise it again. Keys typed while it runs are held for the editor (see [Typing across a commit](#typing-across-a-commit)). | No editor opens. |
| `Paste` | After the cells to write are worked out. | Nothing is written; the selection doesn't move. |
| `Cut` | For the paste that completes a cut — once for the whole move, source and destination. | Nothing is written and the cut stays pending. |
| `Clear` | Delete, after the cells to clear are worked out. | Nothing is cleared. |
| `Fill` | Ctrl+Enter, after the cells to fill are worked out. | The editor stays open; Enter still commits just its own cell. |
| `DragFill` | When the fill handle is released. | Nothing is filled and the selection doesn't grow. |
| `FillDown` | Ctrl/⌘+D, after the cells to fill are worked out. | Nothing is filled. |
| `CheckBox` | On a toggle, after `OnEditing`. | The value stays. |

`Rows` lists the rows that would change and `Columns` the distinct columns, both in display order. A paste that would append rows through `OnPasteNewRows` is the one exception: `OnUpdating` is raised **before** the append, so a refused paste adds no rows, and `Rows` can only list the existing rows from the paste origin down. An operation that would change nothing (every target cell read-only, say) raises neither event.

### Read-only cell styling

When `ShowReadOnlyStyling` is `true` (the default) and the grid has an `OnUpdate` handler, any cell that fails the column-level `Editable` check or is blocked by `CellEditableGetter` is tinted with the `--nx-grid-readonly-bg` CSS variable — no configuration needed per column. This lets users see which cells accept input without double-clicking around to find out. The default is a neutral mid-grey semi-transparent overlay, which darkens light surfaces and lightens dark surfaces automatically — no separate light/dark default is needed. The tint is painted as a `background-image`, not `background-color`, so it composites on top of whatever's already there (row striping, the selection highlight) instead of replacing it — a readonly cell that gets selected still shows the normal selection color, just with the tint layered over it. A background from the grid's `CellStyle` callback always takes precedence over the tint (it is skipped entirely for that cell). Frozen columns are tinted the same as unfrozen ones; the tint sits over the frozen cell's opaque background, so scrolled content never shows through. If the grid has no `OnUpdate` handler at all, no cell is editable, so the tint is skipped everywhere rather than greying out the whole grid. Set `ShowReadOnlyStyling="false"` to disable this and style read-only cells manually.

### Entering edit mode

| Trigger | Initial edit value |
|---|---|
| F2 | Existing cell value (cursor at end) |
| Double-click | Existing cell value (cursor at end) |
| Any printable character | That character only (existing value replaced) |

Modifier keys (Ctrl, Alt, Meta) suppress the printable-character trigger, so Ctrl+C does not open the editor. A `CheckBox` column never opens one from a printable key. Characters typed after the first one but before the editor has mounted and taken focus (one server round-trip on Blazor Server) still reach the grid, and are appended to the edit value rather than dropped. Enter, Shift+Enter, Tab, Shift+Tab, Escape, the arrows and F2 pressed in that window act exactly as they would in the editor, so a fast `5` Enter commits and moves down. Keys the editor leaves to the browser are dropped in that window: Backspace, Delete, Ctrl+C and the like, and Shift+Enter in a `MultiLine` cell.

### Committing an edit

| Trigger | Post-commit navigation |
|---|---|
| Enter | Move down one row (clamped, no wrap) |
| Shift+Enter | Move up one row (clamped, no wrap) |
| Tab | Move right (wraps like the Tab navigation key) |
| Shift+Tab | Move left (wraps like the Shift+Tab navigation key) |
| Arrow key (see below) | Move one cell in that direction |
| Click another cell | No navigation; selection moves to the clicked cell |
| Focus leaves the grid | No navigation; the edit commits without returning focus to the grid |
| `CommitEditAsync()` | No navigation; the selection anchor stays on the edited cell |

**Programmatic commit.** `CommitEditAsync()` commits any in-progress edit through the same pipeline as a keyboard commit (math expression evaluation, `Format`/`TryParse` parsing, `OnUpdate`) for every editor type — plain input, textarea, combo box (committed exactly as Enter with a closed dropdown: an exact `Text`/selected-item match commits its `Id`, otherwise the edit cancels, or commits the typed text with `ComboBoxAllowCustom`), and date picker (calendar closes). It is a no-op when no editor is open, and when a commit is already in flight (e.g. one triggered by focus loss) it awaits that commit instead of starting a second one, so `OnUpdate` fires exactly once per edit. The returned task completes only after `OnUpdate` has finished — call it first in a Save handler that lives outside the grid, then read the model.

**Enter mode and edit mode.** Every edit is in one of Excel's two modes, which decide what the arrow keys do:

- **Enter mode** — arrows belong to the grid: they commit the edit and move the selection (or, in edit-pick mode, point at cells; see below). An edit starts in enter mode when it was initiated by **typing a printable character**, or by **double-click on an empty cell**.
- **Edit mode** — arrows move the caret within the text. An edit starts in edit mode when it was initiated by **F2**, or by **double-click on a cell that already had content**.

**F2 while editing toggles between the two.** Type `12`, press F2, and the arrows move the caret; press F2 again and they commit and move. Toggling also ends any live pick (see below).

On commit, `OnUpdate` is called with an `NxGridUpdateArgs<T>`. When `MathExpression = true` on the column, the raw input string is evaluated as an arithmetic expression before type-parsing runs (see [Math expression evaluation](#math-expression-evaluation)). `args.Rows` contains one `NxGridRowChange<T>` per affected row, each with a `Changes` list of `NxGridCellChange<T>`. The `NewValue` on each change is already parsed to the property's CLR type when `Property` points to a supported type; `Apply(T row)` writes it back. The host is responsible for persisting. After `OnUpdate` returns, focus returns to the grid container.

**Data or columns changing under an open editor.** If the host changes `Data`, a sort or filter re-runs, or columns are shown or hidden while an editor is open, the editor follows its row (by reference, then `KeyProperty`) and its column, and the typed value commits to them. If the row is gone — removed or filtered out — or the column is hidden or removed, the editor closes and the typed value is discarded; neither `OnUpdate` nor `OnEditCancelled` fires.

#### Closing before OnUpdate

By default the editor stays open while `OnUpdate` is awaited, showing the value being committed. A handler that asks the user to confirm therefore draws its prompt over a live editor, and the edit looks uncommitted until the prompt is answered. Set `CloseEditorBeforeUpdate="true"` on the grid to reverse the order for typed commits and Ctrl+Enter fills:

1. The editor closes, the selection moves as the commit key dictates, and focus returns to the grid — so Enter and the arrows work once the prompt is gone.
2. `OnUpdate` is awaited. The cell shows its **old** value meanwhile; if the handler declines to apply the change, that is where it stays.
3. The grid re-renders, showing whatever the handler applied.

While `OnUpdate` is pending no new editor opens. Keys typed meanwhile are held and replayed once it returns (see [Typing across a commit](#typing-across-a-commit)); a double-click is ignored. `CommitEditAsync()` still completes only after `OnUpdate` has finished. With the editor closed first, `OnSelectionChanged` for the post-commit move fires before `OnUpdate` rather than after it.

#### Typing across a commit

A commit started by a key (Enter, Tab, an arrow, or the Enter/Tab that adds a new row) takes one server round trip plus however long `OnUpdate` runs. Keys pressed in that time would otherwise land in the editor being closed, or on a grid that opens no editor yet, and be lost. An edit started by a key (a typed character or F2) likewise waits on `OnEditing` and `OnUpdating` before its editor opens — a database round trip when `OnUpdating` takes an edit lock. Keys pressed in that time would otherwise start a second edit, asking the host again, or move the selection before the editor opened. The grid holds them and, once the commit, any new row or the editor opening has settled, replays them in order as if they had just been pressed. Keying `W12` Enter `W13` Enter at full speed therefore fills two cells, however long the first edit's lock takes.

Space on a checkbox cell is held over in the same way: keys pressed while its `OnEditing`, `OnUpdating` and `OnUpdate` run are replayed once they return. Space pressed twice therefore toggles the cell there and back, and Space, ↓, Space ticks two rows with the handlers running one after the other. A refused toggle does not discard the keys behind it, since each acts on its own.

Held keys are discarded instead of replayed when:

- the commit was refused because a combo column's text matched no item: the selection did not move, so they would land in the same cell;
- the edit they followed was refused (`OnEditing` or `OnUpdating` set `Cancel`): no editor opened for them;
- they have been held for more than 2 seconds, as when `OnUpdate` waits on a dialog: by then they are unlikely to be meant for the grid.

Keys pressed during a commit that a click or `CommitEditAsync()` started are not held; no editor opens for them until `OnUpdate` returns. Nor are keys pressed while an edit that a double-click or `BeginEditAsync` started waits on the host: a typed character opens no second editor, and other keys act on the grid at once. Keys pressed while a clicked checkbox's toggle is pending act at once too.

### Date and time entry

Typed text, paste, Ctrl+Enter and Ctrl+D all go through the same parser. A `DateTime` column is **date-only** when its `Format` (or `[DisplayFormat]`) has no hour (`h`/`H`) — or is a date standard format: `d`, `D`, `M`, `Y` — or, with no format at all, when `DatePicker` is set (it shows the short date). Every other `DateTime` column, including one with no format, carries a time.

| Column | Parse order |
|---|---|
| Date-only | `Format` exactly → date shorthand → `DateTime.TryParse`. The committed value never has a time of day: `5/3/26 8:30 AM` commits May 3 at midnight. |
| Date and time | `Format` exactly → `DateTime.TryParse` → time shorthand (keeps the cell's date, or today) → date shorthand |
| `TimeOnly` | `Format` exactly → `TimeOnly.TryParse` → time shorthand |

**Date shorthand** — month and day in the current culture's short-date order (month first in en-US, day first in de-DE), with an optional leading day name that is dropped, not checked:

| Typed (en-US) | Result |
|---|---|
| `0503` | May 3, this year |
| `050327` | May 3, 2027 |
| `05032027` | May 3, 2027 |
| `5/3`, `5-3` | May 3, this year |
| `5/3/27`, `05-03-2027` | May 3, 2027 |
| `wed 5/3` | May 3, this year |

An impossible date (`1332`, `0231`) is rejected like any other unparseable text, and the edit reverts.

**Time shorthand** — `H`, `HH`, `HMM` or `HHMM` with an optional `a`/`am`/`p`/`pm`: `8p` is 8:00 PM, `830a` is 8:30 AM, `1230` is 12:30 PM. Without a suffix, 12 and 1–4 are PM and 5–11 are AM. On a date-only column time shorthand is not tried, so `0830` is August 30, not 8:30 today.

### Edit-pick mode and keyboard pointing

When `EditPickPredicate` is set and returns `true` for the current edit value (typically `v => v.StartsWith("=")`), the edit is in **edit-pick mode**. Clicking or click-dragging other cells no longer commits the edit; on mouseup the grid draws a pick box over the range and fires `OnCellPickedWhileEditing`. The host formats the reference and writes it into the editor with `SetEditValue`. The grid never interprets the text.

**Point mode** is edit-pick mode while the edit is in enter mode. The arrow keys then point instead of committing, and the caret never moves:

| Input | Result |
|---|---|
| Arrow, no live pick | Picks the cell one step from the cell being edited |
| Arrow, live pick | Moves the pick one step; a range collapses to its anchor cell first |
| Shift + arrow | Extends the live pick from its anchor (with no live pick, a plain one-step pick) |
| Typing anything | Anchors the pick; the next pick starts a new reference from the edited cell |
| F2 | Switches to edit mode: arrows move the caret and pointing stops until F2 is pressed again |
| Enter, Tab, Escape | Commit or cancel as usual |

Picks are clamped to the grid and the picked cell is scrolled into view. Date-picker, colour-picker and combo columns keep their own arrow handling ahead of pointing. In the DOM, the grid carries `nx-grid-point-mode` while pointing, which the capture-phase key handler uses to suppress the browser's caret movement for every arrow.

**`ReplacesPrevious`.** A pick is *live* from the moment it fires until the user types into the editor. A pick made while one is live — an arrow moving it, or a second click with no typing between — reports `ReplacesPrevious = true`, and the host overwrites the reference it inserted last time instead of appending. This is the same rule for mouse and keyboard, so clicking A1 and then B7 yields `=B7` rather than `=A1B7`.

### New-row append

When `OnNewRow` is registered, navigating forward off the last row appends a row instead of wrapping (Tab) or clamping (Enter). This is opt-in: without the callback, Tab and Enter behave exactly as documented under [Navigation keys](#navigation-keys).

**Gating.** All of the following must hold, or the keystroke navigates normally:

- `OnNewRow` has a delegate.
- `OnUpdate` has a delegate and at least one visible column is editable — i.e. there is a data-entry flow to continue.
- `SelectionMode` is not `None`.
- The filtered data has at least one row (an empty grid has no last row — seed the first row from a toolbar button or the context menu).
- No append is already in flight. A held Tab repeats faster than an async host handler completes; repeats arriving mid-sequence are dropped, so one completed keystroke appends exactly one row.

**Trigger cell.** The **last visible column of the last row**. The cell does not have to be editable — a computed trailing column is a fine place to Tab out of. Hidden columns are excluded, so hiding the trailing column moves the trigger to whatever becomes last. Because the trigger sits on the last cell, the append replaces only the last-row-to-first-row wrap: Tab in the last column of any other row still wraps to the next row, Tab elsewhere still moves right, and every cell stays reachable.

Tab fires only from the trigger cell of the last row. Enter, when enabled via `NewRowTriggers`, fires from any column on the last row, since it navigates vertically and has no meaningful trigger column. Shift+Tab and Shift+Enter never fire it.

In `MultiRow` / `SingleRow` mode there is no column cursor, so Tab from any column of the last row fires the append and the whole new row is selected afterward; `args.BeginEdit` is ignored.

**Sequence.** The grid runs these steps in order:

1. **Commit.** Any in-progress edit is committed through the normal pipeline — math-expression evaluation, `Format`/`TryParse` parsing, `OnUpdate` — without moving the selection. The host therefore always sees committed data before step 2. Nothing is committed when the keystroke came from a non-editing cell.
2. **Callback.** `OnNewRow` is invoked and **awaited**, so an async handler (validation, a server round-trip) completes before the grid moves anything.
3. **Re-pipe.** `ApplyFilterAndSort()` runs, because the host mutated `Data` in place and `OnParametersSet` would not see a reference change. The grid also syncs its internal data marker so the next parameter set does not repeat the work.
4. **Move.** The selection moves into the target row and keyboard focus returns to the grid container.
5. **Scroll.** The target cell is scrolled into view, exactly as ordinary navigation does — so type → Tab → type keeps working past the bottom of the viewport. The scroll runs after the render that adds the row, so it measures the real geometry (including variable row heights in a `MultiLine` grid) rather than the pre-append layout. The target follows `args.FocusRow`/`args.FocusColumn`; it is not assumed to be the last row.

**Target row.** `args.FocusRow` when the handler set one (resolved by reference, falling back to `KeyProperty` value equality); otherwise the last row in the filtered data — but only if the row count actually grew. If the handler appended nothing, or set a `FocusRow` that is filtered out of the current view, the grid leaves the selection where it is, re-renders, and returns without throwing.

Set `FocusRow` explicitly whenever a sort is active: a blank appended row rarely sorts to the end.

**Target column.** `args.FocusColumn` when the handler set one and the column is visible in this grid. Otherwise the default follows the shape of the keystroke:

- **Tab** — the first editable visible column (column 0 when none is editable). Tab wrapped to a new line, so entry restarts at the left.
- **Enter** — the column the keystroke came from, editable or not, clamped to the visible-column range in case columns changed during the callback. Enter moved straight down, so staying put matches plain Enter navigation.

In the row-selection modes the whole row is selected and the column is irrelevant.

**Edit mode.** Default is select-only — the cursor lands on the cell and the user's next printable keystroke starts the edit, matching how the rest of the grid behaves. Set `args.BeginEdit = true` in the handler to open the editor immediately instead.

### Cancelling an edit

Escape cancels the edit. `OnUpdate` is never called. The data is unchanged because the model was never mutated during editing — `editValue` is a separate field. Focus returns to the grid.

### Multi-line cells

When any visible column has `MultiLine = true`, **all** editable columns in the grid use `<textarea>` editors:

- **`MultiLine` columns** — auto-growing `<textarea>` (expands vertically as content is typed).
- **Non-`MultiLine` columns in the same grid** — fixed single-line `<textarea>` (`white-space: nowrap; resize: none; overflow: hidden`), sized to fill the full row height. This ensures text is top-aligned even in tall rows, which a plain `<input>` cannot do. These cells do not accept newlines.
- **Grids with no `MultiLine` columns** — all editors remain plain `<input>` elements.

Several behaviors differ from single-line editing in a `MultiLine` column specifically:

**Shift+Enter:** inserts a newline character into the textarea instead of committing. All other commit/cancel/fill keys behave identically to single-line cells: Enter commits and moves down, Tab commits and moves right, Shift+Tab commits and moves left, Ctrl+Enter fills the selection, Escape cancels.

**Real-time row height:** as the user types, the row expands and contracts immediately. An invisible `visibility:hidden` span holding the current edit value sits behind the textarea as a layout anchor, so the row height is driven by the text content rather than the textarea itself (which is absolutely positioned). A trailing newline is handled by appending a Unicode zero-width space to the anchor so the empty final line is fully accounted for.

**Virtualization is off:** any grid containing at least one `MultiLine` column (or a `RowHeightGetter`) switches to `@foreach` rendering for all rows. `scrollCellIntoView`, PageUp/PageDown, the fill handle, drag-fill and row drag-drop then measure real DOM `offsetTop`/`offsetHeight` instead of computing `rowIndex × RowHeight`.

**Single-line cells in a multiline grid:** non-multiline columns in the same grid render their edit control as a `<textarea>` styled for single-line use (`white-space: nowrap; resize: none; overflow: hidden`) rather than a plain `<input>`. This ensures the text is top-aligned inside the cell, matching view mode, and that the editor fills the full (potentially tall) row height.

### Edit mode and mouse clicks

If a cell is clicked while another cell is being edited, the edit is committed first (moving selection to the clicked cell), not cancelled.

---

## Math expression evaluation

When `MathExpression = true` on an editable column, the commit sequence has an extra step before type-parsing:

1. The raw `editValue` string (what the user typed) is passed to an arithmetic evaluator (`DataTable.Compute`).
2. If evaluation produces a finite number, that number is converted to a string using the current thread culture (the same culture used by the downstream type parsers) and replaces the raw input.
3. Type-parsing then runs on the (possibly replaced) string exactly as normal: `int.TryParse`, `decimal.TryParse`, etc. If parsing fails for the evaluated result (e.g. `"4.5"` into an `int` column), the result string is passed to `OnUpdate` as a raw string — the same fallback as any un-parseable typed value.
4. If evaluation fails for any reason (syntax error, division by zero, `Infinity`, or `NaN`), the raw input string is used unchanged. No error is surfaced; the behavior is identical to a column without `MathExpression`.

**Operator support:** `+`, `-`, `*`, `/`, parentheses for grouping, unary negation (e.g. `-5`). Whitespace between tokens is ignored. No functions (`sqrt`, `round`, etc.).

**Evaluation scope:** math evaluation runs inside `ParseAndBuildApply` on `NxGridColumn<T>`, so it applies to all paths that call that method:

- Single-cell typed commit (Enter, Tab, click away)
- Ctrl+Enter fill (applying one value to many cells)
- Ctrl/⌘+D fill down — after `TransformPastedValue` runs, as for paste
- Paste via `Ctrl/⌘+V` — after `TransformPastedValue` runs (i.e. `TransformPastedValue` receives the raw pasted text; math evaluation runs on its output)

Plain numbers pass through transparently: `"24"` evaluates to `"24"` and is then parsed as `int` `24`.

---

## Selection math status bar

When `EnableSelectionMath = true`, a `<div class="nx-grid-status-bar">` is rendered inside the grid container, `position: sticky; bottom: 0`, so it stays at the bottom of the visible area without vertical scrolling.

The bar is hidden when `selectedRange` is `null` (no selection). When a selection exists, `ComputeSelectionMath()` iterates every cell in the range using `visibleColumns` and `filteredData`:

- **Count** — total cells in the selection rectangle (`rowCount × colCount`). Includes non-numeric cells.
- **NumericCount** — cells where `EffectiveValueGetter` returns a value that `Convert.ToDouble` can convert to a finite number.
- **Sum** — sum of those numeric cell values.
- **Avg** — `Sum / NumericCount`. Only shown when `NumericCount > 0`.

Sum and Avg are hidden when the selection contains no numeric cells (e.g. a selection consisting entirely of string columns). Count is always shown.

Sum and Avg are formatted with `"N2"` (two decimal places, current culture). Count is an integer.

The computation runs during each Blazor render triggered by `StateHasChanged`. Because `StateHasChanged` is already called on every selection change (mouse, keyboard, or programmatic), no additional observer wiring is required.

---

## Combo box

Combo box editing applies to columns that have `ComboBoxSource` set. The behavior differs from plain text editing:

**Opening the dropdown:**

| Trigger | Dropdown opens? |
|---|---|
| F2 | No — edit mode with existing value, dropdown stays closed |
| Double-click | No — edit mode with existing value, dropdown stays closed |
| Typing a character | Yes — dropdown opens and filters immediately |
| Down Arrow (while editing) | Yes — opens (or if already open, moves highlight down) |
| ▾ button click | Toggles; opens showing all options unfiltered |

**Filtering:** options are filtered case-insensitively by the current `editValue`. An option matches when the edit value is contained in its `Text` **or** in its `SearchText` (extra matchable text supplied via the `searchText` selector on the `FixedList`/`VariableList` factories — e.g. a description; it is never rendered and never committed). Matches keep their original source order. When the combo button is used to open the dropdown, all options are shown regardless of the current edit value. "No matches" is displayed when the filter returns an empty list.

`ComboBoxSource` is called fresh on each open, so the list can be dynamic.

**Positioning:** the dropdown opens below the cell. When there is not enough room below (the cell is near the bottom of the viewport), it flips up and opens above the cell instead. It is also clamped horizontally so it never runs off the right or left edge. Like every measured popup, it is rendered `visibility:hidden` on the pass that inserts it and becomes visible only once JS has measured the cell — see [Measured before shown](#measured-before-shown). Without that, opening a second dropdown would paint it at the *previous* dropdown's position for one frame.

The dropdown is measured once, when it opens — typing does not re-measure it. What keeps it attached to its cell as the option list shrinks and grows is which *edge* is anchored: opened below, its top edge stays at the bottom of the cell and the list grows downward; opened above, its **bottom** edge stays at the top of the cell and the list grows upward. Filtering a list that opened above down to a single option therefore leaves that option directly over the cell, rather than hanging from where the top of the unfiltered list used to be. The dropdown is also capped to the room left on whichever side it opened on, so a list that grows back (after a backspace) scrolls inside the popup instead of running off the screen edge. See [Popup placement](#popup-placement).

**Width:** the dropdown matches its cell's width, with a floor of 150 px — or of `ComboBoxMinWidth` when the column sets one, so a narrow column can list long option text without being widened. The floor is capped to the space available, so a minimum wider than the window still leaves the popup fully visible.

### Virtualization

Once the filtered option list reaches the column's `ComboBoxVirtualizeThreshold` (200 by default), the dropdown renders through `<Virtualize>` and builds only the rows in view. Open time then stops tracking option count: a 20,000-option list opens as fast as a five-option one. Shorter lists render in full, exactly as before.

Virtualization scrolls by row index, which requires every row to occupy the same height. That height is arrived at without the column having to declare it:

1. The pass that measures the popup's position also measures the tallest row in the DOM. It renders a batch of real rows to do so — `<Virtualize>` builds nothing on its own first pass, so it cannot supply the measurement itself. That pass is the one that is already `visibility:hidden` (see [Measured before shown](#measured-before-shown)), so a partial list is never on screen.
2. The next pass switches to `<Virtualize>` and pins every row to the measured height.
3. The height is cached on the column, so later opens are virtualized from their first pass.

A taller `ComboBoxItemTemplate` is therefore honoured automatically. Set `ComboBoxItemHeight` to declare the height and skip the measuring pass, or to override it.

**Rows of differing heights.** A template that renders a subtitle for some items and not others produces more than one natural row height, and a virtualized list can only have one. Every row is pinned to the tallest height measured, so shorter rows appear padded rather than clipped and the list stays exactly as tall as its scrollbar claims. The measurement only ever grows: rows are measured by content height as well as box height, so a row whose content overflows the current pin reveals that on the next open and raises it. Only the rows that have been rendered can be measured, so a taller variant that never appeared in the probe batch is not accounted for until it does — declare `ComboBoxItemHeight` when that matters. When rows must genuinely keep their own heights, raise `ComboBoxVirtualizeThreshold` above the option count instead: that list keeps rendering in full and nothing is pinned.

If the measurement never arrives (the JS module failed to load), the rows are left unpinned at their natural heights and `<Virtualize>` runs on its own estimate, which it corrects from the rows it renders. The list is still virtualized and still scrolls; only the row-height guarantee is gone.

**No scroll anchoring.** The dropdown — like the grid body and the column menu's filter value list, the other two virtualized scrollers — sets `overflow-anchor: none` in the stylesheet. A virtualized list works by resizing spacer divs above and below the rows in view, which is exactly the change the browser's scroll anchoring exists to compensate for, and it compensates by moving the scroll offset; `<Virtualize>` then reads that as a scroll and answers with another spacer change. Left enabled, the two keep each other going, so a wheel flick that outran the renderer left the list scrolling on by itself at several rows a frame until it reached the end of the options. `<Virtualize>` opts out of anchoring itself, but only as an inline style on the scroll container, which is dropped whenever Blazor rewrites that element's `style` attribute — as the pass that positions the popup does on every open after the first. The stylesheet is what makes the opt-out hold.

**Keyboard while dropdown is open:**

| Key | Behavior |
|---|---|
| Down Arrow | Moves highlight down (clamps at last item) — from the auto-highlighted first match, one press reaches the second |
| Up Arrow | Moves highlight up (clamps at index 0; with `ComboBoxAllowCustom`, continues to no highlight) |
| Enter | Selects the highlighted item, then commits; commits the current text if nothing is highlighted |
| Tab | Same as Enter |
| Escape | Closes dropdown, stays in edit mode; a second Escape then cancels the edit |

**The first match is highlighted as you type.** Every keystroke re-filters the list and highlights the option Enter would commit, so typing `Eng` and pressing Enter commits Engineering without arrowing to it first, and one Down Arrow reaches the *second* match rather than the first. An exact `Text`/`Id` match anywhere in the filtered list is highlighted in preference to list order, so a value that is itself another option's prefix still commits itself. Nothing is highlighted while the edit value is empty — Enter on a cell cleared with Backspace cancels the edit rather than committing the first option in the list — and typing text that matches nothing cancels as before. Opening the dropdown with the ▾ button or Down Arrow shows the list with nothing highlighted, since neither implies an option.

Moving the highlight scrolls it into view. In a virtualized list the highlighted row may not be in the DOM at all, so its offset is computed from the pinned row height rather than measured; assigning the dropdown's `scrollTop` then makes `<Virtualize>` render the window containing it.

**Mouse:** clicking a dropdown item commits that value immediately. The mousedown event is preventDefault'd to prevent the input from losing focus before the click is processed.

### Free-text entry

By default a combo commits only values from its list. Set `ComboBoxAllowCustom="true"` when the list is a set of suggestions and the user must also be able to enter a new value:

- **No highlight on a partial match.** The list still filters as the user types, but only an exact `Text`/`Id` match is highlighted. Typing `W00` with `W001` listed and pressing Enter commits `W00`.
- **Arrow to pick.** Down Arrow highlights a suggestion; Up Arrow from the first option returns to no highlight, so Enter commits the typed text again.
- **Commit.** Enter or Tab commits the highlighted option if there is one. Otherwise text equal to an option's `Text` commits that option's `Id` (typing "Yes" into a Key/Value list still stores the key), and any other text — including an empty editor — is committed as typed and parsed like a paste. An empty editor on a `Nullable` column clears the cell. `CommitEditAsync()` follows the same rule.
- **Display.** A fixed-list cell whose value matches no `Id` shows the raw value, so a custom entry appears as typed.

The setting is per column and applies to `FixedList` and `VariableList` sources alike.

### Enum columns

A column whose `Property` is an enum (or nullable enum) edits through a combo box without a `ComboBoxSource`. The grid builds one from the enum's members, `Id` the member name, `Text` its `[Display(Name)]`, else its `[Description]`, else the member name. On a nullable enum column with `Nullable="true"` the list starts with a blank option that clears the cell.

Two more `[Display]` properties shape the list:

- **`[Display(Order = n)]`** sorts members by `n`, ascending. Members without an `Order` follow in declaration order; ties keep declaration order. With no `Order` anywhere the list is in declaration order.
- **`[Display(AutoGenerateField = false)]`** leaves a member out of the list. A row holding it still shows its label, and the filter panel still lists it, but it can't be typed, pasted or filled, by name, label or number: the text is treated as unmatched. Delete still writes it when it is the default; see below.

Typed, pasted, filled and Ctrl+Enter text is parsed to the enum, ignoring case: the member name (`DoubleTee`), its label from `[Display(Name)]` or `[Description]` (`Double Tee`), or a defined numeric value (`1`). Text that is none of these reaches `OnUpdate` as the raw string with a no-op `Apply`, as an unparseable number or date does, so the cell keeps its value.

- **Delete** writes `default(TEnum)` on a non-nullable enum column, hidden or not, and `null` on a nullable one. Cut resets source cells the same way.
- **`[Flags]` enums** get no dropdown, and Delete leaves them unchanged.
- **An explicit `ComboBoxSource` wins** — the generated list, its order and its hidden members don't apply. With an `Id` of the member name or numeric value, its commits parse the same way, hidden members included.
- **Column sort and the filter panel** are unaffected by `Order`: sort follows the enum's values, and the filter panel lists labels alphabetically, as on every column.

### Bool columns

A `bool` or `bool?` column shows `Yes` / `No` (blank for `null`) in cells, copied text, filter labels and column fit, and edits through a `Yes` / `No` combo box. On a `bool?` column with `Nullable="true"` the list starts with a blank option that clears the cell.

Typed, pasted, filled and Ctrl+Enter text parses to the bool, ignoring case: text starting with `y` or `n`, `true` / `false`, or `1` / `0`. Anything else (`maybe`) reaches `OnUpdate` as the raw string with a no-op `Apply`, so the cell keeps its value. Copied `Yes` / `No` therefore pastes back.

- **`CheckBox="true"`** keeps the checkbox and gets no dropdown; its copied text and filter labels are `Yes` / `No`.
- **An explicit `Display` or `ComboBoxSource` wins.**
- **Delete** does nothing on a `bool` column and clears a `bool?` column.

---

## Date picker

Date picker editing applies to columns that have `DatePicker = true` set. The column should have `Property` pointing to a `DateTime` or `DateTime?` property, and `Editable` must be enabled (directly on the column or via the grid-level `Editable` parameter).

**Opening the calendar:**

| Trigger | Calendar opens? |
|---|---|
| F2 | No — edit mode with formatted date in the input; calendar stays closed |
| Double-click | No — edit mode with formatted date in the input; calendar stays closed |
| Typing a character | No — edit mode starts, typed character replaces the value; calendar stays closed |
| Calendar button click | Toggles the calendar popup |
| Down Arrow (while editing, calendar closed) | Yes — opens and positions the calendar |

**Date display format:**

When `Format` is set (e.g. `"MM/dd/yyyy"`), that format is used:
- In the non-editing cell (read-only display)
- To pre-populate the editor when F2 or double-click opens it
- As the first parse format on commit (before falling back to `DateTime.TryParse`)

When `Format` is not set, the thread's current culture short-date pattern is used.

**Typing a date:**

The user can type any date string into the text input, including shorthand such as `0503` or `wed 5/3`. On commit, the grid tries `Format` first (if set) via `DateTime.TryParseExact`, then date shorthand, then `DateTime.TryParse` — see [Date and time entry](#date-and-time-entry). Unrecognizable strings are passed to `OnUpdate` as raw strings (same as any un-parseable typed value).

**Keyboard while calendar is open:**

| Key | Behavior |
|---|---|
| Left Arrow | Move highlighted day back one day; auto-advances view month |
| Right Arrow | Move highlighted day forward one day; auto-advances view month |
| Down Arrow | Move highlighted day forward one week |
| Up Arrow | Move highlighted day back one week |
| Page Down | Advance view month by one; shift highlighted date by the same amount |
| Page Up | Go back view month by one; shift highlighted date by the same amount |
| Enter | Commit the highlighted date and close the calendar |
| Escape | Close the calendar (stays in edit mode); a second Escape cancels the edit |

When the highlight moves past the last day of the current view month, the view auto-advances. Moving before the first day auto-retreats. Page Up/Down shift the highlight by the same number of months so it stays on the same day-of-month where possible.

**Mouse:**

Clicking a day cell commits that date immediately and closes the calendar. The mousedown event on the calendar popup is stopPropagation'd to prevent the input from losing focus.

**Positioning:** the calendar opens below the cell. When there is not enough room below (the cell is near the bottom of the viewport), it flips up and opens above the cell instead. It is also clamped horizontally so it never runs off the right or left edge. The color picker and combo dropdown follow the same rules. The browser window is the boundary even when the grid is inside a dialog — see [Popups inside dialogs and transformed containers](#popups-inside-dialogs-and-transformed-containers).

**Idle calendar button:**

When a date picker column cell is the selection anchor and is editable (but not yet in edit mode), a faint calendar icon button appears in the cell. Clicking it enters edit mode and opens the calendar in one action.

**Commit:**

When a date is committed (by clicking a day or pressing Enter on the highlighted date), the formatted date string is written into `editValue`, the calendar closes, and the commit flow runs exactly as if the user had typed that value. `OnUpdate` is called with `NewValue` as a parsed `DateTime`.

---

## Fill down

Ctrl/⌘+D copies each selected column's cell in the row the selection was started on (the anchor's row) into the rest of that column's selection. A selection made top-down fills down, as in Excel; one made bottom-up — click the row holding the value, Shift+click a row above — fills up, where Excel would still fill from the top. With a single row selected, each cell copies the cell above it instead; on the first row that does nothing. It needs an `OnUpdate` handler; without one the key only reaches `OnKeyPressed`.

- Values are copied, never extended as a series — use the fill handle for that ([Drag to fill](reference.md#drag-to-fill)).
- The source is the cell's copy text (`CopyGetter ?? Display ?? Property`) written through the paste pipeline: `TransformPastedValue` receives `(text, targetRow - sourceRow, 0)` — negative when filling up — combo text resolves to its `Id`, and the column parses it.
- Read-only columns and cells blocked by `CellEditableGetter` are skipped silently, as are cells covered by a span; a column whose source cell is covered is left alone.
- Each range of a multi-range selection fills on its own, from the row that range was started on.
- `OnUpdating` fires once with `Kind = FillDown`, then one `OnUpdate` with every changed row. The selection doesn't move.
- An `OnKeyPressed` handler that sets `args.Handled = true` for the key suppresses the fill.

Ctrl+Enter is the way to write one value into every selected cell.

---

## Delete

The Delete key (with no Ctrl/⌘ modifier) clears all cells in the current selection. `Ctrl/⌘+Delete` is left unhandled and forwarded to `OnKeyPressed` instead (see [OnKeyPressed and unhandled keys](#onkeypressed-and-unhandled-keys)). For each cell:

1. If the column is not editable, the cell is skipped.
2. If `CellEditableGetter` returns `false` for that cell, the cell is skipped.
3. The default value is determined by sampling the first non-null value in `filteredData` for that column (using `Property ?? Display`) to learn the underlying type:
   - Numeric types (`int`, `long`, `short`, `decimal`, `double`, `float`): default is `"0"`, or `null` if `Nullable = true`.
   - `string`: default is `""` (empty string).
   - Non-nullable enum without a `ComboBoxSource` (not `[Flags]`): `default(TEnum)`; see [Enum columns](#enum-columns).
   - No sample found or unrecognized type: default is `null`.

---

## Clipboard

### Copy (Ctrl/⌘+C or context menu)

Copies the current selection as tab-separated values (TSV), one row per line. Cell values come from `Display ?? Property` (the same value that is rendered), so the copied text matches what is displayed. The copy origin `(startRow, startCol)` is recorded for use during paste.

### Copy with formatting (context menu)

Writes the selection to the clipboard twice: as `text/plain`, identical to **Copy with headers**, and as `text/html`, a table that Excel, Outlook and Word paste with its colors. Ctrl/⌘+C, Cut and **Copy with headers** stay plain text, so a paste into Outlook brings a styled table only when it was asked for. Hidden by `ShowCopyWithFormatting="false"`.

The table always starts with a header row of column titles. Each cell holds the same text as the plain copy, HTML-encoded; line breaks stay inside the cell on an Excel paste. Numbers and dates carry their copied text, and Excel re-types them on paste. Cells between the ranges of a multi-range selection, and covered cells of a [span](#cell-spans), are empty cells, so the rectangle keeps its shape.

Each cell's inline style carries:

- **A 1px border** in `--nx-grid-border` and **2px 6px padding** on every cell, header and empty cells included, since Outlook and Word add neither of their own. Excel keeps the border as a cell border and ignores the padding.
- **Alignment** from the column's `Alignment` (checkbox columns center).
- From the `Style` of the grid's `CellStyle` result: `background-color`, `background` when it is a plain color, `color`, `font-weight`, `font-style` and `text-decoration`. Everything else — padding, the host's borders and `NxGridCellStyle.Border*`, gradients, images — is dropped.

Not copied: the selection color, row stripes, the read-only tint and the theme's default colors. A cell with no `CellStyle` pastes unstyled.

`var(--name)` and `var(--name, fallback)` are replaced with the grid root's computed value before the clipboard is written, because Excel and Outlook can't resolve variables. Rows that virtualization has not rendered resolve the same way, and the copied colors follow the active theme: a dark theme copies dark fills. A semi-transparent color pastes as its solid color.

Word and Outlook drop text color (but keep bold, italic and backgrounds) when they paste with **Merge Formatting**. To keep it, choose **Keep Source Formatting** from the Paste Options badge, or set File → Options → Advanced (in Outlook: Mail → Editor Options → Advanced) → **Pasting from other programs** → **Keep Source Formatting**.

When the browser has no `ClipboardItem`, only the plain text is written. `OnCopied` fires as for Copy; the cut mark is cleared.

### Cut (Ctrl/⌘+X or context menu)

Available only when the grid has an `OnUpdate` handler; otherwise Ctrl/⌘+X is forwarded to `OnKeyPressed` and the menu has no Cut item. Cut writes the clipboard exactly as Copy does (same TSV, same `OnCopied` callback) and draws a dashed marquee around the selection's bounding box. Nothing is cleared yet.

The mark is cleared by: any paste (whether or not it turns out to be the move), Escape (with no edit open), another copy or cut, and any re-run of the filter/sort pipeline (sort, filter, data change), since the marked row indices would no longer be meaningful.

### Paste (Ctrl/⌘+V)

Paste reads plain text from the clipboard and parses it as TSV (rows split on `\n`, cells split on `\t`). Paste skips cells that are not editable or where `CellEditableGetter` returns `false`.

**Paste after a cut** is a move. It is recognized only while the clipboard still holds the text the cut wrote; copying something else in another application first turns it back into an ordinary paste. On a move:

- `TransformPastedValue` receives `rowDelta = colDelta = 0`, so relative references are not shifted — `=C1+1` cut from A1 and pasted at A5 is still `=C1+1`.
- Each cut cell whose destination cell was actually written is reset to its column default (the same as the Delete key), in the same `OnUpdate` batch as the destination writes. A source cell that is also a destination keeps the pasted value. Source cells whose destination was read-only or off the grid are left alone, as is a source cell that `CellEditableGetter` blocks.
- `OnPasted` reports `WasCut = true`. A second paste of the same clipboard is an ordinary paste.

**Single-cell paste** (clipboard contains exactly one row and one column):

The single value is written to every cell in the current selection. If `TransformPastedValue` is set, it is called for each target cell as `(value, targetRow - copyOrigin.row, targetCol - copyOrigin.col)`, allowing formula-style reference adjustment.

**Multi-cell paste** (clipboard contains multiple rows or columns):

The paste origin is the top-left corner of the current selection. The clipboard grid is laid over the data starting at that origin. Cells outside the grid bounds are skipped — except rows past the last row when `OnPasteNewRows` appends rows for them (see [Paste appends rows](#paste-appends-rows)). `TransformPastedValue` is called with the delta from the copy origin to the paste origin (a fixed offset applied to all cells, not per-cell): `(value, pasteOriginRow - copyOrigin.row, pasteOriginCol - copyOrigin.col)`.

Afterward the pasted block is selected (clamped to the last row and last visible column; whole rows in `MultiRow`, the origin row only in `SingleRow`), replacing any multi-range selection, even if no cell was writable. `OnSelectionChanged` fires once, after `OnUpdate` and before `OnPasted`. The viewport does not scroll (unless rows were appended) and focus does not move. A single-cell paste leaves the selection as it was.

**Paste appends rows.** When `OnPasteNewRows` is registered, a multi-cell paste with more clipboard rows than exist from the origin down asks the host for the missing rows instead of skipping them. The trailing newline Excel and NxGrid's own copy append does not count as a row. It fires only when all of these hold; otherwise the overflow is skipped as above:

- `OnUpdate` has a delegate, at least one visible column is editable, and `SelectionMode` is not `None`.
- The paste is not a cut-paste. A move relocates existing cells; it does not create rows.
- No `OnPasteNewRows` or `OnNewRow` handler is already running.

The sequence:

1. `OnPasteNewRows` is awaited with `RowsNeeded` (the clipboard rows that do not fit), `OriginRow` and `OriginCol`. The host appends rows to `Data` and adds the same instances to `args.NewRows`.
2. The grid re-runs the filter/sort pipeline.
3. The clipboard is written through the normal path — `TransformPastedValue` (with the delta from before the append), parsing, the per-cell editable checks — into the rows from the origin down, then into `args.NewRows` in clipboard order. Targets are row instances, so a new row lands its clipboard row wherever a sort places it, and is written even if a filter hides it.
4. One `OnUpdate` carries the existing and new rows together.
5. The target rows that sit contiguously below the origin in the current view are selected — the whole block in an unsorted grid — and the bottom of that selection is scrolled into view.
6. `OnPasted` fires with `AddedRows` set.

Adding fewer rows than `RowsNeeded` pastes what fits and drops the rest; adding none is a refusal and the paste behaves as if the callback were not registered. Rows beyond `RowsNeeded` are appended but stay blank. Columns never grow — clipboard columns past the last visible column are still skipped.

---

## Column resize

Dragging the resize grip at the right edge of any column header initiates a JS-driven drag. `Resizable="false"` omits the grip entirely, so the column can be neither drag-resized nor double-click auto-sized, and it is skipped by a multi-column resize. A width saved under `StateKey` for a non-resizable column is ignored on restore. All column cells update live during the drag via a scoped `<style>` element injected into `document.head`; the style is removed only after Blazor commits the post-drag render, so there is no flash on release.

**Latency.** The drag runs entirely in the browser, measured from the press itself; .NET hears about it once, on release. On Blazor Server a slow connection delays only the commit, never the start, so a quick drag is never dropped or measured from an earlier press. Back-to-back drags each keep their own preview until the render for that drag lands, so a late render for one drag never removes or resurrects another's widths.

**Frozen columns during the drag.** When the resized column is frozen, any frozen column pinned to its right has its sticky `left` offset shifted by the same live width delta, so it stays flush against the resized column throughout the drag rather than overlapping it until release.

**Locking all columns on first resize.** The first time any column is resized, the grid switches permanently into *manual mode* for that page visit (and for future visits if `StateKey` is set). At that point every visible column's current rendered pixel width is captured and saved as `UserWidth`, not just the column being dragged. This prevents `flex-grow` columns from redistributing their widths unexpectedly after the drag.

**Selection during the drag.** A resize drag never changes the selection, however far the pointer wanders — over the rows, back onto the header, across the row-number gutter — so the set of columns the resize applies to is fixed at mousedown. Cell and header tooltips stay suppressed for the duration of the drag.

**Multi-column resize:** if the resized column is part of a "full column selection" (the selection spans from row 0 to the last row, and the column is within the selected column range), all selected columns with `Resizable="true"` are resized to the same new width simultaneously. All other visible columns are still locked at their pre-drag widths. This applies only in `Cell` selection mode: `SingleRow` and `MultiRow` cannot express a column selection, so there a drag always resizes the dragged column alone, even when every row is selected.

After resize, `OnColumnResized` fires once per *explicitly* resized column (the dragged column, plus any co-selected columns) with `args.ColumnIndex` and `args.NewWidth`. It does not fire for columns that were merely locked.

**`UserWidth`** is set on a column object after a user drag (or when all columns are locked on first resize). Once set, `width` is pinned to `UserWidth`. `MinWidth` and `MaxWidth` remain active as hard floors and ceilings even after a user resize.

---

## Row gutter

The gutter is the sticky cell at the left of every row, `RowGutterWidth` px wide (default 32), plus the corner cell above it in the header and an empty cell in the footer row. `RowGutter` picks what it shows: nothing, a 1-based row number, or a drag handle. `Hidden` omits the cell entirely, and every width sum, frozen offset and resize `nth-child` then starts at column one.

**Template.** `RowGutterTemplate` renders inside the gutter cell in `Numbers` and `Blank` mode, in place of the number or the empty cell. The cell keeps its class (`nx-grid-row-number` in `Numbers` mode, which centers and shrinks the content; bare in `Blank` mode), background, borders, sticky positioning and height, so a template only supplies content. `Hidden` still renders no gutter. A grid declared `DragHandle` never renders the template, including while a sort or filter has downgraded it to a blank gutter.

**Mouse.** The grid owns pointer events on the gutter cell: with `HeaderClickSelects`, mousedown selects the row and dragging across gutter cells extends the selection, exactly as without a template. A template element that stops propagation (a button, a link) takes its own click and gives up the grid's, the same rule a column `Template` lives by. The row-resize grip is a positioned element rendered after the template content, so it paints above it along the bottom edge; template content that positions itself with a `z-index` can cover it.

**Rendering.** The template runs once per rendered row, on the same schedule as a column `Template`: a row re-renders when its data, selection, edit state or the grid's render token changes. A template whose output depends on host state outside the row (a "rows hidden below" marker, say) shows the change when the host replaces `Data` or calls `ForceRerender()`. Virtualization is unaffected; `Numbers` and a template that prints a number cost the same.

**Width.** `RowGutterWidth` replaces the fixed 32 px wherever it appears: the gutter, corner and footer cells (through `--nx-grid-gutter-width` on the grid element), the row `min-width` sum, and the sticky `left` of frozen columns. Content wider than the gutter is not clipped, so a template with real content wants a wider gutter rather than CSS overflow tricks. Nothing about the gutter is persisted under `StateKey`.

---

## Row resize

Rows are `RowHeight` tall unless `RowHeightGetter` returns a height for them. The grid owns no row heights: a resize is reported through `OnRowResized`, the host stores it, and the next render reads it back through the getter. Heights therefore follow rows through sort and filter for free, and a host that ignores the event sees the row snap back.

**Grip.** When `OnRowResized` has a handler and the gutter is `Numbers` or `Blank`, each gutter cell gets a grip along its bottom edge, above any `RowGutterTemplate` content. `Hidden` has nowhere to draw one and `DragHandle` already owns the mouse there.

**Drag.** The row previews its new height live through a `<style>` rule keyed on the row's `data-row` attribute, so nothing else moves until release. On mouseup `OnRowResized` fires once with the rounded height; a movement under 2px is a click and fires nothing. The rule is removed only after Blazor commits the render that follows, so the row does not flash back to its old height between the event and the host's re-render. The drag runs in the browser from the press itself, as a column resize does (see [Column resize](#column-resize)). Heights are floored at 16px, both in the drag and in what the getter returns.

**Multi-row resize.** Mirrors the column rule: when the grip's row lies inside a selection that spans every visible column (a row-number click or drag with `HeaderClickSelects`, or Ctrl/⌘+A), only the gripped row previews during the drag, and on release `OnRowResized` fires once per selected row with the same height, so the others take it on the render that follows. Otherwise only the gripped row changes.

**Double-click.** Fires `OnRowResized` with `NewHeight = null` for the gripped row, or for every row of a full-row selection: the row goes back to the default height (or to auto-growing, in a `MultiLine` grid). Nothing is measured — on a fixed-height row cells never wrap, so "fit content" is always one line; in a multiline grid a row with no explicit height already fits its content.

**Virtualization.** Setting `RowHeightGetter` switches the grid to `@foreach` rendering, exactly as a `MultiLine` column does, because `<Virtualize>` requires uniform rows. Grids that need virtualization at scale should not set the getter.

**With `MultiLine` columns.** An explicit height wins: the row is fixed at that height and overflowing text is clipped. A row the getter returns `null` for keeps `min-height` and grows with its content.

---

## Column width and layout

### Auto mode (before any user resize)

Column widths are determined by the declared parameters. Cells have `flex-shrink: 0` so they never compress below their declared `width`.

| Condition | CSS applied |
|---|---|
| Always | `width: {Width}px` |
| `MinWidth` set | `min-width: {MinWidth}px` |
| `MaxWidth` set | `max-width: {MaxWidth}px` |
| `MaxWidth` not set | `flex-grow: {Width}` (extra space distributed proportionally to declared widths) |

`MinWidth` and `MaxWidth` are always active, including during drag. The drag is clamped to `[MinWidth, 20]` as a floor and `MaxWidth` as a ceiling. `Width` is a preferred/initial size, not a minimum — without `MinWidth` set, a column can be dragged narrower than `Width`.

### Manual mode (after first user resize)

Once any column is resized, every visible column has `UserWidth` set to its pre-drag rendered pixel width. In manual mode, `width` is pinned to `UserWidth` and `flex-grow` is removed. `MinWidth` and `MaxWidth` continue to apply as hard constraints via their own CSS properties — they are never disabled by manual mode.

Manual mode persists across page loads when `StateKey` is set. Calling `ClearSavedState()` resets all `UserWidth` values and re-runs the content fit for any `FitContent` columns.

`UserWidth` values are sanitized against the current `MinWidth`/`MaxWidth` when restored from `localStorage`, so adding or tightening constraints after the user has resized will be respected immediately on the next page load.

The header and data rows share the same `rowStyle`, which sets a `min-width` equal to the sum of all columns' `UserWidth ?? max(Width, MinWidth ?? 0)` plus `RowGutterWidth` px for the gutter (0 when `Hidden`). This prevents the grid from collapsing below a usable minimum when the container is narrow.

---

## Cell text whitespace rendering

All body cell text renders with `white-space: pre`. This means leading spaces, trailing spaces, and embedded tab characters are preserved and visible exactly as stored — the browser will not collapse them. Overflow is still clipped with `text-overflow: ellipsis` for cells that are too narrow.

Multi-line columns additionally use `white-space: pre-wrap` so embedded newlines wrap within the cell rather than overflowing horizontally.

---

## Cell styling and selection color blending

`CellStyle(row, column)` is called for every cell on every render. The result is appended to the column's built-in style string.

When a cell is selected, the selection highlight is applied by blending rather than overriding:

1. The combined style string is scanned for a `background-color` property with a hex value (`#RGB` or `#RRGGBB`; alpha is not supported).
2. If found, that hex color is blended 50/50 (per channel) with the current value of `--nx-grid-selection-bg` (read via `getComputedStyle` after each render), and the original `background-color` declaration is replaced with the blended result.
3. If no hex `background-color` is present, no inline `background-color` is written — the CSS class `.nx-grid-cell-selected` applies `background-color: var(--nx-grid-selection-bg)` directly. This means the selection color fully respects the active theme, including dark-mode overrides.

This means a custom cell background will visually mix with the selection highlight rather than being hidden by it, and the blend colour automatically tracks the active theme.

**Frozen columns.** A frozen cell keeps an opaque `background-color: inherit` so columns scrolling under it never show through. A `CellStyle` background that is semi-transparent, or any `var()` background (its transparency can't be known in advance), is drawn as a `background-image` layer on top of that opaque base instead of replacing it. A fully `transparent` background is dropped, leaving the base. When a layered cell is selected, a half-strength selection layer goes over it, which looks the same as the 50/50 blend above. An opaque `CellStyle` background on a frozen cell blends with the selection exactly as it does on an unfrozen cell.

The **Selection Blending** sample page (`/selection-blending`) shows every combination side by side.

---

## Cell spans

`CellSpanGetter` merges rectangles of cells. A span behaves as one large cell, as a merged cell does in Excel. With the getter unset nothing below applies, and it is never called in `MultiRow` / `SingleRow` or while `GroupBy` is set.

The grid asks the getter about every cell it renders, so it can place a covered cell whose anchor row is outside the virtualized window without searching for it. Every cell of a span, the anchor and each covered cell, must return the same `NxGridCellSpan`. The grid keeps no spans of its own; call `ForceRerender()` after changing what the getter returns. Spans across the frozen-column boundary are not supported.

### Rendering

- The **anchor cell** keeps its box in its own row and column. Its content sits in a span box sized to the spanned columns and rows, which paints over the covered cells and the rows below. The box is measured from the rendered cells after each render, when rows scroll in, when the grid resizes, and live while a column or row inside it is being resized.
- The span box takes the anchor's background, border, alignment and font, so a `CellStyle` for the anchor styles the whole span: `BorderRight` draws at the right edge of the last spanned column and `BorderBottom` at the bottom of the last spanned row.
- **Covered cells** keep their box for layout, so column widths and row heights are unchanged, but render no content and no inner grid lines. `CellStyle` is not asked for them.
- When a span's anchor row is outside the virtualized window, its covered rows show only their background.
- Frozen columns and the row gutter stay above span boxes when the grid scrolls sideways.

### Selection

- Clicking any cell of a span selects the whole span, with the anchor as the selection's anchor.
- Any selection range that touches a span grows to include all of it: drag, Shift+click, Shift+arrow, header and row-number clicks, `SelectCell`, `SelectRange` and paste. Growing for one span can reach another; the grid repeats until no span crosses the range's edge. `OnSelectionChanged` reports the grown range.
- `OnCellClicked`, `OnCellDoubleClicked`, `OnContextMenuShowing` and `CellTooltip` receive the anchor's row and column, never a covered cell.
- The selection math status bar counts a span once, by its anchor's value.

### Keyboard

- Arrow keys treat a span as one cell: an arrow into a span lands on it, and the next arrow in the same direction leaves it from the far edge. Moving down into a span that starts to the left still lands on the span.
- Tab, Shift+Tab, Enter and Shift+Enter, with or without an open editor, stop on a span once.
- Shift+arrow steps the range's moving corner off the far edge of any span it sits on, then grows the range to whole spans.
- Ctrl+arrow reads a covered cell as holding its anchor's value.
- Home, End, Ctrl+Home, Ctrl+End and Page Up/Down move as usual; a landing cell inside a span selects the span.

### Editing

- Only a span's anchor is ever edited. F2, typing, Space on a checkbox and double-click act on the span, and the editor covers the whole span box. `BeginEditAsync` on a covered cell does nothing, and `CellEditableGetter` and `OnEditBlocked` are not consulted for it.
- Delete, Ctrl+Enter, Ctrl+D and a checkbox toggle across the selection skip covered cells, as they skip read-only cells, and report only anchors in `OnUpdate`.
- **Paste** starts at the span's anchor when the selection's top-left is covered. Clipboard cells that land on covered cells are dropped, not written and not reported. A single-value paste writes each anchor in the selection once. Pasting a cut clears only the source anchors.
- **Drag-fill** writes to anchors and skips covered cells. After any fill the selection grows to cover the source and the filled cells. The fill handle of a selection ending in a span sits at the span's bottom-right corner. Filling across spans of a different shape is not prevented; reject the resulting `OnUpdate` if you want Excel's "merged cells must be the same size" rule.

### Clipboard

Copy writes the anchor's value at the anchor's position and an empty string for each covered position, so the TSV keeps the rectangle's shape, as Excel does. Copy with headers is unchanged. Copy with formatting writes an empty, unmerged cell for each covered position.

---

## Column visibility

### How hidden columns work

The grid maintains two separate column lists internally:

- `columns` — all registered `NxGridColumn<T>` instances, including hidden ones.
- `visibleColumns` — the subset where `IsHidden == false`. All rendering, selection, editing, and keyboard navigation operate on `visibleColumns` exclusively.

This is directly analogous to the `Data` / `filteredData` split for rows.

### Effective hidden state

`IsHidden` resolves as `UserHidden ?? Hidden`:

- `Hidden="true"` at design time → hidden by default, subject to user override (unless `Hideable="false"`).
- `Hidden="false"` (default) → visible by default; user can hide via column menu (unless `Hideable="false"`).
- `Hidden="true" Hideable="false"` → permanently hidden. No column menu entry; the "Manage columns…" panel omits this column.

### User interaction

**Hiding:** the ▾ column menu shows **Hide column** for any column where `Hideable == true`. Hiding clears the active selection (indices would shift).

**Showing:** the column menu shows **Manage columns…** when at least one column in the grid is hideable. Clicking it opens a floating panel listing all hideable columns with checkboxes. Unchecked = hidden. The panel is dismissed by clicking outside it.

### Programmatic control

`SetColumnHidden(string columnId, bool hidden)` hides or shows a column by its `Id ?? Title`. It takes effect immediately (no page reload), clears the selection when hiding, and persists the new state to `localStorage` when `StateKey` is set.

### Relationship to sort and filter

A hidden column still participates in sort and filter if it has a `Property` or `Display`. Rows can be sorted by a value in a column the user cannot see. This is the primary use case for `Hidden="true" Hideable="false"`.

### State persistence

When `StateKey` is set, `UserHidden` is included in the saved payload alongside `UserWidth` and `UserFrozen`. On restore, each column's saved `hidden` value is applied before the first render. The declared `Hidden` default is always applied first; saved state can only override it.

---

## State persistence

When `StateKey` is non-null, the grid serialises its current column configuration to `localStorage` after any user action that changes column state: sort, filter, column width (post-resize). Deserialisation runs once in `OnAfterRenderAsync(firstRender=true)`, after the JS module has loaded.

**Serialised shape (JSON, camelCase):**

```json
{
  "columns": [
    { "id": "desc", "width": 200, "frozen": null, "hidden": null },
    { "id": "qty",  "width": null, "frozen": true, "hidden": false }
  ],
  "sorts": [
    { "columnId": "dept", "direction": 1 },
    { "columnId": "desc", "direction": 2 }
  ],
  "filters": { "dept": ["Engineering", "Sales"] }
}
```

`sorts` is an ordered list of active sort columns from oldest/lowest-priority to newest/highest-priority (the last entry is the primary sort). An empty array means no sort is active.

`width` is only non-null when the user has explicitly dragged the resize grip. `frozen` and `hidden` are only non-null when the user has toggled the column's frozen or hidden state. Columns that have never been toggled have `null` for those fields and use their declared parameter values on restore.

**Column identity:** each column is identified by `Id` if set, falling back to `Title`. Columns with neither are excluded from state persistence.

**Stale entries:** saved entries for column ids that no longer exist in the current column set are silently ignored.

**Filter value matching:** filter values are stored as strings. On restore, the grid scans `Data` to find the actual typed values whose `ToString()` matches each stored string, then sets `FilterState` with those typed values. Rows that no longer exist in `Data` simply produce no match and are excluded.

**First-render flash:** because `localStorage` is only accessible via JS interop, state is restored after the initial render. There will be a brief flash of the default (unsorted, unfiltered) state before saved configuration is applied. This is unavoidable with client-side JS interop.

**`ClearSavedState()`** removes the `localStorage` entry for `StateKey` and immediately resets all column state in memory to defaults (`UserWidth = null`, `SortState = 0`, `FilterState = []`), re-runs the filter/sort pipeline, and calls `StateHasChanged()`. The visual change is immediate — no page reload required.

---

## Context menu

Right-clicking any cell opens a context menu at the cursor position. A **Cut** item leads when the grid has an `OnUpdate` handler. The built-in **Copy** item is always present. **Copy with headers** follows it unless `ShowCopyWithHeaders` is `false`, then **Copy with formatting** unless `ShowCopyWithFormatting` is `false`; either is omitted entirely when hidden — plain **Copy** and the `Ctrl+C` shortcut are unaffected.

**Custom items** are added via `OnContextMenuShowing`. The handler is called synchronously before the menu opens — append `NxGridContextMenuItem` entries to `args.Items`. Use the `Section` property to control where each item appears relative to the built-ins:

```
[Header items]           ← NxGridMenuSection.Header
─────────────            ← auto divider (when Header items present)
Cut                      ← when OnUpdate is set
Copy                     ← always present
Copy with headers        ← unless ShowCopyWithHeaders is false
Copy with formatting     ← unless ShowCopyWithFormatting is false
Paste                    ← when cell is editable
[BeforeFocusCell items]  ← NxGridMenuSection.BeforeFocusCell
─────────────            ← always present before Focus Cell
Focus Cell               ← when AllowFocusCellMode and Cell selection mode
─────────────            ← auto divider (when Footer items present)
[Footer items]           ← NxGridMenuSection.Footer (default)
```

Section boundaries are automatically separated by a `<hr>` divider whenever both sides are non-empty. `Separator = true` on an individual item adds an extra divider within a section to sub-group items.

### Column header and row gutter menus

`OnContextMenuShowing` can also run for a right-click on a column header and on a row gutter cell (row number, blank, or drag handle). It is opt-in: `ContextMenuTargets` defaults to `Cell`, and the handler is only called for the targets it includes — `ContextMenuTargets="NxGridContextMenuTarget.All"` turns on all three — so a handler written for cells alone never sees a null `Row` or `Column`. `args.Target` says where the click landed — `Cell`, `ColumnHeader` or `RowGutter` — and `Row` is `null` for a header while `Column` is `null` for the gutter. Header and gutter menus contain the host's items only: no Cut, Copy, Paste or Focus Cell, and `Section` is ignored (items render in list order; `Separator` still works).

**Column header.** When the column menu would open for that column — it has sortable, filterable, freezable or hideable content, `HasColumnMenu` is on and the column's `HasMenu` is not `false` — the host's items are appended to it, below the freeze / hide / manage group and above the filter panel. The ▾ button shows the same items, so the handler runs for it too. When the column menu has nothing to show, or `HasColumnMenu` or the column's `HasMenu` is `false`, a header right-click opens a plain popup of the host's items at the pointer. With no items added, a right-click on such a header does nothing.

**Row gutter.** A right-click opens a plain popup of the host's items at the pointer. When `HeaderClickSelects` is on and the row is not already inside the selection, the row is selected first, as a left-click on the gutter would, and `OnSelectionChanged` fires before the handler runs. With no items added, nothing opens. The browser's own menu is suppressed on the gutter whenever `RowGutter` is an enabled target with a handler set.

`OnContextMenuItemClicked` carries the same `Target`, `Row` and `Column` the menu opened with.

**Selection during right-click:** if there is no active selection, the right-clicked cell is selected before the menu opens. If there is already a selection, it is preserved unchanged. `args.Row` and `args.Column` always refer to the cell that was right-clicked (a span's anchor when that cell is covered — see [Cell spans](#cell-spans)), regardless of the selection state.

**`OnContextMenuItemClicked`** fires when the user selects a custom item. It does not fire for the built-in Copy item. The menu closes before the callback fires.

**Disabled items** (`Disabled = true`) are rendered grayed out and cannot be clicked. They appear in the menu but do nothing when selected.

**Separators** (`Separator = true` on an item) render a `<hr>` divider above that item within its section.

The menu is positioned with `position:fixed` at the mouse coordinates, offset by the containing block when the grid sits inside a dialog or other transformed ancestor (see [Popups inside dialogs and transformed containers](#popups-inside-dialogs-and-transformed-containers)). It closes when it loses focus (via a JS callback) and on Escape. Escape closes the topmost open popup — print dialog, column chooser, context menu, then column menu — wherever focus is. That Escape stops there, so a host dialog the grid sits in stays open, and when focus was inside the popup it returns to the grid.

**Staying inside the window.** The mouse coordinates are only the starting point: the menu is measured once it is in the DOM and moved back inside the window when it would spill out, through the same `_placeBelow` routine every other popup uses — the anchor is just the click point rather than an element, and being zero-height makes "below" and "above" the same line. Right-clicking near the bottom opens the menu *upward*, with its bottom edge at the pointer instead of its top — the same flip a combo dropdown does. Right-clicking near the right edge slides the menu left until it fits; it does not flip to open leftward, so it still starts at the pointer whenever there is room. A menu taller than the window is capped by `.nx-grid-popup`'s `max-height` and scrolls internally. Like every measured popup it renders with `visibility:hidden` for the frame that inserts it (see [Measured before shown](#measured-before-shown)), so it never flashes at the raw click point before landing.

The menu declares `width: max-content` (capped at the window) rather than taking the default shrink-to-fit width. A fixed element resolves shrink-to-fit against the space between its own left edge and the viewport's, so a menu opened near the right edge would collapse to its min-content width and wrap every label — and the width JS measured before moving it would not be the width it ended up with. `max-content` makes the measured width and the final width the same, whatever the pointer's position.

---

## JS interop and initialization

The JS module (`nx-grid.js`) is lazily imported on first render. Several behaviors are unavailable until it is ready:

- Clipboard read/write
- Scroll-into-view
- Column resize drag
- Column menu and combo dropdown positioning
- Page size calculation for Page Up/Down (falls back to 10 rows)
- Mac platform detection (`isMac`; affects whether Ctrl or Meta is the modifier key)
- Select-on-tab-focus (the keyboard-vs-mouse focus distinction is made in JS)

`ScrollToEnd()`, `ScrollToTop()` and `ScrollToRow()` poll with a 20 ms delay until JS interop is initialized, then scroll.

All other JS-dependent operations are no-ops if `jsInterop` is null, and silently succeed once it is ready.

---

## Column menu contents

The ▾ button appears on a column only when `HasColumnMenu = true`, the column's `HasMenu` is not `false`, **and** that column's menu would render at least one entry. Right-clicking such a header does nothing and falls through to the browser's own menu. The menu is built from four groups, each independently conditional:

| Group | Shown when |
|---|---|
| Sort Ascending / Descending / Clear Sort | the column is sortable — `Sortable="true"` and it has a sort key |
| Clear All Filters | any column in the grid has a non-empty `FilterState` |
| Freeze / Hide / Manage columns… / Reset all column widths | the column is `Freezable` or `Hideable`, or any column is hideable, or any column has a user-set width |
| Filter panel | the column is filterable — `Filterable="true"` and it has a filter key |

Dividers are drawn only between groups that actually rendered, so a menu never opens with a leading, trailing, or doubled divider. Because of the grid-wide entries in the third group, a column still gets a ▾ button while any other column is hideable or has a user-set width, even with all of its own options off. To drop the menu from one column regardless, set `HasMenu="false"` on it. That is typical for a template-only action column or a select-all checkbox column.

The menu is 300px wide by default and widens to fit the longest value in the filter list, up to 500px. The width is set from the value text when the menu opens, so it does not change as the virtualized list scrolls. Values that do not fit at 500px scroll horizontally inside the list; a value wider than 2000px is cut off with an ellipsis, and its full text is in the label tooltip.

The menu closes on any entry click, on click-away (`OnColumnMenuLostFocus`) and on Escape (including from the search box), so a menu with no filter panel — and therefore no Cancel button — is still dismissible. "Clear Filter From *column*" appears only while that column has a filter.

**Search and (Select All).** The search box narrows the value list; it never changes which values are ticked. (Select All) ticks or unticks only the values the search is showing, and reflects only those, so values hidden by the search keep their state and are still there when the search is cleared. OK applies the ticked values of the visible list.

---

## Column menu positioning

When the column menu opens, it is rendered hidden (via `visibility:hidden`) on the first render pass. After render, JS measures the header cell and the menu is repositioned and made visible. A two-render cycle is unavoidable for correct positioning — the pattern is shared by every measured popup, see [Measured before shown](#measured-before-shown).

The menu drops from the bottom of its header cell, flips to hang from the top of that cell when there is no room below, and is capped to whichever side it took — see [Popup placement](#popup-placement). Because a flipped menu is anchored by its bottom edge, searching in the filter panel (which shortens the value list) leaves the menu attached to its header instead of drifting off it.

Opening the menu can itself trigger a late `scroll` event on the page (e.g. the browser's focus-follows-click auto-scroll, or an automation tool scrolling the button into view before clicking) that arrives a few milliseconds after the menu is positioned. The page-scroll "close on scroll" listener ignores scroll events that land within 250ms of the menu being positioned, so this self-inflicted scroll doesn't immediately dismiss the menu that was just opened. Genuine user scrolling after that grace period still closes it as intended. Clicks on the header row are excluded from the separate "click outside" dismissal for the same reason — see `nx-grid.js`.

The "close on scroll" listener also ignores scroll events whose target is inside the menu itself. The filter panel's value list has its own scroll box (`overflow-y:auto` plus a `<Virtualize>`), and scrolling it fires a `scroll` event that reaches the capture-phase window listener; without this exclusion, scrolling the filter list would dismiss the menu. Only scrolling *outside* the open menu closes it.

---

## Popups inside dialogs and transformed containers

Every popup the grid renders — column menu, context menu, combo dropdown, date picker, color picker, tooltip, column chooser, drag-fill handle, and the full-screen backdrops — is `position: fixed` so it can escape the grid's own scroll container. Fixed coordinates are viewport-relative only while the viewport is the containing block. Any ancestor with one of the following makes *that element* the containing block for its fixed descendants instead:

| Property | Typical source |
| --- | --- |
| `transform`, `translate`, `rotate`, `scale` | Dialog centring, open/close animations |
| `perspective` | 3D effects |
| `filter`, `backdrop-filter` | Frosted-glass panels, dimmed overlays |
| `will-change` naming any of the above | Animation hints |
| `contain: paint / layout / strict / content` | Performance containment |
| `container-type` | Container queries |
| `content-visibility: auto` | Deferred off-screen rendering |

Without compensation, every popup would land offset by that ancestor's position — the symptom being a fill handle floating away from the cell corner, a dropdown detached from its cell, and a context menu appearing away from the pointer.

**How the grid handles it.** Every floating popup carries the `nx-grid-popup` class (backdrops carry `nx-grid-popup-backdrop`), and that one CSS rule owns what it means to be a popup:

```css
.nx-grid-popup, .nx-grid-popup-backdrop {
  position: fixed;
  top:  calc(var(--nx-popup-y, 0px) - var(--nx-grid-fixed-y, 0px));
  left: calc(var(--nx-popup-x, 0px) - var(--nx-grid-fixed-x, 0px));
}
.nx-grid-popup {
  max-height: min(var(--nx-popup-cap, calc(100vh - 20px)), var(--nx-popup-avail, 100vh));
  overflow-y: auto;
}
```

C# and JS measure in plain viewport space and hand the result over as `--nx-popup-x/y`; the correction happens in the stylesheet, so no call site can forget it. JS walks the grid's ancestor chain, finds the first element that establishes a containing block, and publishes its padding-box origin (adjusted for that element's own scroll) as `--nx-grid-fixed-x/y` — `0px` when there is no such ancestor, so coordinates pass through unchanged. Adding a popup means adding the class; the offset correction, the window cap, and top-layer promotion all follow from it.

The offset is recomputed on grid init, window resize, page scroll, any mouse press (a dialog drag always begins with one), pointer entry into the grid, and before each popup is positioned. It is published through a `<style>` rule scoped to the grid's id — mutated via CSSOM rather than by rewriting the sheet — because Blazor owns the grid element's `style` attribute and would drop anything JS wrote there on the next render.

Because the cap lives in CSS, `offsetHeight` is already clamped when JS measures a popup, so the shared placement routine (`_placeBelow` in `nx-grid.js`) sees a height that already fits the window with no extra bookkeeping.

### Popup placement

One routine places every popup the grid anchors to something — column menu, context menu, combo dropdown, date picker, color picker — so the rule is the same wherever it is applied:

- **Below by default.** The popup's top edge goes at the bottom of its anchor (the pointer, for the context menu).
- **Above when it does not fit below and there is more room above.** The popup's **bottom** edge goes at the top of its anchor.
- **Capped to the room on the side it took**, published as `--nx-popup-avail` and applied by the `.nx-grid-popup` rule on top of the popup's own cap (`--nx-popup-cap`, e.g. the combo dropdown's 200 px). Content beyond it scrolls inside the popup. A popup that fits on neither side therefore takes the roomier one and scrolls, instead of covering its own anchor.
- **Clamped horizontally**, with a 10 px gap from any edge it would otherwise run past.

Which edge is anchored is what matters for a popup whose content changes size while it is open. A flipped popup is rendered with `transform: translateY(-100%)` — the browser subtracts its *current* height, so the bottom edge stays put as it grows and shrinks and the popup never detaches from its anchor. Nothing has to re-measure on every keystroke: the combo dropdown filtering down to one row (see [Combo box](#combo-box)) and the column menu's value list shrinking as you search both stay put for free. Popups that never change size — the date and color pickers — are unaffected by the distinction.

The "hidden while measuring" pass below is deliberately placed with neither the flip nor the cap applied, so what JS measures is the popup's natural size rather than one a previous placement constrained it to.

### Measured before shown

Coordinates come from JS, which can only measure the anchor once the popup is in the DOM — so every measured popup takes two render passes: the first inserts it, `OnAfterRenderAsync` measures and stores the coordinates, and the second paints it in place. The stored coordinates are whatever the *last* popup of that kind used, so painting on the first pass shows the popup at the previous anchor's position for a frame — visibly at the previously opened cell when the two are far apart, and at the window's top-left corner the very first time.

Every popup positioned this way therefore renders with `visibility:hidden` until its measurement lands: the column menu, the context menu, the combo dropdown, the date picker, and the color picker. The element still occupies its place in the layout and Blazor still diffs it normally; only the paint is suppressed. The measurement is also gated on the popup still being open, so a close that beats it (Escape, picking an item) cannot measure a detached element and store nonsense coordinates for the next open.

This is separate from top-layer promotion, which happens in the same microtask as insertion and needs no extra pass.

**Escaping the dialog (top layer).** A containing block that hides overflow — as most dialogs do — also clips fixed descendants, which would confine a dropdown or menu to the dialog box. To avoid that, whenever a containing-block ancestor is detected the grid promotes each popup to the browser's **top layer** as it opens: JS sets `popover="manual"` and calls `showPopover()`. A top-layer element is positioned against the viewport and is clipped by nothing, so popups behave exactly as they do on an ordinary page — the browser window is the only boundary.

Promoted popups also carry the `nx-grid-top-layer` class, which zeroes `--nx-grid-fixed-x/y` for that element — the containing-block offset no longer applies once the popup is measured from the viewport again. That class is **rendered by the component**, not added from JS: `class` is part of Blazor's render tree, so a token grafted on from JS survives only until the next diff rewrites the attribute, and a popup would silently lose its promotion styling mid-life. JS instead reports whether it is promoting this grid's popups (it is, whenever a containing-block ancestor exists and the browser supports popovers) and the component includes the class in the markup for as long as that holds. The `popover` attribute is safe to set from JS because Blazor does not manage it.

Neutralising the UA `[popover]` defaults is not tied to promotion at all. The UA stylesheet gives a popover `inset: 0`, `margin: auto`, and `color: CanvasText` — enough to re-centre a popup inside whatever box is left over and paint its text in the UA's own color instead of the theme's, whatever the theme is. The shared `.nx-grid-popup, .nx-grid-popup-backdrop` rule therefore states `right: auto`, `bottom: auto`, `margin: 0`, and `color: inherit` unconditionally. Those are the defaults for any fixed element, so an unpromoted popup is unaffected, and the UA rule can never win whatever order promotion and rendering happen in.

The element is **not moved in the DOM** — the top layer changes only where it paints. Blazor's diffing, the click-outside dismissal (`menuElement.contains(event.target)`), and CSS inheritance from the grid all keep working. Promotion is driven by a `MutationObserver` matching `.nx-grid-popup,.nx-grid-popup-backdrop` on the grid element's direct children, so it happens in the same microtask the popup is inserted — before paint, so there is no flash at the un-promoted position. The observer is connected only while a containing-block ancestor exists: virtualized rows are direct children too, so an always-on observer would allocate a mutation record per row batch during scrolling. The positioning routine also promotes each popup before measuring it, which keeps the layout-invalidating writes ahead of the reads.

The drag-fill handle is deliberately not promoted: it belongs on a cell corner inside the grid, where nothing clips it. It stays a plain fixed element with the offset applied. The print area is not promoted either — `TriggerPrint` relocates it to `document.body` instead.

**Fallback.** In a browser without Popover API support (`popover` not on `HTMLElement.prototype`), popups stay plain fixed elements and are instead flipped and clamped against the intersection of the viewport and the clipping ancestor's box, so they remain fully visible inside the dialog rather than being cut off. The same fallback takes over if `showPopover()` ever fails: the attribute is removed, the component stops rendering `nx-grid-top-layer`, and the offset correction resumes — so the popup is never left claiming to be in the top layer while it is not.

Full-viewport backdrops (column chooser, mobile column menu, print dialog) use `100vw`/`100vh` with the same offset applied, instead of `inset: 0`, so they cover the window rather than only the containing block; promoted to the top layer they are no longer clipped to the dialog either, so clicking anywhere outside dismisses the popup they back. The chooser panel is promoted after its backdrop, and top-layer paint order follows promotion order, so the panel stays above it.

The print area is exempt: `TriggerPrint` moves it to `document.body` before printing, so no ancestor offset applies.

---

## Performance: stable column accessor references

`NxGridColumn` compiles the `Property` expression (via `Expression.Compile()`) only when the `Property` parameter reference changes. If the same object is passed on every render, compilation happens exactly once.

**The problem:** Blazor re-renders a parent component whenever an `EventCallback` fires (e.g. `OnSelectionChanged`). If column `Property`, `Display`, or `CopyGetter` delegates are written as inline lambdas in the parent's template, the Razor compiler creates new lambda/expression objects on every `BuildRenderTree` call — every re-render passes a fresh reference, triggering recompilation on each keypress.

**The fix:** pre-create accessor arrays as component fields and refer to them from the template:

```csharp
// Initialize once — same objects passed on every render
private Expression<Func<MyRow, object?>>[] _propExprs;
private Func<MyRow, object?>[] _displayFns;

protected override void OnInitialized()
{
    _propExprs  = new Expression<Func<MyRow, object?>>[ColCount];
    _displayFns = new Func<MyRow, object?>[ColCount];
    for (var i = 0; i < ColCount; i++)
    {
        var ci = i;
        _propExprs[ci]  = x => data[x.Index, ci].Value;
        _displayFns[ci] = x => Format(data[x.Index, ci]);
    }
}
```

```razor
@for (var i = 0; i < ColCount; i++)
{
    var ci = i;
    <NxGridColumn T="MyRow"
                  Property="@_propExprs[ci]"
                  Display="@_displayFns[ci]" />
}
```

Lambdas that capture instance fields (like `data` above) remain correct after field reassignment because they capture `this`, not the field value at creation time.
