using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Reflection;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Services;
using SmartVehicleAccess.Core.Storage;

[assembly: AssemblyTitle("Smart Vehicle Access")]
[assembly: AssemblyProduct("Smart Vehicle Access")]
[assembly: AssemblyCompany("Smart Vehicle Access")]
[assembly: AssemblyCopyright("© 2026 Smart Vehicle Access. All rights reserved.")]
[assembly: AssemblyVersion("1.13.0.0")]
[assembly: AssemblyFileVersion("1.13.0.0")]

partial class Desktop : Window
{
    const string version = "V1.13";
    int page, lang = 1;
    bool dark, mini;
    StackPanel body = null!;
    bool backgroundUpdateInProgress;
    string? promptedUpdateTag;
    System.Windows.Threading.DispatcherTimer? updateTimer;
    System.Windows.Threading.DispatcherTimer? outboundSyncTimer;

    readonly LocalRepository repo;
    readonly ICredentialStore credentialStore;
    readonly IHikvisionIsapiService isapiService;
    readonly CameraManagementService cameraService;
    readonly PlateSyncService plateSyncService;
    readonly AccessCorrelationService correlationService;
    readonly ParkingFlowService parkingService;
    readonly AnprStreamMonitor streamMonitor;
    readonly ApiSecurityService apiSecurityService;
    readonly ApiGatewayProcessor apiGateway;
    readonly LoopbackApiServer loopbackServer;
    readonly ExternalApiClientService externalApiService;
    readonly UpdateService updateService;
    readonly string? startupBanner;
    readonly string? checkTempDir;

