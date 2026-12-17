using AngleSharp.Html.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// The filter value list: sort order, (Blanks) last, one value per day on date-only columns,
// Shift+click ranges and the unique count. See docs/behavior.md, "Filtering".
[TestFixture]
[SetCulture("en-US")]
public class NxGridFilterListTests : BunitContext
{
    private enum Stage { Cast, Cured, Shipped }

    private class Row
    {
        public int Control { get; set; }
        public DateTime Shipped { get; set; }
        public bool Released { get; set; }
        public Stage Stage { get; set; }
        public string Mark { get; set; } = "";
    }

    private IRenderedComponent<NxGrid<Row>> OpenFilter(List<Row> rows, Expression<Func<Row, object?>> property, string? format = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .AddChildContent<NxGridColumn<Row>>(col =>
            {
                col.Add(x => x.Property, property);
                if (format != null) col.Add(x => x.Format, format);
            }));
        cut.Find(".nx-grid-menu-button").Click();
        return cut;
    }

    // Value labels without their counts, in list order; the first item is (Select All)
    private static List<string> Values(IRenderedComponent<NxGrid<Row>> cut) =>
        cut.FindAll(".nx-grid-filter-listbox .nx-grid-filter-item label").Skip(1)
            .Select(l => l.TextContent.Trim())
            .Select(t => t[..t.LastIndexOf(" (", StringComparison.Ordinal)])
            .ToList();

    private static List<Row> Marks(params string[] marks) => marks.Select(m => new Row { Mark = m }).ToList();

    private static async Task Click(IRenderedComponent<NxGrid<Row>> cut, string id, bool tick, bool shift = false)
    {
        var box = cut.Find("#" + id);
        await box.TriggerEventAsync("onclick", new MouseEventArgs { Button = 0, ShiftKey = shift });
        await cut.Find("#" + id).TriggerEventAsync("oninput", new ChangeEventArgs { Value = tick });
    }

    private static bool IsTicked(IRenderedComponent<NxGrid<Row>> cut, string id) =>
        ((IHtmlInputElement)cut.Find("#" + id)).IsChecked;

    // ── Order ───────────────────────────────────────────────────────────────

    [Test]
    public void Numbers_SortNumerically_CountsDontAffectOrder()
    {
        var rows = new[] { 10, 2, 9, 9, 9, 1 }.Select(n => new Row { Control = n }).ToList();
        var cut = OpenFilter(rows, r => r.Control);

        Assert.That(Values(cut), Is.EqualTo(new[] { "1", "2", "9", "10" }));
    }

    [Test]
    public void Dates_OldestFirst()
    {
        var rows = new[] { new DateTime(2027, 1, 5), new DateTime(2026, 12, 20) }.Select(d => new Row { Shipped = d }).ToList();
        var cut = OpenFilter(rows, r => r.Shipped, "MM/dd/yy");

        Assert.That(Values(cut), Is.EqualTo(new[] { "12/20/26", "01/05/27" }));
    }

    [Test]
    public void Bools_FollowAscendingSort()
    {
        var rows = new[] { true, false }.Select(b => new Row { Released = b }).ToList();
        var cut = OpenFilter(rows, r => r.Released);

        Assert.That(Values(cut), Is.EqualTo(new[] { "No", "Yes" }));
    }

    [Test]
    public void Enums_DeclaredOrder()
    {
        var rows = new[] { Stage.Shipped, Stage.Cast, Stage.Cured }.Select(s => new Row { Stage = s }).ToList();
        var cut = OpenFilter(rows, r => r.Stage);

        Assert.That(Values(cut), Is.EqualTo(new[] { "Cast", "Cured", "Shipped" }));
    }

    [Test]
    public void Text_Alphabetical_BlanksLast()
    {
        var cut = OpenFilter(Marks("b", "", "a"), r => r.Mark);

        Assert.That(Values(cut), Is.EqualTo(new[] { "a", "b", "(Blanks)" }));
    }

    [Test]
    public void DateOnlyColumn_OneValuePerDay_ThatFiltersTheWholeDay()
    {
        var rows = new[]
        {
            new DateTime(2026, 12, 10, 8, 0, 0), new DateTime(2026, 12, 10, 15, 30, 0), new DateTime(2026, 12, 11, 9, 0, 0)
        }.Select(d => new Row { Shipped = d }).ToList();
        var cut = OpenFilter(rows, r => r.Shipped, "MM/dd/yy");

        Assert.That(Values(cut), Is.EqualTo(new[] { "12/10/26", "12/11/26" }));

        var column = cut.FindComponent<NxGridColumn<Row>>().Instance;
        column.FilterState = [new DateTime(2026, 12, 10)];
        Assert.That(column.FilterData(rows), Has.Count.EqualTo(2));
    }

    // ── Shift+click ─────────────────────────────────────────────────────────

    [Test]
    public async Task ShiftClick_SetsTheRangeToTheClickedState_AndBack()
    {
        var cut = OpenFilter(Marks("a", "b", "c", "d", "e", "f"), r => r.Mark);

        await Click(cut, "a", tick: false);
        await Click(cut, "e", tick: false, shift: true);
        Assert.That(new[] { "a", "b", "c", "d", "e" }.Select(id => IsTicked(cut, id)), Is.All.False);
        Assert.That(IsTicked(cut, "f"), Is.True);

        await Click(cut, "a", tick: true, shift: true);
        Assert.That(new[] { "a", "b", "c", "d", "e", "f" }.Select(id => IsTicked(cut, id)), Is.All.True);
    }

    [Test]
    public async Task ShiftClick_WhileSearching_TouchesVisibleValuesOnly()
    {
        var cut = OpenFilter(Marks("w1", "x1", "w2", "x2", "w3"), r => r.Mark);
        await cut.Find(".nx-grid-filter-input").TriggerEventAsync("oninput", new ChangeEventArgs { Value = "w" });

        await Click(cut, "w1", tick: false);
        await Click(cut, "w3", tick: false, shift: true);
        await cut.Find(".nx-grid-filter-input").TriggerEventAsync("oninput", new ChangeEventArgs { Value = "" });

        Assert.That(new[] { "w1", "w2", "w3" }.Select(id => IsTicked(cut, id)), Is.All.False);
        Assert.That(new[] { "x1", "x2" }.Select(id => IsTicked(cut, id)), Is.All.True);
    }

    [Test]
    public async Task PlainClick_TicksOneValue()
    {
        var cut = OpenFilter(Marks("a", "b", "c"), r => r.Mark);

        await Click(cut, "a", tick: false);
        await Click(cut, "c", tick: false);

        Assert.That(IsTicked(cut, "b"), Is.True);
    }

    // ── Unique count ────────────────────────────────────────────────────────

    [Test]
    public async Task UniqueCount_FollowsTheSearch()
    {
        var cut = OpenFilter(Marks("a", "a", "b", "", "c"), r => r.Mark);
        Assert.That(cut.Find(".nx-grid-filter-count").TextContent, Is.EqualTo("(4 unique)"));

        await cut.Find(".nx-grid-filter-input").TriggerEventAsync("oninput", new ChangeEventArgs { Value = "c" });
        Assert.That(cut.Find(".nx-grid-filter-count").TextContent, Is.EqualTo("(1 unique)"));
    }
}
