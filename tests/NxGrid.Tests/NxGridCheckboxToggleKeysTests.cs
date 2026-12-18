using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

// Keys typed while a Space toggle awaits the host are held and replayed once it returns.
// See docs/behavior.md, "Typing across a commit".
[TestFixture]
public class NxGridCheckboxToggleKeysTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public bool Done { get; set; }
    }

    private List<Row> rows = [];
    private TaskCompletionSource release = new();
    private int slowCalls;
    private int updatingCalls;
    private int updates;
    private int running;
    private int maxRunning;

    // The first call of the `slow` handler (OnEditing, OnUpdating or OnUpdate) waits on `release`.
    private IRenderedComponent<NxGrid<Row>> RenderGrid(string slow, bool refuse = false)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        release = new(); slowCalls = 0; updatingCalls = 0; updates = 0; running = 0; maxRunning = 0;
        rows = [new() { Name = "Ann" }, new() { Name = "Bob" }];

        async Task Host(string name)
        {
            maxRunning = Math.Max(maxRunning, ++running);
            if (name == slow && slowCalls++ == 0) await release.Task;
            running--;
        }

        return Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Editable, true)
            .Add(x => x.OnEditing, EventCallback.Factory.Create<NxGridEditingArgs<Row>>(this, _ => Host("OnEditing")))
            .Add(x => x.OnUpdating, EventCallback.Factory.Create<NxGridUpdatingArgs<Row>>(this, async a =>
            {
                updatingCalls++;
                await Host("OnUpdating");
                a.Cancel = refuse;
            }))
            .Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, async a =>
            {
                updates++;
                await Host("OnUpdate");
                foreach (var r in a.Rows) foreach (var c in r.Changes) c.Apply(r.Row);
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Done))
                .Add(x => x.CheckBox, true)));
    }

    private static Task Press(IRenderedComponent<NxGrid<Row>> cut, string key) =>
        cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = key });

    // Selects row 0's checkbox with the keyboard and presses Space, leaving the toggle awaiting the host.
    private async Task StartToggle(IRenderedComponent<NxGrid<Row>> cut)
    {
        await Press(cut, "ArrowDown");
        await Press(cut, "ArrowRight");
        _ = cut.InvokeAsync(() => Press(cut, " "));
        cut.WaitForAssertion(() => Assert.That(slowCalls, Is.EqualTo(1)));
    }

    private async Task PressThenRelease(IRenderedComponent<NxGrid<Row>> cut, params string[] keys)
    {
        foreach (var key in keys)
            _ = cut.InvokeAsync(() => Press(cut, key));
        await cut.InvokeAsync(release.SetResult);
    }

    [TestCase("OnEditing")]
    [TestCase("OnUpdating")]
    [TestCase("OnUpdate")]
    public async Task SecondSpace_TogglesBackAfterTheFirst(string slow)
    {
        var cut = RenderGrid(slow);
        await StartToggle(cut);

        await PressThenRelease(cut, " ");

        cut.WaitForAssertion(() => Assert.That(updates, Is.EqualTo(2)));
        Assert.That(rows[0].Done, Is.False, "on, then off again");
        Assert.That(maxRunning, Is.EqualTo(1), "the handlers never overlap");
    }

    [TestCase("OnEditing")]
    [TestCase("OnUpdating")]
    [TestCase("OnUpdate")]
    public async Task SpaceDownSpace_TicksTwoRowsInTurn(string slow)
    {
        var cut = RenderGrid(slow);
        await StartToggle(cut);

        await PressThenRelease(cut, "ArrowDown", " ");

        cut.WaitForAssertion(() => Assert.That(updates, Is.EqualTo(2)));
        Assert.That(rows.Select(r => r.Done), Is.EqualTo(new[] { true, true }));
        Assert.That(maxRunning, Is.EqualTo(1), "the handlers never overlap");
    }

    [Test]
    public async Task RefusedToggle_KeysBehindItStillAct()
    {
        var cut = RenderGrid("OnUpdating", refuse: true);
        await StartToggle(cut);

        await PressThenRelease(cut, "ArrowDown", " ");

        cut.WaitForAssertion(() => Assert.That(updatingCalls, Is.EqualTo(2)));
        Assert.That(updates, Is.Zero);
        Assert.That(maxRunning, Is.EqualTo(1), "the handlers never overlap");
    }
}
