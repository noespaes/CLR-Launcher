using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Microsoft.Win32;
using CLR.Launcher.Services;
using CLR.Launcher.ViewModels;

namespace CLR.Launcher;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();
    private readonly List<Storyboard> _clrStoryboards = new();
    private bool _particlesBuilt;
    private ClrVisualOverlay? _gameOverlay;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        _vm.PropertyChanged += Vm_PropertyChanged;
        _vm.GameStarted += OnGameStarted;
        _vm.AchievementUnlocked += OnAchievementUnlocked;
        Loaded += MainWindow_Loaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyClrVisuals(_vm.ClrVisualsEnabled);
        await _vm.InitializeAsync();
        ShowPage("home");
    }

    private void Vm_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ClrVisualsEnabled))
            ApplyClrVisuals(_vm.ClrVisualsEnabled);
    }

    private void OnGameStarted(Process gameProcess)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_vm.ClrVisualsEnabled) return;
            _gameOverlay?.Detach();
            _gameOverlay = new ClrVisualOverlay(_vm);
            _gameOverlay.VisualEvent += ev =>
            {
                if (ev == "editor") _vm.UnlockAchievement("visuals_editor");
                if (ev == "profile") _vm.UnlockAchievement("visuals_profile");
                if (ev == "module") _vm.UnlockAchievement("visuals");
            };
            _gameOverlay.Attach(gameProcess);
        }));
    }

    protected override void OnClosed(EventArgs e)
    {
        _gameOverlay?.Detach();
        base.OnClosed(e);
    }

    private void ApplyClrVisuals(bool enabled)
    {
        var vis = enabled ? Visibility.Visible : Visibility.Collapsed;
        Orb1.Visibility = Orb2.Visibility = Orb3.Visibility = vis;
        HeroOrb.Visibility = HeroSheen.Visibility = HeroLine.Visibility = vis;
        LogoHalo.Visibility = vis;
        ParticleCanvas.Visibility = vis;
        BtnPlay.Tag = enabled ? null : "off";

        if (enabled)
        {
            if (_clrStoryboards.Count == 0)
            {
                foreach (var key in new[] { "ClrDrift1", "ClrDrift2", "ClrDrift3", "ClrHero", "ClrLogo" })
                    if (FindResource(key) is Storyboard sb) _clrStoryboards.Add(sb);
            }
            foreach (var sb in _clrStoryboards)
            {
                try { sb.Stop(this); sb.Begin(this, true); } catch { }
            }
            BuildParticles();
        }
        else
        {
            foreach (var sb in _clrStoryboards)
            {
                try { sb.Stop(this); } catch { }
            }
            ParticleCanvas.Children.Clear();
            _particlesBuilt = false;
            _gameOverlay?.Detach();
            _gameOverlay = null;
        }
    }

    private void BuildParticles()
    {
        if (_particlesBuilt) return;
        _particlesBuilt = true;
        var rnd = new Random(42);
        for (int i = 0; i < 16; i++)
        {
            double size = 2.0 + rnd.NextDouble() * 3.0;
            Color color = i % 3 == 0 ? Color.FromArgb(190, 76, 201, 255) : Color.FromArgb(175, 138, 108, 255);
            var dot = new Ellipse
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(color),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(dot, 30 + rnd.NextDouble() * 1100);
            Canvas.SetTop(dot, 40 + rnd.NextDouble() * 640);
            var transform = new TranslateTransform();
            dot.RenderTransform = transform;
            ParticleCanvas.Children.Add(dot);

            var rise = new DoubleAnimation
            {
                From = 0,
                To = -(160 + rnd.NextDouble() * 260),
                Duration = TimeSpan.FromSeconds(10 + rnd.NextDouble() * 10),
                BeginTime = TimeSpan.FromSeconds(rnd.NextDouble() * 5),
                RepeatBehavior = RepeatBehavior.Forever
            };
            var twinkle = new DoubleAnimation
            {
                From = 0.05,
                To = 0.75,
                Duration = TimeSpan.FromSeconds(2.5 + rnd.NextDouble() * 3),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            transform.BeginAnimation(TranslateTransform.YProperty, rise);
            dot.BeginAnimation(UIElement.OpacityProperty, twinkle);
        }
    }

    private void NavHome_Click(object sender, RoutedEventArgs e) => ShowPage("home");
    private void NavVersions_Click(object sender, RoutedEventArgs e) => ShowPage("versions");
    private void NavAccounts_Click(object sender, RoutedEventArgs e) => ShowPage("accounts");
    private void NavClr_Click(object sender, RoutedEventArgs e) => ShowPage("clr");
    private void NavLogs_Click(object sender, RoutedEventArgs e) => ShowPage("logs");
    private void NavAchievements_Click(object sender, RoutedEventArgs e) => ShowPage("achievements");
    private void AchievementChip_Click(object sender, MouseButtonEventArgs e) => ShowPage("achievements");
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
        PageAchievements.Visibility = page == "achievements" ? Visibility.Visible : Visibility.Collapsed;
        PageSettings.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;

        NavHome.Tag = page == "home" ? "active" : null;
        NavVersions.Tag = page == "versions" ? "active" : null;
        NavMods.Tag = page == "mods" ? "active" : null;
        NavClr.Tag = page == "clr" ? "active" : null;
        NavAccounts.Tag = page == "accounts" ? "active" : null;
        NavLogs.Tag = page == "logs" ? "active" : null;
        NavAchievements.Tag = page == "achievements" ? "active" : null;
        NavSettings.Tag = page == "settings" ? "active" : null;

        if (!_vm.Settings.VisitedPages.Contains(page))
        {
            _vm.Settings.VisitedPages.Add(page);
            _vm.Save();
            if (_vm.Settings.VisitedPages.Count >= 8) _vm.UnlockAchievement("explorer");
        }
        if (page == "achievements") BuildAchievements();
    }

    private void BuildAchievements()
    {
        AchievementHost.Children.Clear();
        AchievementOverallText.Text = $"{_vm.UnlockedCount} / {_vm.TotalAchievements}";
        AchievementOverallBar.Maximum = _vm.TotalAchievements;
        AchievementOverallBar.Value = _vm.UnlockedCount;

        foreach (var a in AchievementService.All)
        {
            bool unlocked = _vm.Settings.Achievements.TryGetValue(a.Id, out var date);
            var (cur, goal) = _vm.AchievementProgress(a.Id);
            var card = new Border
            {
                Width = 286, MinHeight = 132, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(14),
                CornerRadius = new CornerRadius(12),
                Background = unlocked
                    ? new SolidColorBrush(Color.FromArgb(0xF2, 0x20, 0x26, 0x45))
                    : new SolidColorBrush(Color.FromArgb(0xB8, 0x15, 0x1A, 0x29)),
                BorderBrush = unlocked
                    ? new SolidColorBrush(Color.FromRgb(0x8B, 0x6C, 0xFF))
                    : new SolidColorBrush(Color.FromRgb(0x2E, 0x37, 0x53)),
                BorderThickness = new Thickness(unlocked ? 1.4 : 1)
            };
            var sp = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            head.Children.Add(new TextBlock { Text = a.Icon, FontSize = 20, Margin = new Thickness(0, 0, 9, 0) });
            head.Children.Add(new TextBlock
            {
                Text = a.Title, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Foreground = unlocked ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x8F, 0x9C, 0xBC)),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
            });
            sp.Children.Add(head);
            sp.Children.Add(new TextBlock
            {
                Text = a.Desc, FontSize = 11, Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
                Foreground = unlocked ? new SolidColorBrush(Color.FromRgb(0xB9, 0xC7, 0xE6)) : new SolidColorBrush(Color.FromRgb(0x67, 0x73, 0x90))
            });
            if (unlocked)
            {
                sp.Children.Add(new TextBlock { Text = "✓  Открыто " + date, FontSize = 10, Margin = new Thickness(0, 10, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x6E, 0xE7, 0xB8)) });
            }
            else if (goal > 1)
            {
                sp.Children.Add(new TextBlock { Text = $"Прогресс: {cur} / {goal}", FontSize = 10, Margin = new Thickness(0, 10, 0, 4), Foreground = new SolidColorBrush(Color.FromRgb(0x8F, 0xA0, 0xC6)) });
                sp.Children.Add(new ProgressBar { Value = Math.Min(cur, goal), Maximum = goal, Height = 4, Background = new SolidColorBrush(Color.FromRgb(0x26, 0x2E, 0x45)), Foreground = new SolidColorBrush(Color.FromRgb(0x7D, 0x5C, 0xFF)), BorderThickness = new Thickness(0) });
            }
            else
            {
                sp.Children.Add(new TextBlock { Text = "Как получить: " + a.Hint, FontSize = 10, Margin = new Thickness(0, 10, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(0x67, 0x73, 0x90)), TextWrapping = TextWrapping.Wrap });
            }
            card.Child = sp;
            AchievementHost.Children.Add(card);
        }
    }

    private void OnAchievementUnlocked(string id)
    {
        var a = AchievementService.ById(id);
        if (a == null) return;
        if (PageAchievements.Visibility == Visibility.Visible) BuildAchievements();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var toast = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x1F, 0x25, 0x42)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x8B, 0x6C, 0xFF)),
                BorderThickness = new Thickness(1.2), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 9, 14, 9), Margin = new Thickness(0, 0, 0, 8),
                MinWidth = 260
            };
            toast.Child = new TextBlock
            {
                Text = $"🏆  {a.Icon}  {a.Title}", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Brushes.White
            };
            AchievementToastHost.Children.Insert(0, toast);
            while (AchievementToastHost.Children.Count > 3) AchievementToastHost.Children.RemoveAt(AchievementToastHost.Children.Count - 1);
            var fade = new DoubleAnimation { From = 1, To = 0, BeginTime = TimeSpan.FromSeconds(3.5), Duration = TimeSpan.FromSeconds(0.5) };
            fade.Completed += (_, _) => AchievementToastHost.Children.Remove(toast);
            toast.BeginAnimation(UIElement.OpacityProperty, fade);
        }));
    }
}
