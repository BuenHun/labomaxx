using System.Windows.Automation;
using FluentAssertions;
using Xunit;

namespace LaboMax.Tests.E2E;

[CollectionDefinition("WinUiApp")]
public sealed class WinUiAppCollection : ICollectionFixture<WinUiAppFixture>
{
}

[Collection("WinUiApp")]
public sealed class MainWindowE2ETests
{
    private readonly WinUiAppFixture _fixture;

    public MainWindowE2ETests(WinUiAppFixture fixture)
    {
        _fixture = fixture;
    }

    [UiE2EFact]
    public void MainWindow_ShouldLaunch()
    {
        _fixture.MainWindow.Should().NotBeNull();
    }

    [UiE2EFact]
    public void Navigation_ShouldContainCoreItems()
    {
        var window = _fixture.MainWindow!;

        FindByName(window, "Dashboard").Should().NotBeNull();
        FindByName(window, "Jobs").Should().NotBeNull();
        FindByName(window, "Plugins").Should().NotBeNull();
        FindByName(window, "Logs").Should().NotBeNull();
        FindByName(window, "Safety Budget").Should().NotBeNull();
    }

    private static AutomationElement? FindByName(AutomationElement root, string name)
    {
        return root.FindFirst(
            TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, name));
    }
}
