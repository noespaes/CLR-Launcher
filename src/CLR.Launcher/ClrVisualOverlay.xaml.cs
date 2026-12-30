using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using CLR.Launcher.ViewModels;
using CLR.Launcher.Visuals;

namespace CLR.Launcher;

/// <summary>
/// CLR Visuals — client-side cosmetic ClickGUI, animated effects and draggable HUD
/// shown over a running Minecraft window. Opened with Right Shift. Purely visual:
/// never reads, edits or sends game packets.
/// </summary>
public partial class ClrVisualOverlay : Window
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYUP = 0x0105;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly MainViewModel _vm;
    private readonly ClrVisualsConfig _cfg = ClrVisualsConfig.Load();
    private readonly LowLevelKeyboardProc _hookProc;
    private readonly DispatcherTimer _syncTimer;
    private readonly Dictionary<string, Border> _widgets = new();
    private readonly Dictionary<string, UIElement> _expanded = new();
    private readonly List<Particle> _particles = new();
    private readonly List<Particle> _stars = new();
    private readonly List<double> _fpsHistory = new();
    private readonly Random _rnd = new(2026);

    private IntPtr _hook = IntPtr.Zero;
    private Process? _gameProcess;
    private volatile bool _active;
    private volatile bool _shiftDown;
    private bool _built;
    private bool _editorMode;
    private string _category = ClrVisualsCatalog.Effects;
    private string _filter = "all";
    private string _search = "";
    private string _dragWidget = "";
    private Point _dragOffset;
    private double _time;
    private double _measuredFps = 60;
    private int _frames;
    private double _fpsWindow;
    private double _frameAccum;
    private long _lastTick;
    private Color _accent = Color.FromRgb(0x7D, 0x5C, 0xFF);
    private Color _accent2 = Color.FromRgb(0x4C, 0xC9, 0xFF);

    // Effect layers
    private Border _vignette = null!, _auroraTop = null!, _auroraBottom = null!, _auroraLeft = null!, _auroraRight = null!;
    private Border _chromaLeft = null!, _chromaRight = null!, _scanlines = null!, _grain = null!, _fog = null!, _bloom = null!;
    private Border _frame = null!;
    private Ellipse _pulse = null!, _crosshair = null!;
    private Canvas _particleHost = null!, _starHost = null!;
    private Polyline? _fpsGraph;

    public event Action<string>? VisualEvent;

    public ClrVisualOverlay(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        _hookProc = HookProc;
        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _syncTimer.Tick += SyncTimer_Tick;
    }

    public void Attach(Process gameProcess)
    {
        _gameProcess = gameProcess;
        _active = true;
        if (!_built) { BuildEffectLayers(); BuildHudWidgets(); _built = true; }
        if (!File.Exists(ClrVisualsConfig.ConfigPath)) _cfg.Save();
        UpdateAccent();
        ApplyVisibility();
        EnsureHook();
        try { Show(); } catch { }
        SetClickThrough(true);
        ReturnFocusToGame();
        SyncPosition();
        _lastTick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += RenderTick;
        _syncTimer.Start();
        Notify("CLR Visuals активно · Правый Shift — меню", "✨");
    }

    public void Detach()
    {
        _active = false;
        _syncTimer.Stop();
        CompositionTarget.Rendering -= RenderTick;
        ReleaseHook();
        try { Hide(); } catch { }
        _gameProcess = null;
        MenuLayer.Visibility = Visibility.Collapsed;
        EditorBar.Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;
        Focusable = false;
        _editorMode = false;
    }

    private void EnsureHook()
    {
        if (_hook != IntPtr.Zero) return;
        // Global low-level hooks use the host executable module; GetHINSTANCE can
        // return -1 inside a single-file app, so query kernel32 directly.
        IntPtr hMod = GetModuleHandle(null);
        _hook = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
    }

    private void ReleaseHook()
    {
        var h = _hook;
        _hook = IntPtr.Zero;
        if (h != IntPtr.Zero) { try { UnhookWindowsHookEx(h); } catch { } }
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _active)
        {
            int msg = wParam.ToInt32();
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
            {
                var info = Marshal.PtrToStructure<KeyboardHookStruct>(lParam);
                if (IsRightShift(info))
                {
                    if (!_shiftDown)
                    {
                        _shiftDown = true;
                        try { Dispatcher.BeginInvoke(new Action(ToggleMenu)); } catch { }
                    }
                }
                else if (info.VkCode == 0x1B && (MenuLayer.Visibility == Visibility.Visible || _editorMode))
                {
                    try { Dispatcher.BeginInvoke(new Action(CloseAll)); } catch { }
                }
                else if (info.VkCode == 0x46 && (GetKeyState(0x11) & 0x8000) != 0 && MenuLayer.Visibility == Visibility.Visible)
                {
                    try { Dispatcher.BeginInvoke(new Action(() => { SearchBox.Focus(); SearchBox.SelectAll(); })); } catch { }
                }
            }
            else if (msg == WM_KEYUP || msg == WM_SYSKEYUP)
            {
                var info = Marshal.PtrToStructure<KeyboardHookStruct>(lParam);
                if (IsRightShift(info)) _shiftDown = false;
            }
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static bool IsRightShift(KeyboardHookStruct info)
        => info.VkCode == 0xA1 || (info.VkCode == 0x10 && (info.ScanCode & 0xFF) == 0x36);

    private void ToggleMenu()
    {
        if (!_active) return;
        if (_editorMode) { CloseEditor(); return; }
        bool open = MenuLayer.Visibility != Visibility.Visible;
        MenuLayer.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        IsHitTestVisible = open;
        Focusable = open;
        if (open)
        {
            SetClickThrough(false);
            RenderModuleList();
            RenderThemes();
            RenderProfiles();
            RenderSettings();
            ActivateOverlay();
        }
        else ReturnFocusToGame();
    }

    private void CloseAll()
    {
        if (_editorMode) CloseEditor();
        MenuLayer.Visibility = Visibility.Collapsed;
        IsHitTestVisible = false;
        Focusable = false;
        SetClickThrough(true);
        ReturnFocusToGame();
    }

    private void ActivateOverlay()
    {
        try { Activate(); Focus(); SetForegroundWindow(new WindowInteropHelper(this).Handle); } catch { }
    }

    private void ReturnFocusToGame()
    {
        try
        {
            var hwnd = _gameProcess?.MainWindowHandle ?? IntPtr.Zero;
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
        }
        catch { }
    }

    /// <summary>
    /// Makes mouse events fall through to Minecraft whenever the ClickGUI / HUD editor is closed.
    /// WPF IsHitTestVisible alone does not set the native WS_EX_TRANSPARENT style.
    /// </summary>
    private void SetClickThrough(bool through)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            int desired = through
                ? (ex | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)
                : (ex & ~WS_EX_TRANSPARENT);
            if (desired != ex) SetWindowLong(hwnd, GWL_EXSTYLE, desired);
        }
        catch { }
    }

    private void SyncTimer_Tick(object? sender, EventArgs e)
    {
        if (!_active) return;
        try
        {
            if (_gameProcess == null || _gameProcess.HasExited) { Detach(); return; }
            if (MenuLayer.Visibility != Visibility.Visible && !_editorMode)
            {
                try
                {
                    var fg = GetForegroundWindow();
                    if (fg == new WindowInteropHelper(this).Handle) ReturnFocusToGame();
                }
                catch { }
            }
            SyncPosition();
        }
        catch { Detach(); }
    }

    private void SyncPosition()
    {
        var hwnd = _gameProcess?.MainWindowHandle ?? IntPtr.Zero;
        if (hwnd == IntPtr.Zero) return;
        var rect = new RECT();
        bool ok = DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rect, Marshal.SizeOf<RECT>()) == 0;
        if (!ok) ok = GetWindowRect(hwnd, out rect);
        if (!ok || rect.Right - rect.Left < 200 || rect.Bottom - rect.Top < 200) return;
        double l = rect.Left, t = rect.Top, w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        if (Math.Abs(Left - l) > 1 || Math.Abs(Top - t) > 1 || Math.Abs(Width - w) > 1 || Math.Abs(Height - h) > 1)
        {
            Left = l; Top = t; Width = w; Height = h;
            LayoutWidgets();
        }
    }

    // ---------- Effect layers ----------
    private void BuildEffectLayers()
    {
        _vignette = AddBorder(new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5), RadiusX = 0.7, RadiusY = 0.7,
            GradientStops = { new GradientStop(Colors.Transparent, 0.5), new GradientStop(Color.FromArgb(0x55, 0x0E, 0x14, 0x33), 1) }
        });
        _auroraTop = AddBorder(EdgeBrush(0, 0, 0, 1));
        _auroraBottom = AddBorder(EdgeBrush(0, 1, 0, 0));
        _auroraLeft = AddBorder(EdgeBrush(0, 0, 1, 0));
        _auroraRight = AddBorder(EdgeBrush(1, 0, 0, 0));
        _chromaLeft = AddBorder(new LinearGradientBrush(Color.FromArgb(90, 255, 60, 120), Colors.Transparent, new Point(0, 0), new Point(1, 0)));
        _chromaRight = AddBorder(new LinearGradientBrush(Color.FromArgb(90, 60, 220, 255), Colors.Transparent, new Point(1, 0), new Point(0, 0)));
        _fog = AddBorder(EdgeBrush(0, 1, 0, 0));
        _bloom = AddBorder(new RadialGradientBrush
        {
            Center = new Point(0.5, 0.5), RadiusX = 0.85, RadiusY = 0.85,
            GradientStops = { new GradientStop(Colors.Transparent, 0.55), new GradientStop(Color.FromArgb(0x35, 0x7D, 0x5C, 0xFF), 1) }
        });

        var tile = new DrawingBrush { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 4, 4), ViewportUnits = BrushMappingMode.Absolute };
        var lines = new DrawingGroup();
        lines.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.FromArgb(0x45, 0x00, 0x00, 0x00)), Geometry = new RectangleGeometry(new Rect(0, 0, 4, 1)) });
        tile.Drawing = lines;
        _scanlines = AddBorder(tile);

        var grainTile = new DrawingBrush { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 6, 6), ViewportUnits = BrushMappingMode.Absolute };
        var gd = new DrawingGroup();
        gd.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)), Geometry = new RectangleGeometry(new Rect(1, 1, 1, 1)) });
        gd.Children.Add(new GeometryDrawing { Brush = new SolidColorBrush(Color.FromArgb(0x22, 0x00, 0x00, 0x00)), Geometry = new RectangleGeometry(new Rect(4, 3, 1, 1)) });
        grainTile.Drawing = gd;
        _grain = AddBorder(grainTile);

        _frame = new Border { BorderBrush = new LinearGradientBrush(_accent, _accent2, new Point(0, 0), new Point(1, 1)), BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6), IsHitTestVisible = false };
        EffectsCanvas.Children.Add(_frame);

        _pulse = new Ellipse
        {
            Fill = new RadialGradientBrush { GradientStops = { new GradientStop(Colors.Transparent, 0.35), new GradientStop(Color.FromArgb(0x30, 0x7D, 0x5C, 0xFF), 1) } },
            RenderTransform = new ScaleTransform(1, 1),
            IsHitTestVisible = false
        };
        EffectsCanvas.Children.Add(_pulse);

        _crosshair = new Ellipse { Stroke = new SolidColorBrush(_accent), StrokeThickness = 1.5, Width = 100, Height = 100, IsHitTestVisible = false };
        EffectsCanvas.Children.Add(_crosshair);

        _particleHost = new Canvas { IsHitTestVisible = false };
        _starHost = new Canvas { IsHitTestVisible = false };
        EffectsCanvas.Children.Add(_starHost);
        EffectsCanvas.Children.Add(_particleHost);
    }

    private Border AddBorder(Brush brush)
    {
        var b = new Border { Background = brush, IsHitTestVisible = false };
        EffectsCanvas.Children.Add(b);
        return b;
    }

    private LinearGradientBrush EdgeBrush(double x1, double y1, double x2, double y2)
        => new LinearGradientBrush { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2), GradientStops = { new GradientStop(Color.FromArgb(0x90, _accent.R, _accent.G, _accent.B), 0), new GradientStop(Colors.Transparent, 1) } };

    private void UpdateAccent()
    {
        if (_cfg.Rainbow)
        {
            double h = (_time * 28) % 360;
            _accent = HsvToRgb(h, 0.72, 1.0);
            _accent2 = HsvToRgb((h + 85) % 360, 0.72, 1.0);
        }
        else
        {
            if (ClrVisualsCatalog.Themes.TryGetValue(_cfg.Theme, out var th))
            {
                _accent = ParseColor(th.Primary, _accent);
                _accent2 = ParseColor(th.Secondary, _accent2);
            }
            else
            {
                _accent = ParseColor(_cfg.AccentHex, Color.FromRgb(0x7D, 0x5C, 0xFF));
                _accent2 = Color.FromRgb((byte)(_accent.R / 2 + 80), (byte)(_accent.G / 2 + 150), 255);
            }
        }
        Resources["ClrAccent"] = new SolidColorBrush(_accent);
        Resources["ClrAccent2"] = new SolidColorBrush(_accent2);
        if (!_built) return;
        _auroraTop.Background = EdgeBrush(0, 0, 0, 1);
        _auroraBottom.Background = EdgeBrush(0, 1, 0, 0);
        _auroraLeft.Background = EdgeBrush(0, 0, 1, 0);
        _auroraRight.Background = EdgeBrush(1, 0, 0, 0);
        _fog.Background = EdgeBrush(0, 1, 0, 0);
        _frame.BorderBrush = new LinearGradientBrush(_accent, _accent2, new Point(0, 0), new Point(1, 1));
        _crosshair.Stroke = new SolidColorBrush(_accent);
        foreach (var p in _particles) p.Dot.Fill = new SolidColorBrush(ModuleColor("particles", _accent, _accent2));
        foreach (var s in _stars) s.Dot.Fill = new SolidColorBrush(Color.FromArgb(220, 235, 242, 255));
    }

    private Color ModuleColor(string module, Color fallback1, Color fallback2)
    {
        string hex = _cfg.Combos.TryGetValue(module + ".color", out var c) ? c : "";
        if (hex == "accent2") return fallback2;
        return ParseColor(hex, fallback1);
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try { return (Color)ColorConverter.ConvertFromString(hex); } catch { return fallback; }
    }

    private static Color HsvToRgb(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs((h / 60) % 2 - 1)), m = v - c;
        double r = 0, g = 0, b = 0;
        if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; }
        else if (h < 180) { g = c; b = x; } else if (h < 240) { g = x; b = c; }
        else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    // ---------- HUD widgets ----------
    private void BuildHudWidgets()
    {
        foreach (var m in ClrVisualsCatalog.Modules.Where(x => x.Category == ClrVisualsCatalog.Hud))
        {
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xD0, 0x12, 0x17, 0x29)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x5A, 0x66, 0xA0)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 10, 6),
                RenderTransform = new ScaleTransform(1, 1), RenderTransformOrigin = new Point(0, 0),
                Tag = m.Id, IsHitTestVisible = false, Cursor = Cursors.Hand
            };
            border.MouseLeftButtonDown += Widget_MouseDown;
            border.MouseMove += Widget_MouseMove;
            border.MouseLeftButtonUp += Widget_MouseUp;
            border.MouseRightButtonDown += Widget_RightClick;
            border.MouseWheel += Widget_Wheel;
            var panel = new StackPanel();
            border.Child = panel;

            switch (m.Id)
            {
                case "watermark":
                    var row = new StackPanel { Orientation = Orientation.Horizontal };
                    var img = new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/clr-launcher-icon.png")), Width = 22, Height = 22, Margin = new Thickness(0, 0, 8, 0) };
                    var txt = new StackPanel();
                    txt.Children.Add(new TextBlock { Text = "CLR LAUNCHER", FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Brushes.White });
                    txt.Children.Add(new TextBlock { Text = "avok4do studio · CLR Visuals", FontSize = 9, Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xE8, 0xC9)) });
                    row.Children.Add(img); row.Children.Add(txt); panel.Children.Add(row);
                    break;
                case "fps":
                    panel.Children.Add(new TextBlock { Name = "FpsText", Text = "FPS 60", FontWeight = FontWeights.SemiBold, FontSize = 12, Foreground = Brushes.White });
                    _fpsGraph = new Polyline { Stroke = new SolidColorBrush(_accent2), StrokeThickness = 1.5, Width = 120, Height = 26, Points = new PointCollection() };
                    panel.Children.Add(_fpsGraph);
                    break;
                case "clock":
                    panel.Children.Add(new TextBlock { Name = "ClockText", Text = DateTime.Now.ToString("HH:mm:ss"), FontSize = 12, Foreground = Brushes.White });
                    break;
                case "player":
                    panel.Children.Add(new TextBlock { Name = "PlayerText", Text = "👤 " + _vm.PlayerName, FontSize = 12, Foreground = Brushes.White });
                    break;
                case "modulelist":
                    panel.Children.Add(new TextBlock { Name = "ModuleListText", Text = "CLR Visuals", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0xD8, 0xCE, 0xFF)) });
                    break;
                case "status":
                    panel.Children.Add(new TextBlock { Name = "StatusText", Text = "💠 CLR Visuals · Violet", FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0x9B, 0xCB, 0xFF)) });
                    break;
                case "hotkey":
                    panel.Children.Add(new TextBlock { Text = "Правый Shift — меню CLR Visuals ·Ctrl+F — поиск", FontSize = 10, Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB6, 0xD6)) });
                    break;
                case "notifications":
                    border.Background = Brushes.Transparent;
                    border.BorderThickness = new Thickness(0);
                    border.Padding = new Thickness(0);
                    break;
            }
            _widgets[m.Id] = border;
            HudCanvas.Children.Add(border);
        }
        ApplyVisibility();
        LayoutWidgets();
        UpdateModuleListWidget();
    }

    private void ApplyVisibility()
    {
        if (!_built) return;
        double k = Math.Clamp(_cfg.GlobalIntensity, 0.2, 1.0);
        bool on(string id) => _cfg.IsOn(id);
        Visibility v(bool b) => b ? Visibility.Visible : Visibility.Collapsed;

        EffectsCanvas.Opacity = k;
        _vignette.Visibility = v(on("vignette"));
        _auroraTop.Visibility = _auroraBottom.Visibility = _auroraLeft.Visibility = _auroraRight.Visibility = v(on("aurora"));
        _chromaLeft.Visibility = _chromaRight.Visibility = v(on("chroma"));
        _scanlines.Visibility = v(on("scanlines"));
        _grain.Visibility = v(on("grain"));
        _fog.Visibility = v(on("fog"));
        _bloom.Visibility = v(on("bloom"));
        _frame.Visibility = v(on("frame"));
        _pulse.Visibility = v(on("pulse"));
        _crosshair.Visibility = v(on("crosshair"));
        _particleHost.Visibility = v(on("particles"));
        _starHost.Visibility = v(on("stars"));

        _vignette.Opacity = _cfg.Slider("vignette.opacity", 0.45);
        _scanlines.Opacity = _cfg.Slider("scanlines.opacity", 0.14);
        _grain.Opacity = _cfg.Slider("grain.opacity", 0.12);
        _chromaLeft.Opacity = _chromaRight.Opacity = _cfg.Slider("chroma.intensity", 0.35);
        _fog.Opacity = _cfg.Slider("fog.intensity", 0.35);
        _bloom.Opacity = _cfg.Slider("bloom.intensity", 0.4);
        _frame.BorderThickness = new Thickness(_cfg.Slider("frame.thickness", 2));
        SyncParticles();
        SyncStars();

        foreach (var kv in _widgets)
        {
            bool show = _editorMode || on(kv.Key);
            kv.Value.Visibility = v(show);
            kv.Value.IsHitTestVisible = _editorMode && kv.Key != "notifications";
            kv.Value.Opacity = _editorMode ? 0.9 : 1.0;
            kv.Value.BorderBrush = _editorMode
                ? new SolidColorBrush(_accent)
                : new SolidColorBrush(Color.FromArgb(0x80, 0x5A, 0x66, 0xA0));
            kv.Value.BorderThickness = _editorMode ? new Thickness(1.5) : new Thickness(1);
        }
        UpdateFooter();
        UpdateModuleListWidget();
        UpdateStatusWidget();
    }

    private void LayoutWidgets()
    {
        if (!_built) return;
        double w = Math.Max(Width, 400), h = Math.Max(Height, 300);
        foreach (var kv in _widgets)
        {
            var l = _cfg.Layout(kv.Key);
            double x = Math.Clamp(l.X, 0, 0.95) * w;
            double y = Math.Clamp(l.Y, 0, 0.95) * h;
            Canvas.SetLeft(kv.Value, x);
            Canvas.SetTop(kv.Value, y);
            kv.Value.RenderTransform = new ScaleTransform(l.Scale, l.Scale);
        }
    }

    private void SyncParticles()
    {
        if (!_built) return;
        int target = (int)_cfg.Slider("particles.count", 22);
        var color = ModuleColor("particles", _accent, _accent2);
        while (_particles.Count < target)
        {
            double sz = 2.2 + _rnd.NextDouble() * 3.6;
            var dot = new Ellipse { Width = sz, Height = sz, Fill = new SolidColorBrush(color) };
            _particleHost.Children.Add(dot);
            _particles.Add(new Particle { Dot = dot, X = _rnd.NextDouble(), Y = _rnd.NextDouble(), Speed = 0.012 + _rnd.NextDouble() * 0.025, Drift = (_rnd.NextDouble() - 0.5) * 0.008, Phase = _rnd.NextDouble() * 6.28 });
        }
        while (_particles.Count > target)
        {
            var p = _particles[^1];
            _particleHost.Children.Remove(p.Dot);
            _particles.RemoveAt(_particles.Count - 1);
        }
        foreach (var p in _particles) p.Dot.Fill = new SolidColorBrush(color);
    }

    private void SyncStars()
    {
        if (!_built) return;
        int target = (int)_cfg.Slider("stars.count", 20);
        while (_stars.Count < target)
        {
            double sz = 1.2 + _rnd.NextDouble() * 1.8;
            var dot = new Ellipse { Width = sz, Height = sz, Fill = new SolidColorBrush(Color.FromArgb(220, 235, 242, 255)) };
            _starHost.Children.Add(dot);
            _stars.Add(new Particle { Dot = dot, X = _rnd.NextDouble(), Y = _rnd.NextDouble(), Speed = 0, Drift = 0, Phase = _rnd.NextDouble() * 6.28 });
        }
        while (_stars.Count > target)
        {
            var s = _stars[^1];
            _starHost.Children.Remove(s.Dot);
            _stars.RemoveAt(_stars.Count - 1);
        }
    }

    private void RenderTick(object? sender, EventArgs e)
    {
        if (!_active || !_built) return;
        long now = Stopwatch.GetTimestamp();
        double dt = Math.Min(0.1, (now - _lastTick) / (double)Stopwatch.Frequency);
        _lastTick = now;
        _frames++;
        _fpsWindow += dt;
        _frameAccum += dt;
        if (_frameAccum < 1.0 / 30.0) return;
        dt = _frameAccum;
        _frameAccum = 0;
        if (_fpsWindow >= 0.4)
        {
            _measuredFps = _frames / _fpsWindow;
            _frames = 0; _fpsWindow = 0;
            _fpsHistory.Add(_measuredFps);
            if (_fpsHistory.Count > 48) _fpsHistory.RemoveAt(0);
            var fpsText = FindChild<TextBlock>("FpsText");
            if (fpsText != null) fpsText.Text = $"FPS {_measuredFps:0}";
            var clock = FindChild<TextBlock>("ClockText");
            if (clock != null) clock.Text = DateTime.Now.ToString("HH:mm:ss");
            var player = FindChild<TextBlock>("PlayerText");
            if (player != null) player.Text = "👤 " + _vm.PlayerName;
            if (_fpsGraph != null)
            {
                var pts = new PointCollection();
                double gw = Math.Max(_fpsGraph.Width, 60), gh = Math.Max(_fpsGraph.Height, 20);
                for (int i = 0; i < _fpsHistory.Count; i++)
                {
                    double x = i / 47.0 * gw;
                    double y = gh - Math.Clamp(_fpsHistory[i] / 120.0, 0, 1) * gh;
                    pts.Add(new Point(x, y));
                }
                _fpsGraph.Points = pts;
            }
        }

        bool anim = _cfg.Animations;
        double speed = anim ? Math.Clamp(_cfg.AnimSpeed, 0.2, 2.5) : 0;
        double t = _time;
        if (anim) _time += dt * speed;
        double w = Math.Max(Width, 400), h = Math.Max(Height, 300);

        if (_cfg.Rainbow) { if ((int)(_time * 10) != (int)((_time - dt * speed) * 10)) UpdateAccent(); }

        if (_cfg.IsOn("aurora"))
        {
            double a = _cfg.Slider("aurora.intensity", 0.7) * (0.45 + 0.35 * Math.Sin(t * 1.1));
            _auroraTop.Opacity = a; _auroraBottom.Opacity = a * (0.8 + 0.2 * Math.Cos(t * 0.8));
            _auroraLeft.Opacity = a * 0.7; _auroraRight.Opacity = a * 0.7;
            _auroraTop.Width = w; _auroraBottom.Width = w; _auroraTop.Height = _auroraBottom.Height = Math.Max(90, h * 0.22);
            _auroraLeft.Height = h; _auroraRight.Height = h; _auroraLeft.Width = _auroraRight.Width = Math.Max(90, w * 0.14);
        }
        if (_cfg.IsOn("particles"))
        {
            double ps = _cfg.Slider("particles.speed", 1.0) * speed;
            foreach (var p in _particles)
            {
                if (anim)
                {
                    p.Y -= p.Speed * ps * dt;
                    p.X += p.Drift * ps * dt;
                    if (p.Y < -0.02) { p.Y = 1.02; p.X = _rnd.NextDouble(); }
                    if (p.X < 0 || p.X > 1) p.Drift *= -1;
                }
                Canvas.SetLeft(p.Dot, p.X * w);
                Canvas.SetTop(p.Dot, p.Y * h);
                p.Dot.Opacity = 0.25 + 0.65 * (0.5 + 0.5 * Math.Sin(t * 1.8 + p.Phase));
            }
        }
        if (_cfg.IsOn("stars"))
        {
            double ss = _cfg.Slider("stars.speed", 1.0);
            foreach (var s in _stars)
            {
                Canvas.SetLeft(s.Dot, s.X * w);
                Canvas.SetTop(s.Dot, s.Y * h);
                s.Dot.Opacity = 0.15 + 0.8 * (0.5 + 0.5 * Math.Sin(t * ss * 2.4 + s.Phase));
            }
        }
        if (_cfg.IsOn("frame"))
        {
            _frame.Margin = new Thickness(8);
            _frame.Width = w - 16; _frame.Height = h - 16;
            _frame.Opacity = 0.3 + 0.55 * (0.5 + 0.5 * Math.Sin(t * _cfg.Slider("frame.speed", 1.0) * 1.8));
        }
        if (_cfg.IsOn("pulse"))
        {
            double rad = Math.Max(w, h) * 1.15;
            _pulse.Width = rad; _pulse.Height = rad;
            Canvas.SetLeft(_pulse, (w - rad) / 2);
            Canvas.SetTop(_pulse, (h - rad) / 2);
            double ph = 0.5 + 0.5 * Math.Sin(t * _cfg.Slider("pulse.speed", 0.8) * 2.2);
            _pulse.RenderTransform = new ScaleTransform(0.75 + 0.35 * ph, 0.75 + 0.35 * ph);
            _pulse.Opacity = _cfg.Slider("pulse.intensity", 0.4) * (1 - ph * 0.65);
        }
        if (_cfg.IsOn("crosshair"))
        {
            double sz = _cfg.Slider("crosshair.size", 52);
            _crosshair.Width = sz; _crosshair.Height = sz;
            Canvas.SetLeft(_crosshair, (w - sz) / 2);
            Canvas.SetTop(_crosshair, (h - sz) / 2);
            _crosshair.Opacity = _cfg.Slider("crosshair.intensity", 0.45) * (0.6 + 0.4 * Math.Sin(t * 2.0));
        }
        if (_cfg.IsOn("vignette")) { _vignette.Width = w; _vignette.Height = h; }
        if (_cfg.IsOn("scanlines")) { _scanlines.Width = w; _scanlines.Height = h; }
        if (_cfg.IsOn("grain")) { _grain.Width = w; _grain.Height = h; }
        if (_cfg.IsOn("bloom")) { _bloom.Width = w; _bloom.Height = h; }
        if (_cfg.IsOn("chroma")) { _chromaLeft.Width = _chromaRight.Width = Math.Max(30, w * 0.05); _chromaLeft.Height = _chromaRight.Height = h; }
        if (_cfg.IsOn("fog")) { _fog.Width = w; _fog.Height = Math.Max(100, h * 0.3); _fog.Opacity = _cfg.Slider("fog.intensity", 0.35) * (0.7 + 0.3 * Math.Sin(t * _cfg.Slider("fog.speed", 0.8))); }
    }

    private T? FindChild<T>(string name) where T : DependencyObject
    {
        foreach (var kv in _widgets)
        {
            var found = FindInTree<T>(kv.Value, name);
            if (found != null) return found;
        }
        return null;
    }

    private static T? FindInTree<T>(DependencyObject parent, string name) where T : DependencyObject
    {
        if (parent is T t && parent.GetValue(FrameworkElement.NameProperty) is string n && n == name) return t;
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var res = FindInTree<T>(VisualTreeHelper.GetChild(parent, i), name);
            if (res != null) return res;
        }
        return null;
    }

    // ---------- HUD Editor drag ----------
    private void BtnHudEditor_Click(object sender, RoutedEventArgs e)
    {
        MenuLayer.Visibility = Visibility.Collapsed;
        IsHitTestVisible = true;
        Focusable = true;
        _editorMode = true;
        SetClickThrough(false);
        EditorBar.Visibility = Visibility.Visible;
        ApplyVisibility();
        ActivateOverlay();
        VisualEvent?.Invoke("editor");
        Notify("Редактор HUD открыт", "✏");
    }

    private void BtnEditorDone_Click(object sender, RoutedEventArgs e) => CloseEditor();

    private void CloseEditor()
    {
        _editorMode = false;
        EditorBar.Visibility = Visibility.Collapsed;
        SetClickThrough(true);
        IsHitTestVisible = false;
        Focusable = false;
        _cfg.Save();
        ApplyVisibility();
        ReturnFocusToGame();
        Notify("Расположение HUD сохранено", "✓");
    }

    private void Widget_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_editorMode || sender is not Border b || b.Tag is not string id) return;
        _dragWidget = id;
        _dragOffset = e.GetPosition(HudCanvas);
        _dragOffset.Offset(-Canvas.GetLeft(b), -Canvas.GetTop(b));
        b.CaptureMouse();
        e.Handled = true;
    }

    private void Widget_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_editorMode || sender is not Border b || _dragWidget != b.Tag as string || !b.IsMouseCaptured) return;
        var pos = e.GetPosition(HudCanvas) - _dragOffset;
        double w = Math.Max(Width, 400), h = Math.Max(Height, 300);
        double x = Math.Clamp(pos.X, 0, w - 40), y = Math.Clamp(pos.Y, 0, h - 24);
        if (!Keyboard.IsKeyDown(Key.LeftAlt))
        {
            x = Snap(x, w, b.ActualWidth);
            y = Snap(y, h, b.ActualHeight);
        }
        Canvas.SetLeft(b, x); Canvas.SetTop(b, y);
        var l = _cfg.Layout(_dragWidget);
        l.X = x / w; l.Y = y / h;
        e.Handled = true;
    }

    private static double Snap(double value, double size, double elemSize)
    {
        double[] targets = { 0, 8, size / 2 - elemSize / 2, size - elemSize - 8 };
        foreach (var t in targets)
            if (t >= 0 && Math.Abs(value - t) < 12) return t;
        return Math.Round(value / 8) * 8;
    }

    private void Widget_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border b && b.IsMouseCaptured) b.ReleaseMouseCapture();
        _dragWidget = "";
        _cfg.Save();
    }

    private void Widget_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (!_editorMode || sender is not Border b || b.Tag is not string id) return;
        if (ClrVisualsCatalog.DefaultLayouts.TryGetValue(id, out var def))
        {
            var l = _cfg.Layout(id);
            l.X = def.X; l.Y = def.Y; l.Scale = def.Scale;
            LayoutWidgets(); _cfg.Save();
            Notify("Виджет сброшен", "↺");
        }
        e.Handled = true;
    }

    private void Widget_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (!_editorMode || sender is not Border b || b.Tag is not string id) return;
        var l = _cfg.Layout(id);
        l.Scale = Math.Clamp(l.Scale + (e.Delta > 0 ? 0.05 : -0.05), 0.6, 1.6);
        LayoutWidgets(); _cfg.Save();
        e.Handled = true;
    }

    // ---------- ClickGUI views ----------
    private void SetView(string nav, string view)
    {
        NavEffects.Style = nav == "effects" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        NavHud.Style = nav == "hud" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        NavPlayer.Style = nav == "player" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        NavThemes.Style = nav == "themes" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        NavProfiles.Style = nav == "profiles" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        NavSettings.Style = nav == "settings" ? (Style)FindResource("ActiveSideBtn") : (Style)FindResource("SideBtn");
        bool mods = view == "modules";
        ViewModules.Visibility = mods ? Visibility.Visible : Visibility.Collapsed;
        ViewThemes.Visibility = view == "themes" ? Visibility.Visible : Visibility.Collapsed;
        ViewProfiles.Visibility = view == "profiles" ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
        if (mods) { _category = nav; RenderModuleList(); }
    }

    private void NavEffects_Click(object sender, RoutedEventArgs e) => SetView(ClrVisualsCatalog.Effects, "modules");
    private void NavHud_Click(object sender, RoutedEventArgs e) => SetView(ClrVisualsCatalog.Hud, "modules");
    private void NavPlayer_Click(object sender, RoutedEventArgs e) => SetView(ClrVisualsCatalog.Player, "modules");
    private void NavThemes_Click(object sender, RoutedEventArgs e) => SetView("themes", "themes");
    private void NavProfiles_Click(object sender, RoutedEventArgs e) => SetView("profiles", "profiles");
    private void NavSettings_Click(object sender, RoutedEventArgs e) => SetView("settings", "settings");
    private void BtnClose_Click(object sender, RoutedEventArgs e) => CloseAll();

    private void ChipAll_Click(object sender, RoutedEventArgs e) => SetFilter("all");
    private void ChipOn_Click(object sender, RoutedEventArgs e) => SetFilter("on");
    private void ChipFav_Click(object sender, RoutedEventArgs e) => SetFilter("fav");

    private void SetFilter(string f)
    {
        _filter = f;
        ChipAll.Style = f == "all" ? (Style)FindResource("ActChipBtn") : (Style)FindResource("ChipBtn");
        ChipOn.Style = f == "on" ? (Style)FindResource("ActChipBtn") : (Style)FindResource("ChipBtn");
        ChipFav.Style = f == "fav" ? (Style)FindResource("ActChipBtn") : (Style)FindResource("ChipBtn");
        RenderModuleList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _search = SearchBox.Text.Trim();
        RenderModuleList();
    }

    private void SearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Text == "") { SearchBox.Tag = null; }
    }

    private void SearchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (SearchBox.Text == "") SearchBox.Tag = "Поиск модулей (Ctrl+F)...";
    }

    private void RenderModuleList()
    {
        _expanded.Clear();
        ViewModules.Children.Clear();
        var list = ClrVisualsCatalog.Modules.Where(m =>
            (string.IsNullOrEmpty(_search) ? m.Category == _category :
                m.Name.Contains(_search, StringComparison.OrdinalIgnoreCase) || m.Desc.Contains(_search, StringComparison.OrdinalIgnoreCase)) &&
            (_filter == "all" || (_filter == "on" && _cfg.IsOn(m.Id)) || (_filter == "fav" && _cfg.Favorites.TryGetValue(m.Id, out bool f) && f)));

        foreach (var m in list)
        {
            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1A, 0x22, 0x38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0x31, 0x3C, 0x5A)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 0, 8)
            };
            var outer = new StackPanel();
            card.Child = outer;

            var grid = new Grid { Margin = new Thickness(10, 9, 10, 9) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });

            bool fav = _cfg.Favorites.TryGetValue(m.Id, out bool fv) && fv;
            var star = new Button
            {
                Content = fav ? "★" : "☆", FontSize = 16,
                Foreground = fav ? new SolidColorBrush(_accent2) : new SolidColorBrush(Color.FromRgb(0x6C, 0x79, 0x9B)),
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center, Tag = m.Id, ToolTip = "В избранное"
            };
            star.Click += Star_Click;
            Grid.SetColumn(star, 0);
            grid.Children.Add(star);

            var cb = new CheckBox
            {
                IsChecked = _cfg.IsOn(m.Id), VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold,
                Cursor = Cursors.Hand, Tag = m.Id
            };
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = m.Icon + "  " + m.Name, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = m.Desc, Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xA1, 0xC4)), FontSize = 11, Margin = new Thickness(0, 2, 0, 0) });
            cb.Content = text;
            cb.Checked += Module_Toggled;
            cb.Unchecked += Module_Toggled;
            Grid.SetColumn(cb, 1);
            grid.Children.Add(cb);

            var sw = new Border { Width = 40, Height = 22, CornerRadius = new CornerRadius(11), Background = _cfg.IsOn(m.Id) ? new SolidColorBrush(_accent) : new SolidColorBrush(Color.FromRgb(0x38, 0x41, 0x5A)), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            sw.Child = new Ellipse { Width = 16, Height = 16, Fill = Brushes.White, HorizontalAlignment = _cfg.IsOn(m.Id) ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = _cfg.IsOn(m.Id) ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0) };
            Grid.SetColumn(sw, 2);
            grid.Children.Add(sw);

            var expand = new Button { Content = "▾", Foreground = new SolidColorBrush(Color.FromRgb(0x9B, 0xA8, 0xCC)), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Cursor = Cursors.Hand, Tag = m.Id, VerticalAlignment = VerticalAlignment.Center };
            expand.Click += Expand_Click;
            Grid.SetColumn(expand, 3);
            grid.Children.Add(expand);
            outer.Children.Add(grid);

            var settingsPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(38, 0, 14, 12) };
            BuildModuleSettings(m, settingsPanel);
            outer.Children.Add(settingsPanel);
            ViewModules.Children.Add(card);
            _expanded[m.Id] = settingsPanel;
        }
        UpdateFooter();
    }

    private void BuildModuleSettings(VisualModule m, StackPanel host)
    {
        if (m.Sliders != null)
        {
            foreach (var s in m.Sliders)
            {
                string key = m.Id + "." + s.Key;
                double val = _cfg.Slider(key, s.Default);
                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                row.Children.Add(new TextBlock { Text = s.Label, Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xBD, 0xDE)), FontSize = 11, VerticalAlignment = VerticalAlignment.Center });
                var lbl = new TextBlock { Text = val.ToString("0.##", CultureInfo.InvariantCulture) + s.Suffix, Foreground = new SolidColorBrush(_accent2), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(lbl, 1);
                row.Children.Add(lbl);
                host.Children.Add(row);
                var sl = new Slider { Minimum = s.Min, Maximum = s.Max, Value = val, Margin = new Thickness(0, 0, 0, 6) };
                sl.ValueChanged += (_, ev) =>
                {
                    _cfg.Sliders[key] = ev.NewValue;
                    lbl.Text = ev.NewValue.ToString("0.##", CultureInfo.InvariantCulture) + s.Suffix;
                    ApplyVisibility();
                    _cfg.Save();
                };
                host.Children.Add(sl);
            }
        }
        if (m.Combos != null)
        {
            foreach (var c in m.Combos)
            {
                string key = m.Id + "." + c.Key;
                var cb = new ComboBox { ItemsSource = c.Options, SelectedIndex = Math.Clamp(Array.IndexOf(c.Options, _cfg.Combo(key, c.Options[c.Default])), 0, c.Options.Length - 1), Width = 180, Margin = new Thickness(0, 4, 0, 6), FontSize = 12 };
                cb.SelectionChanged += (_, _) => { _cfg.Combos[key] = cb.SelectedItem?.ToString() ?? c.Options[0]; _cfg.Save(); };
                host.Children.Add(new TextBlock { Text = c.Label, Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xBD, 0xDE)), FontSize = 11 });
                host.Children.Add(cb);
            }
        }
        if (m.HasColor)
        {
            string key = m.Id + ".color";
            string current = _cfg.Combos.TryGetValue(key, out var cc) ? cc : "accent";
            host.Children.Add(new TextBlock { Text = "Цвет", Foreground = new SolidColorBrush(Color.FromRgb(0xB0, 0xBD, 0xDE)), FontSize = 11, Margin = new Thickness(0, 4, 0, 4) });
            var colors = new WrapPanel();
            var presets = new (string Label, string Hex)[]
            {
                ("accent", "#7D5CFF"), ("accent2", "#4CC9FF"), ("#FF5DA2", "#FF5DA2"),
                ("#37E6A8", "#37E6A8"), ("#FFB35C", "#FFB35C"), ("#FFFFFF", "#FFFFFF")
            };
            foreach (var pr in presets)
            {
                var chip = new Button
                {
                    Width = 24, Height = 24, Margin = new Thickness(0, 0, 6, 4), Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(ParseColor(pr.Hex, _accent)),
                    BorderBrush = current == pr.Label ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x3A, 0x46, 0x66)),
                    BorderThickness = new Thickness(current == pr.Label ? 2 : 1), Tag = pr.Label, ToolTip = pr.Label
                };
                chip.Click += (_, _) =>
                {
                    _cfg.Combos[key] = pr.Label;
                    ApplyVisibility(); UpdateAccent(); _cfg.Save();
                    RenderModuleList();
                };
                colors.Children.Add(chip);
            }
            host.Children.Add(colors);
        }
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id)
        {
            bool nv = !(_cfg.Favorites.TryGetValue(id, out bool cur) && cur);
            _cfg.Favorites[id] = nv;
            b.Content = nv ? "★" : "☆";
            b.Foreground = nv ? new SolidColorBrush(_accent2) : new SolidColorBrush(Color.FromRgb(0x6C, 0x79, 0x9B));
            _cfg.Save();
            if (_filter == "fav") RenderModuleList();
        }
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string id && _expanded.TryGetValue(id, out var panel))
        {
            bool show = panel.Visibility != Visibility.Visible;
            panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            b.Content = show ? "▴" : "▾";
        }
    }

    private void Module_Toggled(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox cb && cb.Tag is string id)
        {
            bool on = cb.IsChecked == true;
            _cfg.SetOn(id, on);
            if (cb.Parent is Grid g)
            {
                foreach (var child in g.Children)
                    if (child is Border sw && sw.Child is Ellipse kn)
                    {
                        sw.Background = new SolidColorBrush(on ? _accent : Color.FromRgb(0x38, 0x41, 0x5A));
                        kn.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                        kn.Margin = on ? new Thickness(0, 0, 3, 0) : new Thickness(3, 0, 0, 0);
                    }
            }
            ApplyVisibility();
            _cfg.Save();
            VisualEvent?.Invoke("module");
            var name = ClrVisualsCatalog.Modules.FirstOrDefault(x => x.Id == id)?.Name ?? id;
            Notify($"{name}: {(on ? "вкл" : "выкл")}", on ? "✨" : "◌");
            if (_filter == "on") RenderModuleList();
        }
    }

    private void UpdateFooter()
    {
        int total = ClrVisualsCatalog.Modules.Length;
        int on = ClrVisualsCatalog.Modules.Count(m => _cfg.IsOn(m.Id));
        FooterStats.Text = $"Модулей: {total} · Вкл: {on}";
    }

    private void UpdateModuleListWidget()
    {
        var tb = FindChild<TextBlock>("ModuleListText");
        if (tb == null) return;
        var active = ClrVisualsCatalog.Modules.Where(m => _cfg.IsOn(m.Id) && m.Category == ClrVisualsCatalog.Effects).ToList();
        tb.Text = "CLR VISUALS\n" + string.Join("\n", active.Select(m => "  " + m.Icon + " " + m.Name));
    }

    private void UpdateStatusWidget()
    {
        var tb = FindChild<TextBlock>("StatusText");
        if (tb != null) tb.Text = $"💠 CLR Visuals · {(_cfg.Rainbow ? "Радуга" : _cfg.Theme)}";
    }

    private void RenderThemes()
    {
        ThemeHost.Children.Clear();
        ThemeHost.Children.Add(new TextBlock { Text = "Темы оформления", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var kv in ClrVisualsCatalog.Themes)
        {
            var card = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1A, 0x22, 0x38)), BorderBrush = _cfg.Theme == kv.Key && !_cfg.Rainbow ? new SolidColorBrush(_accent) : new SolidColorBrush(Color.FromArgb(0xE6, 0x31, 0x3C, 0x5A)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 8) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = kv.Value.Name, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            var sw = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 8) };
            sw.Children.Add(new Border { Width = 60, Height = 14, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(ParseColor(kv.Value.Primary, _accent)), Margin = new Thickness(0, 0, 8, 0) });
            sw.Children.Add(new Border { Width = 60, Height = 14, CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(ParseColor(kv.Value.Secondary, _accent2)) });
            sp.Children.Add(sw);
            var btn = new Button { Content = _cfg.Theme == kv.Key && !_cfg.Rainbow ? "✓ Выбрана" : "Применить", Style = (Style)FindResource("SmallBtn"), HorizontalAlignment = HorizontalAlignment.Left };
            btn.Click += (_, _) => { _cfg.Theme = kv.Key; _cfg.Rainbow = false; _cfg.AccentHex = kv.Value.Primary; UpdateAccent(); ApplyVisibility(); _cfg.Save(); RenderThemes(); Notify("Тема: " + kv.Value.Name, "🎨"); };
            sp.Children.Add(btn);
            card.Child = sp;
            ThemeHost.Children.Add(card);
        }
        var rainbow = new CheckBox { Content = "🌈  Радужная тема (переливание акцента)", IsChecked = _cfg.Rainbow, Foreground = Brushes.White, Margin = new Thickness(2, 8, 0, 8) };
        rainbow.Checked += (_, _) => { _cfg.Rainbow = true; UpdateAccent(); _cfg.Save(); };
        rainbow.Unchecked += (_, _) => { _cfg.Rainbow = false; UpdateAccent(); _cfg.Save(); };
        ThemeHost.Children.Add(rainbow);

        ThemeHost.Children.Add(new TextBlock { Text = "Свой акцент (HEX)", Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB6, 0xD6)), FontSize = 12, Margin = new Thickness(0, 10, 0, 6) });
        var hexBox = new TextBox { Text = _cfg.AccentHex, Style = (Style)FindResource("DarkText"), Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
        ThemeHost.Children.Add(hexBox);
        var applyHex = new Button { Content = "Применить цвет", Style = (Style)FindResource("SmallBtn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
        applyHex.Click += (_, _) =>
        {
            var c = ParseColor(hexBox.Text, _accent);
            _cfg.AccentHex = "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
            _cfg.Theme = "Custom"; _cfg.Rainbow = false;
            UpdateAccent(); ApplyVisibility(); _cfg.Save(); RenderThemes();
        };
        ThemeHost.Children.Add(applyHex);
    }

    private void RenderProfiles()
    {
        ProfileHost.Children.Clear();
        ProfileHost.Children.Add(new TextBlock { Text = "Профили CLR Visuals", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        var nameBox = new TextBox { Style = (Style)FindResource("DarkText"), Width = 220, Text = "Мой профиль" };
        var save = new Button { Content = "💾  Сохранить", Style = (Style)FindResource("SmallBtn"), Margin = new Thickness(8, 0, 0, 0) };
        save.Click += (_, _) =>
        {
            string nm = nameBox.Text.Trim();
            if (nm.Length == 0) return;
            _cfg.Profiles.RemoveAll(p => p.Name == nm);
            _cfg.Profiles.Insert(0, new ClrVisualsProfile { Name = nm, Data = _cfg.SnapshotJson(), CreatedAt = DateTime.Now.ToString("dd.MM.yyyy HH:mm") });
            _cfg.Save(); RenderProfiles();
            VisualEvent?.Invoke("profile");
            Notify("Профиль сохранён: " + nm, "📁");
        };
        row.Children.Add(nameBox); row.Children.Add(save);
        ProfileHost.Children.Add(row);

        if (_cfg.Profiles.Count == 0)
            ProfileHost.Children.Add(new TextBlock { Text = "Пока нет сохранённых профилей.", Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xA1, 0xC4)), FontSize = 12 });
        foreach (var prof in _cfg.Profiles)
        {
            var card = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1A, 0x22, 0x38)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xE6, 0x31, 0x3C, 0x5A)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 0, 0, 8) };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = prof.Name, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            sp.Children.Add(new TextBlock { Text = prof.CreatedAt, Foreground = new SolidColorBrush(Color.FromRgb(0x93, 0xA1, 0xC4)), FontSize = 10, Margin = new Thickness(0, 2, 0, 8) });
            var btns = new StackPanel { Orientation = Orientation.Horizontal };
            var load = new Button { Content = "Загрузить", Style = (Style)FindResource("SmallBtn") };
            load.Click += (_, _) => { _cfg.ApplySnapshot(prof.Data); UpdateAccent(); ApplyVisibility(); LayoutWidgets(); _cfg.Save(); RenderModuleList(); RenderThemes(); Notify("Профиль загружен: " + prof.Name, "✓"); };
            var del = new Button { Content = "Удалить", Style = (Style)FindResource("SmallBtn"), Margin = new Thickness(8, 0, 0, 0) };
            del.Click += (_, _) => { _cfg.Profiles.Remove(prof); _cfg.Save(); RenderProfiles(); };
            btns.Children.Add(load); btns.Children.Add(del);
            sp.Children.Add(btns);
            card.Child = sp;
            ProfileHost.Children.Add(card);
        }
    }

    private void RenderSettings()
    {
        SettingsHost.Children.Clear();
        SettingsHost.Children.Add(new TextBlock { Text = "Настройки CLR Visuals", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) });

        AddSettingSlider(SettingsHost, "Общая интенсивность", 0.2, 1.0, _cfg.GlobalIntensity, v => { _cfg.GlobalIntensity = v; ApplyVisibility(); });
        AddSettingSlider(SettingsHost, "Скорость анимаций", 0.2, 2.5, _cfg.AnimSpeed, v => { _cfg.AnimSpeed = v; });

        var anim = new CheckBox { Content = "Анимированные эффекты", IsChecked = _cfg.Animations, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 12) };
        anim.Checked += (_, _) => { _cfg.Animations = true; _cfg.Save(); };
        anim.Unchecked += (_, _) => { _cfg.Animations = false; _cfg.Save(); };
        SettingsHost.Children.Add(anim);

        var info = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x16, 0x25, 0x2C)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x90, 0x37, 0xE6, 0xA8)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12), Margin = new Thickness(0, 4, 0, 12) };
        info.Child = new TextBlock
        {
            Text = "Правый Shift — открыть / закрыть меню\nCtrl+F — поиск модулей  ·  Esc — закрыть\nРедактор HUD: ЛКМ — двигать, колесо — размер, ПКМ — сброс, Alt — без привязки\n\nВсе модули клиентские и декоративные: они не читают и не отправляют пакеты, не влияют на геймплей и безопасны на любых серверах.",
            FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0xE8, 0xD2)), TextWrapping = TextWrapping.Wrap, LineHeight = 18
        };
        SettingsHost.Children.Add(info);

        var reset = new Button { Content = "↺  Сбросить все настройки CLR Visuals", Style = (Style)FindResource("SmallBtn"), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) =>
        {
            var fresh = new ClrVisualsConfig();
            foreach (var m in ClrVisualsCatalog.Modules) fresh.Modules[m.Id] = m.DefaultOn;
            _cfg.Theme = fresh.Theme; _cfg.Rainbow = false; _cfg.AccentHex = fresh.AccentHex;
            _cfg.GlobalIntensity = fresh.GlobalIntensity; _cfg.AnimSpeed = fresh.AnimSpeed; _cfg.Animations = true;
            _cfg.Modules = fresh.Modules; _cfg.Sliders.Clear(); _cfg.Combos.Clear(); _cfg.Favorites.Clear();
            _cfg.Widgets.Clear();
            _cfg.Save();
            UpdateAccent(); ApplyVisibility(); LayoutWidgets();
            RenderModuleList(); RenderSettings(); RenderThemes();
            Notify("Настройки сброшены", "↺");
        };
        SettingsHost.Children.Add(reset);
    }

    private void AddSettingSlider(StackPanel host, string label, double min, double max, double value, Action<double> onChanged)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.Children.Add(new TextBlock { Text = label, Foreground = new SolidColorBrush(Color.FromRgb(0xC2, 0xCE, 0xEA)), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        var val = new TextBlock { Text = value.ToString("0.##", CultureInfo.InvariantCulture) + "×", Foreground = new SolidColorBrush(_accent2), HorizontalAlignment = HorizontalAlignment.Right, FontSize = 12 };
        Grid.SetColumn(val, 1); row.Children.Add(val);
        host.Children.Add(row);
        var sl = new Slider { Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 0, 0, 10) };
        sl.ValueChanged += (_, ev) => { val.Text = ev.NewValue.ToString("0.##", CultureInfo.InvariantCulture) + "×"; onChanged(ev.NewValue); _cfg.Save(); };
        host.Children.Add(sl);
    }

    private void Notify(string message, string icon)
    {
        if (!_cfg.IsOn("notifications") && !_editorMode) return;
        var toast = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x16, 0x1D, 0x33)),
            BorderBrush = new SolidColorBrush(_accent), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 0, 6)
        };
        toast.Child = new TextBlock { Text = icon + "  " + message, Foreground = Brushes.White, FontSize = 12 };
        ToastHost.Children.Insert(0, toast);
        while (ToastHost.Children.Count > 4) ToastHost.Children.RemoveAt(ToastHost.Children.Count - 1);
        var fade = new DoubleAnimation { From = 1, To = 0, BeginTime = TimeSpan.FromSeconds(3.2), Duration = TimeSpan.FromSeconds(0.5) };
        fade.Completed += (_, _) => ToastHost.Children.Remove(toast);
        toast.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private sealed class Particle
    {
        public Ellipse Dot = null!;
        public double X, Y, Speed, Drift, Phase;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    private static extern short GetKeyState(int nVirtKey);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
