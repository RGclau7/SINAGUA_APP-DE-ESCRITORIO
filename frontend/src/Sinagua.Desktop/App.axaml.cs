using System.Threading.Tasks;
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sinagua.Core;
using Sinagua.Core.Api;
using Sinagua.Core.Auth;
using Sinagua.Core.Connectivity;
using Sinagua.Core.Data;
using Sinagua.Core.Sync;
using Sinagua.Desktop.ViewModels;
using Sinagua.Desktop.Views;

namespace Sinagua.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Solo la app de escritorio real arma servicios; las pruebas headless construyen los suyos.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _services = BuildServices();

            // La base local se actualiza con las migraciones de EF Core (Sinagua.Core/Data/Migrations).
            using (var db = _services.GetRequiredService<IDbContextFactory<SinaguaDbContext>>().CreateDbContext())
            {
                db.Database.Migrate();
            }

            _services.GetRequiredService<ConnectivityMonitor>().Start();
            _services.GetRequiredService<SyncScheduler>().Start();

            desktop.MainWindow = new MainWindow(_services.GetRequiredService<AuthService>())
            {
                DataContext = _services.GetRequiredService<MainViewModel>(),
            };
            // Se libera fuera del hilo de la interfaz y con tope de tiempo, para que cerrar nunca se quede trabado.
            desktop.Exit += (_, _) => Task.Run(() => _services.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(3));
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static ServiceProvider BuildServices()
    {
        var settings = AppSettings.Load();
        Sinagua.Desktop.Services.LegalLinks.Configure(settings.ApiBaseUrl);
        Directory.CreateDirectory(AppSettings.DataDirectory);

        var services = new ServiceCollection();
        services.AddSingleton(settings);
        services.AddSinaguaCore(Path.Combine(AppSettings.DataDirectory, "sinagua.db"));
        services.AddHttpClient<ISinaguaApi, SinaguaApiClient>(http =>
        {
            http.BaseAddress = new Uri(settings.ApiBaseUrl);
            http.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddSingleton(new PreferencesStore(Path.Combine(AppSettings.DataDirectory, "preferencias.json")));
        services.AddSingleton<ThemeViewModel>();
        services.AddSingleton<ConnectionStatusViewModel>();
        services.AddSingleton<MainViewModel>();

        return services.BuildServiceProvider();
    }
}
