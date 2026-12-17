using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Enter, Tab, Escape and the arrows that reach the grid while its editor is open (pressed before the
// editor took focus) act as they would in the editor. See docs/behavior.md, "Entering edit mode".
[TestFixture]
public class NxGridEarlyEditKeyTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public string Mark { get; set; } = "";
    }

    private List<Row> rows = [];
    private readonly List<NxGridUpdateArgs<Row>> updates = [];
    private NxGridSelectionArgs<Row>? selection;
    private int cancelled;
    private int newRows;

    private IRenderedComponent<NxGrid<Row>> RenderGrid(NxGridNewRowTrigger? triggers = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        updates.Clear(); selection = null; cancelled = 0; newRows = 0;
        JSInterop.Setup<NxComboDropdownPosition>("getComboDropdownPosition")
            .SetResult(new NxComboDropdownPosition(0, 0, 100));
        rows = [new() { Name = "Ann", Mark = "W001" }, new() { Name = "Bob", Mark = "W002" }, new() { Name = "Cy", Mark = "C101" }];

        return Render<NxGrid<Row>>(p =>
        {
            p.Add(x => x.Data, rows)
             .Add(x => x.Editable, true)
             .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, a =>
             {
                 updates.Add(a);
                 foreach (var r in a.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
             }))
             .Add(x => x.OnSelectionChanged, EventCallback.Factory.Create<NxGridSelectionArgs<Row>>(this, a => selection = a))
             .Add(x => x.OnEditCancelled, EventCallback.Factory.Create<NxGridEditCancelledArgs<Row>>(this, _ => cancelled++));
            if (triggers.HasValue)
            {
                p.Add(x => x.NewRowTriggers, triggers.Value)
                 .Add(x => x.OnNewRow, EventCallback.Factory.Create<NxGridNewRowArgs<Row>>(this, _ => newRows++));
            }
            p.AddChildContent<NxGridColumn<Row>>(col => col
                 .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)))
             .AddChildContent<NxGridColumn<Row>>(col => col
                 .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Mark))
                 .Add(x => x.ComboBoxSource, NxGridComboSource.FixedList("W001", "W002", "C101")));
        });
    }

    // Cells render row-major across the two columns.
    private static Task ClickCell(IRenderedComponent<NxGrid<Row>> cut, int row, int col) =>
        cut.FindAll(".nx-grid-row .nx-grid-cell")[row * 2 + col]
            .TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });

    // A key the grid container receives, as one pressed before the editor took focus is.
    private static Task GridKey(IRenderedComponent<NxGrid<Row>> cut, string key, bool shift = false) =>
        cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key, ShiftKey = shift });

    private (int Row, int Col) Active => (selection!.Ranges[^1].StartRow, selection.Ranges[^1].StartCol);

    [TestCase("Enter", false, 2, 0)]
    [TestCase("Enter", true, 0, 0)]
    [TestCase("Tab", false, 1, 1)]
    [TestCase("ArrowDown", false, 2, 0)]
    [TestCase("ArrowUp", false, 0, 0)]
    public async Task TypeThenKey_BeforeEditorFocus_CommitsAndMoves(string key, bool shift, int row, int col)
    {
        var cut = RenderGrid();
        await ClickCell(cut, 1, 0);

        await GridKey(cut, "a");
        await GridKey(cut, key, shift);

        Assert.That(rows[1].Name, Is.EqualTo("a"));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty, "the editor is closed");
        Assert.That(Active, Is.EqualTo((row, col)));
    }

    [Test]
    public async Task TypeThenShiftTab_BeforeEditorFocus_CommitsAndMovesLeft()
    {
        var cut = RenderGrid();
        await ClickCell(cut, 1, 1);

        await GridKey(cut, "C");
        await GridKey(cut, "Tab", shift: true);

        Assert.That(cut.FindAll(".nx-grid-combo-input"), Is.Empty, "the editor is closed");
        Assert.That(Active, Is.EqualTo((1, 0)));
    }

    [Test]
    public async Task TwoCharactersThenEnter_BeforeEditorFocus_CommitsBoth()
    {
        var cut = RenderGrid();
        await ClickCell(cut, 0, 0);

        await GridKey(cut, "a");
        await GridKey(cut, "b");
        await GridKey(cut, "Enter");

        Assert.That(rows[0].Name, Is.EqualTo("ab"));
    }

    [Test]
    public async Task TypeThenEscape_BeforeEditorFocus_CancelsOnce()
    {
        var cut = RenderGrid();
        await ClickCell(cut, 0, 0);

        await GridKey(cut, "a");
        await GridKey(cut, "Escape");

        Assert.That(rows[0].Name, Is.EqualTo("Ann"));
        Assert.That(updates, Is.Empty);
        Assert.That(cancelled, Is.EqualTo(1));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty);
    }

    [Test]
    public async Task Combo_FastEnter_CommitsTheSameItemAsSlowEnter()
    {
        var cut = RenderGrid();
        await ClickCell(cut, 0, 1);
        await GridKey(cut, "C");
        await cut.Find(".nx-grid-combo-input").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "Enter" });
        var slow = updates.SingleOrDefault()?.Rows[0].Changes[0].NewValue;
        updates.Clear();

        await ClickCell(cut, 1, 1);
        await GridKey(cut, "C");
        await GridKey(cut, "Enter");

        var fast = updates.SingleOrDefault()?.Rows[0].Changes[0].NewValue;
        Assert.That(fast, Is.EqualTo(slow));
    }

    [Test]
    public async Task EnterOnLastRow_BeforeEditorFocus_CreatesOneNewRow()
    {
        var cut = RenderGrid(NxGridNewRowTrigger.Enter);
        await ClickCell(cut, 2, 0);

        await GridKey(cut, "a");
        await GridKey(cut, "Enter");

        Assert.That(rows[2].Name, Is.EqualTo("a"));
        Assert.That(newRows, Is.EqualTo(1));
    }
}
