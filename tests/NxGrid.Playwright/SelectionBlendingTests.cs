using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;

namespace NxGrid.Playwright;

/// <summary>
/// Walks the /selection-blending matrix — every kind of CellStyle background × frozen/scrolling ×
/// editable/read-only × unselected/drag-selected/render-selected — and compares what is actually
/// painted, read from a screenshot. See docs/behavior.md, "Cell styling and selection color blending".
/// </summary>
[TestFixtureSource(typeof(TestConfig), nameof(TestConfig.AppUrls))]
public class SelectionBlendingTests : PageTest
{
    private readonly string _baseUrl;

    public SelectionBlendingTests(string baseUrl) => _baseUrl = baseUrl;

    // Row order on the page; the label column is column 0.
    private static readonly string[] Rows =
        ["None", "Hex", "Named", "rgb()", "Semi-transparent rgba()", "transparent", "var(), solid", "var(), semi-transparent"];

    private const int RowNone = 0;
    private const int RowTransparent = 5;

    private const int ColFrozen = 1, ColFrozenReadOnly = 2, ColScrolling = 3, ColScrollingReadOnly = 4;
    private static readonly int[] MatrixCols = [ColFrozen, ColFrozenReadOnly, ColScrolling, ColScrollingReadOnly];
    private static readonly string[] ColNames = ["", "frozen", "frozen read-only", "scrolling", "scrolling read-only"];

    // The C# blend truncates per channel and the browser's compositing rounds, so allow a little.
    private const int Tolerance = 3;

    private static readonly Regex SelectedClass = new(@"\bnx-grid-cell-selected\b");

    private ILocator Grid => Page.Locator(".nx-grid").First;
    private ILocator Cell(int row, int col) =>
        Grid.Locator($".nx-grid-row[data-row='{row}'] .nx-grid-cell[data-col='{col}']");

    private async Task Open(string query)
    {
        await Page.SetViewportSizeAsync(1400, 1000);
        await Page.GotoAsync(_baseUrl + "/selection-blending" + query);
        await Expect(Cell(Rows.Length - 1, ColScrollingReadOnly)).ToBeVisibleAsync();
    }

    /// <summary>The painted colour at the centre of each cell in <paramref name="cols"/>, keyed by (row, col).</summary>
    private async Task<Dictionary<(int Row, int Col), int[]>> Sample(int[] cols)
    {
        var keys = new List<(int, int)>();
        var points = new List<int[]>();
        for (var r = 0; r < Rows.Length; r++)
            foreach (var c in cols)
            {
                var box = await Cell(r, c).BoundingBoxAsync() ?? throw new InvalidOperationException($"No box for cell {r},{c}");
                keys.Add((r, c));
                points.Add([(int)(box.X + box.Width / 2), (int)(box.Y + box.Height / 2)]);
            }

        var png = Convert.ToBase64String(await Page.ScreenshotAsync());
        var colors = await Page.EvaluateAsync<int[][]>(
            """
            async ({ png, points }) => {
                const img = new Image();
                img.src = 'data:image/png;base64,' + png;
                await img.decode();
                const canvas = document.createElement('canvas');
                canvas.width = img.width;
                canvas.height = img.height;
                const ctx = canvas.getContext('2d');
                ctx.drawImage(img, 0, 0);
                return points.map(([x, y]) => Array.from(ctx.getImageData(x, y, 1, 1).data.slice(0, 3)));
            }
            """,
            new { png, points });

        return keys.Zip(colors).ToDictionary(p => p.First, p => p.Second);
    }

    /// <summary>Samples until two consecutive reads agree, so a render still in flight is not measured.</summary>
    private async Task<Dictionary<(int Row, int Col), int[]>> SettledSample(int[] cols)
    {
        var previous = await Sample(cols);
        for (var i = 0; i < 20; i++)
        {
            await Page.WaitForTimeoutAsync(100);
            var current = await Sample(cols);
            if (current.All(kv => Distance(kv.Value, previous[kv.Key]) == 0)) return current;
            previous = current;
        }
        return previous;
    }

    private static int Distance(int[] a, int[] b) =>
        Math.Max(Math.Abs(a[0] - b[0]), Math.Max(Math.Abs(a[1] - b[1]), Math.Abs(a[2] - b[2])));

    private static string Rgb(int[] c) => $"rgb({c[0]},{c[1]},{c[2]})";

    private Task ScrollGridTo(int left) => Grid.EvaluateAsync("(el, left) => el.scrollLeft = left", left);

    private static void AssertSame(int[] actual, int[] expected, string what) =>
        Assert.That(Distance(actual, expected), Is.LessThanOrEqualTo(Tolerance), $"{what}: {Rgb(actual)} vs {Rgb(expected)}");

