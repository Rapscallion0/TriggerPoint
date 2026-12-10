using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using Serilog;
using TriggerPoint.Core.Contracts;
using TriggerPoint.Core.Models;
using TriggerPoint.Core.Services;
using TriggerPoint.Infrastructure.Services;
using TriggerPoint.Infrastructure.Win32;
using TriggerPoint.UI.Theme;

namespace TriggerPoint.UI.Views;

public partial class ApplicationSettingsWindow : Window
{
    private static readonly ILogger Logger = Log.ForContext<ApplicationSettingsWindow>();

    private readonly IConfigRepository _repository;
    private readonly ILogManagerService _logManagerService;
    private readonly IUpdateService _updateService;
    private readonly IAppPathsService? _pathsService;
    private AppSettings _currentSettings = new();
    private List<TriggerItem> _allItems = [];
    private bool _savedExplorerMenuEnabled;
    private bool _savedTppackAssociationEnabled;
    private ThemePreference _initialTheme;
    private AccentColorChoice _initialAccent;
    private string? _initialCustomHex;
    private string? _currentCustomHex;
    private bool _isAppearanceLoaded;
    private bool _settingsSaved;
    private bool _initialRunAtStartup;
    private bool _initialRunAsAdminAtStartup;
    private bool _initialStartMinimized;
    private AppSettings _baselineSettings = new();
    private string _baselineSnapshotJson = string.Empty;
    private bool _isPopulatingUi;
    private bool _dirtyEventsHooked;
    private bool _allowCloseWithoutPrompt;
    private IReadOnlyList<SettingsSearchResult> _currentSearchResults = [];
    private SettingHighlightAdorner? _activeHighlightAdorner;
    private AdornerLayer? _activeHighlightLayer;

    public bool IsDirty { get; private set; }

    public enum SettingsCategory
    {
        Appearance,
        Shortcuts,
        System,
        Logging,
        Updates,
        Data,
        Productivity,
        Clipboard,
        Generators
    }

    private SettingsCategory _selectedCategory = SettingsCategory.Appearance;
    private readonly IProductivityService? _productivityService;
    private readonly IClipboardHistoryService? _clipboardService;
    private readonly EventHandler<AppTheme> _themeChangedHandler;

    public bool TreeDataChanged { get; private set; }

    public ApplicationSettingsWindow(
        IConfigRepository repository,
        ILogManagerService logManagerService,
        IUpdateService? updateService = null,
        SettingsCategory initialCategory = SettingsCategory.Appearance,
        IAppPathsService? pathsService = null,
        IProductivityService? productivityService = null,
        IClipboardHistoryService? clipboardService = null)
    {
        InitializeComponent();
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _logManagerService = logManagerService ?? throw new ArgumentNullException(nameof(logManagerService));
        _pathsService = pathsService ?? (Application.Current as App)?.ServiceProvider?.GetService<IAppPathsService>();
        _updateService = updateService ?? new GitHubUpdateService(repository, _pathsService);
        _productivityService = productivityService ?? (Application.Current as App)?.ServiceProvider?.GetService<IProductivityService>();
        _clipboardService = clipboardService ?? (Application.Current as App)?.ClipboardHistoryService;
        _selectedCategory = initialCategory;

        Loaded += async (s, e) =>
        {
            SelectCategory(initialCategory);
            UpdateProductivityResponsiveLayout(GetSettingsContentWidth());
            await LoadCurrentSettingsAsync();
            if (HourlyChartCanvas != null)
            {
                HourlyChartCanvas.SizeChanged += (sender, args) => RefreshProductivityUi();
            }
        };

        _themeChangedHandler = (s, theme) =>
        {
            ThemeManager.ApplyWindowIcons(this);
        };
        ThemeManager.ThemeChanged += _themeChangedHandler;

        Closed += (s, e) =>
        {
            ThemeManager.ThemeChanged -= _themeChangedHandler;
            if (!_settingsSaved)
            {
                RestoreInitialAppearancePreview();
            }
        };
    }

