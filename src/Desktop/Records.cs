using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;
using System.Xml.Linq;
using System.Diagnostics;
partial class Desktop
{
    readonly string config = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Smart Vehicle Access", "desktop.xml");
    XElement settings = new XElement("desktop");
    bool blocked;
    void LoadSettings()
    {
        if (!File.Exists(config)) return;
        try
        {
            var data = XElement.Load(config);
            if (data.Name != "desktop") throw new InvalidDataException();
            int l = (int?)data.Attribute("lang") ?? 1;
            if (l < 1 || l > 3) throw new InvalidDataException();
            dark = (bool?)data.Attribute("dark") ?? false; lang = l; settings = data;
        }
        catch { blocked = true; }
    }
    bool SaveSettings()
    {
        if (blocked) { Info("Файл настроек не прочитан. Запись отключена."); return false; }
        try
        {
            settings.SetAttributeValue("lang", lang); settings.SetAttributeValue("dark", dark);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(config));
            string tmp = config + "." + Guid.NewGuid().ToString("N");
            settings.Save(tmp);
            if (File.Exists(config)) File.Replace(tmp, config, null); else File.Move(tmp, config);
            return true;
        }
        catch { Info("Не удалось сохранить настройки."); return false; }
    }
    IEnumerable<XElement> Devices(int kind) { return settings.Elements("device").Where(x => kind == 7 || (string)x.Attribute("kind") == pages[kind][0]); }
    void EditDevice(int kind, XElement existing)
    {
        var item = existing ?? new XElement("device");
        var s = new StackPanel { Margin = new Thickness(22) };
        var dialog = new Window { Title = pages[kind][lang], Owner = this, Icon = Icon, Content = s, Width = 480, Height = kind == 6 ? 630 : 375, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = bg };
        var name = new TextBox { Text = (string)item.Attribute("name") ?? "", MaxLength = 80, Padding = new Thickness(8) };
        var ip = new TextBox { Text = (string)item.Attribute("ip") ?? "", MaxLength = 45, Padding = new Thickness(8) };
        s.Children.Add(Text(T("Название", "Name", "Անվանում"))); s.Children.Add(name);
        s.Children.Add(Text("IP")); s.Children.Add(ip);
        var user = new TextBox { Text = (string)item.Attribute("user") ?? "", MaxLength = 128 };
        if (kind == 6) CameraLogin(s, ip, user);
        else
        s.Children.Add(Text(T("Локальная запись. Соединение не проверяется.", "Local inventory only. Connection unverified.", "Տեղային գրանցում։ Կապը չի ստուգվում։"), 13, dim));
        s.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () =>
        {
            System.Net.IPAddress address;
            if (name.Text.Trim() == "" || !System.Net.IPAddress.TryParse(ip.Text.Trim(), out address) || address.ToString() != ip.Text.Trim().ToLowerInvariant())
            {
                MessageBox.Show(dialog, "Введите название и корректный IP."); return;
            }
            var next = new XElement("device", new XAttribute("kind", pages[kind][0]), new XAttribute("name", name.Text.Trim()), new XAttribute("ip", address.ToString()));
            if (kind == 6) { next.SetAttributeValue("user", user.Text.Trim()); next.SetAttributeValue("id", (string)item.Attribute("id") ?? Guid.NewGuid().ToString()); }
            if (existing == null) settings.Add(next); else existing.ReplaceWith(next);
            if (!SaveSettings()) { if (existing == null) next.Remove(); else next.ReplaceWith(existing); return; }
            dialog.Close(); Draw();
        }, true)); dialog.ShowDialog();
    }
    void Inventory()
    {
        var buttons = new WrapPanel();
        foreach (int k in new[] { 5, 6 }) { int kind = k; if (page == 7 || page == k) buttons.Children.Add(Btn("+ " + pages[k][lang], () => EditDevice(kind, null), true)); }
        body.Children.Add(buttons);
        var query = new TextBox { Padding = new Thickness(8), Margin = new Thickness(6), ToolTip = "IP / Name" };
        var list = new StackPanel(); body.Children.Add(query); body.Children.Add(list);
        Action refresh = () =>
        {
            list.Children.Clear();
            foreach (var device in Devices(page))
            {
                var name = (string)device.Attribute("name") + "    " + (string)device.Attribute("ip");
                if (name.IndexOf(query.Text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                var row = new DockPanel(); var edit = Tool(24, "", () => EditDevice((string)device.Attribute("kind") == "doors" ? 5 : 6, device), "Edit");
                DockPanel.SetDock(edit, Dock.Right); row.Children.Add(edit);
                if ((string)device.Attribute("kind") == "cameras") { var plates = Btn(T("??????","Plates","????????????"), () => PlateWindow(device)); DockPanel.SetDock(plates,Dock.Right); row.Children.Add(plates); }
                row.Children.Add(Text(name + "    /    " + T("Не проверено", "Unverified", "Չստուգված"))); list.Children.Add(Card(row));
            }
            if (list.Children.Count == 0) list.Children.Add(Card(Text(T("Нет записей", "No records", "Գրառումներ չկան"), 16, dim)));
        }; query.TextChanged += (o, e) => refresh(); refresh();
    }
    void RenderPage()
    {
        if (blocked) body.Children.Add(Text("Ошибка чтения desktop.xml", 16, Brushes.OrangeRed));
        body.Children.Add(Text(page == 20 ? Environment.UserName : pages[page][lang], 26, ink, true));
        if (page == 0)
        {
            body.Children.Add(Text((string)settings.Attribute("site") ?? "", 15, dim));
            var cards = new UniformGrid { Columns = 2 };
            foreach (int k in new[] { 5, 6 })
            {
                int n = k; var panel = new StackPanel(); panel.Children.Add(Symbol(n, blue, 28));
                panel.Children.Add(Text(Devices(n).Count().ToString(), 30, ink, true)); panel.Children.Add(Btn(pages[n][lang], () => Go(n))); cards.Children.Add(Card(panel));
            }
            body.Children.Add(cards);
            body.Children.Add(Text(T("Зарегистрировано локально. Состояние подключения неизвестно.", "Local inventory. Connection status unknown.", "Տեղային գրանցումներ։ Կապի վիճակն անհայտ է։"), 14, dim));
            body.Children.Add(Text(pages[3][lang], 18, ink, true));
        }
        if (page >= 5 && page <= 7) { Inventory(); return; }
        if (page == 15)
        {
            var panel = new StackPanel(); panel.Children.Add(Text(T("Название объекта", "Site name", "Օբյեկտի անվանում")));
            var site = new TextBox { Text = (string)settings.Attribute("site") ?? "", MaxLength = 80, Padding = new Thickness(9) };
            panel.Children.Add(site); panel.Children.Add(Btn(T("Сохранить", "Save", "Պահպանել"), () => { var previous = (string)settings.Attribute("site"); settings.SetAttributeValue("site", site.Text.Trim()); if (SaveSettings()) Go(0); else settings.SetAttributeValue("site", previous); }, true));
            panel.Children.Add(Text(config, 12, dim)); body.Children.Add(Card(panel)); return;
        }
        if (page == 17 || page == 18 || page == 20)
        {
            var process = Process.GetCurrentProcess();
            body.Children.Add(Card(Text("Smart Vehicle Access   " + version + "    /    C# · WPF\nWindows   " + Environment.OSVersion.Version + "\n" + Environment.MachineName + "    /    " + Environment.UserName + "\nRAM · Smart Vehicle Access    " + process.WorkingSet64 / 1048576 + " MiB\n" + T("Запуск", "Started", "Մեկնարկ") + "    " + process.StartTime.ToString("g"), 16)));
            body.Children.Add(Btn(T("Обновить сведения", "Refresh details", "Թարմացնել տվյալները"), Draw)); return;
        }
        var empty = new StackPanel { Margin = new Thickness(20) };
        empty.Children.Add(Symbol(page == 0 ? 3 : page, dim, 32));
        empty.Children.Add(Text(T("Источник данных не подключён", "Data source not connected", "Տվյալների աղբյուրը միացված չէ"), 18, ink, true));
        empty.Children.Add(Text(T("Функция недоступна до подключения службы.", "This feature requires a connected service.", "Այս գործառույթը հասանելի կլինի ծառայությունը միացնելուց հետո։"), 14, dim));
        if (page == 1 || page == 0) empty.Children.Add(Btn(pages[7][lang], () => Go(7)));
        body.Children.Add(Card(empty));
    }
    [STAThread]
    static int Main(string[] args)
    {
        var app = new Application(); var window = new Desktop();
        if (args.Contains("--check"))
        {
            for (int theme = 0; theme < 2; theme++) for (int language = 1; language <= 3; language++)
            {
                window.dark = theme == 1; window.lang = language;
                foreach (int i in Enumerable.Range(0, pages.Length).Where(n => pages[n][0] != "").Concat(new[] { 20 }))
                {
                    window.Go(i); window.Measure(new Size(1280, 820)); window.Arrange(new Rect(0, 0, 1280, 820)); window.UpdateLayout();
                }
            }
            return 0;
        }
        return app.Run(window);
    }
}

