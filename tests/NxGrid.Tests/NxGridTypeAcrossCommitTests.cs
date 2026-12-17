using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Keys typed while a commit awaits OnUpdate are held and replayed once it settles.
// See docs/behavior.md, "Typing across a commit".
[TestFixture]
public class NxGridTypeAcrossCommitTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
    }

    private List<Row> rows = [];
    private TaskCompletionSource release = new();
    private int updateCalls;

    // The first OnUpdate waits on `release`; later ones apply at once.
    private IRenderedComponent<NxGrid<Row>> RenderGrid(bool closeFirst = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        release = new(); updateCalls = 0;
        rows = [new() { Name = "Ann" }, new() { Name = "Bob" }, new() { Name = "Cy" }];
        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Editable, true)
            .Add(x => x.CloseEditorBeforeUpdate, closeFirst)
            .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, async a =>
            {
                if (updateCalls++ == 0) await release.Task;
                foreach (var r in a.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Note))));
    }

    private static Task GridKey(IRenderedComponent<NxGrid<Row>> cut, string key) =>
        cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key });

    // Opens row 0's Name editor with `value` and presses `key` in it without waiting for OnUpdate.
    private async Task TypeThenCommit(IRenderedComponent<NxGrid<Row>> cut, string value, string key)
    {
        await cut.FindAll(".nx-grid-row .nx-grid-cell")[0].TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });
        await GridKey(cut, value);
        _ = cut.InvokeAsync(() => cut.Find(".nx-grid-edit-input").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key }));
        cut.WaitForAssertion(() => Assert.That(updateCalls, Is.EqualTo(1)));
    }

    private static string? EditorAt(IRenderedComponent<NxGrid<Row>> cut, int row, int col) =>
        cut.FindAll(".nx-grid-row")[row].QuerySelectorAll(".nx-grid-cell")[col]
            .QuerySelector(".nx-grid-edit-input")?.GetAttribute("value");

    [TestCase("Enter", 1, 0)]
    [TestCase("Tab", 0, 1)]
    public async Task KeyIntoTheClosingEditor_OpensTheNextCellWithIt(string commitKey, int row, int col)
    {
        var cut = RenderGrid();
        await TypeThenCommit(cut, "x", commitKey);

        // The editor is still open while OnUpdate awaits, so the key lands in it
        var oldEditor = cut.Find(".nx-grid-edit-input");
        _ = cut.InvokeAsync(() => oldEditor.TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "y" }));
        _ = cut.InvokeAsync(() => oldEditor.TriggerEventAsync("oninput", new ChangeEventArgs { Value = "xy" }));
        await cut.InvokeAsync(release.SetResult);
        cut.WaitForAssertion(() => Assert.That(EditorAt(cut, row, col), Is.EqualTo("y")));
        await GridKey(cut, "z");   // typed before the new editor took focus

        Assert.That(rows[0].Name, Is.EqualTo("x"));
        Assert.That(EditorAt(cut, row, col), Is.EqualTo("yz"));
    }

    [Test]
    public async Task KeyToTheGrid_WhileOnUpdateAwaits_OpensTheNextCellWithIt()
    {
        var cut = RenderGrid(closeFirst: true);
        await TypeThenCommit(cut, "x", "Enter");

        _ = cut.InvokeAsync(() => GridKey(cut, "y"));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty, "no editor while OnUpdate awaits");
        await cut.InvokeAsync(release.SetResult);

        cut.WaitForAssertion(() => Assert.That(EditorAt(cut, 1, 0), Is.EqualTo("y")));
        Assert.That(rows[0].Name, Is.EqualTo("x"));
    }

    [Test]
    public async Task SeveralEntries_TypedDuringOneCommit_ReplayInOrder()
    {
        var cut = RenderGrid(closeFirst: true);
        await TypeThenCommit(cut, "x", "Enter");

        foreach (var key in new[] { "y", "Enter", "z" })
            _ = cut.InvokeAsync(() => GridKey(cut, key));
        await cut.InvokeAsync(release.SetResult);

        cut.WaitForAssertion(() => Assert.That(EditorAt(cut, 2, 0), Is.EqualTo("z")));
        Assert.That(rows.Select(r => r.Name), Is.EqualTo(new[] { "x", "y", "Cy" }));
    }
}
