using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using CLR.Launcher.Auth;
using CLR.Launcher.Models;
using CLR.Launcher.Services;

namespace CLR.Launcher.ViewModels;

public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        CommandManager.InvalidateRequerySuggested();
        return true;
    }
}

public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;
    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) { _execute = execute; _canExecute = canExecute; }
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public event EventHandler? CanExecuteChanged { add { CommandManager.RequerySuggested += value; } remove { CommandManager.RequerySuggested -= value; } }
    public void RaiseCanExecuteChanged() => CommandManager.InvalidateRequerySuggested();
}

public class MainViewModel : ViewModelBase
{
    private readonly VersionService _versionService = new();
    private readonly InstallService _installService;
    private readonly LoaderService _loaderService = new();
    private readonly ModrinthService _modrinth = new();
    private readonly CrashLogService _crashService = new();
    private readonly JavaService _javaService = new();
    private readonly SettingsService _settingsService = new();
    private readonly MicrosoftAuthService _msAuth = new();
    private readonly ElyByAuthService _elyAuth = new();
    private readonly FpsBoostService _fpsService = new();
    private readonly ClrAccountService _clr = new();
    private CancellationTokenSource? _cts;

    public ObservableCollection<MinecraftVersionInfo> Versions { get; } = new();
    private List<MinecraftVersionInfo> _allVersions = new();

    private string _preferredVersionId = "";

    private MinecraftVersionInfo? _selectedVersion;
    public MinecraftVersionInfo? SelectedVersion
    {
        get => _selectedVersion;
        set
        {
            if (Set(ref _selectedVersion, value))
            {
                if (value != null) _preferredVersionId = value.Id;
                OnPropertyChanged(nameof(CanLaunch));
                _ = LoadLoaderVersionsAsync();
            }
        }
    }

    private int _loaderKindIndex; // 0 vanilla, 1 fabric, 2 forge, 3 neoforge
    public int LoaderKindIndex
    {
        get => _loaderKindIndex;
        set
        {
            if (Set(ref _loaderKindIndex, value))
            {
                OnPropertyChanged(nameof(SelectedLoaderKind));
                OnPropertyChanged(nameof(IsModdedLoader));
                _ = LoadLoaderVersionsAsync();
            }
        }
    }
    public LoaderKind SelectedLoaderKind => (LoaderKind)Math.Clamp(LoaderKindIndex, 0, 3);
    public bool IsModdedLoader => SelectedLoaderKind != LoaderKind.None;

    public ObservableCollection<LoaderVersion> LoaderVersions { get; } = new();
    private LoaderVersion? _selectedLoaderVersion;
    public LoaderVersion? SelectedLoaderVersion { get => _selectedLoaderVersion; set => Set(ref _selectedLoaderVersion, value); }

    private string _playerName = "Player";
    public string PlayerName { get => _playerName; set => Set(ref _playerName, value); }

    private string _status = "Готов.";
    public string Status { get => _status; set => Set(ref _status, value); }

