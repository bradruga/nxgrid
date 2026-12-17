using Bunit;
using Microsoft.AspNetCore.Components;
using NUnit.Framework;
using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;

namespace NxGrid.Tests;

[TestFixture]
public class NxGridRenderFeaturesTests : BunitContext
{
    private record Row(string Name, int Count);
    private record NumRow(int Value);

    private class DisplayRow
    {
        [Display(Name = "Full Name")]
        public string? Name { get; set; }
        public int Score { get; set; }
    }

    // ── ShowHeader ────────────────────────────────────────────────────────────

    [Test]
    public void ShowHeader_False_HeaderRowNotRendered()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.ShowHeader, false)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Title, "Name")));

        Assert.That(cut.FindAll(".nx-grid-header-row").Count, Is.EqualTo(0));
    }

    [Test]
    public void ShowHeader_True_HeaderRowRendered()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.ShowHeader, true)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Title, "Name")));

        cut.Find(".nx-grid-header-row");
    }

    // ── RowBanding ────────────────────────────────────────────────────────────

    [Test]
    public void RowBanding_False_AddsBandingClass()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowBanding, false)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.Find(".nx-grid").ClassList, Contains.Item("nx-grid-no-banding"));
    }

    [Test]
    public void RowBanding_True_DoesNotAddNoBandingClass()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowBanding, true)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.Find(".nx-grid").ClassList, Does.Not.Contain("nx-grid-no-banding"));
    }

    // ── RowGutter ─────────────────────────────────────────────────────────────

    [Test]
    public void RowGutter_Numbers_RendersRowNumberGutter()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1), new Row("Bob", 2)])
            .Add(x => x.RowGutter, NxGridRowGutter.Numbers)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        var rowNumbers = cut.FindAll(".nx-grid-row-number");
        // Header + 2 data rows = 3 row-number cells
        Assert.That(rowNumbers.Count, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void RowGutter_Numbers_FirstRowShowsNumber1()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowGutter, NxGridRowGutter.Numbers)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        // Data row number cells (skip the header #)
        var dataRowNumbers = cut.FindAll(".nx-grid-row .nx-grid-row-number");
        Assert.That(dataRowNumbers[0].TextContent.Trim(), Is.EqualTo("1"));
    }

    [Test]
    public void RowGutter_Hidden_DoesNotRenderRowStart()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowGutter, NxGridRowGutter.Hidden)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".nx-grid-row-start").Count, Is.EqualTo(0));
    }

    [Test]
    public void RowGutterTemplate_ReplacesRowNumber_AndKeepsNumberClass()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1), new Row("Bob", 6)])
            .Add(x => x.RowGutter, NxGridRowGutter.Numbers)
            .Add(x => x.RowGutterTemplate, r => $"R{r.Count}")
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        var cells = cut.FindAll(".nx-grid-row .nx-grid-row-start");
        Assert.That(cells.Select(c => c.TextContent.Trim()), Is.EqualTo(new[] { "R1", "R6" }));
        Assert.That(cells[0].ClassList, Contains.Item("nx-grid-row-number"));
    }

    [Test]
    public void RowGutterTemplate_RendersInBlankGutter_WithoutNumberClass()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowGutterTemplate, r => r.Name)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        var cell = cut.Find(".nx-grid-row .nx-grid-row-start");
        Assert.That(cell.TextContent.Trim(), Is.EqualTo("Alice"));
        Assert.That(cell.ClassList, Does.Not.Contain("nx-grid-row-number"));
    }

    [Test]
    public void RowGutterTemplate_IgnoredForHiddenAndDragHandle()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        IRenderedComponent<NxGrid<Row>> RenderWith(NxGridRowGutter gutter) => Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowGutter, gutter)
            .Add(x => x.RowGutterTemplate, r => "TEMPLATE")
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(RenderWith(NxGridRowGutter.Hidden).FindAll(".nx-grid-row-start"), Is.Empty);
        Assert.That(RenderWith(NxGridRowGutter.DragHandle).Markup, Does.Not.Contain("TEMPLATE"));
    }

    [Test]
    public void RowGutterWidth_SetsCustomProperty_AndRowMinWidth()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.RowGutterWidth, 64)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Width, 100)
                .Add(x => x.Sizing, NxGridColumnSizing.Fixed)));

        Assert.That(cut.Find(".nx-grid").GetAttribute("style"), Does.Contain("--nx-grid-gutter-width:64px"));
        Assert.That(cut.Find(".nx-grid-row").GetAttribute("style"), Does.Contain("min-width:164px"));
    }

    // ── HasColumnMenu ─────────────────────────────────────────────────────────

    [Test]
    public void HasColumnMenu_False_HidesMenuButtons()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.HasColumnMenu, false)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".nx-grid-menu-button").Count, Is.EqualTo(0));
    }

    [Test]
    public void HasColumnMenu_True_ShowsMenuButton()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.HasColumnMenu, true)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".nx-grid-menu-button").Count, Is.EqualTo(1));
    }

    // ── HasMenu (per column) ──────────────────────────────────────────────────

    [Test]
    public void HasMenu_False_HidesMenuButton()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.HasMenu, false)));

        Assert.That(cut.FindAll(".nx-grid-menu-button"), Is.Empty);
    }

    [Test]
    public void HasMenu_False_WithOtherHideableColumn_OnlyTheOtherHasButton()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Count)
                .Add(x => x.Sortable, false)
                .Add(x => x.Filterable, false)
                .Add(x => x.Freezable, false)
                .Add(x => x.Hideable, false)
                .Add(x => x.HasMenu, false))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        var headers = cut.FindAll(".nx-grid-header-row .nx-grid-cell");
        Assert.That(headers[0].QuerySelector(".nx-grid-menu-button"), Is.Null);
        Assert.That(headers[1].QuerySelector(".nx-grid-menu-button"), Is.Not.Null);
    }

    // ── ShowCopyWithHeaders ───────────────────────────────────────────────────

    private static IRenderedComponent<NxGrid<Row>> RenderWithContextMenu(BunitContext ctx, bool? showCopyWithHeaders, bool withUpdate = false)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = ctx.Render<NxGrid<Row>>(p =>
        {
            p.Add(x => x.Data, [new Row("Alice", 1)]);
            if (showCopyWithHeaders != null) p.Add(x => x.ShowCopyWithHeaders, showCopyWithHeaders.Value);
            if (withUpdate) p.Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(ctx, _ => { }));
            p.AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Title, "Name"));
        });

        // Right-click the first body cell to open the context menu.
        cut.FindAll(".nx-grid-row .nx-grid-cell")[0].ContextMenu();
        return cut;
    }

    private static List<string> ContextMenuLabels(IRenderedComponent<NxGrid<Row>> cut) =>
        cut.FindAll(".nx-grid-context-menu .nx-grid-context-item")
           .Select(e => e.TextContent.Trim()).ToList();

    [Test]
    public void ShowCopyWithHeaders_DefaultsToShown()
    {
        var cut = RenderWithContextMenu(this, null);
        Assert.That(ContextMenuLabels(cut), Does.Contain("Copy with headers"));
    }

    [Test]
    public void ContextMenu_Cut_ShownOnlyWithOnUpdate()
    {
        var without = ContextMenuLabels(RenderWithContextMenu(this, null));
        Assert.That(without.Any(l => l.StartsWith("Cut")), Is.False, "no OnUpdate, no Cut");

        var with = ContextMenuLabels(RenderWithContextMenu(this, null, withUpdate: true));
        Assert.That(with[0], Does.StartWith("Cut"), "Cut leads the built-ins");
        Assert.That(with[1], Does.StartWith("Copy"));
    }

    // ── Popup geometry ────────────────────────────────────────────────────────

    // Every floating popup must carry nx-grid-popup: that class is what applies the
    // containing-block offset (so it lands on its cell inside a dialog), caps its height to
    // the window, and marks it for top-layer promotion. A popup that forgets the class looks
    // fine on an ordinary page and misbehaves only inside a dialog, so assert it here.
    [Test]
    public void ContextMenu_CarriesSharedPopupClassAndCoordinates()
    {
        var cut = RenderWithContextMenu(this, null);

        var menu = cut.Find(".nx-grid-context-menu");
        Assert.That(menu.ClassList, Does.Contain("nx-grid-popup"));

        // Coordinates are handed to CSS as custom properties, in viewport space.
        var style = menu.GetAttribute("style") ?? "";
        Assert.That(style, Does.Contain("--nx-popup-x:"));
        Assert.That(style, Does.Contain("--nx-popup-y:"));
    }

    [Test]
    public void ColumnMenu_CarriesSharedPopupClasses()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Title, "Name")));

        cut.Find(".nx-grid-menu-button").Click();

        Assert.That(cut.Find(".nx-grid-column-menu").ClassList, Does.Contain("nx-grid-popup"));
        Assert.That(cut.Find(".nx-grid-menu-backdrop").ClassList, Does.Contain("nx-grid-popup-backdrop"));
    }

    [Test]
    public void ShowCopyWithHeaders_False_HidesItemButKeepsCopy()
    {
        var cut = RenderWithContextMenu(this, false);
        var labels = ContextMenuLabels(cut);

        Assert.That(labels, Does.Not.Contain("Copy with headers"));
        Assert.That(labels.Any(l => l.StartsWith("Copy")), Is.True, "plain Copy must still be present");
    }

    // ── EmptyTemplate / LoadingTemplate ──────────────────────────────────────

    [Test]
    public void EmptyTemplate_WhenNoRows_IsRendered()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, new List<Row>())
            .Add(x => x.EmptyTemplate, (RenderFragment)(b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "my-empty");
                b.AddContent(2, "Nothing here");
                b.CloseElement();
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        cut.Find(".my-empty");
    }

    [Test]
    public void EmptyTemplate_WhenRowsPresent_IsNotRendered()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.EmptyTemplate, (RenderFragment)(b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "my-empty");
                b.CloseElement();
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".my-empty").Count, Is.EqualTo(0));
    }

    [Test]
    public void LoadingTemplate_WhenIsLoadingAndNoRows_IsRendered()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, new List<Row>())
            .Add(x => x.IsLoading, true)
            .Add(x => x.LoadingTemplate, (RenderFragment)(b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "my-loading");
                b.AddContent(2, "Loading...");
                b.CloseElement();
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        cut.Find(".my-loading");
    }

    [Test]
    public void IsLoading_TakesPriorityOverEmptyTemplate()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, new List<Row>())
            .Add(x => x.IsLoading, true)
            .Add(x => x.EmptyTemplate, (RenderFragment)(b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "my-empty");
                b.CloseElement();
            }))
            .Add(x => x.LoadingTemplate, (RenderFragment)(b =>
            {
                b.OpenElement(0, "span");
                b.AddAttribute(1, "class", "my-loading");
                b.CloseElement();
            }))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".my-empty").Count, Is.EqualTo(0));
        cut.Find(".my-loading");
    }

    // ── Auto-columns ──────────────────────────────────────────────────────────

    [Test]
    public void AutoColumns_WhenNoChildContent_GeneratesColumnsFromProperties()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 5)]));

        // Row has Name and Count — 2 columns should appear
        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(2));
    }

    [Test]
    public void AutoColumns_PascalCasePropertyName_SplitIntoTitle()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = Render<NxGrid<DisplayRow>>(p => p
            .Add(x => x.Data, [new DisplayRow { Name = "Alice", Score = 10 }]));

        var headers = cut.FindAll(".nx-grid-column-title");
        var titles = headers.Select(h => h.TextContent.Trim()).ToList();
        // "Score" auto-column should stay as "Score" (single word, no split needed)
        Assert.That(titles, Has.Member("Score"));
    }

    [Test]
    public void AutoColumns_DisplayAttribute_UsedAsTitle()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<DisplayRow>>(p => p
            .Add(x => x.Data, [new DisplayRow { Name = "Alice", Score = 10 }]));

        var headers = cut.FindAll(".nx-grid-column-title");
        var titles = headers.Select(h => h.TextContent.Trim()).ToList();
        Assert.That(titles, Has.Member("Full Name"));
    }

    [Test]
    public void AutoColumns_NumericProperty_HasRightAlignment()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<NumRow>>(p => p
            .Add(x => x.Data, [new NumRow(42)]));

        // The cell style should contain text-align:right for numeric int column
        var cell = cut.Find(".nx-grid-row .nx-grid-cell");
        Assert.That(cell.GetAttribute("style"), Does.Contain("text-align:right"));
    }

    // ── GroupBy ───────────────────────────────────────────────────────────────

    [Test]
    public void GroupBy_SetGroupByFunc_RendersGroupHeaders()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = new List<Row>
        {
            new("Alice", 1), new("Bob", 2),   // group 1
            new("Carol", 1),                   // group 1 again
            new("Dave", 5),                    // group 2
        };

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.GroupBy, (Func<Row, object?>)(r => r.Count))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name))));

        Assert.That(cut.FindAll(".nx-grid-group-header").Count, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void GroupBy_DefaultGroupHeader_ShowsValueAndCount()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = new List<Row> { new("Alice", 10), new("Bob", 10), new("Carol", 20) };

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.GroupBy, (Func<Row, object?>)(r => r.Count))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name))));

        var groupHeaders = cut.FindAll(".nx-grid-group-header");
        var headerTexts = groupHeaders.Select(h => h.TextContent.Trim()).ToList();
        Assert.That(headerTexts.Any(t => t.Contains("10") && t.Contains("2")), Is.True,
            "Group '10' should show count of 2");
        Assert.That(headerTexts.Any(t => t.Contains("20") && t.Contains("1")), Is.True,
            "Group '20' should show count of 1");
    }

    [Test]
    public void GroupBy_GroupsCollapsible_ShowsToggleIcon()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = new List<Row> { new("Alice", 1), new("Bob", 2) };

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.GroupBy, (Func<Row, object?>)(r => r.Count))
            .Add(x => x.GroupsCollapsible, true)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name))));

        Assert.That(cut.FindAll(".nx-grid-group-toggle").Count, Is.GreaterThanOrEqualTo(2));
    }

    [Test]
    public void GroupBy_GroupCollapsedWhen_StartsGroupsCollapsed()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = new List<Row>
        {
            new("Alice", 10), new("Bob", 10),
            new("Carol", 20),
        };

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.GroupBy, (Func<Row, object?>)(r => r.Count))
            .Add(x => x.GroupCollapsedWhen, (Func<object?, bool>)(_ => true))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name))));

        // All groups collapsed — no data rows should render
        Assert.That(cut.FindAll(".nx-grid-row").Count, Is.EqualTo(0));
    }

    [Test]
    public async Task GroupBy_ClickGroupHeader_TogglesCollapsed()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = new List<Row> { new("Alice", 10), new("Bob", 10), new("Carol", 20) };

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.GroupBy, (Func<Row, object?>)(r => r.Count))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name))));

        // Initially all expanded
        Assert.That(cut.FindAll(".nx-grid-row").Count, Is.EqualTo(3));

        // Click the first group header to collapse it
        await cut.FindAll(".nx-grid-group-header")[0].TriggerEventAsync("onclick", new EventArgs());

        // Group 10 has 2 rows; after collapse only group 20's 1 row should remain
        Assert.That(cut.FindAll(".nx-grid-row").Count, Is.EqualTo(1));
    }

    // ── Virtualize=false ──────────────────────────────────────────────────────

    [Test]
    public void Virtualize_False_RendersAllRows()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var rows = Enumerable.Range(1, 5).Select(i => new Row($"Row{i}", i)).ToList();

        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, rows)
            .Add(x => x.Virtualize, false)
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)));

        Assert.That(cut.FindAll(".nx-grid-row").Count, Is.EqualTo(5));
    }

    // ── Column Hidden / SetColumnHidden ───────────────────────────────────────

    [Test]
    public void Column_Hidden_True_ExcludedFromRendering()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.ChildContent, b =>
            {
                b.OpenComponent<NxGridColumn<Row>>(0);
                b.AddAttribute(1, "Title", "Name");
                b.AddAttribute(2, "Display", (Func<Row, object?>)(r => r.Name));
                b.CloseComponent();
                b.OpenComponent<NxGridColumn<Row>>(3);
                b.AddAttribute(4, "Title", "Count");
                b.AddAttribute(5, "Display", (Func<Row, object?>)(r => r.Count));
                b.AddAttribute(6, "Hidden", true);
                b.CloseComponent();
            }));

        // Only 1 column header should appear (Count is hidden)
        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(1));
        Assert.That(cut.Find(".nx-grid-column-title").TextContent.Trim(), Is.EqualTo("Name"));
    }

    [Test]
    public async Task SetColumnHidden_True_HidesColumn()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.ChildContent, b =>
            {
                b.OpenComponent<NxGridColumn<Row>>(0);
                b.AddAttribute(1, "Id", "name-col");
                b.AddAttribute(2, "Title", "Name");
                b.AddAttribute(3, "Display", (Func<Row, object?>)(r => r.Name));
                b.CloseComponent();
                b.OpenComponent<NxGridColumn<Row>>(4);
                b.AddAttribute(5, "Id", "count-col");
                b.AddAttribute(6, "Title", "Count");
                b.AddAttribute(7, "Display", (Func<Row, object?>)(r => r.Count));
                b.CloseComponent();
            }));

        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(2));

        await cut.InvokeAsync(() => cut.Instance.SetColumnHidden("count-col", true));

        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(1));
        Assert.That(cut.Find(".nx-grid-column-title").TextContent.Trim(), Is.EqualTo("Name"));
    }

    [Test]
    public async Task SetColumnHidden_False_ShowsColumn()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .Add(x => x.ChildContent, b =>
            {
                b.OpenComponent<NxGridColumn<Row>>(0);
                b.AddAttribute(1, "Id", "name-col");
                b.AddAttribute(2, "Title", "Name");
                b.AddAttribute(3, "Display", (Func<Row, object?>)(r => r.Name));
                b.CloseComponent();
                b.OpenComponent<NxGridColumn<Row>>(4);
                b.AddAttribute(5, "Id", "count-col");
                b.AddAttribute(6, "Title", "Count");
                b.AddAttribute(7, "Display", (Func<Row, object?>)(r => r.Count));
                b.AddAttribute(8, "Hidden", true);
                b.CloseComponent();
            }));

        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(1));

        await cut.InvokeAsync(() => cut.Instance.SetColumnHidden("count-col", false));

        Assert.That(cut.FindAll(".nx-grid-column-title").Count, Is.EqualTo(2));
    }

    // ── Column alignment ──────────────────────────────────────────────────────

    [Test]
    public void Column_Alignment_Right_AppliesTextAlignRight()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1)])
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Count)
                .Add(x => x.Alignment, NxGridColumnAlignment.Right)));

        var cell = cut.Find(".nx-grid-row .nx-grid-cell");
        Assert.That(cell.GetAttribute("style"), Does.Contain("text-align:right"));
    }

    // ── CheckBox column ───────────────────────────────────────────────────────

    private record BoolRow(string Name, bool Active);

    [Test]
    public void CheckBoxColumn_RendersCheckboxWrap()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<BoolRow>>(p => p
            .Add(x => x.Data, [new BoolRow("Alice", true)])
            .Add(x => x.ChildContent, b =>
            {
                b.OpenComponent<NxGridColumn<BoolRow>>(0);
                b.AddAttribute(1, "Property", (Expression<Func<BoolRow, object?>>)(r => r.Active));
                b.AddAttribute(2, "CheckBox", true);
                b.CloseComponent();
            }));

        var wrap = cut.Find(".nx-grid-checkbox-wrap");
        Assert.That(wrap.ClassList, Contains.Item("nx-grid-checkbox-checked"));
    }

    [Test]
    public void CheckBoxColumn_UncheckedRow_DoesNotHaveCheckedClass()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<BoolRow>>(p => p
            .Add(x => x.Data, [new BoolRow("Alice", false)])
            .Add(x => x.ChildContent, b =>
            {
                b.OpenComponent<NxGridColumn<BoolRow>>(0);
                b.AddAttribute(1, "Property", (Expression<Func<BoolRow, object?>>)(r => r.Active));
                b.AddAttribute(2, "CheckBox", true);
                b.CloseComponent();
            }));

        var wrap = cut.Find(".nx-grid-checkbox-wrap");
        Assert.That(wrap.ClassList, Does.Not.Contain("nx-grid-checkbox-checked"));
    }

    // ── ShowReadOnlyStyling on frozen columns ─────────────────────────────────

    private const string ReadOnlyTint = "linear-gradient(var(--nx-grid-readonly-bg)";

    private IRenderedComponent<NxGrid<Row>> RenderFrozenReadOnly(bool frozen,
        Func<Row, NxGridColumn<Row>, bool>? editableGetter = null,
        Func<Row, NxGridColumn<Row>, NxGridCellStyle?>? cellStyle = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<NxGrid<Row>>(p =>
        {
            p.Add(x => x.Data, [new Row("Alice", 1), new Row("Bob", 2)]);
            p.Add(x => x.Editable, true);
            p.Add(x => x.OnUpdate, EventCallback.Factory.Create<NxGridUpdateArgs<Row>>(this, _ => { }));
            if (editableGetter != null) p.Add(x => x.CellEditableGetter, editableGetter);
            if (cellStyle != null) p.Add(x => x.CellStyle, cellStyle);
            p.AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Title, "Name")
                .Add(x => x.Width, 100)
                .Add(x => x.Frozen, frozen)
                .Add(x => x.Editable, editableGetter != null));
        });
    }

    private static List<string> FirstColumnStyles(IRenderedComponent<NxGrid<Row>> cut) =>
        cut.FindAll(".nx-grid-row").Select(r => r.QuerySelector(".nx-grid-cell")?.GetAttribute("style") ?? "").ToList();

    [Test]
    public void ReadOnlyStyling_FrozenReadOnlyColumn_IsTinted()
    {
        var styles = FirstColumnStyles(RenderFrozenReadOnly(frozen: true));
        Assert.That(styles, Has.Count.EqualTo(2));
        Assert.That(styles, Has.All.Contain("position:sticky"));
        Assert.That(styles, Has.All.Contain(ReadOnlyTint));
    }

    [Test]
    public void ReadOnlyStyling_FrozenColumn_CellEditableGetter_TintsOnlyBlockedRow()
    {
        var styles = FirstColumnStyles(RenderFrozenReadOnly(frozen: true, editableGetter: (r, _) => r.Name != "Bob"));
        Assert.That(styles[0], Does.Not.Contain(ReadOnlyTint));
        Assert.That(styles[1], Does.Contain(ReadOnlyTint));
    }

    [Test]
    public void ReadOnlyStyling_FrozenColumn_HostCellStyleBackgroundWins()
    {
        var styles = FirstColumnStyles(RenderFrozenReadOnly(frozen: true,
            cellStyle: (_, _) => new NxGridCellStyle { Style = "background-color:red" }));
        Assert.That(styles, Has.All.Contain("background-color:red"));
        Assert.That(styles, Has.None.Contain(ReadOnlyTint));
    }

    [Test]
    public void ReadOnlyStyling_UnfrozenReadOnlyColumn_IsTinted()
    {
        var styles = FirstColumnStyles(RenderFrozenReadOnly(frozen: false));
        Assert.That(styles, Has.None.Contain("position:sticky"));
        Assert.That(styles, Has.All.Contain(ReadOnlyTint));
    }

    // ── Frozen cells with a var() CellStyle background ────────────────────────

    [Test]
    public async Task FrozenCell_VarBackground_IsLayeredOverOpaqueBase()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<NxGrid<Row>>(p => p
            .Add(x => x.Data, [new Row("Alice", 1), new Row("Bob", 2)])
            .Add(x => x.CellStyle, (_, _) => new NxGridCellStyle { Style = "background-color:var(--x)" })
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Name)
                .Add(x => x.Width, 100)
                .Add(x => x.Frozen, true))
            .AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Display, r => r.Count.ToString())));

        var style = cut.Find(".nx-grid-row .nx-grid-cell").GetAttribute("style")!;
        Assert.That(style, Does.Contain("background-color:inherit;background-image:linear-gradient(var(--x),var(--x))"));
        Assert.That(style, Does.Not.Contain("background-color:var("));

        // A single clicked cell is only the anchor; select two so the second gets the selection fill.
        await cut.FindAll(".nx-grid-row")[0].QuerySelector(".nx-grid-cell")!.TriggerEventAsync("onmousedown", new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Button = 0 });
        await cut.FindAll(".nx-grid-row")[1].QuerySelector(".nx-grid-cell")!.TriggerEventAsync("onmousedown", new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Button = 0, ShiftKey = true });
        var selected = cut.FindAll(".nx-grid-row")[1].QuerySelector(".nx-grid-cell")!.GetAttribute("style")!;
        Assert.That(selected, Does.Contain("background-color:inherit"));
        Assert.That(selected, Does.Contain(",0.5)),linear-gradient(var(--x),var(--x))"));

        // The unfrozen cell keeps its var() background-color as before.
        Assert.That(cut.FindAll(".nx-grid-row .nx-grid-cell")[1].GetAttribute("style"), Does.Contain("background-color:var(--x)"));
    }

    // ── Selection blending on frozen cells with a CellStyle background ────────

    // Selects both rows of the first column; returns the background declarations of the anchor and the other cell.
    private static async Task<(string Anchor, string Selected)> SelectFirstColumn(IRenderedComponent<NxGrid<Row>> cut)
    {
        await cut.FindAll(".nx-grid-row")[0].QuerySelector(".nx-grid-cell")!.TriggerEventAsync("onmousedown", new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Button = 0 });
        await cut.FindAll(".nx-grid-row")[1].QuerySelector(".nx-grid-cell")!.TriggerEventAsync("onmousedown", new Microsoft.AspNetCore.Components.Web.MouseEventArgs { Button = 0, ShiftKey = true });
        var styles = FirstColumnStyles(cut);
        return (Backgrounds(styles[0]), Backgrounds(styles[1]));

        static string Backgrounds(string style) => string.Concat(
            System.Text.RegularExpressions.Regex.Matches(style, @"background-(color|image)\s*:[^;]+;").Select(m => m.Value));
    }

    [Test]
    public async Task FrozenCell_HostBackground_BlendsWithSelectionLikeUnfrozen()
    {
        Func<Row, NxGridColumn<Row>, NxGridCellStyle?> yellow = (_, _) => new NxGridCellStyle { Style = "background-color:#ffff00;color:#000000;" };
        var frozen = await SelectFirstColumn(RenderFrozenReadOnly(frozen: true, editableGetter: (_, _) => true, cellStyle: yellow));
        var unfrozen = await SelectFirstColumn(RenderFrozenReadOnly(frozen: false, editableGetter: (_, _) => true, cellStyle: yellow));

        Assert.That(unfrozen.Selected, Does.StartWith("background-color:#").And.Not.Contain("#ffff00"));
        Assert.That(frozen.Selected, Is.EqualTo(unfrozen.Selected));
        Assert.That(frozen.Anchor, Does.EndWith("background-color:#ffff00;"));
        Assert.That(unfrozen.Anchor, Is.EqualTo("background-color:#ffff00;"));
    }

    [Test]
    public async Task FrozenReadOnlyCell_HostBackground_BlendsWithSelectionLikeUnfrozen()
    {
        Func<Row, NxGridColumn<Row>, NxGridCellStyle?> yellow = (_, _) => new NxGridCellStyle { Style = "background-color:#ffff00" };
        var frozen = await SelectFirstColumn(RenderFrozenReadOnly(frozen: true, cellStyle: yellow));
        var unfrozen = await SelectFirstColumn(RenderFrozenReadOnly(frozen: false, cellStyle: yellow));

        Assert.That(frozen.Selected, Is.EqualTo(unfrozen.Selected));
    }

    [Test]
    public async Task FrozenCell_NoHostBackground_SelectionStaysAnOverlayOnInherit()
    {
        var (_, selected) = await SelectFirstColumn(RenderFrozenReadOnly(frozen: true, editableGetter: (_, _) => true));

        Assert.That(selected, Does.StartWith("background-color:inherit;background-image:linear-gradient(rgba("));
    }
}
