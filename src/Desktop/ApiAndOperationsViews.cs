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
using SmartVehicleAccess.Core.Services;

partial class Desktop
{
    string lastApiDiagEndpoint = "/api/v1/health";
    string lastApiDiagResult = "";
    int loopbackPortSetting = 5085;
    int reportDaysSetting = 1;
    string apiLogDirectionFilter = "ALL";
    bool apiLogErrorsOnly;

    void RenderApiIntegrationPage()
    {
        // 1. Outbound External API Configuration
        var outCfg = repo.GetOutboundApiConfig();
        var outPanel = new StackPanel();
        outPanel.Children.Add(Text(T("Исходящий API внешней системы авторизации (только HTTPS + DPAPI)", "Outbound External Authorization API (HTTPS + DPAPI)", "Արտաքին ավտորիզացման API (միայն HTTPS + DPAPI)"), 16, ink, true));

        var baseUrlBox = new TextBox { Text = outCfg.BaseUrl, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "https://auth.example.local:8443" };
        var syncPathBox = new TextBox { Text = outCfg.SyncPath, Padding = new Thickness(7), Margin = new Thickness(4) };
        var authModeCombo = new ComboBox
        {
            ItemsSource = new[] { "X-API-Key", "Bearer Token", "HMAC-SHA256 Signed" },
            SelectedIndex = (int)outCfg.AuthMode,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var headerBox = new TextBox { Text = outCfg.HeaderName, Padding = new Thickness(7), Margin = new Thickness(4) };
        var pinBox = new TextBox { Text = outCfg.PinnedCertThumbprint ?? "", Padding = new Thickness(7), Margin = new Thickness(4) };
        var pollBox = new TextBox { Text = outCfg.PollIntervalSeconds.ToString(), Padding = new Thickness(7), Margin = new Thickness(4) };
        var secretBox = new PasswordBox { Padding = new Thickness(7), Margin = new Thickness(4) };
        var enabledCheck = new CheckBox
        {
            Content = T("Включить фоновый опрос внешнего API", "Enable background polling", "Միացնել արտաքին API-ի ավտոմատ հարցումը"),
            IsChecked = outCfg.Enabled,
            Foreground = ink,
            Margin = new Thickness(5)
        };
        bool hasOutSecret = credentialStore.HasSecret("outbound:" + outCfg.Id);

        outPanel.Children.Add(Text(T("Base URL (только https://)", "Base URL (https:// only)", "Հիմնական URL (միայն https://)"), 12, dim));
        outPanel.Children.Add(baseUrlBox);

        var outGrid = new UniformGrid { Columns = 2 };
        var p1 = new StackPanel(); p1.Children.Add(Text(T("Путь синхронизации", "Sync path", "Հարցման ուղի"), 12, dim)); p1.Children.Add(syncPathBox);
        var p2 = new StackPanel(); p2.Children.Add(Text(T("Метод авторизации", "Auth mode", "Նույնականացման եղանակ"), 12, dim)); p2.Children.Add(authModeCombo);
        var p3 = new StackPanel(); p3.Children.Add(Text(T("Заголовок ключа", "API key header", "Բանալու վերնագիր"), 12, dim)); p3.Children.Add(headerBox);
        var p4 = new StackPanel(); p4.Children.Add(Text(T("Интервал опроса (сек)", "Poll interval (sec)", "Հարցման միջակայք (վրկ)"), 12, dim)); p4.Children.Add(pollBox);
        outGrid.Children.Add(p1); outGrid.Children.Add(p2); outGrid.Children.Add(p3); outGrid.Children.Add(p4);
        outPanel.Children.Add(outGrid);

        outPanel.Children.Add(Text(hasOutSecret
            ? T("Секрет / ключ (сохранён в DPAPI — оставьте пустым чтобы не менять)", "API secret / key (stored in DPAPI — leave empty to keep)", "Գաղտնի բանալի (պահպանված է DPAPI-ով)")
            : T("Секрет / ключ (защищается Windows DPAPI)", "API secret / key (protected by Windows DPAPI)", "Գաղտնի բանալի (պաշտպանվում է DPAPI-ով)"), 12, dim));
        outPanel.Children.Add(secretBox);
        outPanel.Children.Add(Text(T("SHA-256 отпечаток TLS-сертификата (необязательно)", "Pinned TLS SHA-256 thumbprint (optional)", "TLS վկայականի SHA-256 մատնահետք"), 12, dim));
        outPanel.Children.Add(pinBox);
        outPanel.Children.Add(enabledCheck);

        var outStatus = Text(
            $"{T("Статус", "Status", "Կարգավիճակ")}: {outCfg.LastStatus ?? T("Не синхронизировано", "Not synced yet", "Դեռ չի համաժամացվել")}   " +
            (outCfg.LastSyncAtUtc.HasValue ? $"({outCfg.LastSyncAtUtc.Value.ToLocalTime():g})" : "") +
            (!string.IsNullOrEmpty(outCfg.LastError) ? $" · {outCfg.LastError}" : ""),
            12,
            !string.IsNullOrEmpty(outCfg.LastError) ? red : dim);

        Button saveOutBtn = Btn(T("Сохранить API", "Save Outbound API", "Պահպանել API-ն"), () =>
        {
            if (!int.TryParse(pollBox.Text.Trim(), out int pollSec) || pollSec < 5 || pollSec > 3600)
            {
                Info(T("Интервал опроса: 5..3600 сек.", "Poll interval must be 5..3600.", "Միջակայքը՝ 5..3600 վրկ։"));
                return;
            }
            try
            {
                outCfg.BaseUrl = baseUrlBox.Text.Trim();
                outCfg.SyncPath = syncPathBox.Text.Trim();
                outCfg.AuthMode = (OutboundAuthMode)Math.Clamp(authModeCombo.SelectedIndex, 0, 2);
                outCfg.HeaderName = string.IsNullOrWhiteSpace(headerBox.Text) ? "X-API-Key" : headerBox.Text.Trim();
                outCfg.PinnedCertThumbprint = string.IsNullOrWhiteSpace(pinBox.Text) ? null : pinBox.Text.Trim();
                outCfg.PollIntervalSeconds = pollSec;
                outCfg.Enabled = enabledCheck.IsChecked == true;

                string? sec = secretBox.Password.Length > 0 ? secretBox.Password : null;
                secretBox.Clear();
                externalApiService.SaveConfig(outCfg, sec);
                ConfigureOutboundApiSyncTimer();
                Draw();
            }
            catch (Exception ex)
            {
                Info(ex.Message);
            }
        }, true);

        Button syncNowBtn = null!;
        syncNowBtn = Btn(T("Проверить и синхронизировать", "Test & Sync Now", "Ստուգել և համաժամացնել"), async () =>
        {
            syncNowBtn.IsEnabled = false;
            outStatus.Text = T("Выполнение HTTPS-запроса...", "Syncing over HTTPS...", "HTTPS հարցման կատարում...");
            outStatus.Foreground = dim;
            try
            {
                var res = await externalApiService.SyncNowAsync();
                outStatus.Foreground = res.Success ? green : red;
                outStatus.Text = res.Message + (res.ObservedCertSha256 != null ? $" · Cert SHA-256: {res.ObservedCertSha256}" : "");
                Draw();
            }
            finally
            {
                syncNowBtn.IsEnabled = true;
            }
        });

        var outActions = Row();
        outActions.Children.Add(saveOutBtn);
        outActions.Children.Add(syncNowBtn);
        outPanel.Children.Add(outActions);
        outPanel.Children.Add(outStatus);
        body.Children.Add(Card(outPanel));

        // 2. Inbound API Protection & API Clients
        var inPanel = new StackPanel();
        inPanel.Children.Add(Text(T("Входящие API-клиенты и защита (SHA-256 ключ + HMAC-SHA256 + защита от повторов + Rate Limit)", "Inbound API Clients & Security (SHA-256 Key + HMAC-SHA256 + Replay Nonce + Rate Limit)", "Մուտքային API հաճախորդներ և պաշտպանություն"), 16, ink, true));

        var newClientRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        var clientNameBox = new TextBox { Width = 170, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Название клиента", "Client name", "Հաճախորդի անվանում") };
        var roleCombo = new ComboBox
        {
            ItemsSource = new[] { "ReadOnly", "AnprBridge", "Integration (Full)" },
            SelectedIndex = 2,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var hmacChk = new CheckBox { Content = "HMAC-SHA256 + Nonce", IsChecked = true, Foreground = ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6) };
        var rateBox = new TextBox { Text = "120", Width = 65, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "Req/min" };
        var ipBox = new TextBox { Text = "127.0.0.1,::1", Width = 140, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "Allowed IPs (* = any)" };

        newClientRow.Children.Add(Text(T("Клиент:", "Client:", "Անուն:"), 12, dim));
        newClientRow.Children.Add(clientNameBox);
        newClientRow.Children.Add(roleCombo);
        newClientRow.Children.Add(hmacChk);
        newClientRow.Children.Add(Text("RPM:", 12, dim));
        newClientRow.Children.Add(rateBox);
        newClientRow.Children.Add(Text("IPs:", 12, dim));
        newClientRow.Children.Add(ipBox);
        newClientRow.Children.Add(Btn(T("+ Создать ключ API", "+ Generate API Client", "+ Ստեղծել API բանալի"), () =>
        {
            if (string.IsNullOrWhiteSpace(clientNameBox.Text))
            {
                Info(T("Введите название API-клиента.", "Enter client name.", "Մուտքագրեք հաճախորդի անվանումը։"));
                return;
            }
            int rpm = int.TryParse(rateBox.Text.Trim(), out int rVal) ? Math.Clamp(rVal, 1, 5000) : 120;
            var created = apiSecurityService.CreateApiClient(
                clientNameBox.Text.Trim(),
                (ApiRole)Math.Clamp(roleCombo.SelectedIndex, 0, 2),
                hmacChk.IsChecked == true,
                rpm,
                ipBox.Text.Trim());

            ShowOneTimeApiCredentialsDialog(created);
            Draw();
        }, true));

        inPanel.Children.Add(newClientRow);

        var clients = repo.GetApiClients();
        if (clients.Count == 0)
        {
            inPanel.Children.Add(Text(T("API-клиенты ещё не созданы. Создайте клиент, чтобы генерировать защищённые ключи.", "No API clients configured yet. Create a client to generate hashed API keys & DPAPI HMAC secrets.", "API հաճախորդներ դեռ ստեղծված չեն։"), 13, dim));
        }
        else
        {
            foreach (var c in clients)
            {
                var cRow = new DockPanel();
                var delBtn = Btn(T("Удалить", "Delete", "Ջնջել"), () => { apiSecurityService.DeleteClient(c.Id); Draw(); });
                DockPanel.SetDock(delBtn, Dock.Right);
                cRow.Children.Add(delBtn);

                if (c.Active)
                {
                    var revBtn = Btn(T("Отозвать", "Revoke", "Արգելափակել"), () => { apiSecurityService.RevokeClient(c.Id); Draw(); });
                    DockPanel.SetDock(revBtn, Dock.Right);
                    cRow.Children.Add(revBtn);
                }

                var badge = Badge(c.Active ? $"{c.Role} · {(c.RequireHmac ? "HMAC" : "KEY")}" : "REVOKED", c.Active ? green : red);
                DockPanel.SetDock(badge, Dock.Right);
                cRow.Children.Add(badge);

                string lastUse = c.LastUsedAtUtc.HasValue ? $"{c.LastUsedAtUtc.Value.ToLocalTime():g} (HTTP {c.LastStatusCode})" : T("Не использовался", "Unused", "Չի օգտագործվել");
                cRow.Children.Add(Text($"{c.Name}  [{c.KeyPrefix}]  ·  {c.RateLimitPerMinute}/min  ·  IP: {c.AllowedIps}  ·  {lastUse}", 12));
                inPanel.Children.Add(Card(cRow, 8));
            }
        }
        body.Children.Add(Card(inPanel));

        // 3. Opt-in Loopback API Listener (127.0.0.1 only) + Local Diagnostic Console
        var hostPanel = new StackPanel();
        hostPanel.Children.Add(Text(T("Локальный Loopback API-приёмник (только 127.0.0.1, без открытия портов Firewall)", "Local Loopback API Host (127.0.0.1 only, no firewall changes)", "Տեղային Loopback API ընդունիչ (միայն 127.0.0.1)"), 16, ink, true));

        var loopRow = new WrapPanel();
        var portBox = new TextBox { Text = loopbackPortSetting.ToString(), Width = 80, Padding = new Thickness(7), Margin = new Thickness(4), IsEnabled = !loopbackServer.IsRunning };
        var toggleLoop = Btn(
            loopbackServer.IsRunning ? T("Остановить 127.0.0.1", "Stop 127.0.0.1", "Կանգնեցնել 127.0.0.1") : T("Запустить 127.0.0.1", "Start 127.0.0.1", "Միացնել 127.0.0.1"),
            () =>
            {
                try
                {
                    if (loopbackServer.IsRunning)
                    {
                        loopbackServer.Stop();
                    }
                    else
                    {
                        if (!int.TryParse(portBox.Text.Trim(), out int p) || p < 1024 || p > 65535)
                        {
                            Info("Port must be 1024..65535");
                            return;
                        }
                        loopbackPortSetting = p;
                        loopbackServer.Start(p);
                    }
                    Draw();
                }
                catch (Exception ex)
                {
                    Info(ex.Message);
                }
            },
            !loopbackServer.IsRunning);

        loopRow.Children.Add(Text("http://127.0.0.1:", 13, dim));
        loopRow.Children.Add(portBox);
        loopRow.Children.Add(toggleLoop);
        loopRow.Children.Add(Badge(loopbackServer.IsRunning ? $"ACTIVE :{loopbackServer.Port}" : "STOPPED", loopbackServer.IsRunning ? green : dim));
        hostPanel.Children.Add(loopRow);

        hostPanel.Children.Add(Text(
            "Endpoints:  GET /api/v1/health  |  GET /api/v1/dashboard  |  GET /api/v1/access/requests  |  GET /api/v1/violations  |  POST /api/v1/access/request  |  POST /api/v1/doors/events  |  POST /api/v1/anpr/events",
            12, dim));

        // Built-in In-Process API Diagnostic Tester
        var endpoints = new[]
        {
            "/api/v1/health",
            "/api/v1/dashboard",
            "/api/v1/access/requests",
            "/api/v1/violations",
            "/api/v1/access/request",
            "/api/v1/doors/events",
            "/api/v1/anpr/events"
        };
        var epCombo = new ComboBox
        {
            ItemsSource = endpoints,
            SelectedIndex = Math.Max(0, Array.IndexOf(endpoints, lastApiDiagEndpoint)),
            Margin = new Thickness(4),
            Padding = new Thickness(7),
            MinWidth = 220
        };
        var testKeyBox = new PasswordBox { Width = 220, Padding = new Thickness(7), Margin = new Thickness(4) };
        var testPayloadBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 82,
            Margin = new Thickness(4),
            Padding = new Thickness(7),
            Text = BuildSamplePayload(lastApiDiagEndpoint)
        };
        epCombo.SelectionChanged += (o, e) =>
        {
            if (epCombo.SelectedIndex >= 0)
            {
                lastApiDiagEndpoint = endpoints[epCombo.SelectedIndex];
                testPayloadBox.Text = BuildSamplePayload(lastApiDiagEndpoint);
            }
        };

        var diagOut = new TextBox
        {
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 90,
            MaxHeight = 200,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(4),
            Padding = new Thickness(7),
            Text = lastApiDiagResult
        };

        var testRow = new WrapPanel();
        testRow.Children.Add(epCombo);
        testRow.Children.Add(Text("X-API-Key:", 12, dim));
        testRow.Children.Add(testKeyBox);
        testRow.Children.Add(Btn(T("Выполнить тест API", "Run API Test", "Կատարել API թեստ"), () =>
        {
            string ep = endpoints[Math.Max(0, epCombo.SelectedIndex)];
            string method = ep.Contains("/access/request/") || ep == "/api/v1/access/request" || ep == "/api/v1/doors/events" || ep == "/api/v1/anpr/events"
                ? "POST" : "GET";
            byte[] reqBytes = method == "POST" ? Encoding.UTF8.GetBytes(testPayloadBox.Text) : Array.Empty<byte>();
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            string suppliedKey = testKeyBox.Password.Trim();
            if (!string.IsNullOrEmpty(suppliedKey))
            {
                headers["X-API-Key"] = suppliedKey;
                string keyHash = ApiSecurityService.HashSha256Hex(suppliedKey);
                var matchedClient = repo.FindApiClientByKeyHash(keyHash);
                if (matchedClient != null && matchedClient.RequireHmac)
                {
                    string? secret = credentialStore.GetSecret("api-hmac:" + matchedClient.Id);
                    if (!string.IsNullOrEmpty(secret))
                    {
                        string ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
                        string nonce = Guid.NewGuid().ToString("N");
                        headers["X-SVA-Timestamp"] = ts;
                        headers["X-SVA-Nonce"] = nonce;
                        headers["X-SVA-Signature"] = ApiSecurityService.ComputeHmacSignatureHex(secret, method, ep, ts, nonce, reqBytes);
                    }
                }
            }

            var res = apiGateway.Handle(method, ep, headers, reqBytes, "127.0.0.1");
            lastApiDiagEndpoint = ep;
            lastApiDiagResult = $"HTTP {res.StatusCode} · {res.LatencyMs} ms\n{res.JsonBody}";
            Draw();
        }, true));

        hostPanel.Children.Add(Text(T("Консоль локального тестирования API (с автоматической подписью HMAC при вводе ключа)", "Local API Test Console (auto-signs HMAC when valid key supplied)", "API տեղային թեստավորման վահանակ"), 13, ink, true));
        hostPanel.Children.Add(Text("Headers: X-API-Key  ·  X-SVA-Timestamp (Unix sec, 300s window)  ·  X-SVA-Nonce  ·  X-SVA-Signature = HMAC_SHA256(secret, METHOD\\nPATH\\nTS\\nNONCE\\nSHA256_BODY)", 11, dim));
        hostPanel.Children.Add(testRow);
        hostPanel.Children.Add(testPayloadBox);
        if (!string.IsNullOrEmpty(lastApiDiagResult)) hostPanel.Children.Add(diagOut);
        body.Children.Add(Card(hostPanel));

        // 4. API Request & Error History
        body.Children.Add(Text(T("История API-запросов и ошибок", "API Request & Error History", "API հարցումների և սխալների պատմություն"), 16, ink, true));
        var logFilterRow = Row();
        logFilterRow.Children.Add(Btn(T("Все", "All", "Բոլորը"), () => { apiLogDirectionFilter = "ALL"; Draw(); }, apiLogDirectionFilter == "ALL"));
        logFilterRow.Children.Add(Btn("INBOUND", () => { apiLogDirectionFilter = "INBOUND"; Draw(); }, apiLogDirectionFilter == "INBOUND"));
        logFilterRow.Children.Add(Btn("OUTBOUND", () => { apiLogDirectionFilter = "OUTBOUND"; Draw(); }, apiLogDirectionFilter == "OUTBOUND"));
        logFilterRow.Children.Add(Btn(T("Только ошибки", "Errors only", "Միայն սխալները"), () => { apiLogErrorsOnly = !apiLogErrorsOnly; Draw(); }, apiLogErrorsOnly));
        logFilterRow.Children.Add(Btn(T("Обновить", "Refresh", "Թարմացնել"), Draw));
        body.Children.Add(logFilterRow);

        var logs = repo.GetApiRequestLogs(errorsOnly: apiLogErrorsOnly, direction: apiLogDirectionFilter, limit: 60);
        if (logs.Count == 0)
        {
            body.Children.Add(Card(Text(T("Запросы API ещё не поступали.", "No API requests logged yet.", "API հարցումներ դեռ չկան։"), 13, dim)));
        }
        else
        {
            foreach (var l in logs)
            {
                var rRow = new DockPanel();
                var stBadge = Badge($"HTTP {l.StatusCode}", l.Ok ? green : red);
                DockPanel.SetDock(stBadge, Dock.Right);
                rRow.Children.Add(stBadge);
                rRow.Children.Add(Text($"{l.CreatedAtUtc.ToLocalTime():g}  ·  [{l.Direction}] {l.Method} {l.Path}  ({l.LatencyMs} ms)  ·  {l.ErrorMessage ?? l.Summary ?? ""}", 12));
                body.Children.Add(Card(rRow, 8));
            }
        }
    }

    void ShowOneTimeApiCredentialsDialog(CreatedApiCredentials created)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(Text(T("Сохраните ключ и HMAC-секрет сейчас! Они больше не будут показаны в открытом виде.", "Copy these credentials now! They will never be displayed in plaintext again.", "Պահպանեք բանալին և HMAC գաղտնիքը հիմա։ Դրանք այլևս չեն ցուցադրվի բաց տեքստով։"), 14, amber, true));
        panel.Children.Add(Text("X-API-Key:", 12, dim));
        panel.Children.Add(new TextBox { Text = created.PlainApiKey, IsReadOnly = true, Padding = new Thickness(8), Margin = new Thickness(4) });
        panel.Children.Add(Text("HMAC-SHA256 Secret (DPAPI protected):", 12, dim));
        panel.Children.Add(new TextBox { Text = created.PlainHmacSecret, IsReadOnly = true, Padding = new Thickness(8), Margin = new Thickness(4) });
        var dlg = new Window
        {
            Owner = this,
            Icon = Icon,
            Title = "API Credentials · " + created.Client.Name,
            Width = 560,
            Height = 310,
            Background = bg,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };
        panel.Children.Add(Btn(T("Закрыть", "Close", "Փակել"), () => dlg.Close(), true));
        dlg.ShowDialog();
    }

