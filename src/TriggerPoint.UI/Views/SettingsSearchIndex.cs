using System;
using System.Collections.Generic;
using System.Linq;

namespace TriggerPoint.UI.Views;

public sealed record SettingsSearchEntry(
    ApplicationSettingsWindow.SettingsCategory Category,
    string CategoryTitle,
    string CategoryIcon,
    string Title,
    string Description,
    string TargetElementName,
    string[] Keywords);

public sealed record SettingsSearchResult(
    SettingsSearchEntry Entry,
    int Score);

public static class SettingsSearchIndex
{
    public static IReadOnlyList<SettingsSearchEntry> Entries { get; } =
    [
        // General -> Appearance
        new(
            ApplicationSettingsWindow.SettingsCategory.Appearance,
            "Appearance",
            "🎨",
            "Theme Mode",
            "Choose System Default, Dark Mode, or Light Mode",
            "ThemeCombo",
            ["appearance", "theme", "dark", "light", "dark mode", "light mode", "system default", "visual", "look"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Appearance,
            "Appearance",
            "🎨",
            "Accent Color",
            "Select a semantic accent color swatch, Windows system accent, or custom hex color",
            "AccentSwatchesPanel",
            ["accent", "color", "swatch", "indigo", "violet", "blue", "green", "orange", "crimson", "windows accent", "custom", "hex"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Appearance,
            "Appearance",
            "🎨",
            "Windows 11 Mica / Acrylic Transparency",
            "Enable native translucent backdrop materials on palettes and menus",
            "EnableBackdropEffectsCheck",
            ["mica", "acrylic", "material", "transparency", "translucent", "backdrop", "blur"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Appearance,
            "Appearance",
            "🎨",
            "Window Animations & Micro-Transitions",
            "Enable smooth entrance and hover UI animations",
            "EnableUiAnimationsCheck",
            ["animation", "animations", "anim", "micro-transitions", "transitions", "smooth"]),

        // General -> System
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Start TriggerPoint at Windows Login",
            "Automatically launch TriggerPoint when signing in to Windows",
            "RunAtStartupCheck",
            ["system", "startup", "login", "autostart", "windows", "boot"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Run with Administrator Privileges at Startup",
            "Launch elevated via Windows Task Scheduler without UAC prompts",
            "RunAsAdminStartupCheck",
            ["admin", "administrator", "elevated", "elevation", "uac", "task scheduler", "startup", "service control"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Current Elevation Status & Restart as Admin",
            "View elevation status and relaunch TriggerPoint as Administrator",
            "RestartAsAdminBtn",
            ["elevation", "elevate", "admin", "administrator", "uac", "restart", "reboot", "privileges"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Start Minimized to System Tray",
            "Keep TriggerPoint minimized in the system tray on startup",
            "StartMinimizedCheck",
            ["minimized", "tray", "system tray", "background", "startup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Hide Window While Targeting",
            "Hide TriggerPoint during application or tab crosshair targeting",
            "HideWindowOnTargetCheck",
            ["hide window", "crosshair", "targeting", "target", "picker"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Windows Explorer Context Menu",
            "Show 'Add to TriggerPoint' in Explorer right-click menu for files and folders",
            "EnableExplorerMenuCheck",
            ["explorer", "context menu", "right-click", "add to triggerpoint", "shell", "portable", "cleanup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            ".tppack Package File Association",
            "Associate .tppack files with TriggerPoint for direct double-click import",
            "EnableTppackAssociationCheck",
            ["tppack", "file association", "associate", "double click", "import package", "extension", "shell"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Action Execution Toast Notifications",
            "Show toast notifications on successful action execution",
            "ShowSuccessToastsCheck",
            ["toast", "toasts", "notification", "notifications", "popup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Notification Monitor Position",
            "Choose Primary Monitor or Active Monitor for toast notifications",
            "ToastPlacementPanel",
            ["monitor", "display", "primary monitor", "active monitor", "screen", "toast", "position", "placement"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Window Startup & Open Location",
            "Choose whether windows remember last position or center on a display",
            "WindowPlacementCombo",
            ["window", "location", "placement", "monitor", "display", "center", "position", "remember"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Validate Shortcut File Paths on Startup",
            "Check for broken target links when TriggerPoint starts",
            "ValidateOnStartupCheck",
            ["validate", "path", "paths", "broken", "links", "startup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.System,
            "System",
            "🖥️",
            "Confirm Before Reverting Unsaved Changes",
            "Prompt before discarding uncommitted edits",
            "ConfirmRevertChangesCheck",
            ["revert", "confirm", "unsaved", "discard", "prompt"]),

        // Features -> Shortcuts
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Open Action Manager Hotkey",
            "Global shortcut to open the main TriggerPoint Action Manager",
            "OpenSettingsHotkeyRecorder",
            ["shortcut", "shortcuts", "hotkey", "hotkeys", "global", "action manager", "key", "recorder", "conflict"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Command Palette Hotkey (@all)",
            "Global shortcut to open the quick Command Palette across all items",
            "CommandPaletteHotkeyRecorder",
            ["command palette", "palette", "hotkey", "shortcut", "all", "tab", "tabs", "global"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Apps & Commands Tab Hotkey (@app)",
            "Open Command Palette directly into the Apps & Commands tab",
            "CommandPaletteAppHotkeyRecorder",
            ["app", "apps", "commands", "hotkey", "shortcut", "tab", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Snippets & Templates Tab Hotkey (@snip)",
            "Open Command Palette directly into the Snippets & Templates tab",
            "CommandPaletteSnippetHotkeyRecorder",
            ["snippet", "snippets", "templates", "snip", "hotkey", "shortcut", "tab", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Workflows Tab Hotkey (@flow)",
            "Open Command Palette directly into the Workflows tab",
            "CommandPaletteWorkflowHotkeyRecorder",
            ["workflow", "workflows", "flow", "hotkey", "shortcut", "tab", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Folders Tab Hotkey (@folder)",
            "Open Command Palette directly into the Folders tab",
            "CommandPaletteFolderHotkeyRecorder",
            ["folder", "folders", "hotkey", "shortcut", "tab", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Windows Services Tab Hotkey (@service)",
            "Open Command Palette directly into the Windows Services tab",
            "CommandPaletteServiceHotkeyRecorder",
            ["service", "services", "windows services", "hotkey", "shortcut", "tab", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Clipboard History Tab Hotkey (@clip)",
            "Open Command Palette directly into the Clipboard History tab",
            "GlobalClipboardHotkeyRow",
            ["clipboard", "clip", "hotkey", "shortcut", "palette", "tab"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Show Snippet Keywords in Command Palette",
            "Display trigger keyword badges and search snippets by keyword",
            "ShowSnippetKeywordsInCommandPaletteCheck",
            ["snippet", "snippets", "keyword", "keywords", "badge", "command palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Pin Command Palette by Default",
            "Keep Command Palette open when losing focus",
            "CommandPalettePinnedDefaultCheck",
            ["pin", "pinned", "window pin", "palette", "focus", "stay open"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Include Clipboard History in 'All' Search",
            "Include saved clipboard clips and max result count in 'All' filter",
            "CommandPaletteClipboardInclusionRow",
            ["clipboard", "all", "filter", "filters", "search", "max results", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Include Windows Services in 'All' Search",
            "Include Windows services and max result count in 'All' filter",
            "CommandPaletteIncludeServicesInAllCheck",
            ["services", "windows services", "all", "filter", "filters", "search", "max results", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Shortcut Cheat Sheet HUD Overlay",
            "Global shortcut to toggle the keyboard cheat sheet HUD",
            "CheatSheetHotkeyRecorder",
            ["cheat sheet", "hud", "overlay", "shortcut", "hotkey"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Enable Inline Abbreviation Expander",
            "Enable system-wide automatic text expansion for snippet abbreviations",
            "EnableAbbreviationExpanderCheck",
            ["abbreviation", "abbreviations", "expander", "expansion", "text expansion", "auto-expand", "snippet expander"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Abbreviation Case Sensitivity",
            "Require snippet abbreviations to match exact keyword casing",
            "AbbreviationCaseSensitiveCheck",
            ["case", "case-sensitive", "casing", "abbreviation", "expander"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Suppress Expansion in Full-Screen Games",
            "Prevent abbreviation expansion while playing full-screen 3D games",
            "AbbreviationSuppressInFullScreenGamesCheck",
            ["games", "full-screen", "fullscreen", "3d", "suppress", "abbreviation", "expander"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Globally Excluded Processes",
            "Applications where inline abbreviation expansion will never trigger",
            "AbbreviationGlobalExcludedProcessesBox",
            ["excluded", "excluded processes", "processes", "ignore", "mstsc", "terminal", "abbreviation", "expander"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Play Sound Effect on Expansion",
            "Enable audio feedback when a snippet abbreviation expands",
            "EnableAbbreviationSoundFeedbackCheck",
            ["sound", "audio", "feedback", "expansion", "abbreviation"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Expansion Sound Profile & Preview",
            "Select Crisp Click, Soft Chime, or Modern Blip sound and test playback",
            "AbbreviationSoundOptionsPanel",
            ["sound", "profile", "chime", "click", "blip", "audio", "test", "expansion"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Shortcuts,
            "Shortcuts",
            "⌨️",
            "Expansion Micro-Toast Notification",
            "Show a brief visual notification displaying the expanded snippet and savings",
            "EnableAbbreviationVisualFeedbackCheck",
            ["micro-toast", "toast", "visual", "feedback", "notification", "expansion", "abbreviation"]),

        // Features -> Clipboard History
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Enable Clipboard History",
            "Automatically capture copied text, rich text, images, and file lists",
            "EnableClipboardHistoryCheck",
            ["clipboard", "clip", "history", "paste", "copy", "capture", "unformatted", "images"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Clipboard Palette Shortcut",
            "Global hotkey to open Command Palette focused on Clipboard History",
            "ClipboardHotkeyRow",
            ["clipboard", "hotkey", "shortcut", "clip", "palette"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Maximum Clips Retained",
            "Limit the number of unpinned clips retained (5 - 50,000, or Unlimited)",
            "ClipboardMaxItemsCombo",
            ["clipboard", "clips", "max", "limit", "count", "unlimited", "custom", "retain", "retention"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Maximum Total Clipboard Storage",
            "Trim oldest unpinned clips when total storage exceeds threshold",
            "ClipboardMaxStorageCombo",
            ["clipboard", "storage", "threshold", "disk", "size", "mb", "gb", "limit", "quota", "unlimited"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Clipboard History Retention Period",
            "Automatically purge unpinned clips older than the chosen duration or keep Forever",
            "ClipboardRetentionDaysCombo",
            ["clipboard", "retention", "days", "expire", "forever", "year", "history"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Maximum Single Clip Size",
            "Skip saving single images or payloads exceeding this MB cap",
            "ClipboardMaxItemSizeCombo",
            ["clipboard", "size", "image", "images", "mb", "payload", "max"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Open Clipboard Clips Folder",
            "Open the clips directory and inspect disk storage usage",
            "OpenClipsFolderBtn",
            ["clipboard", "clips", "folder", "open folder", "storage", "disk"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Clipboard,
            "Clipboard History",
            "📋",
            "Purge Clipboard History",
            "Clear unpinned clipboard history items while keeping favorites",
            "PurgeClipboardBtn",
            ["purge", "clear", "delete", "clipboard", "history", "maintenance"]),

        // Features -> Generators
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Default Password Length",
            "Length used when running 'pass' without specifying an explicit length",
            "PasswordLengthSlider",
            ["password", "length", "generator", "generators", "random", "pin"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Password Character Sets & Ambiguous Exclusion",
            "Choose uppercase, lowercase, digits, special symbols, and exclude ambiguous characters",
            "PasswordCharacterSetsGrid",
            ["password", "character sets", "uppercase", "lowercase", "digits", "symbols", "special", "ambiguous", "generator"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Passphrase (Diceware) Word Count",
            "Number of random words used when running 'phrase' (2 - 12 words)",
            "PassphraseWordCountSlider",
            ["passphrase", "phrase", "diceware", "words", "word count", "dice", "generator"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Passphrase Word Separator",
            "Choose Hyphen, Underscore, Space, or Period between passphrase words",
            "PassphraseSeparatorCombo",
            ["separator", "hyphen", "underscore", "space", "period", "passphrase", "diceware"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Capitalize Passphrase Words (PascalCase)",
            "Capitalize the first letter of each generated passphrase word",
            "PassphraseCapitalizeCheck",
            ["capitalize", "pascalcase", "uppercase", "passphrase", "diceware"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Append Trailing Number to Passphrase",
            "Append a random number to the end of generated passphrases",
            "PassphraseIncludeNumberCheck",
            ["number", "trailing number", "digit", "passphrase", "diceware"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "1337 (Leetspeak) & Phonetic Mode",
            "Enable Visual or Phonetic substitutions for passphrases",
            "PassphraseLeetModeCombo",
            ["leetspeak", "1337", "leet", "phonetic", "visual", "substitution", "mode", "passphrase"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Substitution Intensity",
            "Control Light, Moderate, or Aggressive Leetspeak replacement rate",
            "PassphraseLeetIntensityRow",
            ["leetspeak", "1337", "leet", "intensity", "substitution", "passphrase"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Default GUID / UUID Format",
            "Select hyphenated, uppercase, hex, braced, Base64, or UUID v7 format",
            "GuidFormatCombo",
            ["guid", "uuid", "uuidv7", "base64", "format", "generator", "hash", "sha256", "md5", "lorem"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Generators,
            "Generators",
            "🎲",
            "Default Candidate Batch Count",
            "Configure how many generator candidates appear in the drawer (1 - 25)",
            "GeneratorCandidateCountSlider",
            ["candidate", "candidates", "batch", "drawer", "regenerate", "generator"]),

        // Insights -> Productivity
        new(
            ApplicationSettingsWindow.SettingsCategory.Productivity,
            "Productivity",
            "📈",
            "Productivity Dashboard & Time Horizon",
            "View keystrokes saved, hours saved, top snippets, and hourly distribution",
            "HorizonTodayRadio",
            ["productivity", "savings", "stats", "statistics", "keystrokes", "hours", "saved", "roi", "analytics", "dashboard", "expansions", "volume", "horizon"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Productivity,
            "Productivity",
            "📈",
            "Typing Speed Calibration (WPM)",
            "Set your typing speed in words per minute for Time Saved calculations",
            "ProductivityWpmBox",
            ["wpm", "speed", "typing", "calibrate", "productivity", "hours", "saved"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Productivity,
            "Productivity",
            "📈",
            "Typing Speed Test",
            "Measure your Net WPM automatically by typing a short paragraph",
            "TestTypingSpeedBtn",
            ["typing", "test", "typing test", "speed", "wpm", "calibrate", "measure", "productivity"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Productivity,
            "Productivity",
            "📈",
            "Reset Productivity Statistics",
            "Clear all recorded keystroke and action telemetry in productivity.json",
            "ResetProductivityStatsBtn",
            ["reset", "clear", "productivity", "stats", "statistics", "data"]),

        // Maintenance -> Data & Backup
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Storage Mode & Data Directory",
            "Inspect Standard or Portable storage mode and directory path",
            "DataDirectoryPathText",
            ["data", "storage", "portable", "appdata", "directory", "mode"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Open Data Folder",
            "Open the TriggerPoint data directory in Windows Explorer",
            "OpenDataFolderBtn",
            ["open folder", "data folder", "folder", "directory", "data", "explorer"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Recycle Bin Indefinite Retention",
            "Keep deleted actions and folders in the Recycle Bin indefinitely",
            "NeverDeleteRecycleCheck",
            ["recycle", "recycle bin", "delete", "retention", "never", "indefinitely"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Recycle Bin Permanent Deletion Period",
            "Automatically purge Recycle Bin items older than a configured number of days",
            "RecycleDaysPanel",
            ["recycle", "recycle bin", "retention", "days", "delete", "permanent"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Empty Recycle Bin",
            "View Recycle Bin item count and permanently delete recycled items",
            "EmptyRecycleBinBtn",
            ["empty", "recycle", "recycle bin", "delete", "trash"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Configuration Telemetry Summary",
            "View live folder count, action count, theme, and logging summary",
            "BackupTelemetryText",
            ["telemetry", "folders", "actions", "summary", "data", "backup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Export Configuration Backup",
            "Export complete backup, actions & folders only, or application settings as JSON",
            "ExportBackupBtn",
            ["export", "backup", "save", "json", "actions", "folders", "management"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Data,
            "Data & Backup",
            "💾",
            "Import / Restore Backup",
            "Import and restore actions, folders, or settings from a JSON backup file",
            "ImportBackupBtn",
            ["import", "restore", "backup", "load", "json", "actions", "folders", "management"]),

        // Maintenance -> Updates
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "Check for Updates",
            "Check GitHub Releases immediately for a newer version of TriggerPoint",
            "CheckForUpdatesBtn",
            ["update", "updates", "check for updates", "version", "latest", "maintenance"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "View Latest Release Notes",
            "Open markdown release notes and changelog for the latest release",
            "ViewReleaseNotesBtn",
            ["release notes", "changelog", "notes", "release", "update"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "View Releases on GitHub",
            "Open the TriggerPoint GitHub Releases page in your web browser",
            "ViewGitHubReleasesBtn",
            ["github", "releases", "browser", "update"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "Update Check Frequency",
            "Configure automatic update checks (Startup, Daily, Weekly, Monthly, Manual)",
            "UpdateFrequencyCombo",
            ["update", "frequency", "startup", "daily", "weekly", "monthly", "manual", "schedule"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "Silent Update Installation",
            "Automatically restart TriggerPoint when an update finishes installing",
            "SilentInstallUpdatesCheck",
            ["silent install", "silent", "restart", "update", "install", "automatic"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "Startup Update Dialog Prompt",
            "Show update dialog when manually launching TriggerPoint",
            "ShowUpdateDialogOnStartupCheck",
            ["update", "dialog", "prompt", "startup", "launch"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Updates,
            "Updates",
            "🔄",
            "Include Pre-Release / Beta Versions",
            "Receive notifications for experimental preview and beta releases",
            "IncludePreReleasesCheck",
            ["pre-release", "beta", "preview", "update", "ignored", "ignore"]),

        // Maintenance -> Diagnostics
        new(
            ApplicationSettingsWindow.SettingsCategory.Logging,
            "Diagnostics",
            "📝",
            "Minimum Log Level (Serilog)",
            "Change runtime logging verbosity without restarting TriggerPoint",
            "LogLevelCombo",
            ["serilog", "log", "logs", "logging", "diagnostics", "log level", "minimum log level", "verbose", "debug", "information", "warning", "error", "fatal"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Logging,
            "Diagnostics",
            "📝",
            "Open Logs Folder",
            "Open the application logs directory in Windows File Explorer",
            "OpenLogsFolderBtn",
            ["open logs", "logs folder", "folder", "log", "logs", "diagnostics", "explorer"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Logging,
            "Diagnostics",
            "📝",
            "Log Retention Period (Days)",
            "Automatically delete daily rolling log files older than this period",
            "RetentionDaysCombo",
            ["log", "logs", "retention", "days", "diagnostics", "cleanup"]),
        new(
            ApplicationSettingsWindow.SettingsCategory.Logging,
            "Diagnostics",
            "📝",
            "Log File Split Threshold",
            "Maximum size a daily log file reaches before splitting into an indexed file",
            "LogSplitThresholdCombo",
            ["log", "logs", "split", "threshold", "mb", "size", "diagnostics"])
    ];

    public static IReadOnlyList<SettingsSearchResult> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];

        string trimmedQuery = query.Trim().ToLowerInvariant();
        string[] tokens = trimmedQuery.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0) return [];

        var matches = new List<(SettingsSearchResult Result, int Index)>();
        for (int i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            int score = ScoreEntry(entry, trimmedQuery, tokens);
            if (score > 0)
            {
                matches.Add((new SettingsSearchResult(entry, score), i));
            }
        }

        return matches
            .OrderByDescending(m => m.Result.Score)
            .ThenBy(m => m.Index)
            .Select(m => m.Result)
            .ToList();
    }

    public static Dictionary<ApplicationSettingsWindow.SettingsCategory, int> CountByCategory(IEnumerable<SettingsSearchResult> results)
    {
        var counts = new Dictionary<ApplicationSettingsWindow.SettingsCategory, int>();
        foreach (var result in results)
        {
            var cat = result.Entry.Category;
            counts[cat] = counts.TryGetValue(cat, out int existing) ? existing + 1 : 1;
        }
        return counts;
    }

    private static int ScoreEntry(SettingsSearchEntry entry, string fullQuery, string[] tokens)
    {
        int totalScore = 0;

        foreach (string token in tokens)
        {
            int tokenScore = ScoreToken(entry, token);
            if (tokenScore == 0) return 0;
            totalScore += tokenScore;
        }

        if (entry.Title.Equals(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            totalScore += 120;
        }
        else if (entry.Title.StartsWith(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            totalScore += 85;
        }
        else if (entry.Title.Contains(fullQuery, StringComparison.OrdinalIgnoreCase))
        {
            totalScore += 50;
        }

        if (entry.Keywords.Any(k => k.Equals(fullQuery, StringComparison.OrdinalIgnoreCase)))
        {
            totalScore += 40;
        }

        return totalScore;
    }

    private static int ScoreToken(SettingsSearchEntry entry, string token)
    {
        int best = 0;

        if (entry.Title.StartsWith(token, StringComparison.OrdinalIgnoreCase))
        {
            best = Math.Max(best, 30);
        }
        else if (IsWordMatch(entry.Title, token))
        {
            best = Math.Max(best, 26);
        }
        else if (entry.Title.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            best = Math.Max(best, 20);
        }

        foreach (string keyword in entry.Keywords)
        {
            if (keyword.Equals(token, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 24);
            }
            else if (keyword.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 16);
            }
            else if (keyword.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 10);
            }
            else if (keyword.Length >= 3 && token.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 8);
            }
        }

        if (entry.Description.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            best = Math.Max(best, 6);
        }

        if (entry.CategoryTitle.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            best = Math.Max(best, 4);
        }

        return best;
    }

    private static bool IsWordMatch(string text, string token)
    {
        foreach (string word in text.Split([' ', '/', '(', ')', '-', '&', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.StartsWith(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
