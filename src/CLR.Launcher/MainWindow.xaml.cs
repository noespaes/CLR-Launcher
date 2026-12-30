using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using CLR.Launcher.ViewModels;

namespace CLR.Launcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await _vm.InitializeAsync();
        ShowPage("home");
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) => ShowPage("home");
    private void NavVersions_Click(object sender, RoutedEventArgs e) => ShowPage("versions");
    private void NavAccounts_Click(object sender, RoutedEventArgs e) => ShowPage("accounts");
    private void NavClr_Click(object sender, RoutedEventArgs e) => ShowPage("clr");
    private void NavLogs_Click(object sender, RoutedEventArgs e) => ShowPage("logs");
    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowPage("settings");

    private void NavMods_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.LoaderKindIndex == 0) _vm.LoaderKindIndex = 1;
        ShowPage("mods");
        _ = _vm.EnsurePopularModsAsync();
    }

    private void TileMods_Click(object sender, MouseButtonEventArgs e) => NavMods_Click(this, new RoutedEventArgs());
    private void TileAccounts_Click(object sender, MouseButtonEventArgs e) => ShowPage("accounts");
    private void TileLogs_Click(object sender, MouseButtonEventArgs e) => ShowPage("logs");
    private void TileVersions_Click(object sender, MouseButtonEventArgs e) => ShowPage("versions");
    private void AccountCard_Click(object sender, MouseButtonEventArgs e) => ShowPage("accounts");

    private void SetupToAccounts_Click(object sender, RoutedEventArgs e)
    {
        _vm.SetupVisible = false;
        ShowPage("accounts");
    }

    private void ElyPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        => _vm.ElyPasswordInput = ElyPasswordBox.Password;

    private void ClrPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        => _vm.ClrPasswordInput = ClrPasswordBox.Password;

    private void SetupClrPasswordBox_PasswordChanged(object sender, RoutedEventArgs e)
        => _vm.ClrPasswordInput = SetupClrPasswordBox.Password;

    private void OpenClrSite_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://avok4dostudio.ru") { UseShellExecute = true }); }
        catch { }
    }

    private async void UploadClrSkin_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Filter = "PNG скин (*.png)|*.png",
            Title = "Выберите PNG-скин MineCraft (64×64, 64×32, 128×128)"
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var bytes = File.ReadAllBytes(dlg.FileName);
            if (bytes.Length > 524288)
            {
                _vm.ClrStatus = "Скин слишком большой (максимум 512 КБ).";
                return;
            }
            await _vm.UploadClrSkinAsync(bytes);
        }
        catch (Exception ex) { _vm.ClrStatus = "Не удалось прочитать файл: " + ex.Message; }
    }

    private void ShowPage(string page)
    {
        PageHome.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        PageVersions.Visibility = page == "versions" ? Visibility.Visible : Visibility.Collapsed;
        PageMods.Visibility = page == "mods" ? Visibility.Visible : Visibility.Collapsed;
        PageClr.Visibility = page == "clr" ? Visibility.Visible : Visibility.Collapsed;
        PageAccounts.Visibility = page == "accounts" ? Visibility.Visible : Visibility.Collapsed;
        PageLogs.Visibility = page == "logs" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;

        NavHome.Tag = page == "home" ? "active" : null;
        NavVersions.Tag = page == "versions" ? "active" : null;
        NavMods.Tag = page == "mods" ? "active" : null;
        NavClr.Tag = page == "clr" ? "active" : null;
        NavAccounts.Tag = page == "accounts" ? "active" : null;
        NavLogs.Tag = page == "logs" ? "active" : null;
        NavSettings.Tag = page == "settings" ? "active" : null;
    }
}