    static string BuildSamplePayload(string endpoint)
    {
        string now = DateTime.UtcNow.ToString("O");
        return endpoint switch
        {
            "/api/v1/access/request" => $"{{\n  \"requestId\": \"req-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\",\n  \"licensePlate\": \"35 AA 777\",\n  \"doorId\": \"Main Gate\",\n  \"command\": \"OPEN\",\n  \"timestamp\": \"{now}\",\n  \"windowSeconds\": 60\n}}",
            "/api/v1/doors/events" => $"{{\n  \"doorId\": \"Main Gate\",\n  \"kind\": \"OPENED\",\n  \"timestamp\": \"{now}\"\n}}",
            "/api/v1/anpr/events" => $"{{\n  \"eventId\": \"evt-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\",\n  \"cameraId\": \"cam-1\",\n  \"licensePlate\": \"35 AA 777\",\n  \"direction\": \"forward\",\n  \"confidence\": 0.96,\n  \"capturedAt\": \"{now}\"\n}}",
            _ => ""
        };
    }

    void RenderAccessRequestsPage()
    {
        var manualPanel = new StackPanel();
        manualPanel.Children.Add(Text(T("Создать запрос доступа вручную (сценарий шлагбаума)", "Create Manual Access Request", "Ստեղծել մուտքի հարցում ձեռքով"), 15, ink, true));
        var manualRow = new WrapPanel();
        var plateInput = new TextBox { Width = 140, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Номер ТС", "License plate", "Համարանիշ") };
        var doorNames = repo.GetDoors().Select(d => d.CheckpointName).Concat(repo.GetCameras().Select(c => c.CheckpointName))
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty("Main Gate").ToArray();
        var cpCombo = new ComboBox { ItemsSource = doorNames, IsEditable = true, Text = doorNames[0], Padding = new Thickness(7), Margin = new Thickness(4), MinWidth = 150 };
        var winInput = new TextBox { Text = "60", Width = 65, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = "Window sec" };
        manualRow.Children.Add(Text(T("Номер:", "Plate:", "Համար:"), 12, dim));
        manualRow.Children.Add(plateInput);
        manualRow.Children.Add(Text(T("КПП / Дверь:", "Checkpoint:", "Անցակետ:"), 12, dim));
        manualRow.Children.Add(cpCombo);
        manualRow.Children.Add(Text(T("Окно (с):", "Window (s):", "Պատուհան (վ):"), 12, dim));
        manualRow.Children.Add(winInput);
        manualRow.Children.Add(Btn(T("+ Создать запрос", "+ Submit Request", "+ Ստեղծել հարցում"), () =>
        {
            int wSec = int.TryParse(winInput.Text.Trim(), out int wi) ? Math.Clamp(wi, 5, 3600) : 60;
            string reqId = $"desk-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
            var outcome = correlationService.SubmitAccessRequest(reqId, plateInput.Text, cpCombo.Text, "OPEN", DateTime.UtcNow, wSec, Environment.UserName, "DESKTOP_OPERATOR");
            if (!outcome.Accepted)
            {
                Info(outcome.Message);
                return;
            }
            plateInput.Clear();
            Draw();
        }, true));
        manualPanel.Children.Add(manualRow);
        body.Children.Add(Card(manualPanel, 10));

        var filterRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        var queryBox = new TextBox { Width = 200, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Номер / ID / КПП", "Plate / ID / Checkpoint", "Համար / ID / Անցակետ") };
        var statusCombo = new ComboBox
        {
            ItemsSource = new[] { "ALL", "COMMAND_SENT", "DOOR_OPENED", "ACCESS_GRANTED", "PLATE_MISMATCH", "MULTIPLE_VEHICLES", "DOOR_TIMEOUT", "NO_VEHICLE", "SESSION_EXPIRED" },
            SelectedIndex = 0,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var resultsPanel = new StackPanel();

        Action refreshReqs = () =>
        {
            resultsPanel.Children.Clear();
            string? st = statusCombo.SelectedIndex > 0 ? (string)statusCombo.SelectedItem : null;
            var rows = repo.GetAccessRequests(st, queryBox.Text, 200);
            if (rows.Count == 0)
            {
                resultsPanel.Children.Add(Card(Text(T("Запросы доступа не найдены.", "No access requests recorded.", "Մուտքի հարցումներ չկան։"), 14, dim)));
                return;
            }
            foreach (var r in rows)
            {
                var row = new DockPanel();
                Brush tone = r.Status == "ACCESS_GRANTED" ? green
                    : (r.Status == "COMMAND_SENT" || r.Status == "DOOR_OPENED") ? blue
                    : (r.Status == "PLATE_MISMATCH" || r.Status == "MULTIPLE_VEHICLES" || r.Status == "DOOR_TIMEOUT" || r.Status == "DEVICE_OFFLINE") ? red
                    : amber;
                var badge = Badge(r.Status, tone);
                DockPanel.SetDock(badge, Dock.Right);
                row.Children.Add(badge);

                var stack = new StackPanel();
                stack.Children.Add(Text($"{r.LicensePlate}  [{r.NormalizedPlate}]   ·   {r.CheckpointName}   ·   ID: {r.Id}", 14, ink, true));
                stack.Children.Add(Text(
                    $"{T("Источник", "Source", "Աղբյուր")}: {r.Source}  |  {T("Запрос", "Requested", "Հարցում")}: {r.RequestedAtUtc.ToLocalTime():g}  |  " +
                    $"{T("Истекает", "Expires", "Սպառվում է")}: {r.ExpiresAtUtc.ToLocalTime():g}  |  {T("ТС", "Vehicles", "Մեքենաներ")}: {r.VehicleCount}",
                    12, dim));
                row.Children.Add(stack);
                resultsPanel.Children.Add(Card(row, 10));
            }
        };

        filterRow.Children.Add(queryBox);
        filterRow.Children.Add(statusCombo);
        filterRow.Children.Add(Btn(T("Обновить", "Refresh", "Թարմացնել"), refreshReqs, true));
        filterRow.Children.Add(Btn(T("Закрыть истёкшие", "Expire stale windows", "Փակել սպառվածները"), () =>
        {
            int n = correlationService.ExpireStaleRequests();
            Info(T($"Закрыто сессий: {n}", $"Expired sessions: {n}", $"Փակված սեսիաներ՝ {n}"));
            refreshReqs();
        }));
        filterRow.Children.Add(Btn(T("Экспорт CSV", "Export CSV", "Արտահանել CSV"), () =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "access-requests.csv" };
            if (dlg.ShowDialog() != true) return;
            var rows = repo.GetAccessRequests(limit: 1000);
            var sb = new StringBuilder();
            sb.AppendLine("Id,LicensePlate,NormalizedPlate,CheckpointName,DoorId,Command,Source,Status,RequestedAtUtc,ExpiresAtUtc,OpenedAtUtc,ClosedAtUtc,VehicleCount");
            foreach (var r in rows)
            {
                sb.AppendLine($"\"{r.Id}\",\"{r.LicensePlate}\",\"{r.NormalizedPlate}\",\"{r.CheckpointName}\",\"{r.DoorId}\",\"{r.Command}\",\"{r.Source}\",\"{r.Status}\",\"{r.RequestedAtUtc:O}\",\"{r.ExpiresAtUtc:O}\",\"{r.OpenedAtUtc:O}\",\"{r.ClosedAtUtc:O}\",{r.VehicleCount}");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Info(T("CSV экспортирован.", "CSV exported.", "CSV-ն արտահանվեց։"));
        }));
        body.Children.Add(Card(filterRow, 10));
        body.Children.Add(resultsPanel);
        refreshReqs();
    }

    void RenderViolationsPage()
    {
        var filterRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 8) };
        var queryBox = new TextBox { Width = 190, Padding = new Thickness(7), Margin = new Thickness(4) };
        var kindCombo = new ComboBox
        {
            ItemsSource = new[] { "ALL", "WRONG_PLATE", "UNAUTHORIZED_VEHICLE", "MULTIPLE_VEHICLES", "UNREADABLE_PLATE", "DOOR_TIMEOUT", "DEVICE_FAILURE", "UNCERTAIN_CORRELATION" },
            SelectedIndex = 0,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var revCombo = new ComboBox
        {
            ItemsSource = new[] { "ALL", "OPEN", "IN_REVIEW", "RESOLVED", "DISMISSED" },
            SelectedIndex = 0,
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var listPanel = new StackPanel();

        Action refreshViols = null!;
        refreshViols = () =>
        {
            listPanel.Children.Clear();
            string? k = kindCombo.SelectedIndex > 0 ? (string)kindCombo.SelectedItem : null;
            string? rs = revCombo.SelectedIndex > 0 ? (string)revCombo.SelectedItem : null;
            var rows = repo.GetViolations(k, rs, queryBox.Text, 300);
            if (rows.Count == 0)
            {
                listPanel.Children.Add(Card(Text(T("Нарушений не обнаружено.", "No violations found.", "Խախտումներ չեն գտնվել։"), 14, dim)));
                return;
            }
            foreach (var v in rows)
            {
                var row = new DockPanel();
                var reviewBtn = Btn(T("Проверить", "Review", "Ստուգել"), () => ReviewViolationDialog(v, refreshViols));
                DockPanel.SetDock(reviewBtn, Dock.Right);
                row.Children.Add(reviewBtn);

                var revBadge = Badge(v.ReviewStatus, v.ReviewStatus == "RESOLVED" || v.ReviewStatus == "DISMISSED" ? green : amber);
                DockPanel.SetDock(revBadge, Dock.Right);
                row.Children.Add(revBadge);

                Brush sevTone = v.Severity == "CRITICAL" || v.Severity == "HIGH" ? red : v.Severity == "MEDIUM" ? amber : dim;
                var sevBadge = Badge(v.Severity, sevTone);
                DockPanel.SetDock(sevBadge, Dock.Right);
                row.Children.Add(sevBadge);

                var stack = new StackPanel();
                stack.Children.Add(Text($"[{v.Kind}]  ·  {v.CheckpointName}  ·  {T("Ожидался", "Expected", "Ակնկալվող")}: {v.ExpectedPlate ?? "—"}  |  {T("Факт", "Actual", "Փաստացի")}: {v.ActualPlate ?? "—"}", 13, ink, true));
                stack.Children.Add(Text($"{v.CreatedAtUtc.ToLocalTime():g}  ·  {v.Details ?? ""}" + (!string.IsNullOrEmpty(v.AdminComment) ? $"  ·  [{v.AdminComment}]" : ""), 12, dim));
                row.Children.Add(stack);
                listPanel.Children.Add(Card(row, 10));
            }
        };

        filterRow.Children.Add(queryBox);
        filterRow.Children.Add(kindCombo);
        filterRow.Children.Add(revCombo);
        filterRow.Children.Add(Btn(T("Фильтр", "Apply", "Ֆիլտրել"), refreshViols, true));
        filterRow.Children.Add(Btn(T("Экспорт CSV", "Export CSV", "Արտահանել CSV"), () =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "violations-export.csv" };
            if (dlg.ShowDialog() != true) return;
            var rows = repo.GetViolations(limit: 1000);
            var sb = new StringBuilder();
            sb.AppendLine("Id,CreatedAtUtc,Kind,Severity,ReviewStatus,Checkpoint,ExpectedPlate,ActualPlate,Details,AdminComment");
            foreach (var v in rows)
            {
                sb.AppendLine($"\"{v.Id}\",\"{v.CreatedAtUtc:O}\",\"{v.Kind}\",\"{v.Severity}\",\"{v.ReviewStatus}\",\"{v.CheckpointName}\",\"{v.ExpectedPlate}\",\"{v.ActualPlate}\",\"{v.Details?.Replace("\"", "\"\"")}\",\"{v.AdminComment?.Replace("\"", "\"\"")}\"");
            }
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Info(T("CSV экспортирован.", "CSV exported.", "CSV-ն արտահանվեց։"));
        }));

        body.Children.Add(Card(filterRow, 10));
        body.Children.Add(listPanel);
        refreshViols();
    }

    void ReviewViolationDialog(ViolationRecord v, Action onSaved)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var statuses = new[] { "OPEN", "IN_REVIEW", "RESOLVED", "DISMISSED" };
        var sevs = new[] { "LOW", "MEDIUM", "HIGH", "CRITICAL" };
        var stCombo = new ComboBox { ItemsSource = statuses, SelectedIndex = Math.Max(0, Array.IndexOf(statuses, v.ReviewStatus)), Margin = new Thickness(4), Padding = new Thickness(7) };
        var svCombo = new ComboBox { ItemsSource = sevs, SelectedIndex = Math.Max(0, Array.IndexOf(sevs, v.Severity)), Margin = new Thickness(4), Padding = new Thickness(7) };
        var commentBox = new TextBox { Text = v.AdminComment ?? "", AcceptsReturn = true, MinHeight = 90, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4), Padding = new Thickness(7) };

        panel.Children.Add(Text($"{v.Kind} · {v.CheckpointName}", 16, ink, true));
        panel.Children.Add(Text($"{T("Ожидался", "Expected", "Ակնկալվող")}: {v.ExpectedPlate ?? "—"}   |   {T("Фактический", "Actual", "Փաստացի")}: {v.ActualPlate ?? "—"}", 13, dim));
        panel.Children.Add(Text(v.Details ?? "", 12, dim));
        panel.Children.Add(Text(T("Статус проверки", "Review status", "Ստուգման կարգավիճակ"), 12, dim));
        panel.Children.Add(stCombo);
        panel.Children.Add(Text(T("Критичность", "Severity", "Ծանրություն"), 12, dim));
        panel.Children.Add(svCombo);
        panel.Children.Add(Text(T("Комментарий администратора", "Administrator comment", "Ադմինիստրատորի մեկնաբանություն"), 12, dim));
        panel.Children.Add(commentBox);

        var dlg = new Window { Owner = this, Icon = Icon, Title = "Violation Review", Width = 520, Height = 460, Background = bg, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
        panel.Children.Add(Btn(T("Сохранить решение", "Save Review", "Պահպանել"), () =>
        {
            v.ReviewStatus = statuses[Math.Max(0, stCombo.SelectedIndex)];
            v.Severity = sevs[Math.Max(0, svCombo.SelectedIndex)];
            v.AdminComment = commentBox.Text.Trim();
            v.ReviewedAtUtc = DateTime.UtcNow;
            repo.UpsertViolation(v);
            repo.AddAuditLog("VIOLATION_REVIEWED", v.Id, $"Status={v.ReviewStatus}; Severity={v.Severity}");
            dlg.Close();
            onSaved();
        }, true));
        dlg.ShowDialog();
    }

    void RenderNotificationsPage()
    {
        var openViolations = repo.GetViolations(reviewStatus: "OPEN", limit: 30);
        var activeOutages = repo.GetOutages(limit: 30).Where(o => o.EndedAtUtc is null).ToList();
        var apiErrors = repo.GetApiRequestLogs(errorsOnly: true, limit: 20);

        if (lastUpdateCheck?.UpdateAvailable == true && lastUpdateCheck.LatestRelease != null)
        {
            var r = new DockPanel();
            var b = Btn(pages[17][lang], () => Go(17), true);
            DockPanel.SetDock(b, Dock.Right);
            r.Children.Add(b);
            r.Children.Add(Text($"[UPDATE] {lastUpdateCheck.LatestRelease.TagName} — {lastUpdateCheck.Message}", 13, green, true));
            body.Children.Add(Card(r, 10));
        }

        foreach (var o in activeOutages)
        {
            var r = new DockPanel();
            var b = Btn(pages[1][lang], () => Go(1));
            DockPanel.SetDock(b, Dock.Right);
            r.Children.Add(b);
            r.Children.Add(Text($"[CAMERA OUTAGE] {o.CameraName} · {o.StartedAtUtc.ToLocalTime():g} · {o.Reason}", 13, red, true));
            body.Children.Add(Card(r, 10));
        }

        foreach (var v in openViolations)
        {
            var r = new DockPanel();
            var b = Btn(pages[4][lang], () => Go(4));
            DockPanel.SetDock(b, Dock.Right);
            r.Children.Add(b);
            r.Children.Add(Text($"[{v.Severity} VIOLATION] {v.Kind} @ {v.CheckpointName} · {v.CreatedAtUtc.ToLocalTime():g} · {v.Details}", 13, amber, true));
            body.Children.Add(Card(r, 10));
        }

        foreach (var e in apiErrors)
        {
            var r = new DockPanel();
            var b = Btn(pages[10][lang], () => Go(10));
            DockPanel.SetDock(b, Dock.Right);
            r.Children.Add(b);
            r.Children.Add(Text($"[API HTTP {e.StatusCode}] {e.Method} {e.Path} · {e.CreatedAtUtc.ToLocalTime():g} · {e.ErrorMessage}", 12, red));
            body.Children.Add(Card(r, 10));
        }

        if (activeOutages.Count == 0 && openViolations.Count == 0 && apiErrors.Count == 0 && lastUpdateCheck?.UpdateAvailable != true)
        {
            body.Children.Add(Card(Text(T("Активных уведомлений нет.", "No active alerts or notifications.", "Ակտիվ ծանուցումներ չկան։"), 14, dim)));
        }
    }

    void RenderReportsPage()
    {
        var periodRow = Row();
        periodRow.Children.Add(Btn(T("За день (1д)", "Daily (1d)", "Օրական (1օր)"), () => { reportDaysSetting = 1; Draw(); }, reportDaysSetting == 1));
        periodRow.Children.Add(Btn(T("За неделю (7д)", "Weekly (7d)", "Շաբաթական (7օր)"), () => { reportDaysSetting = 7; Draw(); }, reportDaysSetting == 7));
        periodRow.Children.Add(Btn(T("За месяц (30д)", "Monthly (30d)", "Ամսական (30օր)"), () => { reportDaysSetting = 30; Draw(); }, reportDaysSetting == 30));

        DateTime fromUtc = DateTime.UtcNow.AddDays(-reportDaysSetting);
        var passages = repo.GetPassages(fromUtc: fromUtc, limit: 2000);
        var requests = repo.GetAccessRequests(limit: 2000).Where(r => r.RequestedAtUtc >= fromUtc).ToList();
        var violations = repo.GetViolations(limit: 2000).Where(v => v.CreatedAtUtc >= fromUtc).ToList();
        var cameras = repo.GetCameras();
        var outages = repo.GetOutages(limit: 500).Where(o => o.StartedAtUtc >= fromUtc).ToList();

        periodRow.Children.Add(Btn(T("Экспорт CSV", "Export CSV", "Արտահանել CSV"), () =>
        {
            var dlg = new SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = $"report-{reportDaysSetting}d.csv" };
            if (dlg.ShowDialog() != true) return;
            var sb = new StringBuilder();
            sb.AppendLine("Metric,Value");
            sb.AppendLine($"PeriodDays,{reportDaysSetting}");
            sb.AppendLine($"Passages,{passages.Count}");
            sb.AppendLine($"Entries,{passages.Count(p => p.ResolvedDirection == TrafficDirection.Entry)}");
            sb.AppendLine($"Exits,{passages.Count(p => p.ResolvedDirection == TrafficDirection.Exit)}");
            sb.AppendLine($"Uncertain,{passages.Count(p => p.ResolvedDirection == TrafficDirection.Uncertain)}");
            sb.AppendLine($"AccessRequests,{requests.Count}");
            sb.AppendLine($"AccessGranted,{requests.Count(r => r.Status == "ACCESS_GRANTED")}");
            sb.AppendLine($"Violations,{violations.Count}");
            sb.AppendLine($"Outages,{outages.Count}");
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            Info(T("Отчёт CSV сохранён.", "Report CSV saved.", "Հաշվետվությունը պահպանվեց։"));
        }));
        body.Children.Add(Card(periodRow, 10));

        var grid = new UniformGrid { Columns = 4 };
        grid.Children.Add(Card(Text($"{T("Проезды", "Passages", "Անցումներ")}: {passages.Count}", 16, ink, true)));
        grid.Children.Add(Card(Text($"{T("Въезды / Выезды", "Entries / Exits", "Մուտք / Ելք")}: {passages.Count(p => p.ResolvedDirection == TrafficDirection.Entry)} / {passages.Count(p => p.ResolvedDirection == TrafficDirection.Exit)}", 16, green, true)));
        grid.Children.Add(Card(Text($"{T("Запросы / Разрешено", "Requests / Granted", "Հարցումներ / Թույլատրված")}: {requests.Count} / {requests.Count(r => r.Status == "ACCESS_GRANTED")}", 16, blue, true)));
        grid.Children.Add(Card(Text($"{T("Нарушения / Обрывы", "Violations / Outages", "Խախտումներ / Ընդհատումներ")}: {violations.Count} / {outages.Count}", 16, red, true)));
        body.Children.Add(grid);

        body.Children.Add(Text(T("Нарушения по типам", "Violations by Kind", "Խախտումներ ըստ տեսակի"), 15, ink, true));
        if (violations.Count == 0)
        {
            body.Children.Add(Card(Text(T("За выбранный период нарушений нет.", "No violations in period.", "Այս ժամանակահատվածում խախտումներ չկան։"), 13, dim)));
        }
        else
        {
            foreach (var grp in violations.GroupBy(v => v.Kind))
            {
                body.Children.Add(Card(Text($"{grp.Key}: {grp.Count()}", 13, ink, true), 10));
            }
        }

        body.Children.Add(Text(T("Доступность камер за период", "Camera Availability", "Տեսախցիկների հասանելիություն"), 15, ink, true));
        foreach (var cam in cameras)
        {
            int camOut = outages.Count(o => o.CameraId == cam.Id);
            int camPass = passages.Count(p => p.CameraId == cam.Id);
            body.Children.Add(Card(Text($"{cam.Name} ({cam.CheckpointName})  ·  Status: {cam.ConnectionStatus}  ·  Passages: {camPass}  ·  Outages: {camOut}", 13), 10));
        }
    }
}
