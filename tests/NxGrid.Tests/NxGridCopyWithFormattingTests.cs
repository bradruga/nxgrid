using Bunit;
using Microsoft.AspNetCore.Components.Web;
using NUnit.Framework;
using System.Linq.Expressions;

namespace NxGrid.Tests;

/// <summary>
/// Copy with formatting: the menu item, the HTML table it writes next to the plain text, and
/// which CellStyle declarations make it into that table.
/// </summary>
[TestFixture]
public class NxGridCopyWithFormattingTests : BunitContext
{
    private class Row
    {
        public string Name { get; set; } = "";
        public int Qty { get; set; }
        public string Note { get; set; } = "";
    }

    private const string B = "border:1px solid var(--nx-grid-border);padding:2px 6px;";

    private JSRuntimeInvocationHandler textHandler = default!;
    private JSRuntimeInvocationHandler htmlHandler = default!;

    private IRenderedComponent<NxGrid<Row>> RenderGrid(
        Func<Row, NxGridColumn<Row>, NxGridCellStyle?>? cellStyle = null,
        bool showCopyWithFormatting = true)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        textHandler = JSInterop.SetupVoid("copyToClipboard", _ => true);
        textHandler.SetVoidResult();
        htmlHandler = JSInterop.SetupVoid("copyHtmlToClipboard", _ => true);
        htmlHandler.SetVoidResult();

