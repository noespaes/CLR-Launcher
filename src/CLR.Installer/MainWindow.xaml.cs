using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Windows;
using System.Windows.Media.Animation;

namespace CLR.Installer;

public partial class MainWindow : Window
{
    private const string DownloadUrl = "https://avok4dostudio.ru/files/CLR-Launcher-win-x64.zip";
    private int _step = 0; // 0 welcome, 1 options, 2 install, 3 done
    private bool _installing;
    private string _installedExe = "";

    public MainWindow()
    {
        InitializeComponent();
        PathBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CLRLauncher", "App");
        Loaded += (_, _) =>
        {
            BeginStoryboard((Storyboard)FindResource("PulseGlow"));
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
                if (LaunchAfterCheck.IsChecked == true && File.Exists(_installedExe))
                {
                    try { Process.Start(new ProcessStartInfo(_installedExe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(_installedExe) ?? "" }); } catch { }
                }
                Close();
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
                StepSubtitle.Text = "Скачиваем и распаковываем CLR Launcher. Это займёт немного времени.";
                PrimaryBtn.Content = "Установка...";
                PrimaryBtn.IsEnabled = false;
                BackBtn.Visibility = Visibility.Collapsed;
                LeftBadge.Text = "Идёт установка";
                ShowPanel(PanelInstall);
                BeginStoryboard((Storyboard)FindResource("SpinRing"));
                break;
            case 3:
                StepKicker.Text = "Готово";
                StepTitle.Text = "Установка завершена";
                StepSubtitle.Text = "CLR Launcher готов к запуску.";
                PrimaryBtn.Content = LaunchAfterCheck.IsChecked == true ? "Запустить лаунчер" : "Закрыть";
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
            Directory.CreateDirectory(target);

            var localZip = Path.Combine(AppContext.BaseDirectory, "CLR-Launcher-win-x64.zip");
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                string zipPath = "";
                bool tempZip = false;
                try
                {
                    if (File.Exists(localZip))
                    {
                        zipPath = localZip;
                        SetProgress(10, "Найден локальный пакет...", localZip);
                        await Task.Delay(350);
                    }
                    else
                    {
                        zipPath = Path.Combine(Path.GetTempPath(), "CLR-Launcher-win-x64.zip");
                        tempZip = true;
                        await DownloadAsync(zipPath);
                    }

                    SetProgress(72, "Распаковка лаунчера...", target);
                    await Task.Run(() => ExtractZip(zipPath, target));
                    break;
                }
                catch (Exception ex) when (attempt < 3)
                {
                    SetProgress(0, "Повторная попытка...", ex.Message);
                    await Task.Delay(1200);
                }
                finally
                {
                    if (tempZip) try { File.Delete(zipPath); } catch { }
                }
            }

            _installedExe = Path.Combine(target, "CLR.Launcher.exe");
            if (!File.Exists(_installedExe))
            {
                // fallback: find exe in extracted tree
                _installedExe = Directory.GetFiles(target, "CLR.Launcher.exe", SearchOption.AllDirectories).FirstOrDefault() ?? _installedExe;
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

            SetProgress(100, "Готово!", _installedExe);
            await Task.Delay(450);
            DoneText.Text = $"CLR Launcher установлен в:\n{target}\n\nЯрлыки созданы — можно запускать.";
            _step = 3;
            ShowStep();
        }
        catch (Exception ex)
        {
            InstallStatus.Text = "Ошибка установки";
            InstallDetail.Text = ex.Message;
            PrimaryBtn.Content = "Закрыть";
            PrimaryBtn.IsEnabled = true;
            _step = 3;
            _installedExe = "";
            DoneText.Text = "Установка не завершена.\n\n" + ex.Message + "\n\nМожно скачать лаунчер вручную с avok4dostudio.ru.";
        }
        finally
        {
            _installing = false;
        }
    }

    private async Task DownloadAsync(string zipPath)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        using var resp = await http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? -1;
        await using var src = await resp.Content.ReadAsStreamAsync();
        await using var dst = File.Create(zipPath);
        var buf = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await src.ReadAsync(buf)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, read));
            readTotal += read;
            if (total > 0)
            {
                var pct = (int)(readTotal * 68 / total); // 0..68
                SetProgress(pct, "Скачивание CLR Launcher...", $"{readTotal / 1024 / 1024} МБ / {total / 1024 / 1024} МБ");
            }
            else
            {
                SetProgress(Math.Min(60, (int)(readTotal / 1024 / 1024)), "Скачивание CLR Launcher...", $"{readTotal / 1024 / 1024} МБ");
            }
        }
    }

    private static void ExtractZip(string zipPath, string target)
    {
        // Overwrite only files from the package; never delete unrelated user files.
        ZipFile.ExtractToDirectory(zipPath, target, overwriteFiles: true);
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
