using DeskBox.Services;

namespace DeskBox.Tests;

public sealed class ExternalActivationPolicyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void DecideBareActivation_onlyRestoresWhenConfiguredFileWidgetsAreHidden(
        bool hasConfiguredFileWidgets,
        bool hasVisibleFileWidgets,
        bool expectRestore)
    {
        var context = new BareExternalActivationContext(
            hasConfiguredFileWidgets,
            hasVisibleFileWidgets);
        BareExternalActivationAction expected = expectRestore
            ? BareExternalActivationAction.RestoreAllWidgetsAndOpenSettings
            : BareExternalActivationAction.OpenSettingsOnly;

        Assert.Equal(expected, ExternalActivationPolicy.DecideBareActivation(context));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void ShouldAllowBareActivationAfterInitialization_suppressesOnlyUnsignaledStartupLaunches(
        bool isStartupLaunch,
        bool activationSignaled,
        bool expected)
    {
        Assert.Equal(
            expected,
            ExternalActivationPolicy.ShouldAllowBareActivationAfterInitialization(
                isStartupLaunch,
                activationSignaled));
    }

    [Fact]
    public void ShouldCoalesceBareActivation_requiresAnOpenSettingsWindowAndPriorActivation()
    {
        var now = new DateTimeOffset(2026, 8, 28, 10, 0, 0, TimeSpan.Zero);

        Assert.False(ExternalActivationPolicy.ShouldCoalesceBareActivation(
            lastActivationAtUtc: null,
            currentActivationAtUtc: now,
            isSettingsWindowOpen: true));
        Assert.False(ExternalActivationPolicy.ShouldCoalesceBareActivation(
            lastActivationAtUtc: now.AddMilliseconds(-100),
            currentActivationAtUtc: now,
            isSettingsWindowOpen: false));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(749, true)]
    [InlineData(750, true)]
    [InlineData(751, false)]
    [InlineData(-1, false)]
    public void ShouldCoalesceBareActivation_enforcesTheDuplicateWindow(
        int elapsedMilliseconds,
        bool expected)
    {
        var last = new DateTimeOffset(2026, 8, 28, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset current = last.AddMilliseconds(elapsedMilliseconds);

        Assert.Equal(
            expected,
            ExternalActivationPolicy.ShouldCoalesceBareActivation(
                last,
                current,
                isSettingsWindowOpen: true));
    }

    [Fact]
    public void AppFallback_wiresPolicyWithoutRevealingTheFirstVisibleWidget()
    {
        string source = File.ReadAllText(TestPaths.FromRepository("src/DeskBox/App.xaml.cs"));
        string handler = Slice(
            source,
            "private async Task HandleExternalActivationAsync(bool allowBareFallback = true)",
            "private bool DrainPendingNativeNotificationActivations()");

        Assert.Contains("ExternalActivationPolicy.DecideBareActivation", handler, StringComparison.Ordinal);
        Assert.Contains("WidgetManager.SetAllWidgetsVisibleAsync(true)", handler, StringComparison.Ordinal);
        Assert.Contains("OpenSettings();", handler, StringComparison.Ordinal);
        Assert.Contains("Coalesced duplicate bare activation", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowWidgetAsync(", handler, StringComparison.Ordinal);
        Assert.DoesNotContain("FirstOrDefault(", handler, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupInitialization_DrainsArtifactsWithoutBareUiFallbackOnLogonLaunch()
    {
        string source = File.ReadAllText(TestPaths.FromRepository("src/DeskBox/App.xaml.cs"));
        string initialization = Slice(
            source,
            "private async Task CompleteExternalActivationInitializationAsync()",
            "private async Task HandleExternalActivationAsync(bool allowBareFallback = true)");
        string handler = Slice(
            source,
            "private async Task HandleExternalActivationAsync(bool allowBareFallback = true)",
            "private bool DrainPendingNativeNotificationActivations()");

        Assert.Contains(
            "ExternalActivationPolicy.ShouldAllowBareActivationAfterInitialization",
            initialization,
            StringComparison.Ordinal);
        Assert.Contains("isStartupLaunch: IsStartupMode", initialization, StringComparison.Ordinal);
        Assert.Contains("activationSignaled: startupSignalPending", initialization, StringComparison.Ordinal);
        Assert.Contains(
            "await HandleExternalActivationAsync(bareActivationFallbackAllowed);",
            initialization,
            StringComparison.Ordinal);
        Assert.Contains("allowBareFallbackForPass |= activationRequestedWhileBusy;", handler, StringComparison.Ordinal);

        int suppressed = handler.IndexOf("if (!allowBareFallbackForPass)", StringComparison.Ordinal);
        int decide = handler.IndexOf("ExternalActivationPolicy.DecideBareActivation", StringComparison.Ordinal);
        int reveal = handler.IndexOf("WidgetManager.SetAllWidgetsVisibleAsync(true)", StringComparison.Ordinal);
        int open = handler.IndexOf("OpenSettings();", StringComparison.Ordinal);
        Assert.True(suppressed >= 0, "The activation drain must have an explicit bare-UI suppression gate.");
        Assert.True(decide > suppressed, "Bare activation policy must only run after the suppression gate.");
        Assert.True(reveal > decide, "Widgets must remain behind the bare activation decision.");
        Assert.True(open > reveal, "Settings must remain behind the bare activation decision.");
    }

    [Fact]
    public void ActivationDiagnostics_distinguishDirectTrayAndSecondaryInstancePaths()
    {
        string appSource = File.ReadAllText(TestPaths.FromRepository("src/DeskBox/App.xaml.cs"));
        string traySource = File.ReadAllText(TestPaths.FromRepository("src/DeskBox/App.Tray.cs"));

        Assert.Contains("[Activation] Secondary instance kind=", appSource, StringComparison.Ordinal);
        Assert.Contains("argumentCount=", appSource, StringComparison.Ordinal);
        Assert.Contains("GetParentProcessReport()", appSource, StringComparison.Ordinal);
        Assert.Contains("[Tray] Settings selected in primary instance", traySource, StringComparison.Ordinal);
    }

    private static string Slice(string source, string startMarker, string endMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Missing start marker: {startMarker}");
        Assert.True(end > start, $"Missing end marker: {endMarker}");
        return source[start..end];
    }
}
