using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;

namespace NxGrid.Playwright;

// Focus leaving the grid commits the open editor; a render that removes the focused editor does not call
// .NET (WebAssembly throws "heap is currently locked" mid-batch). The handler lives in nx-grid.js.
[TestFixtureSource(typeof(TestConfig), nameof(TestConfig.AppUrls))]
public class EditorFocusOutTests : PageTest
{
    private readonly string _baseUrl;
    private readonly List<string> _pageErrors = [];

    public EditorFocusOutTests(string baseUrl) => _baseUrl = baseUrl;

    // The batch-update page's grid awaits 300 ms in OnUpdate, so the editor closes in a later render.
    private ILocator Cell(int row) => Page.Locator(".nx-grid").First.Locator($".nx-grid-row[data-row='{row}'] .nx-grid-cell[data-col='1']");

    private async Task TypeIntoFirstName(int row, string key)
    {
        Page.PageError += (_, message) => _pageErrors.Add(message);
        await Page.GotoAsync(_baseUrl + "/batch-update");
        await Cell(row).ClickAsync();
        await Page.Keyboard.PressAsync(key);
        await Expect(Cell(row).Locator(".nx-grid-edit-input")).ToBeFocusedAsync();
    }

    [Test]
    public async Task Enter_WithSlowOnUpdate_ClosesTheEditorWithoutAPageError()
    {
        await TypeIntoFirstName(0, "x");

        await Page.Keyboard.PressAsync("Enter");

        await Expect(Cell(0).Locator(".nx-grid-edit-input")).ToHaveCountAsync(0);
        await Expect(Cell(0)).ToHaveTextAsync("x");
        await Page.WaitForTimeoutAsync(300);
        Assert.That(_pageErrors, Is.Empty);
    }

    [Test]
    public async Task ClickOutsideTheGrid_StillCommitsTheEdit()
    {
        await TypeIntoFirstName(1, "y");

        await Page.Locator("h1").First.ClickAsync();

        await Expect(Cell(1).Locator(".nx-grid-edit-input")).ToHaveCountAsync(0);
        await Expect(Cell(1)).ToHaveTextAsync("y");
        Assert.That(_pageErrors, Is.Empty);
    }
}
