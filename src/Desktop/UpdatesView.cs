using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Services;

partial class Desktop
{
    UpdateCheckResult? lastUpdateCheck;
    UpdateVerificationResult? lastVerification;
    string? lastStagedSnapshotDir;

    void RenderUpdatesPage()
    {
        var s = repo.GetSettings();
        var infoCard = new StackPanel();
        infoCard.Children.Add(Text(
            $"{T("Установленная версия", "Installed version", "Տեղադրված տարբերակ")}: {version}    |    " +
            $"{T("Режим автообновления", "Auto-update mode", "Ավտոմատ թարմացում")}: {FormatUpdateMode(s.UpdateMode)}",
            15, ink, true));

        var linkRow = Row();
        linkRow.Children.Add(Text($"{T("GitHub-канал обновлений", "GitHub Update Link", "GitHub թարմացման հղում")}: ", 13, dim));
        var repoUrlBtn = Btn(UpdateService.OfficialRepoWebUrl, () =>
        {
            Process.Start(new ProcessStartInfo { FileName = UpdateService.OfficialRepoWebUrl, UseShellExecute = true });
        });
        linkRow.Children.Add(repoUrlBtn);
        infoCard.Children.Add(linkRow);

        var statusLabel = Text(
            lastUpdateCheck?.Message ?? T("Нажмите «Проверить обновления», чтобы проверить последний стабильный выпуск на GitHub.", "Click 'Check for updates' to query the latest stable GitHub Release.", "Սեղմեք «Ստուգել թարմացումները»՝ GitHub-ում վերջին կայուն թողարկումը ստուգելու համար։"),
            13, dim);
        var notesBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            MinHeight = 90,
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(4),
            Padding = new Thickness(8),
            Text = lastUpdateCheck?.LatestRelease != null
                ? $"{lastUpdateCheck.LatestRelease.Title} ({lastUpdateCheck.LatestRelease.TagName})\n\n{lastUpdateCheck.LatestRelease.ReleaseNotes}"
                : ""
        };

