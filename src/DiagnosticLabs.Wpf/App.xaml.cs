using System.IO;
using System.Windows;
using DiagnosticLabs.Application;
using DiagnosticLabs.Application.Abstractions;
using DiagnosticLabs.Application.Schema;
using DiagnosticLabs.Infrastructure;
using DiagnosticLabs.Wpf.Services;
using DiagnosticLabs.Wpf.ViewModels;
using DiagnosticLabs.Wpf.Views;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace DiagnosticLabs.Wpf;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Something on screen at once: building the host and the first database round trip take a few seconds,
        // so both run off the UI thread while this window shows.
        var startup = new StartupWindow();
        startup.Show();

        try
        {
            _host = await Task.Run(async () =>
            {
                var host = BuildHost();
                await host.StartAsync();
                return host;
            });

            DispatcherUnhandledException += (_, args) =>
            {
                _host.Services.GetRequiredService<ILogger<App>>()
                    .LogError(args.Exception, "Unhandled UI exception");
                MessageBox.Show(
                    "Something went wrong. The error was logged.",
                    "Diagnostic Labs",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                args.Handled = true;
            };

            startup.Status = "Checking the database...";
            if (!await DatabaseVersionIsCurrentAsync(startup))
            {
                Shutdown(1);
                return;
            }

            ShowLogin();
            startup.Close();
        }
        catch (Exception ex)
        {
            startup.Close();
            Log.Fatal(ex, "Application failed to start");
            MessageBox.Show($"The application could not start.\n\n{ex.Message}", "Diagnostic Labs", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    /// <summary>Stops start-up with a plain message when the database and this program are not the same version.</summary>
    private async Task<bool> DatabaseVersionIsCurrentAsync(Window startup)
    {
        // Off the UI thread: EF builds its model and opens the first connection synchronously before its first await.
        var result = await Task.Run(async () =>
        {
            await using var scope = _host!.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ISchemaVersionService>().CheckAsync();
        });
        if (result.IsCurrent)
            return true;

        startup.Close();
        Log.Warning("Start-up stopped, database check: {Status}. {Detail}", result.Status, result.Detail);
        MessageBox.Show(result.Message, "Diagnostic Labs", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync(TimeSpan.FromSeconds(3));
            _host.Dispose();
        }

        await Log.CloseAndFlushAsync();
        base.OnExit(e);
    }

    private static IHost BuildHost()
    {
        // Resolve config relative to the exe, not the working directory (shortcuts/installers differ).
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory,
        });

        // appsettings.Local.json is per-machine (gitignored): connection string, log level overrides, etc.
        builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false);

        // Environment variables win over every file (handy for CI and one-off runs against another database).
        builder.Configuration.AddEnvironmentVariables();

        var logPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiagnosticLabs",
            "logs",
            "log-.txt");

        builder.Services.AddSerilog((_, logger) => logger
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.File(logPath, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

        builder.Services
            .AddApplication()
            .AddInfrastructure(builder.Configuration);

        builder.Services.AddSingleton<IServiceRunner, ServiceRunner>();
        builder.Services.AddSingleton<IDialogService, DialogService>();
        builder.Services.AddSingleton<IEntryBuilderDialog, EntryBuilderDialog>();
        builder.Services.AddSingleton<IPasswordChangeDialog, PasswordChangeDialog>();
        builder.Services.AddSingleton<IFileDialogService, FileDialogService>();
        builder.Services.AddSingleton<IServicePickerDialog, ServicePickerDialog>();
        builder.Services.AddSingleton<INavigationService, NavigationService>();
        builder.Services.AddSingleton<IReportPreviewDialog, ReportPreviewDialog>();
        builder.Services.AddSingleton<DiagnosticLabs.Application.Stations.IAppInfo, AppInfo>();
        builder.Services.AddSingleton<IUpdateChecker, UpdateChecker>();
        builder.Services.AddSingleton<IMenuOrderStore, MenuOrderStore>();
        builder.Services.AddTransient<StationsViewModel>();
        builder.Services.AddTransient<SignaturesViewModel>();
        builder.Services.AddTransient<LoginViewModel>();
        builder.Services.AddTransient<PatientsViewModel>();
        builder.Services.AddTransient<RegistrationsViewModel>();
        builder.Services.AddTransient<PaymentsViewModel>();
        builder.Services.AddTransient<RefundsViewModel>();
        builder.Services.AddTransient<StoolFecalysisViewModel>();
        builder.Services.AddTransient<UrinalysisViewModel>();
        builder.Services.AddTransient<HematologyViewModel>();
        builder.Services.AddTransient<PhysicalExaminationViewModel>();
        builder.Services.AddTransient<ClinicalMicroscopyViewModel>();
        builder.Services.AddTransient<ChestXrayViewModel>();
        builder.Services.AddTransient<MedicalExamReportViewModel>();
        builder.Services.AddTransient<SerologyViewModel>();
        builder.Services.AddTransient<ImmunologyViewModel>();
        builder.Services.AddTransient<PregnancyTestViewModel>();
        builder.Services.AddTransient<ClinicalChemistryViewModel>();
        builder.Services.AddTransient<ClinicalChemistry1ViewModel>();
        builder.Services.AddTransient<ClinicalChemistry2ViewModel>();
        builder.Services.AddTransient<HomeViewModel>();
        builder.Services.AddTransient<SalesReportViewModel>();
        builder.Services.AddTransient<RefundsReportViewModel>();
        builder.Services.AddTransient<BatchPrintViewModel>();
        builder.Services.AddTransient<StatementOfAccountViewModel>();
        builder.Services.AddTransient<AnnualPhysicalExamViewModel>();
        builder.Services.AddTransient<CompaniesViewModel>();
        builder.Services.AddTransient<DepartmentsViewModel>();
        builder.Services.AddTransient<ServicesViewModel>();
        builder.Services.AddTransient<PackagesViewModel>();
        builder.Services.AddTransient<ItemsViewModel>();
        builder.Services.AddTransient<ItemLocationsViewModel>();
        builder.Services.AddTransient<DiscountsViewModel>();
        builder.Services.AddTransient<UsersViewModel>();
        builder.Services.AddTransient<CompanySetupViewModel>();
        builder.Services.AddTransient<FormDesignerViewModel>();
        builder.Services.AddTransient<LoginWindow>();
        builder.Services.AddTransient<MainViewModel>();
        builder.Services.AddTransient<MainWindow>();

        return builder.Build();
    }

    private void ShowLogin()
    {
        // The app uses explicit shutdown, so every way of leaving must end in Shutdown() unless the
        // user is just moving between the sign-in and main windows. Local flags are used on purpose:
        // WPF clears Application.MainWindow *before* a window's Closed event fires, so comparing it
        // there is always false and the process would stay alive after the window is closed.
        var login = _host!.Services.GetRequiredService<LoginWindow>();
        var signedIn = false;
        login.LoginSucceeded += (_, _) =>
        {
            signedIn = true;
            ContinueAfterSignIn();
        };
        login.Closed += (_, _) =>
        {
            if (!signedIn)
                Shutdown();
        };
        login.Show();
    }

    // A user holding a temporary password must replace it before seeing anything; backing out signs them out again.
    private void ContinueAfterSignIn()
    {
        var session = _host!.Services.GetRequiredService<ICurrentUserSession>();
        if (session.MustChangePassword && !_host.Services.GetRequiredService<IPasswordChangeDialog>().Show(forced: true))
        {
            session.SignOut();
            ShowLogin();
            return;
        }

        ShowMain();
    }

    private void ShowMain()
    {
        var main = _host!.Services.GetRequiredService<MainWindow>();
        var signedOut = false;
        MainWindow = main;
        main.SignedOut += (_, _) =>
        {
            signedOut = true;
            ShowLogin();
        };
        main.Closed += (_, _) =>
        {
            if (!signedOut)
                Shutdown();
        };
        main.Show();
    }
}
