using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

/// <summary>
/// What the fill handle writes. Every expected value was produced by Excel's AutoFill on the same
/// source. See docs/reference.md, "Drag to fill".
/// </summary>
[TestFixture]
[SetCulture("en-US")]
public class NxGridDragFillSeriesTests : BunitContext
{
    private class Row
    {
        public string Mark { get; set; } = "";
        public int Qty { get; set; }
        public double Amount { get; set; }
        public DateTime When { get; set; }
    }

    private const int MarkCol = 0, QtyCol = 1, AmountCol = 2, WhenCol = 3;

    // Puts `source` in column `col`, selects it and drags the handle `count` cells down (or up), then
    // returns the filled cells nearest first.
    private async Task<List<object?>> Fill(int col, object?[] source, int count, bool up = false, int? blockedRow = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<NxDragFillResult?>("dragFill", _ => true).SetResult(new NxDragFillResult(up ? "up" : "down", count));

        var rows = Enumerable.Range(0, source.Length + count).Select(_ => new Row()).ToList();
        var first = up ? count : 0;
        for (var i = 0; i < source.Length; i++) Write(rows[first + i], col, source[i]);
        var blocked = blockedRow is int b ? rows[b] : null;

        var cut = Render<NxGrid<Row>>(p =>
        {
            p.Add(x => x.Data, rows)
             .Add(x => x.Editable, true)
             .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, args =>
             {
                 foreach (var r in args.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
             }))
             .AddChildContent<NxGridColumn<Row>>(c => c.Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Mark)))
             .AddChildContent<NxGridColumn<Row>>(c => c.Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Qty)))
             .AddChildContent<NxGridColumn<Row>>(c => c.Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Amount)))
             .AddChildContent<NxGridColumn<Row>>(c => c
                 .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.When))
                 .Add(x => x.Format, "MM/dd/yyyy"));
            if (blocked != null) p.Add(x => x.CellEditableGetter, (r, _) => r != blocked);
        });

        await Cell(cut, first, col).TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });
        await Cell(cut, first + source.Length - 1, col).TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0, ShiftKey = true });
        await cut.Find(".nx-grid-fill-handle").TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });

        var filled = up
            ? Enumerable.Range(0, count).Select(i => rows[count - 1 - i])
            : rows.Skip(source.Length);
        return filled.Select(r => Read(r, col)).ToList();
    }

    private static AngleSharp.Dom.IElement Cell(IRenderedComponent<NxGrid<Row>> cut, int r, int c) =>
        cut.FindAll(".nx-grid-row")[r].QuerySelectorAll(".nx-grid-cell")[c];

    private static void Write(Row row, int col, object? value)
    {
        switch (col)
        {
            case MarkCol:   row.Mark = (string)value!; break;
            case QtyCol:    row.Qty = (int)value!; break;
            case AmountCol: row.Amount = (double)value!; break;
            default:        row.When = (DateTime)value!; break;
        }
    }

    private static object? Read(Row row, int col) => col switch
    {
        MarkCol   => row.Mark,
        QtyCol    => row.Qty,
        AmountCol => row.Amount,
        _         => row.When
    };

    private Task<List<object?>> Marks(string[] source, int count, bool up = false) => Fill(MarkCol, source, count, up);

    // ── Text ending in a number ──────────────────────────────────────────────

    [TestCase(new[] { "W101" },                 3, new[] { "W102", "W103", "W104" })]
    [TestCase(new[] { "W101", "W102" },         3, new[] { "W103", "W104", "W105" })]
    [TestCase(new[] { "W101", "W103" },         3, new[] { "W105", "W107", "W109" })]
    [TestCase(new[] { "W5", "W3" },             4, new[] { "W1", "W1", "W3", "W5" })]
    [TestCase(new[] { "W009" },                 2, new[] { "W010", "W011" })]
    [TestCase(new[] { "W99" },                  2, new[] { "W100", "W101" })]
    [TestCase(new[] { "W 007" },                2, new[] { "W 008", "W 009" })]
    [TestCase(new[] { "Level 2" },              2, new[] { "Level 3", "Level 4" })]
    [TestCase(new[] { "A1.5" },                 2, new[] { "A1.6", "A1.7" })]
    [TestCase(new[] { "W-1" },                  2, new[] { "W-2", "W-3" })]
    [TestCase(new[] { "w1", "W2" },             2, new[] { "w3", "w4" })]
    [TestCase(new[] { "W101", "X102" },         4, new[] { "W102", "X103", "W103", "X104" })]
    [TestCase(new[] { "W1", "W2", "X" },        4, new[] { "W3", "W4", "X", "W5" })]
    [TestCase(new[] { "W1", "", "W2" },         3, new[] { "W3", "", "W4" })]
    [TestCase(new[] { "W101", "W102", "W104" }, 3, new[] { "W101", "W102", "W104" })]
    [TestCase(new[] { "Wall" },                 2, new[] { "Wall", "Wall" })]
    [TestCase(new[] { "10A" },                  2, new[] { "10A", "10A" })]
    [TestCase(new[] { "R12345678901" },         1, new[] { "R12345678901" })]
    [TestCase(new[] { "a", "b" },               4, new[] { "a", "b", "a", "b" })]
    [TestCase(new[] { "1", "a" },               4, new[] { "2", "a", "3", "a" })]
    public async Task Down(string[] source, int count, string[] expected) =>
        Assert.That(await Marks(source, count), Is.EqualTo(expected));

    [TestCase(new[] { "W101" },       2, new[] { "W100", "W99" })]
    [TestCase(new[] { "W1000" },      2, new[] { "W999", "W998" })]
    [TestCase(new[] { "W010" },       2, new[] { "W009", "W008" })]
    [TestCase(new[] { "W10" },        2, new[] { "W9", "W8" })]
    [TestCase(new[] { "W2" },         4, new[] { "W1", "W0", "W1", "W2" })]
    [TestCase(new[] { "W002" },       3, new[] { "W001", "W000", "W001" })]
    [TestCase(new[] { "W5", "W3" },   2, new[] { "W7", "W9" })]
    public async Task Up(string[] source, int count, string[] expected) =>
        Assert.That(await Marks(source, count, up: true), Is.EqualTo(expected));

    [Test]
    public async Task BlockedCell_IsSkipped_SeriesContinues() =>
        Assert.That(await Fill(MarkCol, ["W101"], 3, blockedRow: 2), Is.EqualTo(new[] { "W102", "", "W104" }));

    // ── Numbers ─────────────────────────────────────────────────────────────

    [Test]
    public async Task OneNumber_Copies() =>
        Assert.That(await Fill(QtyCol, [5], 3), Is.EqualTo(new object[] { 5, 5, 5 }));

    [Test]
    public async Task TwoNumbers_ContinueTheStep() =>
        Assert.That(await Fill(QtyCol, [10, 20], 3), Is.EqualTo(new object[] { 30, 40, 50 }));

    [Test]
    public async Task TwoNumbers_Up_StepBackwards() =>
        Assert.That(await Fill(QtyCol, [10, 20], 2, up: true), Is.EqualTo(new object[] { 0, -10 }));

    [Test]
    public async Task UnevenNumbers_FollowTheTrendLine()
    {
        var filled = (await Fill(AmountCol, [1.0, 2.0, 4.0], 3)).Cast<double>().ToList();
        Assert.That(filled, Is.EqualTo(new[] { 5.333333333333, 6.833333333333, 8.333333333333 }).Within(1e-9));
    }

    // ── Dates ───────────────────────────────────────────────────────────────

    [Test]
    public async Task OneDate_CountsUpByADay() =>
        Assert.That(await Fill(WhenCol, [new DateTime(2026, 12, 10)], 2),
            Is.EqualTo(new object[] { new DateTime(2026, 12, 11), new DateTime(2026, 12, 12) }));

    [Test]
    public async Task OneDate_Up_CountsDownByADay() =>
        Assert.That(await Fill(WhenCol, [new DateTime(2026, 12, 10)], 2, up: true),
            Is.EqualTo(new object[] { new DateTime(2026, 12, 9), new DateTime(2026, 12, 8) }));

    [Test]
    public async Task TwoDates_ContinueTheStep() =>
        Assert.That(await Fill(WhenCol, [new DateTime(2026, 12, 10), new DateTime(2026, 12, 17)], 2),
            Is.EqualTo(new object[] { new DateTime(2026, 12, 24), new DateTime(2026, 12, 31) }));

    [Test]
    public async Task UnevenDates_Copy() =>
        Assert.That(await Fill(WhenCol, [new DateTime(2026, 12, 1), new DateTime(2026, 12, 2), new DateTime(2026, 12, 4)], 2),
            Is.EqualTo(new object[] { new DateTime(2026, 12, 1), new DateTime(2026, 12, 2) }));
}
