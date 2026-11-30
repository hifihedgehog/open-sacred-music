using Hymns.App.Services;
using Hymns.Core.Data;
using Hymns.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace Hymns.App;

public partial class App : Application
{
    static IHost? host;
    static DispatcherQueue? ui;
    public static MainWindow? Window { get; private set; }

    public static T Get<T>() where T : notnull => host!.Services.GetRequiredService<T>();

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            e.Handled = true;
            LogError(e.Exception);
            try { Window?.Notify(Hymns.Core.Text.L.F("Something went wrong: {0}", e.Exception.Message), isError: true); } catch { }
        };
    }

    /// <summary>Keeps the details of unexpected errors (errors.log in the library folder, the last 200 KB) for
    /// finding their cause.</summary>
    static void LogError(Exception ex)
    {
        try
        {
            string file = Path.Combine(Get<AppEnvironment>().DataFolder, "errors.log");
            if (File.Exists(file) && new FileInfo(file).Length > 200_000) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:O}  {Get<AppEnvironment>().Version}\n{ex}\n\n");
        }
        catch { }
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        ui = DispatcherQueue.GetForCurrentThread();
        var env = new AppEnvironment();
        try { BackupService.ApplyPending(env.DataFolder); } catch { /* keep the current library */ }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = env.InstallFolder, DisableDefaults = true });
        builder.Services.AddSingleton(env);
        builder.Services.AddSingleton<SettingsService>();
        builder.Services.AddSingleton(sp => sp.GetRequiredService<SettingsService>().Current);
        builder.Services.AddSingleton(_ => new LibraryDb(new LibraryPaths(env.SeedFolder, env.DataFolder)));
        builder.Services.AddSingleton(_ => ChurchMusicLibrary.CreateHttp());
        builder.Services.AddSingleton<ChurchMusicLibrary>();
        builder.Services.AddSingleton<SongService>();
        builder.Services.AddSingleton(_ => MusicLibraryCatalog.Load(Path.Combine(env.SeedFolder, "music-library.json")));
        builder.Services.AddSingleton<ImportService>();
        builder.Services.AddSingleton<WindowsShell>();
        builder.Services.AddSingleton<PresenterService>();
        builder.Services.AddSingleton<FolderWatcher>();
        builder.Services.AddSingleton<SoundEngine>();
        builder.Services.AddSingleton<MediaKeys>();
        builder.Services.AddSingleton<TaskbarButtons>();
        builder.Services.AddSingleton<PlayQueue>();
        builder.Services.AddSingleton<OfflineService>();
        builder.Services.AddSingleton<OfflineDownloader>();
        builder.Services.AddSingleton<StarterBooks>();
        host = builder.Build();
        AppLanguage.Apply(Environment.GetEnvironmentVariable("HYMNS_LANG") ?? Get<AppSettings>().AppLanguage);

        Window = new MainWindow();
        Get<WindowsShell>().Attach(Window);
        Window.Activate();
        _ = Window.StartAsync(FilesFrom(AppInstance.GetCurrent().GetActivatedEventArgs()));
    }

    /// <summary>A second launch (e.g. double-clicking a .mxl) arrives here.</summary>
    public static void OnRedirectedActivation(AppActivationArguments args)
    {
        var files = FilesFrom(args);
        ui?.TryEnqueue(() =>
        {
            Window?.BringToFront();
            if (files.Count > 0) Window?.OpenFiles(files);
        });
    }

    static List<string> FilesFrom(AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.File && args.Data is IFileActivatedEventArgs f)
            return f.Files.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToList();
        if (args.Kind == ExtendedActivationKind.Launch && args.Data is ILaunchActivatedEventArgs l && !string.IsNullOrWhiteSpace(l.Arguments))
            return SplitArgs(l.Arguments).Where(File.Exists).ToList();
        return [];
    }

    static IEnumerable<string> SplitArgs(string s)
    {
        var sb = new System.Text.StringBuilder();
        bool q = false;
        foreach (char c in s)
        {
            if (c == '"') { q = !q; continue; }
            if (c == ' ' && !q) { if (sb.Length > 0) yield return sb.ToString(); sb.Clear(); continue; }
            sb.Append(c);
        }
        if (sb.Length > 0) yield return sb.ToString();
    }

    public static void RunOnUi(Action a) => ui?.TryEnqueue(() => a());
}