    Brush ColorOf(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex)!; }
    Brush paper { get { return ColorOf(dark ? "#1C293B" : "#FFFFFF"); } }
    Brush ink { get { return ColorOf(dark ? "#EDF3FF" : "#18263C"); } }
    Brush dim { get { return ColorOf(dark ? "#B0C0D7" : "#63738B"); } }
    Brush bg { get { return ColorOf(dark ? "#101A29" : "#F2F5FA"); } }
    Brush borderBrush { get { return ColorOf(dark ? "#2B3D57" : "#DCE3EF"); } }
    Brush blue = new SolidColorBrush(Color.FromRgb(36, 89, 222));
    Brush green = new SolidColorBrush(Color.FromRgb(16, 185, 129));
    Brush amber = new SolidColorBrush(Color.FromRgb(245, 158, 11));
    Brush red = new SolidColorBrush(Color.FromRgb(239, 68, 68));

    string T(string ru, string en, string hy) { return lang == 1 ? ru : lang == 2 ? en : hy; }

    TextBlock Text(string s, int size = 14, Brush? color = null, bool bold = false)
    {
        return new TextBlock
        {
            Text = s,
            Foreground = color ?? ink,
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(5),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
    }

    Button Btn(string s, Action action, bool active = false)
    {
        var b = new Button
        {
            Template = buttonSkin,
            Content = s,
            Foreground = active ? Brushes.White : ink,
            Background = active ? blue : paper,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(3),
            Cursor = System.Windows.Input.Cursors.Hand
        };
        b.Click += (o, e) => action();
        return b;
    }

    Border Card(UIElement child, int padding = 15)
    {
        return new Border
        {
            Child = child,
            Padding = new Thickness(padding),
            Margin = new Thickness(5),
            CornerRadius = new CornerRadius(9),
            Background = paper,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1)
        };
    }

    Border Badge(string label, Brush tone)
    {
        var txt = new TextBlock
        {
            Text = label,
            Foreground = Brushes.White,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold
        };
        return new Border
        {
            Background = tone,
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(8, 3, 8, 3),
            Margin = new Thickness(4, 2, 4, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = txt
        };
    }

    StackPanel Row() { return new StackPanel { Orientation = Orientation.Horizontal }; }

    ComboBox Select(string[] items, int index, Action<int> change)
    {
        var box = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = Math.Clamp(index, 0, Math.Max(0, items.Length - 1)),
            Margin = new Thickness(5),
            Padding = new Thickness(8, 6, 8, 6),
            MinWidth = 90,
            VerticalAlignment = VerticalAlignment.Center
        };
        box.SelectionChanged += (o, e) => { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        return box;
    }

    void Go(int n) { page = n; Draw(); }

    void Info(string s) { MessageBox.Show(this, s, "Smart Vehicle Access", MessageBoxButton.OK, MessageBoxImage.Information); }

    Desktop(string? overrideDataDir = null, string? banner = null)
    {
        checkTempDir = overrideDataDir;
        startupBanner = banner;

        repo = new LocalRepository(overrideDataDir);
        if (string.IsNullOrEmpty(startupBanner))
        {
            if (repo.LastBootstrapReport.RecoveredFromCorruption)
            {
                startupBanner = T(
                    $"Повреждённая база перенесена в резерв ({repo.LastBootstrapReport.QuarantinedCorruptPath}), новая БД создана автоматически.",
                    $"Corrupted database was quarantined to {repo.LastBootstrapReport.QuarantinedCorruptPath} and recreated automatically.",
                    $"Վնասված բազան տեղափոխվել է պահեստ ({repo.LastBootstrapReport.QuarantinedCorruptPath}), ստեղծվել է նոր ավտոմատ բազա։");
            }
            else if (!repo.LastBootstrapReport.CreatedNewDatabase && repo.LastBootstrapReport.HasRepairs)
            {
                startupBanner = T(
                    $"База данных проверена и дополнена: {repo.LastBootstrapReport.Summary}",
                    $"Database verified and missing parts repaired: {repo.LastBootstrapReport.Summary}",
                    $"Տվյալների բազան ստուգվել և լրացվել է՝ {repo.LastBootstrapReport.Summary}");
            }
        }
        credentialStore = new DpapiCredentialStore(repo.DataDirectory);
        isapiService = new HikvisionIsapiService();
        cameraService = new CameraManagementService(repo, credentialStore, isapiService);
        plateSyncService = new PlateSyncService(repo, credentialStore, isapiService);
        correlationService = new AccessCorrelationService(repo);
        parkingService = new ParkingFlowService(repo, correlationService);
        streamMonitor = new AnprStreamMonitor(repo, credentialStore, parkingService, isapiService);
        apiSecurityService = new ApiSecurityService(repo, credentialStore);
        apiGateway = new ApiGatewayProcessor(repo, apiSecurityService, correlationService, parkingService, version);
        loopbackServer = new LoopbackApiServer(apiGateway);
        externalApiService = new ExternalApiClientService(repo, credentialStore, correlationService);
        updateService = new UpdateService();

        streamMonitor.StatusChanged += (camId, msg) =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (page == 0 || page == 1 || page == 3 || page == 4 || page == 6 || page == 11) Draw();
            }));
        };

        loopbackServer.ActivityLogged += _ =>
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (page == 2 || page == 4 || page == 10) Draw();
            }));
        };

        Closed += (o, e) =>
        {
            updateTimer?.Stop();
            outboundSyncTimer?.Stop();
            loopbackServer.Dispose();
            streamMonitor.Dispose();
            repo.Dispose();
            if (!string.IsNullOrEmpty(checkTempDir) && Directory.Exists(checkTempDir))
            {
                try { Directory.Delete(checkTempDir, true); } catch { }
            }
        };

        LoadSettings();
        var iconStream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Brand.ico")!;
        Icon = new System.Windows.Media.Imaging.IconBitmapDecoder(
            iconStream,
            System.Windows.Media.Imaging.BitmapCreateOptions.None,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames.Last();
        UseLayoutRounding = true;
        Title = "Smart Vehicle Access  " + version + "   |   Windows Desktop";
        Width = 1360;
        Height = 880;
        MinWidth = 970;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 14;
        Draw();

        if (string.IsNullOrEmpty(overrideDataDir))
        {
            ConfigureAndStartRemoteUpdateMonitor();
            ConfigureOutboundApiSyncTimer();
        }
    }

    void ConfigureOutboundApiSyncTimer()
    {
        outboundSyncTimer?.Stop();
        var cfg = repo.GetOutboundApiConfig();
        if (!cfg.Enabled || string.IsNullOrWhiteSpace(cfg.BaseUrl)) return;

        outboundSyncTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(cfg.PollIntervalSeconds, 5, 3600))
        };
        outboundSyncTimer.Tick += async (o, e) =>
        {
            try
            {
                var res = await externalApiService.SyncNowAsync();
                if (res.ImportedRequests > 0 && !Dispatcher.HasShutdownStarted && (page == 0 || page == 2 || page == 10))
                {
                    Draw();
                }
            }
            catch { }
        };
        outboundSyncTimer.Start();
    }

    void ConfigureAndStartRemoteUpdateMonitor()
    {
        var s = repo.GetSettings();
        if (s.UpdateMode == AutoUpdateMode.ManualOnly) return;

        updateTimer?.Stop();
        updateTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(Math.Clamp(s.UpdateCheckIntervalMinutes, 5, 1440))
        };
        updateTimer.Tick += (o, e) => _ = RunBackgroundRemoteUpdateCheckAsync();
        updateTimer.Start();

        _ = RunBackgroundRemoteUpdateCheckAsync();
    }

    async System.Threading.Tasks.Task RunBackgroundRemoteUpdateCheckAsync()
    {
        if (backgroundUpdateInProgress) return;
        backgroundUpdateInProgress = true;
        try
        {
            var s = repo.GetSettings();
            if (s.UpdateMode == AutoUpdateMode.ManualOnly) return;

            var check = await updateService.CheckForUpdatesAsync(version);
            if (!check.Success || !check.UpdateAvailable || check.LatestRelease is null)
            {
                if (check.Success) lastUpdateCheck = check;
                return;
            }

            lastUpdateCheck = check;

            if (s.UpdateMode == AutoUpdateMode.AutoDownloadAndUpdate)
            {
                string stageDir = Path.Combine(repo.DataDirectory, "updates", check.LatestRelease.TagName);
                string extractDir = Path.Combine(stageDir, "extracted");
                var (zipPath, checksums, sig) = await updateService.DownloadReleaseAssetsAsync(check.LatestRelease, stageDir);
                lastVerification = await updateService.VerifyPackageWithAttestationAsync(zipPath, checksums, sig, extractDir);
            }

            if (!Dispatcher.HasShutdownStarted)
            {
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    Draw();
                    if (s.UpdateMode == AutoUpdateMode.AutoDownloadAndUpdate
                        && lastVerification?.CanAutoInstall == true
                        && promptedUpdateTag != check.LatestRelease.TagName)
                    {
                        promptedUpdateTag = check.LatestRelease.TagName;
                        PromptAndInstallVerifiedUpdate();
                    }
                }));
            }
        }
        catch
        {
            // Keep background check non-disruptive if offline
        }
        finally
        {
            backgroundUpdateInProgress = false;
        }
    }

    void Draw()
    {
        Background = bg;
        var root = new DockPanel();
        Content = root;
        var side = new DockPanel { Background = paper, Width = mini ? 72 : 254, LastChildFill = true };
        root.Children.Add(side);
        var brand = Brand();
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        var bottom = Tool(15, mini ? "" : pages[15][lang], () => Go(15), pages[15][lang], page == 15);
        DockPanel.SetDock(bottom, Dock.Bottom);
        side.Children.Add(bottom);

        var nav = new StackPanel();
        side.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        for (int i = 0; i < pages.Length; i++)
        {
            int n = i;
            if (n == 15 || pages[n][0] == "") continue;
            if (!mini && (i == 0 || i == 5 || i == 8 || i == 16))
            {
                var heading = Text(
                    i == 0 ? T("ОБЗОР", "OVERVIEW", "ԱԿՆԱՐԿ")
                    : i == 5 ? T("ОБОРУДОВАНИЕ", "HARDWARE", "ՍԱՐՔԵՐ")
                    : i == 8 ? T("УПРАВЛЕНИЕ", "MANAGEMENT", "ԿԱՌԱՎԱՐՈՒՄ")
                    : T("СИСТЕМА", "SYSTEM", "ՀԱՄԱԿԱՐԳ"),
                    10, dim, true);
                heading.Margin = new Thickness(20, 11, 0, 6);
                nav.Children.Add(heading);
            }
            var b = Tool(n, mini ? "" : pages[n][lang], () => Go(n), pages[n][lang], page == i);
            b.HorizontalContentAlignment = mini ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            nav.Children.Add(b);
        }

        var main = new DockPanel();
        root.Children.Add(main);
        var top = new DockPanel { Background = paper };
        DockPanel.SetDock(top, Dock.Top);
        main.Children.Add(top);
        top.Children.Add(Tool(20, "", () => { mini = !mini; Draw(); }, "Menu"));

        var tools = Row();
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        tools.Children.Add(Select(new[] { "RU", "EN", "ՀԱՅ" }, lang - 1, n => { lang = n + 1; SaveSettings(); Draw(); }));
        tools.Children.Add(Tool(dark ? 22 : 21, "", () => { dark = !dark; SaveSettings(); Draw(); }, "Theme"));
        tools.Children.Add(Tool(17, "", () => Go(17), pages[17][lang]));
        tools.Children.Add(Tool(29, "", () => Go(20), Environment.UserName));

        var search = new ComboBox
        {
            IsEditable = true,
            ItemsSource = pages.Where(m => m[0] != "").Select(m => m[lang]).ToArray(),
            Text = T("Поиск раздела", "Search modules", "Փնտրել բաժին"),
            MaxWidth = 350,
            Margin = new Thickness(10),
            Padding = new Thickness(8)
        };
        search.SelectionChanged += (o, e) =>
        {
            if (search.SelectedIndex >= 0)
            {
                int found = Array.FindIndex(pages, m => m[lang] == (string)search.SelectedItem);
                if (found >= 0) Go(found);
            }
        };
        top.Children.Add(search);

        var foot = Text("© 2026 Smart Vehicle Access    •    " + version + "    /    Windows x64    •    SQLite + DPAPI", 12, dim);
        DockPanel.SetDock(foot, Dock.Bottom);
        main.Children.Add(foot);

        body = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        main.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        RenderPage();
    }
}
