using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Midiora.Desktop.Core;
using Midiora.Desktop.Core.Capture;
using Midiora.Desktop.Core.Documents;
using Midiora.Desktop.Core.Sync;
using Midiora.Desktop.Platform;
using Midiora.Desktop.Services;
using Midiora.Desktop.UI;

namespace Midiora.Desktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // Before anything builds a regex: a time limit for the ones libraries make (ours set their own).
            DTO.RegexTimeout.SetProcessDefault();

            // Started by the tray app itself to read one document; this then ends here. Without Windows' error
            // report for a document that breaks it: that report can hold the document.
            Native.NoErrorReports();
            DocumentProcess.RunIfAsked(args);

            Texts.FollowWindows();

            // One tray app per Windows session.
            using var single = new Mutex(initiallyOwned: true, @"Local\Midiora.Desktop", out var first);
            if (!first) return;

            ApplicationConfiguration.Initialize();

            var builder = CreateBuilder();

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            // Installed: the folder that Windows made for the app, and removes with it. Uninstalling leaves nothing behind.
            var dataFolder = InstalledPackage.FamilyName is { } package
                ? Path.Combine(appData, "Packages", package, "LocalState")
                : Path.Combine(appData, "Midiora");
            var recentFolder = Environment.GetFolderPath(Environment.SpecialFolder.Recent);

            builder.Services.Configure<CaptureOptions>(builder.Configuration.GetSection(CaptureOptions.Section));
            builder.Services.PostConfigure<CaptureOptions>(o => o.BrowserApps.AddRange(InstalledBrowsers.ProcessNames()));
            builder.Services.AddSingleton<IDataProtector, DpapiProtector>();
            builder.Services.AddSingleton(sp => new LocalStore(dataFolder, sp.GetRequiredService<IDataProtector>()));
            builder.Services.AddSingleton<AgentState>();
            builder.Services.AddSingleton(_ => new MidioraApiClient(MidioraApiClient.CreateHttp()));
            builder.Services.AddSingleton<SyncEngine>();
            builder.Services.AddSingleton(_ => new PrivateWindows(Native.IsOpen));
            builder.Services.AddSingleton<ForegroundSampler>();
            // Where an open document's full path is found: Windows' recent items, then Office's own
            // recent files (still there when a firm turns Windows' list off).
            builder.Services.AddSingleton<IDocumentLocator>(_ => new DocumentLocators(
                new RecentDocuments(recentFolder),
                new OfficeRecentFiles(OfficeRegistry.RecentFileEntries)));
            builder.Services.AddSingleton(sp => new DocumentScanner(
                sp.GetRequiredService<IDocumentLocator>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<CaptureOptions>>().Value,
                () => sp.GetRequiredService<LocalStore>().ReadsDocuments));

            builder.Services.AddSingleton(_ => new BrowserPdfs(new RecentDocuments(recentFolder), DownloadFolders.All()));

            builder.Services.AddSingleton<SyncService>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SyncService>());
            builder.Services.AddHostedService<CaptureService>();

            builder.Services.AddSingleton<TrayApplication>();
            builder.Services.AddTransient<PairForm>();
            builder.Services.AddTransient<MyDataForm>();

            using var host = builder.Build();
            host.Start();
            Application.Run(host.Services.GetRequiredService<TrayApplication>());
            host.StopAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Settings come from appsettings.json next to the program and nowhere else. By default they can also be
        /// given on the command line and in environment variables: a shortcut someone sends could then fill in
        /// another server's address on the pairing window.
        /// </summary>
        private static HostApplicationBuilder CreateBuilder()
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true, ContentRootPath = AppContext.BaseDirectory });
            builder.Configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true, reloadOnChange: false);
            // Windows' event log, which others on this computer can read: only our own warnings, which name no document, title or token.
            builder.Logging.AddEventLog().AddDebug().AddFilter((category, level) => level >= LogLevel.Warning && category?.StartsWith("Midiora.", StringComparison.Ordinal) == true);
            return builder;
        }
    }
}