        List<Row> rows =
        [
            new() { Name = "Alice", Qty = 3, Note = "a < b & c" },
            new() { Name = "Bob",   Qty = 7, Note = "line one\nline two" },
            new() { Name = "Cara",  Qty = 9, Note = "" },
        ];
        return Render<NxGrid<Row>>(p =>
        {
            p.Add(x => x.Data, rows)
             .Add(x => x.ShowCopyWithFormatting, showCopyWithFormatting);
            if (cellStyle != null) p.Add(x => x.CellStyle, cellStyle);
            p.AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Name)));
            p.AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Qty))
                .Add(x => x.Alignment, NxGridColumnAlignment.Right));
            p.AddChildContent<NxGridColumn<Row>>(col => col
                .Add(x => x.Property, (Expression<Func<Row, object?>>)(r => r.Note)));
        });
    }

    private static AngleSharp.Dom.IElement Cell(IRenderedComponent<NxGrid<Row>> cut, int r, int c) =>
        cut.FindAll(".nx-grid-row")[r].QuerySelectorAll(".nx-grid-cell")[c];

    private static async Task Click(IRenderedComponent<NxGrid<Row>> cut, int r, int c, bool ctrl = false, bool shift = false)
    {
        await Cell(cut, r, c).TriggerEventAsync("onmousedown", new MouseEventArgs { Button = 0, CtrlKey = ctrl, ShiftKey = shift });
        await Cell(cut, r, c).TriggerEventAsync("onmouseup", new MouseEventArgs { Button = 0 });
    }

    private static List<string> MenuLabels(IRenderedComponent<NxGrid<Row>> cut) =>
        cut.FindAll(".nx-grid-context-menu .nx-grid-context-item").Select(i => i.TextContent.Trim()).ToList();

    private static void ClickMenuItem(IRenderedComponent<NxGrid<Row>> cut, string label) =>
        cut.FindAll(".nx-grid-context-menu .nx-grid-context-item").First(i => i.TextContent.Trim() == label).Click();

    private (string Html, string Text) CopyWithFormatting(IRenderedComponent<NxGrid<Row>> cut, int row = 0, int col = 0)
    {
        Cell(cut, row, col).ContextMenu();
        ClickMenuItem(cut, "Copy with formatting");
        var args = htmlHandler.Invocations.Last().Arguments;
        return ((string)args[0]!, (string)args[1]!);
    }

    [Test]
    public void MenuItem_FollowsCopyWithHeaders_HiddenByParameter()
    {
        var cut = RenderGrid();
        Cell(cut, 0, 0).ContextMenu();
        var labels = MenuLabels(cut);
        Assert.That(labels.IndexOf("Copy with formatting"), Is.EqualTo(labels.IndexOf("Copy with headers") + 1));

        var hidden = RenderGrid(showCopyWithFormatting: false);
        Cell(hidden, 0, 0).ContextMenu();
        Assert.That(MenuLabels(hidden), Does.Not.Contain("Copy with formatting"));
    }

    [Test]
    public async Task PlainPart_EqualsCopyWithHeaders()
    {
        var cut = RenderGrid();
        await Click(cut, 0, 0);
        await Click(cut, 2, 1, shift: true);

        var (_, text) = CopyWithFormatting(cut);
        Cell(cut, 0, 0).ContextMenu();
        ClickMenuItem(cut, "Copy with headers");

        Assert.That(text, Is.EqualTo((string)textHandler.Invocations.Last().Arguments[0]!));
        Assert.That(text, Does.StartWith("Name\tQty\n"));
    }

    [Test]
    public async Task Html_HeaderRow_Alignment_EncodedText()
    {
        var cut = RenderGrid();
        await Click(cut, 0, 0);
        await Click(cut, 1, 2, shift: true);

        var (html, _) = CopyWithFormatting(cut);

        Assert.That(html, Does.StartWith("<table"));
        Assert.That(html, Does.Contain($"<tr><th style=\"{B}\">Name</th><th style=\"{B}\">Qty</th><th style=\"{B}\">Note</th></tr>"));
        Assert.That(html, Does.Contain($"<td style=\"{B}text-align:right;\">3</td>"));
        Assert.That(html, Does.Contain($"<td style=\"{B}\">a &lt; b &amp; c</td>"));
        Assert.That(html, Does.Contain("line one<br style=\"mso-data-placement:same-cell\">line two"));
    }

    [Test]
    public async Task Html_KeepsColorsAndFont_DropsLayoutBordersAndGradients()
    {
        var cut = RenderGrid((row, col) => col.EffectiveTitle != "Name" ? null : row.Name switch
        {
            "Alice" => new() { Style = "background-color:#cfe2ff;padding:4px;font-weight:bold", Border = "1px solid red" },
            "Bob"   => new() { Style = "background:var(--status-late, #f8d7da);color:#842029" },
            _       => new() { Style = "background:linear-gradient(red,blue);font-style:italic" },
        });
        await Click(cut, 0, 0);
        await Click(cut, 2, 0, shift: true);

        var (html, _) = CopyWithFormatting(cut);

        Assert.That(html, Does.Contain($"<td style=\"{B}background-color:#cfe2ff;font-weight:bold;\">Alice</td>"));
        Assert.That(html, Does.Contain($"<td style=\"{B}background-color:var(--status-late, #f8d7da);color:#842029;\">Bob</td>"),
            "var() is left for the JS side to resolve");
        Assert.That(html, Does.Contain($"<td style=\"{B}font-style:italic;\">Cara</td>"));
    }

    [Test]
    public async Task MultiRange_GapBetweenRanges_IsEmptyCell()
    {
        var cut = RenderGrid();
        await Click(cut, 0, 0);
        await Click(cut, 0, 2, ctrl: true);

        var (html, text) = CopyWithFormatting(cut, 0, 2);

        Assert.That(html, Does.Contain($"<tr><td style=\"{B}\">Alice</td><td style=\"{B}\"></td><td style=\"{B}\">a &lt; b &amp; c</td></tr>"));
        Assert.That(text, Is.EqualTo("Name\tQty\tNote\nAlice\t\ta < b & c"));
    }

    [Test]
    public async Task CtrlC_StaysPlainText()
    {
        var cut = RenderGrid();
        await Click(cut, 0, 0);

        await cut.Find(".nx-grid").TriggerEventAsync("onkeydown", new KeyboardEventArgs { Key = "c", CtrlKey = true });

        Assert.That(textHandler.Invocations, Has.Count.EqualTo(1));
        Assert.That(htmlHandler.Invocations, Is.Empty);
    }
}
