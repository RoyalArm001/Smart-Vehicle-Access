using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using SmartVehicleAccess.Core.Models;
using SmartVehicleAccess.Core.Storage;

partial class Desktop
{
    void RenderUsersPage()
    {
        var createPanel = new StackPanel();
        createPanel.Children.Add(Text(T("Управление операторами и учётными записями", "Local Operators & Account Management", "Օպերատորների և հաշիվների կառավարում"), 16, ink, true));

        var formRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 6) };
        var userBox = new TextBox { Width = 150, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Логин", "Username", "Օգտանուն") };
        var nameBox = new TextBox { Width = 180, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Отображаемое имя", "Display name", "Անուն") };
        var roleCombo = new ComboBox
        {
            ItemsSource = LocalRepository.BuiltInRoles,
            SelectedIndex = 1,
            Margin = new Thickness(4),
            Padding = new Thickness(7),
            MinWidth = 155
        };
        var notesBox = new TextBox { Width = 200, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Примечание / пост", "Notes / gate assignment", "Նշում / Անցակետ") };

        formRow.Children.Add(Text(T("Логин:", "Username:", "Օգտանուն:"), 12, dim));
        formRow.Children.Add(userBox);
        formRow.Children.Add(Text(T("Имя:", "Name:", "Անուն:"), 12, dim));
        formRow.Children.Add(nameBox);
        formRow.Children.Add(Text(T("Роль:", "Role:", "Դեր:"), 12, dim));
        formRow.Children.Add(roleCombo);
        formRow.Children.Add(Text(T("Примечание:", "Notes:", "Նշում:"), 12, dim));
        formRow.Children.Add(notesBox);
        formRow.Children.Add(Btn(T("+ Добавить оператора", "+ Add Operator", "+ Ավելացնել օպերատոր"), () =>
        {
            try
            {
                var op = new OperatorRecord
                {
                    Username = userBox.Text.Trim(),
                    DisplayName = nameBox.Text.Trim(),
                    RoleName = LocalRepository.BuiltInRoles[Math.Max(0, roleCombo.SelectedIndex)],
                    Active = true,
                    Notes = string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim()
                };
                repo.UpsertOperator(op);
                repo.AddAuditLog("OPERATOR_ADDED", op.Username, $"Role={op.RoleName}");
                userBox.Clear();
                nameBox.Clear();
                notesBox.Clear();
                Draw();
            }
            catch (Exception ex)
            {
                Info(ex.Message);
            }
        }, true));

        createPanel.Children.Add(formRow);
        body.Children.Add(Card(createPanel));

        var searchBox = new TextBox { Width = 260, Padding = new Thickness(7), Margin = new Thickness(4), ToolTip = T("Поиск оператора...", "Filter operators...", "Փնտրել օպերատոր...") };
        var listPanel = new StackPanel();

        Action refreshOps = () =>
        {
            listPanel.Children.Clear();
            string q = searchBox.Text.Trim();
            var ops = repo.GetOperators();
            if (ops.Count == 0)
            {
                listPanel.Children.Add(Card(Text(T("Операторы не найдены.", "No operators found.", "Օպերատորներ չկան։"), 13, dim)));
                return;
            }

            foreach (var op in ops)
            {
                string haystack = $"{op.Username} {op.DisplayName} {op.RoleName} {op.Notes}";
                if (q.Length > 0 && haystack.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;

                var row = new DockPanel();
                var delBtn = Btn(T("Удалить", "Delete", "Ջնջել"), () =>
                {
                    try
                    {
                        repo.DeleteOperator(op.Id);
                        Draw();
                    }
                    catch (Exception ex)
                    {
                        Info(ex.Message);
                    }
                });
                DockPanel.SetDock(delBtn, Dock.Right);
                row.Children.Add(delBtn);

                var toggleBtn = Btn(
                    op.Active ? T("Отключить", "Disable", "Անջատել") : T("Активировать", "Enable", "Միացնել"),
                    () =>
                    {
                        try
                        {
                            op.Active = !op.Active;
                            repo.UpsertOperator(op);
                            repo.AddAuditLog("OPERATOR_TOGGLED", op.Username, $"Active={op.Active}");
                            Draw();
                        }
                        catch (Exception ex)
                        {
                            Info(ex.Message);
                        }
                    });
                DockPanel.SetDock(toggleBtn, Dock.Right);
                row.Children.Add(toggleBtn);

                var editBtn = Btn(T("Роль", "Edit", "Խմբագրել"), () => EditOperatorDialog(op));
                DockPanel.SetDock(editBtn, Dock.Right);
                row.Children.Add(editBtn);

                var activeBadge = Badge(op.Active ? T("АКТИВЕН", "ACTIVE", "ԱԿՏԻՎ") : T("ОТКЛЮЧЁН", "DISABLED", "ԱՆՋԱՏՎԱԾ"), op.Active ? green : red);
                DockPanel.SetDock(activeBadge, Dock.Right);
                row.Children.Add(activeBadge);

                var roleBadge = Badge(op.RoleName, op.RoleName == "Administrator" ? blue : amber);
                DockPanel.SetDock(roleBadge, Dock.Right);
                row.Children.Add(roleBadge);

                var stack = new StackPanel();
                stack.Children.Add(Text($"{op.DisplayName}  (@{op.Username})", 14, ink, true));
                string lastSeen = op.LastLoginAtUtc.HasValue ? op.LastLoginAtUtc.Value.ToLocalTime().ToString("g") : T("Не входил", "Never", "Երբեք");
                stack.Children.Add(Text(
                    $"{T("Создан", "Created", "Ստեղծվել է")}: {op.CreatedAtUtc.ToLocalTime():g}  |  {T("Вход", "Last login", "Վերջին մուտք")}: {lastSeen}" +
                    (!string.IsNullOrEmpty(op.Notes) ? $"  |  {op.Notes}" : ""),
                    12, dim));
                row.Children.Add(stack);
                listPanel.Children.Add(Card(row, 10));
            }
        };

        searchBox.TextChanged += (o, e) => refreshOps();
        body.Children.Add(searchBox);
        body.Children.Add(listPanel);
        refreshOps();
    }

    void EditOperatorDialog(OperatorRecord op)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var nameBox = new TextBox { Text = op.DisplayName, Padding = new Thickness(7), Margin = new Thickness(4) };
        var roleCombo = new ComboBox
        {
            ItemsSource = LocalRepository.BuiltInRoles,
            SelectedIndex = Math.Max(0, Array.IndexOf(LocalRepository.BuiltInRoles, op.RoleName)),
            Margin = new Thickness(4),
            Padding = new Thickness(7)
        };
        var notesBox = new TextBox { Text = op.Notes ?? "", Padding = new Thickness(7), Margin = new Thickness(4) };
        var activeChk = new CheckBox { Content = T("Активная учётная запись", "Account active", "Ակտիվ հաշիվ"), IsChecked = op.Active, Foreground = ink, Margin = new Thickness(5) };

        panel.Children.Add(Text($"@{op.Username}", 16, ink, true));
        panel.Children.Add(Text(T("Имя", "Display name", "Անուն"), 12, dim));
        panel.Children.Add(nameBox);
        panel.Children.Add(Text(T("Роль", "Role", "Դեր"), 12, dim));
        panel.Children.Add(roleCombo);
        panel.Children.Add(Text(T("Примечание", "Notes", "Նշում"), 12, dim));
        panel.Children.Add(notesBox);
        panel.Children.Add(activeChk);

        var dlg = new Window
        {
            Owner = this,
            Icon = Icon,
            Title = T("Редактирование оператора", "Edit Operator", "Օպերատորի խմբագրում"),
            Width = 460,
            Height = 380,
            Background = bg,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel
        };

        panel.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () =>
        {
            try
            {
                op.DisplayName = nameBox.Text.Trim();
                op.RoleName = LocalRepository.BuiltInRoles[Math.Max(0, roleCombo.SelectedIndex)];
                op.Notes = string.IsNullOrWhiteSpace(notesBox.Text) ? null : notesBox.Text.Trim();
                op.Active = activeChk.IsChecked == true;
                repo.UpsertOperator(op);
                repo.AddAuditLog("OPERATOR_UPDATED", op.Username, $"Role={op.RoleName}; Active={op.Active}");
                dlg.Close();
                Draw();
            }
            catch (Exception ex)
            {
                MessageBox.Show(dlg, ex.Message, "Smart Vehicle Access", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }, true));

        dlg.ShowDialog();
    }

    void RenderRolesPage()
    {
        var ops = repo.GetOperators();
        var apiClients = repo.GetApiClients();

        body.Children.Add(Text(T("Матрица ролей операторов (Windows Desktop)", "Desktop Operator Roles & Permissions Matrix", "Օպերատորների դերերի և թույլտվությունների աղյուսակ"), 16, ink, true));

        var desktopRoles = new[]
        {
            (Role: "Administrator", Tone: blue,
             DescRu: "Полный доступ: камеры Hikvision, списки номеров, API ключи/DPAPI, пользователи, резервные копии, обновления и настройки.",
             DescEn: "Full access: Hikvision cameras, plate allowlists, API/HMAC credentials, operators, backups, updates, and system settings.",
             DescHy: "Ամբողջական հասանելիություն՝ տեսախցիկներ, համարանիշներ, API բանալիներ, օպերատորներ, պահուստավորում, թարմացումներ և կարգավորումներ։",
             Caps: "Cameras · Plates · Doors · Access Requests · Violations Review · API Integration · Backups · Updates · Users · Settings"),
            (Role: "SecurityOperator", Tone: green,
             DescRu: "Мониторинг проездов, ручные запросы доступа, обработка нарушений и контроль дверей/камер.",
             DescEn: "Live ANPR monitoring, manual access requests, violation triage/review, and checkpoint door/camera supervision.",
             DescHy: "Ուղիղ ANPR մոնիթորինգ, մուտքի հարցումներ, խախտումների դիտարկում և դռների/տեսախցիկների հսկողություն։",
             Caps: "Dashboard · Live Monitoring · Access Requests · Vehicle History · Violations · Notifications · Doors & Cameras"),
            (Role: "Auditor", Tone: amber,
             DescRu: "Только просмотр и экспорт CSV: история проездов, нарушения, отчёты и журнал аудита без изменения настроек.",
             DescEn: "Read-only inspection and CSV export across vehicle history, violations, reports, and immutable audit logs.",
             DescHy: "Միայն դիտում և CSV արտահանում՝ պատմություն, խախտումներ, հաշվետվություններ և աուդիտի մատյան։",
             Caps: "Dashboard · Vehicle History · Violations (Read/CSV) · Reports (CSV) · Audit Logs"),
            (Role: "ApiIntegrator", Tone: dim,
             DescRu: "Управление API клиентами, диагностикой 127.0.0.1 и исходящей HTTPS синхронизацией.",
             DescEn: "API client lifecycle, 127.0.0.1 loopback diagnostics, outbound HTTPS authorization config, and request logs.",
             DescHy: "API հաճախորդների կառավարում, 127.0.0.1 ախտորոշում և արտաքին HTTPS համաժամացում։",
             Caps: "API Integration · Outbound HTTPS Sync · Access Requests · Reports")
        };

        foreach (var item in desktopRoles)
        {
            int assigned = ops.Count(o => o.Active && o.RoleName == item.Role);
            var row = new DockPanel();
            var countBadge = Badge($"{assigned} {T("акт.", "active", "ակտիվ")}", item.Tone);
            DockPanel.SetDock(countBadge, Dock.Right);
            row.Children.Add(countBadge);

            var s = new StackPanel();
            s.Children.Add(Text(item.Role, 15, ink, true));
            s.Children.Add(Text(T(item.DescRu, item.DescEn, item.DescHy), 13, dim));
            s.Children.Add(Text($"{T("Разрешения", "Capabilities", "Թույլտվություններ")}: {item.Caps}", 12, blue));
            row.Children.Add(s);
            body.Children.Add(Card(row, 12));
        }

        body.Children.Add(Text(T("Роли программного API (REST / HMAC-SHA256)", "Integration API Token Roles (REST / HMAC-SHA256)", "Ծրագրային API դերեր (REST / HMAC-SHA256)"), 16, ink, true));

        var apiRoles = new[]
        {
            (Role: ApiRole.Integration, Title: "ApiRole.Integration (Full Gate Integration)",
             Perm: "GET /api/v1/health, /dashboard, /access/requests, /violations  +  POST /api/v1/access/request, /doors/events, /anpr/events"),
            (Role: ApiRole.AnprBridge, Title: "ApiRole.AnprBridge (Camera & ANPR Ingestion)",
             Perm: "GET /api/v1/health, /dashboard, /access/requests, /violations  +  POST /api/v1/anpr/events"),
            (Role: ApiRole.ReadOnly, Title: "ApiRole.ReadOnly (Reporting & Status Only)",
             Perm: "GET /api/v1/health, /dashboard, /access/requests, /violations")
        };

        foreach (var ar in apiRoles)
        {
            int activeClients = apiClients.Count(c => c.Active && c.Role == ar.Role);
            var row = new DockPanel();
            var b = Badge($"{activeClients} API", activeClients > 0 ? green : dim);
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            var s = new StackPanel();
            s.Children.Add(Text(ar.Title, 14, ink, true));
            s.Children.Add(Text(ar.Perm, 12, dim));
            row.Children.Add(s);
            body.Children.Add(Card(row, 10));
        }

        var goUsersRow = Row();
        goUsersRow.Children.Add(Btn(T("Управление операторами", "Manage Operators", "Կառավարել օպերատորներին"), () => Go(8), true));
        goUsersRow.Children.Add(Btn(T("API клиенты и ключи", "API Clients & Keys", "API հաճախորդներ և բանալիներ"), () => Go(10)));
        body.Children.Add(goUsersRow);
    }
}
