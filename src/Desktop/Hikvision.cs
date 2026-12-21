using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using SmartVehicleAccess.Core.Hikvision;
using SmartVehicleAccess.Core.Models;

partial class Desktop
{
    void EditCameraDialog(CameraConfig? existing)
    {
        var cam = existing is null
            ? new CameraConfig()
            : new CameraConfig
            {
                Id = existing.Id,
                Name = existing.Name,
                Host = existing.Host,
                HttpsPort = existing.HttpsPort,
                Username = existing.Username,
                CheckpointName = existing.CheckpointName,
                DirectionMode = existing.DirectionMode,
                EntryDirectionTokens = existing.EntryDirectionTokens,
                ExitDirectionTokens = existing.ExitDirectionTokens,
                PinnedCertThumbprint = existing.PinnedCertThumbprint,
                Model = existing.Model,
                FirmwareVersion = existing.FirmwareVersion,
                SerialNumber = existing.SerialNumber,
                AppliedProfileId = existing.AppliedProfileId,
                AppliedDocRef = existing.AppliedDocRef,
                ConnectionStatus = existing.ConnectionStatus,
                LastConnectedAtUtc = existing.LastConnectedAtUtc,
                LastDisconnectedAtUtc = existing.LastDisconnectedAtUtc,
                LastError = existing.LastError,
                CreatedAtUtc = existing.CreatedAtUtc
            };

        var panel = new StackPanel { Margin = new Thickness(20) };
        var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var dialog = new Window
        {
            Title = pages[6][lang] + (existing != null ? " · " + existing.Name : ""),
            Owner = this,
            Icon = Icon,
            Content = scroll,
            Width = 560,
            Height = 760,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg
        };

        var idBox = new TextBox { Text = cam.Id, MaxLength = 64, Padding = new Thickness(7), Margin = new Thickness(4) };
        if (existing != null) idBox.IsReadOnly = true;

        var nameBox = new TextBox { Text = cam.Name, MaxLength = 80, Padding = new Thickness(7), Margin = new Thickness(4) };
        var checkpointBox = new TextBox { Text = cam.CheckpointName, MaxLength = 80, Padding = new Thickness(7), Margin = new Thickness(4) };
        var hostBox = new TextBox { Text = cam.Host, MaxLength = 128, Padding = new Thickness(7), Margin = new Thickness(4) };
        var portBox = new TextBox { Text = cam.HttpsPort.ToString(), MaxLength = 5, Padding = new Thickness(7), Margin = new Thickness(4) };
        var userBox = new TextBox { Text = cam.Username, MaxLength = 128, Padding = new Thickness(7), Margin = new Thickness(4) };
        var passBox = new PasswordBox { Padding = new Thickness(7), Margin = new Thickness(4) };
        bool hasSavedPwd = existing != null && credentialStore.HasCameraPassword(cam.Id);

        var dirCombo = new ComboBox
        {
            ItemsSource = new[]
            {
                T("Только въезд (Entry)", "Entry only", "Միայն մուտք"),
                T("Только выезд (Exit)", "Exit only", "Միայն ելք"),
                T("Двусторонняя (Bidirectional)", "Bidirectional", "Երկկողմանի")
            },
            SelectedIndex = (int)cam.DirectionMode,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var entryTokensBox = new TextBox { Text = cam.EntryDirectionTokens, Padding = new Thickness(7), Margin = new Thickness(4) };
        var exitTokensBox = new TextBox { Text = cam.ExitDirectionTokens, Padding = new Thickness(7), Margin = new Thickness(4) };
        var thumbBox = new TextBox { Text = cam.PinnedCertThumbprint ?? "", Padding = new Thickness(7), Margin = new Thickness(4) };

        var statusText = Text(cam.ConnectionStatus + (cam.LastConnectedAtUtc.HasValue ? $" · {cam.LastConnectedAtUtc.Value.ToLocalTime():g}" : ""), 13, dim);
        var modelText = Text(
            $"{T("Модель", "Model", "Մոդել")}: {cam.Model ?? "—"} · {T("Прошивка", "Firmware", "Firmware")}: {cam.FirmwareVersion ?? "—"}",
            12, dim);
        var profileText = Text(cam.AppliedDocRef ?? "", 12, dim);
        var unsupportedBox = new TextBlock { Foreground = amber, FontSize = 12, Margin = new Thickness(5), TextWrapping = TextWrapping.Wrap };
        string? lastObservedCertSha256 = null;

        var pinBtn = Btn(T("Доверять этому SHA-256 сертификату", "Pin observed cert SHA-256", "Վստահել այս SHA-256 վկայականին"), () =>
        {
            if (!string.IsNullOrEmpty(lastObservedCertSha256))
            {
                thumbBox.Text = lastObservedCertSha256;
            }
        });
        pinBtn.Visibility = Visibility.Collapsed;

        panel.Children.Add(Text(T("Идентификатор камеры", "Camera ID", "Տեսախցիկի նույնականացուցիչ")));
        panel.Children.Add(idBox);
        panel.Children.Add(Text(T("Название", "Camera name", "Անվանում")));
        panel.Children.Add(nameBox);
        panel.Children.Add(Text(T("КПП / Проезд парковки", "Parking checkpoint", "Պարկինգի անցակետ")));
        panel.Children.Add(checkpointBox);

        var netRow = new Grid();
        netRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        netRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var hostPanel = new StackPanel();
        hostPanel.Children.Add(Text(T("Адрес / IP камеры", "Camera address / IP", "Հասցե / IP")));
        hostPanel.Children.Add(hostBox);
        Grid.SetColumn(hostPanel, 0);
        var portPanel = new StackPanel();
        portPanel.Children.Add(Text(T("HTTPS порт", "HTTPS port", "HTTPS պորտ")));
        portPanel.Children.Add(portBox);
        Grid.SetColumn(portPanel, 1);
        netRow.Children.Add(hostPanel);
        netRow.Children.Add(portPanel);
        panel.Children.Add(netRow);

        panel.Children.Add(Text(T("Режим направления движения", "Traffic direction mode", "Երթևեկության ուղղության կարգավորում")));
        panel.Children.Add(dirCombo);
        panel.Children.Add(Text(T("Токены въезда (для двусторонней)", "Entry tokens (bidirectional)", "Մուտքի նշաններ (երկկողմանի)"), 12, dim));
        panel.Children.Add(entryTokensBox);
        panel.Children.Add(Text(T("Токены выезда (для двусторонней)", "Exit tokens (bidirectional)", "Ելքի նշաններ (երկկողմանի)"), 12, dim));
        panel.Children.Add(exitTokensBox);

        panel.Children.Add(Text(T("Пользователь", "Username", "Օգտանուն")));
        panel.Children.Add(userBox);
        panel.Children.Add(Text(
            hasSavedPwd
                ? T("Пароль подключения (сохранён в DPAPI — оставьте пустым чтобы не менять)", "Password (protected in Windows DPAPI — leave empty to keep existing)", "Գաղտնաբառ (պաշտպանված է DPAPI-ով — թողեք դատարկ՝ պահպանելու համար)")
                : T("Пароль подключения (защищается Windows DPAPI)", "Connection password (protected by Windows DPAPI)", "Կապի գաղտնաբառ (պաշտպանվում է DPAPI-ով)")));
        panel.Children.Add(passBox);

        panel.Children.Add(Text(T("SHA-256 отпечаток сертификата (необязательно для самоподписанного HTTPS)", "Pinned TLS cert SHA-256 (optional for trusted self-signed cert)", "Վկայականի SHA-256 մատնահետք (ըստ ցանկության)"), 12, dim));
        panel.Children.Add(thumbBox);

        bool TryPopulateFromInputs(out string? err)
        {
            err = null;
            if (string.IsNullOrWhiteSpace(idBox.Text)) { err = T("Укажите ID камеры.", "Camera ID is required.", "Մուտքագրեք տեսախցիկի ID-ն։"); return false; }
            if (string.IsNullOrWhiteSpace(nameBox.Text)) { err = T("Укажите название.", "Camera name is required.", "Մուտքագրեք անվանումը։"); return false; }
            if (string.IsNullOrWhiteSpace(hostBox.Text)) { err = T("Укажите IP или адрес.", "Host or IP is required.", "Մուտքագրեք հասցեն կամ IP-ն։"); return false; }
            if (!int.TryParse(portBox.Text.Trim(), out int port) || port < 1 || port > 65535)
            {
                err = T("Некорректный HTTPS порт (1..65535).", "Invalid HTTPS port (1..65535).", "Սխալ HTTPS պորտ (1..65535)։");
                return false;
            }
            cam.Id = idBox.Text.Trim();
            cam.Name = nameBox.Text.Trim();
            cam.CheckpointName = string.IsNullOrWhiteSpace(checkpointBox.Text) ? cam.Name : checkpointBox.Text.Trim();
            cam.Host = hostBox.Text.Trim();
            cam.HttpsPort = port;
            cam.DirectionMode = (CameraDirectionMode)Math.Clamp(dirCombo.SelectedIndex, 0, 2);
            cam.EntryDirectionTokens = entryTokensBox.Text.Trim();
            cam.ExitDirectionTokens = exitTokensBox.Text.Trim();
            cam.Username = userBox.Text.Trim();
            cam.PinnedCertThumbprint = string.IsNullOrWhiteSpace(thumbBox.Text) ? null : DefaultHikvisionHttpClientFactory.NormalizeThumbprint(thumbBox.Text);
            return true;
        }

        Button connectBtn = null!;
        connectBtn = Btn(T("Подключить", "Connect", "Միանալ"), async () =>
        {
            if (!TryPopulateFromInputs(out string? err)) { statusText.Text = err; statusText.Foreground = red; return; }
            if (string.IsNullOrWhiteSpace(cam.Username) || (passBox.Password.Length == 0 && !credentialStore.HasCameraPassword(cam.Id)))
            {
                statusText.Text = T("Введите логин и пароль.", "Enter username and password.", "Մուտքագրեք օգտանունը և գաղտնաբառը։");
                statusText.Foreground = red;
                return;
            }

            connectBtn.IsEnabled = false;
            statusText.Text = T("Подключение по HTTPS...", "Connecting over HTTPS...", "Միացում HTTPS-ով...");
            statusText.Foreground = dim;
            pinBtn.Visibility = Visibility.Collapsed;
            unsupportedBox.Text = "";

            string? pwdToUse = passBox.Password.Length > 0 ? passBox.Password : null;
            passBox.Clear();
            try
            {
                var res = await cameraService.ConnectCameraAsync(cam, pwdToUse, persistPasswordIfConnected: true);
                lastObservedCertSha256 = res.ObservedCertSha256;
                if (res.Success)
                {
                    hasSavedPwd = true;
                    statusText.Foreground = green;
                    statusText.Text = $"{T("Подключено", "Connected", "Միացված է")} · {res.ConnectedAtUtc?.ToLocalTime():g}";
                    modelText.Text = $"{T("Модель", "Model", "Մոդել")}: {res.Model ?? "—"} · {T("Прошивка", "Firmware", "Firmware")}: {res.FirmwareVersion ?? "—"} · SN: {res.SerialNumber ?? "—"}";
                    profileText.Text = $"Profile: {res.Profile?.ProfileId} — {res.Profile?.DocumentedSpecification}";
                    var notices = new List<string>();
                    if (res.Profile?.ListUnsupportedReason != null)
                        notices.Add($"[{res.Profile.ListUnsupportedReason.Operation}] {res.Profile.ListUnsupportedReason.Reason}\n{res.Profile.ListUnsupportedReason.RequiredDataToAddSupport}");
                    if (res.Profile?.AnprUnsupportedReason != null)
                        notices.Add($"[{res.Profile.AnprUnsupportedReason.Operation}] {res.Profile.AnprUnsupportedReason.Reason}\n{res.Profile.AnprUnsupportedReason.RequiredDataToAddSupport}");
                    unsupportedBox.Text = string.Join("\n\n", notices);
                    Draw();
                }
                else
                {
                    statusText.Foreground = red;
                    statusText.Text = res.Message;
                    if (!string.IsNullOrEmpty(res.ObservedCertSha256) && res.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
                    {
                        pinBtn.Visibility = Visibility.Visible;
                    }
                }
            }
            finally
            {
                connectBtn.IsEnabled = true;
            }
        });

        var actionsRow = Row();
        actionsRow.Children.Add(connectBtn);
        actionsRow.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () =>
        {
            if (!TryPopulateFromInputs(out string? err)) { MessageBox.Show(dialog, err); return; }
            string? pwd = passBox.Password.Length > 0 ? passBox.Password : null;
            passBox.Clear();
            cameraService.SaveCamera(cam, pwd);
            dialog.Close();
            Draw();
        }, true));

        if (existing != null)
        {
            actionsRow.Children.Add(Btn(T("Удалить", "Delete", "Ջնջել"), () =>
            {
                cameraService.DeleteCamera(cam.Id);
                dialog.Close();
                Draw();
            }));
        }

        panel.Children.Add(actionsRow);
        panel.Children.Add(pinBtn);
        panel.Children.Add(statusText);
        panel.Children.Add(modelText);
        panel.Children.Add(profileText);
        panel.Children.Add(unsupportedBox);

        dialog.ShowDialog();
    }

