using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using System.Text.RegularExpressions;
partial class Desktop
{
    void CameraLogin(StackPanel panel, TextBox ip, TextBox user)
    {
        panel.Children.Add(Text(T("Пользователь","Username","Օգտանուն")));
        panel.Children.Add(user);
        var password = new PasswordBox();
        panel.Children.Add(Text(T("Пароль подключения","Connection password","Կապի գաղտնաբառ")));
        panel.Children.Add(password);
        var status = Text("");
        var connect = new Button { Content = T("Проверить HTTPS","Check HTTPS","Ստուգել HTTPS կապը") };
        connect.Click += async (sender, args) =>
        {
            IPAddress address;
            if (!IPAddress.TryParse(ip.Text.Trim(), out address) || string.IsNullOrWhiteSpace(user.Text) || password.Password.Length == 0)
            { status.Text = T("Заполните поля","Complete the fields","Լրացրեք դաշտերը"); return; }
            connect.IsEnabled = false;
            var uri = new UriBuilder("https", address.ToString(), 443, "/ISAPI/System/deviceInfo").Uri;
            var credentials = new CredentialCache();
            credentials.Add(uri, "Digest", new NetworkCredential(user.Text.Trim(), password.Password));
            password.Clear();
            try
            {
                using (var handler = new HttpClientHandler { Credentials = credentials, AllowAutoRedirect = false, UseProxy = false })
                using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 65536 })
                using (var response = await client.GetAsync(uri))
                {
                    response.EnsureSuccessStatusCode();
                    var info = XElement.Parse(await response.Content.ReadAsStringAsync());
                    if (info.Name.LocalName != "DeviceInfo") throw new FormatException();
                    status.Text = address + " · " + string.Join(" · ", info.Elements().Where(e => e.Name.LocalName == "model" || e.Name.LocalName == "firmwareVersion").Select(e => e.Value));
                }
            }
            catch (Exception) { status.Text = T("Проверьте HTTPS, сертификат и учётные данные","Check HTTPS, certificate and credentials","Ստուգեք HTTPS-ը, վկայականը և մուտքի տվյալները"); }
            finally { connect.IsEnabled = true; }
        };
        panel.Children.Add(connect);
        panel.Children.Add(status);
    }

    void PlateWindow(XElement camera)
    {
        var id = (string)camera.Attribute("id");
        if (id == null)
        {
            id = Guid.NewGuid().ToString();
            camera.SetAttributeValue("id", id);
            if (!SaveSettings()) { camera.Attribute("id").Remove(); return; }
        }
        var panel = new StackPanel { Margin = new Thickness(20) };
        var window = new Window { Owner = this, Icon = Icon, Width = 540, Height = 470, Background = bg,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Title = pages[6][lang] + " · " + (string)camera.Attribute("name"), Content = panel };
        panel.Children.Add(Text(T("Номер автомобиля","License plate","Մեքենայի համարանիշ")));
        var input = new TextBox { MaxLength = 32 };
        var list = new ListBox { MaxHeight = 235 };
        var status = Text("");
        var entries = settings.Elements("plate").Where(e => (string)e.Attribute("camera") == id);
        foreach (var entry in entries) list.Items.Add((string)entry.Attribute("number"));
        panel.Children.Add(input);
        panel.Children.Add(Btn(T("Добавить","Add","Ավելացնել"), () =>
        {
            var number = Regex.Replace(input.Text.ToUpperInvariant(), "[ -]", "");
            if (!Regex.IsMatch(number, @"\A[A-Z0-9]{1,32}\z")) { status.Text = "A–Z / 0–9"; return; }
            if (entries.Any(e => (string)e.Attribute("number") == number))
            { list.SelectedItem = number; status.Text = T("Уже в локальном списке","Already in local list","Արդեն տեղային ցուցակում է"); return; }
            var entry = new XElement("plate", new XAttribute("camera", id), new XAttribute("number", number));
            settings.Add(entry);
            if (!SaveSettings()) { entry.Remove(); return; }
            list.Items.Add(number);
            input.Clear();
            status.Text = T("Сохранено локально","Saved locally","Պահպանվեց տեղում");
        }, true));
        panel.Children.Add(Text(T("Локальный список · синхронизация ожидается","Local list · awaiting synchronization","Տեղային ցանկ · սպասում է համաժամացման")));
        panel.Children.Add(list); panel.Children.Add(status);
        window.ShowDialog();
    }
}
