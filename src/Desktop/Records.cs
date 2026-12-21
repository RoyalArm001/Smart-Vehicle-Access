using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Diagnostics;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Security;
using SmartVehicleAccess.Core.Storage;

partial class Desktop
{
    bool blocked;

    void LoadSettings()
    {
        try
        {
            var s = repo.GetSettings();
            lang = s.Language;
            dark = s.DarkTheme;
        }
        catch
        {
            blocked = true;
        }
    }

    bool SaveSettings()
    {
        if (blocked)
        {
            Info(T("Ошибка чтения базы данных. Запись отключена.", "Database read error. Saving disabled.", "Տվյալների բազայի ընթերցման սխալ։ Պահպանումն անջատված է։"));
            return false;
        }
        try
        {
            var current = repo.GetSettings();
            current.Language = lang;
            current.DarkTheme = dark;
            repo.SaveSettings(current);
            return true;
        }
        catch
        {
            Info(T("Не удалось сохранить настройки.", "Failed to save settings.", "Հնարավոր չեղավ պահպանել կարգավորումները։"));
            return false;
        }
    }

    void EditDoor(DoorConfig? existing)
    {
        var item = existing ?? new DoorConfig();
        var s = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window
        {
            Title = pages[5][lang],
            Owner = this,
            Icon = Icon,
            Content = s,
            Width = 480,
            Height = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg
        };

        var name = new TextBox { Text = item.Name, MaxLength = 80, Padding = new Thickness(8), Margin = new Thickness(4) };
        var host = new TextBox { Text = item.Host, MaxLength = 128, Padding = new Thickness(8), Margin = new Thickness(4) };
        var checkpoint = new TextBox { Text = item.CheckpointName, MaxLength = 80, Padding = new Thickness(8), Margin = new Thickness(4) };

        s.Children.Add(Text(T("Название", "Name", "Անվանում")));
        s.Children.Add(name);
        s.Children.Add(Text("IP / Host"));
        s.Children.Add(host);
        s.Children.Add(Text(T("КПП / Проезд", "Checkpoint", "Անցակետ")));
        s.Children.Add(checkpoint);
        s.Children.Add(Text(T("Локальная запись. Управление физическим контроллером не подключено.", "Local inventory record. Physical controller not wired yet.", "Տեղային գրանցում։ Ֆիզիկական կոնտրոլերը դեռ միացված չէ։"), 12, dim));

        s.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(host.Text))
            {
                MessageBox.Show(dialog, T("Введите название и адрес.", "Enter name and host/IP.", "Մուտքագրեք անվանումը և հասցեն։"));
                return;
            }
            item.Name = name.Text.Trim();
            item.Host = host.Text.Trim();
            item.CheckpointName = string.IsNullOrWhiteSpace(checkpoint.Text) ? item.Name : checkpoint.Text.Trim();
            repo.UpsertDoor(item);
            repo.AddAuditLog("DOOR_SAVED", item.Id, $"Name={item.Name}; Host={item.Host}");
            dialog.Close();
            Draw();
        }, true));

        dialog.ShowDialog();
    }

    void Inventory()
    {
        var buttons = new WrapPanel();
        if (page == 7 || page == 5)
        {
            buttons.Children.Add(Btn("+ " + pages[5][lang], () => EditDoor(null), true));
        }
        if (page == 7 || page == 6)
        {
            buttons.Children.Add(Btn("+ " + pages[6][lang], () => EditCameraDialog(null), true));
        }
        body.Children.Add(buttons);

        var query = new TextBox { Padding = new Thickness(8), Margin = new Thickness(6), ToolTip = "IP / Host / Name / ID" };
        var list = new StackPanel();
        body.Children.Add(query);
        body.Children.Add(list);

        Action refresh = () =>
        {
            list.Children.Clear();
            string q = query.Text.Trim();

            if (page == 5 || page == 7)
            {
                foreach (var door in repo.GetDoors())
                {
                    string summary = $"{door.Name} · {door.Host} · {door.CheckpointName}";
                    if (q.Length > 0 && summary.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var doorCard = new StackPanel();
                    var row = new DockPanel();
                    var del = Btn(T("Удалить", "Delete", "Ջնջել"), () =>
                    {
                        repo.DeleteDoor(door.Id);
                        Draw();
                    });
                    DockPanel.SetDock(del, Dock.Right);
                    row.Children.Add(del);

                    var edit = Tool(24, "", () => EditDoor(door), "Edit");
                    DockPanel.SetDock(edit, Dock.Right);
                    row.Children.Add(edit);

                    Brush physTone = door.PhysicalStatus == "OPENED" ? green
                        : (door.PhysicalStatus == "TIMEOUT" || door.PhysicalStatus == "OFFLINE" || door.PhysicalStatus == "FAILED") ? red
                        : dim;
                    var physBadge = Badge($"PHYS: {door.PhysicalStatus}", physTone);
                    DockPanel.SetDock(physBadge, Dock.Right);
                    row.Children.Add(physBadge);

                    var cmdBadge = Badge($"CMD: {door.CommandStatus}", door.CommandStatus == "OPEN" ? blue : dim);
                    DockPanel.SetDock(cmdBadge, Dock.Right);
                    row.Children.Add(cmdBadge);

                    row.Children.Add(Text(summary, 14, ink, true));
                    doorCard.Children.Add(row);

                    string evTime = door.LastEventAtUtc.HasValue ? door.LastEventAtUtc.Value.ToLocalTime().ToString("g") : "—";
                    doorCard.Children.Add(Text($"{T("Последнее событие", "Last feedback", "Վերջին արձագանք")}: {evTime}  |  {T("Локальный диагностический/симуляционный режим (без реального реле)", "Local diagnostic / simulation feedback (physical relay not wired)", "Տեղային դիագնոստիկ / սիմուլյացիոն կառավարում")}", 12, dim));

                    var simRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
                    foreach (string evtKind in new[] { "OPENED", "CLOSED", "TIMEOUT", "OFFLINE" })
                    {
                        string kCopy = evtKind;
                        simRow.Children.Add(Btn($"Sim {kCopy}", () =>
                        {
                            var outcome = correlationService.ProcessDoorEvent(door.Id, null, kCopy, DateTime.UtcNow);
                            Info(outcome.Message);
                            Draw();
                        }));
                    }
                    doorCard.Children.Add(simRow);
                    list.Children.Add(Card(doorCard));
                }
            }

            if (page == 6 || page == 7)
            {
                foreach (var cam in repo.GetCameras())
                {
                    string line = $"{cam.Name} · https://{cam.Host}:{cam.HttpsPort} · {cam.CheckpointName}";
                    if (q.Length > 0 && line.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && cam.Id.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                    var cardContent = new StackPanel();
                    var topRow = new DockPanel();

                    var platesBtn = Btn(T("Номера", "Plates", "Համարանիշներ"), () => PlateWindow(cam), true);
                    DockPanel.SetDock(platesBtn, Dock.Right);
                    topRow.Children.Add(platesBtn);

                    bool running = streamMonitor.IsRunning(cam.Id);
                    var streamBtn = Btn(
                        running ? T("Стоп поток", "Stop ANPR", "Կանգնեցնել ANPR") : T("Старт ANPR", "Start ANPR", "Միացնել ANPR"),
                        () =>
                        {
                            if (streamMonitor.IsRunning(cam.Id)) streamMonitor.StopCameraStream(cam.Id);
                            else streamMonitor.StartCameraStream(cam.Id);
                            Draw();
                        });
                    DockPanel.SetDock(streamBtn, Dock.Right);
                    topRow.Children.Add(streamBtn);

                    var edit = Tool(24, "", () => EditCameraDialog(cam), "Edit");
                    DockPanel.SetDock(edit, Dock.Right);
                    topRow.Children.Add(edit);

                    Brush statusTone = cam.ConnectionStatus == "Connected" ? green : cam.ConnectionStatus == "Unverified" ? dim : red;
                    var badge = Badge(cam.ConnectionStatus, statusTone);
                    DockPanel.SetDock(badge, Dock.Right);
                    topRow.Children.Add(badge);

                    topRow.Children.Add(Text(line, 15, ink, true));
                    cardContent.Children.Add(topRow);

                    string dirText = cam.DirectionMode == CameraDirectionMode.EntryOnly
                        ? T("Только въезд", "Entry only", "Միայն մուտք")
                        : cam.DirectionMode == CameraDirectionMode.ExitOnly
                            ? T("Только выезд", "Exit only", "Միայն ելք")
                            : T("Двусторонняя", "Bidirectional", "Երկկողմանի");

                    string lastOk = cam.LastConnectedAtUtc.HasValue ? cam.LastConnectedAtUtc.Value.ToLocalTime().ToString("g") : T("Нет", "Never", "Երբեք");
                    string details = $"ID: {cam.Id}  |  {T("Направление", "Direction", "Ուղղություն")}: {dirText}  |  " +
                                     $"{T("Модель", "Model", "Մոդել")}: {cam.Model ?? "—"}  |  " +
                                     $"{T("Прошивка", "Firmware", "Firmware")}: {cam.FirmwareVersion ?? "—"}  |  " +
                                     $"{T("Последнее подключение", "Last OK", "Վերջին կապ")}: {lastOk}";
                    cardContent.Children.Add(Text(details, 12, dim));

                    if (!string.IsNullOrEmpty(cam.AppliedDocRef))
                    {
                        cardContent.Children.Add(Text($"ISAPI Profile: {cam.AppliedProfileId} · {cam.AppliedDocRef}", 12, dim));
                    }
                    if (!string.IsNullOrEmpty(cam.LastError))
                    {
                        cardContent.Children.Add(Text(cam.LastError, 12, red));
                    }

                    list.Children.Add(Card(cardContent));
                }
            }

            if (list.Children.Count == 0)
            {
                list.Children.Add(Card(Text(T("Нет записей", "No records", "Գրառումներ չկան"), 16, dim)));
            }
        };

        query.TextChanged += (o, e) => refresh();
        refresh();
    }

    void RenderPage()
    {
        if (!string.IsNullOrEmpty(startupBanner))
        {
            body.Children.Add(Card(Text(startupBanner, 14, amber, true)));
        }
        if (lastUpdateCheck?.UpdateAvailable == true && lastUpdateCheck.LatestRelease != null && page != 17)
        {
            var bannerRow = new DockPanel();
            var goUpdate = Btn(
                lastVerification?.CanAutoInstall == true
                    ? T("Установить обновление", "Install verified update", "Տեղադրել թարմացումը") + " " + lastUpdateCheck.LatestRelease.TagName
                    : T("Открыть обновления", "Open Updates", "Բացել թարմացումները"),
                () => Go(17),
                true);
            DockPanel.SetDock(goUpdate, Dock.Right);
            bannerRow.Children.Add(goUpdate);
            string msg = lastVerification?.CanAutoInstall == true
                ? T($"Доступно и проверено обновление из GitHub: {lastUpdateCheck.LatestRelease.TagName}",
                    $"Verified GitHub update ready: {lastUpdateCheck.LatestRelease.TagName}",
                    $"GitHub-ից ստացվել և հաստատվել է {lastUpdateCheck.LatestRelease.TagName} թարմացումը")
                : T($"Найдено новое обновление на GitHub: {lastUpdateCheck.LatestRelease.TagName}",
                    $"New GitHub release available: {lastUpdateCheck.LatestRelease.TagName}",
                    $"GitHub-ում հասանելի է նոր թողարկում՝ {lastUpdateCheck.LatestRelease.TagName}");
            bannerRow.Children.Add(Text(msg, 13, green, true));
            body.Children.Add(Card(bannerRow, 10));
        }
        if (blocked)
        {
            body.Children.Add(Text(T("Ошибка чтения access.db", "Error reading access.db", "Տվյալների բազայի ընթերցման սխալ"), 16, Brushes.OrangeRed));
        }

        body.Children.Add(Text(page == 20 ? Environment.UserName : pages[page][lang], 26, ink, true));

        if (page == 0)
        {
            RenderDashboardPage();
            return;
        }
        if (page == 1)
        {
            RenderMonitoringPage();
            return;
        }
        if (page == 2)
        {
            RenderAccessRequestsPage();
            return;
        }
        if (page == 3)
        {
            RenderVehicleHistoryPage();
            return;
        }
        if (page == 4)
        {
            RenderViolationsPage();
            return;
        }
        if (page >= 5 && page <= 7)
        {
            Inventory();
            return;
        }
        if (page == 8)
        {
            RenderUsersPage();
            return;
        }
        if (page == 9)
        {
            RenderRolesPage();
            return;
        }
        if (page == 10)
        {
            RenderApiIntegrationPage();
            return;
        }
        if (page == 11)
        {
            RenderNotificationsPage();
            return;
        }
        if (page == 12)
        {
            RenderReportsPage();
            return;
        }
        if (page == 13)
        {
            RenderAuditPage();
            return;
        }
        if (page == 15)
        {
            RenderSettingsPage();
            return;
        }
        if (page == 16)
        {
            RenderBackupPage();
            return;
        }
        if (page == 17)
        {
            RenderUpdatesPage();
            return;
        }
        if (page == 18 || page == 20)
        {
            var process = Process.GetCurrentProcess();
            var summary = repo.GetParkingSummary();
            long dbBytes = File.Exists(repo.DatabasePath) ? new FileInfo(repo.DatabasePath).Length : 0;
            body.Children.Add(Card(Text(
                $"Smart Vehicle Access   {version}    /    C# · WPF · .NET 10\n" +
                $"Windows   {Environment.OSVersion.Version}\n" +
                $"{Environment.MachineName}    /    {Environment.UserName}\n" +
                $"RAM    {process.WorkingSet64 / 1048576} MiB\n" +
                $"SQLite DB    {repo.DatabasePath} ({dbBytes / 1024.0:0.0} KiB)\n" +
                $"DB Status    {repo.LastBootstrapReport.Summary}\n" +
                $"DPAPI Secrets    {((DpapiCredentialStore)credentialStore).SecretsFilePath}\n" +
                $"Passages stored    {summary.TotalPassages}    |    Cameras    {summary.TotalCameras}",
                15)));
            var sysRow = Row();
            sysRow.Children.Add(Btn(T("Обновить сведения", "Refresh details", "Թարմացնել տվյալները"), Draw));
            sysRow.Children.Add(Btn(T("Создать/починить недостающие части БД", "Verify & Repair DB Schema", "Ստուգել և լրացնել բազան"), () =>
            {
                var rep = repo.VerifyAndRepairDatabase();
                Info(rep.Summary);
                Draw();
            }, true));
            body.Children.Add(sysRow);
            return;
        }

        var empty = new StackPanel { Margin = new Thickness(20) };
        empty.Children.Add(Symbol(page, dim, 32));
        empty.Children.Add(Text(T("Модуль в разработке", "Module pending connection", "Մոդուլը պատրաստվում է"), 18, ink, true));
        empty.Children.Add(Text(T("Подключите камеры Hikvision в разделе «Камеры Hikvision» и отслеживайте поток в «Мониторинг» и «История транспорта».", "Connect Hikvision cameras under Cameras and inspect live passages in Monitoring and Vehicle History.", "Միացրեք Hikvision տեսախցիկները «Hikvision տեսախցիկներ» բաժնում և հետևեք հոսքին «Մոնիթորինգ» և «Տրանսպորտի պատմություն» բաժիններում։"), 14, dim));
        body.Children.Add(Card(empty));
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--init-db") || args.Contains("--repair-db"))
        {
            try
            {
                using var initRepo = new LocalRepository();
                var rep = initRepo.VerifyAndRepairDatabase(createdNew: initRepo.LastBootstrapReport.CreatedNewDatabase);
                return rep.IntegrityOk ? 0 : 2;
            }
            catch
            {
                return 1;
            }
        }

        if (args.Contains("--post-update-verify"))
        {
            try
            {
                using var checkRepo = new LocalRepository();
                if (!checkRepo.CheckIntegrity()) return 2;
                checkRepo.AddAuditLog("POST_UPDATE_VERIFY", version, "SQLite migrations & integrity OK");
                return 0;
            }
            catch
            {
                return 1;
            }
        }

        if (args.Contains("--check"))
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "sva-check-" + Guid.NewGuid().ToString("N"));
            var app = new Application();
            var window = new Desktop(tempDir);
            for (int theme = 0; theme < 2; theme++)
            {
                for (int language = 1; language <= 3; language++)
                {
                    window.dark = theme == 1;
                    window.lang = language;
                    foreach (int i in Enumerable.Range(0, pages.Length).Where(n => pages[n][0] != "").Concat(new[] { 20 }))
                    {
                        window.Go(i);
                        window.Measure(new Size(1280, 820));
                        window.Arrange(new Rect(0, 0, 1280, 820));
                        window.UpdateLayout();
                    }
                }
            }
            window.Close();
            return 0;
        }

        string? banner = args.Contains("--post-rollback")
            ? "Предыдущая версия была автоматически восстановлена (откат). Настройки, база SQLite и учётные данные сохранены. / Update rolled back safely; local database & credentials preserved."
            : null;

        var appMain = new Application();
        var mainWindow = new Desktop(null, banner);
        return appMain.Run(mainWindow);
    }
}