    public ApplicationSettingsWindow(
        IConfigRepository repository,
        ILogManagerService logManagerService,
        IUpdateService? updateService,
        IAppPathsService? pathsService)
        : this(repository, logManagerService, updateService, SettingsCategory.Appearance, pathsService)
    {
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        CenterOnOwnerOrActiveMonitor();
        ThemeManager.ApplyWindowIcons(this);
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero)
            {
                NativeMethods.BringWindowToTop(handle);
                NativeMethods.SetForegroundWindow(handle);
            }
        }
        catch { }
    }

    private void CenterOnOwnerOrActiveMonitor()
    {
        double dpiScale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double winWidth = Width > 0 ? Width : 780;
        double winHeight = Height > 0 ? Height : 620;

        // 1. If Owner is set and visible, center over Owner
        if (Owner != null && Owner.IsVisible)
        {
            CenterOverWindow(Owner, winWidth, winHeight, dpiScale);
            return;
        }

        // 2. If main window exists in App and is visible, center over it
        if (Application.Current is App app && app.MainWindow != null && app.MainWindow.IsVisible)
        {
            CenterOverWindow(app.MainWindow, winWidth, winHeight, dpiScale);
            return;
        }

        // 3. Otherwise center on the monitor where the cursor currently is (e.g. tray click)
        if (NativeMethods.GetCursorPos(out var pt))
        {
            var hMon = NativeMethods.MonitorFromPoint(pt, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                double workLeft = mi.rcWork.Left / dpiScale;
                double workTop = mi.rcWork.Top / dpiScale;
                double workWidth = (mi.rcWork.Right - mi.rcWork.Left) / dpiScale;
                double workHeight = (mi.rcWork.Bottom - mi.rcWork.Top) / dpiScale;

                Left = workLeft + Math.Max(0, (workWidth - winWidth) / 2.0);
                Top = workTop + Math.Max(0, (workHeight - winHeight) / 2.0);
                return;
            }
        }

        // Fallback: Primary Display
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + Math.Max(0, (workArea.Width - winWidth) / 2.0);
        Top = workArea.Top + Math.Max(0, (workArea.Height - winHeight) / 2.0);
    }

    private void CenterOverWindow(Window target, double winWidth, double winHeight, double dpiScale)
    {
        var targetHandle = new System.Windows.Interop.WindowInteropHelper(target).Handle;
        if (targetHandle != IntPtr.Zero)
        {
            var hMon = NativeMethods.MonitorFromWindow(targetHandle, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
            if (NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                double workLeft = mi.rcWork.Left / dpiScale;
                double workTop = mi.rcWork.Top / dpiScale;
                double workWidth = (mi.rcWork.Right - mi.rcWork.Left) / dpiScale;
                double workHeight = (mi.rcWork.Bottom - mi.rcWork.Top) / dpiScale;

                double targetCenterX = target.Left + (target.ActualWidth > 0 ? target.ActualWidth : target.Width) / 2.0;
                double targetCenterY = target.Top + (target.ActualHeight > 0 ? target.ActualHeight : target.Height) / 2.0;

                double l = targetCenterX - winWidth / 2.0;
                double t = targetCenterY - winHeight / 2.0;

                Left = Math.Clamp(l, workLeft, workLeft + Math.Max(0, workWidth - winWidth));
                Top = Math.Clamp(t, workTop, workTop + Math.Max(0, workHeight - winHeight));
                return;
            }
        }

        Left = target.Left + Math.Max(0, (target.Width - winWidth) / 2.0);
        Top = target.Top + Math.Max(0, (target.Height - winHeight) / 2.0);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        WriteIndented = false
    };

    internal static string ComputeSettingsSnapshot(AppSettings settings)
    {
        var normalized = settings.Clone();
        normalized.Normalize();
        return JsonSerializer.Serialize(normalized, SnapshotJsonOptions);
    }

    internal static bool AreSnapshotsDifferent(string? baselineSnapshot, string? currentSnapshot)
    {
        return !string.Equals(baselineSnapshot, currentSnapshot, StringComparison.Ordinal);
    }

    private async System.Threading.Tasks.Task LoadCurrentSettingsAsync()
    {
        try
        {
            _currentSettings = await _repository.LoadSettingsAsync();
            _allItems = (await _repository.LoadAsync()).ToList();

            PopulateUiFromSettings(_currentSettings, useLiveStartupState: true);
            HookSettingsEvents();
            HookGeneratorEvents();
            await RefreshRecycleBinStatusAsync();

            CaptureBaselineSnapshot();
            SettingsStatusText.Text = "Settings loaded.";
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to load application settings.");
            SettingsStatusText.Text = "Failed to load settings.";
        }
    }

    private void PopulateUiFromSettings(AppSettings settings, bool useLiveStartupState)
    {
        _isPopulatingUi = true;
        _isAppearanceLoaded = false;
        try
        {
            // Populate Log Level
            LogLevelCombo.SelectedIndex = settings.LogLevel switch
            {
                LogLevelOption.Verbose => 0,
                LogLevelOption.Debug => 1,
                LogLevelOption.Information => 2,
                LogLevelOption.Warning => 3,
                LogLevelOption.Error => 4,
                LogLevelOption.Fatal => 5,
                _ => 2
            };

            // Populate Retention Days
            RetentionDaysCombo.SelectedIndex = settings.LogRetentionDays switch
            {
                1 => 0,
                3 => 1,
                7 => 2,
                14 => 3,
                30 => 4,
                90 => 5,
                _ => 2
            };
            RetentionDaysText.Text = $"{settings.LogRetentionDays} days";

            // Populate Log Split Threshold
            LogSplitThresholdCombo.SelectedIndex = settings.LogSplitThresholdMb switch
            {
                25 => 0,
                50 => 1,
                100 => 2,
                250 => 3,
                500 => 4,
                1000 => 5,
                _ => 2
            };
            LogSplitThresholdText.Text = $"{settings.LogSplitThresholdMb} MB";

            // Populate Theme & Visuals
            _currentCustomHex = settings.CustomAccentHex;
            if (!string.IsNullOrWhiteSpace(_currentCustomHex))
            {
                UpdateCustomColorDisplay(_currentCustomHex);
            }

            ThemeCombo.SelectedIndex = settings.Theme switch
            {
                ThemePreference.System => 0,
                ThemePreference.Dark => 1,
                ThemePreference.Light => 2,
                _ => 0
            };
            SelectAccentColorSwatch(settings.AccentColor);
            _isAppearanceLoaded = true;

            EnableBackdropEffectsCheck.IsChecked = settings.EnableBackdropEffects;
            EnableUiAnimationsCheck.IsChecked = settings.EnableUiAnimations;

            // Populate Startup & Minimized
            RunAtStartupCheck.IsChecked = useLiveStartupState
                ? (IsRunAtStartupConfigured() || settings.RunAtStartup)
                : settings.RunAtStartup;
            RunAsAdminStartupCheck.IsChecked = settings.RunAsAdminAtStartup;
            RunAsAdminStartupCheck.IsEnabled = RunAtStartupCheck.IsChecked == true;
            StartMinimizedCheck.IsChecked = settings.StartMinimized;
            UpdateCurrentElevationStatusUI();
            HideWindowOnTargetCheck.IsChecked = settings.HideOnTargetWindow;
            ShowSuccessToastsCheck.IsChecked = settings.ShowSuccessToasts;
            ToastPlacementCombo.SelectedIndex = settings.ToastPlacement == ToastMonitorPlacement.ActiveMonitor ? 1 : 0;
            ToastPlacementPanel.IsEnabled = settings.ShowSuccessToasts;

            WindowPlacementCombo.SelectedIndex = settings.WindowPlacement switch
            {
                WindowStartupPlacement.RememberLast => 0,
                WindowStartupPlacement.PrimaryDisplay => 1,
                WindowStartupPlacement.CursorDisplay => 2,
                _ => 0
            };

            ValidateOnStartupCheck.IsChecked = settings.ValidateShortcutsOnStartup;
            ConfirmRevertChangesCheck.IsChecked = settings.ConfirmRevertChanges;

            // Populate Explorer Context Menu & .tppack File Association
            _savedExplorerMenuEnabled = ExplorerContextMenuHelper.IsRegistered();
            EnableExplorerMenuCheck.IsChecked = useLiveStartupState
                ? _savedExplorerMenuEnabled
                : settings.EnableExplorerContextMenu;
            UpdateExplorerMenuStatusBadge();

            _savedTppackAssociationEnabled = FileAssociationHelper.IsRegistered();
            EnableTppackAssociationCheck.IsChecked = useLiveStartupState
                ? _savedTppackAssociationEnabled
                : settings.EnableTppackFileAssociation;
            UpdateTppackAssociationStatusBadge();

            // Populate Global Shortcuts
            OpenSettingsHotkeyRecorder.Binding = settings.OpenSettingsHotkey;
            CommandPaletteHotkeyRecorder.Binding = settings.CommandPaletteHotkey;
            CommandPaletteAppHotkeyRecorder.Binding = settings.CommandPaletteAppHotkey;
            CommandPaletteSnippetHotkeyRecorder.Binding = settings.CommandPaletteSnippetHotkey;
            CommandPaletteWorkflowHotkeyRecorder.Binding = settings.CommandPaletteWorkflowHotkey;
            CommandPaletteFolderHotkeyRecorder.Binding = settings.CommandPaletteFolderHotkey;
            CommandPaletteServiceHotkeyRecorder.Binding = settings.CommandPaletteServiceHotkey;
            CheatSheetHotkeyRecorder.Binding = settings.CheatSheetHotkey;
            GlobalClipboardHotkeyRecorder.Binding = settings.ClipboardHotkey;
            ShowSnippetKeywordsInCommandPaletteCheck.IsChecked = settings.ShowSnippetKeywordsInCommandPalette;
            CommandPalettePinnedDefaultCheck.IsChecked = settings.CommandPalettePinnedDefault;
            CommandPaletteIncludeClipboardInAllCheck.IsChecked = settings.CommandPaletteIncludeClipboardInAll;
            SelectComboByTag(CommandPaletteMaxClipboardResultsCombo, settings.CommandPaletteMaxClipboardResultsInAll);
            CommandPaletteIncludeServicesInAllCheck.IsChecked = settings.CommandPaletteIncludeServicesInAll;
            SelectComboByTag(CommandPaletteMaxServicesResultsCombo, settings.CommandPaletteMaxServiceResultsInAll);
            CheckHotkeyConflicts();

            // Populate Abbreviation Expander settings
            EnableAbbreviationExpanderCheck.IsChecked = settings.EnableAbbreviationExpander;
            AbbreviationCaseSensitiveCheck.IsChecked = settings.AbbreviationCaseSensitive;
            AbbreviationSuppressInFullScreenGamesCheck.IsChecked = settings.AbbreviationSuppressInFullScreenGames;
            AbbreviationGlobalExcludedProcessesBox.Text = settings.AbbreviationGlobalExcludedProcesses != null
                ? string.Join(", ", settings.AbbreviationGlobalExcludedProcesses)
                : string.Empty;
            EnableAbbreviationSoundFeedbackCheck.IsChecked = settings.EnableAbbreviationSoundFeedback;
            AbbreviationSoundProfileCombo.SelectedIndex = settings.AbbreviationSound switch
            {
                AbbreviationSoundProfile.SoftChime => 1,
                AbbreviationSoundProfile.ModernBlip => 2,
                _ => 0
            };
            EnableAbbreviationVisualFeedbackCheck.IsChecked = settings.EnableAbbreviationVisualFeedback;

            // Populate Clipboard History settings
            EnableClipboardHistoryCheck.IsChecked = settings.EnableClipboardHistory;
            ClipboardHotkeyRecorder.Binding = settings.ClipboardHotkey;
            SelectPresetOrCustom(ClipboardMaxItemsCombo, ClipboardMaxItemsCustomPanel, ClipboardMaxItemsCustomInput, settings.ClipboardMaxItems);
            SelectPresetOrCustom(ClipboardMaxStorageCombo, ClipboardMaxStorageCustomPanel, ClipboardMaxStorageCustomInput, settings.ClipboardMaxTotalStorageMb);
            SelectPresetOrCustom(ClipboardRetentionDaysCombo, ClipboardRetentionDaysCustomPanel, ClipboardRetentionDaysCustomInput, settings.ClipboardRetentionDays);
            SelectComboByTag(ClipboardMaxItemSizeCombo, settings.ClipboardMaxItemSizeMb);
            RefreshClipboardStorageText();

            // Populate Generator Defaults
            PasswordLengthSlider.Value = settings.DefaultPasswordLength;
            PasswordLengthText.Text = $"{settings.DefaultPasswordLength} chars";
            PasswordIncludeUppercaseCheck.IsChecked = settings.DefaultPasswordIncludeUppercase;
            PasswordIncludeLowercaseCheck.IsChecked = settings.DefaultPasswordIncludeLowercase;
            PasswordIncludeDigitsCheck.IsChecked = settings.DefaultPasswordIncludeDigits;
            PasswordIncludeSpecialCheck.IsChecked = settings.DefaultPasswordIncludeSpecial;
            PasswordExcludeAmbiguousCheck.IsChecked = settings.DefaultPasswordExcludeAmbiguous;

            PassphraseWordCountSlider.Value = settings.DefaultPassphraseWordCount;
            PassphraseWordCountText.Text = $"{settings.DefaultPassphraseWordCount} words";
            SelectComboByTag(PassphraseSeparatorCombo, settings.DefaultPassphraseSeparator.ToString());
            PassphraseCapitalizeCheck.IsChecked = settings.DefaultPassphraseCapitalize;
            PassphraseIncludeNumberCheck.IsChecked = settings.DefaultPassphraseIncludeNumber;
            SelectComboByTag(PassphraseLeetModeCombo, settings.DefaultPassphraseLeetMode.ToString());
            SelectComboByTag(PassphraseLeetIntensityCombo, settings.DefaultPassphraseLeetIntensity.ToString());

            SelectComboByTag(GuidFormatCombo, settings.DefaultGuidFormat.ToString());
            GeneratorCandidateCountSlider.Value = settings.GeneratorCandidateCount;
            GeneratorCandidateCountText.Text = $"{settings.GeneratorCandidateCount} candidates";

            UpdateGeneratorPreview();

            // Populate Recycle Bin retention
            bool neverDelete = settings.RecycleBinRetentionDays == 0;
            NeverDeleteRecycleCheck.IsChecked = neverDelete;
            RecycleRetentionDaysInput.IsEnabled = !neverDelete;
            RecycleRetentionDaysInput.Text = neverDelete ? "0" : settings.RecycleBinRetentionDays.ToString();

            // Populate Portable mode specifics
            if (_pathsService?.IsPortable == true)
            {
                PortableBadge.Visibility = Visibility.Visible;
                PortableStartupAdvisoryBorder.Visibility = Visibility.Visible;
                CleanupHostIntegrationOnExitCheck.Visibility = Visibility.Visible;
            }
            else
            {
                PortableBadge.Visibility = Visibility.Collapsed;
                PortableStartupAdvisoryBorder.Visibility = Visibility.Collapsed;
                CleanupHostIntegrationOnExitCheck.Visibility = Visibility.Collapsed;
            }
            CleanupHostIntegrationOnExitCheck.IsChecked = settings.CleanupHostIntegrationOnExit;

            if (_pathsService != null)
            {
                DataDirectoryPathText.Text = _pathsService.BaseDataDirectory;
                if (_pathsService.IsPortable)
                {
                    StorageModeTitleText.Text = "Storage Mode: Portable";
                    DataStorageModeBadgeText.Text = "Portable (data/)";
                }
                else
                {
                    StorageModeTitleText.Text = "Storage Mode: Standard";
                    DataStorageModeBadgeText.Text = "Installed (%APPDATA%)";
                }
            }

            // Populate Update Settings & Backup telemetry
            PopulateUpdateSettingsUI();
            UpdateBackupCardUI();
            UpdateDependentControlStates();
        }
        finally
        {
            _isAppearanceLoaded = true;
            _isPopulatingUi = false;
        }
    }

    private void HookSettingsEvents()
    {
        if (_dirtyEventsHooked) return;
        _dirtyEventsHooked = true;

        void OnDirty(object? s, EventArgs e) => UpdateDirtyState();
        void OnRoutedDirty(object s, RoutedEventArgs e) => UpdateDirtyState();

        // System startup & toast dependencies
        RunAtStartupCheck.Checked += (s, e) => UpdateDirtyState();
        RunAtStartupCheck.Unchecked += (s, e) =>
        {
            RunAsAdminStartupCheck.IsChecked = false;
            UpdateDirtyState();
        };
        ShowSuccessToastsCheck.Checked += (s, e) => UpdateDirtyState();
        ShowSuccessToastsCheck.Unchecked += (s, e) => UpdateDirtyState();

        // Hotkey recorders
        OpenSettingsHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteAppHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteSnippetHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteWorkflowHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteFolderHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CommandPaletteServiceHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        CheatSheetHotkeyRecorder.BindingRecorded += (s, b) => { CheckHotkeyConflicts(); UpdateDirtyState(); };
        GlobalClipboardHotkeyRecorder.BindingRecorded += (s, b) =>
        {
            if (ClipboardHotkeyRecorder != null && !Equals(ClipboardHotkeyRecorder.Binding, b))
            {
                ClipboardHotkeyRecorder.Binding = b;
            }
            CheckHotkeyConflicts();
            UpdateDirtyState();
        };
        ClipboardHotkeyRecorder.BindingRecorded += (s, b) =>
        {
            if (GlobalClipboardHotkeyRecorder != null && !Equals(GlobalClipboardHotkeyRecorder.Binding, b))
            {
                GlobalClipboardHotkeyRecorder.Binding = b;
            }
            CheckHotkeyConflicts();
            UpdateDirtyState();
        };

        // Appearance checkboxes
        EnableBackdropEffectsCheck.Click += OnRoutedDirty;
        EnableUiAnimationsCheck.Click += OnRoutedDirty;

        // Shortcuts & Abbreviation Expander controls
        ShowSnippetKeywordsInCommandPaletteCheck.Click += OnRoutedDirty;
        CommandPalettePinnedDefaultCheck.Click += OnRoutedDirty;
        CommandPaletteIncludeClipboardInAllCheck.Click += OnRoutedDirty;
        CommandPaletteMaxClipboardResultsCombo.SelectionChanged += OnDirty;
        CommandPaletteIncludeServicesInAllCheck.Click += OnRoutedDirty;
        CommandPaletteMaxServicesResultsCombo.SelectionChanged += OnDirty;
        EnableAbbreviationExpanderCheck.Click += OnRoutedDirty;
        AbbreviationCaseSensitiveCheck.Click += OnRoutedDirty;
        AbbreviationSuppressInFullScreenGamesCheck.Click += OnRoutedDirty;
        AbbreviationGlobalExcludedProcessesBox.TextChanged += (s, e) => UpdateDirtyState();
        EnableAbbreviationSoundFeedbackCheck.Click += OnRoutedDirty;
        AbbreviationSoundProfileCombo.SelectionChanged += OnDirty;
        EnableAbbreviationVisualFeedbackCheck.Click += OnRoutedDirty;

        // System controls
        RunAsAdminStartupCheck.Click += OnRoutedDirty;
        StartMinimizedCheck.Click += OnRoutedDirty;
        HideWindowOnTargetCheck.Click += OnRoutedDirty;
        CleanupHostIntegrationOnExitCheck.Click += OnRoutedDirty;
        ToastPlacementCombo.SelectionChanged += OnDirty;
        WindowPlacementCombo.SelectionChanged += OnDirty;
        ValidateOnStartupCheck.Click += OnRoutedDirty;
        ConfirmRevertChangesCheck.Click += OnRoutedDirty;

        // Logging & Updates controls
        LogLevelCombo.SelectionChanged += OnDirty;
        RetentionDaysCombo.SelectionChanged += OnDirty;
        LogSplitThresholdCombo.SelectionChanged += OnDirty;
        UpdateFrequencyCombo.SelectionChanged += OnDirty;
        SilentInstallUpdatesCheck.Click += OnRoutedDirty;
        ShowUpdateDialogOnStartupCheck.Click += OnRoutedDirty;
        IncludePreReleasesCheck.Click += OnRoutedDirty;

        // Data & Clipboard controls
        RecycleRetentionDaysInput.TextChanged += (s, e) => UpdateDirtyState();
        EnableClipboardHistoryCheck.Click += OnRoutedDirty;
        ClipboardMaxItemSizeCombo.SelectionChanged += OnDirty;
    }

    private AppSettings CaptureSettingsFromUi(AppSettings baseSettings)
    {
        var result = baseSettings.Clone();

        result.LogLevel = LogLevelCombo.SelectedIndex switch
        {
            0 => LogLevelOption.Verbose,
            1 => LogLevelOption.Debug,
            2 => LogLevelOption.Information,
            3 => LogLevelOption.Warning,
            4 => LogLevelOption.Error,
            5 => LogLevelOption.Fatal,
            _ => LogLevelOption.Information
        };
        result.LogRetentionDays = GetSelectedRetentionDays();
        result.LogSplitThresholdMb = GetSelectedLogSplitThreshold();

        result.Theme = ThemeCombo.SelectedIndex switch
        {
            0 => ThemePreference.System,
            1 => ThemePreference.Dark,
            2 => ThemePreference.Light,
            _ => ThemePreference.System
        };
        result.AccentColor = GetSelectedAccentChoice();
        result.CustomAccentHex = _currentCustomHex;
        result.EnableBackdropEffects = EnableBackdropEffectsCheck.IsChecked == true;
        result.EnableUiAnimations = EnableUiAnimationsCheck.IsChecked == true;

        result.RunAtStartup = RunAtStartupCheck.IsChecked == true;
        result.RunAsAdminAtStartup = RunAsAdminStartupCheck.IsChecked == true;
        result.StartMinimized = StartMinimizedCheck.IsChecked == true;
        result.HideOnTargetWindow = HideWindowOnTargetCheck.IsChecked == true;
        result.ShowSuccessToasts = ShowSuccessToastsCheck.IsChecked == true;
        result.ToastPlacement = ToastPlacementCombo.SelectedIndex == 1
            ? ToastMonitorPlacement.ActiveMonitor
            : ToastMonitorPlacement.PrimaryMonitor;
        result.WindowPlacement = WindowPlacementCombo.SelectedIndex switch
        {
            0 => WindowStartupPlacement.RememberLast,
            1 => WindowStartupPlacement.PrimaryDisplay,
            2 => WindowStartupPlacement.CursorDisplay,
            _ => WindowStartupPlacement.RememberLast
        };
        result.ValidateShortcutsOnStartup = ValidateOnStartupCheck.IsChecked == true;
        result.ConfirmRevertChanges = ConfirmRevertChangesCheck.IsChecked == true;
        result.EnableExplorerContextMenu = EnableExplorerMenuCheck.IsChecked == true;
        result.EnableTppackFileAssociation = EnableTppackAssociationCheck.IsChecked == true;
        result.CleanupHostIntegrationOnExit = CleanupHostIntegrationOnExitCheck.IsChecked == true;

        result.OpenSettingsHotkey = OpenSettingsHotkeyRecorder.Binding;
        result.CommandPaletteHotkey = CommandPaletteHotkeyRecorder.Binding;
        result.CommandPaletteAppHotkey = CommandPaletteAppHotkeyRecorder.Binding;
        result.CommandPaletteSnippetHotkey = CommandPaletteSnippetHotkeyRecorder.Binding;
        result.CommandPaletteWorkflowHotkey = CommandPaletteWorkflowHotkeyRecorder.Binding;
        result.CommandPaletteFolderHotkey = CommandPaletteFolderHotkeyRecorder.Binding;
        result.CommandPaletteServiceHotkey = CommandPaletteServiceHotkeyRecorder.Binding;
        result.CheatSheetHotkey = CheatSheetHotkeyRecorder.Binding;
        result.ShowSnippetKeywordsInCommandPalette = ShowSnippetKeywordsInCommandPaletteCheck.IsChecked == true;
        result.CommandPalettePinnedDefault = CommandPalettePinnedDefaultCheck.IsChecked == true;
        result.CommandPaletteIncludeClipboardInAll = CommandPaletteIncludeClipboardInAllCheck.IsChecked == true;
        if (CommandPaletteMaxClipboardResultsCombo.SelectedItem is ComboBoxItem maxClipItem && int.TryParse(maxClipItem.Tag?.ToString(), out int maxClipVal))
        {
            result.CommandPaletteMaxClipboardResultsInAll = maxClipVal;
        }
        result.CommandPaletteIncludeServicesInAll = CommandPaletteIncludeServicesInAllCheck.IsChecked == true;
        if (CommandPaletteMaxServicesResultsCombo.SelectedItem is ComboBoxItem maxSvcItem && int.TryParse(maxSvcItem.Tag?.ToString(), out int maxSvcVal))
        {
            result.CommandPaletteMaxServiceResultsInAll = maxSvcVal;
        }

        result.EnableAbbreviationExpander = EnableAbbreviationExpanderCheck.IsChecked == true;
        result.AbbreviationCaseSensitive = AbbreviationCaseSensitiveCheck.IsChecked == true;
        result.AbbreviationSuppressInFullScreenGames = AbbreviationSuppressInFullScreenGamesCheck.IsChecked == true;
        result.AbbreviationGlobalExcludedProcesses = AbbreviationGlobalExcludedProcessesBox.Text
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        result.EnableAbbreviationSoundFeedback = EnableAbbreviationSoundFeedbackCheck.IsChecked == true;
        result.AbbreviationSound = AbbreviationSoundProfileCombo.SelectedIndex switch
        {
            1 => AbbreviationSoundProfile.SoftChime,
            2 => AbbreviationSoundProfile.ModernBlip,
            _ => AbbreviationSoundProfile.SubtleClick
        };
        result.EnableAbbreviationVisualFeedback = EnableAbbreviationVisualFeedbackCheck.IsChecked == true;

        result.UpdateFrequency = UpdateFrequencyCombo.SelectedIndex switch
        {
            0 => UpdateCheckFrequency.OnStartup,
            1 => UpdateCheckFrequency.Daily,
            2 => UpdateCheckFrequency.Weekly,
            3 => UpdateCheckFrequency.Monthly,
            4 => UpdateCheckFrequency.ManualOnly,
            _ => UpdateCheckFrequency.Daily
        };
        result.SilentInstallUpdates = SilentInstallUpdatesCheck.IsChecked == true;
        result.ShowUpdateDialogOnStartup = ShowUpdateDialogOnStartupCheck.IsChecked == true;
        result.IncludePreReleases = IncludePreReleasesCheck.IsChecked == true;

        int recycleDays = baseSettings.RecycleBinRetentionDays > 0 ? baseSettings.RecycleBinRetentionDays : 30;
        if (NeverDeleteRecycleCheck.IsChecked == true)
        {
            recycleDays = 0;
        }
        else if (int.TryParse(RecycleRetentionDaysInput.Text.Trim(), out int parsedDays))
        {
            recycleDays = Math.Clamp(parsedDays, 1, 3650);
        }
        result.RecycleBinRetentionDays = recycleDays;

        result.EnableClipboardHistory = EnableClipboardHistoryCheck.IsChecked == true;
        result.ClipboardHotkey = GlobalClipboardHotkeyRecorder?.Binding ?? ClipboardHotkeyRecorder.Binding;
        result.ClipboardMaxItems = ReadPresetOrCustom(
            ClipboardMaxItemsCombo, ClipboardMaxItemsCustomInput, min: 5, max: 50000, fallback: baseSettings.ClipboardMaxItems);
        result.ClipboardMaxTotalStorageMb = ReadPresetOrCustom(
            ClipboardMaxStorageCombo, ClipboardMaxStorageCustomInput, min: 10, max: 10240, fallback: baseSettings.ClipboardMaxTotalStorageMb);
        result.ClipboardRetentionDays = ReadPresetOrCustom(
            ClipboardRetentionDaysCombo, ClipboardRetentionDaysCustomInput, min: 1, max: 3650, fallback: baseSettings.ClipboardRetentionDays);
        if (ClipboardMaxItemSizeCombo.SelectedItem is ComboBoxItem sizeItem && int.TryParse(sizeItem.Tag?.ToString(), out int sizeVal))
        {
            result.ClipboardMaxItemSizeMb = sizeVal;
        }

        result.DefaultPasswordLength = (int)Math.Clamp(PasswordLengthSlider.Value, 4, 256);
        result.DefaultPasswordIncludeUppercase = PasswordIncludeUppercaseCheck.IsChecked == true;
        result.DefaultPasswordIncludeLowercase = PasswordIncludeLowercaseCheck.IsChecked == true;
        result.DefaultPasswordIncludeDigits = PasswordIncludeDigitsCheck.IsChecked == true;
        result.DefaultPasswordIncludeSpecial = PasswordIncludeSpecialCheck.IsChecked == true;
        result.DefaultPasswordExcludeAmbiguous = PasswordExcludeAmbiguousCheck.IsChecked == true;

        result.DefaultPassphraseWordCount = (int)Math.Clamp(PassphraseWordCountSlider.Value, 2, 12);
        if (PassphraseSeparatorCombo.SelectedItem is ComboBoxItem sepItem &&
            Enum.TryParse<PassphraseSeparatorOption>(sepItem.Tag?.ToString(), out var sepOpt))
        {
            result.DefaultPassphraseSeparator = sepOpt;
        }
        result.DefaultPassphraseCapitalize = PassphraseCapitalizeCheck.IsChecked == true;
        result.DefaultPassphraseIncludeNumber = PassphraseIncludeNumberCheck.IsChecked == true;
        if (PassphraseLeetModeCombo.SelectedItem is ComboBoxItem leetItem &&
            Enum.TryParse<PassphraseLeetMode>(leetItem.Tag?.ToString(), out var leetMode))
        {
            result.DefaultPassphraseLeetMode = leetMode;
        }
        if (PassphraseLeetIntensityCombo.SelectedItem is ComboBoxItem intItem &&
            Enum.TryParse<PassphraseLeetIntensity>(intItem.Tag?.ToString(), out var leetIntensity))
        {
            result.DefaultPassphraseLeetIntensity = leetIntensity;
        }
        if (GuidFormatCombo.SelectedItem is ComboBoxItem guidItem &&
            Enum.TryParse<GuidFormatOption>(guidItem.Tag?.ToString(), out var guidFmt))
        {
            result.DefaultGuidFormat = guidFmt;
        }
        result.GeneratorCandidateCount = (int)Math.Clamp(GeneratorCandidateCountSlider.Value, 1, 25);

        result.Normalize();
        return result;
    }

    private void CaptureBaselineSnapshot()
    {
        _baselineSettings = CaptureSettingsFromUi(_currentSettings);
        _baselineSnapshotJson = ComputeSettingsSnapshot(_baselineSettings);
        _initialTheme = _baselineSettings.Theme;
        _initialAccent = _baselineSettings.AccentColor;
        _initialCustomHex = _baselineSettings.CustomAccentHex;
        _initialRunAtStartup = _baselineSettings.RunAtStartup;
        _initialRunAsAdminAtStartup = _baselineSettings.RunAsAdminAtStartup;
        _initialStartMinimized = _baselineSettings.StartMinimized;
        SetDirtyState(false);
    }

    internal readonly record struct DependentControlStates(
        bool IsPassphraseLeetIntensityEnabled,
        bool IsAbbreviationExpanderOptionsEnabled,
        bool IsAbbreviationSoundOptionsEnabled,
        bool IsClipboardHistoryFeaturesEnabled,
        bool IsCommandPaletteClipboardMaxResultsEnabled,
        bool IsCommandPaletteServicesMaxResultsEnabled,
        bool IsStartupAdminEnabled,
        bool IsToastPlacementEnabled,
        bool IsStartupUpdateDialogPromptEnabled,
        bool IsRecycleRetentionDaysEnabled);

    internal static DependentControlStates ComputeDependentControlStates(AppSettings settings)
    {
        bool expanderEnabled = settings.EnableAbbreviationExpander;
        bool clipboardEnabled = settings.EnableClipboardHistory;
        return new DependentControlStates(
            IsPassphraseLeetIntensityEnabled: settings.DefaultPassphraseLeetMode != PassphraseLeetMode.None,
            IsAbbreviationExpanderOptionsEnabled: expanderEnabled,
            IsAbbreviationSoundOptionsEnabled: expanderEnabled && settings.EnableAbbreviationSoundFeedback,
            IsClipboardHistoryFeaturesEnabled: clipboardEnabled,
            IsCommandPaletteClipboardMaxResultsEnabled: clipboardEnabled && settings.CommandPaletteIncludeClipboardInAll,
            IsCommandPaletteServicesMaxResultsEnabled: settings.CommandPaletteIncludeServicesInAll,
            IsStartupAdminEnabled: settings.RunAtStartup,
            IsToastPlacementEnabled: settings.ShowSuccessToasts,
            IsStartupUpdateDialogPromptEnabled: settings.UpdateFrequency != UpdateCheckFrequency.ManualOnly,
            IsRecycleRetentionDaysEnabled: settings.RecycleBinRetentionDays != 0);
    }

    private static void ApplyEnabledState(UIElement? element, bool enabled, bool dimWhenDisabled = true)
    {
        if (element == null) return;
        element.IsEnabled = enabled;
        element.Opacity = enabled || !dimWhenDisabled ? 1.0 : 0.5;
    }

    private void UpdateDependentControlStates()
    {
        var states = ComputeDependentControlStates(CaptureSettingsFromUi(_currentSettings));

        ApplyEnabledState(PassphraseLeetIntensityRow, states.IsPassphraseLeetIntensityEnabled);
        ApplyEnabledState(AbbreviationExpanderOptionsPanel, states.IsAbbreviationExpanderOptionsEnabled);
        ApplyEnabledState(AbbreviationSoundOptionsPanel, states.IsAbbreviationSoundOptionsEnabled, dimWhenDisabled: states.IsAbbreviationExpanderOptionsEnabled);
        ApplyEnabledState(GlobalClipboardHotkeyRow, states.IsClipboardHistoryFeaturesEnabled);
        ApplyEnabledState(CommandPaletteClipboardInclusionRow, states.IsClipboardHistoryFeaturesEnabled);
        ApplyEnabledState(CommandPaletteMaxClipboardResultsPanel, states.IsCommandPaletteClipboardMaxResultsEnabled, dimWhenDisabled: states.IsClipboardHistoryFeaturesEnabled);
        ApplyEnabledState(CommandPaletteMaxServicesResultsPanel, states.IsCommandPaletteServicesMaxResultsEnabled);
        ApplyEnabledState(ClipboardHotkeyRow, states.IsClipboardHistoryFeaturesEnabled);
        ApplyEnabledState(ClipboardLimitsCard, states.IsClipboardHistoryFeaturesEnabled);
        ApplyEnabledState(RunAsAdminStartupCheck, states.IsStartupAdminEnabled);
        ApplyEnabledState(ToastPlacementPanel, states.IsToastPlacementEnabled);
        ApplyEnabledState(ShowUpdateDialogOnStartupCheck, states.IsStartupUpdateDialogPromptEnabled);
        ApplyEnabledState(RecycleDaysPanel, states.IsRecycleRetentionDaysEnabled);
        if (RecycleRetentionDaysInput != null)
        {
            RecycleRetentionDaysInput.IsEnabled = states.IsRecycleRetentionDaysEnabled;
        }
    }

    private void UpdateDirtyState()
    {
        if (_isPopulatingUi || string.IsNullOrEmpty(_baselineSnapshotJson)) return;

        UpdateDependentControlStates();
        var currentSnapshot = ComputeSettingsSnapshot(CaptureSettingsFromUi(_currentSettings));
        SetDirtyState(AreSnapshotsDifferent(_baselineSnapshotJson, currentSnapshot));
    }

    private void SetDirtyState(bool dirty)
    {
        IsDirty = dirty;
        if (SaveSettingsBtn != null) SaveSettingsBtn.IsEnabled = dirty;
        if (RevertSettingsBtn != null) RevertSettingsBtn.IsEnabled = dirty;
        if (SettingsStatusText != null)
        {
            if (dirty)
            {
                SettingsStatusText.Text = "Unsaved changes.";
            }
            else if (SettingsStatusText.Text == "Unsaved changes.")
            {
                SettingsStatusText.Text = "Ready.";
            }
        }
    }

    private void RestoreInitialAppearancePreview()
    {
        ThemeManager.ApplyPreference(_initialTheme);
        ThemeManager.ApplyAccentColor(_initialAccent, _initialCustomHex);
    }

    private void CheckHotkeyConflicts()
    {
        var openHotkey = OpenSettingsHotkeyRecorder.Binding;
        var cmdHotkey = CommandPaletteHotkeyRecorder.Binding;
        var cmdAppHotkey = CommandPaletteAppHotkeyRecorder.Binding;
        var cmdSnippetHotkey = CommandPaletteSnippetHotkeyRecorder.Binding;
        var cmdWorkflowHotkey = CommandPaletteWorkflowHotkeyRecorder.Binding;
        var cmdFolderHotkey = CommandPaletteFolderHotkeyRecorder.Binding;
        var cmdServiceHotkey = CommandPaletteServiceHotkeyRecorder.Binding;
        var cheatSheetHotkey = CheatSheetHotkeyRecorder.Binding;
        var clipHotkey = GlobalClipboardHotkeyRecorder?.Binding ?? ClipboardHotkeyRecorder.Binding;

        var validation = HotkeyRegistryValidator.ValidateApplicationHotkeys(
            openHotkey, 
            cmdHotkey, 
            _allItems, 
            cheatSheetHotkey, 
            clipHotkey,
            cmdAppHotkey,
            cmdSnippetHotkey,
            cmdWorkflowHotkey,
            cmdFolderHotkey,
            cmdServiceHotkey);
        if (!validation.IsValid)
        {
            ShortcutConflictWarningText.Text = validation.ErrorMessage;
            ShortcutConflictWarningBorder.Visibility = Visibility.Visible;
            ShortcutNavBadge.Visibility = Visibility.Visible;
        }
        else
        {
            ShortcutConflictWarningBorder.Visibility = Visibility.Collapsed;
            ShortcutNavBadge.Visibility = Visibility.Collapsed;
        }
    }

    private async System.Threading.Tasks.Task RefreshRecycleBinStatusAsync()
    {
        try
        {
            var recycled = await _repository.LoadRecycleBinAsync();
            int count = recycled.Count;
            RecycleBinStatusText.Text = $"Recycle Bin: {count} item{(count == 1 ? "" : "s")}";
            EmptyRecycleBinBtn.IsEnabled = count > 0;
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load recycle bin status.");
            RecycleBinStatusText.Text = "Recycle Bin: Unknown";
            EmptyRecycleBinBtn.IsEnabled = false;
        }
    }

    private void NeverDeleteRecycleCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (RecycleRetentionDaysInput == null) return;
        bool never = NeverDeleteRecycleCheck.IsChecked == true;
        RecycleRetentionDaysInput.IsEnabled = !never;
        if (never)
        {
            RecycleRetentionDaysInput.Text = "0";
        }
        else if (RecycleRetentionDaysInput.Text == "0" || string.IsNullOrWhiteSpace(RecycleRetentionDaysInput.Text))
        {
            RecycleRetentionDaysInput.Text = "30";
        }
        UpdateDirtyState();
    }

    private void RecycleRetentionDaysInput_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !int.TryParse(e.Text, out _);
    }

    private void SelectAccentColorSwatch(AccentColorChoice choice)
    {
        switch (choice)
        {
            case AccentColorChoice.ElectricViolet:
                AccentRadioElectricViolet.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.CyberBlue:
                AccentRadioCyberBlue.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.EmeraldGreen:
                AccentRadioEmeraldGreen.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.SunsetOrange:
                AccentRadioSunsetOrange.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.RoseCrimson:
                AccentRadioRoseCrimson.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.WindowsSystem:
                AccentRadioWindowsSystem.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
            case AccentColorChoice.Custom:
                AccentRadioCustom.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Visible;
                if (!string.IsNullOrWhiteSpace(_currentCustomHex))
                {
                    UpdateCustomColorDisplay(_currentCustomHex);
                }
                break;
            default:
                AccentRadioIndigo.IsChecked = true;
                CustomColorPanel.Visibility = Visibility.Collapsed;
                break;
        }
    }

    private void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tagStr } && Enum.TryParse<AccentColorChoice>(tagStr, out var choice))
        {
            CustomColorPanel.Visibility = choice == AccentColorChoice.Custom ? Visibility.Visible : Visibility.Collapsed;
            if (choice == AccentColorChoice.Custom)
            {
                if (string.IsNullOrWhiteSpace(_currentCustomHex))
                {
                    _currentCustomHex = "#8B5CF6";
                    UpdateCustomColorDisplay(_currentCustomHex);
                }
                ThemeManager.ApplyAccentColor(AccentColorChoice.Custom, _currentCustomHex);
            }
            else
            {
                if (string.Equals(_currentCustomHex, "#8B5CF6", StringComparison.OrdinalIgnoreCase) &&
                    string.IsNullOrEmpty(_baselineSettings.CustomAccentHex))
                {
                    _currentCustomHex = _baselineSettings.CustomAccentHex;
                }
                ThemeManager.ApplyAccentColor(choice);
            }
            UpdateDirtyState();
        }
    }

    private void CustomColorHexInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isAppearanceLoaded) return;
        string text = CustomColorHexInput.Text.Trim();
        if (!text.StartsWith('#'))
        {
            text = "#" + text;
        }

        if (text.Length == 7 && int.TryParse(text[1..], System.Globalization.NumberStyles.HexNumber, null, out _))
        {
            _currentCustomHex = text.ToUpperInvariant();
            var col = ThemeManager.ParseHexColor(_currentCustomHex, Color.FromRgb(139, 92, 246));
            var brush = new SolidColorBrush(col);
            CustomAccentSwatchBorder.Background = brush;
            CustomColorPreviewBox.Background = brush;

            if (AccentRadioCustom.IsChecked == true)
            {
                ThemeManager.ApplyAccentColor(AccentColorChoice.Custom, _currentCustomHex);
            }
            UpdateDirtyState();
        }
    }

    private void PickCustomColorBtn_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ColorPickerDialog(_currentCustomHex ?? "#8B5CF6", _currentSettings.CustomPaletteColors)
        {
            Owner = this
        };

        if (picker.ShowDialog() == true)
        {
            _currentSettings.CustomPaletteColors = picker.GetCustomColors();
            SetCustomHex(picker.SelectedHex);
        }
    }

    private void CustomPresetDot_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hexTag })
        {
            SetCustomHex(hexTag);
        }
    }

    private void SetCustomHex(string hex)
    {
        _currentCustomHex = hex.ToUpperInvariant();
        UpdateCustomColorDisplay(_currentCustomHex);
        if (AccentRadioCustom.IsChecked != true)
        {
            AccentRadioCustom.IsChecked = true;
            CustomColorPanel.Visibility = Visibility.Visible;
        }
        ThemeManager.ApplyAccentColor(AccentColorChoice.Custom, _currentCustomHex);
        UpdateDirtyState();
    }

    private void UpdateCustomColorDisplay(string hex)
    {
        var col = ThemeManager.ParseHexColor(hex, Color.FromRgb(139, 92, 246));
        var brush = new SolidColorBrush(col);
        CustomAccentSwatchBorder.Background = brush;
        CustomColorPreviewBox.Background = brush;
        if (CustomColorHexInput.Text != hex)
        {
            CustomColorHexInput.Text = hex;
        }
    }

    private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isAppearanceLoaded) return;
        var themePref = ThemeCombo.SelectedIndex switch
        {
            0 => ThemePreference.System,
            1 => ThemePreference.Dark,
            2 => ThemePreference.Light,
            _ => ThemePreference.System
        };
        ThemeManager.ApplyPreference(themePref);
        UpdateDirtyState();
    }

    private AccentColorChoice GetSelectedAccentChoice()
    {
        if (AccentRadioCustom.IsChecked == true) return AccentColorChoice.Custom;
        if (AccentRadioElectricViolet.IsChecked == true) return AccentColorChoice.ElectricViolet;
        if (AccentRadioCyberBlue.IsChecked == true) return AccentColorChoice.CyberBlue;
        if (AccentRadioEmeraldGreen.IsChecked == true) return AccentColorChoice.EmeraldGreen;
        if (AccentRadioSunsetOrange.IsChecked == true) return AccentColorChoice.SunsetOrange;
        if (AccentRadioRoseCrimson.IsChecked == true) return AccentColorChoice.RoseCrimson;
        if (AccentRadioWindowsSystem.IsChecked == true) return AccentColorChoice.WindowsSystem;
        return AccentColorChoice.Indigo;
    }

    private async void EmptyRecycleBinBtn_Click(object sender, RoutedEventArgs e)
    {
        bool confirm = ModernMessageDialog.ShowConfirm(this,
            "Empty Recycle Bin",
            "Are you sure you want to permanently delete all items in the Recycle Bin? This action cannot be undone.",
            "Empty Bin", "Cancel");

        if (!confirm) return;

        try
        {
            await _repository.EmptyRecycleBinAsync();
            TreeDataChanged = true;
            await RefreshRecycleBinStatusAsync();
            SettingsStatusText.Text = "Recycle Bin emptied.";
            ModernMessageDialog.ShowAlert(this, "Recycle Bin Emptied", "All items have been permanently deleted.", ModernDialogType.Info);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to empty recycle bin.");
            ModernMessageDialog.ShowAlert(this, "Error", $"Failed to empty recycle bin: {ex.Message}", ModernDialogType.Error);
        }
    }

    private void UpdateBackupCardUI()
    {
        int folderCount = _allItems.Count(x => x.ActionType == ActionType.Folder);
        int actionCount = _allItems.Count(x => x.ActionType != ActionType.Folder);
        if (BackupTelemetryText != null)
        {
            BackupTelemetryText.Text = $"Current Data: {folderCount} Folder(s), {actionCount} Action(s) | Theme: {_currentSettings.Theme}, Logging: {_currentSettings.LogLevel}";
        }

        if (ExportFullBackupMenuItem != null)
        {
            ExportFullBackupMenuItem.Header = $"Complete Backup (Actions & Settings) ({folderCount} folders, {actionCount} actions)";
        }
        if (ExportTreeItemsMenuItem != null)
        {
            ExportTreeItemsMenuItem.Header = $"All Actions & Folders Only ({folderCount} folders, {actionCount} actions)";
        }
    }

    private void RetentionDaysCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RetentionDaysCombo == null || RetentionDaysText == null) return;
        int days = GetSelectedRetentionDays();
        RetentionDaysText.Text = $"{days} days";
    }

    private int GetSelectedRetentionDays() => RetentionDaysCombo.SelectedIndex switch
    {
        0 => 1,
        1 => 3,
        2 => 7,
        3 => 14,
        4 => 30,
        5 => 90,
        _ => 7
    };

    private void LogSplitThresholdCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LogSplitThresholdCombo == null || LogSplitThresholdText == null) return;
        int mb = GetSelectedLogSplitThreshold();
        LogSplitThresholdText.Text = $"{mb} MB";
    }

    private int GetSelectedLogSplitThreshold() => LogSplitThresholdCombo.SelectedIndex switch
    {
        0 => 25,
        1 => 50,
        2 => 100,
        3 => 250,
        4 => 500,
        5 => 1000,
        _ => 100
    };

    private async void SaveSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!IsDirty) return;
        await SaveSettingsCoreAsync();
    }

    private async System.Threading.Tasks.Task<bool> SaveSettingsCoreAsync()
    {
        try
        {
            var openSettingsHotkey = OpenSettingsHotkeyRecorder.Binding;
            var cmdPaletteHotkey = CommandPaletteHotkeyRecorder.Binding;
            var cmdAppHotkey = CommandPaletteAppHotkeyRecorder.Binding;
            var cmdSnippetHotkey = CommandPaletteSnippetHotkeyRecorder.Binding;
            var cmdWorkflowHotkey = CommandPaletteWorkflowHotkeyRecorder.Binding;
            var cmdFolderHotkey = CommandPaletteFolderHotkeyRecorder.Binding;
            var cmdServiceHotkey = CommandPaletteServiceHotkeyRecorder.Binding;
            var cheatSheetHotkey = CheatSheetHotkeyRecorder.Binding;
            var clipHotkey = GlobalClipboardHotkeyRecorder?.Binding ?? ClipboardHotkeyRecorder.Binding;

            var validation = HotkeyRegistryValidator.ValidateApplicationHotkeys(
                openSettingsHotkey,
                cmdPaletteHotkey,
                _allItems,
                cheatSheetHotkey,
                clipHotkey,
                cmdAppHotkey,
                cmdSnippetHotkey,
                cmdWorkflowHotkey,
                cmdFolderHotkey,
                cmdServiceHotkey);
            if (!validation.IsValid)
            {
                CheckHotkeyConflicts();
                ModernMessageDialog.ShowAlert(this, "Shortcut Conflict", validation.ErrorMessage ?? "A shortcut conflict was detected.", ModernDialogType.Error);
                return false;
            }

            _currentSettings = CaptureSettingsFromUi(_currentSettings);

            bool enableExplorerMenu = _currentSettings.EnableExplorerContextMenu;
            if (enableExplorerMenu)
            {
                ExplorerContextMenuHelper.Register(isPortable: _pathsService?.IsPortable ?? false);
            }
            else
            {
                ExplorerContextMenuHelper.Unregister();
            }
            _savedExplorerMenuEnabled = ExplorerContextMenuHelper.IsRegistered();
            UpdateExplorerMenuStatusBadge();

            bool enableTppackAssoc = _currentSettings.EnableTppackFileAssociation;
            if (enableTppackAssoc != _savedTppackAssociationEnabled)
            {
                if (enableTppackAssoc)
                {
                    FileAssociationHelper.Register(isPortable: _pathsService?.IsPortable ?? false);
                }
                else
                {
                    FileAssociationHelper.Unregister();
                }
                _savedTppackAssociationEnabled = FileAssociationHelper.IsRegistered();
                UpdateTppackAssociationStatusBadge();
            }

            // 1. Persist to appsettings.json
            await _repository.SaveSettingsAsync(_currentSettings);
            (Application.Current as App)?.UpdateCachedSettings(_currentSettings);
            _clipboardService?.ReloadSettings();

            // 2. Dynamically apply log level at runtime without app restart
            _logManagerService.UpdateLogLevel(_currentSettings.LogLevel);

            // 3. Apply theme and accent preference immediately
            ThemeManager.ApplyPreference(_currentSettings.Theme);
            ThemeManager.ApplyAccentColor(_currentSettings.AccentColor, _currentSettings.CustomAccentHex);
            _settingsSaved = true;

            // 4. Configure Windows Startup Registry Key / Task Scheduler only when startup settings changed
            if (ShouldUpdateStartupRegistration(
                    _initialRunAtStartup, _initialRunAsAdminAtStartup, _initialStartMinimized,
                    _currentSettings.RunAtStartup, _currentSettings.RunAsAdminAtStartup, _currentSettings.StartMinimized))
            {
                SetRunAtStartup(_currentSettings.RunAtStartup, _currentSettings.RunAsAdminAtStartup, _currentSettings.StartMinimized);
            }

            CaptureBaselineSnapshot();

            Logger.Information("Application settings successfully updated. LogLevel={LogLevel}, RetentionDays={RetentionDays}, SplitThreshold={SplitThreshold}MB, Theme={Theme}, Startup={Startup}, RecycleDays={RecycleDays}",
                _currentSettings.LogLevel, _currentSettings.LogRetentionDays, _currentSettings.LogSplitThresholdMb, _currentSettings.Theme, _currentSettings.RunAtStartup, _currentSettings.RecycleBinRetentionDays);

            _allowCloseWithoutPrompt = true;
            DialogResult = true;
            Close();
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to save application settings.");
            ModernMessageDialog.ShowAlert(this, "Settings Error", $"Failed to save application settings: {ex.Message}", ModernDialogType.Error);
            return false;
        }
    }

    private async void RevertSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!IsDirty) return;

        if (_baselineSettings.ConfirmRevertChanges)
        {
            var dialog = new ConfirmationDialog(
                "Are you sure you want to revert all unsaved changes in Application Settings? Unsaved modifications will be permanently lost.",
                "Revert Unsaved Changes",
                "Revert Changes",
                "Keep Editing",
                showDoNotAskAgain: true)
            {
                Owner = this
            };

            if (dialog.ShowDialog() != true || !dialog.Confirmed)
            {
                return;
            }

            if (dialog.DoNotAskAgain)
            {
                _baselineSettings.ConfirmRevertChanges = false;
                _currentSettings.ConfirmRevertChanges = false;
                await _repository.SaveSettingsAsync(_baselineSettings);
                (Application.Current as App)?.UpdateCachedSettings(_baselineSettings);
            }
        }

        _currentSettings = _baselineSettings.Clone();
        PopulateUiFromSettings(_baselineSettings, useLiveStartupState: false);
        RestoreInitialAppearancePreview();

        _baselineSnapshotJson = ComputeSettingsSnapshot(CaptureSettingsFromUi(_baselineSettings));
        SetDirtyState(false);
        SettingsStatusText.Text = "Reverted unsaved changes.";
    }

    private void EnableExplorerMenuCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdateExplorerMenuStatusBadge();
        UpdateDirtyState();
    }

    private void EnableTppackAssociationCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdateTppackAssociationStatusBadge();
        UpdateDirtyState();
    }

    private void UpdateExplorerMenuStatusBadge() =>
        UpdateShellRegistrationBadge(EnableExplorerMenuCheck, _savedExplorerMenuEnabled, ExplorerMenuStatusBadge, ExplorerMenuStatusText);

    private void UpdateTppackAssociationStatusBadge() =>
        UpdateShellRegistrationBadge(EnableTppackAssociationCheck, _savedTppackAssociationEnabled, TppackAssocStatusBadge, TppackAssocStatusText);

    private void UpdateShellRegistrationBadge(CheckBox? checkBox, bool savedState, Border? badge, TextBlock? statusText)
    {
        if (checkBox == null || badge == null || statusText == null) return;
        bool isChecked = checkBox.IsChecked == true;

        if (isChecked == savedState)
        {
            if (savedState)
            {
                statusText.Text = "Enabled";
                badge.Background = (System.Windows.Media.Brush)FindResource("SuccessSubtleBrush");
                statusText.Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            }
            else
            {
                statusText.Text = "Disabled";
                badge.Background = (System.Windows.Media.Brush)FindResource("ErrorSubtleBrush");
                statusText.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush");
            }
        }
        else
        {
            statusText.Text = isChecked ? "Enable after save" : "Disable after save";
            badge.Background = (System.Windows.Media.Brush)FindResource("WarningSubtleBrush");
            statusText.Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush");
        }
    }

    private void OpenLogsFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        _logManagerService.OpenLogDirectory();
    }

    private void UpdateCurrentElevationStatusUI()
    {
        if (CurrentElevationStatusBadge == null || CurrentElevationStatusText == null || CurrentElevationDescriptionText == null || RestartAsAdminBtn == null) return;

        bool isElevated = TriggerPoint.Infrastructure.Services.WindowsServiceManager.IsRunningElevated();
        if (HeaderRestartAsAdminBtn != null && HeaderAdminBadge != null)
        {
            HeaderRestartAsAdminBtn.Visibility = Visibility.Visible;
            if (isElevated)
            {
                HeaderRestartAsAdminBtn.Content = "🔄 Restart as Standard User";
                HeaderRestartAsAdminBtn.ToolTip = "Restart TriggerPoint without Administrator privileges (Standard User)";
                HeaderAdminBadge.Visibility = Visibility.Visible;
            }
            else
            {
                HeaderRestartAsAdminBtn.Content = "🛡️ Restart as Admin";
                HeaderRestartAsAdminBtn.ToolTip = "Restart TriggerPoint with Administrator privileges";
                HeaderAdminBadge.Visibility = Visibility.Collapsed;
            }
        }

        if (isElevated)
        {
            CurrentElevationStatusBadge.Background = TryFindResource("SuccessSubtleBrush") as System.Windows.Media.Brush ?? new SolidColorBrush(Color.FromArgb(40, 46, 204, 113));
            CurrentElevationStatusText.Text = "Running as Administrator";
            CurrentElevationStatusText.Foreground = TryFindResource("SuccessBrush") as System.Windows.Media.Brush ?? new SolidColorBrush(Color.FromRgb(46, 204, 113));
            CurrentElevationDescriptionText.Text = "TriggerPoint is running with full elevated privileges. Windows service operations and administrative hotkeys can run without UAC restrictions.";
            RestartAsAdminBtn.Content = "🔄 Restart as Standard User";
            RestartAsAdminBtn.ToolTip = "Relaunches TriggerPoint with standard user privileges, removing Administrator elevation";
        }
        else
        {
            CurrentElevationStatusBadge.Background = TryFindResource("BgTertiaryBrush") as System.Windows.Media.Brush;
            CurrentElevationStatusText.Text = "Standard User (Un-elevated)";
            CurrentElevationStatusText.Foreground = TryFindResource("TextSecondaryBrush") as System.Windows.Media.Brush;
            CurrentElevationDescriptionText.Text = "TriggerPoint is running as a standard user. Windows Service operations and controlling elevated windows require Administrator privileges.";
            RestartAsAdminBtn.Content = "🛡️ Restart as Administrator";
            RestartAsAdminBtn.ToolTip = "Relaunches TriggerPoint with elevated Administrator privileges via Windows UAC";
        }
    }

    private void RestartAsAdminBtn_Click(object sender, RoutedEventArgs e)
    {
        bool isElevated = TriggerPoint.Infrastructure.Services.WindowsServiceManager.IsRunningElevated();

        SettingsStatusText.Text = isElevated
            ? "Restarting TriggerPoint as Standard User... 🔄"
            : "Prompting for Administrator elevation... 🛡️";

        if (Application.Current is App app)
        {
            bool started = isElevated
                ? app.RestartApplication(asAdmin: false, forceUnelevated: true)
                : app.RestartApplication(asAdmin: true);

            if (!started)
            {
                SettingsStatusText.Text = "Restart was cancelled or failed.";
            }
        }
    }

    private void OpenDataFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        var path = _pathsService?.BaseDataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TriggerPoint");
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to open data folder in explorer.");
        }
    }

    private void ExportBackupBtn_Click(object sender, RoutedEventArgs e)
    {
        UpdateBackupCardUI();
        if (ExportBackupContextMenu != null)
        {
            ExportBackupContextMenu.PlacementTarget = ExportBackupBtn;
            ExportBackupContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            ExportBackupContextMenu.IsOpen = true;
        }
    }

    private async void ExportFullBackupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = ConfigurationBackupPackage.CreateFullBackup(_allItems, _currentSettings);
            var dlg = new SaveFileDialog
            {
                Title = "Export Complete Backup",
                Filter = "JSON Backup File (*.json)|*.json|All Files (*.*)|*.*",
                FileName = $"triggerpoint-backup-{DateTime.Now:yyyyMMdd-HHmm}.json"
            };

            if (dlg.ShowDialog(this) == true)
            {
                await _repository.ExportPackageAsync(dlg.FileName, package);
                SettingsStatusText.Text = $"Exported complete backup ({package.FolderCount} folders, {package.ActionCount} actions).";
                ModernMessageDialog.ShowAlert(this, "Export Complete",
                    $"Successfully exported complete backup with {package.FolderCount} folder(s), {package.ActionCount} action(s), and Application Settings to:\n{Path.GetFileName(dlg.FileName)}",
                    ModernDialogType.Info);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to export complete backup");
            ModernMessageDialog.ShowAlert(this, "Export Error", $"Failed to export backup: {ex.Message}", ModernDialogType.Error);
        }
    }

    private async void ExportTreeItemsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = ConfigurationBackupPackage.CreateTreeItems(_allItems, "All Items");
            var dlg = new SaveFileDialog
            {
                Title = "Export All Actions & Folders",
                Filter = "JSON Backup File (*.json)|*.json|All Files (*.*)|*.*",
                FileName = $"triggerpoint-actions-{DateTime.Now:yyyyMMdd-HHmm}.json"
            };

            if (dlg.ShowDialog(this) == true)
            {
                await _repository.ExportPackageAsync(dlg.FileName, package);
                SettingsStatusText.Text = $"Exported {package.FolderCount} folders and {package.ActionCount} actions.";
                ModernMessageDialog.ShowAlert(this, "Export Complete",
                    $"Successfully exported {package.FolderCount} folder(s) and {package.ActionCount} action(s) to:\n{Path.GetFileName(dlg.FileName)}",
                    ModernDialogType.Info);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to export actions and folders");
            ModernMessageDialog.ShowAlert(this, "Export Error", $"Failed to export items: {ex.Message}", ModernDialogType.Error);
        }
    }

    private async void ExportSettingsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = ConfigurationBackupPackage.CreateAppSettings(_currentSettings);
            var dlg = new SaveFileDialog
            {
                Title = "Export Application Settings",
                Filter = "JSON Backup File (*.json)|*.json|All Files (*.*)|*.*",
                FileName = $"triggerpoint-settings-{DateTime.Now:yyyyMMdd-HHmm}.json"
            };

            if (dlg.ShowDialog(this) == true)
            {
                await _repository.ExportPackageAsync(dlg.FileName, package);
                SettingsStatusText.Text = "Exported application settings.";
                ModernMessageDialog.ShowAlert(this, "Export Complete",
                    $"Successfully exported application settings to:\n{Path.GetFileName(dlg.FileName)}",
                    ModernDialogType.Info);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to export application settings");
            ModernMessageDialog.ShowAlert(this, "Export Error", $"Failed to export settings: {ex.Message}", ModernDialogType.Error);
        }
    }

    private async void ImportBackupBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = "Import / Restore Backup",
                Filter = "JSON Backup File (*.json)|*.json|All Files (*.*)|*.*"
            };

            if (dlg.ShowDialog(this) != true) return;

            var package = await _repository.ReadPackageAsync(dlg.FileName);
            if (package == null)
            {
                ModernMessageDialog.ShowAlert(this, "Import Error", "Failed to read backup package from the selected file.", ModernDialogType.Error);
                return;
            }

            if (package.ContentType == BackupContentType.AppSettings)
            {
                if (package.Settings == null)
                {
                    ModernMessageDialog.ShowAlert(this, "Import Error", "No application settings found in the package.", ModernDialogType.Warning);
                    return;
                }

                bool apply = ModernMessageDialog.ShowConfirm(this, "Apply Application Settings",
                    $"The selected file contains Application Settings:\n• Theme: {package.Settings.Theme}\n• Log Level: {package.Settings.LogLevel}\n• Retention: {package.Settings.LogRetentionDays} days\n• Split Threshold: {package.Settings.LogSplitThresholdMb} MB\n• Run at Startup: {package.Settings.RunAtStartup}\n\nApply these settings now?",
                    "Apply Settings", "Cancel");

                if (apply)
                {
                    _currentSettings = package.Settings;
                    await _repository.SaveSettingsAsync(_currentSettings);
                    _logManagerService.UpdateLogLevel(_currentSettings.LogLevel);
                    ThemeManager.ApplyPreference(_currentSettings.Theme);
                    SetRunAtStartup(_currentSettings.RunAtStartup, _currentSettings.RunAsAdminAtStartup, _currentSettings.StartMinimized);
                    await LoadCurrentSettingsAsync();
                    SettingsStatusText.Text = "Application settings restored.";
                    ModernMessageDialog.ShowAlert(this, "Settings Restored", "Application settings have been successfully updated.", ModernDialogType.Info);
                }
                return;
            }

            // Contains items (TreeItems or FullBackup)
            var choice = ModernMessageDialog.ShowImportChoiceDialog(
                this,
                "All Items",
                package.FolderCount,
                package.ActionCount,
                canReplace: true);

            if (choice == ImportChoice.Cancel) return;

            if (choice == ImportChoice.Replace)
            {
                _allItems = package.Items.Select(x => x.Clone()).ToList();
            }
            else // Merge
            {
                var idMap = new Dictionary<Guid, Guid>();
                foreach (var item in package.Items)
                {
                    idMap[item.Id] = Guid.NewGuid();
                }

                foreach (var origItem in package.Items)
                {
                    var clone = origItem.Clone();
                    clone.Id = idMap[origItem.Id];
                    if (origItem.ParentId.HasValue && idMap.TryGetValue(origItem.ParentId.Value, out var newParentGuid))
                    {
                        clone.ParentId = newParentGuid;
                    }
                    else
                    {
                        clone.ParentId = null;
                    }
                    _allItems.Add(clone);
                }
            }

            await _repository.SaveAsync(_allItems);
            TreeDataChanged = true;

            if (package.ContentType == BackupContentType.FullBackup && package.Settings != null)
            {
                _currentSettings = package.Settings;
                await _repository.SaveSettingsAsync(_currentSettings);
                _logManagerService.UpdateLogLevel(_currentSettings.LogLevel);
                ThemeManager.ApplyPreference(_currentSettings.Theme);
                SetRunAtStartup(_currentSettings.RunAtStartup, _currentSettings.RunAsAdminAtStartup, _currentSettings.StartMinimized);
                await LoadCurrentSettingsAsync();
            }
            else
            {
                UpdateBackupCardUI();
            }

            SettingsStatusText.Text = $"Restored {package.FolderCount} folder(s) and {package.ActionCount} action(s).";
            ModernMessageDialog.ShowAlert(this, "Restore Complete",
                $"Successfully imported {package.FolderCount} folder(s) and {package.ActionCount} action(s)." +
                (package.ContentType == BackupContentType.FullBackup ? " Application settings were also updated." : ""),
                ModernDialogType.Info);
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to import/restore backup");
            ModernMessageDialog.ShowAlert(this, "Import Error", $"Failed to import backup: {ex.Message}", ModernDialogType.Error);
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowCloseWithoutPrompt || !IsDirty)
        {
            if (!_settingsSaved)
            {
                RestoreInitialAppearancePreview();
            }
            return;
        }

        var choice = ModernMessageDialog.ShowUnsavedChangesDialog(
            this,
            "Application Settings",
            "You have unsaved changes in Application Settings.\n\nWhat would you like to do before closing?");

        switch (choice)
        {
            case SavePromptChoice.Cancel:
                e.Cancel = true;
                break;

            case SavePromptChoice.Discard:
                RestoreInitialAppearancePreview();
                _allowCloseWithoutPrompt = true;
                break;

            case SavePromptChoice.Save:
                e.Cancel = true;
                _ = SaveSettingsCoreAsync();
                break;
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control && e.Key == Key.F)
        {
            SearchSettingsBox.Focus();
            SearchSettingsBox.SelectAll();
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) == System.Windows.Input.ModifierKeys.Control && e.Key == Key.S)
        {
            if (IsDirty)
            {
                e.Handled = true;
                _ = SaveSettingsCoreAsync();
            }
            return;
        }

        if ((Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) == System.Windows.Input.ModifierKeys.Alt &&
            (e.Key == Key.Left || (e.Key == Key.System && e.SystemKey == Key.Left)))
        {
            if (_currentSearchResults.Count > 0 && SearchResultsListPanel.Visibility != Visibility.Visible)
            {
                ShowActiveSearchResults();
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrWhiteSpace(SearchSettingsBox.Text))
            {
                SearchSettingsBox.Text = string.Empty;
                e.Handled = true;
                return;
            }

            e.Handled = true;
            Close();
        }
    }

    internal static bool ShouldUpdateStartupRegistration(
        bool initialRunAtStartup,
        bool initialRunAsAdmin,
        bool initialStartMinimized,
        bool newRunAtStartup,
        bool newRunAsAdmin,
        bool newStartMinimized)
    {
        return initialRunAtStartup != newRunAtStartup
            || initialRunAsAdmin != newRunAsAdmin
            || initialStartMinimized != newStartMinimized;
    }

    private static bool IsRunAtStartupConfigured()
    {
        return StartupRegistrationService.IsRunAtStartupConfigured();
    }

    private static void SetRunAtStartup(bool enable, bool runAsAdmin, bool startMinimized)
    {
        StartupRegistrationService.ConfigureStartup(enable, runAsAdmin, startMinimized);
    }

    private void PopulateUpdateSettingsUI()
    {
        var currentVer = _updateService.GetCurrentVersion();
        string baseDir = AppDomain.CurrentDomain.BaseDirectory;
        string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        bool isSystem = (!string.IsNullOrEmpty(progFiles) && baseDir.StartsWith(progFiles, StringComparison.OrdinalIgnoreCase)) ||
                        (!string.IsNullOrEmpty(progFilesX86) && baseDir.StartsWith(progFilesX86, StringComparison.OrdinalIgnoreCase));
        string scope = isSystem ? "System" : "User";

        CurrentVersionInfoText.Text = $"v{currentVer} ({scope}-wide)";

        // Last Checked Text
        if (_currentSettings.LastUpdateCheckUtc.HasValue)
        {
            var localTime = _currentSettings.LastUpdateCheckUtc.Value.ToLocalTime();
            var dateStr = localTime.Date == DateTime.Today
                ? $"Today at {localTime:h:mm tt}"
                : (localTime.Date == DateTime.Today.AddDays(-1)
                    ? $"Yesterday at {localTime:h:mm tt}"
                    : localTime.ToString("MMM dd, yyyy h:mm tt"));
            LastCheckedInfoText.Text = dateStr;
        }
        else
        {
            LastCheckedInfoText.Text = "Never checked";
        }

        // Latest Version Found Text
        if (!string.IsNullOrWhiteSpace(_currentSettings.LastVersionFound))
        {
            int cmp = GitHubUpdateService.CompareVersions(_currentSettings.LastVersionFound, currentVer);
            if (cmp > 0)
            {
                LastVersionFoundText.Text = $"v{_currentSettings.LastVersionFound} (Update available)";
                LastVersionFoundText.Foreground = (System.Windows.Media.Brush)FindResource("AccentBrush");
                UpdateNavBadge.Visibility = Visibility.Visible;

                UpdateAvailableActionCard.Visibility = Visibility.Visible;
                UpdateActionTitleText.Text = $"TriggerPoint v{_currentSettings.LastVersionFound} is available";
                CheckForUpdatesBtn.Content = "⚡ Check Again";
            }
            else
            {
                LastVersionFoundText.Text = $"v{_currentSettings.LastVersionFound} (Up to date)";
                LastVersionFoundText.Foreground = (System.Windows.Media.Brush)FindResource("TextSecondaryBrush");
                UpdateNavBadge.Visibility = Visibility.Collapsed;

                UpdateAvailableActionCard.Visibility = Visibility.Collapsed;
                CheckForUpdatesBtn.Content = "⚡ Check for Updates";
            }
        }
        else
        {
            LastVersionFoundText.Text = "None recorded yet";
            LastVersionFoundText.Foreground = (System.Windows.Media.Brush)FindResource("TextMutedBrush");
            UpdateNavBadge.Visibility = Visibility.Collapsed;

            UpdateAvailableActionCard.Visibility = Visibility.Collapsed;
            CheckForUpdatesBtn.Content = "⚡ Check for Updates";
        }

        // Update Frequency
        UpdateFrequencyCombo.SelectedIndex = _currentSettings.UpdateFrequency switch
        {
            UpdateCheckFrequency.OnStartup => 0,
            UpdateCheckFrequency.Daily => 1,
            UpdateCheckFrequency.Weekly => 2,
            UpdateCheckFrequency.Monthly => 3,
            UpdateCheckFrequency.ManualOnly => 4,
            _ => 1
        };

        SilentInstallUpdatesCheck.IsChecked = _currentSettings.SilentInstallUpdates;
        ShowUpdateDialogOnStartupCheck.IsChecked = _currentSettings.ShowUpdateDialogOnStartup;
        IncludePreReleasesCheck.IsChecked = _currentSettings.IncludePreReleases;

        // Ignored version banner
        RefreshIgnoredVersionUI();
    }

    private void RefreshIgnoredVersionUI()
    {
        if (!string.IsNullOrWhiteSpace(_currentSettings.IgnoredUpdateVersion))
        {
            IgnoredVersionBorder.Visibility = Visibility.Visible;
            IgnoredVersionText.Text = $"v{_currentSettings.IgnoredUpdateVersion}";
        }
        else
        {
            IgnoredVersionBorder.Visibility = Visibility.Collapsed;
        }
    }

    private async void CheckForUpdatesBtn_Click(object sender, RoutedEventArgs e)
    {
        CheckForUpdatesBtn.IsEnabled = false;
        UpdateCheckingPanel.Visibility = Visibility.Visible;
        UpdateCheckingStatusText.Text = "Checking GitHub Releases for updates...";
        SettingsStatusText.Text = "Checking for updates...";

        try
        {
            var result = await _updateService.CheckForUpdatesAsync(isManualCheck: true);

            // Reload settings so last checked / version found are fresh
            _currentSettings = await _repository.LoadSettingsAsync();
            PopulateUpdateSettingsUI();

            UpdateCheckingPanel.Visibility = Visibility.Collapsed;
            CheckForUpdatesBtn.IsEnabled = true;

            if (result.IsUpdateAvailable)
            {
                App.LatestAvailableUpdate = result;
                SettingsStatusText.Text = $"Update v{result.LatestUpdate?.Version} available!";
                var updateDlg = new UpdateAvailableDialog(result, _updateService, _repository, _pathsService)
                {
                    Owner = this
                };
                updateDlg.ShowDialog();

                // Refresh settings after dialog closes (user may have chosen to ignore or update)
                _currentSettings = await _repository.LoadSettingsAsync();
                PopulateUpdateSettingsUI();
            }
            else if (result.IsSuccess)
            {
                App.LatestAvailableUpdate = result;
                SettingsStatusText.Text = "TriggerPoint is up to date.";
                bool viewNotes = ModernMessageDialog.ShowConfirm(
                    this,
                    "TriggerPoint is Up to Date",
                    $"You are running TriggerPoint v{_updateService.GetCurrentVersion()}.\nNo newer releases were found on GitHub.\n\nWould you like to view the latest release notes?",
                    primaryText: "📋 View Release Notes",
                    secondaryText: "Close");

                if (viewNotes && result.LatestUpdate != null)
                {
                    var viewDlg = new UpdateAvailableDialog(result, _updateService, _repository, _pathsService, isViewOnly: true)
                    {
                        Owner = this
                    };
                    viewDlg.ShowDialog();
                }
            }
            else
            {
                SettingsStatusText.Text = "Update check failed.";
                ModernMessageDialog.ShowAlert(
                    this,
                    "Update Check Failed",
                    result.ErrorMessage ?? "Could not retrieve releases from GitHub. Check your internet connection.",
                    ModernDialogType.Warning);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Unexpected error during manual update check.");
            UpdateCheckingPanel.Visibility = Visibility.Collapsed;
            CheckForUpdatesBtn.IsEnabled = true;
            SettingsStatusText.Text = "Update check failed.";
            ModernMessageDialog.ShowAlert(this, "Error", $"An unexpected error occurred: {ex.Message}", ModernDialogType.Error);
        }
    }

    private void ViewReleaseNotesBtn_Click(object sender, RoutedEventArgs e)
    {
        if (App.LatestAvailableUpdate?.LatestUpdate != null)
        {
            var dlg = new UpdateAvailableDialog(App.LatestAvailableUpdate, _updateService, _repository, _pathsService, isViewOnly: true)
            {
                Owner = this
            };
            dlg.ShowDialog();
            return;
        }

        FetchAndShowReleaseNotes();
    }

    private async void FetchAndShowReleaseNotes()
    {
        UpdateCheckingPanel.Visibility = Visibility.Visible;
        UpdateCheckingStatusText.Text = "Fetching release notes from GitHub...";
        try
        {
            var result = await _updateService.CheckForUpdatesAsync(isManualCheck: true);
            App.LatestAvailableUpdate = result;
            UpdateCheckingPanel.Visibility = Visibility.Collapsed;

            if (result.LatestUpdate != null)
            {
                var dlg = new UpdateAvailableDialog(result, _updateService, _repository, _pathsService, isViewOnly: true)
                {
                    Owner = this
                };
                dlg.ShowDialog();
            }
            else
            {
                ModernMessageDialog.ShowAlert(this, "Release Notes Unavailable", "Could not retrieve release notes from GitHub. Check your internet connection.", ModernDialogType.Warning);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to load release notes.");
            UpdateCheckingPanel.Visibility = Visibility.Collapsed;
            ModernMessageDialog.ShowAlert(this, "Error", $"Failed to fetch release notes: {ex.Message}", ModernDialogType.Error);
        }
    }

    private void ViewGitHubReleasesBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "https://github.com/Rapscallion0/TriggerPoint/releases",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to open GitHub releases URL.");
        }
    }

    private async void InstallUpdateBtn_Click(object sender, RoutedEventArgs e)
    {
        if (App.LatestAvailableUpdate?.IsUpdateAvailable == true && App.LatestAvailableUpdate.LatestUpdate != null)
        {
            var updateDlg = new UpdateAvailableDialog(App.LatestAvailableUpdate, _updateService, _repository, _pathsService)
            {
                Owner = this
            };
            updateDlg.ShowDialog();

            _currentSettings = await _repository.LoadSettingsAsync();
            _baselineSettings.IgnoredUpdateVersion = _currentSettings.IgnoredUpdateVersion;
            _baselineSettings.LastUpdateCheckUtc = _currentSettings.LastUpdateCheckUtc;
            _baselineSettings.LastVersionFound = _currentSettings.LastVersionFound;
            _baselineSnapshotJson = ComputeSettingsSnapshot(CaptureSettingsFromUi(_baselineSettings));
            PopulateUpdateSettingsUI();
            return;
        }

        // Fallback to fresh check if cached update result is not in memory
        CheckForUpdatesBtn_Click(sender, e);
    }

    private void WhatsNewBtn_Click(object sender, RoutedEventArgs e)
    {
        ViewReleaseNotesBtn_Click(sender, e);
    }

    private async void ResetIgnoredVersionBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _currentSettings.IgnoredUpdateVersion = null;
            _baselineSettings.IgnoredUpdateVersion = null;
            await _repository.SaveSettingsAsync(_currentSettings);
            _baselineSnapshotJson = ComputeSettingsSnapshot(CaptureSettingsFromUi(_baselineSettings));
            RefreshIgnoredVersionUI();
            SettingsStatusText.Text = "Ignored version reset.";
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to clear ignored update version.");
        }
    }

    #region Category Navigation & Search Engine

    private void NavCategory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            SettingsCategory category = btn.Name switch
            {
                nameof(NavAppearanceBtn) => SettingsCategory.Appearance,
                nameof(NavShortcutsBtn) => SettingsCategory.Shortcuts,
                nameof(NavSystemBtn) => SettingsCategory.System,
                nameof(NavLoggingBtn) => SettingsCategory.Logging,
                nameof(NavUpdatesBtn) => SettingsCategory.Updates,
                nameof(NavDataBtn) => SettingsCategory.Data,
                nameof(NavProductivityBtn) => SettingsCategory.Productivity,
                nameof(NavClipboardBtn) => SettingsCategory.Clipboard,
                nameof(NavGeneratorsBtn) => SettingsCategory.Generators,
                _ => SettingsCategory.Appearance
            };

            if (_currentSearchResults.Count > 0)
            {
                var topMatch = _currentSearchResults.FirstOrDefault(r => r.Entry.Category == category)?.Entry;
                if (topMatch != null)
                {
                    NavigateToSearchEntry(topMatch);
                    return;
                }
            }

            if (!string.IsNullOrEmpty(SearchSettingsBox.Text))
            {
                SearchSettingsBox.Text = string.Empty;
            }

            SelectCategory(category);
        }
    }

    private void SelectCategory(SettingsCategory category, bool preserveSearchFilter = false)
    {
        _selectedCategory = category;

        if (preserveSearchFilter && _currentSearchResults.Count > 0)
        {
            if (SearchResultsListPanel != null) SearchResultsListPanel.Visibility = Visibility.Collapsed;
            if (BackToSearchResultsBtn != null)
            {
                BackToSearchResultsBtn.Content = FormatBackToSearchResultsLabel(_currentSearchResults.Count);
                BackToSearchResultsBtn.Visibility = Visibility.Visible;
            }
        }
        else
        {
            ResetSidebarFilter();
        }

        // Update sidebar nav tags for accent styling
        NavAppearanceBtn.Tag = category == SettingsCategory.Appearance ? "Selected" : null;
        NavShortcutsBtn.Tag = category == SettingsCategory.Shortcuts ? "Selected" : null;
        NavSystemBtn.Tag = category == SettingsCategory.System ? "Selected" : null;
        NavLoggingBtn.Tag = category == SettingsCategory.Logging ? "Selected" : null;
        NavUpdatesBtn.Tag = category == SettingsCategory.Updates ? "Selected" : null;
        NavDataBtn.Tag = category == SettingsCategory.Data ? "Selected" : null;
        NavProductivityBtn.Tag = category == SettingsCategory.Productivity ? "Selected" : null;
        NavClipboardBtn.Tag = category == SettingsCategory.Clipboard ? "Selected" : null;
        NavGeneratorsBtn.Tag = category == SettingsCategory.Generators ? "Selected" : null;

        // Toggle category panels
        CategoryAppearancePanel.Visibility = category == SettingsCategory.Appearance ? Visibility.Visible : Visibility.Collapsed;
        CategoryShortcutsPanel.Visibility = category == SettingsCategory.Shortcuts ? Visibility.Visible : Visibility.Collapsed;
        CategorySystemPanel.Visibility = category == SettingsCategory.System ? Visibility.Visible : Visibility.Collapsed;
        CategoryLoggingPanel.Visibility = category == SettingsCategory.Logging ? Visibility.Visible : Visibility.Collapsed;
        CategoryUpdatesPanel.Visibility = category == SettingsCategory.Updates ? Visibility.Visible : Visibility.Collapsed;
        CategoryDataPanel.Visibility = category == SettingsCategory.Data ? Visibility.Visible : Visibility.Collapsed;
        CategoryProductivityPanel.Visibility = category == SettingsCategory.Productivity ? Visibility.Visible : Visibility.Collapsed;
        CategoryClipboardPanel.Visibility = category == SettingsCategory.Clipboard ? Visibility.Visible : Visibility.Collapsed;
        CategoryGeneratorsPanel.Visibility = category == SettingsCategory.Generators ? Visibility.Visible : Visibility.Collapsed;

        NoSearchResultsPanel.Visibility = Visibility.Collapsed;
        SettingsContentScrollViewer?.ScrollToTop();

        // Update breadcrumb and contextual subtitle
        switch (category)
        {
            case SettingsCategory.Appearance:
                CategoryBreadcrumbText.Text = "Settings > Appearance & Theme";
                CategorySubtitleText.Text = "Configure visual preferences, translucent materials, and interface micro-animations";
                break;
            case SettingsCategory.Shortcuts:
                CategoryBreadcrumbText.Text = "Settings > Shortcuts & Hotkeys";
                CategorySubtitleText.Text = "System-wide hotkeys to bring up TriggerPoint, the quick Command Palette, or the Cheat Sheet HUD";
                break;
            case SettingsCategory.System:
                CategoryBreadcrumbText.Text = "Settings > System Integration";
                CategorySubtitleText.Text = "Configure Windows startup, background launch behavior, and notification anchors";
                break;
            case SettingsCategory.Logging:
                CategoryBreadcrumbText.Text = "Settings > Diagnostics & Logging";
                CategorySubtitleText.Text = "Dynamic runtime log level and automatic daily rolling file retention";
                break;
            case SettingsCategory.Updates:
                CategoryBreadcrumbText.Text = "Settings > Updates & Maintenance";
                CategorySubtitleText.Text = "Check for newer versions and configure automatic update intervals";
                break;
            case SettingsCategory.Data:
                CategoryBreadcrumbText.Text = "Settings > Backup & Data Management";
                CategorySubtitleText.Text = "Export and import your TriggerPoint actions, folders, and application settings";
                UpdateBackupCardUI();
                break;
            case SettingsCategory.Productivity:
                CategoryBreadcrumbText.Text = "Settings > Productivity & Statistics";
                CategorySubtitleText.Text = "Keystrokes saved, time reclaimed, and automation productivity insights";
                RefreshProductivityUi();
                break;
            case SettingsCategory.Clipboard:
                CategoryBreadcrumbText.Text = "Settings > Clipboard History";
                CategorySubtitleText.Text = "Smart clipboard capture, storage retention, and unformatted paste";
                RefreshClipboardStorageText();
                break;
            case SettingsCategory.Generators:
                CategoryBreadcrumbText.Text = "Settings > Generators & Randomness";
                CategorySubtitleText.Text = "Configure default parameters, formats, candidate batch sizes, and Leetspeak rules for quick calculations";
                UpdateGeneratorPreview();
                break;
        }
    }

    private void SearchSettingsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string query = SearchSettingsBox.Text?.Trim() ?? string.Empty;
        SearchPlaceholderText.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;
        ClearSearchBtn.Visibility = string.IsNullOrEmpty(query) ? Visibility.Collapsed : Visibility.Visible;

        if (string.IsNullOrEmpty(query))
        {
            SelectCategory(_selectedCategory);
        }
        else
        {
            FilterSettings(query);
        }
    }

    private void SearchBoxBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ClearSearchBtn?.IsMouseOver == true) return;
        SearchSettingsBox.Focus();
    }

    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        SearchSettingsBox.Text = string.Empty;
        SearchSettingsBox.Focus();
    }

    private void SearchSettingsBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) == System.Windows.Input.ModifierKeys.Alt &&
            (e.Key == Key.Left || (e.Key == Key.System && e.SystemKey == Key.Left)))
        {
            if (_currentSearchResults.Count > 0 && SearchResultsListPanel.Visibility != Visibility.Visible)
            {
                ShowActiveSearchResults();
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.Escape)
        {
            SearchSettingsBox.Text = string.Empty;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && _currentSearchResults.Count > 0)
        {
            NavigateToSearchEntry(_currentSearchResults[0].Entry);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (_currentSearchResults.Count > 0)
            {
                if (SearchResultsListPanel.Visibility != Visibility.Visible)
                {
                    ShowActiveSearchResults();
                }

                if (SearchResultsListBox.Items.Count > 0)
                {
                    SearchResultsListBox.SelectedIndex = 0;
                    SearchResultsListBox.Focus();
                    if (SearchResultsListBox.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem firstItem)
                    {
                        firstItem.Focus();
                    }
                }
            }
            else
            {
                NavAppearanceBtn.Focus();
            }
            e.Handled = true;
        }
    }

    internal static IReadOnlyDictionary<SettingsCategory, string[]> CategoryKeywords { get; } =
        SettingsSearchIndex.Entries
            .GroupBy(e => e.Category)
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(e => e.Keywords)
                      .Distinct(StringComparer.OrdinalIgnoreCase)
                      .ToArray());

    internal static bool MatchesCategory(SettingsCategory cat, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        return SettingsSearchIndex.Search(query).Any(r => r.Entry.Category == cat);
    }

    private void ResetSidebarFilter()
    {
        _currentSearchResults = [];
        if (SearchResultsListPanel != null) SearchResultsListPanel.Visibility = Visibility.Collapsed;
        if (SearchResultsListBox != null) SearchResultsListBox.ItemsSource = null;
        if (BackToSearchResultsBtn != null) BackToSearchResultsBtn.Visibility = Visibility.Collapsed;

        Button[] allNavButtons =
        [
            NavAppearanceBtn, NavSystemBtn,
            NavShortcutsBtn, NavClipboardBtn, NavGeneratorsBtn,
            NavProductivityBtn,
            NavDataBtn, NavUpdatesBtn, NavLoggingBtn
        ];
        foreach (var btn in allNavButtons)
        {
            if (btn != null) btn.Visibility = Visibility.Visible;
        }

        FrameworkElement?[] groupHeaders =
        [
            NavGroupGeneralHeader, NavGroupFeaturesHeader, NavGroupInsightsHeader, NavGroupMaintenanceHeader
        ];
        foreach (var header in groupHeaders)
        {
            if (header != null) header.Visibility = Visibility.Visible;
        }

        Border?[] badges =
        [
            NavAppearanceMatchBadge, NavSystemMatchBadge,
            NavShortcutsMatchBadge, NavClipboardMatchBadge, NavGeneratorsMatchBadge,
            NavProductivityMatchBadge,
            NavDataMatchBadge, NavUpdatesMatchBadge, NavLoggingMatchBadge
        ];
        foreach (var badge in badges)
        {
            if (badge != null) badge.Visibility = Visibility.Collapsed;
        }
    }

    private void FilterSettings(string query)
    {
        ClearActiveHighlight();
        if (BackToSearchResultsBtn != null) BackToSearchResultsBtn.Visibility = Visibility.Collapsed;
        SettingsContentScrollViewer?.ScrollToTop();

        _currentSearchResults = SettingsSearchIndex.Search(query);
        var counts = SettingsSearchIndex.CountByCategory(_currentSearchResults);

        // Hide category content panels while showing exact clickable search results
        CategoryAppearancePanel.Visibility = Visibility.Collapsed;
        CategoryShortcutsPanel.Visibility = Visibility.Collapsed;
        CategorySystemPanel.Visibility = Visibility.Collapsed;
        CategoryLoggingPanel.Visibility = Visibility.Collapsed;
        CategoryUpdatesPanel.Visibility = Visibility.Collapsed;
        CategoryDataPanel.Visibility = Visibility.Collapsed;
        CategoryProductivityPanel.Visibility = Visibility.Collapsed;
        CategoryClipboardPanel.Visibility = Visibility.Collapsed;
        CategoryGeneratorsPanel.Visibility = Visibility.Collapsed;

        void UpdateNavItem(SettingsCategory category, Button navBtn, Border matchBadge, TextBlock countText)
        {
            navBtn.Tag = null;
            int count = counts.GetValueOrDefault(category, 0);
            navBtn.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            matchBadge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            countText.Text = count.ToString();
        }

        UpdateNavItem(SettingsCategory.Appearance, NavAppearanceBtn, NavAppearanceMatchBadge, NavAppearanceMatchCountText);
        UpdateNavItem(SettingsCategory.System, NavSystemBtn, NavSystemMatchBadge, NavSystemMatchCountText);
        UpdateNavItem(SettingsCategory.Shortcuts, NavShortcutsBtn, NavShortcutsMatchBadge, NavShortcutsMatchCountText);
        UpdateNavItem(SettingsCategory.Clipboard, NavClipboardBtn, NavClipboardMatchBadge, NavClipboardMatchCountText);
        UpdateNavItem(SettingsCategory.Generators, NavGeneratorsBtn, NavGeneratorsMatchBadge, NavGeneratorsMatchCountText);
        UpdateNavItem(SettingsCategory.Productivity, NavProductivityBtn, NavProductivityMatchBadge, NavProductivityMatchCountText);
        UpdateNavItem(SettingsCategory.Data, NavDataBtn, NavDataMatchBadge, NavDataMatchCountText);
        UpdateNavItem(SettingsCategory.Updates, NavUpdatesBtn, NavUpdatesMatchBadge, NavUpdatesMatchCountText);
        UpdateNavItem(SettingsCategory.Logging, NavLoggingBtn, NavLoggingMatchBadge, NavLoggingMatchCountText);

        NavGroupGeneralHeader.Visibility = (NavAppearanceBtn.Visibility == Visibility.Visible || NavSystemBtn.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
        NavGroupFeaturesHeader.Visibility = (NavShortcutsBtn.Visibility == Visibility.Visible || NavClipboardBtn.Visibility == Visibility.Visible || NavGeneratorsBtn.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
        NavGroupInsightsHeader.Visibility = NavProductivityBtn.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        NavGroupMaintenanceHeader.Visibility = (NavDataBtn.Visibility == Visibility.Visible || NavUpdatesBtn.Visibility == Visibility.Visible || NavLoggingBtn.Visibility == Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;

        if (_currentSearchResults.Count == 0)
        {
            SearchResultsListPanel.Visibility = Visibility.Collapsed;
            SearchResultsListBox.ItemsSource = null;
            NoSearchResultsPanel.Visibility = Visibility.Visible;
            NoSearchQueryText.Text = $"No settings match \"{query}\"";
            CategoryBreadcrumbText.Text = "Search Results (0 matches)";
            CategorySubtitleText.Text = "Try a different keyword or clear the search filter";
        }
        else
        {
            NoSearchResultsPanel.Visibility = Visibility.Collapsed;
            SearchResultsListBox.ItemsSource = _currentSearchResults;
            SearchResultsListPanel.Visibility = Visibility.Visible;
            CategoryBreadcrumbText.Text = $"Search Results for \"{query}\" ({_currentSearchResults.Count} {(_currentSearchResults.Count == 1 ? "match" : "matches")} across {counts.Count} {(counts.Count == 1 ? "category" : "categories")})";
            CategorySubtitleText.Text = "Click a setting or press Enter to jump directly to it";
        }
    }

    private void SearchResultCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SettingsSearchResult result })
        {
            e.Handled = true;
            NavigateToSearchEntry(result.Entry);
        }
    }

    private void SearchResultsListBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space)
        {
            if (SearchResultsListBox.SelectedItem is SettingsSearchResult result)
            {
                e.Handled = true;
                NavigateToSearchEntry(result.Entry);
            }
        }
        else if (e.Key == Key.Escape)
        {
            SearchSettingsBox.Text = string.Empty;
            SearchSettingsBox.Focus();
            e.Handled = true;
        }
    }

    private void NavigateToSearchEntry(SettingsSearchEntry entry)
    {
        SelectCategory(entry.Category, preserveSearchFilter: _currentSearchResults.Count > 0);

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            HighlightSettingTarget(entry.TargetElementName);
        });
    }

    internal static string FormatBackToSearchResultsLabel(int matchCount) =>
        matchCount > 1 ? $"← Back to results ({matchCount})" : "← Back to results";

    private void BackToSearchResultsBtn_Click(object sender, RoutedEventArgs e)
    {
        ShowActiveSearchResults();
    }

    private void ShowActiveSearchResults()
    {
        if (_currentSearchResults.Count == 0) return;

        ClearActiveHighlight();

        CategoryAppearancePanel.Visibility = Visibility.Collapsed;
        CategoryShortcutsPanel.Visibility = Visibility.Collapsed;
        CategorySystemPanel.Visibility = Visibility.Collapsed;
        CategoryLoggingPanel.Visibility = Visibility.Collapsed;
        CategoryUpdatesPanel.Visibility = Visibility.Collapsed;
        CategoryDataPanel.Visibility = Visibility.Collapsed;
        CategoryProductivityPanel.Visibility = Visibility.Collapsed;
        CategoryClipboardPanel.Visibility = Visibility.Collapsed;
        CategoryGeneratorsPanel.Visibility = Visibility.Collapsed;

        NavAppearanceBtn.Tag = null;
        NavShortcutsBtn.Tag = null;
        NavSystemBtn.Tag = null;
        NavLoggingBtn.Tag = null;
        NavUpdatesBtn.Tag = null;
        NavDataBtn.Tag = null;
        NavProductivityBtn.Tag = null;
        NavClipboardBtn.Tag = null;
        NavGeneratorsBtn.Tag = null;

        NoSearchResultsPanel.Visibility = Visibility.Collapsed;
        BackToSearchResultsBtn.Visibility = Visibility.Collapsed;

        SearchResultsListBox.ItemsSource = _currentSearchResults;
        SearchResultsListPanel.Visibility = Visibility.Visible;

        string query = SearchSettingsBox.Text?.Trim() ?? string.Empty;
        var counts = SettingsSearchIndex.CountByCategory(_currentSearchResults);
        CategoryBreadcrumbText.Text = $"Search Results for \"{query}\" ({_currentSearchResults.Count} {(_currentSearchResults.Count == 1 ? "match" : "matches")} across {counts.Count} {(counts.Count == 1 ? "category" : "categories")})";
        CategorySubtitleText.Text = "Click a setting or press Enter to jump directly to it";

        SettingsContentScrollViewer?.ScrollToTop();
    }

    private void HighlightSettingTarget(string targetElementName)
    {
        if (string.IsNullOrWhiteSpace(targetElementName)) return;

        ClearActiveHighlight();

        if (FindName(targetElementName) is not FrameworkElement target) return;

        target.BringIntoView();

        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer == null) return;

        var borderBrush = TryFindResource("AccentBrush") as Brush ?? Brushes.DeepSkyBlue;
        var fillBrush = TryFindResource("AccentSubtleBrush") as Brush ?? Brushes.Transparent;

        var adorner = new SettingHighlightAdorner(target, borderBrush, fillBrush);
        layer.Add(adorner);
        _activeHighlightAdorner = adorner;
        _activeHighlightLayer = layer;

        if (_currentSettings.EnableUiAnimations)
        {
            var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(850)))
            {
                BeginTime = TimeSpan.FromMilliseconds(550)
            };
            fade.Completed += (_, _) => ClearActiveHighlight(adorner);
            adorner.BeginAnimation(UIElement.OpacityProperty, fade);
        }
        else
        {
            var timer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1200)
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ClearActiveHighlight(adorner);
            };
            timer.Start();
        }
    }

    private void ClearActiveHighlight(SettingHighlightAdorner? specific = null)
    {
        if (specific != null && !ReferenceEquals(specific, _activeHighlightAdorner)) return;

        if (_activeHighlightAdorner != null && _activeHighlightLayer != null)
        {
            _activeHighlightLayer.Remove(_activeHighlightAdorner);
        }
        _activeHighlightAdorner = null;
        _activeHighlightLayer = null;
    }

    private sealed class SettingHighlightAdorner : Adorner
    {
        private readonly Pen _borderPen;
        private readonly Brush _fillBrush;

        public SettingHighlightAdorner(UIElement adornedElement, Brush borderBrush, Brush fillBrush)
            : base(adornedElement)
        {
            IsHitTestVisible = false;
            _borderPen = new Pen(borderBrush, 2.0);
            if (_borderPen.CanFreeze) _borderPen.Freeze();
            _fillBrush = fillBrush;
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            var size = AdornedElement.RenderSize;
            if (size.Width <= 0 || size.Height <= 0) return;

            var rect = new Rect(-4, -3, size.Width + 8, size.Height + 6);
            drawingContext.DrawRoundedRectangle(_fillBrush, _borderPen, rect, 6, 6);
        }
    }

    #endregion

    #region Productivity & Savings Dashboard

    private void ProductivityHorizon_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshProductivityUi();
    }

    private void ProductivityWpmBox_LostFocus(object sender, RoutedEventArgs e)
    {
        UpdateConfiguredWpm();
    }

    private void ProductivityWpmBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            UpdateConfiguredWpm();
        }
    }

    private void UpdateConfiguredWpm()
    {
        if (int.TryParse(ProductivityWpmBox.Text?.Trim(), out int wpm) && wpm >= 10 && wpm <= 200)
        {
            _productivityService?.SetTypingSpeedWpm(wpm);
        }
        else
        {
            ProductivityWpmBox.Text = (_productivityService?.GetTypingSpeedWpm() ?? 40).ToString();
        }
        RefreshProductivityUi();
    }

    private void TestTypingSpeedBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new TypingSpeedTestDialog { Owner = this };
        if (dlg.ShowDialog() == true && dlg.MeasuredWpm >= TypingSpeedCalculator.MinWpm)
        {
            _productivityService?.SetTypingSpeedWpm(dlg.MeasuredWpm);
            ProductivityWpmBox.Text = dlg.MeasuredWpm.ToString();
            RefreshProductivityUi();
            SettingsStatusText.Text = $"Typing speed calibrated to {dlg.MeasuredWpm} WPM.";
        }
    }

    internal readonly record struct ProductivityLayoutMode(int MetricColumns, bool StackRankings);

    internal static ProductivityLayoutMode ComputeProductivityLayoutMode(double contentWidth)
    {
        int metricColumns = contentWidth > 0 && contentWidth < 530 ? 2 : 4;
        bool stackRankings = contentWidth > 0 && contentWidth < 500;
        return new ProductivityLayoutMode(metricColumns, stackRankings);
    }

    private double GetSettingsContentWidth()
    {
        if (SettingsContentScrollViewer != null)
        {
            if (SettingsContentScrollViewer.ViewportWidth > 0) return SettingsContentScrollViewer.ViewportWidth;
            if (SettingsContentScrollViewer.ActualWidth > 0) return SettingsContentScrollViewer.ActualWidth;
        }
        return 0;
    }

    private void SettingsContentScrollViewer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdateProductivityResponsiveLayout(GetSettingsContentWidth());
    }

    private void UpdateProductivityResponsiveLayout(double contentWidth)
    {
        if (ProductivityMetricsGrid == null || ProductivityRankingsGrid == null) return;

        var mode = ComputeProductivityLayoutMode(contentWidth);
        ProductivityMetricsGrid.Columns = mode.MetricColumns;

        if (ProductivityRankingsSpacerCol != null &&
            ProductivityRankingsRightCol != null &&
            TopSnippetsByCountCard != null &&
            TopSnippetsByVolumeCard != null)
        {
            if (mode.StackRankings)
            {
                ProductivityRankingsSpacerCol.Width = new GridLength(0);
                ProductivityRankingsRightCol.Width = new GridLength(0);
                Grid.SetRow(TopSnippetsByCountCard, 0);
                Grid.SetColumn(TopSnippetsByCountCard, 0);
                Grid.SetColumnSpan(TopSnippetsByCountCard, 3);

                Grid.SetRow(TopSnippetsByVolumeCard, 1);
                Grid.SetColumn(TopSnippetsByVolumeCard, 0);
                Grid.SetColumnSpan(TopSnippetsByVolumeCard, 3);
                TopSnippetsByVolumeCard.Margin = new Thickness(0, 10, 0, 0);
            }
            else
            {
                ProductivityRankingsSpacerCol.Width = new GridLength(10);
                ProductivityRankingsRightCol.Width = new GridLength(1, GridUnitType.Star);
                Grid.SetRow(TopSnippetsByCountCard, 0);
                Grid.SetColumn(TopSnippetsByCountCard, 0);
                Grid.SetColumnSpan(TopSnippetsByCountCard, 1);

                Grid.SetRow(TopSnippetsByVolumeCard, 0);
                Grid.SetColumn(TopSnippetsByVolumeCard, 2);
                Grid.SetColumnSpan(TopSnippetsByVolumeCard, 1);
                TopSnippetsByVolumeCard.Margin = new Thickness(0);
            }
        }
    }

    private void RefreshProductivityUi()
    {
        if (CategoryProductivityPanel == null || CategoryProductivityPanel.Visibility != Visibility.Visible) return;

        UpdateProductivityResponsiveLayout(GetSettingsContentWidth());

        var window = ProductivityTimeWindow.Today;
        if (Horizon7DaysRadio?.IsChecked == true) window = ProductivityTimeWindow.Last7Days;
        else if (Horizon30DaysRadio?.IsChecked == true) window = ProductivityTimeWindow.Last30Days;
        else if (Horizon1YearRadio?.IsChecked == true) window = ProductivityTimeWindow.LastYear;
        else if (HorizonAllTimeRadio?.IsChecked == true) window = ProductivityTimeWindow.AllTime;

        int wpm = _productivityService?.GetTypingSpeedWpm() ?? 40;
        if (ProductivityWpmBox != null && !ProductivityWpmBox.IsFocused)
        {
            ProductivityWpmBox.Text = wpm.ToString();
        }

        var metrics = _productivityService?.GetMetrics(window, wpm) ?? new ProductivityDashboardMetrics();

        if (MetricKeystrokesSavedText != null) MetricKeystrokesSavedText.Text = metrics.TotalKeystrokesSaved.ToString("N0");
        if (MetricHoursSavedText != null) MetricHoursSavedText.Text = $"{metrics.HoursSaved:0.#} hrs";
        if (MetricTypingWpmSubtext != null) MetricTypingWpmSubtext.Text = $"@ {wpm} WPM";
        if (MetricSnippetsExpandedText != null) MetricSnippetsExpandedText.Text = metrics.TotalSnippetsExpanded.ToString("N0");
        if (MetricHotkeysFiredText != null) MetricHotkeysFiredText.Text = metrics.TotalHotkeysTriggered.ToString("N0");

        if (TopSnippetsByCountItemsControl != null)
        {
            TopSnippetsByCountItemsControl.ItemsSource = metrics.TopSnippetsByCount;
            if (NoSnippetsByCountText != null)
            {
                NoSnippetsByCountText.Visibility = metrics.TopSnippetsByCount.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        if (TopSnippetsByVolumeItemsControl != null)
        {
            TopSnippetsByVolumeItemsControl.ItemsSource = metrics.TopSnippetsByVolume;
            if (NoSnippetsByVolumeText != null)
            {
                NoSnippetsByVolumeText.Visibility = metrics.TopSnippetsByVolume.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        DrawHourlyChart(metrics.HourlyDistribution);
    }

    private void DrawHourlyChart(int[] hourlyCounts)
    {
        if (HourlyChartCanvas == null) return;
        HourlyChartCanvas.Children.Clear();

        double canvasWidth = HourlyChartCanvas.ActualWidth > 0 ? HourlyChartCanvas.ActualWidth : 480;
        double canvasHeight = HourlyChartCanvas.ActualHeight > 0 ? HourlyChartCanvas.ActualHeight : 64;

        int max = hourlyCounts.Length > 0 ? hourlyCounts.Max() : 0;
        int peakHour = -1;
        if (max > 0)
        {
            peakHour = Array.IndexOf(hourlyCounts, max);
        }

        if (PeakHourSummaryText != null)
        {
            if (max > 0 && peakHour >= 0)
            {
                string peakHourFormatted = DateTime.Today.AddHours(peakHour).ToString("h tt");
                PeakHourSummaryText.Text = $"Peak hour: {peakHourFormatted} ({max:N0} actions)";
            }
            else
            {
                PeakHourSummaryText.Text = "No activity in this period";
            }
        }

        double barSpacing = 2.0;
        double totalSpacing = barSpacing * 23;
        double barWidth = Math.Max(2.0, (canvasWidth - totalSpacing) / 24.0);

        for (int h = 0; h < 24; h++)
        {
            int count = h < hourlyCounts.Length ? hourlyCounts[h] : 0;
            double barHeight = max > 0 ? Math.Max(3.0, (count / (double)max) * (canvasHeight - 6.0)) : 3.0;
            double x = h * (barWidth + barSpacing);
            double y = canvasHeight - barHeight;

            bool isPeak = count > 0 && count == max;
            var brush = isPeak
                ? (TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue)
                : (count > 0 
                    ? (TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.Gray)
                    : (TryFindResource("BorderBrush") as Brush ?? Brushes.DarkGray));

            var rect = new System.Windows.Shapes.Rectangle
            {
                Width = barWidth,
                Height = barHeight,
                RadiusX = 2,
                RadiusY = 2,
                Fill = brush,
                ToolTip = $"{DateTime.Today.AddHours(h):h tt} - {count:N0} actions"
            };

            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            HourlyChartCanvas.Children.Add(rect);
        }
    }

    private async void ResetProductivityStatsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ModernMessageDialog.ShowConfirm(this, "Reset Productivity Statistics",
            "Are you sure you want to reset all lifetime and time-windowed productivity statistics?\n\nThis will clear all recorded keystrokes saved, counts, and history and cannot be undone.",
            "Reset Statistics", "Cancel", isDestructive: true))
        {
            if (_productivityService != null)
            {
                await _productivityService.ResetMetricsAsync();
            }
            RefreshProductivityUi();
            SettingsStatusText.Text = "Productivity statistics reset.";
        }
    }

    private void PreviewSoundBtn_Click(object sender, RoutedEventArgs e)
    {
        var profile = AbbreviationSoundProfileCombo.SelectedIndex switch
        {
            1 => AbbreviationSoundProfile.SoftChime,
            2 => AbbreviationSoundProfile.ModernBlip,
            _ => AbbreviationSoundProfile.SubtleClick
        };
        PlayFeedbackSound(profile);
    }

    public static void PlayFeedbackSound(AbbreviationSoundProfile profile)
    {
        Task.Run(() =>
        {
            try
            {
                switch (profile)
                {
                    case AbbreviationSoundProfile.SubtleClick:
                        Console.Beep(1200, 20);
                        break;
                    case AbbreviationSoundProfile.SoftChime:
                        Console.Beep(880, 30);
                        Console.Beep(1320, 40);
                        break;
                    case AbbreviationSoundProfile.ModernBlip:
                        Console.Beep(1760, 25);
                        break;
                    case AbbreviationSoundProfile.None:
                    default:
                        break;
                }
            }
            catch
            {
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            }
        });
    }
    #endregion

    #region Clipboard History Helpers

    private static void SelectComboByTag(ComboBox combo, int value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (int.TryParse(item.Tag?.ToString(), out int tag) && tag == value)
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private void OpenClipsFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_pathsService != null && Directory.Exists(_pathsService.ClipboardClipsDirectory))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = _pathsService.ClipboardClipsDirectory,
                    UseShellExecute = true
                });
            }
        }
        catch { }
    }

    private void PurgeClipboardBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_clipboardService == null) return;
        var confirm = ModernMessageDialog.ShowConfirm(this, "Purge Clipboard History",
            "Are you sure you want to purge unpinned clipboard history?\n\nPinned clips and images will be preserved.",
            primaryText: "Purge",
            secondaryText: "Cancel",
            isDestructive: true);
        if (confirm)
        {
            _clipboardService.PurgeHistory(olderThanDays: 0, keepPinned: true);
            RefreshClipboardStorageText();
            SettingsStatusText.Text = "Clipboard history purged.";
        }
    }

    private void RefreshClipboardStorageText()
    {
        if (ClipboardStorageUsedText == null) return;

        long usedBytes = _clipboardService?.GetTotalStorageBytes() ?? 0;
        var history = _clipboardService?.GetHistory();
        int totalClips = history?.Count ?? 0;
        int favoriteClips = history?.Count(i => i.IsPinned) ?? 0;

        int thresholdMb = ReadPresetOrCustom(
            ClipboardMaxStorageCombo, ClipboardMaxStorageCustomInput,
            min: 10, max: 10240, fallback: _currentSettings.ClipboardMaxTotalStorageMb);

        if (thresholdMb > 0)
        {
            long thresholdBytes = thresholdMb * 1024L * 1024L;
            ClipboardStorageUsedText.Text = $"{FormatStorageBytes(usedBytes)} / {FormatStorageBytes(thresholdBytes)}";

            if (ClipboardStorageProgressBar != null)
            {
                double percent = Math.Clamp((double)usedBytes / thresholdBytes * 100.0, 0.0, 100.0);
                ClipboardStorageProgressBar.Value = percent;
                ClipboardStorageProgressBar.Visibility = Visibility.Visible;

                string brushKey = percent >= 95.0 ? "ErrorBrush"
                                : percent >= 80.0 ? "WarningBrush"
                                : "AccentBrush";
                if (TryFindResource(brushKey) is Brush semanticBrush)
                {
                    ClipboardStorageProgressBar.Foreground = semanticBrush;
                }
            }
        }
        else
        {
            ClipboardStorageUsedText.Text = _clipboardService != null
                ? $"{FormatStorageBytes(usedBytes)} (No limit)"
                : "0 KB";

            if (ClipboardStorageProgressBar != null)
            {
                ClipboardStorageProgressBar.Visibility = Visibility.Collapsed;
            }
        }

        if (ClipboardItemCountSummaryText != null)
        {
            ClipboardItemCountSummaryText.Text = _clipboardService != null
                ? $"• {totalClips} {(totalClips == 1 ? "clip" : "clips")} ({favoriteClips} favorited)"
                : string.Empty;
        }
    }

    private static void SelectPresetOrCustom(ComboBox? combo, FrameworkElement? customPanel, TextBox? customInput, int value)
    {
        if (combo == null) return;

        ComboBoxItem? customOption = null;
        foreach (ComboBoxItem item in combo.Items)
        {
            string? tag = item.Tag?.ToString();
            if (string.Equals(tag, "custom", StringComparison.OrdinalIgnoreCase))
            {
                customOption = item;
                continue;
            }

            if (int.TryParse(tag, out int presetVal) && presetVal == value)
            {
                combo.SelectedItem = item;
                if (customPanel != null) customPanel.Visibility = Visibility.Collapsed;
                return;
            }
        }

        if (customOption != null)
        {
            combo.SelectedItem = customOption;
            if (customInput != null) customInput.Text = value.ToString();
            if (customPanel != null) customPanel.Visibility = Visibility.Visible;
        }
        else if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static int ReadPresetOrCustom(ComboBox? combo, TextBox? customInput, int min, int max, int fallback)
    {
        if (combo?.SelectedItem is ComboBoxItem item)
        {
            string? tag = item.Tag?.ToString();
            if (string.Equals(tag, "custom", StringComparison.OrdinalIgnoreCase))
            {
                if (customInput != null && int.TryParse(customInput.Text.Trim(), out int customVal))
                {
                    return Math.Clamp(customVal, min, max);
                }
                return fallback == 0 ? min : Math.Clamp(fallback, min, max);
            }

            if (int.TryParse(tag, out int presetVal))
            {
                return presetVal;
            }
        }

        return fallback;
    }

    private void ClipboardLimitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;

        if (ReferenceEquals(sender, ClipboardMaxItemsCombo))
        {
            UpdateCustomPanelVisibility(ClipboardMaxItemsCombo, ClipboardMaxItemsCustomPanel, ClipboardMaxItemsCustomInput, _currentSettings.ClipboardMaxItems, defaultCustom: 1000);
        }
        else if (ReferenceEquals(sender, ClipboardMaxStorageCombo))
        {
            UpdateCustomPanelVisibility(ClipboardMaxStorageCombo, ClipboardMaxStorageCustomPanel, ClipboardMaxStorageCustomInput, _currentSettings.ClipboardMaxTotalStorageMb, defaultCustom: 250);
            RefreshClipboardStorageText();
        }
        else if (ReferenceEquals(sender, ClipboardRetentionDaysCombo))
        {
            UpdateCustomPanelVisibility(ClipboardRetentionDaysCombo, ClipboardRetentionDaysCustomPanel, ClipboardRetentionDaysCustomInput, _currentSettings.ClipboardRetentionDays, defaultCustom: 45);
        }

        UpdateDirtyState();
    }

    private static void UpdateCustomPanelVisibility(ComboBox? combo, FrameworkElement? customPanel, TextBox? customInput, int currentValue, int defaultCustom)
    {
        if (combo == null || customPanel == null) return;
        bool isCustom = combo.SelectedItem is ComboBoxItem item &&
                        string.Equals(item.Tag?.ToString(), "custom", StringComparison.OrdinalIgnoreCase);

        customPanel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
        if (isCustom && customInput != null && string.IsNullOrWhiteSpace(customInput.Text))
        {
            customInput.Text = (currentValue > 0 ? currentValue : defaultCustom).ToString();
        }
    }

    private void ClipboardCustomLimitInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (ReferenceEquals(sender, ClipboardMaxStorageCustomInput))
        {
            RefreshClipboardStorageText();
        }

        UpdateDirtyState();
    }

    private void NumericOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(c => !char.IsDigit(c));
    }

    private static string FormatStorageBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024L * 1024L) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    private static void SelectComboByTag(ComboBox combo, string value)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    #endregion

    #region Generators Helpers & Live Preview

    private bool _generatorEventsHooked;

    private void HookGeneratorEvents()
    {
        if (_generatorEventsHooked) return;
        _generatorEventsHooked = true;

        PasswordLengthSlider.ValueChanged += (s, e) =>
        {
            PasswordLengthText.Text = $"{(int)PasswordLengthSlider.Value} chars";
            UpdatePasswordPreview();
            UpdateDirtyState();
        };

        PasswordIncludeUppercaseCheck.Click += (s, e) => { UpdatePasswordPreview(); UpdateDirtyState(); };
        PasswordIncludeLowercaseCheck.Click += (s, e) => { UpdatePasswordPreview(); UpdateDirtyState(); };
        PasswordIncludeDigitsCheck.Click += (s, e) => { UpdatePasswordPreview(); UpdateDirtyState(); };
        PasswordIncludeSpecialCheck.Click += (s, e) => { UpdatePasswordPreview(); UpdateDirtyState(); };
        PasswordExcludeAmbiguousCheck.Click += (s, e) => { UpdatePasswordPreview(); UpdateDirtyState(); };

        PassphraseWordCountSlider.ValueChanged += (s, e) =>
        {
            PassphraseWordCountText.Text = $"{(int)PassphraseWordCountSlider.Value} words";
            UpdatePassphrasePreview();
            UpdateDirtyState();
        };

        PassphraseSeparatorCombo.SelectionChanged += (s, e) => { UpdatePassphrasePreview(); UpdateDirtyState(); };
        PassphraseCapitalizeCheck.Click += (s, e) => { UpdatePassphrasePreview(); UpdateDirtyState(); };
        PassphraseIncludeNumberCheck.Click += (s, e) => { UpdatePassphrasePreview(); UpdateDirtyState(); };
        PassphraseLeetModeCombo.SelectionChanged += (s, e) => { UpdatePassphrasePreview(); UpdateDirtyState(); };
        PassphraseLeetIntensityCombo.SelectionChanged += (s, e) => { UpdatePassphrasePreview(); UpdateDirtyState(); };

        GuidFormatCombo.SelectionChanged += (s, e) => { UpdateGuidPreview(); UpdateDirtyState(); };
        GeneratorCandidateCountSlider.ValueChanged += (s, e) =>
        {
            GeneratorCandidateCountText.Text = $"{(int)GeneratorCandidateCountSlider.Value} candidates";
            UpdateDirtyState();
        };
    }

    private void UpdateGeneratorPreview()
    {
        UpdatePasswordPreview();
        UpdatePassphrasePreview();
        UpdateGuidPreview();
    }

    private void UpdatePasswordPreview()
    {
        if (PreviewPasswordText == null) return;

        try
        {
            int passLen = (int)Math.Clamp(PasswordLengthSlider?.Value ?? 16, 4, 256);
            bool upper = PasswordIncludeUppercaseCheck?.IsChecked == true;
            bool lower = PasswordIncludeLowercaseCheck?.IsChecked == true;
            bool digits = PasswordIncludeDigitsCheck?.IsChecked == true;
            bool special = PasswordIncludeSpecialCheck?.IsChecked == true;
            bool noAmbiguous = PasswordExcludeAmbiguousCheck?.IsChecked == true;

            var passConfig = new GeneratorEngine.PasswordConfig(passLen, upper, lower, digits, special, noAmbiguous);
            PreviewPasswordText.Text = GeneratorEngine.GenerateSinglePassword(passConfig);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to update password preview.");
        }
    }

    private void UpdatePassphrasePreview()
    {
        if (PreviewPassphraseText == null) return;

        try
        {
            int words = (int)Math.Clamp(PassphraseWordCountSlider?.Value ?? 4, 2, 12);
            var sepOpt = PassphraseSeparatorCombo?.SelectedItem is ComboBoxItem sItem && Enum.TryParse<PassphraseSeparatorOption>(sItem.Tag?.ToString(), out var s) ? s : PassphraseSeparatorOption.Hyphen;
            bool cap = PassphraseCapitalizeCheck?.IsChecked == true;
            bool num = PassphraseIncludeNumberCheck?.IsChecked == true;
            var leet = PassphraseLeetModeCombo?.SelectedItem is ComboBoxItem lItem && Enum.TryParse<PassphraseLeetMode>(lItem.Tag?.ToString(), out var l) ? l : PassphraseLeetMode.None;
            var intens = PassphraseLeetIntensityCombo?.SelectedItem is ComboBoxItem iItem && Enum.TryParse<PassphraseLeetIntensity>(iItem.Tag?.ToString(), out var i) ? i : PassphraseLeetIntensity.Moderate;

            var phraseConfig = new GeneratorEngine.PassphraseConfig(words, sepOpt, cap, num, leet, intens);
            PreviewPassphraseText.Text = GeneratorEngine.GenerateSinglePassphrase(phraseConfig);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to update passphrase preview.");
        }
    }

    private void UpdateGuidPreview()
    {
        if (PreviewGuidText == null) return;

        try
        {
            var guidFmt = GuidFormatCombo?.SelectedItem is ComboBoxItem gItem && Enum.TryParse<GuidFormatOption>(gItem.Tag?.ToString(), out var gf) ? gf : GuidFormatOption.StandardHyphenated;
            var rawGuid = guidFmt == GuidFormatOption.UuidV7 ? GeneratorEngine.GenerateUuidV7() : Guid.NewGuid();
            PreviewGuidText.Text = GeneratorEngine.FormatGuid(rawGuid, guidFmt);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to update GUID preview.");
        }
    }

    #endregion
}