    private double _progress;
    public double Progress { get => _progress; set => Set(ref _progress, value); }

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; set { Set(ref _isBusy, value); OnPropertyChanged(nameof(CanLaunch)); CommandManager.InvalidateRequerySuggested(); } }

    private bool _showSnapshots;
    public bool ShowSnapshots { get => _showSnapshots; set { if (Set(ref _showSnapshots, value)) ApplyFilter(); } }
    private bool _showOld;
    public bool ShowOld { get => _showOld; set { if (Set(ref _showOld, value)) ApplyFilter(); } }

    private string _javaPath = "";
    public string JavaPath { get => _javaPath; set => Set(ref _javaPath, value); }
    private string _gameDir = "";
    public string GameDir { get => _gameDir; set => Set(ref _gameDir, value); }
    private int _maxMemory = 4096;
    public int MaxMemory { get => _maxMemory; set => Set(ref _maxMemory, value); }

    private string _authMode = "offline";
    public string AuthMode
    {
        get => _authMode;
        set { Set(ref _authMode, value); OnPropertyChanged(nameof(IsMicrosoft)); OnPropertyChanged(nameof(IsElyby)); OnPropertyChanged(nameof(IsClr)); OnPropertyChanged(nameof(IsOffline)); OnPropertyChanged(nameof(IsExternalAccount)); }
    }
    public bool IsMicrosoft => AuthMode == "microsoft";
    public bool IsElyby => AuthMode == "elyby";
    public bool IsClr => AuthMode == "clr";
    public bool IsExternalAccount => IsElyby || IsClr;
    public bool IsOffline => AuthMode == "offline";
    private string _msStatus = "Не выполнен вход.";
    public string MsStatus { get => _msStatus; set => Set(ref _msStatus, value); }
    private string _msClientId = "";
    public string MsClientId { get => _msClientId; set => Set(ref _msClientId, value); }
    private string _elyStatus = "Не выполнен вход.";
    public string ElyStatus { get => _elyStatus; set => Set(ref _elyStatus, value); }
    private string _elyLoginInput = "";
    public string ElyLoginInput { get => _elyLoginInput; set => Set(ref _elyLoginInput, value); }
    private string _elyPasswordInput = "";
    public string ElyPasswordInput { get => _elyPasswordInput; set => Set(ref _elyPasswordInput, value); }
    private string _elyTotpInput = "";
    public string ElyTotpInput { get => _elyTotpInput; set => Set(ref _elyTotpInput, value); }
    private bool _elyTotpVisible;
    public bool ElyTotpVisible { get => _elyTotpVisible; set => Set(ref _elyTotpVisible, value); }

    public ObservableCollection<AccountEntry> Accounts { get; } = new();
    private AccountEntry? _selectedAccount;
    public AccountEntry? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (Set(ref _selectedAccount, value))
            {
                Settings.ActiveAccountId = value?.Id ?? "";
                if (value != null)
                {
                    AuthMode = value.Type;
                    PlayerName = value.Username;
                    MsStatus = value.Type == "microsoft" ? $"Вход выполнен: {value.Username}" : "Не выполнен вход.";
                    ElyStatus = value.Type == "elyby" ? $"Ely.by: {value.Username}" : "Не выполнен вход.";
                    if (value.Type == "clr") ClrStatus = $"CLR: {value.Username}";
                }
            }
        }
    }
    public string ActiveAccountBadge => SelectedAccount?.Badge ?? "⬜";
    public string ActiveAccountType => SelectedAccount?.DisplayType ?? "Офлайн";

    private bool _fpsBoostEnabled;
    public bool FpsBoostEnabled { get => _fpsBoostEnabled; set => Set(ref _fpsBoostEnabled, value); }
    private bool _clrVisualsEnabled = true;
    public bool ClrVisualsEnabled { get => _clrVisualsEnabled; set { if (Set(ref _clrVisualsEnabled, value)) OnPropertyChanged(nameof(ClrVisualsStatus)); } }
    public string ClrVisualsStatus => ClrVisualsEnabled ? "✨  CLR Visuals: ВКЛ" : "✨  CLR Visuals: ВЫКЛ";
    public event Action<Process>? GameStarted;
    private string _fpsStatus = "Оптимизационные моды и JVM-флаги подбираются под вашу версию и лоадер.";
    public string FpsStatus { get => _fpsStatus; set => Set(ref _fpsStatus, value); }
    private bool _isFpsBusy;
    public bool IsFpsBusy { get => _isFpsBusy; set => Set(ref _isFpsBusy, value); }

    public ObservableCollection<InstanceProfile> Instances { get; } = new();
    private InstanceProfile? _selectedInstance;
    public InstanceProfile? SelectedInstance { get => _selectedInstance; set => Set(ref _selectedInstance, value); }
    public string ActiveInstanceName => Instances.FirstOrDefault(i => i.Id == Settings.ActiveInstanceId)?.Name ?? "Без сборки";

    // CLR account (avok4dostudio.ru): skins, friends, invites
    private string _clrLoginInput = "";
    public string ClrLoginInput { get => _clrLoginInput; set => Set(ref _clrLoginInput, value); }
    private string _clrEmailInput = "";
    public string ClrEmailInput { get => _clrEmailInput; set => Set(ref _clrEmailInput, value); }
    private string _clrPasswordInput = "";
    public string ClrPasswordInput { get => _clrPasswordInput; set => Set(ref _clrPasswordInput, value); }
    private string _clrStatus = "Войдите или создайте аккаунт CLR на avok4dostudio.ru.";
    public string ClrStatus { get => _clrStatus; set => Set(ref _clrStatus, value); }
    public bool ClrLoggedIn => !string.IsNullOrWhiteSpace(Settings.ClrToken);
    public bool ClrLoggedOut => !ClrLoggedIn;
    public Models.ClrProfile? ClrProfile { get; private set; }
    public string? ClrSkinPreview { get; private set; }
    public ObservableCollection<Models.ClrProfile> ClrFriends { get; } = new();
    public ObservableCollection<Models.ClrRequest> ClrRequests { get; } = new();
    private Models.ClrProfile? _selectedClrFriend;
    public Models.ClrProfile? SelectedClrFriend { get => _selectedClrFriend; set => Set(ref _selectedClrFriend, value); }
    private Models.ClrRequest? _selectedClrRequest;
    public Models.ClrRequest? SelectedClrRequest { get => _selectedClrRequest; set => Set(ref _selectedClrRequest, value); }
    private string _clrFriendQuery = "";
    public string ClrFriendQuery { get => _clrFriendQuery; set => Set(ref _clrFriendQuery, value); }
    private string _clrInviteServer = "";
    public string ClrInviteServer { get => _clrInviteServer; set => Set(ref _clrInviteServer, value); }
    private string _clrFriendsHint = "Друзья играют через CLR Launcher — статус обновляется автоматически.";
    public string ClrFriendsHint { get => _clrFriendsHint; set => Set(ref _clrFriendsHint, value); }

    // First-run setup
    private bool _setupVisible;
    public bool SetupVisible { get => _setupVisible; set => Set(ref _setupVisible, value); }
    private int _setupStep;
    public int SetupStep { get => _setupStep; set { Set(ref _setupStep, value); OnPropertyChanged(nameof(SetupStepText)); } }
    public string SetupStepText => SetupStep switch
    {
        0 => "Шаг 1 из 3 · Аккаунт",
        1 => "Шаг 2 из 3 · Игра и производительность",
        _ => "Шаг 3 из 3 · Готово к запуску"
    };
    public string SetupClrSummary => ClrLoggedIn ? $"CLR аккаунт: {Settings.ClrUsername}" : "CLR аккаунт: не подключён (офлайн)";
    private string _setupNickname = "Player";
    public string SetupNickname { get => _setupNickname; set => Set(ref _setupNickname, value); }
    private int _setupLoaderKindIndex = 1;
    public int SetupLoaderKindIndex { get => _setupLoaderKindIndex; set => Set(ref _setupLoaderKindIndex, value); }
    private int _setupMemory = 4096;
    public int SetupMemory { get => _setupMemory; set => Set(ref _setupMemory, value); }
    private bool _setupInstallFps = true;
    public bool SetupInstallFps { get => _setupInstallFps; set => Set(ref _setupInstallFps, value); }

    public bool CanLaunch => !IsBusy && SelectedVersion != null && (!IsModdedLoader || SelectedLoaderVersion != null);
    public LauncherSettings Settings { get; private set; } = new();

    // Achievements
    public event Action<string>? AchievementUnlocked;
    public int UnlockedCount => Settings.Achievements.Count;
    public int TotalAchievements => AchievementService.All.Length;
    public string AchievementSummary => $"{UnlockedCount} / {TotalAchievements}";
    public bool UnlockAchievement(string id)
    {
        if (!AchievementService.Unlock(Settings.Achievements, id)) return false;
        Save();
        AchievementUnlocked?.Invoke(id);
        OnPropertyChanged(nameof(UnlockedCount));
        OnPropertyChanged(nameof(TotalAchievements));
        OnPropertyChanged(nameof(AchievementSummary));
        return true;
    }
    public (int Current, int Goal) AchievementProgress(string id)
    {
        int mods = 0;
        try
        {
            string dir = Path.Combine(Settings.GameDirectory, "mods");
            if (Directory.Exists(dir)) mods = Directory.GetFiles(dir, "*.jar").Length;
        }
        catch { }
        return id switch
        {
            "mods_ten" => (mods, 10),
            "launch_5" => (Settings.LaunchCount, 5),
            "explorer" => (Settings.VisitedPages.Count, 8),
            _ => (Settings.Achievements.ContainsKey(id) ? 1 : 0, 1)
        };
    }

    // Mods (Modrinth, no API key)
    public ObservableCollection<ModrinthProject> ModResults { get; } = new();
    public ObservableCollection<ModrinthVersion> ModVersions { get; } = new();
    private ModrinthProject? _selectedMod;
    public ModrinthProject? SelectedMod
    {
        get => _selectedMod;
        set { Set(ref _selectedMod, value); if (value != null) _ = LoadModVersionsAsync(value); }
    }
    private ModrinthVersion? _selectedModVersion;
    public ModrinthVersion? SelectedModVersion { get => _selectedModVersion; set => Set(ref _selectedModVersion, value); }
    private string _modSearchQuery = "";
    public string ModSearchQuery { get => _modSearchQuery; set => Set(ref _modSearchQuery, value); }
    private bool _installDependencies = true;
    public bool InstallDependencies { get => _installDependencies; set => Set(ref _installDependencies, value); }
    private string _modsStatus = "Загружаю популярные моды Modrinth...";
    public string ModsStatus { get => _modsStatus; set => Set(ref _modsStatus, value); }
    private string _modsPageHeading = "🔥  Популярные моды Modrinth";
    public string ModsPageHeading { get => _modsPageHeading; set => Set(ref _modsPageHeading, value); }
    private bool _isModsBusy;
    public bool IsModsBusy { get => _isModsBusy; set => Set(ref _isModsBusy, value); }

    public async Task EnsurePopularModsAsync()
    {
        if (ModResults.Count == 0 && !IsModsBusy) await SearchModsAsync();
    }

    // Logs / crash analysis
    private CrashAnalysis? _crashAnalysis;
    public CrashAnalysis? CrashAnalysis { get => _crashAnalysis; set => Set(ref _crashAnalysis, value); }

    public ICommand RefreshVersionsCommand { get; }
    public ICommand LaunchCommand { get; }
    public ICommand DetectJavaCommand { get; }
    public ICommand OpenGameDirCommand { get; }
    public ICommand SaveSettingsCommand { get; }
    public ICommand MsLoginCommand { get; }
    public ICommand MsLogoutCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenLogsCommand { get; }
    public ICommand OpenCrashReportsCommand { get; }
    public ICommand AnalyzeCrashCommand { get; }
    public ICommand SearchModsCommand { get; }
    public ICommand InstallModCommand { get; }
    public ICommand OpenModsFolderCommand { get; }
    public ICommand RefreshLoadersCommand { get; }
    public ICommand AddOfflineAccountCommand { get; }
    public ICommand ElyLoginCommand { get; }
    public ICommand ElyRefreshCommand { get; }
    public ICommand RemoveAccountCommand { get; }
    public ICommand FpsBoostCommand { get; }
    public ICommand ToggleClrVisualsCommand { get; }
    public ICommand SetupNextCommand { get; }
    public ICommand SetupBackCommand { get; }
    public ICommand SetupFinishCommand { get; }
    public ICommand SetupSkipCommand { get; }
    public ICommand SetupSkipClrCommand { get; }
    public ICommand OpenSetupCommand { get; }
    public ICommand ClrLoginCommand { get; }
    public ICommand ClrRegisterCommand { get; }
    public ICommand ClrLogoutCommand { get; }
    public ICommand ClrUseForLaunchCommand { get; }
    public ICommand ClrToggleSlimCommand { get; }
    public ICommand ClrResetSkinCommand { get; }
    public ICommand ClrAddFriendCommand { get; }
    public ICommand ClrRemoveFriendCommand { get; }
    public ICommand ClrInviteFriendCommand { get; }
    public ICommand ClrInviteSelectedCommand { get; }
    public ICommand ClrAcceptRequestCommand { get; }
    public ICommand ClrDeclineRequestCommand { get; }

    public MainViewModel()
    {
        _installService = new InstallService(_versionService);
        RefreshVersionsCommand = new RelayCommand(async _ => await LoadVersionsAsync());
        RefreshLoadersCommand = new RelayCommand(async _ => await LoadLoaderVersionsAsync());
        LaunchCommand = new RelayCommand(async _ => await LaunchAsync(), _ => CanLaunch);
        DetectJavaCommand = new RelayCommand(async _ => await DetectJavaAsync());
        OpenGameDirCommand = new RelayCommand(_ => OpenGameDir());
        SaveSettingsCommand = new RelayCommand(_ => { Save(); UnlockAchievement("settings"); });
        ToggleClrVisualsCommand = new RelayCommand(_ =>
        {
            ClrVisualsEnabled = !ClrVisualsEnabled;
            Save();
            if (ClrVisualsEnabled) UnlockAchievement("visuals");
        });
        MsLoginCommand = new RelayCommand(async _ => await MicrosoftLoginAsync(), _ => !IsBusy);
        MsLogoutCommand = new RelayCommand(_ => MicrosoftLogout(), _ => !IsBusy);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsBusy);
        OpenLogsCommand = new RelayCommand(_ => OpenLogs());
        OpenCrashReportsCommand = new RelayCommand(_ => OpenCrashReports());
        AnalyzeCrashCommand = new RelayCommand(_ => AnalyzeCrash());
        SearchModsCommand = new RelayCommand(async _ => await SearchModsAsync(), _ => !IsModsBusy);
        InstallModCommand = new RelayCommand(async _ => await InstallSelectedModAsync(), _ => !IsModsBusy && SelectedModVersion != null && SelectedLoaderKind != LoaderKind.None);
        OpenModsFolderCommand = new RelayCommand(_ => OpenModsFolder());

        AddOfflineAccountCommand = new RelayCommand(_ => AddOfflineAccount());
        ElyLoginCommand = new RelayCommand(async _ => await ElyLoginAsync(), _ => !IsBusy);
        ElyRefreshCommand = new RelayCommand(async _ => await ElyRefreshAsync(), _ => !IsBusy);
        RemoveAccountCommand = new RelayCommand(_ => RemoveSelectedAccount(), _ => SelectedAccount != null && !IsBusy);
        FpsBoostCommand = new RelayCommand(async _ => await BoostFpsAsync(), _ => !IsFpsBusy && !IsBusy && IsModdedLoader);


        SetupNextCommand = new RelayCommand(_ => SetupStep = Math.Min(2, SetupStep + 1), _ => SetupStep < 2);
        SetupBackCommand = new RelayCommand(_ => SetupStep = Math.Max(0, SetupStep - 1), _ => SetupStep > 0);
        SetupFinishCommand = new RelayCommand(async _ => await FinishSetupAsync());
        SetupSkipCommand = new RelayCommand(_ => SkipSetup());
        SetupSkipClrCommand = new RelayCommand(_ => SetupSkipClr());
        OpenSetupCommand = new RelayCommand(_ => { SetupNickname = PlayerName; SetupLoaderKindIndex = LoaderKindIndex; SetupMemory = MaxMemory; SetupStep = 0; SetupVisible = true; });
        ClrLoginCommand = new RelayCommand(async _ => await ClrLoginAsync(false), _ => !IsBusy);
        ClrRegisterCommand = new RelayCommand(async _ => await ClrLoginAsync(true), _ => !IsBusy);
        ClrLogoutCommand = new RelayCommand(async _ => await ClrLogoutAsync(), _ => !IsBusy);
        ClrUseForLaunchCommand = new RelayCommand(async _ => await RefreshClrStateAsync(), _ => !IsBusy);
        ClrToggleSlimCommand = new RelayCommand(async _ => await ClrSetSkinAsync(null, !string.Equals(Settings.ClrSkinModel, "slim", StringComparison.OrdinalIgnoreCase)));
        ClrResetSkinCommand = new RelayCommand(async _ => await ClrSetSkinAsync(null, false, true));
        ClrAddFriendCommand = new RelayCommand(async _ => await ClrAddFriendAsync(), _ => !IsBusy);
        ClrRemoveFriendCommand = new RelayCommand(async _ => await ClrRemoveFriendAsync(), _ => !IsBusy && SelectedClrFriend != null);
        ClrInviteFriendCommand = new RelayCommand(async p => await ClrInviteFriendAsync(p as Models.ClrProfile), _ => !IsBusy);
        ClrInviteSelectedCommand = new RelayCommand(async _ => await ClrInviteFriendAsync(SelectedClrFriend), _ => !IsBusy && SelectedClrFriend != null);
        ClrAcceptRequestCommand = new RelayCommand(async _ => await ClrRespondRequestAsync(true), _ => !IsBusy && SelectedClrRequest != null);
        ClrDeclineRequestCommand = new RelayCommand(async _ => await ClrRespondRequestAsync(false), _ => !IsBusy && SelectedClrRequest != null);
    }

    public async Task InitializeAsync()
    {
        Settings = _settingsService.Load();
        PlayerName = string.IsNullOrWhiteSpace(Settings.PlayerName) ? "Player" : Settings.PlayerName;
        JavaPath = Settings.JavaPath ?? "";
        var configuredDir = Settings.GameDirectory ?? "";
        if (!string.IsNullOrWhiteSpace(configuredDir) &&
            configuredDir.Replace('/', '\\').Contains("\\instances\\", StringComparison.OrdinalIgnoreCase))
            configuredDir = AppPaths.DefaultGameDir; // repair legacy path pointing into an isolated instance
        GameDir = string.IsNullOrWhiteSpace(configuredDir) ? AppPaths.DefaultGameDir : configuredDir;
        Settings.GameDirectory = GameDir;
        MaxMemory = Settings.MaxMemoryMb > 0 ? Settings.MaxMemoryMb : SystemInfoService.RecommendedMemoryMb();
        ShowSnapshots = Settings.ShowSnapshots;
        ShowOld = Settings.ShowOldVersions;
        AuthMode = string.IsNullOrWhiteSpace(Settings.AuthMode) ? "offline" : Settings.AuthMode;
        MsClientId = Settings.MsClientId ?? "";
        FpsBoostEnabled = Settings.FpsBoostEnabled;
        ClrVisualsEnabled = Settings.ClrVisualsEnabled;
        LoaderKindIndex = Math.Clamp(Settings.LoaderKindIndex, 0, 3);

        // Migrate legacy account fields into the account list
        if (Settings.Accounts.Count == 0)
            MigrateLegacyAccounts();
        foreach (var acc in Settings.Accounts) Accounts.Add(acc);
        if (!string.IsNullOrWhiteSpace(Settings.ActiveAccountId))
            SelectedAccount = Accounts.FirstOrDefault(a => a.Id == Settings.ActiveAccountId) ?? Accounts.FirstOrDefault();
        else
            SelectedAccount = Accounts.FirstOrDefault(a => a.Type == AuthMode);
        if (SelectedAccount == null && Accounts.Count > 0) SelectedAccount = Accounts[0];

        foreach (var inst in Settings.Instances) Instances.Add(inst);
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == Settings.ActiveInstanceId) ?? Instances.FirstOrDefault();
        _preferredVersionId = Settings.LastVersionId ?? "";

        if (!string.IsNullOrWhiteSpace(Settings.MsUsername))
            MsStatus = $"Вход выполнен: {Settings.MsUsername}";
        if (!string.IsNullOrWhiteSpace(Settings.ElyUsername))
            ElyStatus = $"Ely.by: {Settings.ElyUsername}";
        if (!string.IsNullOrWhiteSpace(Settings.ClrToken))
            _ = RefreshClrStateAsync();

        SetupNickname = PlayerName;
        SetupLoaderKindIndex = LoaderKindIndex;
        SetupMemory = MaxMemory;
        SetupInstallFps = !FpsBoostEnabled;

        if (!string.IsNullOrWhiteSpace(JavaPath))
            await DetectJavaAsync();
        await LoadVersionsAsync();

        _preferredVersionId = SelectedVersion?.Id ?? _preferredVersionId;
        _ = EnsurePopularModsAsync();

        if (!Settings.SetupCompleted)
            SetupVisible = true;
    }

    private void MigrateLegacyAccounts()
    {
        if (!string.IsNullOrWhiteSpace(Settings.MsAccessToken) && !string.IsNullOrWhiteSpace(Settings.MsUsername))
            Settings.Accounts.Add(new AccountEntry
            {
                Type = "microsoft", Username = Settings.MsUsername, Uuid = Settings.MsUuid ?? "",
                AccessToken = Settings.MsAccessToken, RefreshToken = Settings.MsRefreshToken
            });
        if (!string.IsNullOrWhiteSpace(Settings.ElyAccessToken) && !string.IsNullOrWhiteSpace(Settings.ElyUsername))
            Settings.Accounts.Add(new AccountEntry
            {
                Type = "elyby", Username = Settings.ElyUsername, Uuid = Settings.ElyUuid ?? "",
                AccessToken = Settings.ElyAccessToken, ClientToken = Settings.ElyClientToken, Login = Settings.ElyLogin
            });
        if (!string.IsNullOrWhiteSpace(Settings.PlayerName))
        {
            var off = OfflineAuth.Create(Settings.PlayerName);
            Settings.Accounts.Add(new AccountEntry { Type = "offline", Username = off.Username, Uuid = off.Uuid, AccessToken = off.AccessToken });
        }
        Settings.ActiveAccountId = Settings.Accounts.FirstOrDefault(a => a.Type == AuthMode)?.Id ?? Settings.Accounts.FirstOrDefault()?.Id ?? "";
    }

    // ---------------- Accounts ----------------

    private void AddOfflineAccount()
    {
        var nick = string.IsNullOrWhiteSpace(PlayerName) ? "Player" : PlayerName.Trim();
        var existing = Accounts.FirstOrDefault(a => a.Type == "offline" && a.Username.Equals(nick, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { SelectedAccount = existing; Status = $"Аккаунт «{nick}» уже есть."; return; }
        var off = OfflineAuth.Create(nick);
        var entry = new AccountEntry { Type = "offline", Username = off.Username, Uuid = off.Uuid, AccessToken = off.AccessToken };
        Accounts.Add(entry);
        SelectedAccount = entry;
        Status = $"Добавлен офлайн-аккаунт «{nick}».";
    }

    private async Task ElyLoginAsync()
    {
        if (string.IsNullOrWhiteSpace(ElyLoginInput) || string.IsNullOrWhiteSpace(ElyPasswordInput))
        {
            ElyStatus = "Введите логин и пароль Ely.by.";
            return;
        }
        _cts = new CancellationTokenSource();
        try
        {
            IsBusy = true;
            ElyStatus = "Подключение к Ely.by...";
            var acc = await _elyAuth.LoginAsync(ElyLoginInput, ElyPasswordInput, ElyTotpInput, _cts.Token);
            ElyTotpVisible = false;
            ElyTotpInput = "";
            ElyPasswordInput = "";
            var existing = Accounts.FirstOrDefault(a => a.Type == "elyby" && a.Uuid == acc.Uuid);
            if (existing != null)
            {
                existing.AccessToken = acc.AccessToken;
                existing.ClientToken = acc.ClientToken;
                existing.Username = acc.Username;
                existing.Login = acc.Login;
                SelectedAccount = existing;
            }
            else
            {
                Accounts.Add(acc);
                SelectedAccount = acc;
            }
            ElyStatus = $"Ely.by: вход выполнен ({acc.Username}). Скины и капцы будут работать.";
            Status = ElyStatus;
            Save();
        }
        catch (ElyTwoFactorRequiredException ex)
        {
            ElyTotpVisible = true;
            ElyStatus = ex.Message;
        }
        catch (OperationCanceledException) { ElyStatus = "Вход отменён."; }
        catch (Exception ex) { ElyStatus = "Ошибка Ely.by: " + ex.Message; }
        finally { IsBusy = false; _cts = null; }
    }

    private async Task ElyRefreshAsync()
    {
        var acc = SelectedAccount?.Type == "elyby" ? SelectedAccount
                : Accounts.FirstOrDefault(a => a.Type == "elyby");
        if (acc == null) { ElyStatus = "Нет аккаунта Ely.by."; return; }
        try
        {
            IsBusy = true;
            ElyStatus = "Обновление токена Ely.by...";
            var updated = await _elyAuth.RefreshAsync(acc);
            acc.AccessToken = updated.AccessToken;
            acc.ClientToken = updated.ClientToken;
            acc.Username = updated.Username;
            ElyStatus = $"Ely.by: сессия обновлена ({acc.Username}).";
            Status = ElyStatus;
            Save();
        }
        catch (Exception ex) { ElyStatus = "Не удалось обновить: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private void RemoveSelectedAccount()
    {
        if (SelectedAccount == null) return;
        var name = SelectedAccount.Username;
        Accounts.Remove(SelectedAccount);
        SelectedAccount = Accounts.FirstOrDefault();
        Status = $"Аккаунт «{name}» удалён.";
        Save();
    }

    // ---------------- Setup wizard ----------------

    private async Task FinishSetupAsync()
    {
        PlayerName = string.IsNullOrWhiteSpace(SetupNickname) ? "Player" : SetupNickname.Trim();
        MaxMemory = Math.Clamp(SetupMemory, 1024, 16384);
        LoaderKindIndex = Math.Clamp(SetupLoaderKindIndex, 0, 3);
        if (SelectedAccount?.Type == "offline") SelectedAccount.Username = PlayerName;
        AddOfflineAccount();
        FpsBoostEnabled = SetupInstallFps;
        Settings.SetupCompleted = true;
        SetupVisible = false;
        Save();
        UnlockAchievement("setup");
        if (SetupInstallFps && IsModdedLoader && SelectedVersion != null)
            await BoostFpsAsync();
        else
            Status = "Настройка завершена. Нажмите «ИГРАТЬ»!";
    }

    private void SkipSetup()
    {
        Settings.SetupCompleted = true;
        SetupVisible = false;
        Save();
        UnlockAchievement("setup");
        Status = "Настройка пропущена. Можно изменить настройки в любой момент.";
    }

    private void SetupSkipClr()
    {
        // Stay in offline mode but continue setup.
        if (!string.IsNullOrWhiteSpace(ClrLoginInput)) SetupNickname = ClrLoginInput.Trim();
        AuthMode = "offline";
        ClrStatus = "CLR аккаунт пропущен — можно играть офлайн. Аккаунт CLR можно создать позже во вкладке «Аккаунт CLR».";
        Status = ClrStatus;
        SetupStep = Math.Max(SetupStep, 1);
        Save();
    }

    // ---------------- FPS boost ----------------

    private async Task BoostFpsAsync()
    {
        if (SelectedVersion == null) { FpsStatus = "Сначала выберите версию Minecraft."; return; }
        try
        {
            IsFpsBusy = true;
            _cts = new CancellationTokenSource();
            var targetDir = BaseGameDir();
            var result = await _fpsService.ApplyAsync(SelectedVersion.Id, SelectedLoaderKind, Path.Combine(targetDir, "mods"),
                new Progress<string>(s => FpsStatus = s), _cts.Token);
            FpsBoostEnabled = true;
            Settings.FpsBoostEnabled = true;
            Save();
            FpsStatus = $"⚡ ФПС-буст для MC {SelectedVersion.Id} / {SelectedLoaderKind}: {result.Installed.Count} новых, {result.Skipped.Count} уже было" +
                        (result.Failed.Count > 0 ? $", несовместимо: {result.Failed.Count}" : "") + ". JVM-флаги включены.";
            Status = FpsStatus;
            UnlockAchievement("fps_boost");
        }
        catch (OperationCanceledException) { FpsStatus = "Буст ФПС отменён."; }
        catch (Exception ex) { FpsStatus = "Ошибка буста ФПС: " + ex.Message; }
        finally { IsFpsBusy = false; _cts = null; }
    }

    // ---------------- Versions & launch ----------------

    private async Task LoadVersionsAsync()
    {
        try
        {
            IsBusy = true;
            Status = "Загрузка списка версий...";
            var manifest = await _versionService.GetManifestAsync();
            _allVersions = manifest.Versions ?? new List<MinecraftVersionInfo>();
            ApplyFilter();
            var target = Settings.LastVersionId;
            SelectVersionById(target ?? "");
            if (SelectedVersion == null)
                SelectedVersion = Versions.FirstOrDefault(v => v.Id == manifest.Latest?.Release) ?? Versions.FirstOrDefault();
            Status = $"Загружено версий: {_allVersions.Count}. Показано: {Versions.Count}.";
        }
        catch (Exception ex) { Status = "Ошибка загрузки версий: " + ex.Message; }
        finally { IsBusy = false; }
    }

    private void SelectVersionById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        var v = Versions.FirstOrDefault(x => x.Id == id) ?? _allVersions.FirstOrDefault(x => x.Id == id);
        if (v == null) return;
        if (!Versions.Contains(v)) Versions.Insert(0, v);
        SelectedVersion = v;
    }

    private void ApplyFilter()
    {
        var filtered = _allVersions.Where(v =>
            v.Type == "release" ||
            (ShowSnapshots && v.Type == "snapshot") ||
            (ShowOld && (v.Type == "old_beta" || v.Type == "old_alpha"))).ToList();
        Versions.Clear();
        foreach (var v in filtered) Versions.Add(v);
        if (SelectedVersion != null && !Versions.Contains(SelectedVersion))
            SelectedVersion = Versions.FirstOrDefault();
    }

    private async Task LoadLoaderVersionsAsync()
    {
        LoaderVersions.Clear();
        SelectedLoaderVersion = null;
        if (SelectedLoaderKind == LoaderKind.None || SelectedVersion == null) return;
        try
        {
            Status = $"Загрузка версий {SelectedLoaderKind} для {SelectedVersion.Id}...";
            var list = await _loaderService.GetLoaderVersionsAsync(SelectedLoaderKind, SelectedVersion.Id);
            foreach (var v in list) LoaderVersions.Add(v);
            SelectedLoaderVersion = LoaderVersions.FirstOrDefault();
            Status = $"{SelectedLoaderKind}: доступно версий — {list.Count}.";
        }
        catch (Exception ex) { Status = $"Не удалось получить версии {SelectedLoaderKind}: {ex.Message}"; }
    }

    private async Task DetectJavaAsync()
    {
        try
        {
            Status = "Поиск Java...";
            var path = _javaService.DetectJava();
            if (path != null)
            {
                JavaPath = path;
                var ver = await _javaService.GetJavaVersionAsync(path);
                Status = ver != null ? $"Java найдена: {ver}" : $"Java найдена: {path}";
            }
            else Status = "Java не найдена (нужная версия скачается автоматически при запуске).";
        }
        catch (Exception ex) { Status = "Ошибка поиска Java: " + ex.Message; }
    }

    private async Task LaunchAsync()
    {
        if (SelectedVersion == null) return;
        if (IsMicrosoft && string.IsNullOrWhiteSpace(Settings.MsAccessToken))
        {
            Status = "Сначала выполните вход через Microsoft (или выберите офлайн-режим).";
            return;
        }
        if (IsOffline && string.IsNullOrWhiteSpace(PlayerName)) { Status = "Введите ник."; return; }
        if (IsClr && string.IsNullOrWhiteSpace(Settings.ClrToken))
        {
            Status = "Войдите в аккаунт CLR на вкладке «Аккаунт CLR» (или выберите другой режим).";
            return;
        }
        if (IsElyby && SelectedAccount?.Type != "elyby" && !Accounts.Any(a => a.Type == "elyby"))
        {
            Status = "Войдите в аккаунт Ely.by на вкладке «Аккаунты».";
            return;
        }

        Save();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        try
        {
            IsBusy = true;
            Progress = 0;
            var sharedRoot = string.IsNullOrWhiteSpace(GameDir) ? AppPaths.DefaultGameDir : GameDir;
            string? instanceDir = null; // generator removed: always use the shared game directory
            var gameDir = sharedRoot;
            Directory.CreateDirectory(gameDir);

            var progress = new Progress<InstallProgress>(p =>
            {
                Status = p.Total > 0 ? $"{p.Stage} ({p.Current}/{p.Total}) {p.CurrentFile ?? ""}".Trim() : p.Stage;
                Progress = p.Total > 0 ? (double)p.Current / p.Total * 100.0 : 0;
            });

            string versionId = SelectedVersion.Id;
            if (IsModdedLoader)
            {
                if (SelectedLoaderVersion == null) { Status = "Выберите версию лоадера."; return; }
                versionId = await _loaderService.InstallLoaderAsync(SelectedLoaderVersion, sharedRoot, s => Status = s, ct);
            }

            var resolved = await _installService.EnsureVersionInstalledAsync(
                sharedRoot,
                string.IsNullOrWhiteSpace(resolvedUrl(versionId)) ? new MinecraftVersionInfo { Id = versionId } : new MinecraftVersionInfo { Id = versionId, Url = resolvedUrl(versionId)! },
                progress,
                ct);

            var (session, elyJar, elyPrefetched) = await ResolveSessionAsync(ct);

            Status = "Запуск Minecraft...";
            var settings = BuildRuntimeSettings();
            var runtimes = new JavaRuntimeService();
            var requiredMajor = JavaRuntimeService.RequiredJavaMajor(SelectedVersion.Id);
            var chosenJava = !string.IsNullOrWhiteSpace(settings.JavaPath) && File.Exists(settings.JavaPath) &&
                             runtimes.DetectJavaMajor(settings.JavaPath) == requiredMajor
                ? settings.JavaPath
                : runtimes.FindInstalledJava(requiredMajor);
            if (chosenJava == null)
            {
                chosenJava = await runtimes.EnsureRuntimeAsync(requiredMajor, s => Status = s, ct);
                JavaPath = chosenJava;
                Settings.JavaPath = chosenJava;
                _settingsService.Save(Settings);
            }
            settings.JavaPath = chosenJava;

            CLR.Launcher.Branding.ClrBrandPack.EnsureInstalled(settings.GameDirectory, versionId);
            CLR.Launcher.Visuals.ClrVisualsModPack.EnsureInstalled(settings.GameDirectory, versionId);
            var p = new LaunchService().Launch(resolved, settings, session, versionId, null, elyJar, elyPrefetched, instanceDir);
            GameStarted?.Invoke(p);
            Settings.LaunchCount++;
            Save();
            UnlockAchievement("first_launch");
            if (Settings.LaunchCount >= 5) UnlockAchievement("launch_5");
            UnlockAchievement("brand_pack");
            if (IsClr) UnlockAchievement("clr_account");
            string vlow = versionId.ToLowerInvariant();
            if (vlow.Contains("fabric")) UnlockAchievement("loader_fabric");
            if (vlow.Contains("forge") && !vlow.Contains("neoforge")) UnlockAchievement("loader_forge");
            if (vlow.Contains("neoforge")) UnlockAchievement("loader_neoforge");
            Status = $"Игра запущена (PID {p.Id}). Лог: %APPDATA%\\CLRLauncher\\logs\\latest.log";
            if (IsClr && !string.IsNullOrWhiteSpace(Settings.ClrToken))
                _ = ClrHeartbeatAsync(true, ClrInviteServer, SelectedVersion?.Id);
            Progress = 100;

            _ = Task.Run(async () =>
            {
                try
                {
                    await p.WaitForExitAsync(ct);
                    var code = p.ExitCode;
                    if (IsClr && !string.IsNullOrWhiteSpace(Settings.ClrToken))
                        await ClrHeartbeatAsync(false, "", "");
                    if (code == 0)
                        Application.Current?.Dispatcher.Invoke(() => Status = "Minecraft завершился.");
                    else
                    {
                        var analysis = _crashService.Analyze(gameDir);
                        var suspects = analysis.SuspectMods.Count > 0
                            ? " | Подозреваемые моды: " + string.Join("; ", analysis.SuspectMods.Take(3))
                            : "";
                        Application.Current?.Dispatcher.Invoke(() =>
                        {
                            Status = $"Minecraft упал (код {code}).{suspects} Откройте вкладку «Логи».";
                            CrashAnalysis = analysis;
                        });
                    }
                }
                catch { }
            });
        }
        catch (OperationCanceledException) { Status = "Операция отменена."; }
        catch (Exception ex) { Status = "Ошибка: " + ex.Message; }
        finally { IsBusy = false; _cts = null; }
    }

    private string? resolvedUrl(string versionId)
    {
        var v = _allVersions.FirstOrDefault(x => x.Id == versionId);
        if (v != null) return v.Url;
        return SelectedVersion?.Id == versionId ? SelectedVersion.Url : null;
    }

    private async Task<(AuthSession Session, string? ElyJar, string? ElyPrefetched)> ResolveSessionAsync(CancellationToken ct)
    {
        if (IsElyby)
        {
            var acc = SelectedAccount?.Type == "elyby" ? SelectedAccount : Accounts.FirstOrDefault(a => a.Type == "elyby");
            if (acc == null) throw new InvalidOperationException("Нет аккаунта Ely.by. Войдите на вкладке «Аккаунты».");
            try
            {
                var refreshed = await _elyAuth.RefreshAsync(acc, ct);
                acc.AccessToken = refreshed.AccessToken;
                acc.ClientToken = refreshed.ClientToken;
                acc.Username = refreshed.Username;
                Settings.ElyAccessToken = acc.AccessToken;
                Settings.ElyClientToken = acc.ClientToken;
                Settings.ElyUsername = acc.Username;
                Settings.ElyUuid = acc.Uuid;
                Settings.ElyLogin = acc.Login;
                ElyStatus = $"Ely.by: {acc.Username}";
                _settingsService.Save(Settings);
            }
            catch (Exception ex) { Status = $"Не удалось обновить токен Ely.by (пробуем сохранённый): {ex.Message}"; }

            string? jar = null;
            try { jar = await ElyByAuthService.EnsureAuthlibInjectorAsync(s => Status = s, ct); }
            catch (Exception ex) { Status = "authlib-injector не загружен: " + ex.Message; }
            var prefetched = await ElyByAuthService.GetPrefetchedMetadataAsync(ct);
            return (new AuthSession
            {
                Username = acc.Username, Uuid = acc.Uuid, AccessToken = acc.AccessToken,
                UserType = "mojang", AuthProvider = "elyby"
            }, jar, prefetched);
        }

        if (IsClr)
        {
            var token = Settings.ClrToken ?? "";
            if (string.IsNullOrWhiteSpace(token)) throw new InvalidOperationException("Нет аккаунта CLR. Войдите на вкладке «Аккаунт CLR».");
            var state = await _clr.MeAsync(token, ct);
            if (state.Profile == null) throw new InvalidOperationException("CLR не вернул профиль.");
            Settings.ClrToken = state.Token ?? token;
            Settings.ClrUsername = state.Profile.Username;
            Settings.ClrUuid = state.Profile.Uuid;
            Settings.ClrSkinModel = state.Profile.SkinModel;
            Settings.ClrSkinUrl = state.Profile.SkinUrl;
            Settings.ClrHasSkin = state.Profile.HasSkin;
            ClrProfile = state.Profile;
            ClrSkinPreview = state.Profile.HasSkin ? state.Profile.SkinUrl : null;
            var acc = Accounts.FirstOrDefault(a => a.Type == "clr");
            if (acc == null) { acc = new AccountEntry { Type = "clr" }; Accounts.Add(acc); }
            acc.Username = state.Profile.Username;
            acc.Uuid = state.Profile.Uuid;
            acc.AccessToken = Settings.ClrToken;
            SelectedAccount = acc;
            Save();

            string? jar = null;
            try { jar = await ElyByAuthService.EnsureAuthlibInjectorAsync(s => Status = s, ct); }
            catch (Exception ex) { Status = "authlib-injector не загружен: " + ex.Message; }
            var prefetched = await ClrAccountService.GetPrefetchedMetadataAsync(ct);
            return (new AuthSession
            {
                Username = state.Profile.Username, Uuid = state.Profile.Uuid, AccessToken = Settings.ClrToken,
                UserType = "mojang", AuthProvider = "clr"
            }, jar, prefetched);
        }

        if (IsMicrosoft)
        {
            var acc = SelectedAccount?.Type == "microsoft" ? SelectedAccount : Accounts.FirstOrDefault(a => a.Type == "microsoft");
            var refresh = acc?.RefreshToken ?? Settings.MsRefreshToken;
            if (!string.IsNullOrWhiteSpace(refresh) && !string.IsNullOrWhiteSpace(MsClientId))
            {
                try
                {
                    _msAuth.ClientId = MsClientId;
                    var session = await _msAuth.RefreshAsync(refresh, s => Status = s, ct);
                    Settings.MsRefreshToken = session.RefreshToken ?? refresh;
                    Settings.MsAccessToken = session.AccessToken;
                    Settings.MsUsername = session.Username;
                    Settings.MsUuid = session.Uuid;
                    if (acc != null)
                    {
                        acc.AccessToken = session.AccessToken;
                        acc.RefreshToken = session.RefreshToken;
                        acc.Username = session.Username;
                        acc.Uuid = session.Uuid;
                    }
                    _settingsService.Save(Settings);
                    MsStatus = $"Вход выполнен: {session.Username}";
                    return (session, null, null);
                }
                catch
                {
                    if (!string.IsNullOrWhiteSpace(Settings.MsUsername) && !string.IsNullOrWhiteSpace(Settings.MsAccessToken))
                        return (new AuthSession { Username = Settings.MsUsername!, Uuid = Settings.MsUuid ?? "", AccessToken = Settings.MsAccessToken!, UserType = "msa", IsMicrosoft = true, AuthProvider = "microsoft" }, null, null);
                    throw;
                }
            }
            if (!string.IsNullOrWhiteSpace(Settings.MsUsername) && !string.IsNullOrWhiteSpace(Settings.MsAccessToken))
                return (new AuthSession { Username = Settings.MsUsername!, Uuid = Settings.MsUuid ?? "", AccessToken = Settings.MsAccessToken!, UserType = "msa", IsMicrosoft = true, AuthProvider = "microsoft" }, null, null);
            throw new InvalidOperationException("Нет сохранённой Microsoft-сессии. Выполните вход.");
        }

        return (OfflineAuth.Create(PlayerName), null, null);
    }

    private LauncherSettings BuildRuntimeSettings() => new()
    {
        PlayerName = PlayerName,
        JavaPath = JavaPath,
        GameDirectory = BaseGameDir(),
        MaxMemoryMb = MaxMemory,
        MinMemoryMb = Math.Min(1024, Math.Max(256, MaxMemory / 4)),
        LastVersionId = string.IsNullOrWhiteSpace(_preferredVersionId) ? SelectedVersion?.Id ?? "" : _preferredVersionId,
        ShowSnapshots = ShowSnapshots,
        ShowOldVersions = ShowOld,
        AuthMode = AuthMode,
        FpsBoostEnabled = FpsBoostEnabled,
        ClrVisualsEnabled = ClrVisualsEnabled,
        ClrVisualsAurora = Settings.ClrVisualsAurora,
        ClrVisualsParticles = Settings.ClrVisualsParticles,
        ClrVisualsFrame = Settings.ClrVisualsFrame,
        ClrVisualsVignette = Settings.ClrVisualsVignette,
        ClrVisualsHud = Settings.ClrVisualsHud,
        ClrVisualsIntensity = Settings.ClrVisualsIntensity,
        SetupCompleted = true,
        LoaderKindIndex = LoaderKindIndex,
        Accounts = Accounts.ToList(),
        ActiveAccountId = SelectedAccount?.Id ?? "",
        Instances = Instances.ToList(),
        ActiveInstanceId = Settings.ActiveInstanceId,
        MsAccessToken = Settings.MsAccessToken,
        MsRefreshToken = Settings.MsRefreshToken,
        MsUsername = Settings.MsUsername,
        MsUuid = Settings.MsUuid,
        MsClientId = MsClientId,
        ElyAccessToken = Settings.ElyAccessToken,
        ElyClientToken = Settings.ElyClientToken,
        ElyUuid = Settings.ElyUuid,
        ElyUsername = Settings.ElyUsername,
        ElyLogin = Settings.ElyLogin,
        ClrToken = Settings.ClrToken,
        ClrUsername = Settings.ClrUsername,
        ClrUuid = Settings.ClrUuid,
        ClrSkinModel = Settings.ClrSkinModel,
        ClrSkinUrl = Settings.ClrSkinUrl,
        ClrHasSkin = Settings.ClrHasSkin,
        ClrServer = Settings.ClrServer,
        LaunchCount = Settings.LaunchCount,
        VisitedPages = Settings.VisitedPages,
        Achievements = Settings.Achievements,
    };

    public void Save()
    {
        Settings = BuildRuntimeSettings();
        _settingsService.Save(Settings);
        Status = "Настройки сохранены.";
    }

    private string BaseGameDir()
        => string.IsNullOrWhiteSpace(GameDir) ? AppPaths.DefaultGameDir : GameDir;

    private string EffectiveGameDir()
        => Instances.FirstOrDefault(i => i.Id == Settings.ActiveInstanceId)?.GameDirectory ?? BaseGameDir();

    private void OpenGameDir()
    {
        var dir = EffectiveGameDir();
        Directory.CreateDirectory(dir);
        try { Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }); }
        catch (Exception ex) { Status = "Не удалось открыть папку: " + ex.Message; }
    }

    private void OpenLogs()
    {
        var path = Path.Combine(AppPaths.LauncherDir, "logs", "latest.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path)) File.WriteAllText(path, "Логов пока нет.\n");
            Process.Start(new ProcessStartInfo("notepad.exe", path) { UseShellExecute = true });
        }
        catch (Exception ex) { Status = "Не удалось открыть лог: " + ex.Message; }
    }

    private void OpenCrashReports()
    {
        var dir = Path.Combine(EffectiveGameDir(), "crash-reports");
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        try { Process.Start(new ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true }); }
        catch (Exception ex) { Status = "Не удалось открыть папку: " + ex.Message; }
    }

    private void AnalyzeCrash()
    {
        try
        {
            CrashAnalysis = _crashService.Analyze(EffectiveGameDir());
            Status = CrashAnalysis.SuspectMods.Count > 0
                ? "Подозреваемые моды: " + string.Join("; ", CrashAnalysis.SuspectMods.Take(3))
                : "Отчёт проанализирован.";
        }
        catch (Exception ex) { Status = "Ошибка анализа: " + ex.Message; }
    }

    private async Task MicrosoftLoginAsync()
    {
        if (string.IsNullOrWhiteSpace(MsClientId))
        {
            MessageBox.Show("Для входа через Microsoft нужен Azure App Client ID (public client).\nУкажите его в Настройках, либо используйте офлайн-режим или Ely.by.", "CLR Launcher", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _cts = new CancellationTokenSource();
        try
        {
            IsBusy = true;
            _msAuth.ClientId = MsClientId.Trim();
            Status = "Запрос кода устройства Microsoft...";
            var device = await _msAuth.StartDeviceCodeAsync(_cts.Token);
            try { Clipboard.SetText(device.UserCode); } catch { }
            var msg = $"Перейдите на сайт:\n{device.VerificationUri}\n\nи введите код:\n{device.UserCode}\n\n(Код скопирован в буфер)";
            if (MessageBox.Show(msg, "Вход Microsoft", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK)
            {
                try { Process.Start(new ProcessStartInfo(device.VerificationUri) { UseShellExecute = true }); } catch { }
            }
            MsStatus = "Ожидание подтверждения...";
            var session = await _msAuth.CompleteDeviceCodeAsync(device, s => { Status = s; MsStatus = s; }, _cts.Token);
            var acc = new AccountEntry
            {
                Type = "microsoft", Username = session.Username, Uuid = session.Uuid,
                AccessToken = session.AccessToken, RefreshToken = session.RefreshToken
            };
            var existing = Accounts.FirstOrDefault(a => a.Type == "microsoft" && a.Uuid == session.Uuid);
            if (existing != null) { existing.AccessToken = acc.AccessToken; existing.RefreshToken = acc.RefreshToken; SelectedAccount = existing; }
            else { Accounts.Add(acc); SelectedAccount = acc; }
            Settings.MsAccessToken = session.AccessToken;
            Settings.MsRefreshToken = session.RefreshToken ?? "";
            Settings.MsUsername = session.Username;
            Settings.MsUuid = session.Uuid;
            AuthMode = "microsoft";
            PlayerName = session.Username;
            _settingsService.Save(Settings);
            MsStatus = $"Вход выполнен: {session.Username}";
            Status = $"Microsoft вход выполнен: {session.Username}";
        }
        catch (OperationCanceledException) { Status = "Вход отменён."; MsStatus = "Вход отменён."; }
        catch (Exception ex) { Status = "Ошибка входа: " + ex.Message; MsStatus = "Ошибка: " + ex.Message; }
        finally { IsBusy = false; _cts = null; }
    }

    private void MicrosoftLogout()
    {
        Settings.MsAccessToken = null;
        Settings.MsRefreshToken = null;
        Settings.MsUsername = null;
        Settings.MsUuid = null;
        var ms = Accounts.Where(a => a.Type == "microsoft").ToList();
        foreach (var a in ms) Accounts.Remove(a);
        if (SelectedAccount?.Type == "microsoft") SelectedAccount = Accounts.FirstOrDefault();
        AuthMode = SelectedAccount?.Type ?? "offline";
        _settingsService.Save(Settings);
        MsStatus = "Не выполнен вход.";
        Status = "Вы вышли из Microsoft аккаунта.";
    }

    // ---------------- CLR account ----------------

    private void ApplyClrState(ClrState state, string? token = null)
    {
        if (!string.IsNullOrWhiteSpace(token)) Settings.ClrToken = token;
        else if (!string.IsNullOrWhiteSpace(state.Token)) Settings.ClrToken = state.Token;
        if (state.Profile != null)
        {
            ClrProfile = state.Profile;
            Settings.ClrUsername = state.Profile.Username;
            Settings.ClrUuid = state.Profile.Uuid;
            Settings.ClrSkinModel = state.Profile.SkinModel;
            Settings.ClrSkinUrl = state.Profile.SkinUrl;
            Settings.ClrHasSkin = state.Profile.HasSkin;
            ClrSkinPreview = state.Profile.HasSkin ? state.Profile.SkinUrl : null;
            PlayerName = state.Profile.Username;

            var acc = Accounts.FirstOrDefault(a => a.Type == "clr");
            if (acc == null) { acc = new AccountEntry { Type = "clr" }; Accounts.Add(acc); }
            acc.Username = state.Profile.Username;
            acc.Uuid = state.Profile.Uuid;
            acc.AccessToken = Settings.ClrToken ?? "";
            SelectedAccount = acc;
            AuthMode = "clr";
        }
        ClrFriends.Clear();
        foreach (var f in state.Friends) ClrFriends.Add(f);
        if (SelectedClrFriend != null) SelectedClrFriend = ClrFriends.FirstOrDefault(f => f.Uuid == SelectedClrFriend.Uuid);
        if (SelectedClrFriend == null) SelectedClrFriend = ClrFriends.FirstOrDefault();
        ClrRequests.Clear();
        foreach (var r in state.Requests) ClrRequests.Add(r);
        if (SelectedClrRequest != null) SelectedClrRequest = ClrRequests.FirstOrDefault(r => r.Id == SelectedClrRequest.Id);
        if (SelectedClrRequest == null) SelectedClrRequest = ClrRequests.FirstOrDefault();
        Save();
        UnlockAchievement("clr_account");
        OnPropertyChanged(nameof(ClrProfile));
        OnPropertyChanged(nameof(ClrSkinPreview));
        OnPropertyChanged(nameof(ClrLoggedIn));
        OnPropertyChanged(nameof(ClrLoggedOut));
        OnPropertyChanged(nameof(SetupClrSummary));
        OnPropertyChanged(nameof(ActiveAccountBadge));
        OnPropertyChanged(nameof(ActiveAccountType));
    }

    private async Task ClrLoginAsync(bool register)
    {
        if (string.IsNullOrWhiteSpace(ClrLoginInput) || string.IsNullOrWhiteSpace(ClrPasswordInput))
        {
            ClrStatus = "Введите ник CLR и пароль.";
            return;
        }
        try
        {
            IsBusy = true;
            ClrStatus = register ? "Создаю аккаунт CLR..." : "Вхожу в CLR...";
            var state = register
                ? await _clr.RegisterAsync(ClrLoginInput.Trim(), ClrPasswordInput, ClrEmailInput)
                : await _clr.LoginAsync(ClrLoginInput.Trim(), ClrPasswordInput);
            ClrPasswordInput = "";
            ApplyClrState(state);
            ClrStatus = $"✓ CLR: {state.Profile?.Username}. Скин, друзья и приглашения доступны.";
            Status = ClrStatus;
            if (SetupVisible)
            {
                SetupNickname = Settings.ClrUsername ?? SetupNickname;
                PlayerName = Settings.ClrUsername ?? PlayerName;
                SetupStep = Math.Max(SetupStep, 1);
            }
            _ = ClrHeartbeatAsync(false, "", SelectedVersion?.Id);
        }
        catch (OperationCanceledException) { ClrStatus = "Операция отменена."; }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task RefreshClrStateAsync()
    {
        var token = Settings.ClrToken;
        if (string.IsNullOrWhiteSpace(token)) { ClrStatus = "Сначала войдите в аккаунт CLR."; return; }
        try
        {
            IsBusy = true;
            var state = await _clr.MeAsync(token);
            ApplyClrState(state);
            ClrStatus = $"✓ CLR: {state.Profile?.Username} · друзей: {state.Friends.Count} · входящих: {state.Requests.Count}. Аккаунт CLR выбран для запуска.";
            Status = ClrStatus;
        }
        catch (Exception ex)
        {
            ClrStatus = "✗ " + ex.Message;
            if (ex.Message.Contains("сессия", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("вход", StringComparison.OrdinalIgnoreCase))
                Settings.ClrToken = "";
            OnPropertyChanged(nameof(ClrLoggedIn));
            OnPropertyChanged(nameof(ClrLoggedOut));
        }
        finally { IsBusy = false; }
    }

    private async Task ClrLogoutAsync()
    {
        var token = Settings.ClrToken;
        Settings.ClrToken = "";
        Settings.ClrUsername = "";
        Settings.ClrUuid = "";
        ClrProfile = null;
        ClrSkinPreview = null;
        ClrFriends.Clear();
        ClrRequests.Clear();
        var acc = Accounts.FirstOrDefault(a => a.Type == "clr");
        if (acc != null) Accounts.Remove(acc);
        if (AuthMode == "clr") AuthMode = "offline";
        SelectedAccount = Accounts.FirstOrDefault();
        Save();
        OnPropertyChanged(nameof(ClrProfile));
        OnPropertyChanged(nameof(ClrSkinPreview));
        OnPropertyChanged(nameof(ClrLoggedIn));
        OnPropertyChanged(nameof(ClrLoggedOut));
        ClrStatus = "Вы вышли из аккаунта CLR.";
        Status = ClrStatus;
        if (!string.IsNullOrWhiteSpace(token))
        {
            try { await _clr.LogoutAsync(token); } catch { }
        }
    }

    public async Task UploadClrSkinAsync(byte[] png)
    {
        var token = Settings.ClrToken;
        if (string.IsNullOrWhiteSpace(token)) { ClrStatus = "Сначала войдите в аккаунт CLR."; return; }
        try
        {
            IsBusy = true;
            ClrStatus = "Загружаю скин на avok4dostudio.ru...";
            bool slim = string.Equals(Settings.ClrSkinModel, "slim", StringComparison.OrdinalIgnoreCase);
            var state = await _clr.SetSkinAsync(token, png, slim);
            ApplyClrState(state);
            ClrStatus = "✓ Скин установлен! Он появится в игре при запуске под аккаунтом CLR.";
            Status = ClrStatus;
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrSetSkinAsync(byte[]? png, bool slim, bool reset = false)
    {
        var token = Settings.ClrToken;
        if (string.IsNullOrWhiteSpace(token)) { ClrStatus = "Сначала войдите в аккаунт CLR."; return; }
        try
        {
            IsBusy = true;
            ClrStatus = reset ? "Сбрасываю скин..." : "Обновляю модель скина...";
            var state = await _clr.SetSkinAsync(token, reset ? null : png, slim);
            ApplyClrState(state);
            ClrStatus = reset ? "✓ Скин сброшен на стандартный." : $"✓ Модель скина: {(slim ? "тонкий (Alex)" : "классический (Steve)")}.";
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrAddFriendAsync()
    {
        var q = string.IsNullOrWhiteSpace(ClrFriendQuery) ? ClrLoginInput : ClrFriendQuery;
        if (string.IsNullOrWhiteSpace(q)) { ClrStatus = "Введите ник игрока CLR."; return; }
        try
        {
            IsBusy = true;
            var state = await _clr.FriendRequestAsync(Settings.ClrToken ?? "", q.Trim());
            ClrFriendQuery = "";
            ApplyClrState(state);
            ClrStatus = state.Message ?? "Запрос в друзья отправлен.";
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrRemoveFriendAsync()
    {
        if (SelectedClrFriend == null) return;
        try
        {
            IsBusy = true;
            var state = await _clr.RemoveFriendAsync(Settings.ClrToken ?? "", SelectedClrFriend.Uuid);
            ApplyClrState(state);
            ClrStatus = $"Удален из друзей: {SelectedClrFriend?.Username ?? ""}";
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrInviteFriendAsync(Models.ClrProfile? friend)
    {
        if (friend == null) { ClrStatus = "Выберите друга из списка."; return; }
        try
        {
            IsBusy = true;
            var state = await _clr.InviteFriendAsync(Settings.ClrToken ?? "", friend.Uuid, ClrInviteServer, SelectedVersion?.Id ?? "");
            Settings.ClrServer = ClrInviteServer;
            ApplyClrState(state);
            ClrStatus = state.Message ?? "Приглашение отправлено.";
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrRespondRequestAsync(bool accept)
    {
        if (SelectedClrRequest == null) return;
        try
        {
            IsBusy = true;
            var r = SelectedClrRequest;
            ClrState state = r.Type == "invite"
                ? await _clr.RespondInviteAsync(Settings.ClrToken ?? "", r.Id, accept)
                : await _clr.RespondFriendAsync(Settings.ClrToken ?? "", r.Id, accept);
            ApplyClrState(state);
            if (r.Type == "invite" && accept && !string.IsNullOrWhiteSpace(state.Server))
            {
                ClrInviteServer = state.Server;
                Settings.ClrServer = state.Server;
                ClrStatus = $"✓ Принято приглашение: {state.Server} (MC {state.Version}). Укажите этот адрес при подключении в игре.";
            }
            else ClrStatus = accept ? "✓ Запрос принят." : "Запрос отклонён.";
        }
        catch (Exception ex) { ClrStatus = "✗ " + ex.Message; }
        finally { IsBusy = false; }
    }

    private async Task ClrHeartbeatAsync(bool playing, string? server, string? version)
    {
        var token = Settings.ClrToken;
        if (string.IsNullOrWhiteSpace(token)) return;
        try { await _clr.HeartbeatAsync(token, playing, server ?? "", version ?? ""); } catch { }
    }

    private async Task SearchModsAsync()
    {
        try
        {
            IsModsBusy = true;
            ModsStatus = "Поиск на Modrinth...";
            ModResults.Clear();
            ModVersions.Clear();
            SelectedModVersion = null;
            var version = SelectedVersion?.Id ?? "";
            var results = await _modrinth.SearchAsync(ModSearchQuery, version, SelectedLoaderKind, "mod", 30);
            foreach (var m in results) ModResults.Add(m);
            ModsPageHeading = string.IsNullOrWhiteSpace(ModSearchQuery) ? "🔥  Популярные моды Modrinth" : "🔎  Результаты поиска";
            ModsStatus = results.Count == 0
                ? "Ничего не найдено. Попробуйте другой запрос или смените лоадер на вкладке «Версии»."
                : string.IsNullOrWhiteSpace(ModSearchQuery)
                    ? $"Показаны самые скачиваемые моды ({results.Count}). Введите запрос, чтобы найти моды под MC {version}."
                    : $"Найдено: {results.Count}. Выберите мод для просмотра версий.";
        }
        catch (Exception ex) { ModsStatus = "Ошибка поиска: " + ex.Message; }
        finally { IsModsBusy = false; }
    }

    private async Task LoadModVersionsAsync(ModrinthProject project)
    {
        try
        {
            IsModsBusy = true;
            ModsStatus = $"Загрузка версий для {project.Title}...";
            ModVersions.Clear();
            SelectedModVersion = null;
            var version = SelectedVersion?.Id ?? "";
            var projectId = string.IsNullOrWhiteSpace(project.ProjectId) ? project.Id : project.ProjectId;
            var versions = await _modrinth.GetVersionsAsync(projectId, version, SelectedLoaderKind);
            foreach (var v in versions.Take(20)) ModVersions.Add(v);
            SelectedModVersion = ModVersions.FirstOrDefault(v => v.VersionType == "release") ?? ModVersions.FirstOrDefault();
            ModsStatus = versions.Count == 0
                ? "Нет совместимых версий для выбранного Minecraft/лоадера."
                : $"Доступно версий: {versions.Count}. Выберите файл и нажмите «Установить».";
        }
        catch (Exception ex) { ModsStatus = "Ошибка загрузки версий: " + ex.Message; }
        finally { IsModsBusy = false; }
    }

    private async Task InstallSelectedModAsync()
    {
        if (SelectedModVersion == null) return;
        if (SelectedLoaderKind == LoaderKind.None)
        {
            ModsStatus = "Сначала выберите лоадер (Fabric, Forge или NeoForge) на вкладке «Версии и лоадеры».";
            return;
        }
        try
        {
            IsModsBusy = true;
            var modsDir = Path.Combine(EffectiveGameDir(), "mods");
            var installed = new List<string>();
            await DownloadModVersionAsync(SelectedModVersion, modsDir, installed, 0);
            if (InstallDependencies)
            {
                foreach (var dep in SelectedModVersion.Dependencies.Where(d => d.DependencyType == "required").ToList())
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(dep.ProjectId))
                        {
                            ModrinthVersion? depVersion = !string.IsNullOrWhiteSpace(dep.VersionId)
                                ? await _modrinth.GetVersionByIdAsync(dep.VersionId)
                                : null;
                            if (depVersion == null)
                            {
                                var list = await _modrinth.GetVersionsAsync(dep.ProjectId, SelectedVersion?.Id, SelectedLoaderKind);
                                depVersion = list.FirstOrDefault(v => v.VersionType == "release") ?? list.FirstOrDefault();
                            }
                            if (depVersion != null)
                                await DownloadModVersionAsync(depVersion, modsDir, installed, 0);
                        }
                    }
                    catch { }
                }
            }
            ModsStatus = $"Установлено файлов: {installed.Count}: {string.Join(", ", installed)}";
            if (installed.Count > 0)
            {
                UnlockAchievement("mods_first");
                var p = AchievementProgress("mods_ten");
                if (p.Current >= p.Goal) UnlockAchievement("mods_ten");
            }
        }
        catch (Exception ex) { ModsStatus = "Ошибка установки: " + ex.Message; }
        finally { IsModsBusy = false; }
    }

    private async Task DownloadModVersionAsync(ModrinthVersion version, string modsDir, List<string> installed, int depth)
    {
        if (depth > 3) return;
        var file = version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();
        if (file == null)
        {
            ModsStatus = $"В версии «{version.Name}» нет файла для установки.";
            return;
        }
        var path = await _modrinth.DownloadAsync(file, modsDir, new Progress<string>(s => ModsStatus = s));
        installed.Add(Path.GetFileName(path));
    }

    private void OpenModsFolder()
    {
        var modsDir = Path.Combine(EffectiveGameDir(), "mods");
        Directory.CreateDirectory(modsDir);
        try { Process.Start(new ProcessStartInfo("explorer.exe", modsDir) { UseShellExecute = true }); }
        catch (Exception ex) { ModsStatus = "Не удалось открыть папку модов: " + ex.Message; }
    }
}
