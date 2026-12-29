namespace DeveloperControlCenter.Launcher.Tests;

public sealed class TrayAutomationTests
{
    [Theory]
    [InlineData("es", "Ver alertas", "Iniciar con Windows")]
    [InlineData("en", "View alerts", "Start with Windows")]
    [InlineData("de", "View alerts", "Start with Windows")]
    public void ReturnsLocalizedExtraLabels(string language, string alerts, string startup) =>
        Assert.Equal((alerts, startup), TrayApplicationContext.ExtraLabelsFor(language));

    [Fact]
    public void FormatsLocalizedTooltipsAndRespectsWinFormsLimit()
    {
        Assert.Equal("DCC · Todo al día", TrayApplicationContext.TooltipFor("es", new TrayHealthSnapshot(0, 0, 0, [])));
        Assert.Equal("DCC · All clear", TrayApplicationContext.TooltipFor("en", new TrayHealthSnapshot(0, 0, 0, [])));
        Assert.Equal("DCC · 2 repos con cambios", TrayApplicationContext.TooltipFor("es", new TrayHealthSnapshot(0, 0, 2, [])));
        Assert.Equal("DCC · 1 alerta activa", TrayApplicationContext.TooltipFor("es", new TrayHealthSnapshot(1, 0, 0, [])));
        Assert.Equal("DCC · 2 alertas · 1 repo sucio", TrayApplicationContext.TooltipFor("es", new TrayHealthSnapshot(2, 0, 1, [])));
        Assert.Equal("DCC · 1 crítica · 3 alertas", TrayApplicationContext.TooltipFor("es", new TrayHealthSnapshot(3, 1, 2, [Guid.NewGuid()])));
        Assert.Equal("DCC · 2 critical · 4 alerts", TrayApplicationContext.TooltipFor("en", new TrayHealthSnapshot(4, 2, 0, [Guid.NewGuid(), Guid.NewGuid()])));

        var longText = new string('X', 120);
        var clamped = TrayApplicationContext.ClampTooltip(longText);
        Assert.Equal(63, clamped.Length);
        Assert.EndsWith("…", clamped, StringComparison.Ordinal);
    }

    [Fact]
    public void TracksNewCriticalAlertsWithoutRepeatingNotifications()
    {
        var tracker = new TrayNotificationTracker();
        var alertA = Guid.NewGuid();
        var alertB = Guid.NewGuid();

        Assert.Equal([alertA], tracker.Observe([alertA]));
        Assert.Empty(tracker.Observe([alertA]));
        Assert.Equal([alertB], tracker.Observe([alertA, alertB]));
        Assert.Empty(tracker.Observe([alertB]));
        Assert.Equal([alertA], tracker.Observe([alertB, alertA]));
    }

    [Fact]
    public void BuildsCriticalNotificationText()
    {
        var (titleEs, bodyEs) = TrayApplicationContext.CriticalNotificationFor("es", 1, "Despliegue fallido en Producción");
        Assert.Equal("Alerta crítica en DCC", titleEs);
        Assert.Contains("Despliegue fallido en Producción", bodyEs, StringComparison.Ordinal);

        var (titleEn, bodyEn) = TrayApplicationContext.CriticalNotificationFor("en", 2, null);
        Assert.Equal("2 critical alerts in DCC", titleEn);
        Assert.Contains("Click to review", bodyEn, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildsAndMatchesWindowsStartupRegistryCommand()
    {
        var exePath = Path.Combine(Path.GetTempPath(), "DeveloperControlCenter", "DeveloperControlCenter.Launcher.exe");
        var command = WindowsStartupRegistration.BuildCommand(exePath);

        Assert.Equal($"\"{Path.GetFullPath(exePath)}\" --tray", command);
        Assert.True(WindowsStartupRegistration.MatchesCommand(command, exePath));
        Assert.True(WindowsStartupRegistration.MatchesCommand($"\"{Path.GetFullPath(exePath)}\"", exePath));
        Assert.True(WindowsStartupRegistration.MatchesCommand($"{Path.GetFullPath(exePath)} --tray", exePath));
        Assert.False(WindowsStartupRegistration.MatchesCommand("\"C:\\Other\\App.exe\" --tray", exePath));
        Assert.False(WindowsStartupRegistration.MatchesCommand(null, exePath));
        Assert.False(WindowsStartupRegistration.MatchesCommand("   ", exePath));
    }
}
