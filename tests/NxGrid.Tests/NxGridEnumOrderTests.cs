using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using DescriptionAttribute = System.ComponentModel.DescriptionAttribute;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// [Display(Order)] sorts the generated enum list; [Display(AutoGenerateField = false)] leaves a member out. See docs/behavior.md, "Enum columns".
[TestFixture]
public class NxGridEnumOrderTests : BunitContext
{
    public enum FrameType
    {
        [Description(""), Display(AutoGenerateField = false)] Unset = 0,
        [Display(Order = 1)] Layback = 1,
        [Description("A Frame"), Display(Order = 2)] AFrame = 2,
        [Description("Modified"), Display(Order = 5)] Modified = 4,
        [Description("W Frame"), Display(Order = 4)] WFrame = 8,
        [Description("U Frame"), Display(Order = 3)] UFrame = 3,
    }

    public enum PartlyOrdered
    {
        Alpha,
        Bravo,
        [Display(Order = 2)] Charlie,
        Delta,
        [Display(Order = 1)] Echo,
    }

    private class Row
    {
        public FrameType Frame { get; set; } = FrameType.Layback;
        public FrameType? OptionalFrame { get; set; } = FrameType.Layback;
        public PartlyOrdered Partly { get; set; }
    }

    private NxGridUpdateArgs<Row>? lastUpdate;

    private IRenderedComponent<NxGrid<Row>> RenderGrid(List<Row> rows, Expression<Func<Row, object?>> property,
        string pasteText = "", bool nullable = false, NxGridComboSource? comboSource = null)
    {
        lastUpdate = null;
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string>("readFromClipboard", _ => true).SetResult(pasteText);
        JSInterop.Setup<NxComboDropdownPosition>("getComboDropdownPosition").SetResult(new NxComboDropdownPosition(0, 0, 100));
        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Editable, true)
            .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, args =>
            {
                lastUpdate = args;
                foreach (var r in args.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
            }))
            .AddChildContent<NxGridColumn<Row>>(col =>
            {
                col.Add(x => x.Property, property).Add(x => x.Nullable, nullable);
                if (comboSource != null) col.Add(x => x.ComboBoxSource, comboSource);
            }));
    }

    private static async Task<List<string>> OpenList(IRenderedComponent<NxGrid<Row>> cut)
    {
        await cut.Find(".nx-grid-row .nx-grid-cell").TriggerEventAsync("ondblclick", new MouseEventArgs());
        await cut.Find(".nx-grid-combo-button").TriggerEventAsync("onmousedown", new MouseEventArgs());   // the full list
        return cut.FindAll(".nx-grid-combo-item").Select(e => e.TextContent.Trim()).ToList();
    }

    private static async Task TypeAndEnter(IRenderedComponent<NxGrid<Row>> cut, string text)
    {
        await cut.Find(".nx-grid-row .nx-grid-cell").TriggerEventAsync("ondblclick", new MouseEventArgs());
        await cut.Find(".nx-grid-combo-input").TriggerEventAsync("oninput", new ChangeEventArgs { Value = text });
        await cut.Find(".nx-grid-combo-input").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "Enter" });
    }

    private static async Task Paste(IRenderedComponent<NxGrid<Row>> cut)
    {
        await cut.Find(".nx-grid-row .nx-grid-cell").TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });
        await cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "v", CtrlKey = true });
    }

    [Test]
    public async Task OrderOnEveryMember_ListsByOrder_HiddenLeftOut()
    {
        var cut = RenderGrid([new()], r => r.Frame);

        Assert.That(await OpenList(cut), Is.EqualTo(new[] { "Layback", "A Frame", "U Frame", "W Frame", "Modified" }));
    }

    [Test]
    public async Task OrderOnSomeMembers_ListsThoseFirst_ThenDeclarationOrder()
    {
        var cut = RenderGrid([new()], r => r.Partly);

        Assert.That(await OpenList(cut), Is.EqualTo(new[] { "Echo", "Charlie", "Alpha", "Bravo", "Delta" }));
    }

    [Test]
    public async Task NullableColumn_BlankStaysFirst()
    {
        var cut = RenderGrid([new()], r => r.OptionalFrame, nullable: true);

        Assert.That(await OpenList(cut), Is.EqualTo(new[] { "", "Layback", "A Frame", "U Frame", "W Frame", "Modified" }));
    }

    [Test]
    public void HiddenMember_StillDisplays_AndFilterListsIt()
    {
        var cut = RenderGrid([new() { Frame = FrameType.Unset }, new() { Frame = FrameType.AFrame }], r => r.Frame);

        Assert.That(cut.FindAll(".nx-grid-row .nx-grid-cell-text").Select(e => e.TextContent.Trim()),
            Is.EqualTo(new[] { "", "A Frame" }));

        cut.Find(".nx-grid-menu-button").Click();
        var labels = cut.FindAll(".nx-grid-filter-body label").Select(l => l.GetAttribute("title")).ToList();
        Assert.That(labels, Does.Contain(" (1)"));
    }

    [TestCase("Unset")]
    [TestCase("0")]
    public async Task HiddenMember_Typed_DoesNotCommit(string text)
    {
        var row = new Row();
        var cut = RenderGrid([row], r => r.Frame);

        await TypeAndEnter(cut, text);

        Assert.That(row.Frame, Is.EqualTo(FrameType.Layback));
        Assert.That(lastUpdate, Is.Null);
    }

    [TestCase("unset")]
    [TestCase("0")]
    public async Task HiddenMember_Pasted_DoesNotCommit(string text)
    {
        var row = new Row();
        var cut = RenderGrid([row], r => r.Frame, pasteText: text);

        await Paste(cut);

        Assert.That(row.Frame, Is.EqualTo(FrameType.Layback));
        Assert.That(lastUpdate!.Rows[0].Changes[0].NewValue, Is.EqualTo(text));
    }

    [Test]
    public async Task Delete_NonNullable_WritesDefaultEvenWhenHidden()
    {
        var row = new Row { Frame = FrameType.AFrame };
        var cut = RenderGrid([row], r => r.Frame);

        await cut.Find(".nx-grid-row .nx-grid-cell").TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });
        await cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "Delete" });

        Assert.That(row.Frame, Is.EqualTo(FrameType.Unset));
    }

    [Test]
    public async Task ExplicitComboBoxSource_OffersAndCommitsHiddenMember()
    {
        var row = new Row();
        var cut = RenderGrid([row], r => r.Frame, pasteText: "Unset",
            comboSource: NxGridComboSource.FixedList(new[] { FrameType.Unset, FrameType.Layback }, m => m.ToString(), m => m.ToString()));

        await Paste(cut);

        Assert.That(row.Frame, Is.EqualTo(FrameType.Unset));
    }
}