    void PlateWindow(CameraConfig initialCamera)
    {
        var cameras = repo.GetCameras();
        if (cameras.Count == 0)
        {
            Info(T("Сначала добавьте камеру.", "Add a camera first.", "Նախ ավելացրեք տեսախցիկ։"));
            return;
        }

        CameraConfig selectedCamera = cameras.FirstOrDefault(c => c.Id == initialCamera.Id) ?? cameras[0];

        var root = new StackPanel { Margin = new Thickness(20) };
        var window = new Window
        {
            Owner = this,
            Icon = Icon,
            Width = 760,
            Height = 620,
            Background = bg,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Title = pages[6][lang] + " · " + T("Номера автомобилей", "Vehicle Plates", "Մեքենաների համարանիշներ"),
            Content = root
        };

        var camSelector = new ComboBox
        {
            ItemsSource = cameras.Select(c => $"{c.Name} ({c.Host}:{c.HttpsPort})").ToArray(),
            SelectedIndex = Math.Max(0, cameras.FindIndex(c => c.Id == selectedCamera.Id)),
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };

        var input = new TextBox { MaxLength = 32, Padding = new Thickness(8), Margin = new Thickness(4), MinWidth = 240 };
        var addButton = Btn(T("Добавить", "Add", "Ավելացնել"), () => { }, true);
        var refreshButton = Btn(T("Считать с камеры", "Read camera list", "Կարդալ տեսախցիկից"), () => { });
        var status = Text("", 13);
        var detail = new TextBlock { Foreground = amber, FontSize = 12, Margin = new Thickness(5), TextWrapping = TextWrapping.Wrap };
        var listPanel = new StackPanel();
        var listScroll = new ScrollViewer { Content = listPanel, Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        Action renderList = () =>
        {
            listPanel.Children.Clear();
            var rows = repo.GetPlates(selectedCamera.Id);
            if (rows.Count == 0)
            {
                listPanel.Children.Add(Card(Text(T("Список пуст", "No plates for this camera", "Այս տեսախցիկի համար համարանիշներ չկան"), 13, dim)));
                return;
            }

            foreach (var rec in rows)
            {
                var row = new DockPanel();
                var (badgeText, badgeColor) = FormatPlateStatus(rec.SyncStatus);
                var statusBadge = Badge(badgeText, badgeColor);
                DockPanel.SetDock(statusBadge, Dock.Right);
                row.Children.Add(statusBadge);

                string confirmed = rec.LastConfirmedAtUtc.HasValue
                    ? rec.LastConfirmedAtUtc.Value.ToLocalTime().ToString("g")
                    : "—";
                string label = $"{rec.RawPlate}  [{rec.NormalizedPlate}]   ·   {T("Подтверждено", "Confirmed", "Հաստատված")}: {confirmed}";
                row.Children.Add(Text(label, 13, ink, true));
                if (!string.IsNullOrEmpty(rec.LastError))
                {
                    var stack = new StackPanel();
                    stack.Children.Add(row);
                    stack.Children.Add(Text(rec.LastError, 11, dim));
                    listPanel.Children.Add(Card(stack, 10));
                }
                else
                {
                    listPanel.Children.Add(Card(row, 10));
                }
            }
        };

        camSelector.SelectionChanged += (o, e) =>
        {
            if (camSelector.SelectedIndex >= 0 && camSelector.SelectedIndex < cameras.Count)
            {
                selectedCamera = cameras[camSelector.SelectedIndex];
                status.Text = "";
                detail.Text = "";
                renderList();
            }
        };

        addButton.Click += async (o, e) =>
        {
            addButton.IsEnabled = false;
            refreshButton.IsEnabled = false;
            status.Foreground = dim;
            status.Text = T("Проверка списка камеры и синхронизация...", "Reading camera allowlist and syncing...", "Տեսախցիկի ցուցակի ընթերցում և համաժամացում...");
            detail.Text = "";

            try
            {
                var outcome = await plateSyncService.AddAndSyncPlateAsync(selectedCamera.Id, input.Text);
                var (badgeText, badgeColor) = FormatPlateStatus(outcome.Status);
                status.Foreground = badgeColor;
                string ts = outcome.Record?.LastConfirmedAtUtc.HasValue == true
                    ? $" · {outcome.Record.LastConfirmedAtUtc.Value.ToLocalTime():g}"
                    : "";
                status.Text = $"{badgeText}{ts}  —  {outcome.Message}";

                if (outcome.Unsupported != null)
                {
                    detail.Text = $"{outcome.Unsupported.Reason}\n{outcome.Unsupported.RequiredDataToAddSupport}";
                }
                if (outcome.Success && (outcome.Status == PlateSyncStatus.AlreadyOnDevice || outcome.Status == PlateSyncStatus.AddedAndVerified || outcome.Status == PlateSyncStatus.LocalOnly))
                {
                    input.Clear();
                }
                renderList();
            }
            finally
            {
                addButton.IsEnabled = true;
                refreshButton.IsEnabled = true;
            }
        };

        refreshButton.Click += async (o, e) =>
        {
            addButton.IsEnabled = false;
            refreshButton.IsEnabled = false;
            status.Foreground = dim;
            status.Text = T("Чтение разрешённого списка с камеры...", "Reading paginated allowlist from camera...", "Կարդում է թույլատրված ցանկը տեսախցիկից...");
            detail.Text = "";
            try
            {
                var res = await plateSyncService.RefreshCameraAllowlistAsync(selectedCamera.Id);
                if (res.Success)
                {
                    status.Foreground = green;
                    status.Text = $"{T("Синхронизировано", "Synced", "Համաժամացված է")}: {res.Entries.Count} ({res.PagesRead} p.)";
                }
                else
                {
                    status.Foreground = red;
                    status.Text = res.ErrorMessage ?? "Sync failed";
                    if (res.Unsupported != null)
                    {
                        detail.Text = $"{res.Unsupported.Reason}\n{res.Unsupported.RequiredDataToAddSupport}";
                    }
                }
                renderList();
            }
            finally
            {
                addButton.IsEnabled = true;
                refreshButton.IsEnabled = true;
            }
        };

        root.Children.Add(Text(T("Камера", "Camera", "Տեսախցիկ")));
        root.Children.Add(camSelector);
        root.Children.Add(Text(T("Номер автомобиля (оригинал сохраняется, сравнение нормализовано)", "License plate (original preserved, normalized for match)", "Մեքենայի համարանիշ (բնօրինակը պահպանվում է, համեմատվում է նորմալացված)")));

        var inputRow = Row();
        inputRow.Children.Add(input);
        inputRow.Children.Add(addButton);
        inputRow.Children.Add(refreshButton);
        root.Children.Add(inputRow);
        root.Children.Add(status);
        root.Children.Add(detail);
        root.Children.Add(Text(T("Номера на выбранной камере", "Camera allowlist status", "Համարանիշները ընտրված տեսախցիկում"), 14, ink, true));
        root.Children.Add(Card(listScroll, 8));

        renderList();
        window.ShowDialog();
    }

    (string Label, System.Windows.Media.Brush Tone) FormatPlateStatus(PlateSyncStatus status)
    {
        return status switch
        {
            PlateSyncStatus.AlreadyOnDevice => (T("Уже есть в камере", "Already present in camera", "Արդեն առկա է տեսախցիկում"), green),
            PlateSyncStatus.AddedAndVerified => (T("Добавлен и подтверждён", "Added and verified", "Ավելացվել է և հաստատվել"), green),
            PlateSyncStatus.UnconfirmedAfterWrite => (T("Результат ещё не подтверждён", "Result not yet confirmed", "Արդյունքը դեռ հաստատված չէ"), amber),
            PlateSyncStatus.BlockedConflict => (T("Конфликт: запрещённый список", "Conflict: in blocklist", "Հակասություն՝ արգելված ցուցակում"), red),
            PlateSyncStatus.UnsupportedOrError => (T("Не поддерживается / Ошибка", "Unsupported / Error", "Չաջակցվող / Սխալ"), red),
            PlateSyncStatus.PendingWrite => (T("Отправка...", "Pending write", "Ուղարկվում է..."), amber),
            _ => (T("Только локально", "Local only", "Միայն տեղային"), dim)
        };
    }
}