        var progressBar = new ProgressBar { Height = 10, Margin = new Thickness(4), Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed };
        var progressText = Text("", 12, dim);
        var verifyText = Text(lastVerification?.StatusMessage ?? "", 13, lastVerification?.CanAutoInstall == true ? green : amber);
        var setupBox = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4),
            Padding = new Thickness(8),
            Visibility = !string.IsNullOrEmpty(lastVerification?.SetupInstructions) ? Visibility.Visible : Visibility.Collapsed,
            Text = lastVerification?.SetupInstructions ?? ""
        };

        Button checkBtn = null!;
        Button downloadBtn = null!;
        Button installBtn = null!;
        Button manualBtn = null!;

        checkBtn = Btn(T("Проверить обновления", "Check for updates", "Ստուգել թարմացումները"), async () =>
        {
            checkBtn.IsEnabled = false;
            statusLabel.Text = T("Проверка релизов на GitHub...", "Checking GitHub Releases...", "Ստուգվում են թողարկումները...");
            statusLabel.Foreground = dim;
            try
            {
                lastUpdateCheck = await updateService.CheckForUpdatesAsync(version);
                lastVerification = null;
                Draw();
            }
            finally
            {
                checkBtn.IsEnabled = true;
            }
        }, true);

        downloadBtn = Btn(T("Скачать и проверить", "Download & Verify", "Ներբեռնել և ստուգել"), async () =>
        {
            if (lastUpdateCheck?.LatestRelease is null) return;
            downloadBtn.IsEnabled = false;
            progressBar.Visibility = Visibility.Visible;
            progressBar.Value = 0;

            string stageDir = Path.Combine(repo.DataDirectory, "updates", lastUpdateCheck.LatestRelease.TagName);
            string extractDir = Path.Combine(stageDir, "extracted");

            var progress = new Progress<UpdateDownloadProgress>(p =>
            {
                if (p.Percentage.HasValue) progressBar.Value = p.Percentage.Value;
                progressText.Text = p.TotalBytes.HasValue
                    ? $"{p.BytesReceived / 1024} / {p.TotalBytes.Value / 1024} KiB ({p.Percentage:0.0}%)"
                    : $"{p.BytesReceived / 1024} KiB";
            });

            try
            {
                var (zipPath, checksums, sig) = await updateService.DownloadReleaseAssetsAsync(lastUpdateCheck.LatestRelease, stageDir, progress);
                lastVerification = await updateService.VerifyPackageWithAttestationAsync(zipPath, checksums, sig, extractDir);
                Draw();
            }
            catch (Exception ex)
            {
                verifyText.Foreground = red;
                verifyText.Text = ex.Message;
            }
            finally
            {
                downloadBtn.IsEnabled = true;
            }
        });
        downloadBtn.IsEnabled = lastUpdateCheck?.LatestRelease != null;

        installBtn = Btn(T("Установить и перезапустить", "Install & Restart", "Տեղադրել և վերագործարկել"), () =>
        {
            if (lastVerification is null || !lastVerification.CanAutoInstall || string.IsNullOrEmpty(lastVerification.ExtractedExePath))
            {
                Info(T("Автоустановка заблокирована: пакет не прошёл проверку издателя.", "Automated installation blocked: package publisher could not be authenticated.", "Ավտոմատ տեղադրումը արգելափակված է՝ փաթեթի իսկությունը չի հաստատվել։"));
                return;
            }

            var confirm = MessageBox.Show(
                this,
                T($"Обновить с {version} до {lastUpdateCheck?.LatestRelease?.TagName} и перезапустить приложение?\nБудет создана резервная копия SQLite, настроек и DPAPI-секретов с автоматическим откатом при сбое.",
                  $"Update from {version} to {lastUpdateCheck?.LatestRelease?.TagName} and restart?\nA snapshot of SQLite, settings and DPAPI secrets will be created with automatic rollback on failure.",
                  $"Թարմացնե՞լ {version}-ից {lastUpdateCheck?.LatestRelease?.TagName} և վերագործարկել։\nԿստեղծվի SQLite բազայի և գաղտնիքների պատճեն՝ խափանման դեպքում ավտոմատ հետվերադարձով։"),
                "Smart Vehicle Access",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            string currentExe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
            if (!currentExe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                Info("Self-update swap requires launching the packaged SmartVehicleAccess.exe.");
                return;
            }

            string targetTag = lastUpdateCheck?.LatestRelease?.TagName ?? "next";
            lastStagedSnapshotDir = UpdateService.CreatePreUpdateSnapshot(repo, targetTag);
            repo.AddUpdateHistory(version, targetTag, "INSTALL_STARTED", $"Snapshot={lastStagedSnapshotDir}");

            string script = UpdateService.BuildDetachedUpdaterScript(
                Environment.ProcessId,
                currentExe,
                lastVerification.ExtractedExePath,
                repo.DataDirectory,
                lastStagedSnapshotDir);

            string scriptPath = Path.Combine(repo.DataDirectory, "updates", "apply-update.ps1");
            Directory.CreateDirectory(Path.GetDirectoryName(scriptPath)!);
            File.WriteAllText(scriptPath, script);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            });
            Application.Current.Shutdown();
        });
        installBtn.IsEnabled = lastVerification?.CanAutoInstall == true;

        manualBtn = Btn(T("Открыть официальный релиз в браузере", "Open official release in browser", "Բացել պաշտոնական թողարկումը բրաուզերում"), () =>
        {
            string url = lastUpdateCheck?.LatestRelease?.HtmlUrl ?? UpdateService.OfficialReleasesWebUrl;
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
        });

        var btnRow = Row();
        btnRow.Children.Add(checkBtn);
        btnRow.Children.Add(downloadBtn);
        btnRow.Children.Add(installBtn);
        btnRow.Children.Add(manualBtn);

        infoCard.Children.Add(btnRow);
        infoCard.Children.Add(statusLabel);
        if (lastUpdateCheck?.LatestRelease != null)
        {
            infoCard.Children.Add(Text(
                $"{T("Последний стабильный релиз", "Latest stable release", "Վերջին կայուն տարբերակ")}: {lastUpdateCheck.LatestRelease.TagName}   ·   " +
                $"{T("Обновление доступно", "Update available", "Հասանելի է թարմացում")}: {(lastUpdateCheck.UpdateAvailable ? T("Да", "Yes", "Այո") : T("Нет", "No", "Ոչ"))}   ·   " +
                $"{lastUpdateCheck.LatestRelease.WindowsAssetName} ({lastUpdateCheck.LatestRelease.WindowsAssetSize / 1048576.0:0.1} MiB)",
                13, lastUpdateCheck.UpdateAvailable ? green : ink, true));
            infoCard.Children.Add(notesBox);
        }
        infoCard.Children.Add(progressBar);
        infoCard.Children.Add(progressText);
        if (!string.IsNullOrEmpty(verifyText.Text)) infoCard.Children.Add(verifyText);
        infoCard.Children.Add(setupBox);

        body.Children.Add(Card(infoCard));

        body.Children.Add(Text(T("История обновлений и откатов", "Update & Rollback History", "Թարմացումների և հետվերադարձի պատմություն"), 16, ink, true));
        var history = repo.GetUpdateHistory();
        if (history.Count == 0)
        {
            body.Children.Add(Card(Text(T("Записи отсутствуют.", "No update history recorded.", "Գրառումներ չկան։"), 13, dim)));
        }
        else
        {
            foreach (var h in history)
            {
                body.Children.Add(Card(Text($"{h.CreatedAtUtc.ToLocalTime():g}   ·   {h.FromVersion} → {h.ToVersion}   [{h.Status}]   {h.Details ?? ""}", 12), 10));
            }
        }
    }

    string FormatUpdateMode(AutoUpdateMode mode)
    {
        return mode switch
        {
            AutoUpdateMode.ManualOnly => T("Только вручную", "Manual only", "Միայն ձեռքով"),
            AutoUpdateMode.CheckAndNotify => T("Проверять и уведомлять", "Check & notify", "Ստուգել և ծանուցել"),
            _ => T("Автоматически скачивать и проверять с GitHub", "Auto-fetch & verify from GitHub", "Ավտոմատ վերցնել և ստուգել GitHub-ից")
        };
    }
}
