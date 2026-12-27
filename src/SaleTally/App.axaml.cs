using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace SaleTally;

public sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var settings = AppSettings.Load();
        ApplyTheme(settings.Theme);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow(settings);
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Opens a fresh main window, so a new country or language shows everywhere.</summary>
    public static void Restart(MainWindow old, AppSettings settings)
    {
        if (Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;
        (settings.WindowX, settings.WindowY) = (old.Position.X, old.Position.Y);
        desktop.MainWindow = new MainWindow(settings);
        desktop.MainWindow.Show();
        old.Close();
    }

    public static void ApplyTheme(string theme)
    {
        if (Current is { } app)
        {
            app.RequestedThemeVariant = theme switch
            {
                "Light" => ThemeVariant.Light,
                "Dark" => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
    }
}
