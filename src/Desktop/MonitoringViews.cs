using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using SmartVehicleAccess.Core.Models;

partial class Desktop
{
    void RenderDashboardPage()
    {
        var s = repo.GetSettings();
        if (!string.IsNullOrWhiteSpace(s.SiteName))
        {
            body.Children.Add(Text(s.SiteName, 15, dim));
        }

        var sum = repo.GetParkingSummary();
        var cards = new UniformGrid { Columns = 3 };

        void AddMetric(string title, string val, string actionLabel, Action action)
        {
            var p = new StackPanel();
            p.Children.Add(Text(title, 12, dim, true));
            p.Children.Add(Text(val, 28, ink, true));
            p.Children.Add(Btn(actionLabel, action));
            cards.Children.Add(Card(p));
        }

        AddMetric(T("Авто на парковке", "Vehicles Inside", "Մեքենաներ ներսում"), sum.CurrentOccupancy.ToString(), pages[1][lang], () => Go(1));
        AddMetric(T("Въезды сегодня", "Entries Today", "Մուտքեր այսօր"), sum.EntriesToday.ToString(), pages[3][lang], () => Go(3));
        AddMetric(T("Активные запросы API", "Active Access Requests", "Ակտիվ API հարցումներ"), sum.ActiveAccessRequests.ToString(), pages[2][lang], () => Go(2));
        AddMetric(T("Открытые нарушения", "Open Violations", "Բաց խախտումներ"), sum.OpenViolations.ToString(), pages[4][lang], () => Go(4));
        AddMetric(T("Камеры / Шлагбаумы", "Cameras / Doors", "Տեսախցիկներ / Դռներ"), $"{sum.ConnectedCameras}/{sum.TotalCameras} · {sum.TotalDoors}", pages[6][lang], () => Go(6));
        AddMetric(T("API клиенты / Обрывы", "API Clients / Outages", "API հաճախորդներ / Ընդհատումներ"), $"{sum.ActiveApiClients} · {sum.ActiveOutages}", pages[10][lang], () => Go(10));

        body.Children.Add(cards);

        body.Children.Add(Text(T("Последние проезды", "Recent Passages", "Վերջին անցումները"), 18, ink, true));
        var recent = repo.GetPassages(limit: 8);
        if (recent.Count == 0)
        {
            body.Children.Add(Card(Text(T("Проезды ещё не зафиксированы.", "No ANPR passages recorded yet.", "ANPR անցումներ դեռ չեն գրանցվել։"), 14, dim)));
        }
        else
        {
            foreach (var p in recent)
            {
                body.Children.Add(BuildPassageCard(p));
            }
        }
    }

    void RenderMonitoringPage()
    {
        var sum = repo.GetParkingSummary();
        var summaryRow = new UniformGrid { Columns = 4 };
        summaryRow.Children.Add(Card(Text($"{T("Внутри парковки", "Inside", "Ներսում")}: {sum.CurrentOccupancy}", 16, ink, true)));
        summaryRow.Children.Add(Card(Text($"{T("Въезды сегодня", "Entries", "Մուտքեր")}: {sum.EntriesToday}", 16, green, true)));
        summaryRow.Children.Add(Card(Text($"{T("Выезды сегодня", "Exits", "Ելքեր")}: {sum.ExitsToday}", 16, blue, true)));
        summaryRow.Children.Add(Card(Text($"{T("Неопределено", "Uncertain", "Անորոշ")}: {sum.UncertainToday}", 16, amber, true)));
        body.Children.Add(summaryRow);

        body.Children.Add(Text(T("Потоки камер Hikvision (HTTPS alertStream)", "Camera Event Streams (HTTPS alertStream)", "Տեսախցիկների ANPR հոսք (HTTPS alertStream)"), 16, ink, true));
        var cameras = repo.GetCameras();
        if (cameras.Count == 0)
        {
            body.Children.Add(Card(Text(T("Нет настроенных камер. Добавьте камеру в разделе «Камеры Hikvision».", "No cameras configured yet.", "Կարգավորված տեսախցիկներ չկան։"), 14, dim)));
        }
        else
        {
            foreach (var cam in cameras)
            {
                var row = new DockPanel();
                bool active = streamMonitor.IsRunning(cam.Id);
                var toggle = Btn(
                    active ? T("Остановить поток", "Stop stream", "Կանգնեցնել") : T("Запустить поток", "Start stream", "Միացնել"),
                    () =>
                    {
                        if (streamMonitor.IsRunning(cam.Id)) streamMonitor.StopCameraStream(cam.Id);
                        else streamMonitor.StartCameraStream(cam.Id);
                        Draw();
                    },
                    !active);
                DockPanel.SetDock(toggle, Dock.Right);
                row.Children.Add(toggle);

                var badge = Badge(active ? "LISTENING" : cam.ConnectionStatus, active ? green : dim);
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);
                row.Children.Add(Text($"{cam.Name} · {cam.CheckpointName} · {cam.DirectionMode}", 13, ink, true));
                body.Children.Add(Card(row, 10));
            }
        }

