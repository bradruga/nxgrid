using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Keys typed while a key-started edit awaits OnEditing or OnUpdating are held and replayed once the editor opens.
// See docs/behavior.md, "Typing across a commit".
[TestFixture]
public class NxGridTypeDuringEditStartTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public string Note { get; set; } = "";
    }

    private List<Row> rows = [];
    private TaskCompletionSource release = new();
    private int startCalls;
    private int updates;
    private int cancelled;
    private NxGridSelectionArgs<Row>? selection;

    // The first OnEditing (slowEditing) or OnUpdating waits on `release`; later ones return at once.
    private IRenderedComponent<NxGrid<Row>> RenderGrid(bool slowEditing = false, bool refuse = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        release = new(); startCalls = 0; updates = 0; cancelled = 0; selection = null;
        rows = [new() { Name = "Ann" }, new() { Name = "Bob" }, new() { Name = "Cy" }];
        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Editable, true)
            .Add(x => x.OnEditing, EventCallback.Factory.Create<NxGridEditingArgs<Row>>(this, async a =>
            {
                if (!slowEditing) return;
                if (startCalls++ == 0) await release.Task;
                a.Cancel = refuse;
            }))
            .Add(x => x.OnUpdating, EventCallback.Factory.Create<NxGridUpdatingArgs<Row>>(this, async a =>
            {
                if (slowEditing || a.Kind != NxGridUpdateKind.Edit) return;
                if (startCalls++ == 0) await release.Task;
                a.Cancel = refuse;
            }))
            .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, a =>
            {
                updates++;
                foreach (var r in a.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
            }))
            .Add(x => x.OnSelectionChanged, EventCallback.Factory.Create<NxGridSelectionArgs<Row>>(this, a => selection = a))
            .Add(x => x.OnEditCancelled, EventCallback.Factory.Create<NxGridEditCancelledArgs<Row>>(this, _ => cancelled++))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Note))));
    }

    private static Task GridKey(IRenderedComponent<NxGrid<Row>> cut, string key) =>
        cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key });

    // Selects row 0's Name cell and types `first` there, leaving the edit start awaiting the host.
    private async Task StartTyping(IRenderedComponent<NxGrid<Row>> cut, string first)
    {
        await cut.FindAll(".nx-grid-row .nx-grid-cell")[0].TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0 });
        _ = cut.InvokeAsync(() => GridKey(cut, first));
        cut.WaitForAssertion(() => Assert.That(startCalls, Is.EqualTo(1)));
    }

    // Sends `keys` while the host is still deciding, then lets it answer.
    private async Task TypeThenRelease(IRenderedComponent<NxGrid<Row>> cut, params string[] keys)
    {
        foreach (var key in keys)
            _ = cut.InvokeAsync(() => GridKey(cut, key));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty, "no editor while the host decides");
        await cut.InvokeAsync(release.SetResult);
    }

    private static string? EditorAt(IRenderedComponent<NxGrid<Row>> cut, int row, int col) =>
        cut.FindAll(".nx-grid-row")[row].QuerySelectorAll(".nx-grid-cell")[col]
            .QuerySelector(".nx-grid-edit-input")?.GetAttribute("value");

    private (int Row, int Col) Active => (selection!.Ranges[^1].StartRow, selection.Ranges[^1].StartCol);

    [TestCase(false)]
    [TestCase(true)]
    public async Task SecondCharacter_JoinsTheFirstInOneEditor(bool slowEditing)
    {
        var cut = RenderGrid(slowEditing);
        await StartTyping(cut, "a");

        await TypeThenRelease(cut, "b");

        cut.WaitForAssertion(() => Assert.That(EditorAt(cut, 0, 0), Is.EqualTo("ab")));
        Assert.That(startCalls, Is.EqualTo(1), "the host is asked once");
    }

    [TestCase(false, "Enter", 1, 0)]
    [TestCase(false, "Tab", 0, 1)]
    [TestCase(true, "Enter", 1, 0)]
    [TestCase(true, "Tab", 0, 1)]
    public async Task CommitKey_CommitsTheCharacterThenMoves(bool slowEditing, string key, int row, int col)
    {
        var cut = RenderGrid(slowEditing);
        await StartTyping(cut, "q");

        await TypeThenRelease(cut, key);

        cut.WaitForAssertion(() => Assert.That(rows[0].Name, Is.EqualTo("q")));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty, "the editor is closed");
        Assert.That(Active, Is.EqualTo((row, col)));
        Assert.That(updates, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Escape_CancelsTheEditThatOpened(bool slowEditing)
    {
        var cut = RenderGrid(slowEditing);
        await StartTyping(cut, "q");

        await TypeThenRelease(cut, "Escape");

        cut.WaitForAssertion(() => Assert.That(cancelled, Is.EqualTo(1)));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty);
        Assert.That(rows[0].Name, Is.EqualTo("Ann"));
        Assert.That(updates, Is.Zero);
        Assert.That(Active, Is.EqualTo((0, 0)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task HostRefuses_HeldKeysAreDropped(bool slowEditing)
    {
        var cut = RenderGrid(slowEditing, refuse: true);
        await StartTyping(cut, "a");

        await TypeThenRelease(cut, "b", "Enter");

        Assert.That(startCalls, Is.EqualTo(1), "b does not ask the host again");
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Is.Empty);
        Assert.That(Active, Is.EqualTo((0, 0)), "Enter does not move the selection");
        Assert.That(updates, Is.Zero);
    }

    [Test]
    public async Task DoubleClick_WhileTheHostDecides_IsIgnored()
    {
        var cut = RenderGrid();
        await StartTyping(cut, "a");

        _ = cut.InvokeAsync(() => cut.FindAll(".nx-grid-row")[1].QuerySelectorAll(".nx-grid-cell")[0]
            .TriggerEventAsync("ondblclick", new MouseEventArgs()));
        await cut.InvokeAsync(release.SetResult);

        cut.WaitForAssertion(() => Assert.That(EditorAt(cut, 0, 0), Is.EqualTo("a")));
        Assert.That(startCalls, Is.EqualTo(1));
        Assert.That(cut.FindAll(".nx-grid-edit-input"), Has.Count.EqualTo(1));
    }
}
