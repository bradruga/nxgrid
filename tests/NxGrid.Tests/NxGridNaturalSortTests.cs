using Bunit;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Text sorts like Windows Explorer: digit runs as numbers, case ignored, blanks last. See docs/behavior.md, "Sorting".
[TestFixture]
[SetCulture("en-US")]
public class NxGridNaturalSortTests : BunitContext
{
    private class Row
    {
        public string Mark { get; set; } = "";
        public Piece? Piece { get; set; }
    }

    // Not IComparable: sorts and lists by its text
    private class Piece(string name)
    {
        public override string ToString() => name;
    }

    private IRenderedComponent<NxGrid<Row>> RenderGrid(params string[] marks)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, marks.Select(m => new Row { Mark = m }).ToList())
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Mark))));
    }

    private static async Task<List<string>> SortBy(IRenderedComponent<NxGrid<Row>> cut, int clicks)
    {
        for (var i = 0; i < clicks; i++)
            await cut.Find(".nx-grid-column-title").TriggerEventAsync("onclick", new EventArgs());
        return cut.FindAll(".nx-grid-row .nx-grid-cell").Select(c => c.TextContent.Trim()).ToList();
    }

    [TestCase(new[] { "W10", "W2", "W1" },                  new[] { "W1", "W2", "W10" })]
    [TestCase(new[] { "W11", "W2", "W10", "W1" },           new[] { "W1", "W2", "W10", "W11" })]
    [TestCase(new[] { "L-100", "L-9", "L-10" },             new[] { "L-9", "L-10", "L-100" })]
    [TestCase(new[] { "10B", "2A", "10A" },                 new[] { "2A", "10A", "10B" })]
    [TestCase(new[] { "W10", "w2" },                        new[] { "w2", "W10" })]
    [TestCase(new[] { "10", "2", "1" },                     new[] { "1", "2", "10" })]
    [TestCase(new[] { "b2", "B1", "a10", "A9" },            new[] { "A9", "a10", "B1", "b2" })]
    [TestCase(new[] { "Item 1.10", "Item 1.5", "Item 1.2" }, new[] { "Item 1.2", "Item 1.5", "Item 1.10" })]
    [TestCase(new[] { "abc", "123", "1a" },                 new[] { "1a", "123", "abc" })]
    [TestCase(new[] { "R99999999999999999999", "R100000000000000000000" },
              new[] { "R99999999999999999999", "R100000000000000000000" })]
    public async Task Ascending(string[] source, string[] expected) =>
        Assert.That(await SortBy(RenderGrid(source), 1), Is.EqualTo(expected));

    [TestCase(new[] { "W1", "W11", "W2", "W10" }, new[] { "W11", "W10", "W2", "W1" })]
    [TestCase(new[] { "L-9", "L-100", "L-10" },   new[] { "L-100", "L-10", "L-9" })]
    [TestCase(new[] { "2A", "10B", "10A" },       new[] { "10B", "10A", "2A" })]
    public async Task Descending(string[] source, string[] expected) =>
        Assert.That(await SortBy(RenderGrid(source), 2), Is.EqualTo(expected));

    [Test]
    public async Task LeadingZeros_SameOrderOnEverySort()
    {
        var cut = RenderGrid("7", "007", "07");
        var first = await SortBy(cut, 1);
        var again = await SortBy(cut, 3);

        Assert.That(again, Is.EqualTo(first));
    }

    [Test]
    public async Task NumericSortValue_StillSortsAsNumbers()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, new[] { "10", "9", "100" }.Select(m => new Row { Mark = m }).ToList())
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Mark))
                .Add(x => x.SortValue, r => -int.Parse(r.Mark))));

        Assert.That(await SortBy(cut, 1), Is.EqualTo(new[] { "100", "10", "9" }));
    }

    [Test]
    public async Task ValuesWithoutIComparable_SortAndListByText()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, new[] { "W10", "W2" }.Select(m => new Row { Mark = m, Piece = new Piece(m) }).ToList())
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Piece))));

        Assert.That(await SortBy(cut, 1), Is.EqualTo(new[] { "W2", "W10" }));

        cut.Find(".nx-grid-menu-button").Click();
        Assert.That(cut.FindAll(".nx-grid-filter-listbox .nx-grid-filter-item label").Count, Is.EqualTo(3));
    }

    [Test]
    public async Task Descending_BlanksStayLast() =>
        Assert.That(await SortBy(RenderGrid("W2", "", "W10", "W1"), 2), Is.EqualTo(new[] { "W10", "W2", "W1", "" }));

    [Test]
    public void FilterList_UsesTheSameOrder()
    {
        var cut = RenderGrid("W10", "W2", "", "W1");
        cut.Find(".nx-grid-menu-button").Click();

        var values = cut.FindAll(".nx-grid-filter-listbox .nx-grid-filter-item label").Skip(1)
            .Select(l => l.TextContent.Trim()).Select(t => t[..t.LastIndexOf(" (", StringComparison.Ordinal)]);

        Assert.That(values, Is.EqualTo(new[] { "W1", "W2", "W10", "(Blanks)" }));
    }
}
