using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Windows;
using System.Windows.Media.Animation;

namespace CLR.Installer;

public partial class MainWindow : Window
{
    // Primary source is avok4dostudio.ru (works in Russia where GitHub may be blocked).
    // GitHub release is kept as fallback for users outside Russia / mirror.
    private static readonly string[] DownloadUrls =
    [
        "https://avok4dostudio.ru/files/CLR.Launcher.exe",
        "https://github.com/noespaes/CLR-Launcher/releases/latest/download/CLR.Launcher.exe"
    ];
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "CLRLauncherSetup.log");
    private int _step = 0; // 0 welcome, 1 options, 2 install, 3 done (or error)
    private bool _installing;
    private bool _failed;
    private string _installedExe = "";

    private static void Log(string message)
    {
        try { File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + "\n", System.Text.Encoding.UTF8); }
        catch { }
    }

    public MainWindow()
    {
        InitializeComponent();
        PathBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLRLauncher", "App");
        Loaded += (_, _) =>
        {
            BeginStoryboard((Storyboard)FindResource("ClrGlow"));
            BeginStoryboard((Storyboard)FindResource("ClrAurora"));
            BeginStoryboard((Storyboard)FindResource("FloatLogo"));
            ShowPanel(PanelWelcome);
        };
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Выберите папку установки CLR Launcher" };
        if (dlg.ShowDialog(this) == true)
            PathBox.Text = Path.Combine(dlg.FolderName, "CLRLauncher");
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        if (_step == 1) { _step = 0; ShowStep(); }
    }

    private async void Primary_Click(object sender, RoutedEventArgs e)
    {
        if (_installing) return;
        switch (_step)
        {
            case 0:
                _step = 1; ShowStep(); break;
            case 1:
                _step = 2; ShowStep();
                await InstallAsync();
                break;
            case 3:
                if (_failed)
                {
                    _failed = false;
                    _step = 2;
                    ShowStep();
                    await InstallAsync();
                }
                else
                {
                    if (LaunchAfterCheck.IsChecked == true && File.Exists(_installedExe))
                    {
                        try { Process.Start(new ProcessStartInfo(_installedExe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(_installedExe) ?? "" }); } catch { }
                    }
                    Close();
                }
                break;
        }
    }

    private void ShowStep()
    {
        PanelWelcome.Visibility = Visibility.Collapsed;
        PanelOptions.Visibility = Visibility.Collapsed;
        PanelInstall.Visibility = Visibility.Collapsed;
        PanelDone.Visibility = Visibility.Collapsed;
        BackBtn.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;

        switch (_step)
        {
            case 0:
                StepKicker.Text = "Шаг 1 из 3";
                StepTitle.Text = "Добро пожаловать";
                StepSubtitle.Text = "Красивый установщик CLR Launcher — лаунчера Minecraft от avok4do studio.";
                PrimaryBtn.Content = "Далее →";
                LeftBadge.Text = "Установка за минуту";
                ShowPanel(PanelWelcome);
                break;
            case 1:
                StepKicker.Text = "Шаг 2 из 3";
                StepTitle.Text = "Параметры установки";
                StepSubtitle.Text = "Выберите папку и ярлыки. Остальное установщик сделает сам.";
                PrimaryBtn.Content = "Установить";
                LeftBadge.Text = "Почти готово";
                ShowPanel(PanelOptions);
                break;
            case 2:
                StepKicker.Text = "Шаг 3 из 3";
                StepTitle.Text = "Установка";
                StepSubtitle.Text = "Скачиваем CLR Launcher с официального сайта avok4dostudio.ru. Это займёт немного времени.";
                PrimaryBtn.Content = "Установка...";
                PrimaryBtn.IsEnabled = false;
                BackBtn.Visibility = Visibility.Collapsed;
                LeftBadge.Text = "Идёт установка";
                ShowPanel(PanelInstall);
                BeginStoryboard((Storyboard)FindResource("SpinRing"));
                break;
            case 3:
                StepKicker.Text = _failed ? "Ошибка" : "Готово";
                StepTitle.Text = _failed ? "Установка не удалась" : "Установка завершена";
                StepSubtitle.Text = _failed ? "Можно повторить попытку или скачать портативный exe вручную." : "CLR Launcher готов к запуску.";
                PrimaryBtn.Content = _failed ? "Повторить" : (LaunchAfterCheck.IsChecked == true ? "Запустить лаунчер" : "Закрыть");
                PrimaryBtn.IsEnabled = true;
                LeftBadge.Text = "Можно играть";
                ShowPanel(PanelDone);
                break;
        }
    }

    private void ShowPanel(UIElement panel)
    {
        if (panel is FrameworkElement fe)
        {
            fe.Visibility = Visibility.Visible;
            fe.Opacity = 0;
            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            var slide = new ThicknessAnimation(new Thickness(18, 0, -18, 0), new Thickness(0), TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
            fe.BeginAnimation(OpacityProperty, fade);
            if (fe is System.Windows.Controls.StackPanel sp) sp.BeginAnimation(MarginProperty, slide);
        }
    }

    private async Task InstallAsync()
    {
        _installing = true;
        try
        {
            var target = PathBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(target)) target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLRLauncher", "App");
            bool makeDesktop = DesktopCheck.IsChecked == true;
            bool makeStartMenu = StartMenuCheck.IsChecked == true;
            bool launchAfter = LaunchAfterCheck.IsChecked == true;
            Log($"START target={target} urls={string.Join(" | ", DownloadUrls)}");
            Directory.CreateDirectory(target);
            CloseRunningLauncherIn(target);

            var localExe = Path.Combine(AppContext.BaseDirectory, "CLR.Launcher.exe");
            _installedExe = Path.Combine(target, "CLR.Launcher.exe");
            Exception? lastError = null;
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                string tempExe = "";
                bool tempFile = false;
                try
                {
                    if (File.Exists(localExe) && new FileInfo(localExe).Length > 1_000_000)
                    {
                        tempExe = localExe;
                        SetProgress(10, "Найден локальный лаунчер...", localExe);
                        await Task.Delay(300);
                    }
                    else
                    {
                        tempExe = Path.Combine(Path.GetTempPath(), $"CLR.Launcher-{attempt}-{Guid.NewGuid():N}.exe");
                        tempFile = true;
                        await DownloadAsync(tempExe, attempt);
                        Log($"DOWNLOAD OK attempt={attempt} bytes={new FileInfo(tempExe).Length}");
                    }

                    if (new FileInfo(tempExe).Length < 1_000_000)
                        throw new IOException("Скачанный CLR.Launcher.exe повреждён или слишком мал.");

                    CloseRunningLauncherIn(target);
                    SetProgress(78, "Установка лаунчера...", target);
                    await Task.Run(() => File.Copy(tempExe, _installedExe, overwrite: true));
                    Log($"INSTALL OK attempt={attempt} exe={_installedExe} bytes={new FileInfo(_installedExe).Length}");
                    break;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    lastError = ex;
                    Log($"ATTEMPT {attempt} FAILED: {ex}");
                    SetProgress(0, "Повторная попытка...", ex.Message);
                    await Task.Delay(1200);
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    throw;
                }
                finally
                {
                    if (tempFile) try { File.Delete(tempExe); } catch { }
                }
            }

            SetProgress(90, "Создание ярлыков...", "");
            await Task.Run(() =>
            {
                if (makeDesktop) TryCreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "CLR Launcher.lnk"));
                if (makeStartMenu)
                {
                    var sm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "CLR Launcher");
                    Directory.CreateDirectory(sm);
                    TryCreateShortcut(Path.Combine(sm, "CLR Launcher.lnk"));
                }
            });
            Log("SHORTCUTS DONE");

            SetProgress(100, "Готово!", _installedExe);
            await Task.Delay(450);
            DoneText.Text = $"CLR Launcher установлен в:\n{target}\n\nЯрлыки созданы — можно запускать.";
            _step = 3;
            ShowStep();
        }
        catch (Exception ex)
        {
            Log("ERROR: " + ex);
            string msg = ex.GetType().Name + ": " + ex.Message;
            InstallStatus.Text = "Ошибка установки";
            InstallDetail.Text = msg + $"\n\nЛог: {LogPath}";
            PrimaryBtn.Content = "Повторить";
            PrimaryBtn.IsEnabled = true;
            _step = 3;
            _failed = true;
            _installedExe = "";
            DoneText.Text = "Установка не завершена.\n\n" + msg + $"\n\nЛог: {LogPath}";
        }
        finally
        {
            _installing = false;
        }
    }

    private static void CloseRunningLauncherIn(string target)
    {
        var full = Path.GetFullPath(target).TrimEnd('\\') + "\\";
        try
        {
            foreach (var p in Process.GetProcessesByName("CLR.Launcher"))
            {
                try
                {
                    var path = p.MainModule?.FileName;
                    if (!string.IsNullOrEmpty(path) && Path.GetFullPath(path).StartsWith(full, StringComparison.OrdinalIgnoreCase))
                        p.Kill(true);
                }
                catch { }
            }
        }
        catch { }
    }

    private async Task DownloadAsync(string destPath, int attempt)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = System.Net.DecompressionMethods.All
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
        http.DefaultRequestHeaders.Pragma.ParseAdd("no-cache");
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CLRLauncherSetup/1.0.4");
        http.DefaultRequestHeaders.Accept.ParseAdd("*/*");

        Exception? lastError = null;
        // Try site first, then GitHub fallback. On later attempts rotate order.
        var urls = (attempt % 2 == 1) ? DownloadUrls : DownloadUrls.Reverse().ToArray();
        foreach (var url in urls)
        {
            try
            {
                Log($"DOWNLOAD TRY attempt={attempt} url={url}");
                SetProgress(0, "Подключение к серверу...", url.Contains("avok4dostudio.ru") ? "avok4dostudio.ru" : "github.com");
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                resp.EnsureSuccessStatusCode();
                var total = resp.Content.Headers.ContentLength ?? -1;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using (var dst = File.Create(destPath))
                {
                    var buf = new byte[81920];
                    long readTotal = 0;
                    int read;
                    while ((read = await src.ReadAsync(buf)) > 0)
                    {
                        await dst.WriteAsync(buf.AsMemory(0, read));
                        readTotal += read;
                        if (total > 0)
                        {
                            var pct = (int)(readTotal * 74 / total); // 0..74
                            SetProgress(pct, "Скачивание CLR Launcher...", $"{readTotal / 1024 / 1024} МБ / {total / 1024 / 1024} МБ");
                        }
                        else
                        {
                            SetProgress(Math.Min(65, (int)(readTotal / 1024 / 1024)), "Скачивание CLR Launcher...", $"{readTotal / 1024 / 1024} МБ");
                        }
                    }
                }

                var size = new FileInfo(destPath).Length;
                if (size < 1_000_000)
                    throw new IOException($"Файл слишком мал ({size} байт), источник вернул неверный ответ: {url}");
                Log($"DOWNLOAD OK url={url} bytes={size}");
                return;
            }
            catch (Exception ex)
            {
                lastError = ex;
                Log($"DOWNLOAD FAIL url={url}: {ex}");
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
            }
        }

        throw new IOException("Не удалось скачать CLR Launcher. Проверьте интернет и повторите попытку. " +
                              "Если GitHub заблокирован, лаунчер должен скачиваться с avok4dostudio.ru — " +
                              "попробуйте ещё раз или скачайте CLR.Launcher.exe вручную с сайта.", lastError);
    }

    private void TryCreateShortcut(string shortcutPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(_installedExe) || !File.Exists(_installedExe)) return;
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            var shell = Activator.CreateInstance(shellType)!;
            var sc = shellType.InvokeMember("CreateShortcut", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { shortcutPath })!;
            var scType = sc.GetType();
            scType.InvokeMember("TargetPath", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { _installedExe });
            scType.InvokeMember("WorkingDirectory", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { Path.GetDirectoryName(_installedExe) ?? "" });
            scType.InvokeMember("Description", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { "CLR Launcher — Minecraft лаунчер от avok4do studio" });
            scType.InvokeMember("IconLocation", System.Reflection.BindingFlags.SetProperty, null, sc, new object[] { _installedExe + ",0" });
            scType.InvokeMember("Save", System.Reflection.BindingFlags.InvokeMethod, null, sc, null);
        }
        catch { /* non-fatal */ }
    }

    private void SetProgress(int value, string status, string detail)
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.Invoke(() => SetProgress(value, status, detail)); return; }
        var v = Math.Clamp(value, 0, 100);
        Progress.Value = v;
        PercentText.Text = v + "%";
        InstallStatus.Text = status;
        InstallDetail.Text = detail;
    }
}