        body.Children.Add(Text(T("Перерывы связи (пропуски не интерполируются)", "Connection Outage Intervals (no synthetic fill)", "Կապի ընդհատումներ (բաց թողնվածները չեն լրացվում ենթադրությամբ)"), 16, ink, true));
        var outages = repo.GetOutages(limit: 10);
        if (outages.Count == 0)
        {
            body.Children.Add(Card(Text(T("Обрывов связи не зафиксировано.", "No connection outages recorded.", "Կապի ընդհատումներ չեն գրանցվել։"), 13, dim)));
        }
        else
        {
            foreach (var o in outages)
            {
                string endStr = o.EndedAtUtc.HasValue ? o.EndedAtUtc.Value.ToLocalTime().ToString("g") : T("Продолжается", "Ongoing", "Շարունակվում է");
                var cardRow = new DockPanel();
                var b = Badge(o.EndedAtUtc.HasValue ? "RESTORED" : "OUTAGE", o.EndedAtUtc.HasValue ? dim : red);
                DockPanel.SetDock(b, Dock.Right);
                cardRow.Children.Add(b);
                cardRow.Children.Add(Text($"{o.CameraName} · {o.StartedAtUtc.ToLocalTime():g} → {endStr} · {o.Reason}", 12));
                body.Children.Add(Card(cardRow, 10));
            }
        }

        body.Children.Add(Text(T("Активные сессии доступа (Запрос -> Дверь -> ANPR -> Результат)", "Active Access Lifecycle (Request -> Door -> ANPR -> Validation)", "Ակտիվ մուտքի սեսիաներ (Հարցում -> Դուռ -> ANPR -> Արդյունք)"), 16, ink, true));
        var activeReqs = repo.GetAccessRequests(limit: 20)
            .Where(r => r.ClosedAtUtc is null && r.ExpiresAtUtc >= DateTime.UtcNow.AddMinutes(-2))
            .Take(8)
            .ToList();
        if (activeReqs.Count == 0)
        {
            body.Children.Add(Card(Text(T("Активных сессий доступа сейчас нет.", "No active access sessions at the moment.", "Ակտիվ մուտքի սեսիաներ չկան։"), 13, dim)));
        }
        else
        {
            foreach (var ar in activeReqs)
            {
                int remSec = Math.Max(0, (int)(ar.ExpiresAtUtc - DateTime.UtcNow).TotalSeconds);
                var arRow = new DockPanel();
                Brush stTone = ar.Status == "ACCESS_GRANTED" ? green
                    : (ar.Status == "DOOR_OPENED" || ar.Status == "COMMAND_SENT") ? blue
                    : (ar.Status == "PLATE_MISMATCH" || ar.Status == "MULTIPLE_VEHICLES" || ar.Status == "DOOR_TIMEOUT") ? red
                    : amber;
                var stBadge = Badge($"{ar.Status} · {remSec}s", stTone);
                DockPanel.SetDock(stBadge, Dock.Right);
                arRow.Children.Add(stBadge);
                arRow.Children.Add(Text($"{ar.LicensePlate} [{ar.NormalizedPlate}]  ·  {ar.CheckpointName}  ·  ID: {ar.Id}  ·  {ar.Source}", 13, ink, true));
                body.Children.Add(Card(arRow, 10));
            }
        }

