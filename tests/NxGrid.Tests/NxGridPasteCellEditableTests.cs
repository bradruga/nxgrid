using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Paste skips cells CellEditableGetter blocks, as Delete and Ctrl+Enter do. See docs/behavior.md, "Paste (Ctrl/⌘+V)".
[TestFixture]
public class NxGridPasteCellEditableTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
        public bool Locked { get; set; }
    }

    private List<Row> rows = [];
    private int updating;
    private int updates;
    private string? copied;
    private JSRuntimeInvocationHandler<string>? clipboard;

    // Row 1's Name is blocked by CellEditableGetter.
    private IRenderedComponent<NxGrid<Row>> RenderGrid(string pasteText = "")
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        updating = 0; updates = 0; copied = null;
        JSInterop.SetupVoid("copyToClipboard", inv => { copied = inv.Arguments[0] as string; return true; }).SetVoidResult();
        clipboard = JSInterop.Setup<string>("readFromClipboard", _ => true);
        clipboard.SetResult(pasteText);
        rows = [new() { Name = "Ann", Note = "a" }, new() { Name = "Bob", Note = "b", Locked = true }, new() { Name = "Cy", Note = "c" }];

        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Editable, true)
            .Add(x => x.CellEditableGetter, (r, c) => !(r.Locked && c.EffectiveTitle == "Name"))
            .Add(x => x.OnUpdating, EventCallback.Factory.Create<NxGridUpdatingArgs<Row>>(this, _ => updating++))
            .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, a =>
            {
                updates++;
                foreach (var r in a.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Note))));
    }

    private static Task Click(IRenderedComponent<NxGrid<Row>> cut, int row, int col, bool shift = false) =>
        cut.FindAll(".nx-grid-row")[row].QuerySelectorAll(".nx-grid-cell")[col]
            .TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0, ShiftKey = shift });

    private static Task Key(IRenderedComponent<NxGrid<Row>> cut, string key) =>
        cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key, CtrlKey = true });

    [Test]
    public async Task SingleValue_OntoABlockedCell_RaisesNothing()
    {
        var cut = RenderGrid("ZZ");
        await Click(cut, 1, 0);

        await Key(cut, "v");

        Assert.That(rows[1].Name, Is.EqualTo("Bob"));
        Assert.That(updating, Is.Zero);
        Assert.That(updates, Is.Zero);
    }

    [Test]
    public async Task SingleValue_OverASelection_SkipsOnlyTheBlockedCell()
    {
        var cut = RenderGrid("Z");
        await Click(cut, 0, 0);
        await Click(cut, 2, 1, shift: true);

        await Key(cut, "v");

        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "Z", "Bob", "Z" }));
        Assert.That(rows.Select(r => r.Note), Is.EqualTo(new[] { "Z", "Z", "Z" }));
    }

    [Test]
    public async Task MultiCell_OverABlockedCell_SkipsItAndWritesTheRest()
    {
        var cut = RenderGrid("A\tB\nC\tD");
        await Click(cut, 0, 0);

        await Key(cut, "v");

        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "A", "Bob", "Cy" }));
        Assert.That(rows.Select(r => r.Note), Is.EqualTo(new[] { "B", "D", "c" }));
    }

    [Test]
    public async Task CutFromABlockedCell_PasteElsewhere_SourceKeepsItsValue()
    {
        var cut = RenderGrid();
        await Click(cut, 1, 0);
        await Key(cut, "x");
        clipboard!.SetResult(copied!);
        await Click(cut, 2, 0);

        await Key(cut, "v");

        Assert.That(rows[2].Name, Is.EqualTo("Bob"));
        Assert.That(rows[1].Name, Is.EqualTo("Bob"), "a blocked cut source is not cleared");
    }
}
