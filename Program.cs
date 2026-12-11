using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NevnapApp
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();
            Application.Run(new MainForm());
        }
    }

    // Helyi JSON cache és ablakpozíció modellje
    public class AppConfigAndCache
    {
        public string CachedDate { get; set; } = string.Empty;
        public string YesterdayNames { get; set; } = string.Empty;
        public string TodayNames { get; set; } = string.Empty;
        public string TomorrowNames { get; set; } = string.Empty;
        public int? WindowX { get; set; }
        public int? WindowY { get; set; }
    }

    // A https://www.nevinfo.hu/api/v1/3nap JSON válaszának modelljei
    public class Nevinfo3NapResponse
    {
        [JsonPropertyName("time")]
        public string? Time { get; set; }

        [JsonPropertyName("tegnap")]
        public List<NevinfoItem> Tegnap { get; set; } = new();

        [JsonPropertyName("ma")]
        public List<NevinfoItem> Ma { get; set; } = new();

        [JsonPropertyName("holnap")]
        public List<NevinfoItem> Holnap { get; set; } = new();
    }

    public class NevinfoItem
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = string.Empty;

        [JsonPropertyName("url")]
        public string? Url { get; set; }
    }

    public class MainForm : Form
    {
        private readonly string _dataFilePath;
        private AppConfigAndCache _cache;
        private static readonly HttpClient _httpClient = CreateHttpClient();

        private Label _lblYesterday = null!;
        private Label _lblToday = null!;
        private Label _lblTomorrow = null!;

        public MainForm()
        {
            _dataFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "nevnap_cache.json");
            _cache = LoadData();

            InitializeWindow();
            InitializeLabels();

            this.Load += async (s, e) => await LoadNameDaysAsync();
            this.FormClosing += MainForm_FormClosing;
        }

        private static HttpClient CreateHttpClient()
        {
            var systemProxy = WebRequest.GetSystemWebProxy();
            systemProxy.Credentials = CredentialCache.DefaultNetworkCredentials;

            var handler = new SocketsHttpHandler
            {
                Proxy = systemProxy,
                UseProxy = true,
                Credentials = CredentialCache.DefaultNetworkCredentials,
                PreAuthenticate = true,
                AutomaticDecompression = DecompressionMethods.All,
                SslOptions = new System.Net.Security.SslClientAuthenticationOptions
                {
                    RemoteCertificateValidationCallback = (sender, cert, chain, errors) => true
                }
            };

            var client = new HttpClient(handler)
            {
                DefaultRequestVersion = HttpVersion.Version11,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
                Timeout = TimeSpan.FromSeconds(15)
            };

            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
            return client;
        }

        private void InitializeWindow()
        {
            this.Text = "Névnapok";
            this.Size = new Size(420, 320);
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            this.BackColor = Color.FromArgb(30, 30, 34);
            this.ForeColor = Color.White;

            if (_cache.WindowX.HasValue && _cache.WindowY.HasValue)
            {
                var savedPoint = new Point(_cache.WindowX.Value, _cache.WindowY.Value);
                if (IsLocationOnScreen(savedPoint))
                {
                    this.StartPosition = FormStartPosition.Manual;
                    this.Location = savedPoint;
                    return;
                }
            }

            this.StartPosition = FormStartPosition.CenterScreen;
        }

        private bool IsLocationOnScreen(Point point)
        {
            foreach (Screen screen in Screen.AllScreens)
            {
                if (screen.WorkingArea.Contains(point))
                    return true;
            }
            return false;
        }

        private void InitializeLabels()
        {
            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                Padding = new Padding(20)
            };

            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 25F));

            _lblYesterday = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(170, 170, 180),
                Text = "Betöltés..."
            };

            _lblToday = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 18f, FontStyle.Bold),
                ForeColor = Color.FromArgb(100, 210, 255),
                Text = "Betöltés..."
            };

            _lblTomorrow = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(170, 170, 180),
                Text = "Betöltés..."
            };

            layout.Controls.Add(_lblYesterday, 0, 0);
            layout.Controls.Add(_lblToday, 0, 1);
            layout.Controls.Add(_lblTomorrow, 0, 2);

            this.Controls.Add(layout);
        }

        private async Task LoadNameDaysAsync()
        {
            DateTime today = DateTime.Today;
            string todayKey = today.ToString("yyyy-MM-dd");

            // Ellenőrzés: ha a mai dátummal már érvényes adat van elmentve, nem kérdezzük le újra
            bool isCacheValid = _cache.CachedDate == todayKey &&
                                !string.IsNullOrWhiteSpace(_cache.TodayNames) &&
                                _cache.TodayNames != "Nincs adat" &&
                                !_cache.TodayNames.Contains("Név Infó");

            if (isCacheValid)
            {
                UpdateUI();
                return;
            }

            try
            {
                string jsonResponse = await _httpClient.GetStringAsync("https://www.nevinfo.hu/api/v1/3nap");
                var apiData = JsonSerializer.Deserialize<Nevinfo3NapResponse>(jsonResponse);

                if (apiData == null)
                    throw new Exception("Üres válasz érkezett az API-tól.");

                _cache.CachedDate = todayKey;
                _cache.YesterdayNames = FormatNameList(apiData.Tegnap);
                _cache.TodayNames = FormatNameList(apiData.Ma);
                _cache.TomorrowNames = FormatNameList(apiData.Holnap);

                SaveData();
                UpdateUI();
            }
            catch (Exception ex)
            {
                _lblYesterday.Text = "Hiba történt";
                _lblToday.Text = "Sikertelen API lekérdezés";
                _lblTomorrow.Text = ex.Message;
            }
        }

        private static string FormatNameList(List<NevinfoItem>? items)
        {
            if (items == null || items.Count == 0)
                return "Nincs adat";

            var names = items
                .Select(i => i.Name?.Trim())
                .Where(n => !string.IsNullOrWhiteSpace(n));

            string joined = string.Join(", ", names);
            return string.IsNullOrWhiteSpace(joined) ? "Nincs adat" : joined;
        }

        private void UpdateUI()
        {
            _lblYesterday.Text = $"Tegnap ({DateTime.Today.AddDays(-1):MM. dd.}):\n{_cache.YesterdayNames}";
            _lblToday.Text = $"Ma ({DateTime.Today:MM. dd.}):\n{_cache.TodayNames}";
            _lblTomorrow.Text = $"Holnap ({DateTime.Today.AddDays(1):MM. dd.}):\n{_cache.TomorrowNames}";
        }

        private void MainForm_FormClosing(object? sender, FormClosingEventArgs e)
        {
            if (this.WindowState == FormWindowState.Normal)
            {
                _cache.WindowX = this.Location.X;
                _cache.WindowY = this.Location.Y;
                SaveData();
            }
        }

        private AppConfigAndCache LoadData()
        {
            try
            {
                if (File.Exists(_dataFilePath))
                {
                    string json = File.ReadAllText(_dataFilePath);
                    return JsonSerializer.Deserialize<AppConfigAndCache>(json) ?? new AppConfigAndCache();
                }
            }
            catch
            {
            }
            return new AppConfigAndCache();
        }

        private void SaveData()
        {
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true };
                string json = JsonSerializer.Serialize(_cache, options);
                File.WriteAllText(_dataFilePath, json);
            }
            catch
            {
            }
        }
    }
}