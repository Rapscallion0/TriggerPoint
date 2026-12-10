using System;

namespace TriggerPoint.Core.Models;

public enum LogLevelOption
{
    Verbose,
    Debug,
    Information,
    Warning,
    Error,
    Fatal
}

public enum ThemePreference
{
    System,
    Dark,
    Light
}

public enum ToastMonitorPlacement
{
    PrimaryMonitor,
    ActiveMonitor
}

public enum WindowStartupPlacement
{
    RememberLast,
    PrimaryDisplay,
    CursorDisplay
}

public enum UpdateCheckFrequency
{
    OnStartup,
    Daily,
    Weekly,
    Monthly,
    ManualOnly
}

public enum GuidFormatOption
{
    StandardHyphenated,
    Uppercase,
    NoHyphens,
    Braced,
    Parentheses,
    Base64UrlSafe,
    UuidV7
}

public enum PassphraseSeparatorOption
{
    Hyphen,
    Underscore,
    Space,
    Dot
}

public enum PassphraseLeetMode
{
    None,
    Visual,
    Phonetic,
    Combined
}

public enum PassphraseLeetIntensity
{
    Light,
    Moderate,
    Aggressive
}

public class AppSettings
{
    public LogLevelOption LogLevel { get; set; } = LogLevelOption.Information;
    public int LogRetentionDays { get; set; } = 7;
    public bool RunAtStartup { get; set; } = false;
    public bool RunAsAdminAtStartup { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool HideOnTargetWindow { get; set; } = true;
    public int RecycleBinRetentionDays { get; set; } = 30;
    public ShortcutBinding? OpenSettingsHotkey { get; set; } = new(ModifierKeys.Control | ModifierKeys.Alt, 84, "T");
    public ShortcutBinding? CommandPaletteHotkey { get; set; } = new(ModifierKeys.Control | ModifierKeys.Shift, 32, "Space");
    public ShortcutBinding? CommandPaletteAppHotkey { get; set; }
    public ShortcutBinding? CommandPaletteSnippetHotkey { get; set; }
    public ShortcutBinding? CommandPaletteWorkflowHotkey { get; set; }
    public ShortcutBinding? CommandPaletteFolderHotkey { get; set; }
    public ShortcutBinding? CommandPaletteServiceHotkey { get; set; }
    public ShortcutBinding? CheatSheetHotkey { get; set; } = new(ModifierKeys.Control | ModifierKeys.Shift, 191, "/");
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public AccentColorChoice AccentColor { get; set; } = AccentColorChoice.Indigo;
    public string? CustomAccentHex { get; set; }
    public List<string> CustomPaletteColors { get; set; } = [];
    public bool HasCompletedInitialSetup { get; set; } = false;
    public bool EnableBackdropEffects { get; set; } = true;
    public bool EnableUiAnimations { get; set; } = true;
    public bool ShowSuccessToasts { get; set; } = true;
    public ToastMonitorPlacement ToastPlacement { get; set; } = ToastMonitorPlacement.PrimaryMonitor;
    public bool ValidateShortcutsOnStartup { get; set; } = true;
    public bool EnableExplorerContextMenu { get; set; } = false;
    public bool EnableTppackFileAssociation { get; set; } = true;
    public bool CleanupHostIntegrationOnExit { get; set; } = true;
    public int LogSplitThresholdMb { get; set; } = 100;
    public bool IsRecycleBinExpanded { get; set; } = false;
    public bool ShowShortcutsInTree { get; set; } = true;
    public WindowStartupPlacement WindowPlacement { get; set; } = WindowStartupPlacement.RememberLast;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public CommandPaletteSortMode CommandPaletteSortMode { get; set; } = CommandPaletteSortMode.Smart;
    public double? CommandPaletteWidth { get; set; }
    public double? CommandPaletteHeight { get; set; }
    public double? CommandPaletteLeft { get; set; }
    public double? CommandPaletteTop { get; set; }
    public bool CommandPalettePinnedDefault { get; set; } = false;
    public bool ShowSnippetKeywordsInCommandPalette { get; set; } = true;
    public bool CommandPaletteIncludeClipboardInAll { get; set; } = true;
    public int CommandPaletteMaxClipboardResultsInAll { get; set; } = 5;
    public bool CommandPaletteIncludeServicesInAll { get; set; } = true;
    public int CommandPaletteMaxServiceResultsInAll { get; set; } = 5;
    public List<string> FavoriteServices { get; set; } = [];
    public bool CompactTreeDensity { get; set; } = true;
    public bool ShowDisabledItemsInTree { get; set; } = true;
    public bool ConfirmRevertChanges { get; set; } = true;

    // Inline Abbreviation Expander settings
    public bool EnableAbbreviationExpander { get; set; } = true;
    public bool AbbreviationCaseSensitive { get; set; } = true;
    public List<string> AbbreviationGlobalExcludedProcesses { get; set; } = ["mstsc.exe", "vmconnect.exe", "putty.exe"];
    public bool AbbreviationSuppressInFullScreenGames { get; set; } = true;
    public bool EnableAbbreviationSoundFeedback { get; set; } = false;
    public AbbreviationSoundProfile AbbreviationSound { get; set; } = AbbreviationSoundProfile.SubtleClick;
    public bool EnableAbbreviationVisualFeedback { get; set; } = false;

    // Smart Clipboard History settings
    public bool EnableClipboardHistory { get; set; } = true;
    public int ClipboardMaxItems { get; set; } = 50;
    public int ClipboardMaxTotalStorageMb { get; set; } = 0;
    public int ClipboardRetentionDays { get; set; } = 14;
    public int ClipboardMaxItemSizeMb { get; set; } = 10;
    public ShortcutBinding? ClipboardHotkey { get; set; } = new(ModifierKeys.Control | ModifierKeys.Shift, 86, "V");

    // Update settings
    public UpdateCheckFrequency UpdateFrequency { get; set; } = UpdateCheckFrequency.Daily;
    public DateTime? LastUpdateCheckUtc { get; set; }
    public string? LastVersionFound { get; set; }
    public string? IgnoredUpdateVersion { get; set; }
    public bool IncludePreReleases { get; set; } = false;
    public bool SilentInstallUpdates { get; set; } = true;
    public bool ShowUpdateDialogOnStartup { get; set; } = true;
    public string? LastKnownAppVersion { get; set; }

    // Generator settings
    public int GeneratorCandidateCount { get; set; } = 10;
    public GuidFormatOption DefaultGuidFormat { get; set; } = GuidFormatOption.StandardHyphenated;
    public int DefaultPasswordLength { get; set; } = 16;
    public bool DefaultPasswordIncludeUppercase { get; set; } = true;
    public bool DefaultPasswordIncludeLowercase { get; set; } = true;
    public bool DefaultPasswordIncludeDigits { get; set; } = true;
    public bool DefaultPasswordIncludeSpecial { get; set; } = true;
    public bool DefaultPasswordExcludeAmbiguous { get; set; } = false;
    public int DefaultPassphraseWordCount { get; set; } = 4;
    public PassphraseSeparatorOption DefaultPassphraseSeparator { get; set; } = PassphraseSeparatorOption.Hyphen;
    public bool DefaultPassphraseCapitalize { get; set; } = false;
    public bool DefaultPassphraseIncludeNumber { get; set; } = false;
    public PassphraseLeetMode DefaultPassphraseLeetMode { get; set; } = PassphraseLeetMode.None;
    public PassphraseLeetIntensity DefaultPassphraseLeetIntensity { get; set; } = PassphraseLeetIntensity.Light;

    public void Normalize()
    {
        if (LogRetentionDays < 1) LogRetentionDays = 1;
        if (LogRetentionDays > 90) LogRetentionDays = 90;
        if (RecycleBinRetentionDays < 0) RecycleBinRetentionDays = 0;
        if (LogSplitThresholdMb < 10) LogSplitThresholdMb = 10;
        if (LogSplitThresholdMb > 1024) LogSplitThresholdMb = 1024;
        if (ClipboardMaxItems != 0)
        {
            if (ClipboardMaxItems < 5) ClipboardMaxItems = 5;
            if (ClipboardMaxItems > 50000) ClipboardMaxItems = 50000;
        }
        if (ClipboardMaxTotalStorageMb != 0)
        {
            if (ClipboardMaxTotalStorageMb < 10) ClipboardMaxTotalStorageMb = 10;
            if (ClipboardMaxTotalStorageMb > 10240) ClipboardMaxTotalStorageMb = 10240;
        }
        if (ClipboardRetentionDays != 0)
        {
            if (ClipboardRetentionDays < 1) ClipboardRetentionDays = 1;
            if (ClipboardRetentionDays > 3650) ClipboardRetentionDays = 3650;
        }
        if (ClipboardMaxItemSizeMb < 1) ClipboardMaxItemSizeMb = 1;
        if (ClipboardMaxItemSizeMb > 50) ClipboardMaxItemSizeMb = 50;
        if (CommandPaletteMaxClipboardResultsInAll < 1) CommandPaletteMaxClipboardResultsInAll = 1;
        if (CommandPaletteMaxClipboardResultsInAll > 50) CommandPaletteMaxClipboardResultsInAll = 50;
        if (CommandPaletteMaxServiceResultsInAll < 1) CommandPaletteMaxServiceResultsInAll = 1;
        if (CommandPaletteMaxServiceResultsInAll > 50) CommandPaletteMaxServiceResultsInAll = 50;

        if (GeneratorCandidateCount < 1) GeneratorCandidateCount = 1;
        if (GeneratorCandidateCount > 25) GeneratorCandidateCount = 25;
        if (DefaultPasswordLength < 4) DefaultPasswordLength = 4;
        if (DefaultPasswordLength > 256) DefaultPasswordLength = 256;
        if (DefaultPassphraseWordCount < 2) DefaultPassphraseWordCount = 2;
        if (DefaultPassphraseWordCount > 12) DefaultPassphraseWordCount = 12;

        // Auto-migrate legacy Win+F1 shortcut (which is intercepted and consumed by Windows Help)
        if (CheatSheetHotkey != null && CheatSheetHotkey.Modifiers == ModifierKeys.Windows && CheatSheetHotkey.VirtualKey == 112)
        {
            CheatSheetHotkey = new ShortcutBinding(ModifierKeys.Control | ModifierKeys.Shift, 191, "/");
        }

        FavoriteServices = (FavoriteServices ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public AppSettings Clone()
    {
        var clone = (AppSettings)MemberwiseClone();
        clone.CustomPaletteColors = CustomPaletteColors != null ? [.. CustomPaletteColors] : [];
        clone.AbbreviationGlobalExcludedProcesses = AbbreviationGlobalExcludedProcesses != null ? [.. AbbreviationGlobalExcludedProcesses] : [];
        clone.FavoriteServices = FavoriteServices != null ? [.. FavoriteServices] : [];
        return clone;
    }
}
