using System;
using TriggerPoint.UI.Views;
using Xunit;

namespace TriggerPoint.Tests;

public class ApplicationSettingsNavigationTests
{
    [Theory]
    [InlineData("anim")]
    [InlineData("theme")]
    [InlineData("Dark Mode")]
    [InlineData("mica")]
    [InlineData("acrylic")]
    [InlineData("transparency")]
    public void MatchesCategory_AppearanceQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Appearance, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("hotkey")]
    [InlineData("cheat sheet")]
    [InlineData("palette")]
    [InlineData("conflict")]
    [InlineData("shortcut")]
    [InlineData("pin")]
    [InlineData("pinned")]
    public void MatchesCategory_ShortcutQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Shortcuts, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("startup")]
    [InlineData("tray")]
    [InlineData("toasts")]
    [InlineData("monitor")]
    [InlineData("crosshair")]
    public void MatchesCategory_SystemQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.System, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("serilog")]
    [InlineData("log level")]
    [InlineData("retention")]
    [InlineData("split")]
    [InlineData("folder")]
    public void MatchesCategory_LoggingQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Logging, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("update")]
    [InlineData("check for updates")]
    [InlineData("silent install")]
    [InlineData("beta")]
    [InlineData("frequency")]
    public void MatchesCategory_UpdatesQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Updates, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("recycle bin")]
    [InlineData("backup")]
    [InlineData("export")]
    [InlineData("import")]
    [InlineData("telemetry")]
    public void MatchesCategory_DataQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Data, query);
        Assert.True(matches);
    }

    [Fact]
    public void MatchesCategory_EmptyOrWhitespaceQuery_MatchesAllCategories()
    {
        foreach (ApplicationSettingsWindow.SettingsCategory cat in Enum.GetValues<ApplicationSettingsWindow.SettingsCategory>())
        {
            Assert.True(ApplicationSettingsWindow.MatchesCategory(cat, string.Empty));
            Assert.True(ApplicationSettingsWindow.MatchesCategory(cat, "   "));
            Assert.True(ApplicationSettingsWindow.MatchesCategory(cat, null!));
        }
    }

    [Fact]
    public void MatchesCategory_NonMatchingQuery_ReturnsFalseForAllCategories()
    {
        const string nonMatching = "zzzz_completely_nonexistent_12345_query";
        foreach (ApplicationSettingsWindow.SettingsCategory cat in Enum.GetValues<ApplicationSettingsWindow.SettingsCategory>())
        {
            Assert.False(ApplicationSettingsWindow.MatchesCategory(cat, nonMatching));
        }
    }

    [Theory]
    [InlineData("clipboard")]
    [InlineData("history")]
    [InlineData("clip")]
    [InlineData("retention")]
    [InlineData("paste")]
    public void MatchesCategory_ClipboardQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Clipboard, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData("generator")]
    [InlineData("guid")]
    [InlineData("password")]
    [InlineData("passphrase")]
    [InlineData("phrase")]
    [InlineData("leetspeak")]
    public void MatchesCategory_GeneratorQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Generators, query);
        Assert.True(matches);
    }

    [Fact]
    public void CategoryKeywords_CoversAllCategoriesWithSubstantialKeywords()
    {
        var allCategories = Enum.GetValues<ApplicationSettingsWindow.SettingsCategory>();
        Assert.Equal(9, allCategories.Length);

        foreach (var cat in allCategories)
        {
            Assert.True(ApplicationSettingsWindow.CategoryKeywords.ContainsKey(cat));
            var keywords = ApplicationSettingsWindow.CategoryKeywords[cat];
            Assert.NotEmpty(keywords);
            Assert.True(keywords.Length >= 5);
        }
    }

    [Theory]
    [InlineData("tab")]
    [InlineData("tabs")]
    [InlineData("filter")]
    [InlineData("services")]
    [InlineData("snippets")]
    [InlineData("workflows")]
    [InlineData("folders")]
    public void MatchesCategory_TabShortcutQueries_MatchShortcutsCategory(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Shortcuts, query);
        Assert.True(matches);
    }

    [Fact]
    public void ValidateApplicationHotkeys_DetectsConflictBetweenTabHotkeys()
    {
        var appHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Shift, 0x41, "A");
        var snippetHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Shift, 0x41, "A"); // duplicate

        var result = TriggerPoint.Core.Services.HotkeyRegistryValidator.ValidateApplicationHotkeys(
            openSettingsHotkey: null,
            commandPaletteHotkey: null,
            allItems: [],
            commandPaletteAppHotkey: appHotkey,
            commandPaletteSnippetHotkey: snippetHotkey);

        Assert.False(result.IsValid);
        Assert.Contains("conflict", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CreateVirtualApplicationItems_IncludesConfiguredTabShortcuts()
    {
        var settings = new TriggerPoint.Core.Models.AppSettings
        {
            CommandPaletteAppHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Alt, 0x41, "A"),
            CommandPaletteSnippetHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Alt, 0x53, "S"),
            CommandPaletteWorkflowHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Alt, 0x57, "W"),
            CommandPaletteFolderHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Alt, 0x46, "F"),
            CommandPaletteServiceHotkey = new TriggerPoint.Core.Models.ShortcutBinding(TriggerPoint.Core.Models.ModifierKeys.Control | TriggerPoint.Core.Models.ModifierKeys.Alt, 0x56, "V"),
        };

        var virtualItems = TriggerPoint.UI.App.CreateVirtualApplicationItems(settings);

        Assert.Contains(virtualItems, x => x.Id == TriggerPoint.UI.App.CommandPaletteAppActionId && x.Hotkey?.DisplayText == "Ctrl + Alt + A");
        Assert.Contains(virtualItems, x => x.Id == TriggerPoint.UI.App.CommandPaletteSnippetActionId && x.Hotkey?.DisplayText == "Ctrl + Alt + S");
        Assert.Contains(virtualItems, x => x.Id == TriggerPoint.UI.App.CommandPaletteWorkflowActionId && x.Hotkey?.DisplayText == "Ctrl + Alt + W");
        Assert.Contains(virtualItems, x => x.Id == TriggerPoint.UI.App.CommandPaletteFolderActionId && x.Hotkey?.DisplayText == "Ctrl + Alt + F");
        Assert.Contains(virtualItems, x => x.Id == TriggerPoint.UI.App.CommandPaletteServiceActionId && x.Hotkey?.DisplayText == "Ctrl + Alt + V");
    }

    [Fact]
    public void ServiceItemViewModel_DoesNotHaveFastSelectionNumberByDefault()
    {
        var svc = new TriggerPoint.Core.Models.WindowsServiceItem
        {
            ServiceName = "wuauserv",
            DisplayName = "Windows Update",
            Status = TriggerPoint.Core.Models.WindowsServiceStatus.Running,
            StartType = "Manual"
        };

        var vm = new PaletteItemViewModel(svc);
        Assert.Null(vm.FastSelectionNumber);
        Assert.Equal(System.Windows.Visibility.Collapsed, vm.HasFastSelection);
        Assert.Empty(vm.FastSelectionBadgeText);
    }

    [Fact]
    public void PaletteItemViewModel_HasFastSelection_IsCollapsedAndTooltipUsesAlt()
    {
        var item = new TriggerPoint.Core.Models.TriggerItem
        {
            Id = Guid.NewGuid(),
            Name = "Test App",
            ActionType = TriggerPoint.Core.Models.ActionType.Shell
        };
        var vm = new PaletteItemViewModel(item, matchResult: null)
        {
            FastSelectionNumber = 3
        };

        Assert.Equal(System.Windows.Visibility.Collapsed, vm.HasFastSelection);
        Assert.Equal("Fast select (Alt+3)", vm.FastSelectionTooltip);
    }

    [Theory]
    [InlineData(400, 2, true)]
    [InlineData(499, 2, true)]
    [InlineData(500, 2, false)]
    [InlineData(529, 2, false)]
    [InlineData(530, 4, false)]
    [InlineData(720, 4, false)]
    [InlineData(0, 4, false)]
    [InlineData(-10, 4, false)]
    public void ComputeProductivityLayoutMode_AdaptsToContentWidth(double width, int expectedMetricCols, bool expectedStackRankings)
    {
        var mode = ApplicationSettingsWindow.ComputeProductivityLayoutMode(width);
        Assert.Equal(expectedMetricCols, mode.MetricColumns);
        Assert.Equal(expectedStackRankings, mode.StackRankings);
    }

    [Theory]
    [InlineData("typing")]
    [InlineData("test")]
    [InlineData("calibrate")]
    public void MatchesCategory_ProductivityTypingTestQueries_MatchCorrectly(string query)
    {
        bool matches = ApplicationSettingsWindow.MatchesCategory(ApplicationSettingsWindow.SettingsCategory.Productivity, query);
        Assert.True(matches);
    }

    [Theory]
    [InlineData(false, false, false, false, false, false, false)]
    [InlineData(true, false, true, true, false, true, false)]
    [InlineData(true, true, false, true, true, false, false)]
    [InlineData(true, true, true, true, true, true, false)]
    [InlineData(false, false, false, true, false, false, true)]
    [InlineData(true, false, false, false, false, false, true)]
    [InlineData(true, false, true, true, true, true, true)]
    [InlineData(true, true, false, true, false, false, true)]
    [InlineData(true, false, false, true, false, true, true)]
    public void ShouldUpdateStartupRegistration_ReturnsTrueOnlyWhenStartupSettingsChange(
        bool initialRun,
        bool initialAdmin,
        bool initialMin,
        bool newRun,
        bool newAdmin,
        bool newMin,
        bool expected)
    {
        bool result = ApplicationSettingsWindow.ShouldUpdateStartupRegistration(
            initialRun, initialAdmin, initialMin, newRun, newAdmin, newMin);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void ComputeSettingsSnapshot_IdenticalAndClonedSettings_AreNotDirty()
    {
        var original = new TriggerPoint.Core.Models.AppSettings
        {
            Theme = TriggerPoint.Core.Models.ThemePreference.Dark,
            AccentColor = TriggerPoint.Core.Models.AccentColorChoice.Custom,
            CustomAccentHex = "#14B8A6",
            ClipboardMaxItems = 250,
            ClipboardMaxTotalStorageMb = 500,
            ClipboardRetentionDays = 365,
            DefaultPasswordLength = 20
        };

        var cloned = original.Clone();

        string baseline = ApplicationSettingsWindow.ComputeSettingsSnapshot(original);
        string current = ApplicationSettingsWindow.ComputeSettingsSnapshot(cloned);

        Assert.False(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, current));
    }

    [Fact]
    public void ComputeSettingsSnapshot_ModifyingPersistedSettings_MarksDirtyAndRevertingClearsDirty()
    {
        var baselineSettings = new TriggerPoint.Core.Models.AppSettings();
        string baseline = ApplicationSettingsWindow.ComputeSettingsSnapshot(baselineSettings);

        var modified = baselineSettings.Clone();
        modified.Theme = TriggerPoint.Core.Models.ThemePreference.Light;
        Assert.True(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));
        modified.Theme = baselineSettings.Theme;
        Assert.False(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));

        modified.ClipboardMaxTotalStorageMb = 250;
        Assert.True(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));
        modified.ClipboardMaxTotalStorageMb = baselineSettings.ClipboardMaxTotalStorageMb;
        Assert.False(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));

        modified.DefaultPasswordLength = 32;
        Assert.True(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));
        modified.DefaultPasswordLength = baselineSettings.DefaultPasswordLength;
        Assert.False(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));

        modified.RunAtStartup = !baselineSettings.RunAtStartup;
        Assert.True(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));
        modified.RunAtStartup = baselineSettings.RunAtStartup;
        Assert.False(ApplicationSettingsWindow.AreSnapshotsDifferent(baseline, ApplicationSettingsWindow.ComputeSettingsSnapshot(modified)));
    }

    [Theory]
    [InlineData(TriggerPoint.Core.Models.PassphraseLeetMode.None, false)]
    [InlineData(TriggerPoint.Core.Models.PassphraseLeetMode.Visual, true)]
    [InlineData(TriggerPoint.Core.Models.PassphraseLeetMode.Phonetic, true)]
    [InlineData(TriggerPoint.Core.Models.PassphraseLeetMode.Combined, true)]
    public void ComputeDependentControlStates_PassphraseLeetMode_DisablesIntensityOnlyWhenNone(
        TriggerPoint.Core.Models.PassphraseLeetMode mode,
        bool expectedEnabled)
    {
        var settings = new TriggerPoint.Core.Models.AppSettings { DefaultPassphraseLeetMode = mode };
        var states = ApplicationSettingsWindow.ComputeDependentControlStates(settings);
        Assert.Equal(expectedEnabled, states.IsPassphraseLeetIntensityEnabled);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, true)]
    public void ComputeDependentControlStates_AbbreviationAndSoundDependencies_CascadeProperly(
        bool expanderEnabled,
        bool soundEnabled,
        bool expectedExpanderOptions,
        bool expectedSoundOptions)
    {
        var settings = new TriggerPoint.Core.Models.AppSettings
        {
            EnableAbbreviationExpander = expanderEnabled,
            EnableAbbreviationSoundFeedback = soundEnabled
        };

        var states = ApplicationSettingsWindow.ComputeDependentControlStates(settings);
        Assert.Equal(expectedExpanderOptions, states.IsAbbreviationExpanderOptionsEnabled);
        Assert.Equal(expectedSoundOptions, states.IsAbbreviationSoundOptionsEnabled);
    }

    [Fact]
    public void ComputeDependentControlStates_ClipboardUpdateSystemAndRecycleDependencies_EvaluateCorrectly()
    {
        var disabledAll = new TriggerPoint.Core.Models.AppSettings
        {
            EnableClipboardHistory = false,
            CommandPaletteIncludeClipboardInAll = true,
            CommandPaletteIncludeServicesInAll = false,
            UpdateFrequency = TriggerPoint.Core.Models.UpdateCheckFrequency.ManualOnly,
            RunAtStartup = false,
            ShowSuccessToasts = false,
            RecycleBinRetentionDays = 0
        };

        var disabledStates = ApplicationSettingsWindow.ComputeDependentControlStates(disabledAll);
        Assert.False(disabledStates.IsClipboardHistoryFeaturesEnabled);
        Assert.False(disabledStates.IsCommandPaletteClipboardMaxResultsEnabled);
        Assert.False(disabledStates.IsCommandPaletteServicesMaxResultsEnabled);
        Assert.False(disabledStates.IsStartupUpdateDialogPromptEnabled);
        Assert.False(disabledStates.IsStartupAdminEnabled);
        Assert.False(disabledStates.IsToastPlacementEnabled);
        Assert.False(disabledStates.IsRecycleRetentionDaysEnabled);

        var enabledAll = new TriggerPoint.Core.Models.AppSettings
        {
            EnableClipboardHistory = true,
            CommandPaletteIncludeClipboardInAll = true,
            CommandPaletteIncludeServicesInAll = true,
            UpdateFrequency = TriggerPoint.Core.Models.UpdateCheckFrequency.Daily,
            RunAtStartup = true,
            ShowSuccessToasts = true,
            RecycleBinRetentionDays = 30
        };

        var enabledStates = ApplicationSettingsWindow.ComputeDependentControlStates(enabledAll);
        Assert.True(enabledStates.IsClipboardHistoryFeaturesEnabled);
        Assert.True(enabledStates.IsCommandPaletteClipboardMaxResultsEnabled);
        Assert.True(enabledStates.IsCommandPaletteServicesMaxResultsEnabled);
        Assert.True(enabledStates.IsStartupUpdateDialogPromptEnabled);
        Assert.True(enabledStates.IsStartupAdminEnabled);
        Assert.True(enabledStates.IsToastPlacementEnabled);
        Assert.True(enabledStates.IsRecycleRetentionDaysEnabled);
    }

    [Theory]
    [InlineData("clipboard storage", "ClipboardMaxStorageCombo")]
    [InlineData("typing test", "TestTypingSpeedBtn")]
    [InlineData("leet intensity", "PassphraseLeetIntensityRow")]
    [InlineData("recycle bin", "NeverDeleteRecycleCheck")]
    public void SettingsSearchIndex_Search_SupportsMultiWordQueriesAndRanksRelevantMatchesFirst(
        string query,
        string expectedTopTarget)
    {
        var results = SettingsSearchIndex.Search(query);

        Assert.NotEmpty(results);
        Assert.Contains(results, r => r.Entry.TargetElementName == expectedTopTarget);
        if (query is "typing test" or "leet intensity")
        {
            Assert.Equal(expectedTopTarget, results[0].Entry.TargetElementName);
        }
    }

    [Fact]
    public void SettingsSearchIndex_CountByCategory_CountsMatchesAccurately()
    {
        var results = SettingsSearchIndex.Search("retention");
        var counts = SettingsSearchIndex.CountByCategory(results);

        Assert.True(counts.TryGetValue(ApplicationSettingsWindow.SettingsCategory.Clipboard, out int clipCount) && clipCount >= 1);
        Assert.True(counts.TryGetValue(ApplicationSettingsWindow.SettingsCategory.Data, out int dataCount) && dataCount >= 1);
        Assert.True(counts.TryGetValue(ApplicationSettingsWindow.SettingsCategory.Logging, out int logCount) && logCount >= 1);

        Assert.Empty(SettingsSearchIndex.Search(string.Empty));
        Assert.Empty(SettingsSearchIndex.Search("   "));
        Assert.Empty(SettingsSearchIndex.Search("nonexistent_xyz_setting_999"));
    }

    [Fact]
    public void SettingsSearchIndex_AllTargetElementNames_ExistInApplicationSettingsWindowXaml()
    {
        string? dir = AppContext.BaseDirectory;
        string? xamlPath = null;
        while (!string.IsNullOrEmpty(dir))
        {
            string candidate = System.IO.Path.Combine(dir, "src", "TriggerPoint.UI", "Views", "ApplicationSettingsWindow.xaml");
            if (System.IO.File.Exists(candidate))
            {
                xamlPath = candidate;
                break;
            }
            dir = System.IO.Path.GetDirectoryName(dir);
        }

        Assert.NotNull(xamlPath);
        string xamlContent = System.IO.File.ReadAllText(xamlPath!);

        foreach (var entry in SettingsSearchIndex.Entries)
        {
            Assert.Contains($"x:Name=\"{entry.TargetElementName}\"", xamlContent, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("import", "ImportBackupBtn")]
    [InlineData("export", "ExportBackupBtn")]
    [InlineData("purge", "PurgeClipboardBtn")]
    [InlineData("release notes", "ViewReleaseNotesBtn")]
    [InlineData("open logs", "OpenLogsFolderBtn")]
    [InlineData("excluded processes", "AbbreviationGlobalExcludedProcessesBox")]
    [InlineData("workflow", "CommandPaletteWorkflowHotkeyRecorder")]
    [InlineData("separator", "PassphraseSeparatorCombo")]
    public void SettingsSearchIndex_Search_HighlightsExactTargetControl(string query, string expectedTarget)
    {
        var results = SettingsSearchIndex.Search(query);

        Assert.NotEmpty(results);
        Assert.Equal(expectedTarget, results[0].Entry.TargetElementName);
    }

    [Theory]
    [InlineData(0, "← Back to results")]
    [InlineData(1, "← Back to results")]
    [InlineData(2, "← Back to results (2)")]
    [InlineData(10, "← Back to results (10)")]
    public void FormatBackToSearchResultsLabel_FormatsMatchCountsCorrectly(int matchCount, string expected)
    {
        Assert.Equal(expected, ApplicationSettingsWindow.FormatBackToSearchResultsLabel(matchCount));
    }
}
