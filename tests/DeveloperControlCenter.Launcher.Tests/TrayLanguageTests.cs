namespace DeveloperControlCenter.Launcher.Tests;

public sealed class TrayLanguageTests
{
    [Theory]
    [InlineData("es", "Abrir Developer Control Center", "Salir")]
    [InlineData("en", "Open Developer Control Center", "Exit")]
    [InlineData("fr", "Open Developer Control Center", "Exit")]
    public void ReturnsLocalizedMenuLabels(string language, string open, string exit) =>
        Assert.Equal((open, exit), TrayApplicationContext.LabelsFor(language));
}
