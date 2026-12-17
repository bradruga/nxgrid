using Bunit;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

/// <summary>
/// Date shorthand on DateTime columns: a date-only format takes "0503"-style dates and never a time of day;
/// a format with an hour keeps time shorthand first. See docs/behavior.md, "Date and time entry".
/// </summary>
[TestFixture]
[SetCulture("en-US")]
public class NxGridDateShorthandTests : BunitContext
{
    private class Row
    {
        public DateTime Set { get; set; } = new(2026, 12, 10);
        public DateTime? Maybe { get; set; } = new(2026, 12, 10);
    }

    private NxGridColumn<Row> Column(Expression<Func<Row, object?>> property, string? format = null,
        bool datePicker = false, bool nullable = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row()])
            .Add(x => x.Editable, true)
            .AddChildContent<NxGridColumn<Row>>(col =>
            {
                col.Add(x => x.Property, property)
                   .Add(x => x.DatePicker, datePicker)
                   .Add(x => x.Nullable, nullable);
                if (format != null) col.Add(x => x.Format, format);
            }));
        return cut.FindComponent<NxGridColumn<Row>>().Instance;
    }

    private static readonly int ThisYear = DateTime.Today.Year;

    [TestCase("5/3",      0, 5, 3)]
    [TestCase("5-4",      0, 5, 4)]
    [TestCase("0503",     0, 5, 3)]
    [TestCase("050327",   2027, 5, 3)]
    [TestCase("05032027", 2027, 5, 3)]
    [TestCase("wed 5/3",  0, 5, 3)]
    [TestCase("12/10/26", 2026, 12, 10)]
    public void DateOnlyFormat_TakesShorthand_WithNoTimeOfDay(string input, int year, int month, int day)
    {
        var col = Column(r => r.Set, "MM/dd/yy");

        var (value, apply) = col.ParseAndBuildApply(input, new DateTime(2026, 12, 10));

        Assert.That(apply, Is.Not.Null, $"'{input}' should parse");
        Assert.That(value, Is.EqualTo(new DateTime(year == 0 ? ThisYear : year, month, day)));
        Assert.That(((DateTime)value!).TimeOfDay, Is.EqualTo(TimeSpan.Zero));
    }

    [TestCase("1332")]
    [TestCase("0231")]
    [TestCase("830a")]
    public void DateOnlyFormat_RejectsBadDatesAndTimeShorthand(string input)
    {
        var col = Column(r => r.Set, "MM/dd/yy");

        var (_, apply) = col.ParseAndBuildApply(input);

        Assert.That(apply, Is.Null, $"'{input}' should be rejected");
    }

    [Test]
    public void DateOnlyFormat_TypedTimeIsDropped()
    {
        var col = Column(r => r.Set, "MM/dd/yy");

        var (value, _) = col.ParseAndBuildApply("5/3/26 8:30 AM");

        Assert.That(value, Is.EqualTo(new DateTime(2026, 5, 3)));
    }

    [Test]
    public void DatePickerWithoutFormat_IsDateOnly()
    {
        var col = Column(r => r.Set, datePicker: true);

        var (value, _) = col.ParseAndBuildApply("0503");

        Assert.That(value, Is.EqualTo(new DateTime(ThisYear, 5, 3)));
    }

    [Test]
    public void DateTimeFormat_TimeShorthandStillSetsTimeOnTheExistingDate()
    {
        var col = Column(r => r.Set, "MM/dd/yy h:mm tt");

        var (value, _) = col.ParseAndBuildApply("0830", new DateTime(2026, 12, 10, 14, 0, 0));

        Assert.That(value, Is.EqualTo(new DateTime(2026, 12, 10, 8, 30, 0)));
    }

    [Test]
    public void DateTimeFormat_DateShorthandComesLast()
    {
        var col = Column(r => r.Set, "MM/dd/yy h:mm tt");

        var (value, _) = col.ParseAndBuildApply("050327");

        Assert.That(value, Is.EqualTo(new DateTime(2027, 5, 3)));
    }

    [Test]
    public void NullableColumn_EmptyInputCommitsNull()
    {
        var col = Column(r => r.Maybe, "MM/dd/yy", nullable: true);
        var row = new Row();

        var (value, apply) = col.ParseAndBuildApply("");
        apply!(row);

        Assert.That(value, Is.Null);
        Assert.That(row.Maybe, Is.Null);
    }

    [Test]
    [SetCulture("de-DE")]
    public void DayFirstCulture_ReadsDayBeforeMonth()
    {
        var col = Column(r => r.Set, "dd.MM.yy");

        Assert.That(col.ParseAndBuildApply("0503").typedValue, Is.EqualTo(new DateTime(ThisYear, 3, 5)));
        Assert.That(col.ParseAndBuildApply("5/3/27").typedValue, Is.EqualTo(new DateTime(2027, 3, 5)));
    }
}