        body.Children.Add(Text(T("Живой поток проездов", "Live Passage Feed", "Ուղիղ անցումների հոսք"), 16, ink, true));
        var list = repo.GetPassages(limit: 30);
        if (list.Count == 0)
        {
            body.Children.Add(Card(Text(T("Ожидание событий ANPR...", "Waiting for ANPR detections...", "Սպասում է ANPR իրադարձությունների..."), 14, dim)));
        }
        else
        {
            foreach (var p in list) body.Children.Add(BuildPassageCard(p));
        }
    }

    void RenderVehicleHistoryPage()
    {
        var cameras = repo.GetCameras();
        var filterPanel = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };

        var plateBox = new TextBox { Width = 150, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Номер", "Plate", "Համարանիշ") };
        var fromBox = new TextBox { Width = 150, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "YYYY-MM-DD" };
        var toBox = new TextBox { Width = 150, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "YYYY-MM-DD" };

        var camItems = new List<string> { T("Все камеры", "All cameras", "Բոլոր տեսախցիկները") };
        camItems.AddRange(cameras.Select(c => $"{c.Name} ({c.Id})"));
        var camCombo = new ComboBox { ItemsSource = camItems, SelectedIndex = 0, Margin = new Thickness(4), Padding = new Thickness(7), MinWidth = 170 };

        var dirCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                T("Все направления", "All directions", "Բոլոր ուղղությունները"),
                T("Въезд", "Entry", "Մուտք"),
                T("Выезд", "Exit", "Ելք"),
                T("Неопределено", "Uncertain", "Անորոշ")
            },
            SelectedIndex = 0,
            Margin = new Thickness(4),
            Padding = new Thickness(7),
            MinWidth = 150
        };

        var resultsPanel = new StackPanel();

        Action runFilter = () =>
        {
            resultsPanel.Children.Clear();
            DateTime? fromUtc = DateTime.TryParse(fromBox.Text.Trim(), out var fDt) ? fDt.ToUniversalTime() : null;
            DateTime? toUtc = DateTime.TryParse(toBox.Text.Trim(), out var tDt)
                ? (toBox.Text.Trim().Length <= 10 ? tDt.Date.AddDays(1).AddTicks(-1).ToUniversalTime() : tDt.ToUniversalTime())
                : null;
            string? camId = camCombo.SelectedIndex > 0 && camCombo.SelectedIndex - 1 < cameras.Count
                ? cameras[camCombo.SelectedIndex - 1].Id
                : null;
            TrafficDirection? dir = dirCombo.SelectedIndex > 0 ? (TrafficDirection)(dirCombo.SelectedIndex - 1) : null;

            var rows = repo.GetPassages(plateBox.Text, fromUtc, toUtc, camId, dir, 500);
            if (rows.Count == 0)
            {
                resultsPanel.Children.Add(Card(Text(T("Записи не найдены", "No matching vehicle passages", "Համապատասխան անցումներ չկան"), 14, dim)));
                return;
            }

            foreach (var p in rows)
            {
                resultsPanel.Children.Add(BuildPassageCard(p));
            }
        };

        filterPanel.Children.Add(Text(T("Номер:", "Plate:", "Համար:"), 12, dim));
        filterPanel.Children.Add(plateBox);
        filterPanel.Children.Add(Text(T("От:", "From:", "Սկիզբ:"), 12, dim));
        filterPanel.Children.Add(fromBox);
        filterPanel.Children.Add(Text(T("До:", "To:", "Ավարտ:"), 12, dim));
        filterPanel.Children.Add(toBox);
        filterPanel.Children.Add(camCombo);
        filterPanel.Children.Add(dirCombo);
        filterPanel.Children.Add(Btn(T("Фильтр", "Apply", "Ֆիլտրել"), runFilter, true));
        filterPanel.Children.Add(Btn(T("Экспорт CSV", "Export CSV", "Արտահանել CSV"), () =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "vehicle-history.csv" };
            if (dlg.ShowDialog() != true) return;
            var rows = repo.GetPassages(plateBox.Text, null, null, null, null, 2000);
            var sb = new StringBuilder();
            sb.AppendLine("Camera,Checkpoint,DeviceEventId,RawPlate,NormalizedPlate,CapturedAtUtc,ReceivedAtUtc,RawDirection,ResolvedDirection,OccupancyDelta,IsLate,Notes");
            foreach (var r in rows)
            {
                sb.AppendLine($"\"{r.CameraName}\",\"{r.CheckpointName}\",\"{r.DeviceEventId}\",\"{r.RawPlate}\",\"{r.NormalizedPlate}\",\"{r.CapturedAtUtc:O}\",\"{r.ReceivedAtUtc:O}\",\"{r.RawDirection}\",\"{r.ResolvedDirection}\",{r.OccupancyDelta},{r.IsLate},\"{r.Notes?.Replace("\"", "\"\"")}\"");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Info(T("CSV экспортирован.", "CSV exported.", "CSV-ն արտահանվեց։"));
        }));

        body.Children.Add(Card(filterPanel, 10));
        body.Children.Add(resultsPanel);
        runFilter();
    }

    Border BuildPassageCard(PassageRecord p)
    {
        var row = new DockPanel();
        var (dirLabel, dirColor) = p.ResolvedDirection switch
        {
            TrafficDirection.Entry => (T("ВЪЕЗД (+1)", "ENTRY (+1)", "ՄՈՒՏՔ (+1)"), green),
            TrafficDirection.Exit => (T("ВЫЕЗД (-1)", "EXIT (-1)", "ԵԼՔ (-1)"), blue),
            _ => (T("НЕОПРЕДЕЛЕНО (0)", "UNCERTAIN (0)", "ԱՆՈՐՈՇ (0)"), amber)
        };
        var badge = Badge(dirLabel, dirColor);
        DockPanel.SetDock(badge, Dock.Right);
        row.Children.Add(badge);

        var stack = new StackPanel();
        stack.Children.Add(Text($"{p.RawPlate}  [{p.NormalizedPlate}]   ·   {p.CameraName} ({p.CheckpointName})", 14, ink, true));
        stack.Children.Add(Text(
            $"{T("Камера", "Captured", "Սարքի ժամ")}: {p.CapturedAtUtc.ToLocalTime():g}   |   " +
            $"{T("Получено", "Received", "Ստացվել է")}: {p.ReceivedAtUtc.ToLocalTime():g}   |   " +
            $"EventID: {p.DeviceEventId}" +
            (p.IsLate ? "   [LATE]" : "") +
            (!string.IsNullOrEmpty(p.Notes) ? $"   ·   {p.Notes}" : ""),
            12, dim));
        row.Children.Add(stack);
        return Card(row, 10);
    }

    void RenderAuditPage()
    {
        var logs = repo.GetAuditLogs(150);
        if (logs.Count == 0)
        {
            body.Children.Add(Card(Text(T("Журнал пуст.", "No audit entries.", "Աուդիտի գրառումներ չկան։"), 14, dim)));
            return;
        }
        foreach (var log in logs)
        {
            body.Children.Add(Card(Text($"{log.CreatedAtUtc.ToLocalTime():g}   ·   [{log.Action}]   {log.Subject}   {log.Details ?? ""}", 12), 10));
        }
    }

    void RenderSettingsPage()
    {
        var current = repo.GetSettings();
        var panel = new StackPanel();
        var site = new TextBox { Text = current.SiteName, MaxLength = 80, Padding = new Thickness(9), Margin = new Thickness(4) };
        var dedup = new TextBox { Text = current.DedupWindowSeconds.ToString(), MaxLength = 4, Padding = new Thickness(9), Margin = new Thickness(4) };
        var late = new TextBox { Text = current.LateArrivalGraceSeconds.ToString(), MaxLength = 5, Padding = new Thickness(9), Margin = new Thickness(4) };
        var updateModeCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                T("Только вручную", "Manual only", "Միայն ձեռքով"),
                T("Проверять и уведомлять", "Check & notify", "Ստուգել և ծանուցել"),
                T("Автоматически скачивать и проверять с GitHub", "Auto-fetch & verify from GitHub", "Ավտոմատ վերցնել և ստուգել GitHub-ից")
            },
            SelectedIndex = (int)current.UpdateMode,
            Margin = new Thickness(4),
            Padding = new Thickness(8)
        };
        var updateInterval = new TextBox { Text = current.UpdateCheckIntervalMinutes.ToString(), MaxLength = 4, Padding = new Thickness(9), Margin = new Thickness(4) };

        panel.Children.Add(Text(T("Название объекта", "Site name", "Օբյեկտի անվանում")));
        panel.Children.Add(site);
        panel.Children.Add(Text(T("Окно подавления дубликатов ANPR (сек)", "ANPR duplicate window (seconds)", "ANPR կրկնօրինակի զտման պատուհան (վրկ)")));
        panel.Children.Add(dedup);
        panel.Children.Add(Text(T("Порог опоздавших событий (сек)", "Late-arrival threshold (seconds)", "Ուշացած իրադարձության շեմ (վրկ)")));
        panel.Children.Add(late);
        panel.Children.Add(Text(T("Канал удалённых обновлений GitHub", "GitHub remote update mode", "GitHub հեռակա թարմացման ռեժիմ")));
        panel.Children.Add(updateModeCombo);
        panel.Children.Add(Text(T("Интервал автопроверки (мин, 5..1440)", "Auto-check interval (minutes, 5..1440)", "Ավտոմատ ստուգման միջակայք (րոպե, 5..1440)")));
        panel.Children.Add(updateInterval);
        panel.Children.Add(Text($"GitHub: {SmartVehicleAccess.Core.Services.UpdateService.OfficialRepoWebUrl}", 12, dim));

        panel.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () =>
        {
            if (!int.TryParse(dedup.Text.Trim(), out int dVal) || dVal < 0 || dVal > 300)
            {
                Info(T("Окно дубликатов: 0..300 сек.", "Duplicate window must be 0..300.", "Կրկնօրինակի պատուհանը՝ 0..300 վրկ։"));
                return;
            }
            if (!int.TryParse(late.Text.Trim(), out int lVal) || lVal < 0 || lVal > 3600)
            {
                Info(T("Порог опоздания: 0..3600 сек.", "Late threshold must be 0..3600.", "Ուշացման շեմը՝ 0..3600 վրկ։"));
                return;
            }
            if (!int.TryParse(updateInterval.Text.Trim(), out int uInt) || uInt < 5 || uInt > 1440)
            {
                Info(T("Интервал проверки: 5..1440 мин.", "Update check interval must be 5..1440.", "Թարմացման միջակայքը՝ 5..1440 րոպե։"));
                return;
            }

            current.SiteName = site.Text.Trim();
            current.DedupWindowSeconds = dVal;
            current.LateArrivalGraceSeconds = lVal;
            current.UpdateMode = (AutoUpdateMode)Math.Clamp(updateModeCombo.SelectedIndex, 0, 2);
            current.UpdateCheckIntervalMinutes = uInt;
            current.Language = lang;
            current.DarkTheme = dark;
            repo.SaveSettings(current);
            repo.AddAuditLog("SETTINGS_SAVED", "app_settings", $"Site={current.SiteName}; Dedup={dVal}; Late={lVal}; UpdateMode={current.UpdateMode}");
            ConfigureAndStartRemoteUpdateMonitor();
            Go(0);
        }, true));

        panel.Children.Add(Text($"SQLite: {repo.DatabasePath}", 12, dim));
        body.Children.Add(Card(panel));
    }

    void RenderBackupPage()
    {
        var panel = new StackPanel();
        var actRow = Row();
        actRow.Children.Add(Btn(T("Создать резервную копию SQLite", "Create SQLite Backup Snapshot", "Ստեղծել SQLite պահուստային պատճեն"), () =>
        {
            string file = repo.CreateBackupSnapshot("manual");
            Info(T("Резервная копия создана: ", "Backup created: ", "Պահուստային պատճենը ստեղծվեց՝ ") + file);
            Draw();
        }, true));
        actRow.Children.Add(Btn(T("Проверить целостность БД", "Verify SQLite Integrity", "Ստուգել բազայի ամբողջականությունը"), () =>
        {
            bool ok = repo.CheckIntegrity();
            Info(ok
                ? T("SQLite integrity_check: OK", "SQLite integrity_check: OK", "SQLite integrity_check՝ OK")
                : T("Обнаружена ошибка целостности БД!", "Database integrity check failed!", "Բազայի ամբողջականության սխալ"));
        }));
        actRow.Children.Add(Btn(T("Проверить и дополнить схему/данные", "Check & Repair Missing Parts", "Ստուգել և լրացնել բազան"), () =>
        {
            var rep = repo.VerifyAndRepairDatabase();
            Info(rep.Summary);
            Draw();
        }));
        actRow.Children.Add(Btn(T("Открыть папку копий", "Open Backups Folder", "Բացել պահուստային պանակը"), () =>
        {
            Directory.CreateDirectory(repo.BackupsDirectory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{repo.BackupsDirectory}\"",
                UseShellExecute = true
            });
        }));
        panel.Children.Add(actRow);
        panel.Children.Add(Text($"SQLite: {repo.DatabasePath}  ·  {repo.LastBootstrapReport.Summary}", 12, dim));
        body.Children.Add(Card(panel));

        if (Directory.Exists(repo.BackupsDirectory))
        {
            var files = Directory.GetFileSystemEntries(repo.BackupsDirectory).OrderByDescending(f => f).Take(25);
            foreach (var f in files)
            {
                bool isDbFile = File.Exists(f) && f.EndsWith(".db", StringComparison.OrdinalIgnoreCase);
                var row = new DockPanel();
                if (isDbFile)
                {
                    var restoreBtn = Btn(T("Восстановить", "Restore", "Վերականգնել"), () =>
                    {
                        var confirm = MessageBox.Show(
                            this,
                            T($"Восстановить базу данных из {Path.GetFileName(f)}?\nТекущая БД будет предварительно сохранена.",
                              $"Restore access.db from {Path.GetFileName(f)}?\nA pre-restore safety snapshot will be created first.",
                              $"Վերականգնե՞լ տվյալների բազան {Path.GetFileName(f)}-ից։ Նախ կստեղծվի անվտանգ պատճեն։"),
                            "Smart Vehicle Access",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);
                        if (confirm != MessageBoxResult.Yes) return;
                        try
                        {
                            string snap = repo.RestoreBackupSnapshot(f);
                            Info(T("База восстановлена. Перезапустите приложение при необходимости.\nСтраховочная копия: ", "Database restored cleanly. Restart app if needed.\nSafety snapshot: ", "Բազան վերականգնվեց։ Ապահով պատճեն՝ ") + snap);
                            Application.Current.Shutdown();
                        }
                        catch (Exception ex)
                        {
                            Info(ex.Message);
                        }
                    });
                    DockPanel.SetDock(restoreBtn, Dock.Right);
                    row.Children.Add(restoreBtn);
                }
                row.Children.Add(Text(Path.GetFileName(f) + "  ·  " + File.GetLastWriteTime(f).ToString("g"), 12));
                body.Children.Add(Card(row, 10));
            }
        }
    }
}
