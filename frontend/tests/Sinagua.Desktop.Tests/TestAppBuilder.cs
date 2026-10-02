using Avalonia;
using Avalonia.Headless;
using Sinagua.Desktop;

[assembly: AvaloniaTestApplication(typeof(Sinagua.Desktop.Tests.TestAppBuilder))]

namespace Sinagua.Desktop.Tests;

public class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        Program.UseSpanish();
        return AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }
}