    private static void AssertDifferent(int[] actual, int[] other, string what) =>
        Assert.That(Distance(actual, other), Is.GreaterThan(Tolerance), $"{what}: both {Rgb(actual)}");

    private static void AssertFrozenMatchesScrolling(Dictionary<(int Row, int Col), int[]> s, string state)
    {
        for (var r = 0; r < Rows.Length; r++)
        {
            AssertSame(s[(r, ColFrozen)], s[(r, ColScrolling)], $"{state}, '{Rows[r]}': frozen vs scrolling");
            AssertSame(s[(r, ColFrozenReadOnly)], s[(r, ColScrollingReadOnly)], $"{state}, '{Rows[r]}': frozen read-only vs scrolling read-only");
        }
    }

    /// <summary>The frozen cells with the black filler columns scrolled under them.</summary>
    private async Task<Dictionary<(int Row, int Col), int[]>> SampleFrozenScrolled()
    {
        await ScrollGridTo(600);   // far enough that black sits under both frozen matrix columns
        var scrolled = await SettledSample([ColFrozen, ColFrozenReadOnly]);
        await ScrollGridTo(0);
        return scrolled;
    }

    // A frozen cell that changes when the black columns scroll under it is see-through.
    private static void AssertFrozenCellsOpaque(Dictionary<(int Row, int Col), int[]> scrolled,
        Dictionary<(int Row, int Col), int[]> before, string state)
    {
        foreach (var (key, color) in scrolled)
            AssertSame(color, before[key], $"{state}, '{Rows[key.Row]}', {ColNames[key.Col]}: scrolled vs not scrolled");
    }

    [TestCase("", TestName = "Matrix_OpaqueSelection")]
    [TestCase("?selection=semi", TestName = "Matrix_SemiTransparentSelection")]
    public async Task Matrix(string query)
    {
        var lastRow = Rows.Length - 1;

        // ── Unselected ────────────────────────────────────────────────────────
        await Open(query);
        var unselected = await SettledSample(MatrixCols);
        var unselectedScrolled = await SampleFrozenScrolled();

        // ── Drag-selected: the mouse button is still down, so this is the JS path ──
        var from = await Cell(0, 0).BoundingBoxAsync();
        var to = await Cell(lastRow, ColScrollingReadOnly).BoundingBoxAsync();
        await Page.Mouse.MoveAsync(from!.X + 10, from.Y + from.Height / 2);
        await Page.Mouse.DownAsync();
        // The drag listener is installed by a round trip through Blazor; moving before then is lost.
        await Expect(Cell(0, 0)).ToHaveClassAsync(new Regex(@"\bnx-grid-cell-anchor\b"));
        await Page.Mouse.MoveAsync(to!.X + 10, to.Y + to.Height / 2, new() { Steps = 8 });
        await Expect(Cell(lastRow, ColScrollingReadOnly)).ToHaveClassAsync(SelectedClass);
        var dragged = await SettledSample(MatrixCols);
        await Page.Mouse.UpAsync();

        // ── Render-selected: a fresh page and keyboard-only extension, so only Blazor paints it ──
        await Open(query);
        await Cell(0, 0).ClickAsync();
        for (var i = 0; i < lastRow; i++) await Page.Keyboard.PressAsync("Shift+ArrowDown");
        for (var i = 0; i < ColScrollingReadOnly; i++) await Page.Keyboard.PressAsync("Shift+ArrowRight");
        await Expect(Cell(lastRow, ColScrollingReadOnly)).ToHaveClassAsync(SelectedClass);
        var rendered = await SettledSample(MatrixCols);
        var renderedScrolled = await SampleFrozenScrolled();

        Assert.Multiple(() =>
        {
            AssertFrozenCellsOpaque(unselectedScrolled, unselected, "unselected");
            AssertFrozenCellsOpaque(renderedScrolled, rendered, "render-selected");

            AssertFrozenMatchesScrolling(unselected, "unselected");
            AssertFrozenMatchesScrolling(dragged, "drag-selected");
            AssertFrozenMatchesScrolling(rendered, "render-selected");

            foreach (var (key, color) in rendered)
            {
                var cell = $"'{Rows[key.Row]}', {ColNames[key.Col]}";
                AssertSame(dragged[key], color, $"{cell}: drag-selected vs render-selected");
                AssertDifferent(color, unselected[key], $"{cell}: selected vs unselected");

                // The host's colour survives selection: it does not end up as a plain selected cell.
                if (key.Row != RowNone && key.Row != RowTransparent)
                    AssertDifferent(color, rendered[(RowNone, key.Col)], $"{cell}: selected vs a selected cell with no background");
            }
        });
    }
}
