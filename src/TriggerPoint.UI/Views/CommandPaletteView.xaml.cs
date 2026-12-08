using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Media.Imaging;
using TriggerPoint.Core.Contracts;
using TriggerPoint.Core.Models;
using TriggerPoint.Core.Services;
using TriggerPoint.Infrastructure.Services;
using TriggerPoint.Infrastructure.Win32;
using TriggerPoint.UI.Services;
using TriggerPoint.UI.Theme;
using ModifierKeys = System.Windows.Input.ModifierKeys;

namespace TriggerPoint.UI.Views;

public record HighlightSegment(string Text, bool IsMatched);
public record PrefixSuggestionItem(string Prefix, string Title, string ShortcutHint, string Icon, CommandPaletteFilterType FilterType);

public static class TextBlockInlines
{
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.RegisterAttached(
            "Segments",
            typeof(IReadOnlyList<HighlightSegment>),
            typeof(TextBlockInlines),
            new PropertyMetadata(null, OnSegmentsChanged));

    public static IReadOnlyList<HighlightSegment>? GetSegments(DependencyObject obj) =>
        (IReadOnlyList<HighlightSegment>?)obj.GetValue(SegmentsProperty);

    public static void SetSegments(DependencyObject obj, IReadOnlyList<HighlightSegment>? value) =>
        obj.SetValue(SegmentsProperty, value);

    private static void OnSegmentsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBlock tb)
        {
            tb.Inlines.Clear();
            if (e.NewValue is IReadOnlyList<HighlightSegment> segments && segments.Count > 0)
            {
                var accentBrush = Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
                foreach (var seg in segments)
                {
                    var run = new Run(seg.Text);
                    if (seg.IsMatched)
                    {
                        run.FontWeight = FontWeights.Bold;
                        run.Foreground = accentBrush;
                    }
                    tb.Inlines.Add(run);
                }
            }
            else
            {
                var binding = System.Windows.Data.BindingOperations.GetBindingExpression(tb, TextBlock.TextProperty);
                binding?.UpdateTarget();
            }
        }
    }
}

public class PaletteItemViewModel
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ImageSource> ThumbnailCache = new();

    public TriggerItem Item { get; }
    public FuzzyMatchResult? MatchResult { get; }
    public string? ParentPath { get; }

    public bool IsSectionHeader { get; }
    public string SectionHeaderText { get; }
    public Thickness HeaderBorderThickness { get; }
    public bool IsSelectable => !IsSectionHeader;
    public Visibility HeaderVisibility => IsSectionHeader ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ActionVisibility => IsSelectable ? Visibility.Visible : Visibility.Collapsed;
    public bool IsSystemAction => Item != null && CommandPaletteView.IsVirtualSystemActionId(Item.Id);
    public bool IsCalculatorResult { get; init; }
    public CalculatorResult? CalcResult { get; set; }
    public bool IsServiceItem { get; init; }
    public WindowsServiceItem? ServiceItem { get; init; }
    public WindowsServiceStatus? ServiceActionStatus { get; init; }
    public bool IsServicePending { get; set; }
    public string? ServicePendingStatusText { get; set; }
    public bool IsClipboardItem { get; init; }
    public ClipboardHistoryItem? ClipboardItem { get; init; }
    public Visibility PinBadgeVisibility => (IsClipboardItem && ClipboardItem?.IsPinned == true) ? Visibility.Visible : Visibility.Collapsed;
    public bool CanFavorite => !IsSectionHeader && ((IsServiceItem && ServiceItem != null) || (IsClipboardItem && ClipboardItem != null));
    public bool IsFavorite => (IsClipboardItem && ClipboardItem?.IsPinned == true) || (IsServiceItem && ServiceItem?.IsFavorite == true);
    public Visibility FavoriteButtonVisibility => CanFavorite ? Visibility.Visible : Visibility.Collapsed;
    public string FavoriteIconText => IsFavorite ? "★" : "☆";
    public string FavoriteTooltip => IsFavorite ? "Remove from Favorites (Ctrl+F)" : "Add to Favorites (Ctrl+F)";
    public bool HasListeningPorts => IsServiceItem && ServiceItem?.HasListeningPorts == true;
    public Visibility ListeningPortsVisibility => HasListeningPorts ? Visibility.Visible : Visibility.Collapsed;
    public string ListeningPortsBadgeText => HasListeningPorts ? $"🔌 {ServiceItem!.PortsCompactText}" : string.Empty;
    public string ListeningPortsTooltip => HasListeningPorts ? $"Listening TCP ports: {ServiceItem!.PortsDetailText}" : string.Empty;
    public string? ContextExcerpt { get; }
    public IReadOnlyList<HighlightSegment>? SecondaryDetailSegments { get; }
    public bool HasContextExcerpt => !string.IsNullOrEmpty(ContextExcerpt);

    public IReadOnlyList<AlternativeMeasurement> CommonAlternatives =>
        CalcResult?.Alternatives?.Where(a => a.IsCommon).Take(4).ToList() ?? (IReadOnlyList<AlternativeMeasurement>)Array.Empty<AlternativeMeasurement>();

    public string? HierarchicalBreakdown => CalcResult?.HierarchicalBreakdown;
    public string? CumulativeBreakdown => CalcResult?.CumulativeBreakdown;

    public bool HasAlternatives => CalcResult?.Alternatives != null && CalcResult.Alternatives.Count > 0;
    public Visibility AlternativesVisibility => (IsCalculatorResult && HasAlternatives) ? Visibility.Visible : Visibility.Collapsed;
    public Cursor SubtitleCursor => (IsCalculatorResult && HasAlternatives) ? Cursors.Hand : Cursors.Arrow;
    public string? SubtitleTooltip
    {
        get
        {
            if (IsCalculatorResult)
            {
                if (!string.IsNullOrWhiteSpace(Description))
                {
                    return HasAlternatives
                        ? $"{Description}\n\n(Click to view and choose other measurement units)"
                        : Description;
                }
            }
            return !string.IsNullOrWhiteSpace(Description) ? Description : null;
        }
    }

    public int? FastSelectionNumber { get; set; }
    public string FastSelectionBadgeText => FastSelectionNumber.HasValue ? FastSelectionNumber.Value.ToString() : string.Empty;
    public Visibility HasFastSelection => Visibility.Collapsed;
    public string FastSelectionTooltip => FastSelectionNumber.HasValue ? $"Fast select (Alt+{FastSelectionNumber.Value})" : string.Empty;

    public string? RowTooltip
    {
        get
        {
            if (IsClipboardItem && ClipboardItem != null)
            {
                if (ClipboardItem.Type == ClipboardItemType.FileList && ClipboardItem.FilePaths != null && ClipboardItem.FilePaths.Count > 0)
                {
                    return string.Join(Environment.NewLine, ClipboardItem.FilePaths.Select((f, idx) => $"{idx + 1}. {f}"));
                }
                if (ClipboardItem.Type == ClipboardItemType.Image)
                {
                    return $"Image {ClipboardItem.ImageWidth}×{ClipboardItem.ImageHeight} ({ClipboardItem.FormattedSize})\nPress Space to QuickLook";
                }
                if (!string.IsNullOrWhiteSpace(ClipboardItem.PlainText))
                {
                    return ClipboardItem.PlainText.Length > 500 ? ClipboardItem.PlainText[..500] + "..." : ClipboardItem.PlainText;
                }
            }
            if (IsServiceItem && ServiceItem != null)
            {
                return ServiceItem.HasListeningPorts
                    ? $"{ServiceItem.DisplayName} ({ServiceItem.ServiceName})\nStatus: {ServiceItem.StatusText} • {ServiceItem.StartType}\nListening: {ServiceItem.PortsDetailText}"
                    : $"{ServiceItem.DisplayName} ({ServiceItem.ServiceName})\nStatus: {ServiceItem.StatusText} • {ServiceItem.StartType}";
            }
            return SubtitleTooltip;
        }
    }

    public string Name => Item?.Name ?? string.Empty;
    public string Description => Item?.Description ?? string.Empty;

    public string SecondaryDetail
    {
        get
        {
            if (IsSectionHeader) return string.Empty;
            if (IsClipboardItem && ClipboardItem != null)
            {
                if (HasContextExcerpt && !string.IsNullOrEmpty(ContextExcerpt))
                {
                    string relTime = FormatRelativeTime(ClipboardItem.CapturedAt);
                    return $"{ContextExcerpt} • {relTime}";
                }

                string rel = FormatRelativeTime(ClipboardItem.CapturedAt);
                string proc = !string.IsNullOrEmpty(ClipboardItem.SourceProcessName) ? $" from {ClipboardItem.SourceProcessName}" : "";
                return ClipboardItem.Type switch
                {
                    ClipboardItemType.Image => $"Image • {ClipboardItem.ImageWidth}×{ClipboardItem.ImageHeight} • {ClipboardItem.FormattedSize} • Captured {rel}{proc}",
                    ClipboardItemType.FileList => FormatFileListSecondaryDetail(ClipboardItem, rel, proc),
                    ClipboardItemType.RichText => $"Rich Formatted Text • {ClipboardItem.FormattedSize} • Captured {rel}{proc}",
                    _ => $"{ClipboardItem.FormattedSize} • Captured {rel}{proc}"
                };
            }
            if (IsServiceItem && ServiceItem != null)
            {
                return $"{ServiceItem.ServiceName} • {ServiceItem.StartType} • {ServiceItem.StatusText}";
            }
            if (!string.IsNullOrWhiteSpace(Description)) return Description;

            if (!string.IsNullOrWhiteSpace(ParentPath))
                return $"📁 {ParentPath}";

            if (Item.ActionType == ActionType.Shell && !string.IsNullOrWhiteSpace(Item.Payload.Command))
                return Item.Payload.Command;

            if (Item.ActionType == ActionType.Snippet && !string.IsNullOrWhiteSpace(Item.Payload.SnippetTemplate))
            {
                var clean = Item.Payload.SnippetTemplate.Replace("\r", " ").Replace("\n", " ").Trim();
                return clean.Length > 60 ? clean.Substring(0, 57) + "..." : clean;
            }

            if (Item.ActionType == ActionType.Workflow)
            {
                int count = Item.Payload.WorkflowSteps?.Count ?? 0;
                return $"{count} automated {(count == 1 ? "step" : "steps")}";
            }

            if (Item.ActionType == ActionType.Service)
            {
                string op = Item.Payload.ServiceOperation.ToString().ToUpperInvariant();
                string sName = !string.IsNullOrWhiteSpace(Item.Payload.ServiceName) ? Item.Payload.ServiceName : "Unconfigured";
                if (ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
                {
                    return $"{op} • {sName} • {ServiceActionStatus.Value}";
                }
                return $"{op} • {sName}";
            }

            return string.Empty;
        }
    }

    public Visibility HasSecondaryDetail => !string.IsNullOrWhiteSpace(SecondaryDetail) ? Visibility.Visible : Visibility.Collapsed;

    public string HotkeyText => Item?.Hotkey?.DisplayText ?? string.Empty;
    public Visibility HasHotkey => (!IsSectionHeader && !string.IsNullOrWhiteSpace(HotkeyText)) ? Visibility.Visible : Visibility.Collapsed;

    public bool ShowSnippetKeyword { get; set; } = true;
    public string KeywordText => (!IsSectionHeader && Item?.ActionType == ActionType.Snippet && !string.IsNullOrWhiteSpace(Item?.Abbreviation))
        ? Item.Abbreviation
        : string.Empty;
    public bool HasKeyword => ShowSnippetKeyword && !string.IsNullOrWhiteSpace(KeywordText);
    public Visibility KeywordVisibility => HasKeyword ? Visibility.Visible : Visibility.Collapsed;

    public static bool DefaultAbbreviationCaseSensitive { get; set; } = true;

    public string KeywordTooltip
    {
        get
        {
            if (!HasKeyword || Item == null) return string.Empty;
            string modeDesc = Item.AbbreviationMode switch
            {
                AbbreviationTriggerMode.Delimiter => "Delimiter (expands after space or punctuation)",
                _ => "Immediate (expands instantly)"
            };
            string defaultSettingDesc = DefaultAbbreviationCaseSensitive ? "Case-sensitive" : "Case-insensitive";
            string caseDesc = Item.AbbreviationCaseSensitive switch
            {
                true => "Case-sensitive (Exact match)",
                false => "Case-insensitive",
                _ => $"Default: {defaultSettingDesc} (Global setting)"
            };
            return $"Trigger Keyword: {KeywordText}\nExpansion Mode: {modeDesc}\nCasing: {caseDesc}";
        }
    }

    public string FolderBreadcrumb => (!IsSectionHeader && !string.IsNullOrWhiteSpace(ParentPath)) ? $"📁 {ParentPath}" : string.Empty;
    public Visibility HasFolderBreadcrumb => !string.IsNullOrWhiteSpace(FolderBreadcrumb) ? Visibility.Visible : Visibility.Collapsed;

    public string UsageRecencyText
    {
        get
        {
            if (IsSectionHeader || IsSystemAction || IsServiceItem || Item == null) return string.Empty;
            if (Item.UsageStats.LaunchCount <= 0 && !Item.UsageStats.LastExecutedUtc.HasValue) return string.Empty;

            long count = Item.UsageStats.LaunchCount;
            if (Item.UsageStats.LastExecutedUtc.HasValue)
            {
                string rel = FormatRelativeTime(Item.UsageStats.LastExecutedUtc.Value);
                return count > 0 ? $"⚡ {count} • {rel}" : rel;
            }
            return $"⚡ {count}";
        }
    }

    public Visibility HasUsageRecency => !string.IsNullOrWhiteSpace(UsageRecencyText) ? Visibility.Visible : Visibility.Collapsed;

    public string TypeText
    {
        get
        {
            if (IsSectionHeader) return string.Empty;
            if (IsClipboardItem && ClipboardItem != null)
            {
                return ClipboardItem.Type switch
                {
                    ClipboardItemType.Image => "IMAGE",
                    ClipboardItemType.FileList => "FILES",
                    ClipboardItemType.RichText => "RICH TEXT",
                    _ => "TEXT"
                };
            }
            if (IsCalculatorResult) return "CALC";
            if (IsSystemAction) return "SYSTEM";
            if (IsServiceItem && ServiceItem != null)
            {
                if (IsServicePending) return ServicePendingStatusText ?? "PROCESSING...";
                return ServiceItem.Status.ToString().ToUpperInvariant();
            }
            if (Item?.ActionType == ActionType.Service)
            {
                if (IsServicePending) return ServicePendingStatusText ?? "PROCESSING...";
                if (ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
                {
                    return ServiceActionStatus.Value.ToString().ToUpperInvariant();
                }
                return "SERVICE";
            }
            return Item?.ActionType switch
            {
                ActionType.Shell => "APP & COMMAND",
                ActionType.Snippet => "SNIPPET",
                ActionType.Workflow => "WORKFLOW",
                ActionType.Folder => "FOLDER",
                _ => "ACTION"
            };
        }
    }

    public Visibility AdminBadgeVisibility => (!IsSectionHeader && !IsSystemAction && !IsServiceItem && !IsClipboardItem && (Item?.Payload?.RunAsAdmin == true || (Item?.ActionType == ActionType.Service && Item?.Payload?.ServiceRunAsAdmin == true))) ? Visibility.Visible : Visibility.Collapsed;

    public Brush TypeForegroundBrush
    {
        get
        {
            if (IsServicePending) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsClipboardItem) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsCalculatorResult || IsSystemAction) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsServiceItem && ServiceItem != null)
            {
                return ServiceItem.Status switch
                {
                    WindowsServiceStatus.Running => Application.Current.TryFindResource("SnippetBrush") as Brush ?? Brushes.MediumSeaGreen,
                    WindowsServiceStatus.Paused => Application.Current.TryFindResource("ShellBrush") as Brush ?? Brushes.Goldenrod,
                    WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue,
                    _ => Application.Current.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray
                };
            }
            if (Item?.ActionType == ActionType.Service && ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
            {
                return ServiceActionStatus.Value switch
                {
                    WindowsServiceStatus.Running => Application.Current.TryFindResource("SnippetBrush") as Brush ?? Brushes.MediumSeaGreen,
                    WindowsServiceStatus.Paused => Application.Current.TryFindResource("ShellBrush") as Brush ?? Brushes.Goldenrod,
                    WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue,
                    _ => Application.Current.TryFindResource("TextMutedBrush") as Brush ?? Brushes.Gray
                };
            }
            return Item?.ActionType switch
            {
                ActionType.Folder => Application.Current.TryFindResource("FolderBrush") as Brush ?? Brushes.SteelBlue,
                ActionType.Snippet => Application.Current.TryFindResource("SnippetBrush") as Brush ?? Brushes.MediumSeaGreen,
                ActionType.Shell => Application.Current.TryFindResource("ShellBrush") as Brush ?? Brushes.Goldenrod,
                ActionType.Workflow => Application.Current.TryFindResource("WorkflowBrush") as Brush ?? Brushes.MediumPurple,
                ActionType.Service => Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.DeepSkyBlue,
                _ => Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.Gray
            };
        }
    }

    public Brush TypeBackgroundBrush
    {
        get
        {
            if (IsServicePending) return Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC));
            if (IsClipboardItem) return Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC));
            if (IsCalculatorResult || IsSystemAction) return Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC));
            if (IsServiceItem && ServiceItem != null)
            {
                return ServiceItem.Status switch
                {
                    WindowsServiceStatus.Running => Application.Current.TryFindResource("SnippetSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x10, 0xB9, 0x81)),
                    WindowsServiceStatus.Paused => Application.Current.TryFindResource("ShellSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0xF5, 0x9E, 0x0B)),
                    WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC)),
                    _ => Application.Current.TryFindResource("BgTertiaryBrush") as Brush ?? Brushes.Transparent
                };
            }
            if (Item?.ActionType == ActionType.Service && ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
            {
                return ServiceActionStatus.Value switch
                {
                    WindowsServiceStatus.Running => Application.Current.TryFindResource("SnippetSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x10, 0xB9, 0x81)),
                    WindowsServiceStatus.Paused => Application.Current.TryFindResource("ShellSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0xF5, 0x9E, 0x0B)),
                    WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC)),
                    _ => Application.Current.TryFindResource("BgTertiaryBrush") as Brush ?? Brushes.Transparent
                };
            }
            return Item?.ActionType switch
            {
                ActionType.Folder => Application.Current.TryFindResource("FolderSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x3B, 0x82, 0xF6)),
                ActionType.Snippet => Application.Current.TryFindResource("SnippetSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x10, 0xB9, 0x81)),
                ActionType.Shell => Application.Current.TryFindResource("ShellSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0xF5, 0x9E, 0x0B)),
                ActionType.Workflow => Application.Current.TryFindResource("WorkflowSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x8B, 0x5C, 0xF6)),
                ActionType.Service => Application.Current.TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(0x18, 0x00, 0x7A, 0xCC)),
                _ => Brushes.Transparent
            };
        }
    }

    public Brush TypeBorderBrush
    {
        get
        {
            if (IsServicePending) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsClipboardItem) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsSystemAction) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsServiceItem && ServiceItem != null) return TypeForegroundBrush;
            if (Item?.ActionType == ActionType.Service && ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
            {
                return TypeForegroundBrush;
            }
            return Item?.ActionType switch
            {
                ActionType.Folder => Application.Current.TryFindResource("FolderBrush") as Brush ?? Brushes.SteelBlue,
                ActionType.Snippet => Application.Current.TryFindResource("SnippetBrush") as Brush ?? Brushes.MediumSeaGreen,
                ActionType.Shell => Application.Current.TryFindResource("ShellBrush") as Brush ?? Brushes.Goldenrod,
                ActionType.Workflow => Application.Current.TryFindResource("WorkflowBrush") as Brush ?? Brushes.MediumPurple,
                ActionType.Service => Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue,
                _ => Application.Current.TryFindResource("BorderSubtleBrush") as Brush ?? Brushes.Gray
            };
        }
    }

    public string IconSymbol
    {
        get
        {
            if (IsSectionHeader) return string.Empty;
            if (IsClipboardItem && ClipboardItem != null)
            {
                return ClipboardItem.Type switch
                {
                    ClipboardItemType.Image => "🖼️",
                    ClipboardItemType.FileList => "📁",
                    ClipboardItemType.RichText => "🎨",
                    _ => "📝"
                };
            }
            if (IsCalculatorResult) return "🧮";
            if (IsServicePending) return "🔄";
            if (IsServiceItem && ServiceItem != null) return ServiceItem.StatusBadgeEmoji;
            if (Item?.ActionType == ActionType.Service && ServiceActionStatus.HasValue && ServiceActionStatus.Value != WindowsServiceStatus.Unknown)
            {
                return ServiceActionStatus.Value switch
                {
                    WindowsServiceStatus.Running => "🟢",
                    WindowsServiceStatus.Paused => "🟡",
                    WindowsServiceStatus.StartPending => "🔄",
                    WindowsServiceStatus.StopPending => "⏳",
                    _ => "⚪"
                };
            }
            if (IsSystemAction)
            {
                if (Item?.Id == CommandPaletteView.RestartAsAdminVirtualId) return "🛡️";
                if (Item?.Id == CommandPaletteView.RestartAsStandardUserVirtualId) return "🔄";
                return Item?.Id == App.OpenSettingsActionId ? "🎯" : "⚙️";
            }
            return Item?.ActionType switch
            {
                ActionType.Folder => "📁",
                ActionType.Snippet => "📝",
                ActionType.Shell => "⚡",
                ActionType.Workflow => "🔀",
                ActionType.Service => "⚙️",
                _ => "▶"
            };
        }
    }

    public Brush IconBrush
    {
        get
        {
            if (IsClipboardItem) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsSystemAction) return Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            if (IsServiceItem && ServiceItem != null) return TypeForegroundBrush;
            string key = Item?.ActionType switch
            {
                ActionType.Folder => "FolderBrush",
                ActionType.Shell => "ShellBrush",
                ActionType.Snippet => "SnippetBrush",
                ActionType.Workflow => "WorkflowBrush",
                ActionType.Service => "AccentBrush",
                _ => "AccentBrush"
            };
            return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
        }
    }

    public ImageSource? AppIconSource { get; }
    public bool HasAppIcon => AppIconSource != null;
    public Visibility AppIconVisibility => HasAppIcon ? Visibility.Visible : Visibility.Collapsed;
    public ImageSource? ClipboardThumbnailSource { get; }
    public bool HasClipboardThumbnail => ClipboardThumbnailSource != null;
    public Visibility ClipboardThumbnailVisibility => HasClipboardThumbnail ? Visibility.Visible : Visibility.Collapsed;
    public Visibility StandaloneIconVisibility => (HasAppIcon || HasClipboardThumbnail) ? Visibility.Collapsed : Visibility.Visible;

    public Visibility IsFolder => (Item != null && Item.ActionType == ActionType.Folder && !IsSectionHeader && !IsServiceItem && !IsClipboardItem) ? Visibility.Visible : Visibility.Collapsed;

    public bool CanRevealInExplorer
    {
        get
        {
            if (IsSectionHeader || IsSystemAction || Item == null) return false;
            if (IsClipboardItem && ClipboardItem != null)
            {
                if (ClipboardItem.Type == ClipboardItemType.FileList && ClipboardItem.FilePaths != null && ClipboardItem.FilePaths.Count > 0)
                    return File.Exists(ClipboardItem.FilePaths[0]) || Directory.Exists(ClipboardItem.FilePaths[0]);
                if (ClipboardItem.Type == ClipboardItemType.Image && !string.IsNullOrEmpty(ClipboardItem.ImagePath))
                    return File.Exists(ClipboardItem.ImagePath);
                return false;
            }
            return ActionShortcutRelevanceHelper.CanRevealInExplorer(Item);
        }
    }

    public string DetailPreviewText
    {
        get
        {
            if (IsSectionHeader) return string.Empty;
            if (IsClipboardItem && ClipboardItem != null)
            {
                if (ClipboardItem.Type == ClipboardItemType.FileList && ClipboardItem.FilePaths != null)
                {
                    if (ClipboardItem.FilePaths.Count == 1)
                        return ClipboardItem.FilePaths[0];
                    return $"{ClipboardItem.FilePaths.Count} files: " + string.Join(" • ", ClipboardItem.FilePaths);
                }
                return ClipboardItem.PreviewText;
            }
            if (IsServiceItem && ServiceItem != null)
            {
                return $"Service: {ServiceItem.DisplayName} ({ServiceItem.ServiceName}) • Status: {ServiceItem.StatusText} • Startup: {ServiceItem.StartType}";
            }
            if (IsCalculatorResult && CalcResult != null)
            {
                return !string.IsNullOrWhiteSpace(CalcResult.Description)
                    ? $"{CalcResult.Expression} ➔ {CalcResult.FormattedResult} • {CalcResult.Description}"
                    : $"{CalcResult.Expression} = {CalcResult.FormattedResult}";
            }
            if (IsSystemAction) return Item.Description;

            if (Item.ActionType == ActionType.Snippet && !string.IsNullOrWhiteSpace(Item.Payload.SnippetTemplate))
            {
                var clean = Item.Payload.SnippetTemplate.Trim();
                var lines = clean.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                return string.Join(" • ", lines.Take(2));
            }

            if (Item.ActionType == ActionType.Shell)
            {
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(Item.Payload.Command)) parts.Add(Item.Payload.Command);
                if (!string.IsNullOrWhiteSpace(Item.Payload.Arguments)) parts.Add(Item.Payload.Arguments);
                if (!string.IsNullOrWhiteSpace(Item.Payload.TargetDisplay) && Item.Payload.TargetDisplay != "default")
                {
                    parts.Add($"[Display: {Item.Payload.TargetDisplay}]");
                }
                return string.Join(" ", parts);
            }

            if (Item.ActionType == ActionType.Workflow)
            {
                var count = Item.Payload.WorkflowSteps?.Count ?? 0;
                return $"Workflow: {count} sequential step{(count == 1 ? "" : "s")}";
            }

            if (Item.ActionType == ActionType.Folder)
            {
                return !string.IsNullOrWhiteSpace(ParentPath) ? $"Folder inside {ParentPath}" : "Root Folder";
            }

            if (Item.ActionType == ActionType.Service)
            {
                string op = Item.Payload.ServiceOperation.ToString();
                string sName = !string.IsNullOrWhiteSpace(Item.Payload.ServiceName) ? Item.Payload.ServiceName : "Not set";
                int timeout = Item.Payload.ServiceTimeoutSeconds > 0 ? Item.Payload.ServiceTimeoutSeconds : 30;
                string adminStr = Item.Payload.ServiceRunAsAdmin ? " [Elevated/Admin]" : "";
                return $"Windows Service Action: {op} '{sName}' (Timeout: {timeout}s){adminStr}";
            }

            return Item.Description;
        }
    }

    public IReadOnlyList<HighlightSegment> HighlightedNameSegments { get; }

    public PaletteItemViewModel(TriggerItem item, FuzzyMatchResult? matchResult, string? parentPath = null, WindowsServiceStatus? serviceActionStatus = null, bool showSnippetKeywords = true)
    {
        Item = item;
        MatchResult = matchResult;
        ParentPath = parentPath;
        ShowSnippetKeyword = showSnippetKeywords;
        if (serviceActionStatus.HasValue)
        {
            ServiceActionStatus = serviceActionStatus;
        }
        IsSectionHeader = false;
        SectionHeaderText = string.Empty;
        HeaderBorderThickness = new Thickness(0);
        AppIconSource = IsSystemAction ? null : Win32IconService.GetActionIcon(item);
        HighlightedNameSegments = BuildHighlightedSegments(item?.Name ?? string.Empty, matchResult?.MatchedIndices);
    }

    public PaletteItemViewModel(WindowsServiceItem serviceItem, IReadOnlyList<int>? matchedIndices = null, double score = 0)
    {
        ServiceItem = serviceItem;
        IsServiceItem = true;
        Item = new TriggerItem
        {
            Id = Guid.NewGuid(),
            Name = serviceItem.DisplayName,
            Description = $"{serviceItem.ServiceName} ({serviceItem.StatusText})",
            ActionType = ActionType.Shell,
            Payload = new ActionPayload { Command = serviceItem.ServiceName }
        };
        MatchResult = matchedIndices != null ? new FuzzyMatchResult(Item, score, matchedIndices) : null;
        ParentPath = null;
        IsSectionHeader = false;
        SectionHeaderText = string.Empty;
        HeaderBorderThickness = new Thickness(0);
        HighlightedNameSegments = BuildHighlightedSegments(serviceItem.DisplayName, matchedIndices);
    }

    public PaletteItemViewModel(
        ClipboardHistoryItem clipItem, 
        IReadOnlyList<int>? matchedIndices = null, 
        double score = 0,
        string? contextExcerpt = null,
        IReadOnlyList<int>? contextExcerptMatchedIndices = null)
    {
        ClipboardItem = clipItem;
        IsClipboardItem = true;
        ContextExcerpt = contextExcerpt;
        Item = new TriggerItem
        {
            Id = clipItem.Id,
            Name = clipItem.DisplayTitle,
            Description = clipItem.PlainText ?? clipItem.PreviewText,
            ActionType = ActionType.Snippet,
            Payload = new ActionPayload { SnippetTemplate = clipItem.PlainText ?? string.Empty }
        };
        MatchResult = (matchedIndices != null || contextExcerptMatchedIndices != null)
            ? new FuzzyMatchResult(Item, score, matchedIndices ?? contextExcerptMatchedIndices ?? Array.Empty<int>())
            : null;
        ParentPath = null;
        IsSectionHeader = false;
        SectionHeaderText = string.Empty;
        HeaderBorderThickness = new Thickness(0);
        HighlightedNameSegments = BuildHighlightedSegments(clipItem.DisplayTitle, matchedIndices);

        if (!string.IsNullOrEmpty(contextExcerpt) && contextExcerptMatchedIndices != null && contextExcerptMatchedIndices.Count > 0)
        {
            string relTime = FormatRelativeTime(clipItem.CapturedAt);
            string fullExcerpt = !string.IsNullOrEmpty(relTime) ? $"{contextExcerpt} • {relTime}" : contextExcerpt;
            SecondaryDetailSegments = BuildHighlightedSegments(fullExcerpt, contextExcerptMatchedIndices);
        }

        if (clipItem.Type == ClipboardItemType.Image && !string.IsNullOrEmpty(clipItem.ImagePath))
        {
            if (ThumbnailCache.TryGetValue(clipItem.Id, out var cachedThumb))
            {
                ClipboardThumbnailSource = cachedThumb;
            }
            else if (File.Exists(clipItem.ImagePath))
            {
                try
                {
                    var bi = new System.Windows.Media.Imaging.BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 56;
                    bi.UriSource = new Uri(clipItem.ImagePath, UriKind.Absolute);
                    bi.EndInit();
                    bi.Freeze();
                    if (ThumbnailCache.Count > 200)
                    {
                        ThumbnailCache.Clear();
                    }
                    ThumbnailCache[clipItem.Id] = bi;
                    ClipboardThumbnailSource = bi;
                }
                catch { }
            }
        }
    }

    private static string FormatFileListSecondaryDetail(ClipboardHistoryItem clip, string rel, string proc)
    {
        if (clip.FilePaths == null || clip.FilePaths.Count == 0)
            return $"0 files • {clip.FormattedSize} • Captured {rel}{proc}";

        if (clip.FilePaths.Count == 1)
        {
            string? dir = clip.PrimaryDirectoryPath;
            return !string.IsNullOrEmpty(dir)
                ? $"📁 {dir} • {clip.FormattedSize} • Captured {rel}{proc}"
                : $"{clip.FormattedSize} • Captured {rel}{proc}";
        }

        string summary = clip.PrimaryDirectoryPath != null
            ? $"📁 {clip.PrimaryDirectoryPath} ({clip.FilePaths.Count} files)"
            : $"{clip.FilePaths.Count} files across multiple locations";
        return $"{summary} • {clip.FormattedSize} • Captured {rel}{proc}";
    }

    private PaletteItemViewModel(string sectionHeader, bool hasTopDivider)
    {
        Item = null!;
        MatchResult = null;
        ParentPath = null;
        IsSectionHeader = true;
        SectionHeaderText = sectionHeader;
        HeaderBorderThickness = hasTopDivider ? new Thickness(0, 1, 0, 0) : new Thickness(0);
        HighlightedNameSegments = [];
    }

    public static PaletteItemViewModel CreateSectionHeader(string title, bool hasTopDivider) =>
        new(title, hasTopDivider);

    internal static IReadOnlyList<HighlightSegment> BuildHighlightedSegments(string name, IReadOnlyList<int>? matchedIndices)
    {
        if (string.IsNullOrEmpty(name)) return [];
        if (matchedIndices == null || matchedIndices.Count == 0)
        {
            return new[] { new HighlightSegment(name, false) };
        }

        var segments = new List<HighlightSegment>();
        var matchSet = new HashSet<int>(matchedIndices);
        int start = 0;
        bool inMatch = matchSet.Contains(0);

        for (int i = 1; i < name.Length; i++)
        {
            bool isCurrentMatch = matchSet.Contains(i);
            if (isCurrentMatch != inMatch)
            {
                segments.Add(new HighlightSegment(name.Substring(start, i - start), inMatch));
                start = i;
                inMatch = isCurrentMatch;
            }
        }

        if (start < name.Length)
        {
            segments.Add(new HighlightSegment(name.Substring(start), inMatch));
        }

        return segments;
    }

    private static string FormatRelativeTime(DateTime utc)
    {
        var diff = DateTime.UtcNow - utc;
        if (diff.TotalSeconds < 60) return "Just now";
        if (diff.TotalMinutes < 60) return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalHours < 24) return $"{(int)diff.TotalHours}h ago";
        if (diff.TotalDays < 7) return $"{(int)diff.TotalDays}d ago";
        return utc.ToLocalTime().ToString("MMM d");
    }
}

public sealed class FolderActionPreviewItem
{
    public TriggerItem Item { get; init; } = null!;
    public string Name => Item.Name;
    public string PathBreadcrumb { get; init; } = string.Empty;
    public Visibility BreadcrumbVisibility => !string.IsNullOrEmpty(PathBreadcrumb) ? Visibility.Visible : Visibility.Collapsed;
    public string IconEmoji => Item.ActionType switch
    {
        ActionType.Shell => "⚙️",
        ActionType.Snippet => "📝",
        ActionType.Workflow => "⚡",
        _ => "▶"
    };
    public string TypeBadgeText => Item.ActionType switch
    {
        ActionType.Shell => "APP",
        ActionType.Snippet => "SNIPPET",
        ActionType.Workflow => "WORKFLOW",
        _ => "ACTION"
    };
    public Brush TypeBadgeBg => Item.ActionType switch
    {
        ActionType.Shell => (Brush)Application.Current.TryFindResource("ShellSubtleBrush") ?? Brushes.LightSkyBlue,
        ActionType.Snippet => (Brush)Application.Current.TryFindResource("SnippetSubtleBrush") ?? Brushes.LightGreen,
        ActionType.Workflow => (Brush)Application.Current.TryFindResource("WorkflowSubtleBrush") ?? Brushes.MediumPurple,
        _ => Brushes.Transparent
    };
    public Brush TypeBadgeFg => Item.ActionType switch
    {
        ActionType.Shell => (Brush)Application.Current.TryFindResource("ShellBrush") ?? Brushes.SkyBlue,
        ActionType.Snippet => (Brush)Application.Current.TryFindResource("SnippetBrush") ?? Brushes.Green,
        ActionType.Workflow => (Brush)Application.Current.TryFindResource("WorkflowBrush") ?? Brushes.Purple,
        _ => (Brush)Application.Current.TryFindResource("TextPrimaryBrush") ?? Brushes.White
    };
}

public partial class CommandPaletteView : Window
{
    public static readonly Guid AppSettingsVirtualId = Guid.Parse("00000000-0000-0000-0000-000000000003");
    public static readonly Guid RestartAsAdminVirtualId = Guid.Parse("00000000-0000-0000-0000-000000000004");
    public static readonly Guid RestartAsStandardUserVirtualId = Guid.Parse("00000000-0000-0000-0000-000000000005");

    public static bool IsVirtualSystemActionId(Guid id) =>
        id == App.OpenSettingsActionId ||
        id == AppSettingsVirtualId ||
        id == RestartAsAdminVirtualId ||
        id == RestartAsStandardUserVirtualId;

    private readonly List<TriggerItem> _allItems;
    private readonly IActionExecutor _executor;
    private readonly IConfigRepository? _repository;
    private readonly IntPtr _targetHwnd;
    private readonly IWindowsServiceManager _serviceManager;
    private readonly IClipboardHistoryService? _clipboardService;
    private IReadOnlyList<WindowsServiceItem>? _cachedServices;

    private Guid? _currentScopeFolderId;
    private string? _currentScopeFolderName;
    private readonly Dictionary<Guid, string> _folderPaths;

    private CommandPaletteFilterType _activeFilter = CommandPaletteFilterType.All;
    internal CommandPaletteFilterType ActiveFilter => _activeFilter;
    private CommandPaletteSortMode _currentSortMode = CommandPaletteSortMode.Smart;
    private readonly DispatcherTimer _feedbackTimer;
    private bool _isLoaded;
    private DateTime _activatedTimestamp = DateTime.MinValue;
    private bool _isLoadingServices;
    private bool _isPinned;
    private bool _enableUiAnimations;
    private bool _isChildDialogOpen;
    private WindowsServiceItem? _activeServicePreviewItem;
    private bool _isCalcPromoted;
    private string _currentGuideTab = "Popular";
    private bool _showSnippetKeywords = true;
    internal bool _includeClipboardInAll = true;
    internal int _maxClipboardResultsInAll = 5;
    internal bool _includeServicesInAll = true;
    internal int _maxServicesResultsInAll = 5;

    private TriggerItem? _folderConfirmTargetFolder;
    private List<TriggerItem> _folderConfirmResolvedActions = [];

    internal const double DefaultPaletteWidth = 780;
    internal const double DefaultPaletteHeight = 520;
    internal const double MinPaletteWidth = 640;
    internal const double MinPaletteHeight = 360;

    private readonly TriggerItem _virtualActionManagerItem;
    private readonly TriggerItem _virtualAppSettingsItem;
    private readonly TriggerItem _virtualRestartAdminItem;
    private readonly TriggerItem _virtualRestartStandardUserItem;
    private readonly Dictionary<string, string> _pendingServiceOperations = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _favoriteServices = new(StringComparer.OrdinalIgnoreCase);
    private Storyboard? _serviceSpinnerStoryboard;

    private static readonly IReadOnlyList<PrefixSuggestionItem> AllPrefixSuggestions =
    [
        new("@all", "All Actions", "Ctrl+1", "🔍", CommandPaletteFilterType.All),
        new("@app", "Apps & Commands", "Ctrl+2", "⚡", CommandPaletteFilterType.App),
        new("@snip", "Snippets & Templates", "Ctrl+3", "📝", CommandPaletteFilterType.Snippet),
        new("@flow", "Workflows", "Ctrl+4", "🔀", CommandPaletteFilterType.Workflow),
        new("@folder", "Folders", "Ctrl+5", "📁", CommandPaletteFilterType.Folder),
        new("@service", "Windows Services", "Ctrl+6", "⚙️", CommandPaletteFilterType.Service),
        new("@svc", "Services (Shorthand)", "", "⚙️", CommandPaletteFilterType.Service),
        new("@clip", "Clipboard History", "Ctrl+7", "📋", CommandPaletteFilterType.Clipboard),
        new("@c", "Clipboard (Shorthand)", "", "📋", CommandPaletteFilterType.Clipboard),
        new("@calc", "Calculator & Math", "=", "🧮", CommandPaletteFilterType.All),
        new("@current", "Current App Context", "", "🎯", CommandPaletteFilterType.All),
    ];

    public CommandPaletteView(
        IEnumerable<TriggerItem> items,
        IActionExecutor executor,
        Guid? scopedFolderId = null,
        string? scopedFolderName = null,
        IntPtr targetHwnd = default,
        IWindowsServiceManager? serviceManager = null,
        IClipboardHistoryService? clipboardService = null,
        CommandPaletteFilterType initialFilter = CommandPaletteFilterType.All)
        : this(items, executor, (Application.Current as App)?.Repository, scopedFolderId, scopedFolderName, targetHwnd, serviceManager, clipboardService, initialFilter)
    {
    }

    public CommandPaletteView(
        IEnumerable<TriggerItem> items,
        IActionExecutor executor,
        IConfigRepository? repository,
        Guid? scopedFolderId = null,
        string? scopedFolderName = null,
        IntPtr targetHwnd = default,
        IWindowsServiceManager? serviceManager = null,
        IClipboardHistoryService? clipboardService = null,
        CommandPaletteFilterType initialFilter = CommandPaletteFilterType.All)
    {
        InitializeComponent();
        _executor = executor;
        _repository = repository;

        var settings = (Application.Current as App)?.CachedSettings;
        if (settings == null && _repository != null)
        {
            try
            {
                settings = _repository.LoadSettingsAsync().GetAwaiter().GetResult();
            }
            catch { }
        }
        settings ??= new AppSettings();

        LoadSavedDimensions(settings);
        _targetHwnd = targetHwnd;
        _serviceManager = serviceManager ?? new WindowsServiceManager();
        _clipboardService = clipboardService ?? (Application.Current as App)?.ClipboardHistoryService;
        _activeFilter = initialFilter;
        _currentScopeFolderId = scopedFolderId;
        _currentScopeFolderName = scopedFolderName;

        var itemsList = items.ToList();
        _folderPaths = BuildFolderPaths(itemsList);
        _allItems = itemsList;

        // Virtual system actions
        _virtualActionManagerItem = new TriggerItem
        {
            Id = App.OpenSettingsActionId,
            Name = "Open Action Manager",
            Description = "Manage triggers, action tree, folders, and workflows",
            ActionType = ActionType.Shell,
            Payload = new ActionPayload { Command = "Action Manager" }
        };

        _virtualAppSettingsItem = new TriggerItem
        {
            Id = AppSettingsVirtualId,
            Name = "Open Application Settings",
            Description = "Configure global shortcuts, theme, startup, and logging",
            ActionType = ActionType.Shell,
            Payload = new ActionPayload { Command = "Application Settings" }
        };

        bool isElevated = TriggerPoint.Infrastructure.Services.WindowsServiceManager.IsRunningElevated();
        _virtualRestartAdminItem = new TriggerItem
        {
            Id = RestartAsAdminVirtualId,
            Name = isElevated ? "Restart TriggerPoint (Administrator Active)" : "Restart TriggerPoint as Administrator",
            Description = isElevated
                ? "Relaunch TriggerPoint daemon (elevated session active)"
                : "Relaunch TriggerPoint with elevated Administrator privileges (UAC)",
            ActionType = ActionType.Shell,
            Payload = new ActionPayload { Command = isElevated ? "Restart as Administrator elevate uac admin daemon reboot" : "Restart as Administrator elevate uac admin reboot" }
        };

        _virtualRestartStandardUserItem = new TriggerItem
        {
            Id = RestartAsStandardUserVirtualId,
            Name = isElevated ? "Restart TriggerPoint as Standard User" : "Restart TriggerPoint",
            Description = isElevated
                ? "Relaunch TriggerPoint without Administrator privileges (Standard User)"
                : "Relaunch TriggerPoint standard process",
            ActionType = ActionType.Shell,
            Payload = new ActionPayload { Command = isElevated ? "Restart as Standard User unelevated de-elevate remove admin reboot" : "Restart TriggerPoint reboot reload daemon" }
        };

        _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _feedbackTimer.Tick += (s, e) =>
        {
            _feedbackTimer.Stop();
            FeedbackBadge.Visibility = Visibility.Collapsed;
        };

        UpdateScopeUi();
        _enableUiAnimations = settings.EnableUiAnimations;
        _currentSortMode = settings.CommandPaletteSortMode;
        _showSnippetKeywords = settings.ShowSnippetKeywordsInCommandPalette;
        _includeClipboardInAll = settings.CommandPaletteIncludeClipboardInAll;
        _maxClipboardResultsInAll = settings.CommandPaletteMaxClipboardResultsInAll;
        _includeServicesInAll = settings.CommandPaletteIncludeServicesInAll;
        _maxServicesResultsInAll = settings.CommandPaletteMaxServiceResultsInAll;
        _isPinned = settings.CommandPalettePinnedDefault;
        if (settings.FavoriteServices != null)
        {
            foreach (var svcName in settings.FavoriteServices)
            {
                if (!string.IsNullOrWhiteSpace(svcName))
                {
                    _favoriteServices.Add(svcName.Trim());
                }
            }
        }

        if (_enableUiAnimations)
        {
            Opacity = 0.0;
        }
        else
        {
            Opacity = 1.0;
        }

        UpdatePinButtonVisual();
        UpdateSortButtonText();
        UpdateSortMenuCheckmarks();

        if (App.LatestAvailableUpdate?.IsUpdateAvailable == true && App.LatestAvailableUpdate.LatestUpdate != null)
        {
            AppSettingsUpdateBadge.Visibility = Visibility.Visible;
            AppSettingsBtn.ToolTip = $"Application Settings (Update v{App.LatestAvailableUpdate.LatestUpdate.Version} available)";

            if (!_dismissedUpdateBannerSession && !App.LatestAvailableUpdate.IsIgnored)
            {
                UpdateBannerText.Text = $"TriggerPoint v{App.LatestAvailableUpdate.LatestUpdate.Version} is available!";
                UpdateNotificationBanner.Visibility = Visibility.Visible;
            }
        }

        Activated += (s, e) => _activatedTimestamp = DateTime.UtcNow;

        Loaded += (s, e) =>
        {
            _isLoaded = true;
            _activatedTimestamp = DateTime.UtcNow;
            WindowActivationHelper.ForceForegroundAndFocus(this);

            if (_enableUiAnimations)
            {
                var anim = new System.Windows.Media.Animation.DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120))
                {
                    EasingFunction = new System.Windows.Media.Animation.QuadraticEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                };
                BeginAnimation(OpacityProperty, anim);
            }
            else
            {
                Opacity = 1.0;
            }

            SelectCalcGuideTab("Popular");
            SearchTextBox.Focus();
            Keyboard.Focus(SearchTextBox);
            FilterResults();
        };
    }

    private PaletteItemViewModel CreateActionViewModel(TriggerItem item, FuzzyMatchResult? matchResult, string? parentPath = null)
    {
        WindowsServiceStatus? resolvedServiceStatus = null;
        if (item.ActionType == ActionType.Service && !string.IsNullOrWhiteSpace(item.Payload?.ServiceName))
        {
            if (_cachedServices == null && _serviceManager != null)
            {
                _serviceManager.TryGetCachedServices(out _cachedServices);
            }
            resolvedServiceStatus = _cachedServices?
                .FirstOrDefault(s => string.Equals(s.ServiceName, item.Payload.ServiceName, StringComparison.OrdinalIgnoreCase))?
                .Status;
        }

        var vm = new PaletteItemViewModel(item, matchResult, parentPath, resolvedServiceStatus, _showSnippetKeywords);
        if (item.ActionType == ActionType.Service)
        {
            string svcKey = !string.IsNullOrWhiteSpace(item.Payload?.ServiceName)
                ? item.Payload.ServiceName
                : (!string.IsNullOrWhiteSpace(item.Payload?.Command) ? item.Payload.Command : item.Name);
            if (!string.IsNullOrEmpty(svcKey) && _pendingServiceOperations.TryGetValue(svcKey, out var pendingText))
            {
                vm.IsServicePending = true;
                vm.ServicePendingStatusText = pendingText;
            }
        }
        return vm;
    }

    private static Dictionary<Guid, string> BuildFolderPaths(IEnumerable<TriggerItem> allItems)
    {
        var itemsList = allItems.ToList();
        var folderDict = itemsList.Where(x => x.ActionType == ActionType.Folder).ToDictionary(x => x.Id);
        var result = new Dictionary<Guid, string>();

        foreach (var folder in folderDict.Values)
        {
            var segments = new List<string>();
            var curr = folder;
            while (curr != null)
            {
                segments.Insert(0, curr.Name);
                curr = curr.ParentId.HasValue && folderDict.TryGetValue(curr.ParentId.Value, out var parent) ? parent : null;
            }
            result[folder.Id] = string.Join(" › ", segments);
        }

        return result;
    }

    private void UpdateScopeUi()
    {
        if (_currentScopeFolderId.HasValue)
        {
            ScopeBadge.Visibility = Visibility.Visible;
            ScopeText.Text = _currentScopeFolderName ?? "Scoped";
            BackButton.Visibility = Visibility.Visible;
        }
        else
        {
            ScopeBadge.Visibility = Visibility.Collapsed;
            BackButton.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateSortButtonText()
    {
        SortModeText.Text = _currentSortMode switch
        {
            CommandPaletteSortMode.Alphabetical => "A–Z",
            CommandPaletteSortMode.MostFrequent => "Frequent",
            CommandPaletteSortMode.Recent => "Recent",
            CommandPaletteSortMode.ActionTree => "Tree",
            _ => "Smart"
        };
    }

    public static List<TriggerItem> OrderByActionTree(IEnumerable<TriggerItem> items, Guid? rootScopeId = null)
    {
        var list = items.ToList();
        var foldersByParent = list.Where(x => x.ActionType == ActionType.Folder)
                                  .ToLookup(x => x.ParentId);

        var actionsByParent = list.Where(x => x.ActionType != ActionType.Folder)
                                  .ToLookup(x => x.ParentId);

        var result = new List<TriggerItem>();

        void Traverse(Guid? parentId)
        {
            // 1. Child folders ordered by OrderIndex
            foreach (var folder in foldersByParent[parentId].OrderBy(x => x.OrderIndex))
            {
                result.Add(folder);
                Traverse(folder.Id);
            }

            // 2. Child actions ordered by OrderIndex
            foreach (var action in actionsByParent[parentId].OrderBy(x => x.OrderIndex))
            {
                result.Add(action);
            }
        }

        Traverse(rootScopeId);

        var addedIds = new HashSet<Guid>(result.Select(x => x.Id));
        foreach (var item in list)
        {
            if (addedIds.Add(item.Id))
            {
                result.Add(item);
            }
        }

        return result;
    }

    public static List<PrefixSuggestionItem> GetPrefixSuggestions(string text)
    {
        var trimmed = text.TrimStart();
        if (trimmed.StartsWith("@") && !trimmed.Contains(' '))
        {
            return AllPrefixSuggestions
                .Where(s => s.Prefix.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) ||
                            s.Title.Contains(trimmed.TrimStart('@'), StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        return [];
    }

    private void SearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        bool isEmpty = string.IsNullOrEmpty(SearchTextBox.Text);
        SearchWatermark.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (ClearSearchBtn != null)
        {
            ClearSearchBtn.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;
        }

        var matches = GetPrefixSuggestions(SearchTextBox.Text);
        if (matches.Count > 0)
        {
            PrefixSuggestionsList.ItemsSource = matches;
            PrefixSuggestionsList.SelectedIndex = 0;
            PrefixAutoCompletePopup.IsOpen = true;
        }
        else
        {
            PrefixAutoCompletePopup.IsOpen = false;
        }

        UpdateCalcIntelliSense();

        FilterResults();
    }

    private bool _isCalcIntelliSenseMinimized = false;
    private bool _isCalcIntelliSenseUserClosed = false;

    private void ClearSearchBtn_Click(object sender, RoutedEventArgs e)
    {
        ClearSearchText();
        e.Handled = true;
    }

    internal void ClearSearchText()
    {
        if (SearchTextBox == null) return;
        _isCalcPromoted = false;
        _isCalcIntelliSenseUserClosed = false;
        if (PrefixAutoCompletePopup != null)
        {
            PrefixAutoCompletePopup.IsOpen = false;
        }
        if (CalcIntelliSenseDock != null)
        {
            CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
        }
        SearchTextBox.Text = string.Empty;
        SearchTextBox.Focus();
        Keyboard.Focus(SearchTextBox);
    }

    private void UpdateCalcIntelliSense()
    {
        string raw = SearchTextBox.Text ?? string.Empty;
        bool isCalcMode = raw.StartsWith("@calc", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("=");

        if (CalcIntelliSenseToggleBtn != null)
        {
            CalcIntelliSenseToggleBtn.Visibility = isCalcMode ? Visibility.Visible : Visibility.Collapsed;
        }

        if (isCalcMode && !PrefixAutoCompletePopup.IsOpen && !_isCalcIntelliSenseUserClosed)
        {
            var suggestions = CalcIntelliSenseService.GetSuggestions(raw, SearchTextBox.CaretIndex);
            if (suggestions.Count > 0)
            {
                if (CalcIntelliSenseSignatureText != null)
                {
                    CalcIntelliSenseSignatureText.Text = CalcIntelliSenseService.GetSignature(raw) ?? "💡 Calculator Suggestions";
                }
                if (CalcIntelliSenseList != null)
                {
                    CalcIntelliSenseList.ItemsSource = suggestions;
                    if (CalcIntelliSenseList.SelectedIndex < 0 || CalcIntelliSenseList.SelectedIndex >= suggestions.Count)
                    {
                        CalcIntelliSenseList.SelectedIndex = 0;
                    }
                }
                if (CalcIntelliSenseDock != null)
                {
                    CalcIntelliSenseDock.Visibility = Visibility.Visible;
                    UpdateCalcIntelliSenseDockVisual();
                }
                return;
            }
        }

        if (CalcIntelliSenseDock != null)
        {
            CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateCalcIntelliSenseDockVisual()
    {
        if (CalcIntelliSenseList != null)
        {
            CalcIntelliSenseList.Visibility = _isCalcIntelliSenseMinimized ? Visibility.Collapsed : Visibility.Visible;
        }
        if (CalcIntelliSenseMinimizedBar != null)
        {
            CalcIntelliSenseMinimizedBar.Visibility = _isCalcIntelliSenseMinimized ? Visibility.Visible : Visibility.Collapsed;
            if (_isCalcIntelliSenseMinimized && CalcIntelliSenseList?.Items != null)
            {
                CalcIntelliSenseMinimizedText.Text = $"💡 {CalcIntelliSenseList.Items.Count} suggestions available - click to expand";
            }
        }
        if (CalcIntelliSenseMinIcon != null)
        {
            CalcIntelliSenseMinIcon.Text = _isCalcIntelliSenseMinimized ? "+" : "–";
        }
    }

    private void CalcIntelliSenseMinBtn_Click(object sender, RoutedEventArgs e)
    {
        _isCalcIntelliSenseMinimized = !_isCalcIntelliSenseMinimized;
        UpdateCalcIntelliSenseDockVisual();
    }

    private void CalcIntelliSenseCloseBtn_Click(object sender, RoutedEventArgs e)
    {
        _isCalcIntelliSenseUserClosed = true;
        if (CalcIntelliSenseDock != null)
        {
            CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
        }
        SearchTextBox.Focus();
    }

    private void CalcIntelliSenseMinimizedBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _isCalcIntelliSenseMinimized = false;
        UpdateCalcIntelliSenseDockVisual();
    }

    private void CalcIntelliSenseToggleBtn_Click(object sender, RoutedEventArgs e)
    {
        if (CalcIntelliSenseDock != null && CalcIntelliSenseDock.Visibility == Visibility.Visible)
        {
            _isCalcIntelliSenseUserClosed = true;
            CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
        }
        else
        {
            _isCalcIntelliSenseUserClosed = false;
            _isCalcIntelliSenseMinimized = false;
            UpdateCalcIntelliSense();
        }
        SearchTextBox.Focus();
    }

    private void ApplySelectedIntelliSense()
    {
        if (CalcIntelliSenseList.SelectedItem is CalcIntelliSenseItem item)
        {
            SearchTextBox.Text = CalcIntelliSenseService.ApplySuggestion(SearchTextBox.Text, item);
            SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
            SearchTextBox.Focus();
            UpdateCalcIntelliSense();
        }
    }

    private void CalcIntelliSenseList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        ApplySelectedIntelliSense();
        e.Handled = true;
    }

    private void ApplyPrefixSuggestion(PrefixSuggestionItem suggestion)
    {
        PrefixAutoCompletePopup.IsOpen = false;
        if (suggestion.Prefix.Equals("@calc", StringComparison.OrdinalIgnoreCase))
        {
            SearchTextBox.Text = "= ";
            SearchTextBox.CaretIndex = 2;
            SearchTextBox.Focus();
            return;
        }

        if (suggestion.Prefix.Equals("@current", StringComparison.OrdinalIgnoreCase))
        {
            SearchTextBox.Text = "@current ";
            SearchTextBox.CaretIndex = 9;
            SearchTextBox.Focus();
            return;
        }

        _activeFilter = suggestion.FilterType;
        UpdateFilterPillsUi();
        SearchTextBox.Text = string.Empty;
        SearchTextBox.Focus();
        FilterResults();
    }

    private void PrefixSuggestionsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var dep = e.OriginalSource as DependencyObject;
        while (dep != null && dep is not ListBoxItem && dep != PrefixSuggestionsList)
        {
            dep = VisualTreeHelper.GetParent(dep);
        }

        if (dep is ListBoxItem lbi && lbi.DataContext is PrefixSuggestionItem item)
        {
            ApplyPrefixSuggestion(item);
            e.Handled = true;
            return;
        }

        if (PrefixSuggestionsList.SelectedItem is PrefixSuggestionItem sel)
        {
            ApplyPrefixSuggestion(sel);
            e.Handled = true;
        }
    }

    internal void FilterResults(string? preserveServiceName = null, bool preserveSelection = false)
    {
        var prevSelected = ResultsListBox.SelectedItem as PaletteItemViewModel;
        string? targetServiceName = preserveServiceName ?? (preserveSelection && prevSelected?.IsServiceItem == true ? prevSelected.ServiceItem?.ServiceName : null);
        Guid? targetItemId = preserveSelection ? prevSelected?.Item?.Id : null;
        Guid? targetClipId = preserveSelection ? prevSelected?.ClipboardItem?.Id : null;

        var rawQuery = SearchTextBox.Text.Trim();
        var effectiveQuery = rawQuery;

        bool filterCurrentContext = false;
        if (rawQuery.StartsWith("@current", StringComparison.OrdinalIgnoreCase))
        {
            filterCurrentContext = true;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }

        // Auto-detect and trim prefixes
        if (rawQuery.StartsWith("@app", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@cmd", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.App;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@snip", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@text", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.Snippet;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@flow", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@wf", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.Workflow;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@folder", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@dir", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.Folder;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@service", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@svc", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.Service;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@clip", StringComparison.OrdinalIgnoreCase) || rawQuery.StartsWith("@c ", StringComparison.OrdinalIgnoreCase) || rawQuery.Equals("@c", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.Clipboard;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }
        else if (rawQuery.StartsWith("@all", StringComparison.OrdinalIgnoreCase))
        {
            _activeFilter = CommandPaletteFilterType.All;
            int spaceIdx = rawQuery.IndexOf(' ');
            effectiveQuery = spaceIdx >= 0 ? rawQuery.Substring(spaceIdx).Trim() : string.Empty;
        }

        UpdateFilterPillsUi();

        // 1. Resolve candidates based on current folder scope
        IEnumerable<TriggerItem> scopeCandidates;
        if (_currentScopeFolderId.HasValue)
        {
            var descendantFolderIds = new HashSet<Guid> { _currentScopeFolderId.Value };
            bool added;
            do
            {
                added = false;
                foreach (var item in _allItems.Where(x => x.ActionType == ActionType.Folder && x.ParentId.HasValue))
                {
                    if (descendantFolderIds.Contains(item.ParentId!.Value) && descendantFolderIds.Add(item.Id))
                    {
                        added = true;
                    }
                }
            } while (added);

            scopeCandidates = _allItems.Where(x => x.ParentId.HasValue && descendantFolderIds.Contains(x.ParentId.Value) && x.IsEnabled).ToList();
        }
        else
        {
            // At root: include all enabled items and virtual system actions
            var list = new List<TriggerItem>(_allItems.Where(x => x.IsEnabled));
            list.Add(_virtualActionManagerItem);
            list.Add(_virtualAppSettingsItem);
            list.Add(_virtualRestartAdminItem);
            list.Add(_virtualRestartStandardUserItem);
            scopeCandidates = list;
        }

        // 2. Update pill count badges
        UpdatePillCounts(scopeCandidates);

        // 3. Apply active category filter and @current context filter
        string? currentProcName = null;
        if (filterCurrentContext && _targetHwnd != IntPtr.Zero)
        {
            currentProcName = NativeMethods.GetProcessNameForWindow(_targetHwnd);
        }

        var filteredCandidates = scopeCandidates.Where(x =>
        {
            if (filterCurrentContext && !string.IsNullOrWhiteSpace(currentProcName))
            {
                if (x.ContextFilter != null && !x.ContextFilter.IsActiveForProcess(currentProcName))
                {
                    return false;
                }
            }

            return _activeFilter switch
            {
                CommandPaletteFilterType.App => x.ActionType == ActionType.Shell && !IsVirtualSystemActionId(x.Id),
                CommandPaletteFilterType.Snippet => x.ActionType == ActionType.Snippet,
                CommandPaletteFilterType.Workflow => x.ActionType == ActionType.Workflow,
                CommandPaletteFilterType.Folder => x.ActionType == ActionType.Folder,
                _ => true
            };
        }).ToList();

        // 4. Build results list
        var vms = new List<PaletteItemViewModel>();

        if (_activeFilter == CommandPaletteFilterType.Clipboard)
        {
            var history = _clipboardService?.GetHistory() ?? [];
            var clipVms = new List<PaletteItemViewModel>();
            var parsedClipQuery = !string.IsNullOrWhiteSpace(effectiveQuery) ? SearchQueryParser.Parse(effectiveQuery) : null;

            foreach (var clip in history)
            {
                if (parsedClipQuery == null)
                {
                    clipVms.Add(new PaletteItemViewModel(clip));
                }
                else
                {
                    var clipMatch = FuzzyMatcher.MatchClipboard(clip, parsedClipQuery);
                    if (clipMatch != null)
                    {
                        clipVms.Add(new PaletteItemViewModel(
                            clip,
                            clipMatch.IsMatchInTitle ? clipMatch.MatchedIndices : null,
                            clipMatch.Score,
                            clipMatch.ContextExcerpt,
                            clipMatch.ContextExcerptMatchedIndices));
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(effectiveQuery))
            {
                clipVms = clipVms
                    .OrderByDescending(x => x.ClipboardItem?.IsPinned == true)
                    .ThenByDescending(x => x.MatchResult?.Score ?? 0)
                    .ToList();
                vms.AddRange(clipVms);
            }
            else
            {
                clipVms = clipVms
                    .OrderByDescending(x => x.ClipboardItem?.IsPinned == true)
                    .ThenByDescending(x => x.ClipboardItem?.CapturedAt ?? DateTime.MinValue)
                    .ToList();

                var favClips = clipVms.Where(x => x.IsFavorite).ToList();
                var otherClips = clipVms.Where(x => !x.IsFavorite).ToList();
                if (favClips.Count > 0)
                {
                    vms.Add(PaletteItemViewModel.CreateSectionHeader($"FAVORITES ({favClips.Count})", hasTopDivider: false));
                    vms.AddRange(favClips);
                    if (otherClips.Count > 0)
                    {
                        vms.Add(PaletteItemViewModel.CreateSectionHeader($"RECENT CLIPS ({otherClips.Count})", hasTopDivider: true));
                        vms.AddRange(otherClips);
                    }
                }
                else
                {
                    vms.AddRange(clipVms);
                }
            }
        }
        else if (_activeFilter == CommandPaletteFilterType.Service)
        {
            // Dedicated user-configured service actions are prioritized ABOVE all raw system services
            var dedicatedActions = scopeCandidates.Where(x => x.ActionType == ActionType.Service).ToList();
            var dedicatedVms = new List<PaletteItemViewModel>();
            if (string.IsNullOrWhiteSpace(effectiveQuery))
            {
                dedicatedVms.AddRange(dedicatedActions.Select(item => CreateActionViewModel(
                    item,
                    null,
                    item.ParentId.HasValue && _folderPaths.TryGetValue(item.ParentId.Value, out var path) ? path : null)));
            }
            else
            {
                var rankedDedicated = FuzzyMatcher.FilterAndRank(dedicatedActions, effectiveQuery, _currentSortMode);
                dedicatedVms.AddRange(rankedDedicated.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));
            }

            _cachedServices ??= _serviceManager.GetServices();
            ApplyFavoriteState(_cachedServices);
            var serviceVms = new List<PaletteItemViewModel>();
            foreach (var svc in _cachedServices)
            {
                if (string.IsNullOrWhiteSpace(effectiveQuery))
                {
                    serviceVms.Add(CreateServiceViewModel(svc, null, 0));
                }
                else
                {
                    var nameMatch = FuzzyMatcher.MatchText(svc.DisplayName, effectiveQuery);
                    var idMatch = FuzzyMatcher.MatchText(svc.ServiceName, effectiveQuery);
                    double? portScore = MatchServicePort(svc, effectiveQuery);

                    var bestText = (nameMatch != null && idMatch != null)
                        ? (nameMatch.Value.Score >= idMatch.Value.Score ? nameMatch : idMatch)
                        : (nameMatch ?? idMatch);

                    if (bestText != null || portScore.HasValue)
                    {
                        double combinedScore = Math.Max(bestText?.Score ?? 0, portScore ?? 0);
                        serviceVms.Add(CreateServiceViewModel(svc, bestText?.MatchedIndices, combinedScore));
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(effectiveQuery))
            {
                serviceVms = serviceVms
                    .OrderByDescending(x => x.IsFavorite)
                    .ThenByDescending(x => x.MatchResult?.Score ?? 0)
                    .ThenBy(x => x.ServiceItem?.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else
            {
                serviceVms = serviceVms
                    .OrderByDescending(x => x.IsFavorite)
                    .ThenBy(x => x.ServiceItem?.DisplayName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            vms.AddRange(dedicatedVms);
            if (string.IsNullOrWhiteSpace(effectiveQuery))
            {
                var favServices = serviceVms.Where(x => x.IsFavorite).ToList();
                var otherServices = serviceVms.Where(x => !x.IsFavorite).ToList();
                if (favServices.Count > 0)
                {
                    vms.Add(PaletteItemViewModel.CreateSectionHeader($"FAVORITES ({favServices.Count})", hasTopDivider: dedicatedVms.Count > 0));
                    vms.AddRange(favServices);
                    if (otherServices.Count > 0)
                    {
                        vms.Add(PaletteItemViewModel.CreateSectionHeader($"ALL SERVICES ({otherServices.Count})", hasTopDivider: true));
                        vms.AddRange(otherServices);
                    }
                }
                else
                {
                    vms.AddRange(serviceVms);
                }
            }
            else
            {
                vms.AddRange(serviceVms);
            }
        }
        else if (!string.IsNullOrWhiteSpace(effectiveQuery) && _activeFilter == CommandPaletteFilterType.All)
        {
            // 1. Actions in current scope
            List<PaletteItemViewModel> actionVms;
            if (_currentSortMode == CommandPaletteSortMode.ActionTree)
            {
                var treeOrdered = OrderByActionTree(filteredCandidates, _currentScopeFolderId);
                var rankedTree = FuzzyMatcher.FilterAndRank(treeOrdered, effectiveQuery, _currentSortMode);
                actionVms = rankedTree.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)).ToList();
            }
            else
            {
                var rankedActions = FuzzyMatcher.FilterAndRank(filteredCandidates, effectiveQuery, _currentSortMode);
                actionVms = rankedActions.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)).ToList();
            }

            // 2. Clipboard History items (if enabled and service available) — rank and Take(N) BEFORE allocating ViewModels
            var clipVms = new List<PaletteItemViewModel>();
            if (_includeClipboardInAll && _clipboardService != null)
            {
                var history = _clipboardService.GetHistory() ?? [];
                var parsedClipQuery = SearchQueryParser.Parse(effectiveQuery);
                var matchedClips = new List<ClipboardMatchResult>();
                foreach (var clip in history)
                {
                    var clipMatch = FuzzyMatcher.MatchClipboard(clip, parsedClipQuery);
                    if (clipMatch != null)
                    {
                        matchedClips.Add(clipMatch);
                    }
                }

                clipVms = matchedClips
                    .OrderByDescending(x => x.Item.IsPinned)
                    .ThenByDescending(x => x.Score)
                    .Take(Math.Max(1, _maxClipboardResultsInAll))
                    .Select(clipMatch => new PaletteItemViewModel(
                        clipMatch.Item,
                        clipMatch.IsMatchInTitle ? clipMatch.MatchedIndices : null,
                        clipMatch.Score,
                        clipMatch.ContextExcerpt,
                        clipMatch.ContextExcerptMatchedIndices))
                    .ToList();
            }

            // 3. Windows Services (if enabled and manager available) — rank and Take(N) BEFORE allocating ViewModels
            var serviceVms = new List<PaletteItemViewModel>();
            if (_includeServicesInAll && _serviceManager != null)
            {
                _cachedServices ??= _serviceManager.GetServices();
                ApplyFavoriteState(_cachedServices);
                var matchedServices = new List<(WindowsServiceItem Svc, IReadOnlyList<int>? MatchedIndices, double Score)>();
                foreach (var svc in _cachedServices)
                {
                    var nameMatch = FuzzyMatcher.MatchText(svc.DisplayName, effectiveQuery);
                    var idMatch = FuzzyMatcher.MatchText(svc.ServiceName, effectiveQuery);
                    double? portScore = MatchServicePort(svc, effectiveQuery);

                    var bestText = (nameMatch != null && idMatch != null)
                        ? (nameMatch.Value.Score >= idMatch.Value.Score ? nameMatch : idMatch)
                        : (nameMatch ?? idMatch);

                    if (bestText != null || portScore.HasValue)
                    {
                        double combinedScore = Math.Max(bestText?.Score ?? 0, portScore ?? 0);
                        matchedServices.Add((svc, bestText?.MatchedIndices, combinedScore));
                    }
                }

                serviceVms = matchedServices
                    .OrderByDescending(x => x.Svc.IsFavorite)
                    .ThenByDescending(x => x.Score)
                    .Take(Math.Max(1, _maxServicesResultsInAll))
                    .Select(m => CreateServiceViewModel(m.Svc, m.MatchedIndices, m.Score))
                    .ToList();
            }

            // 4. Section grouping: show headers only when multiple categories contain matches
            int matchedCategories = 0;
            if (actionVms.Count > 0) matchedCategories++;
            if (clipVms.Count > 0) matchedCategories++;
            if (serviceVms.Count > 0) matchedCategories++;

            if (matchedCategories > 1)
            {
                bool hasPrevious = false;
                if (actionVms.Count > 0)
                {
                    vms.Add(PaletteItemViewModel.CreateSectionHeader($"ACTIONS ({actionVms.Count})", hasTopDivider: false));
                    vms.AddRange(actionVms);
                    hasPrevious = true;
                }

                if (clipVms.Count > 0)
                {
                    vms.Add(PaletteItemViewModel.CreateSectionHeader($"CLIPBOARD HISTORY ({clipVms.Count})", hasTopDivider: hasPrevious));
                    vms.AddRange(clipVms);
                    hasPrevious = true;
                }

                if (serviceVms.Count > 0)
                {
                    vms.Add(PaletteItemViewModel.CreateSectionHeader($"WINDOWS SERVICES ({serviceVms.Count})", hasTopDivider: hasPrevious));
                    vms.AddRange(serviceVms);
                }
            }
            else
            {
                vms.AddRange(actionVms);
                vms.AddRange(clipVms);
                vms.AddRange(serviceVms);
            }
        }
        else if (_currentSortMode == CommandPaletteSortMode.ActionTree)
        {
            var treeOrdered = OrderByActionTree(filteredCandidates, _currentScopeFolderId);
            if (string.IsNullOrWhiteSpace(effectiveQuery))
            {
                vms.AddRange(treeOrdered.Select(item => CreateActionViewModel(
                    item,
                    null,
                    item.ParentId.HasValue && _folderPaths.TryGetValue(item.ParentId.Value, out var path) ? path : null)));
            }
            else
            {
                var ranked = FuzzyMatcher.FilterAndRank(treeOrdered, effectiveQuery, _currentSortMode);
                vms.AddRange(ranked.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));
            }
        }
        else if (string.IsNullOrWhiteSpace(effectiveQuery) && _activeFilter == CommandPaletteFilterType.All && _currentSortMode == CommandPaletteSortMode.Smart)
        {
            // Partition into RECENT and ALL ACTIONS
            var (recent, alphabetical) = FuzzyMatcher.PartitionEmptySearch(filteredCandidates, maxRecent: 4);

            if (recent.Count > 0)
            {
                vms.Add(PaletteItemViewModel.CreateSectionHeader("RECENT", hasTopDivider: false));
                vms.AddRange(recent.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));

                vms.Add(PaletteItemViewModel.CreateSectionHeader("ALL ACTIONS", hasTopDivider: true));
                vms.AddRange(alphabetical.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));
            }
            else
            {
                vms.AddRange(alphabetical.Select(r => CreateActionViewModel(
                    r.Item,
                    r,
                    r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));
            }
        }
        else
        {
            var ranked = FuzzyMatcher.FilterAndRank(filteredCandidates, effectiveQuery, _currentSortMode);
            vms.AddRange(ranked.Select(r => CreateActionViewModel(
                r.Item,
                r,
                r.Item.ParentId.HasValue && _folderPaths.TryGetValue(r.Item.ParentId.Value, out var path) ? path : null)));
        }

        bool hasExplicitPrefix = rawQuery.StartsWith("=") || rawQuery.StartsWith("@calc", StringComparison.OrdinalIgnoreCase);

        // Evaluate quick math, unit conversion, or randomness generator utility
        var appSettings = (Application.Current as App)?.CachedSettings;
        var calcResult = QuickCalculatorService.TryEvaluate(rawQuery, appSettings);

        if (_isCalcPromoted && !hasExplicitPrefix && calcResult == null)
        {
            _isCalcPromoted = false;
        }

        bool isCalcMode = hasExplicitPrefix || _isCalcPromoted;

        if (isCalcMode)
        {
            FilterPillsBar.Visibility = Visibility.Collapsed;
            ResultsListBox.Visibility = Visibility.Collapsed;
            EmptyStateCard.Visibility = Visibility.Collapsed;
            CalculatorGuideCard.Visibility = Visibility.Visible;

            if (calcResult != null)
            {
                _activeCalcResult = calcResult;
                var calcItem = new TriggerItem
                {
                    Id = Guid.NewGuid(),
                    Name = $"{calcResult.FormattedResult}  ({calcResult.Expression})",
                    Description = calcResult.Description,
                    ActionType = ActionType.Snippet,
                    Payload = new ActionPayload
                    {
                        SnippetTemplate = calcResult.FormattedResult
                    },
                    IsEnabled = true
                };
                var calcVm = new PaletteItemViewModel(calcItem, null)
                {
                    IsCalculatorResult = true,
                    CalcResult = calcResult
                };
                _activeCalcVm = calcVm;
                vms.Clear();
                vms.Add(calcVm);
                ResultsListBox.ItemsSource = vms;
                ResultsListBox.SelectedItem = calcVm;

                CalcResultBanner.Visibility = Visibility.Visible;
                CalcDraftBanner.Visibility = Visibility.Collapsed;
                CalcResultValueText.Text = calcResult.FormattedResult;
                CalcResultValueText.ToolTip = $"Calculation: {calcResult.Expression.TrimStart('=', ' ').Trim()} = {calcResult.FormattedResult} (Shift+Enter to paste, Enter to copy)";
                CalcResultDescText.Text = !string.IsNullOrWhiteSpace(calcResult.Description) ? calcResult.Description : "Calculation result";
                CalcResultDescText.ToolTip = CalcResultDescText.Text;

                bool isGen = IsGeneratorResult(calcResult);
                CalcResultRegenBtn.Visibility = isGen ? Visibility.Visible : Visibility.Collapsed;
                CalcResultSettingsBtn.Visibility = isGen ? Visibility.Visible : Visibility.Collapsed;
                CalcResultMoreUnitsText.Text = isGen ? "Candidates" : "Units";
                CalcResultMoreUnitsBtn.Visibility = (calcResult.Alternatives != null && calcResult.Alternatives.Count > 0) ? Visibility.Visible : Visibility.Collapsed;

                if (isGen && calcResult.Alternatives != null && calcResult.Alternatives.Count > 0)
                {
                    CalcInlineCandidatesPanel.Visibility = Visibility.Visible;
                    CalcGuideTabsPanel.Visibility = Visibility.Collapsed;
                    HideAllCalcGuidePanels();
                    CalcCandidatesItemsControl.ItemsSource = calcResult.Alternatives;
                    CalcCandidatesBadgeText.Text = $"{calcResult.Alternatives.Count} Candidates";
                    PopulateParamChips(rawQuery);
                }
                else
                {
                    CalcInlineCandidatesPanel.Visibility = Visibility.Collapsed;
                    CalcParamChipsWrapPanel.Visibility = Visibility.Collapsed;
                    CalcGuideTabsPanel.Visibility = Visibility.Visible;
                    SelectCalcGuideTab(_currentGuideTab);
                }
            }
            else
            {
                _activeCalcResult = null;
                _activeCalcVm = null;
                vms.Clear();
                ResultsListBox.ItemsSource = vms;
                ResultsListBox.SelectedItem = null;

                CalcInlineCandidatesPanel.Visibility = Visibility.Collapsed;
                CalcParamChipsWrapPanel.Visibility = Visibility.Collapsed;
                CalcGuideTabsPanel.Visibility = Visibility.Visible;
                SelectCalcGuideTab(_currentGuideTab);

                CalcResultBanner.Visibility = Visibility.Collapsed;
                CalcDraftBanner.Visibility = Visibility.Visible;
                string cleanQuery = rawQuery;
                if (cleanQuery.StartsWith("@calc", StringComparison.OrdinalIgnoreCase))
                {
                    cleanQuery = cleanQuery.Substring(5).TrimStart(':', ' ');
                }
                else if (cleanQuery.StartsWith("="))
                {
                    cleanQuery = cleanQuery.Substring(1).Trim();
                }

                CalcDraftTitleText.Text = !string.IsNullOrWhiteSpace(cleanQuery) ? $"🧮 {cleanQuery} ..." : "🧮 Calculator Mode";
                CalcDraftSubtitleText.Text = "Enter math expressions, dates (next friday, now + 3d), or unit conversions";
            }
        }
        else
        {
            FilterPillsBar.Visibility = Visibility.Visible;
            ResultsListBox.Visibility = Visibility.Visible;
            CalculatorGuideCard.Visibility = Visibility.Collapsed;
            CalcResultBanner.Visibility = Visibility.Collapsed;
            CalcDraftBanner.Visibility = Visibility.Collapsed;
            CalcInlineCandidatesPanel.Visibility = Visibility.Collapsed;
            CalcParamChipsWrapPanel.Visibility = Visibility.Collapsed;
            if (CalcIntelliSenseDock != null)
            {
                CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
            }

            if (calcResult != null)
            {
                _activeCalcResult = calcResult;
                var calcItem = new TriggerItem
                {
                    Id = Guid.NewGuid(),
                    Name = $"{calcResult.FormattedResult}  ({calcResult.Expression})",
                    Description = calcResult.Description,
                    ActionType = ActionType.Snippet,
                    Payload = new ActionPayload
                    {
                        SnippetTemplate = calcResult.FormattedResult
                    },
                    IsEnabled = true
                };
                var calcVm = new PaletteItemViewModel(calcItem, null)
                {
                    IsCalculatorResult = true,
                    CalcResult = calcResult
                };
                _activeCalcVm = calcVm;

                bool isBareNumber = IsBareNumber(rawQuery);
                bool hasMatchingActions = vms.Count > 0;

                if (isBareNumber && hasMatchingActions)
                {
                    // Action Priority: User typed a bare number (e.g. '42') and matching action(s) exist (e.g. 'Server 42')
                    // Place matching actions first, calculator item below them to prevent hijacking action workflow
                    vms.Add(calcVm);
                }
                else
                {
                    // Unambiguous calculation (e.g. '40 + 2') OR bare number with no matching actions: calculator is #1
                    vms.Insert(0, calcVm);
                }
            }
            else
            {
                _activeCalcResult = null;
                _activeCalcVm = null;
            }

            int fastIndex = 1;
            foreach (var item in vms)
            {
                if (_activeFilter != CommandPaletteFilterType.Service && !item.IsServiceItem && item.Item?.ActionType != ActionType.Service && item.IsSelectable && fastIndex <= 9)
                {
                    item.FastSelectionNumber = fastIndex++;
                }
                else
                {
                    item.FastSelectionNumber = null;
                }
            }

            ResultsListBox.ItemsSource = vms;

            if (!string.IsNullOrWhiteSpace(effectiveQuery))
            {
                int selectableCount = vms.Count(x => x.IsSelectable);
                switch (_activeFilter)
                {
                    case CommandPaletteFilterType.All:
                        if (FilterCountAll != null) FilterCountAll.Text = FormatPillCount("All", selectableCount);
                        break;
                    case CommandPaletteFilterType.App:
                        if (FilterCountApp != null) FilterCountApp.Text = FormatPillCount("Apps", selectableCount);
                        break;
                    case CommandPaletteFilterType.Snippet:
                        if (FilterCountSnippet != null) FilterCountSnippet.Text = FormatPillCount("Snippets", selectableCount);
                        break;
                    case CommandPaletteFilterType.Workflow:
                        if (FilterCountWorkflow != null) FilterCountWorkflow.Text = FormatPillCount("Workflows", selectableCount);
                        break;
                    case CommandPaletteFilterType.Folder:
                        if (FilterCountFolder != null) FilterCountFolder.Text = FormatPillCount("Folders", selectableCount);
                        break;
                    case CommandPaletteFilterType.Service:
                        if (FilterCountService != null) FilterCountService.Text = FormatPillCount("Services", selectableCount);
                        break;
                    case CommandPaletteFilterType.Clipboard:
                        if (FilterCountClipboard != null) FilterCountClipboard.Text = FormatPillCount("Clipboard", selectableCount);
                        break;
                }
            }

            bool hasSelectable = vms.Any(x => x.IsSelectable);
            if (!hasSelectable)
            {
                EmptyStateCard.Visibility = Visibility.Visible;
                if (_activeFilter == CommandPaletteFilterType.Clipboard)
                {
                    EmptyStateIconText.Text = "📋";
                    EmptyStateTitleText.Text = string.IsNullOrWhiteSpace(effectiveQuery)
                        ? "Clipboard history is empty"
                        : $"No clips matching \"{effectiveQuery}\"";
                    EmptyStatePromptText.Text = string.IsNullOrWhiteSpace(effectiveQuery)
                        ? "Copied text, images, and file lists will appear here automatically."
                        : "Try a different search term or clear the filter.";
                    CreateActionEmptyBtn.Visibility = Visibility.Collapsed;
                }
                else if (_currentScopeFolderId.HasValue)
                {
                    CreateActionEmptyBtn.Visibility = Visibility.Visible;
                    if (string.IsNullOrWhiteSpace(effectiveQuery))
                    {
                        EmptyStateIconText.Text = "📁";
                        EmptyStateTitleText.Text = $"\"{_currentScopeFolderName}\" is empty";
                        EmptyStatePromptText.Text = "There are no actions in this folder yet. Press Backspace or Esc to return.";
                        CreateActionEmptyBtnText.Text = $"➕ Create Action in {_currentScopeFolderName}";
                    }
                    else
                    {
                        EmptyStateIconText.Text = "🔍";
                        EmptyStateTitleText.Text = $"No actions matching \"{effectiveQuery}\" in {_currentScopeFolderName}";
                        EmptyStatePromptText.Text = $"Press Enter to create a new action for \"{effectiveQuery}\" in this folder";
                        CreateActionEmptyBtnText.Text = $"➕ Create Action in {_currentScopeFolderName}";
                    }
                }
                else
                {
                    CreateActionEmptyBtn.Visibility = Visibility.Visible;
                    EmptyStateIconText.Text = "🔍";
                    EmptyStateTitleText.Text = "No matching actions found.";
                    EmptyStatePromptText.Text = !string.IsNullOrWhiteSpace(effectiveQuery)
                        ? $"Press Enter to create a new action for \"{effectiveQuery}\""
                        : "No actions found in this category.";
                    CreateActionEmptyBtnText.Text = "➕ Create Action";
                }
                ResultsListBox.SelectedItem = null;
            }
            else
            {
                EmptyStateCard.Visibility = Visibility.Collapsed;
                PaletteItemViewModel? targetItem = null;

                if (!string.IsNullOrEmpty(targetServiceName))
                {
                    targetItem = vms.FirstOrDefault(x => x.IsSelectable && (
                        (x.IsServiceItem && x.ServiceItem != null && string.Equals(x.ServiceItem.ServiceName, targetServiceName, StringComparison.OrdinalIgnoreCase)) ||
                        (x.Item?.ActionType == ActionType.Service && (
                            string.Equals(x.Item.Payload?.ServiceName, targetServiceName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(x.Item.Payload?.Command, targetServiceName, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(x.Item.Name, targetServiceName, StringComparison.OrdinalIgnoreCase)
                        ))
                    ));
                }
                else if (targetClipId.HasValue)
                {
                    targetItem = vms.FirstOrDefault(x => x.IsSelectable && x.IsClipboardItem && x.ClipboardItem?.Id == targetClipId.Value);
                }
                else if (targetItemId.HasValue)
                {
                    targetItem = vms.FirstOrDefault(x => x.IsSelectable && x.Item != null && x.Item.Id == targetItemId.Value);
                }

                var selectedItem = targetItem ?? vms.FirstOrDefault(x => x.IsSelectable);
                if (selectedItem != null)
                {
                    ResultsListBox.SelectedItem = selectedItem;
                }
            }
        }

        bool hasSpecificTarget = !string.IsNullOrEmpty(targetServiceName) || targetItemId.HasValue || targetClipId.HasValue;
        if (hasSpecificTarget && ResultsListBox.SelectedItem != null)
        {
            ResultsListBox.ScrollIntoView(ResultsListBox.SelectedItem);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    if (ResultsListBox.SelectedItem != null)
                    {
                        ResultsListBox.ScrollIntoView(ResultsListBox.SelectedItem);
                    }
                }
                catch { }
            }));
        }
        else
        {
            ResetResultsScrollToTop();
        }

        UpdatePreviewAndHints();
    }

    private void ResetResultsScrollToTop()
    {
        try
        {
            var sv = FindVisualChild<ScrollViewer>(ResultsListBox);
            sv?.ScrollToTop();
            if (ResultsListBox.SelectedItem != null)
            {
                ResultsListBox.ScrollIntoView(ResultsListBox.SelectedItem);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
            {
                try
                {
                    var s = FindVisualChild<ScrollViewer>(ResultsListBox);
                    s?.ScrollToTop();
                    if (ResultsListBox.SelectedItem != null)
                    {
                        ResultsListBox.ScrollIntoView(ResultsListBox.SelectedItem);
                    }
                }
                catch { }
            }));
        }
        catch { }
    }

    private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
    {
        if (parent == null) return null;
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed) return typed;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    internal static bool IsBareNumber(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return false;
        string trimmed = query.Trim();

        // Hexadecimal format (e.g. 0x2A)
        if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 2)
        {
            return long.TryParse(trimmed.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);
        }

        // Binary format (e.g. 0b101010)
        if (trimmed.StartsWith("0b", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 2)
        {
            return trimmed.Substring(2).All(c => c == '0' || c == '1');
        }

        // Standard decimal / integer float
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private double _currentAnimatedTargetHeight = 520;

    private void AnimateWindowHeight(double targetHeight)
    {
        if (Math.Abs(_currentAnimatedTargetHeight - targetHeight) < 1) return;
        _currentAnimatedTargetHeight = targetHeight;

        var anim = new DoubleAnimation
        {
            To = targetHeight,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        BeginAnimation(HeightProperty, anim);
    }

    private void CalcGuideTab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tag)
        {
            SelectCalcGuideTab(tag);
        }
    }

    private void SelectCalcGuideTab(string tag)
    {
        _currentGuideTab = tag;
        if (CalcPanelPopular == null || CalcPanelGenerators == null || CalcPanelDate == null || CalcPanelScientific == null ||
            CalcPanelProgrammer == null || CalcPanelUnits == null) return;

        CalcPanelPopular.Visibility = tag == "Popular" ? Visibility.Visible : Visibility.Collapsed;
        CalcPanelGenerators.Visibility = tag == "Generators" ? Visibility.Visible : Visibility.Collapsed;
        CalcPanelDate.Visibility = tag == "Date" ? Visibility.Visible : Visibility.Collapsed;
        CalcPanelScientific.Visibility = tag == "Scientific" ? Visibility.Visible : Visibility.Collapsed;
        CalcPanelProgrammer.Visibility = tag == "Programmer" ? Visibility.Visible : Visibility.Collapsed;
        CalcPanelUnits.Visibility = tag == "Units" ? Visibility.Visible : Visibility.Collapsed;

        UpdateTabButtonStyle(CalcTabPopular, tag == "Popular");
        UpdateTabButtonStyle(CalcTabGenerators, tag == "Generators");
        UpdateTabButtonStyle(CalcTabDate, tag == "Date");
        UpdateTabButtonStyle(CalcTabScientific, tag == "Scientific");
        UpdateTabButtonStyle(CalcTabProgrammer, tag == "Programmer");
        UpdateTabButtonStyle(CalcTabUnits, tag == "Units");
    }

    private void HideAllCalcGuidePanels()
    {
        if (CalcPanelPopular != null) CalcPanelPopular.Visibility = Visibility.Collapsed;
        if (CalcPanelGenerators != null) CalcPanelGenerators.Visibility = Visibility.Collapsed;
        if (CalcPanelDate != null) CalcPanelDate.Visibility = Visibility.Collapsed;
        if (CalcPanelScientific != null) CalcPanelScientific.Visibility = Visibility.Collapsed;
        if (CalcPanelProgrammer != null) CalcPanelProgrammer.Visibility = Visibility.Collapsed;
        if (CalcPanelUnits != null) CalcPanelUnits.Visibility = Visibility.Collapsed;
    }

    private void UpdateTabButtonStyle(Button? btn, bool isSelected)
    {
        if (btn == null) return;

        if (isSelected)
        {
            btn.Background = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            btn.Foreground = Brushes.White;
            btn.BorderBrush = Application.Current?.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
            btn.FontWeight = FontWeights.Bold;
        }
        else
        {
            btn.Background = Brushes.Transparent;
            btn.Foreground = Application.Current?.TryFindResource("TextSecondaryBrush") as Brush ?? Brushes.LightGray;
            btn.BorderBrush = Application.Current?.TryFindResource("BorderSubtleBrush") as Brush ?? Brushes.DarkGray;
            btn.FontWeight = FontWeights.SemiBold;
        }
    }

    private void CalcOperatorButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string op)
        {
            string current = SearchTextBox.Text;
            if (!current.StartsWith("=") && !current.StartsWith("@calc", StringComparison.OrdinalIgnoreCase))
            {
                current = "= " + current.TrimStart();
            }

            int selStart = SearchTextBox.SelectionStart;
            if (selStart < 0 || selStart > current.Length)
            {
                selStart = current.Length;
            }

            if (op.EndsWith("()"))
            {
                string funcName = op[..^1]; // e.g. "sin("
                string newText = current.Insert(selStart, op);
                SearchTextBox.Text = newText;
                SearchTextBox.CaretIndex = selStart + funcName.Length;
            }
            else
            {
                string toInsert = op.StartsWith("to ") || op.StartsWith("in ") ? " " + op + " " : (op.EndsWith(" ") ? op : op + " ");
                string newText = current.Insert(selStart, toInsert);
                SearchTextBox.Text = newText;
                SearchTextBox.CaretIndex = selStart + toInsert.Length;
            }
            SearchTextBox.Focus();
        }
    }

    private void CalcExamplePill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string query)
        {
            SearchTextBox.Text = query;
            SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
            SearchTextBox.Focus();
        }
    }

    private void PasteActiveCalcResult()
    {
        if (_activeCalcResult == null) return;
        var calcItem = new TriggerItem
        {
            Id = Guid.NewGuid(),
            Name = $"{_activeCalcResult.FormattedResult}  ({_activeCalcResult.Expression})",
            Description = _activeCalcResult.Description,
            ActionType = ActionType.Snippet,
            Payload = new ActionPayload
            {
                SnippetTemplate = _activeCalcResult.FormattedResult
            },
            IsEnabled = true
        };
        SafeClose();
        _ = _executor.ExecuteAsync(calcItem, ExecutionOverride.Standard, _targetHwnd);
    }

    private void CalcResultPasteBtn_Click(object sender, RoutedEventArgs e)
    {
        PasteActiveCalcResult();
    }

    private void CalcResultCopyValueBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcResult != null)
        {
            Clipboard.SetText(_activeCalcResult.FormattedResult);
            ShowInlineFeedback($"Copied answer ({_activeCalcResult.FormattedResult})! 📋");
        }
    }

    private void CalcResultCopyFullBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcResult != null)
        {
            string expr = _activeCalcResult.Expression.TrimStart('=', ' ').Trim();
            string full = $"{expr} = {_activeCalcResult.FormattedResult}";
            Clipboard.SetText(full);
            ShowInlineFeedback($"Copied: {full} 📋");
        }
    }

    private void CalcResultChainBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcResult != null && SearchTextBox != null)
        {
            SearchTextBox.Text = $"= {_activeCalcResult.FormattedResult} ";
            SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
            SearchTextBox.Focus();
        }
    }

    private void CalcResultMoreUnitsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null)
        {
            OpenCalculatorUnitsOverlay(_activeCalcVm);
        }
        else if (_activeCalcResult != null)
        {
            var calcItem = new TriggerItem
            {
                Id = Guid.NewGuid(),
                Name = $"{_activeCalcResult.FormattedResult}  ({_activeCalcResult.Expression})",
                Description = _activeCalcResult.Description,
                ActionType = ActionType.Snippet,
                Payload = new ActionPayload { SnippetTemplate = _activeCalcResult.FormattedResult },
                IsEnabled = true
            };
            var vm = new PaletteItemViewModel(calcItem, null)
            {
                IsCalculatorResult = true,
                CalcResult = _activeCalcResult
            };
            OpenCalculatorUnitsOverlay(vm);
        }
    }

    private void TriggerBackgroundServicePreload(int dedicatedServiceCount)
    {
        if (_isLoadingServices || _serviceManager == null) return;
        _isLoadingServices = true;

        _ = Task.Run(() =>
        {
            try
            {
                return _serviceManager.GetServices();
            }
            catch
            {
                return Array.Empty<WindowsServiceItem>();
            }
        }).ContinueWith(t =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _isLoadingServices = false;
                _cachedServices = t.Result;
                if (FilterCountService != null)
                {
                    int totalServices = _cachedServices.Count + dedicatedServiceCount;
                    FilterCountService.Text = FormatPillCount("Services", totalServices);
                }

                if (_activeFilter == CommandPaletteFilterType.Service ||
                    (_includeServicesInAll && !string.IsNullOrWhiteSpace(SearchTextBox.Text)))
                {
                    FilterResults(preserveSelection: true);
                }
            });
        }, TaskScheduler.Default);
    }

    internal static string FormatPillCount(string label, int count)
    {
        string countStr = count >= 1000 ? "999+" : count.ToString();
        return $"{label} ({countStr})";
    }

    private void UpdatePillCounts(IEnumerable<TriggerItem> scopeItems)
    {
        var list = scopeItems.ToList();
        int allCount = list.Count(x => !IsVirtualSystemActionId(x.Id));
        int appCount = list.Count(x => x.ActionType == ActionType.Shell && !IsVirtualSystemActionId(x.Id));
        int snipCount = list.Count(x => x.ActionType == ActionType.Snippet);
        int wfCount = list.Count(x => x.ActionType == ActionType.Workflow);
        int folderCount = list.Count(x => x.ActionType == ActionType.Folder);
        int dedicatedServiceCount = list.Count(x => x.ActionType == ActionType.Service);

        FilterCountAll.Text = FormatPillCount("All", allCount);
        FilterCountApp.Text = FormatPillCount("Apps", appCount);
        FilterCountSnippet.Text = FormatPillCount("Snippets", snipCount);
        FilterCountWorkflow.Text = FormatPillCount("Workflows", wfCount);
        FilterCountFolder.Text = FormatPillCount("Folders", folderCount);
        if (FilterCountService != null)
        {
            if (_cachedServices == null && _serviceManager != null)
            {
                _serviceManager.TryGetCachedServices(out _cachedServices);
            }

            if (_cachedServices != null)
            {
                int totalServices = _cachedServices.Count + dedicatedServiceCount;
                FilterCountService.Text = FormatPillCount("Services", totalServices);
            }
            else
            {
                FilterCountService.Text = dedicatedServiceCount > 0
                    ? FormatPillCount("Services", dedicatedServiceCount)
                    : "Services";
                TriggerBackgroundServicePreload(dedicatedServiceCount);
            }
        }
        if (FilterCountClipboard != null)
        {
            int clipCount = _clipboardService?.GetHistory()?.Count ?? 0;
            FilterCountClipboard.Text = FormatPillCount("Clipboard", clipCount);
        }

        UpdateFilterPillScrollButtons();
    }

    private void FilterPillsScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FilterPillsScrollViewer != null && e.Delta != 0)
        {
            FilterPillsScrollViewer.ScrollToHorizontalOffset(FilterPillsScrollViewer.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private void FilterPillsScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateFilterPillScrollButtons();
    }

    internal void UpdateFilterPillScrollButtons()
    {
        if (FilterPillsScrollViewer == null) return;

        if (FilterPillScrollLeftBtn != null)
        {
            FilterPillScrollLeftBtn.Visibility = FilterPillsScrollViewer.HorizontalOffset > 1
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        if (FilterPillScrollRightBtn != null)
        {
            FilterPillScrollRightBtn.Visibility = (FilterPillsScrollViewer.ScrollableWidth - FilterPillsScrollViewer.HorizontalOffset) > 1
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
    }

    private void FilterPillScrollLeftBtn_Click(object sender, RoutedEventArgs e)
    {
        if (FilterPillsScrollViewer == null) return;
        FilterPillsScrollViewer.ScrollToHorizontalOffset(Math.Max(0, FilterPillsScrollViewer.HorizontalOffset - 120));
    }

    private void FilterPillScrollRightBtn_Click(object sender, RoutedEventArgs e)
    {
        if (FilterPillsScrollViewer == null) return;
        FilterPillsScrollViewer.ScrollToHorizontalOffset(Math.Min(FilterPillsScrollViewer.ScrollableWidth, FilterPillsScrollViewer.HorizontalOffset + 120));
    }

    public void SwitchToFilter(CommandPaletteFilterType filter)
    {
        if (PrefixAutoCompletePopup != null)
        {
            PrefixAutoCompletePopup.IsOpen = false;
        }
        if (CheatSheetOverlay != null && CheatSheetOverlay.Visibility == Visibility.Visible)
        {
            CheatSheetOverlay.Visibility = Visibility.Collapsed;
        }
        if (CalculatorUnitsOverlay != null && CalculatorUnitsOverlay.Visibility == Visibility.Visible)
        {
            CloseCalculatorUnitsOverlay();
        }
        _activeFilter = filter;
        UpdateFilterPillsUi();
        SearchTextBox.Focus();
        FilterResults();
    }

    private void UpdateFilterPillTooltips()
    {
        var settings = (Application.Current as App)?.CachedSettings;

        static string BuildTip(string title, string inPaletteHint, ShortcutBinding? globalHotkey)
        {
            if (globalHotkey != null && !string.IsNullOrWhiteSpace(globalHotkey.DisplayText))
            {
                return $"{title} ({inPaletteHint}, Global: {globalHotkey.DisplayText})";
            }
            return $"{title} ({inPaletteHint})";
        }

        if (FilterPillAll != null)
            FilterPillAll.ToolTip = BuildTip("All Actions", "Ctrl+1", settings?.CommandPaletteHotkey);

        if (FilterPillApp != null)
            FilterPillApp.ToolTip = BuildTip("Apps & Commands", "Ctrl+2", settings?.CommandPaletteAppHotkey);

        if (FilterPillSnippet != null)
            FilterPillSnippet.ToolTip = BuildTip("Snippets & Templates", "Ctrl+3", settings?.CommandPaletteSnippetHotkey);

        if (FilterPillWorkflow != null)
            FilterPillWorkflow.ToolTip = BuildTip("Workflows", "Ctrl+4", settings?.CommandPaletteWorkflowHotkey);

        if (FilterPillFolder != null)
            FilterPillFolder.ToolTip = BuildTip("Folders", "Ctrl+5", settings?.CommandPaletteFolderHotkey);

        if (FilterPillService != null)
            FilterPillService.ToolTip = BuildTip("Windows Services", "Ctrl+6", settings?.CommandPaletteServiceHotkey);

        if (FilterPillClipboard != null)
            FilterPillClipboard.ToolTip = BuildTip("Clipboard History", "Ctrl+7", settings?.ClipboardHotkey);
    }

    private static bool MatchesBinding(KeyEventArgs e, ShortcutBinding? binding)
    {
        if (binding == null || binding.VirtualKey == 0) return false;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return false;

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk != binding.VirtualKey) return false;

        var modifiers = TriggerPoint.Core.Models.ModifierKeys.None;
        if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
            modifiers |= TriggerPoint.Core.Models.ModifierKeys.Control;
        if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
            modifiers |= TriggerPoint.Core.Models.ModifierKeys.Alt;
        if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
            modifiers |= TriggerPoint.Core.Models.ModifierKeys.Shift;
        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
            modifiers |= TriggerPoint.Core.Models.ModifierKeys.Windows;

        return modifiers == binding.Modifiers;
    }

    private void UpdateFilterPillsUi()
    {
        FilterPillAll.Tag = _activeFilter == CommandPaletteFilterType.All ? "Selected" : "";
        FilterPillApp.Tag = _activeFilter == CommandPaletteFilterType.App ? "Selected" : "";
        FilterPillSnippet.Tag = _activeFilter == CommandPaletteFilterType.Snippet ? "Selected" : "";
        FilterPillWorkflow.Tag = _activeFilter == CommandPaletteFilterType.Workflow ? "Selected" : "";
        FilterPillFolder.Tag = _activeFilter == CommandPaletteFilterType.Folder ? "Selected" : "";
        if (FilterPillService != null)
        {
            FilterPillService.Tag = _activeFilter == CommandPaletteFilterType.Service ? "Selected" : "";
        }
        if (FilterPillClipboard != null)
        {
            FilterPillClipboard.Tag = _activeFilter == CommandPaletteFilterType.Clipboard ? "Selected" : "";
        }

        UpdateFilterPillTooltips();

        Button? activePill = _activeFilter switch
        {
            CommandPaletteFilterType.App => FilterPillApp,
            CommandPaletteFilterType.Snippet => FilterPillSnippet,
            CommandPaletteFilterType.Workflow => FilterPillWorkflow,
            CommandPaletteFilterType.Folder => FilterPillFolder,
            CommandPaletteFilterType.Service => FilterPillService,
            CommandPaletteFilterType.Clipboard => FilterPillClipboard,
            _ => FilterPillAll
        };
        activePill?.BringIntoView();
        UpdateFilterPillScrollButtons();
    }

    private void FilterPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender == FilterPillApp)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.App ? CommandPaletteFilterType.All : CommandPaletteFilterType.App;
        }
        else if (sender == FilterPillSnippet)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.Snippet ? CommandPaletteFilterType.All : CommandPaletteFilterType.Snippet;
        }
        else if (sender == FilterPillWorkflow)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.Workflow ? CommandPaletteFilterType.All : CommandPaletteFilterType.Workflow;
        }
        else if (sender == FilterPillFolder)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.Folder ? CommandPaletteFilterType.All : CommandPaletteFilterType.Folder;
        }
        else if (sender == FilterPillService)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.Service ? CommandPaletteFilterType.All : CommandPaletteFilterType.Service;
        }
        else if (sender == FilterPillClipboard)
        {
            _activeFilter = _activeFilter == CommandPaletteFilterType.Clipboard ? CommandPaletteFilterType.All : CommandPaletteFilterType.Clipboard;
        }
        else
        {
            _activeFilter = CommandPaletteFilterType.All;
        }

        SearchTextBox.Focus();
        FilterResults();
    }

    private void ResultsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdatePreviewAndHints();
    }

    private void UpdatePreviewAndHints()
    {
        string rawQuery = SearchTextBox?.Text?.Trim() ?? string.Empty;
        bool hasExplicitPrefix = rawQuery.StartsWith("=") || rawQuery.StartsWith("@calc", StringComparison.OrdinalIgnoreCase);
        bool isCalcMode = hasExplicitPrefix || _isCalcPromoted;

        if (isCalcMode)
        {
            UpdatePreviewStrip(null);
            if (_activeCalcResult != null)
            {
                PreviewDetailText.Text = !string.IsNullOrWhiteSpace(_activeCalcResult.Description)
                    ? $"Calculator • {_activeCalcResult.Expression} = {_activeCalcResult.FormattedResult} • {_activeCalcResult.Description}"
                    : $"Calculator • {_activeCalcResult.Expression} = {_activeCalcResult.FormattedResult}";
                PreviewDetailText.ToolTip = PreviewDetailText.Text;
                if (IsGeneratorResult(_activeCalcResult))
                {
                    FooterHintsText.Text = $"Shift+Enter Paste Answer   •   Ctrl+C Copy   •   Tab / F5 Regenerate 🔄   •   Alt+U Candidates ▾";
                }
                else
                {
                    FooterHintsText.Text = $"Shift+Enter Paste Answer   •   Ctrl+C Copy Answer ({_activeCalcResult.FormattedResult})   •   Ctrl+Shift+C Copy Question & Answer   •   Alt+U Units   •   Tab Chain";
                }
            }
            else
            {
                PreviewDetailText.Text = "Calculator Mode • Active";
                PreviewDetailText.ToolTip = null;
                FooterHintsText.Text = "Click keypad to insert operators   •   Esc Exit Calculator";
            }
            return;
        }

        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.IsSelectable)
        {
            UpdatePreviewStrip(vm);

            // Contextual footer hints
            if (vm.IsClipboardItem && vm.ClipboardItem != null)
            {
                string favAction = vm.ClipboardItem.IsPinned ? "Unfavorite" : "Favorite";
                if (vm.ClipboardItem.Type == ClipboardItemType.FileList)
                {
                    FooterHintsText.Text = $"Enter Paste   •   Shift+Enter Reveal in Explorer   •   Ctrl+F {favAction}   •   Del Remove";
                }
                else if (vm.ClipboardItem.Type == ClipboardItemType.Image)
                {
                    FooterHintsText.Text = $"Enter Paste   •   Space QuickLook   •   Ctrl+F {favAction}   •   Del Remove";
                }
                else
                {
                    FooterHintsText.Text = $"Enter Paste   •   Shift+Enter Paste Plain Text   •   Ctrl+F {favAction}   •   Del Remove";
                }
            }
            else if (vm.IsServiceItem && vm.ServiceItem != null)
            {
                string favAction = vm.ServiceItem.IsFavorite ? "Unfavorite" : "Favorite";
                FooterHintsText.Text = $"↵ Toggle   •   Ctrl+F {favAction}   •   Ctrl+S Start   •   Ctrl+T Stop   •   Ctrl+R Restart   •   Alt+Enter Properties";
            }
            else if (vm.IsCalculatorResult)
            {
                string ans = vm.CalcResult?.FormattedResult ?? string.Empty;
                FooterHintsText.Text = string.IsNullOrEmpty(ans)
                    ? "Enter Open Calculator View & Copy   •   Shift+Enter Paste Answer   •   Ctrl+C Copy Answer   •   Tab Chain"
                    : $"Enter Open Calculator View & Copy ({ans})   •   Shift+Enter Paste Answer   •   Ctrl+C Copy Answer   •   Tab Chain";
            }
            else if (vm.Item.ActionType == ActionType.Snippet)
            {
                FooterHintsText.Text = "Enter Paste   •   Ctrl+C Copy Snippet   •   Alt+Enter Edit in Action Manager";
            }
            else if (vm.Item.ActionType == ActionType.Shell)
            {
                if (vm.IsSystemAction)
                {
                    FooterHintsText.Text = "Enter Open   •   Ctrl+M Action Manager   •   Ctrl+, Settings";
                }
                else
                {
                    var shortcuts = ActionShortcutRelevanceHelper.GetContextualShortcuts(vm.Item);
                    var hints = new List<string> { $"Enter {shortcuts.PrimaryActionVerb}" };

                    if (shortcuts.CanRunAsAdmin)
                    {
                        hints.Add("Ctrl+Enter Run as Admin");
                    }

                    if (shortcuts.CanRevealInExplorer)
                    {
                        hints.Add("Shift+Enter Reveal in Explorer");
                    }

                    if (!string.IsNullOrEmpty(shortcuts.CopyLabel))
                    {
                        hints.Add($"Ctrl+C {shortcuts.CopyLabel}");
                    }

                    hints.Add("Alt+Enter Edit in Action Manager");
                    FooterHintsText.Text = string.Join("   •   ", hints);
                }
            }
            else if (vm.Item.ActionType == ActionType.Workflow)
            {
                var shortcuts = ActionShortcutRelevanceHelper.GetContextualShortcuts(vm.Item);
                var hints = new List<string> { $"Enter {shortcuts.PrimaryActionVerb}" };

                if (shortcuts.CanRunAsAdmin)
                {
                    hints.Add("Ctrl+Enter Run as Admin");
                }

                if (!string.IsNullOrEmpty(shortcuts.CopyLabel))
                {
                    hints.Add($"Ctrl+C {shortcuts.CopyLabel}");
                }

                hints.Add("Alt+Enter Edit in Action Manager");
                FooterHintsText.Text = string.Join("   •   ", hints);
            }
            else if (vm.Item.ActionType == ActionType.Folder)
            {
                int count = ResolveFolderActions(vm.Item, _allItems, includeSubfolders: true).Count;
                FooterHintsText.Text = count > 0
                    ? $"Enter Drill into folder   •   Ctrl+Enter Run all ({count})   •   Shift+Enter Cursor menu   •   Alt+Enter Action Manager"
                    : "Enter Drill into folder   •   Shift+Enter Cursor menu   •   Alt+Enter Action Manager";
            }
            else if (vm.Item.ActionType == ActionType.Service)
            {
                FooterHintsText.Text = "Enter Execute   •   Ctrl+S Start   •   Ctrl+T Stop   •   Ctrl+R Restart   •   Alt+Enter Action Manager";
            }
        }
        else
        {
            UpdatePreviewStrip(null);
            FooterHintsText.Text = "Enter Run   •   Ctrl+Enter Run as Admin   •   Alt+Enter Edit in Action Manager";
        }
    }

    private enum PreviewStripMode { Standard, File, Image, RichText, Service }

    private void SetPreviewMode(PreviewStripMode mode)
    {
        if (StandardPreviewGrid == null) return;
        StandardPreviewGrid.Visibility = mode == PreviewStripMode.Standard ? Visibility.Visible : Visibility.Collapsed;
        FilePreviewGrid.Visibility = mode == PreviewStripMode.File ? Visibility.Visible : Visibility.Collapsed;
        ImagePreviewGrid.Visibility = mode == PreviewStripMode.Image ? Visibility.Visible : Visibility.Collapsed;
        RichTextPreviewGrid.Visibility = mode == PreviewStripMode.RichText ? Visibility.Visible : Visibility.Collapsed;
        if (ServicePreviewGrid != null)
        {
            ServicePreviewGrid.Visibility = mode == PreviewStripMode.Service ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void UpdatePreviewStrip(PaletteItemViewModel? vm)
    {
        if (vm == null || !vm.IsSelectable)
        {
            _activeServicePreviewItem = null;
            SetPreviewMode(PreviewStripMode.Standard);
            if (PreviewDetailText != null)
            {
                PreviewDetailText.Text = "Select an action to view details";
                PreviewDetailText.ToolTip = null;
            }
            return;
        }

        if (vm.IsClipboardItem && vm.ClipboardItem != null)
        {
            _activeServicePreviewItem = null;
            if (vm.ClipboardItem.Type == ClipboardItemType.FileList)
            {
                SetPreviewMode(PreviewStripMode.File);
                if (FilePreviewCountText != null)
                {
                    FilePreviewCountText.Text = vm.ClipboardItem.FilesSummaryText;
                }
                if (FilePreviewPathText != null)
                {
                    string primaryPath = vm.ClipboardItem.PrimaryDirectoryPath ?? (vm.ClipboardItem.FilePaths != null ? string.Join(", ", vm.ClipboardItem.FilePaths) : string.Empty);
                    FilePreviewPathText.Text = primaryPath;
                    FilePreviewPathText.ToolTip = vm.ClipboardItem.FilePaths != null ? string.Join(Environment.NewLine, vm.ClipboardItem.FilePaths) : primaryPath;
                }
                return;
            }

            if (vm.ClipboardItem.Type == ClipboardItemType.Image)
            {
                SetPreviewMode(PreviewStripMode.Image);
                if (ImagePreviewThumbnail != null)
                {
                    ImagePreviewThumbnail.Source = vm.ClipboardThumbnailSource;
                }
                if (ImagePreviewMetaText != null)
                {
                    ImagePreviewMetaText.Text = $"{vm.ClipboardItem.ImageWidth}×{vm.ClipboardItem.ImageHeight} • {vm.ClipboardItem.FormattedSize}";
                }
                return;
            }

            if (vm.ClipboardItem.Type == ClipboardItemType.RichText && !string.IsNullOrWhiteSpace(vm.ClipboardItem.RichText))
            {
                SetPreviewMode(PreviewStripMode.RichText);
                LoadRtfPreview(vm.ClipboardItem.RichText, vm.ClipboardItem.PlainText);
                return;
            }
        }

        // Service Actions Preview Strip
        if ((vm.IsServiceItem && vm.ServiceItem != null) || (vm.Item?.ActionType == ActionType.Service))
        {
            var svc = vm.ServiceItem ?? GetSelectedServiceItem();
            if (svc != null)
            {
                _activeServicePreviewItem = svc;
                SetPreviewMode(PreviewStripMode.Service);
                if (ServicePreviewNameText != null)
                {
                    ServicePreviewNameText.Text = svc.DisplayName;
                    ServicePreviewNameText.ToolTip = svc.DisplayName;
                }
                if (ServicePreviewKeyText != null)
                {
                    ServicePreviewKeyText.Text = svc.ServiceName;
                    ServicePreviewKeyText.ToolTip = $"Service Key: {svc.ServiceName}";
                }
                if (ServicePreviewStartupText != null)
                {
                    ServicePreviewStartupText.Text = svc.StartType;
                }
                if (ServicePreviewPortsSep != null && ServicePreviewPortsText != null)
                {
                    if (svc.HasListeningPorts)
                    {
                        ServicePreviewPortsText.Text = $"🔌 {svc.PortsCompactText}";
                        ServicePreviewPortsText.ToolTip = $"Listening TCP ports: {svc.PortsDetailText}";
                        ServicePreviewPortsSep.Visibility = Visibility.Visible;
                        ServicePreviewPortsText.Visibility = Visibility.Visible;
                    }
                    else
                    {
                        ServicePreviewPortsSep.Visibility = Visibility.Collapsed;
                        ServicePreviewPortsText.Visibility = Visibility.Collapsed;
                    }
                }
                UpdateServicePreviewStrip(svc);
                return;
            }
        }

        _activeServicePreviewItem = null;
        SetPreviewMode(PreviewStripMode.Standard);
        if (PreviewDetailText != null)
        {
            string currentQuery = GetEffectiveSearchQuery();
            if (vm.IsClipboardItem && vm.ClipboardItem != null && vm.HasContextExcerpt && !string.IsNullOrEmpty(vm.ContextExcerpt))
            {
                var segments = vm.SecondaryDetailSegments;
                if (segments != null && segments.Count > 0)
                {
                    TextBlockInlines.SetSegments(PreviewDetailText, segments);
                }
                else
                {
                    TextBlockInlines.SetSegments(PreviewDetailText, null);
                    PreviewDetailText.Text = vm.ContextExcerpt;
                }
                PreviewDetailText.ToolTip = !string.IsNullOrWhiteSpace(vm.DetailPreviewText) ? vm.DetailPreviewText : null;
            }
            else if (!string.IsNullOrWhiteSpace(currentQuery))
            {
                var pIndices = GetMatchedIndicesForPreview(vm.DetailPreviewText, currentQuery);
                if (pIndices != null && pIndices.Count > 0)
                {
                    string previewToDisplay = vm.DetailPreviewText;
                    IReadOnlyList<int> indicesToHighlight = pIndices;

                    if (pIndices[0] > 60)
                    {
                        var (excerpt, relIndices) = SearchQueryParser.ExtractContextExcerpt(
                            vm.DetailPreviewText,
                            pIndices,
                            maxCharsBefore: 30,
                            maxCharsAfter: 60);
                        previewToDisplay = excerpt;
                        indicesToHighlight = relIndices;
                    }

                    var segments = PaletteItemViewModel.BuildHighlightedSegments(previewToDisplay, indicesToHighlight);
                    TextBlockInlines.SetSegments(PreviewDetailText, segments);
                }
                else
                {
                    TextBlockInlines.SetSegments(PreviewDetailText, null);
                    PreviewDetailText.Text = vm.DetailPreviewText;
                }
                PreviewDetailText.ToolTip = !string.IsNullOrWhiteSpace(vm.DetailPreviewText) ? vm.DetailPreviewText : null;
            }
            else
            {
                TextBlockInlines.SetSegments(PreviewDetailText, null);
                PreviewDetailText.Text = vm.DetailPreviewText;
                PreviewDetailText.ToolTip = !string.IsNullOrWhiteSpace(vm.DetailPreviewText) ? vm.DetailPreviewText : null;
            }
        }
    }

    private string GetEffectiveSearchQuery()
    {
        var raw = SearchTextBox?.Text?.Trim() ?? string.Empty;
        if (raw.StartsWith('@'))
        {
            int spaceIdx = raw.IndexOf(' ');
            return spaceIdx >= 0 ? raw.Substring(spaceIdx).Trim() : string.Empty;
        }
        if (raw.StartsWith('='))
        {
            return raw.Substring(1).Trim();
        }
        return raw;
    }

    private static IReadOnlyList<int>? GetMatchedIndicesForPreview(string text, string pattern)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(pattern)) return null;
        var query = SearchQueryParser.Parse(pattern);
        var match = query.Match(text);
        return match?.MatchedIndices;
    }

    private void LoadRtfPreview(string rtfText, string? fallbackPlainText)
    {
        if (RichTextPreviewBox == null) return;
        try
        {
            using var ms = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(rtfText));
            var range = new TextRange(RichTextPreviewBox.Document.ContentStart, RichTextPreviewBox.Document.ContentEnd);
            range.Load(ms, DataFormats.Rtf);
            SanitizeFlowDocumentColors(RichTextPreviewBox.Document);
            string currentQuery = GetEffectiveSearchQuery();
            if (!string.IsNullOrWhiteSpace(currentQuery))
            {
                HighlightFlowDocumentText(RichTextPreviewBox.Document, currentQuery);
            }
        }
        catch
        {
            RichTextPreviewBox.Document.Blocks.Clear();
            if (!string.IsNullOrEmpty(fallbackPlainText))
            {
                RichTextPreviewBox.Document.Blocks.Add(new Paragraph(new Run(fallbackPlainText)));
            }
        }
    }

    private void HighlightFlowDocumentText(FlowDocument doc, string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return;
        var q = SearchQueryParser.Parse(query);
        var searchTokens = q.Clauses.SelectMany(c => c.PositiveTokens).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)).ToList();
        if (searchTokens.Count == 0) return;

        var accentBrush = Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue;
        TextPointer position = doc.ContentStart;
        while (position != null && position.CompareTo(doc.ContentEnd) < 0)
        {
            if (position.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                string textRun = position.GetTextInRun(LogicalDirection.Forward);
                foreach (var token in searchTokens)
                {
                    int indexInRun = textRun.IndexOf(token, StringComparison.OrdinalIgnoreCase);
                    if (indexInRun >= 0)
                    {
                        TextPointer start = position.GetPositionAtOffset(indexInRun);
                        if (start != null)
                        {
                            TextPointer end = start.GetPositionAtOffset(token.Length);
                            if (end != null)
                            {
                                var range = new TextRange(start, end);
                                range.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Bold);
                                range.ApplyPropertyValue(TextElement.ForegroundProperty, accentBrush);
                            }
                        }
                    }
                }
            }
            position = position.GetNextContextPosition(LogicalDirection.Forward);
        }
    }

    private void SanitizeFlowDocumentColors(FlowDocument doc)
    {
        bool isDark = ThemeManager.CurrentTheme == AppTheme.Dark;
        if (!isDark) return;

        var darkForeground = (Brush)FindResource("TextPrimaryBrush");
        foreach (var block in doc.Blocks)
        {
            if (block is Paragraph p)
            {
                foreach (var inline in p.Inlines)
                {
                    if (inline.Foreground is SolidColorBrush scb && scb.Color.R < 60 && scb.Color.G < 60 && scb.Color.B < 60)
                    {
                        inline.Foreground = darkForeground;
                    }
                }
            }
        }
    }

    private void RevealInExplorerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.ClipboardItem != null)
        {
            RevealClipboardItem(vm.ClipboardItem);
        }
    }

    private void QuickLookRevealBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.ClipboardItem != null)
        {
            RevealClipboardItem(vm.ClipboardItem);
        }
    }

    private void RevealClipboardItem(ClipboardHistoryItem item)
    {
        try
        {
            string? targetPath = null;
            if (item.Type == ClipboardItemType.FileList && item.FilePaths != null && item.FilePaths.Count > 0)
            {
                targetPath = item.FilePaths.FirstOrDefault(f => System.IO.File.Exists(f) || System.IO.Directory.Exists(f));
            }
            else if (item.Type == ClipboardItemType.Image && !string.IsNullOrWhiteSpace(item.ImagePath) && System.IO.File.Exists(item.ImagePath))
            {
                targetPath = item.ImagePath;
            }

            if (!string.IsNullOrWhiteSpace(targetPath))
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{targetPath}\"",
                    UseShellExecute = true
                });
                ShowInlineFeedback("Revealed in File Explorer 📁");
            }
            else if (item.Type == ClipboardItemType.FileList)
            {
                string? dir = item.PrimaryDirectoryPath;
                if (!string.IsNullOrWhiteSpace(dir) && System.IO.Directory.Exists(dir))
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"\"{dir}\"",
                        UseShellExecute = true
                    });
                    ShowInlineFeedback("Revealed in File Explorer 📁");
                }
            }
        }
        catch (Exception ex)
        {
            ShowInlineFeedback($"Could not reveal file: {ex.Message}");
        }
    }

    private void CopyFilePathBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.ClipboardItem != null && vm.ClipboardItem.Type == ClipboardItemType.FileList)
        {
            var files = vm.ClipboardItem.FilePaths;
            if (files != null && files.Count > 0)
            {
                Clipboard.SetText(string.Join(Environment.NewLine, files));
                ShowInlineFeedback($"Copied {files.Count} file path(s) to clipboard 📋");
            }
        }
    }

    private void CopyImageBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.ClipboardItem != null && vm.ClipboardItem.Type == ClipboardItemType.Image)
        {
            if (!string.IsNullOrEmpty(vm.ClipboardItem.ImagePath) && File.Exists(vm.ClipboardItem.ImagePath))
            {
                try
                {
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri(vm.ClipboardItem.ImagePath);
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.EndInit();
                    bi.Freeze();
                    Clipboard.SetImage(bi);
                    ShowInlineFeedback("Image copied to clipboard 📋");
                }
                catch (Exception ex)
                {
                    ShowInlineFeedback($"Failed to copy image: {ex.Message}");
                }
            }
        }
    }

    private void EnlargeImageBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenImageQuickLook();
    }

    private void OpenImageQuickLook()
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm && vm.ClipboardItem != null && vm.ClipboardItem.Type == ClipboardItemType.Image)
        {
            if (!string.IsNullOrEmpty(vm.ClipboardItem.ImagePath) && File.Exists(vm.ClipboardItem.ImagePath))
            {
                try
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(vm.ClipboardItem.ImagePath);
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.Freeze();

                    QuickLookImage.Source = bitmap;
                    QuickLookTitleText.Text = $"{vm.ClipboardItem.DisplayTitle} ({vm.ClipboardItem.ImageWidth}×{vm.ClipboardItem.ImageHeight}, {vm.ClipboardItem.FormattedSize})";

                    QuickLookRevealBtn.Visibility = Visibility.Visible;
                    ImageQuickLookOverlay.Visibility = Visibility.Visible;
                }
                catch (Exception ex)
                {
                    ShowInlineFeedback($"Could not preview image: {ex.Message}");
                }
            }
        }
    }

    private void CloseQuickLookBtn_Click(object sender, RoutedEventArgs e)
    {
        ImageQuickLookOverlay.Visibility = Visibility.Collapsed;
        QuickLookImage.Source = null;
    }

    private void Window_PreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!Keyboard.IsKeyDown(Key.LeftCtrl) && !Keyboard.IsKeyDown(Key.RightCtrl))
        {
            SetFilterPillCtrlHintsVisibility(Visibility.Collapsed);
        }
    }

    internal void SetFilterPillCtrlHintsVisibility(Visibility visibility)
    {
        if (PillShortcutAll != null) PillShortcutAll.Visibility = visibility;
        if (PillShortcutApp != null) PillShortcutApp.Visibility = visibility;
        if (PillShortcutSnippet != null) PillShortcutSnippet.Visibility = visibility;
        if (PillShortcutWorkflow != null) PillShortcutWorkflow.Visibility = visibility;
        if (PillShortcutFolder != null) PillShortcutFolder.Visibility = visibility;
        if (PillShortcutService != null) PillShortcutService.Visibility = visibility;
        if (PillShortcutClipboard != null) PillShortcutClipboard.Visibility = visibility;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl || (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            SetFilterPillCtrlHintsVisibility(Visibility.Visible);
        }

        // Pin Window shortcut (Ctrl+Shift+P)
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.P)
        {
            TogglePin();
            e.Handled = true;
            return;
        }

        // Overlay Escape
        if (CheatSheetOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape || key == Key.F1 || (key == Key.OemQuestion && (Keyboard.Modifiers & ModifierKeys.Shift) == 0))
            {
                CheatSheetOverlay.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
        }

        // Alternative Units Overlay Escape
        if (CalculatorUnitsOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape)
            {
                CloseCalculatorUnitsOverlay();
                e.Handled = true;
                return;
            }
        }

        // Folder Execution Confirmation Overlay Escape / Enter
        if (FolderExecutionConfirmOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape)
            {
                CloseFolderExecutionConfirmOverlay();
                e.Handled = true;
                return;
            }

            if (key == Key.Enter)
            {
                FolderConfirmRunBtn_Click(sender, e);
                e.Handled = true;
                return;
            }
        }

        // Image QuickLook Overlay Escape / Space
        if (ImageQuickLookOverlay.Visibility == Visibility.Visible)
        {
            if (key == Key.Escape || key == Key.Space)
            {
                CloseQuickLookBtn_Click(sender, e);
                e.Handled = true;
                return;
            }
        }

        // Toggle Help Overlay
        if (key == Key.F1 || (key == Key.OemQuestion && (Keyboard.Modifiers & ModifierKeys.Shift) != 0 && SearchTextBox.SelectionLength == 0 && string.IsNullOrWhiteSpace(SearchTextBox.Text)))
        {
            ToggleHelpOverlay();
            e.Handled = true;
            return;
        }

        // QuickLook preview for image clipboard items (Spacebar outside of text input)
        if (key == Key.Space && ImageQuickLookOverlay.Visibility != Visibility.Visible)
        {
            if (ResultsListBox.SelectedItem is PaletteItemViewModel sel && sel.IsClipboardItem && sel.ClipboardItem?.Type == ClipboardItemType.Image)
            {
                if (!SearchTextBox.IsFocused || SearchTextBox.Text.Length == 0)
                {
                    OpenImageQuickLook();
                    e.Handled = true;
                    return;
                }
            }
        }

        // Direct Tab Switch Hotkeys (configured in Application Settings)
        var tabAppSettings = (Application.Current as App)?.CachedSettings;
        if (tabAppSettings != null)
        {
            if (MatchesBinding(e, tabAppSettings.CommandPaletteHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.All);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.CommandPaletteAppHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.App);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.CommandPaletteSnippetHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.Snippet);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.CommandPaletteWorkflowHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.Workflow);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.CommandPaletteFolderHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.Folder);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.CommandPaletteServiceHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.Service);
                e.Handled = true;
                return;
            }
            if (MatchesBinding(e, tabAppSettings.ClipboardHotkey))
            {
                SwitchToFilter(CommandPaletteFilterType.Clipboard);
                e.Handled = true;
                return;
            }
        }

        // Autocomplete Popup Navigation
        if (PrefixAutoCompletePopup.IsOpen)
        {
            if (key == Key.Down)
            {
                int count = PrefixSuggestionsList.Items.Count;
                if (count > 0)
                {
                    int next = (PrefixSuggestionsList.SelectedIndex + 1) % count;
                    PrefixSuggestionsList.SelectedIndex = next;
                    PrefixSuggestionsList.ScrollIntoView(PrefixSuggestionsList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (key == Key.Up)
            {
                int count = PrefixSuggestionsList.Items.Count;
                if (count > 0)
                {
                    int prev = (PrefixSuggestionsList.SelectedIndex - 1 + count) % count;
                    PrefixSuggestionsList.SelectedIndex = prev;
                    PrefixSuggestionsList.ScrollIntoView(PrefixSuggestionsList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (key == Key.Enter || key == Key.Tab)
            {
                if (PrefixSuggestionsList.SelectedItem is PrefixSuggestionItem selectedSuggestion)
                {
                    ApplyPrefixSuggestion(selectedSuggestion);
                }
                else if (PrefixSuggestionsList.Items.Count > 0 && PrefixSuggestionsList.Items[0] is PrefixSuggestionItem firstItem)
                {
                    ApplyPrefixSuggestion(firstItem);
                }
                else
                {
                    PrefixAutoCompletePopup.IsOpen = false;
                }
                e.Handled = true;
                return;
            }

            if (key == Key.Escape)
            {
                PrefixAutoCompletePopup.IsOpen = false;
                e.Handled = true;
                return;
            }
        }

        // Calculator IntelliSense Dock Navigation
        if (CalcIntelliSenseDock != null && CalcIntelliSenseDock.Visibility == Visibility.Visible && !_isCalcIntelliSenseMinimized)
        {
            if (key == Key.Down)
            {
                int count = CalcIntelliSenseList.Items.Count;
                if (count > 0)
                {
                    int next = (CalcIntelliSenseList.SelectedIndex + 1) % count;
                    CalcIntelliSenseList.SelectedIndex = next;
                    CalcIntelliSenseList.ScrollIntoView(CalcIntelliSenseList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (key == Key.Up)
            {
                int count = CalcIntelliSenseList.Items.Count;
                if (count > 0)
                {
                    int prev = (CalcIntelliSenseList.SelectedIndex - 1 + count) % count;
                    CalcIntelliSenseList.SelectedIndex = prev;
                    CalcIntelliSenseList.ScrollIntoView(CalcIntelliSenseList.SelectedItem);
                }
                e.Handled = true;
                return;
            }

            if (key == Key.Tab || key == Key.Enter)
            {
                ApplySelectedIntelliSense();
                e.Handled = true;
                return;
            }

            if (key == Key.Escape)
            {
                _isCalcIntelliSenseUserClosed = true;
                CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
        }

        // Global Navigation Hotkeys
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            if (key == Key.Space)
            {
                string raw = SearchTextBox.Text ?? string.Empty;
                bool isCalcMode = raw.StartsWith("@calc", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("=");
                if (isCalcMode)
                {
                    if (CalcIntelliSenseDock != null && CalcIntelliSenseDock.Visibility == Visibility.Visible)
                    {
                        _isCalcIntelliSenseUserClosed = true;
                        CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
                    }
                    else
                    {
                        _isCalcIntelliSenseUserClosed = false;
                        _isCalcIntelliSenseMinimized = false;
                        UpdateCalcIntelliSense();
                    }
                    e.Handled = true;
                    return;
                }
            }
            if (key == Key.M)
            {
                SafeClose();
                (Application.Current as App)?.ShowSettingsWindow();
                e.Handled = true;
                return;
            }

            if (key == Key.OemComma)
            {
                SafeClose();
                (Application.Current as App)?.ShowApplicationSettingsWindow();
                e.Handled = true;
                return;
            }

            if (key == Key.S)
            {
                var selSvc = GetSelectedServiceItem();
                if (selSvc != null)
                {
                    StartServiceAction(selSvc, runAsAdmin: false);
                    e.Handled = true;
                    return;
                }
                OpenSortMenu();
                e.Handled = true;
                return;
            }

            if (key == Key.T)
            {
                var selSvc = GetSelectedServiceItem();
                if (selSvc != null)
                {
                    StopServiceAction(selSvc, runAsAdmin: false);
                    e.Handled = true;
                    return;
                }
            }

            if (key == Key.R)
            {
                var selSvc = GetSelectedServiceItem();
                if (selSvc != null)
                {
                    RestartServiceAction(selSvc, runAsAdmin: false);
                    e.Handled = true;
                    return;
                }
            }

            if (key == Key.C)
            {
                bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (isShift)
                {
                    if (_activeCalcResult != null)
                    {
                        string expr = _activeCalcResult.Expression.TrimStart('=', ' ').Trim();
                        string full = $"{expr} = {_activeCalcResult.FormattedResult}";
                        Clipboard.SetText(full);
                        ShowInlineFeedback($"Copied: {full} 📋");
                        e.Handled = true;
                        return;
                    }
                    if (ResultsListBox.SelectedItem is PaletteItemViewModel calcVm && calcVm.IsCalculatorResult && calcVm.CalcResult != null)
                    {
                        string expr = calcVm.CalcResult.Expression.TrimStart('=', ' ').Trim();
                        string full = $"{expr} = {calcVm.CalcResult.FormattedResult}";
                        Clipboard.SetText(full);
                        ShowInlineFeedback($"Copied: {full} 📋");
                        e.Handled = true;
                        return;
                    }
                }
                else
                {
                    if (SearchTextBox.SelectedText.Length == 0 && _activeCalcResult != null)
                    {
                        Clipboard.SetText(_activeCalcResult.FormattedResult);
                        ShowInlineFeedback($"Copied answer ({_activeCalcResult.FormattedResult})! 📋");
                        e.Handled = true;
                        return;
                    }
                    else if (ResultsListBox.SelectedItem is PaletteItemViewModel selVm && SearchTextBox.SelectedText.Length == 0)
                    {
                        CopyItemToClipboard(selVm);
                        e.Handled = true;
                        return;
                    }
                }
            }

            if (key == Key.F)
            {
                if (ResultsListBox.SelectedItem is PaletteItemViewModel selVm)
                {
                    if (selVm.IsClipboardItem && selVm.ClipboardItem != null)
                    {
                        ToggleClipboardFavorite(selVm.ClipboardItem);
                        e.Handled = true;
                        return;
                    }
                    if (selVm.IsServiceItem && selVm.ServiceItem != null)
                    {
                        ToggleServiceFavorite(selVm.ServiceItem);
                        e.Handled = true;
                        return;
                    }
                }
            }

            if (key >= Key.D1 && key <= Key.D9)
            {
                bool isClipMode = _activeFilter == CommandPaletteFilterType.Clipboard || (SearchTextBox?.Text?.Trim().StartsWith("@clip", StringComparison.OrdinalIgnoreCase) == true);
                int digit = key - Key.D1 + 1;

                if (isClipMode)
                {
                    var items = ResultsListBox.ItemsSource as IList<PaletteItemViewModel>;
                    var target = items?.FirstOrDefault(x => x.FastSelectionNumber == digit);
                    if (target != null)
                    {
                        ResultsListBox.SelectedItem = target;
                        ExecuteCurrentSelection(DetermineOverride());
                        e.Handled = true;
                        return;
                    }
                }

                if (digit <= 7)
                {
                    SwitchToFilter(key switch
                    {
                        Key.D2 => CommandPaletteFilterType.App,
                        Key.D3 => CommandPaletteFilterType.Snippet,
                        Key.D4 => CommandPaletteFilterType.Workflow,
                        Key.D5 => CommandPaletteFilterType.Folder,
                        Key.D6 => CommandPaletteFilterType.Service,
                        Key.D7 => CommandPaletteFilterType.Clipboard,
                        _ => CommandPaletteFilterType.All
                    });
                    e.Handled = true;
                    return;
                }
            }
        }

        // Fast Selection (Alt+1..9) and Alt+U (Calculator Units)
        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0 && (Keyboard.Modifiers & ModifierKeys.Control) == 0)
        {
            if (key == Key.U)
            {
                if (CalculatorUnitsOverlay.Visibility == Visibility.Visible)
                {
                    CloseCalculatorUnitsOverlay();
                }
                else if (_activeCalcVm != null || _activeCalcResult != null)
                {
                    CalcResultMoreUnitsBtn_Click(sender, e);
                }
                e.Handled = true;
                return;
            }

            int digit = -1;
            if (key >= Key.D1 && key <= Key.D9) digit = key - Key.D1 + 1;
            else if (key >= Key.NumPad1 && key <= Key.NumPad9) digit = key - Key.NumPad1 + 1;

            if (digit >= 1 && digit <= 9)
            {
                var items = ResultsListBox.ItemsSource as IList<PaletteItemViewModel>;
                var target = items?.FirstOrDefault(x => x.FastSelectionNumber == digit);
                if (target != null)
                {
                    ResultsListBox.SelectedItem = target;
                    ExecuteCurrentSelection(DetermineOverride());
                    e.Handled = true;
                    return;
                }
            }
        }

        if (key == Key.Delete)
        {
            if (ResultsListBox.SelectedItem is PaletteItemViewModel selClip && selClip.IsClipboardItem && selClip.ClipboardItem != null)
            {
                _clipboardService?.DeleteItem(selClip.ClipboardItem.Id);
                FilterResults();
                e.Handled = true;
                return;
            }
        }

        if (key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(SearchTextBox?.Text))
            {
                ClearSearchText();
                e.Handled = true;
                return;
            }

            if (_isCalcPromoted)
            {
                _isCalcPromoted = false;
                FilterResults();
                e.Handled = true;
                return;
            }

            if (_currentScopeFolderId.HasValue)
            {
                ExitFolderScope();
                e.Handled = true;
                return;
            }

            SafeClose();
            e.Handled = true;
            return;
        }

        if (key == Key.Back && string.IsNullOrEmpty(SearchTextBox?.Text) && _currentScopeFolderId.HasValue)
        {
            ExitFolderScope();
            e.Handled = true;
            return;
        }

        if (key == Key.F5 || (key == Key.R && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control))
        {
            if (_activeCalcResult != null && IsGeneratorResult(_activeCalcResult))
            {
                RegenerateCurrentCalculatorResult();
                e.Handled = true;
                return;
            }
        }

        if (key == Key.Tab)
        {
            if (SearchTextBox == null) return;
            string rawQuery = SearchTextBox.Text?.Trim() ?? string.Empty;
            bool hasExplicitPrefix = rawQuery.StartsWith("=") || rawQuery.StartsWith("@calc", StringComparison.OrdinalIgnoreCase);
            bool isCalcMode = hasExplicitPrefix || _isCalcPromoted;

            if (_activeCalcResult != null)
            {
                if (IsGeneratorResult(_activeCalcResult))
                {
                    RegenerateCurrentCalculatorResult();
                    e.Handled = true;
                    return;
                }
                var ans = _activeCalcResult.FormattedResult;
                if (!string.IsNullOrWhiteSpace(ans))
                {
                    SearchTextBox.Text = $"= {ans} ";
                    SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
                    e.Handled = true;
                    return;
                }
            }
            else if (ResultsListBox.SelectedItem is PaletteItemViewModel calcVm && calcVm.IsCalculatorResult)
            {
                var ans = calcVm.Item?.Payload?.SnippetTemplate ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(ans))
                {
                    SearchTextBox.Text = $"= {ans} ";
                    SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
                    e.Handled = true;
                    return;
                }
            }
            else if (isCalcMode)
            {
                // Incomplete calculation in calculator mode: suppress tab focus loss
                e.Handled = true;
                return;
            }

            if (string.IsNullOrEmpty(SearchTextBox.Text))
            {
                // Cycle filter pills
                _activeFilter = _activeFilter switch
                {
                    CommandPaletteFilterType.All => CommandPaletteFilterType.App,
                    CommandPaletteFilterType.App => CommandPaletteFilterType.Snippet,
                    CommandPaletteFilterType.Snippet => CommandPaletteFilterType.Workflow,
                    CommandPaletteFilterType.Workflow => CommandPaletteFilterType.Folder,
                    CommandPaletteFilterType.Folder => CommandPaletteFilterType.Service,
                    CommandPaletteFilterType.Service => CommandPaletteFilterType.Clipboard,
                    _ => CommandPaletteFilterType.All
                };
                FilterResults();
                e.Handled = true;
                return;
            }
        }

        if (key == Key.Down)
        {
            NavigateSelection(1);
            e.Handled = true;
            return;
        }

        if (key == Key.Up)
        {
            NavigateSelection(-1);
            e.Handled = true;
            return;
        }

        if (key == Key.Enter)
        {
            bool isShift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
            string rawQuery = SearchTextBox?.Text?.Trim() ?? string.Empty;
            bool hasExplicitPrefix = rawQuery.StartsWith("=") || rawQuery.StartsWith("@calc", StringComparison.OrdinalIgnoreCase);
            bool isCalcMode = hasExplicitPrefix || _isCalcPromoted;
            if (isCalcMode)
            {
                if (_activeCalcResult != null)
                {
                    if (isShift)
                    {
                        PasteActiveCalcResult();
                    }
                    else
                    {
                        Clipboard.SetText(_activeCalcResult.FormattedResult);
                        ShowInlineFeedback($"Copied: {_activeCalcResult.FormattedResult} 📋  (Shift+Enter to paste)");
                    }
                    e.Handled = true;
                    return;
                }
                // Incomplete input: do nothing on Enter
                e.Handled = true;
                return;
            }

            if (EmptyStateCard.Visibility == Visibility.Visible)
            {
                if (_activeFilter == CommandPaletteFilterType.Clipboard)
                {
                    e.Handled = true;
                    return;
                }

                if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && _currentScopeFolderId.HasValue)
                {
                    var scopedFolder = _allItems.FirstOrDefault(x => x.Id == _currentScopeFolderId.Value && x.ActionType == ActionType.Folder);
                    if (scopedFolder != null)
                    {
                        OpenFolderExecutionConfirmOverlay(scopedFolder);
                        e.Handled = true;
                        return;
                    }
                }

                CreateActionEmptyBtn_Click(sender, e);
                e.Handled = true;
                return;
            }

            ExecuteCurrentSelection(DetermineOverride());
            e.Handled = true;
        }
    }

    private void NavigateSelection(int direction)
    {
        var items = ResultsListBox.ItemsSource as IList<PaletteItemViewModel>;
        if (items == null || items.Count == 0) return;

        int count = items.Count;
        int currentIdx = ResultsListBox.SelectedIndex;
        if (currentIdx < 0) currentIdx = 0;

        for (int step = 1; step <= count; step++)
        {
            int nextIdx = (currentIdx + (direction * step) + count) % count;
            if (items[nextIdx].IsSelectable)
            {
                ResultsListBox.SelectedIndex = nextIdx;
                ResultsListBox.ScrollIntoView(items[nextIdx]);
                break;
            }
        }
    }

    private void CopyItemToClipboard(PaletteItemViewModel vm)
    {
        if (vm.Item == null) return;

        try
        {
            string copyText = string.Empty;
            string feedbackMsg = "Copied to clipboard! 📋";

            if (vm.IsClipboardItem && vm.ClipboardItem != null)
            {
                copyText = vm.ClipboardItem.PlainText ?? string.Empty;
                feedbackMsg = "Copied to clipboard! 📋";
            }
            else if (vm.IsCalculatorResult && vm.CalcResult != null)
            {
                copyText = vm.CalcResult.FormattedResult;
                feedbackMsg = $"Copied answer ({vm.CalcResult.FormattedResult})! 📋";
            }
            else if (vm.Item.ActionType == ActionType.Snippet)
            {
                string raw = vm.Item.Payload.SnippetTemplate ?? string.Empty;
                copyText = raw.Replace("{{Date}}", DateTime.Now.ToString("yyyy-MM-dd"))
                              .Replace("{{Time}}", DateTime.Now.ToString("HH:mm:ss"))
                              .Replace("{{DateTime}}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                feedbackMsg = "Copied snippet to clipboard! 📋";
            }
            else if (vm.Item.ActionType == ActionType.Shell)
            {
                var cmd = vm.Item.Payload.Command ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(vm.Item.Payload.Arguments))
                {
                    cmd += " " + vm.Item.Payload.Arguments;
                }
                copyText = cmd;
                feedbackMsg = "Copied command to clipboard! 📋";
            }
            else if (vm.Item.ActionType == ActionType.Workflow)
            {
                copyText = $"Workflow: {vm.Item.Name} ({vm.Item.Payload.WorkflowSteps?.Count ?? 0} steps)";
                feedbackMsg = "Copied workflow summary! 📋";
            }
            else if (vm.IsServiceItem && vm.ServiceItem != null)
            {
                copyText = vm.ServiceItem.ServiceName;
                feedbackMsg = $"Copied service name ({vm.ServiceItem.ServiceName})! 📋";
            }
            else if (vm.Item.ActionType == ActionType.Folder)
            {
                copyText = vm.Item.Name;
                feedbackMsg = "Copied folder name! 📋";
            }

            if (!string.IsNullOrEmpty(copyText))
            {
                Clipboard.SetText(copyText);
                ShowInlineFeedback(feedbackMsg);
            }
        }
        catch { }
    }

    private void ShowInlineFeedback(string message, bool keepOpen = false)
    {
        FeedbackText.Text = message;
        FeedbackBadge.Visibility = Visibility.Visible;
        _feedbackTimer.Stop();
        if (!keepOpen)
        {
            _feedbackTimer.Start();
        }
    }

    private void OpenSortMenu()
    {
        UpdateSortMenuCheckmarks();
        SortContextMenu.PlacementTarget = SortModeBtn;
        SortContextMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        SortContextMenu.IsOpen = true;
    }

    private void SortModeBtn_Click(object sender, RoutedEventArgs e)
    {
        OpenSortMenu();
    }

    private void SortMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string tagStr && Enum.TryParse<CommandPaletteSortMode>(tagStr, out var mode))
        {
            ApplySortMode(mode);
        }
    }

    private void ApplySortMode(CommandPaletteSortMode mode)
    {
        _currentSortMode = mode;
        UpdateSortButtonText();
        UpdateSortMenuCheckmarks();
        FilterResults();

        if (_repository != null)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    var settings = await _repository.LoadSettingsAsync();
                    settings.CommandPaletteSortMode = _currentSortMode;
                    await _repository.SaveSettingsAsync(settings);
                }
                catch { }
            });
        }
    }

    private void UpdateSortMenuCheckmarks()
    {
        SetMenuChecked(SortItemSmart, _currentSortMode == CommandPaletteSortMode.Smart);
        SetMenuChecked(SortItemAlpha, _currentSortMode == CommandPaletteSortMode.Alphabetical);
        SetMenuChecked(SortItemFreq, _currentSortMode == CommandPaletteSortMode.MostFrequent);
        SetMenuChecked(SortItemRecent, _currentSortMode == CommandPaletteSortMode.Recent);
        SetMenuChecked(SortItemTree, _currentSortMode == CommandPaletteSortMode.ActionTree);
    }

    private static void SetMenuChecked(MenuItem? item, bool isChecked)
    {
        if (item == null) return;
        if (isChecked)
        {
            item.Icon = new TextBlock
            {
                Text = "✓",
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Foreground = Application.Current.TryFindResource("AccentBrush") as Brush ?? Brushes.CornflowerBlue,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }
        else
        {
            item.Icon = null;
        }
    }

    private void ActionManagerBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        (Application.Current as App)?.ShowSettingsWindow();
    }

    private void AppSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        var initialCategory = (App.LatestAvailableUpdate?.IsUpdateAvailable == true && App.LatestAvailableUpdate.LatestUpdate != null)
            ? ApplicationSettingsWindow.SettingsCategory.Updates
            : ApplicationSettingsWindow.SettingsCategory.Appearance;
        (Application.Current as App)?.ShowApplicationSettingsWindow(initialCategory);
    }

    private static bool _dismissedUpdateBannerSession = false;

    private void UpdateBannerActionBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        (Application.Current as App)?.ShowLatestUpdateDialog();
    }

    private void DismissUpdateBannerBtn_Click(object sender, RoutedEventArgs e)
    {
        _dismissedUpdateBannerSession = true;
        UpdateNotificationBanner.Visibility = Visibility.Collapsed;
    }

    private void ProductivityStatsBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        (Application.Current as App)?.ShowApplicationSettingsWindow(ApplicationSettingsWindow.SettingsCategory.Productivity);
    }

    private void HelpOverlayBtn_Click(object sender, RoutedEventArgs e)
    {
        ToggleHelpOverlay();
    }

    private void CloseHelpBtn_Click(object sender, RoutedEventArgs e)
    {
        CheatSheetOverlay.Visibility = Visibility.Collapsed;
    }

    private void ToggleHelpOverlay()
    {
        CheatSheetOverlay.Visibility = CheatSheetOverlay.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e)
    {
        ExitFolderScope();
    }

    private void ScopeDismissBtn_Click(object sender, RoutedEventArgs e)
    {
        ExitFolderScope();
    }

    private void ExitFolderScope()
    {
        _isCalcPromoted = false;
        if (!_currentScopeFolderId.HasValue) return;

        // Try to step up to parent folder if one exists
        var currentFolder = _allItems.FirstOrDefault(x => x.Id == _currentScopeFolderId.Value && x.ActionType == ActionType.Folder);
        if (currentFolder?.ParentId.HasValue == true)
        {
            var parentFolder = _allItems.FirstOrDefault(x => x.Id == currentFolder.ParentId.Value && x.ActionType == ActionType.Folder);
            if (parentFolder != null)
            {
                _currentScopeFolderId = parentFolder.Id;
                _currentScopeFolderName = parentFolder.Name;
            }
            else
            {
                _currentScopeFolderId = null;
                _currentScopeFolderName = null;
            }
        }
        else
        {
            _currentScopeFolderId = null;
            _currentScopeFolderName = null;
        }

        _activeFilter = CommandPaletteFilterType.All;
        UpdateFilterPillsUi();
        UpdateScopeUi();
        SearchTextBox.Text = string.Empty;
        FilterResults();
    }

    private void DrillIntoFolder(TriggerItem folder)
    {
        _isCalcPromoted = false;
        _currentScopeFolderId = folder.Id;
        _currentScopeFolderName = folder.Name;
        _activeFilter = CommandPaletteFilterType.All;
        UpdateFilterPillsUi();
        UpdateScopeUi();
        SearchTextBox.Text = string.Empty;
        FilterResults();
    }

    private void FolderChevron_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is PaletteItemViewModel vm && vm.Item.ActionType == ActionType.Folder)
        {
            DrillIntoFolder(vm.Item);
        }
    }

    private void CreateActionEmptyBtn_Click(object sender, RoutedEventArgs e)
    {
        var rawQuery = SearchTextBox.Text.Trim();
        SafeClose();
        (Application.Current as App)?.ShowSettingsWindowAndCreate(rawQuery, _currentScopeFolderId);
    }

    private static ExecutionOverride DetermineOverride()
    {
        if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl))
            return ExecutionOverride.RunAsAdmin;
        if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift))
            return ExecutionOverride.RevealInExplorer;
        if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt))
            return ExecutionOverride.OpenSettings;
        return ExecutionOverride.Standard;
    }

    private bool _isClosing;

    private void SafeClose()
    {
        if (_isClosing) return;
        _isClosing = true;
        _isCalcPromoted = false;
        try
        {
            SaveCurrentDimensions();
            if (PrefixAutoCompletePopup != null)
            {
                PrefixAutoCompletePopup.IsOpen = false;
            }
            if (CalcIntelliSenseDock != null)
            {
                CalcIntelliSenseDock.Visibility = Visibility.Collapsed;
            }
            if (SortContextMenu != null)
            {
                SortContextMenu.IsOpen = false;
            }
            if (CalculatorUnitsOverlay != null)
            {
                CalculatorUnitsOverlay.Visibility = Visibility.Collapsed;
            }
            if (FolderExecutionConfirmOverlay != null)
            {
                FolderExecutionConfirmOverlay.Visibility = Visibility.Collapsed;
            }
            if (ImageQuickLookOverlay != null)
            {
                ImageQuickLookOverlay.Visibility = Visibility.Collapsed;
                QuickLookImage.Source = null;
            }
            SetFilterPillCtrlHintsVisibility(Visibility.Collapsed);
            Close();
        }
        catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        SaveCurrentDimensions();
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _ = Task.Run(NativeMethods.TrimProcessWorkingSet);
    }

    internal void LoadSavedDimensions(AppSettings? settings = null)
    {
        try
        {
            settings ??= (Application.Current as App)?.CachedSettings;
            if (settings == null && _repository != null)
            {
                settings = _repository.LoadSettingsAsync().GetAwaiter().GetResult();
            }

            double workWidth = SystemParameters.WorkArea.Width > 0 ? SystemParameters.WorkArea.Width : 1920;
            double workHeight = SystemParameters.WorkArea.Height > 0 ? SystemParameters.WorkArea.Height : 1080;
            double maxW = workWidth * 0.95;
            double maxH = workHeight * 0.95;

            if (settings?.CommandPaletteWidth is double w && w >= MinPaletteWidth)
            {
                Width = Math.Clamp(w, MinPaletteWidth, maxW);
            }
            if (settings?.CommandPaletteHeight is double h && h >= MinPaletteHeight)
            {
                Height = Math.Clamp(h, MinPaletteHeight, maxH);
            }

            if (settings?.CommandPaletteLeft is double left && settings?.CommandPaletteTop is double top)
            {
                double virtualLeft = SystemParameters.VirtualScreenLeft;
                double virtualTop = SystemParameters.VirtualScreenTop;
                double virtualWidth = SystemParameters.VirtualScreenWidth;
                double virtualHeight = SystemParameters.VirtualScreenHeight;

                if (left >= virtualLeft - 50 && left <= virtualLeft + virtualWidth - 100 &&
                    top >= virtualTop - 50 && top <= virtualTop + virtualHeight - 100)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual;
                    Left = left;
                    Top = top;
                }
            }
        }
        catch { }
    }

    internal void SaveCurrentDimensions()
    {
        try
        {
            AppSettings? settings = (Application.Current as App)?.CachedSettings;
            if (settings == null && _repository != null)
            {
                settings = _repository.LoadSettingsAsync().GetAwaiter().GetResult();
            }

            if (settings != null && Width >= MinPaletteWidth && Height >= MinPaletteHeight)
            {
                bool changed = false;
                if (settings.CommandPaletteWidth != Width || settings.CommandPaletteHeight != Height)
                {
                    settings.CommandPaletteWidth = Width;
                    settings.CommandPaletteHeight = Height;
                    changed = true;
                }
                if (!double.IsNaN(Left) && !double.IsInfinity(Left) && settings.CommandPaletteLeft != Left)
                {
                    settings.CommandPaletteLeft = Left;
                    changed = true;
                }
                if (!double.IsNaN(Top) && !double.IsInfinity(Top) && settings.CommandPaletteTop != Top)
                {
                    settings.CommandPaletteTop = Top;
                    changed = true;
                }
                if (changed && _repository != null)
                {
                    _repository.SaveSettingsAsync(settings).GetAwaiter().GetResult();
                }
            }
        }
        catch { }
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var thumb = sender as FrameworkElement;
        string direction = thumb?.Tag as string ?? "BottomRight";

        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);

        double minW = MinWidth > 0 ? MinWidth : MinPaletteWidth;
        double minH = MinHeight > 0 ? MinHeight : MinPaletteHeight;
        double workWidth = SystemParameters.WorkArea.Width > 0 ? SystemParameters.WorkArea.Width : 2560;
        double workHeight = SystemParameters.WorkArea.Height > 0 ? SystemParameters.WorkArea.Height : 1440;
        double maxW = workWidth * 0.95;
        double maxH = workHeight * 0.95;

        if (direction is "Right" or "BottomRight" or "TopRight")
        {
            Width = Math.Clamp(Width + e.HorizontalChange, minW, maxW);
        }
        if (direction is "Bottom" or "BottomRight" or "BottomLeft")
        {
            Height = Math.Clamp(Height + e.VerticalChange, minH, maxH);
        }
        if (direction is "Left" or "BottomLeft" or "TopLeft")
        {
            double newWidth = Math.Clamp(Width - e.HorizontalChange, minW, maxW);
            double delta = Width - newWidth;
            Width = newWidth;
            Left += delta;
        }
        if (direction is "Top" or "TopLeft" or "TopRight")
        {
            double newHeight = Math.Clamp(Height - e.VerticalChange, minH, maxH);
            double delta = Height - newHeight;
            Height = newHeight;
            Top += delta;
        }
    }

    private void ResizeGrip_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        Width = DefaultPaletteWidth;
        Height = DefaultPaletteHeight;
        e.Handled = true;
    }

    private void ResultsListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        ExecuteCurrentSelection(DetermineOverride());
    }

    private void ExecuteCurrentSelection(ExecutionOverride executionOverride)
    {
        var vm = ResultsListBox.SelectedItem as PaletteItemViewModel ?? _activeCalcVm;
        if (vm != null && vm.IsSelectable)
        {
            // Clipboard history item
            if (vm.IsClipboardItem && vm.ClipboardItem != null)
            {
                bool pasteAsPlainText = executionOverride == ExecutionOverride.RevealInExplorer || executionOverride == ExecutionOverride.RunAsAdmin;
                SafeClose();
                if (_clipboardService != null)
                {
                    _ = _clipboardService.PasteItemAsync(vm.ClipboardItem, pasteAsPlainText, _targetHwnd);
                }
                return;
            }

            // Calculator result
            if (vm.IsCalculatorResult)
            {
                if (executionOverride == ExecutionOverride.OpenSettings)
                {
                    // Suppress opening Action Manager for ephemeral calculator results; copy answer instead
                    CopyItemToClipboard(vm);
                    return;
                }

                if (executionOverride == ExecutionOverride.RevealInExplorer)
                {
                    // Shift+Enter explicitly pastes answer into the active window
                    SafeClose();
                    _ = _executor.ExecuteAsync(vm.Item, ExecutionOverride.Standard, _targetHwnd);
                    return;
                }

                // Regular Enter promotes to full Calculator View and copies answer
                _isCalcPromoted = true;
                if (vm.CalcResult != null)
                {
                    Clipboard.SetText(vm.CalcResult.FormattedResult);
                    ShowInlineFeedback($"Copied: {vm.CalcResult.FormattedResult} 📋  (Shift+Enter to paste)");
                }
                FilterResults();
                return;
            }

            // Virtual: Action Manager
            if (vm.Item.Id == App.OpenSettingsActionId)
            {
                SafeClose();
                (Application.Current as App)?.ShowSettingsWindow();
                return;
            }

            // Virtual: Application Settings
            if (vm.Item.Id == AppSettingsVirtualId)
            {
                SafeClose();
                (Application.Current as App)?.ShowApplicationSettingsWindow();
                return;
            }

            // Virtual: Restart as Administrator / Restart TriggerPoint
            if (vm.Item.Id == RestartAsAdminVirtualId)
            {
                SafeClose();
                bool isElevated = TriggerPoint.Infrastructure.Services.WindowsServiceManager.IsRunningElevated();
                (Application.Current as App)?.RestartApplication(asAdmin: !isElevated);
                return;
            }

            // Virtual: Restart as Standard User
            if (vm.Item.Id == RestartAsStandardUserVirtualId)
            {
                SafeClose();
                bool isElevated = TriggerPoint.Infrastructure.Services.WindowsServiceManager.IsRunningElevated();
                (Application.Current as App)?.RestartApplication(asAdmin: false, forceUnelevated: isElevated);
                return;
            }

            // Folder
            if (vm.Item.ActionType == ActionType.Folder)
            {
                if (executionOverride == ExecutionOverride.RunAsAdmin)
                {
                    OpenFolderExecutionConfirmOverlay(vm.Item);
                    return;
                }

                if (executionOverride == ExecutionOverride.RevealInExplorer)
                {
                    SafeClose();
                    (Application.Current as App)?.OpenCursorMenu(vm.Item, _targetHwnd);
                    return;
                }

                if (executionOverride == ExecutionOverride.OpenSettings)
                {
                    SafeClose();
                    (Application.Current as App)?.ShowSettingsWindow(vm.Item);
                    return;
                }

                DrillIntoFolder(vm.Item);
                return;
            }

            // Windows Service
            if (vm.IsServiceItem && vm.ServiceItem != null)
            {
                if (executionOverride == ExecutionOverride.OpenSettings)
                {
                    OpenServiceProperties(vm.ServiceItem);
                    return;
                }
                ToggleServiceAction(vm.ServiceItem, runAsAdmin: executionOverride == ExecutionOverride.RunAsAdmin);
                return;
            }

            // Dedicated Service Action (ActionType.Service)
            if (vm.Item?.ActionType == ActionType.Service)
            {
                if (executionOverride == ExecutionOverride.OpenSettings)
                {
                    SafeClose();
                    (Application.Current as App)?.ShowSettingsWindow(vm.Item);
                    return;
                }

                var svc = GetSelectedServiceItem();
                if (svc != null)
                {
                    bool runAsAdmin = executionOverride == ExecutionOverride.RunAsAdmin || vm.Item.Payload?.ServiceRunAsAdmin == true;
                    var op = vm.Item.Payload?.ServiceOperation ?? ServiceOperation.Toggle;
                    switch (op)
                    {
                        case ServiceOperation.Start:
                            StartServiceAction(svc, runAsAdmin);
                            break;
                        case ServiceOperation.Stop:
                            StopServiceAction(svc, runAsAdmin);
                            break;
                        case ServiceOperation.Restart:
                            RestartServiceAction(svc, runAsAdmin);
                            break;
                        default:
                            ToggleServiceAction(svc, runAsAdmin);
                            break;
                    }
                    return;
                }
            }

            if (vm.Item != null)
            {
                SafeClose();
                _ = _executor.ExecuteAsync(vm.Item, executionOverride, _targetHwnd);
            }
        }
    }

    private PaletteItemViewModel CreateServiceViewModel(WindowsServiceItem service, IReadOnlyList<int>? matchedIndices, double score)
    {
        var vm = new PaletteItemViewModel(service, matchedIndices, score);
        if (_pendingServiceOperations.TryGetValue(service.ServiceName, out var pendingText))
        {
            vm.IsServicePending = true;
            vm.ServicePendingStatusText = pendingText;
        }
        return vm;
    }

    private void StartServiceSpinner()
    {
        if (ServicePreviewStatusEmoji != null)
            ServicePreviewStatusEmoji.Visibility = Visibility.Collapsed;
        if (ServicePreviewSpinner != null)
            ServicePreviewSpinner.Visibility = Visibility.Visible;

        if (_serviceSpinnerStoryboard == null && ServicePreviewSpinnerTransform != null)
        {
            var anim = new DoubleAnimation
            {
                From = 0.0,
                To = 360.0,
                Duration = TimeSpan.FromSeconds(0.9),
                RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(anim, ServicePreviewSpinnerTransform);
            Storyboard.SetTargetProperty(anim, new PropertyPath(RotateTransform.AngleProperty));

            _serviceSpinnerStoryboard = new Storyboard();
            _serviceSpinnerStoryboard.Children.Add(anim);
        }

        _serviceSpinnerStoryboard?.Begin();
    }

    private void StopServiceSpinner()
    {
        _serviceSpinnerStoryboard?.Stop();
        if (ServicePreviewSpinner != null)
            ServicePreviewSpinner.Visibility = Visibility.Collapsed;
        if (ServicePreviewStatusEmoji != null)
            ServicePreviewStatusEmoji.Visibility = Visibility.Visible;
    }

    private void UpdateServicePreviewStrip(WindowsServiceItem svc)
    {
        if (ServicePreviewStatusPill == null || ServicePreviewStatusText == null) return;

        bool isPending = _pendingServiceOperations.TryGetValue(svc.ServiceName, out var pendingOpText);

        if (isPending)
        {
            StartServiceSpinner();
            ServicePreviewStatusText.Text = pendingOpText ?? "PROCESSING...";
            var accentSubtle = TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 52, 152, 219));
            var accent = TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(52, 152, 219));
            ServicePreviewStatusPill.Background = accentSubtle;
            ServicePreviewStatusPill.BorderBrush = accent;
            ServicePreviewStatusText.Foreground = accent;
            return;
        }

        StopServiceSpinner();
        if (ServicePreviewStatusEmoji != null)
            ServicePreviewStatusEmoji.Text = svc.StatusBadgeEmoji;
        ServicePreviewStatusText.Text = svc.StatusText.ToUpperInvariant();
        ApplyServicePreviewStatusStyling(svc.Status);
    }

    private void UpdatePendingServiceRowInResults(string serviceName, string? pendingStatus)
    {
        foreach (var item in ResultsListBox.Items)
        {
            if (item is PaletteItemViewModel vm)
            {
                bool matches = false;
                if (vm.IsServiceItem && vm.ServiceItem != null)
                {
                    matches = string.Equals(vm.ServiceItem.ServiceName, serviceName, StringComparison.OrdinalIgnoreCase);
                }
                else if (vm.Item?.ActionType == ActionType.Service)
                {
                    string key = !string.IsNullOrWhiteSpace(vm.Item.Payload?.ServiceName)
                        ? vm.Item.Payload.ServiceName
                        : (!string.IsNullOrWhiteSpace(vm.Item.Payload?.Command) ? vm.Item.Payload.Command : vm.Item.Name);
                    matches = string.Equals(key, serviceName, StringComparison.OrdinalIgnoreCase);
                }

                if (matches)
                {
                    vm.IsServicePending = !string.IsNullOrEmpty(pendingStatus);
                    vm.ServicePendingStatusText = pendingStatus;
                }
            }
        }
        ResultsListBox.Items.Refresh();
    }

    private void ToggleServiceAction(WindowsServiceItem service, bool runAsAdmin)
    {
        if (service.Status == WindowsServiceStatus.Running)
        {
            StopServiceAction(service, runAsAdmin);
        }
        else
        {
            StartServiceAction(service, runAsAdmin);
        }
    }

    private void EnsurePaletteForeground()
    {
        try
        {
            Activate();
            Focus();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetForegroundWindow(hwnd);
            }
        }
        catch { }
    }

    private void StartServiceAction(WindowsServiceItem service, bool runAsAdmin)
    {
        _pendingServiceOperations[service.ServiceName] = "STARTING...";
        UpdatePendingServiceRowInResults(service.ServiceName, "STARTING...");
        UpdateServicePreviewStrip(service);
        ShowInlineFeedback($"Starting service '{service.DisplayName}'... 🔄", keepOpen: true);
        Task.Run(async () =>
        {
            var res = await _serviceManager.StartServiceAsync(service.ServiceName, runAsAdmin);
            await Dispatcher.InvokeAsync(() =>
            {
                _pendingServiceOperations.Remove(service.ServiceName);
                service.Status = res.NewStatus;
                _serviceManager?.InvalidateCache();
                _cachedServices = null;
                UpdatePendingServiceRowInResults(service.ServiceName, null);
                UpdateServicePreviewStrip(service);
                ShowInlineFeedback(res.Success ? $"Started '{service.DisplayName}' 🟢" : $"Failed: {res.Message} ⚠️", keepOpen: false);
                EnsurePaletteForeground();
                FilterResults(preserveServiceName: service.ServiceName);
            });
        });
    }

    private void StopServiceAction(WindowsServiceItem service, bool runAsAdmin)
    {
        _pendingServiceOperations[service.ServiceName] = "STOPPING...";
        UpdatePendingServiceRowInResults(service.ServiceName, "STOPPING...");
        UpdateServicePreviewStrip(service);
        ShowInlineFeedback($"Stopping service '{service.DisplayName}'... ⏳", keepOpen: true);
        Task.Run(async () =>
        {
            var res = await _serviceManager.StopServiceAsync(service.ServiceName, runAsAdmin);
            await Dispatcher.InvokeAsync(() =>
            {
                _pendingServiceOperations.Remove(service.ServiceName);
                service.Status = res.NewStatus;
                _serviceManager?.InvalidateCache();
                _cachedServices = null;
                UpdatePendingServiceRowInResults(service.ServiceName, null);
                UpdateServicePreviewStrip(service);
                ShowInlineFeedback(res.Success ? $"Stopped '{service.DisplayName}' ⚪" : $"Failed: {res.Message} ⚠️", keepOpen: false);
                EnsurePaletteForeground();
                FilterResults(preserveServiceName: service.ServiceName);
            });
        });
    }

    private void RestartServiceAction(WindowsServiceItem service, bool runAsAdmin)
    {
        _pendingServiceOperations[service.ServiceName] = "RESTARTING...";
        UpdatePendingServiceRowInResults(service.ServiceName, "RESTARTING...");
        UpdateServicePreviewStrip(service);
        ShowInlineFeedback($"Restarting service '{service.DisplayName}'... 🔄", keepOpen: true);
        Task.Run(async () =>
        {
            var res = await _serviceManager.RestartServiceAsync(service.ServiceName, runAsAdmin);
            await Dispatcher.InvokeAsync(() =>
            {
                _pendingServiceOperations.Remove(service.ServiceName);
                service.Status = res.NewStatus;
                _serviceManager?.InvalidateCache();
                _cachedServices = null;
                UpdatePendingServiceRowInResults(service.ServiceName, null);
                UpdateServicePreviewStrip(service);
                ShowInlineFeedback(res.Success ? $"Restarted '{service.DisplayName}' 🟢" : $"Failed: {res.Message} ⚠️", keepOpen: false);
                EnsurePaletteForeground();
                FilterResults(preserveServiceName: service.ServiceName);
            });
        });
    }

    private WindowsServiceItem? GetSelectedServiceItem()
    {
        if (ResultsListBox.SelectedItem is PaletteItemViewModel vm)
        {
            if (vm.IsServiceItem && vm.ServiceItem != null) return vm.ServiceItem;
            if (vm.Item?.ActionType == ActionType.Service)
            {
                string svcKey = !string.IsNullOrWhiteSpace(vm.Item.Payload?.ServiceName)
                    ? vm.Item.Payload.ServiceName
                    : (!string.IsNullOrWhiteSpace(vm.Item.Payload?.Command) ? vm.Item.Payload.Command : vm.Item.Name);

                var cached = _cachedServices?.FirstOrDefault(s => string.Equals(s.ServiceName, svcKey, StringComparison.OrdinalIgnoreCase));
                if (cached != null) return cached;

                return new WindowsServiceItem
                {
                    ServiceName = svcKey,
                    DisplayName = vm.Item.Name,
                    Status = vm.ServiceActionStatus ?? WindowsServiceStatus.Unknown,
                    StartType = "Automatic"
                };
            }
        }

        if (_activeServicePreviewItem != null)
        {
            return _activeServicePreviewItem;
        }

        return null;
    }

    private void OpenServiceProperties(WindowsServiceItem service)
    {
        try
        {
            _isChildDialogOpen = true;
            var dialog = new ServicePropertiesDialog(service, _serviceManager, this);
            dialog.ShowDialog();
            _serviceManager?.InvalidateCache();
            _cachedServices = null;
            FilterResults(preserveServiceName: service.ServiceName);
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Failed to open properties dialog for service '{ServiceName}'.", service.ServiceName);
            ShowInlineFeedback($"Failed to open properties: {ex.Message} ⚠️");
        }
        finally
        {
            _isChildDialogOpen = false;
        }
    }

    private void ApplyServicePreviewStatusStyling(WindowsServiceStatus status)
    {
        if (ServicePreviewStatusPill == null || ServicePreviewStatusText == null) return;

        Brush bgBrush;
        Brush borderBrush;
        Brush textBrush;

        switch (status)
        {
            case WindowsServiceStatus.Running:
                bgBrush = TryFindResource("SuccessBgBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 46, 204, 113));
                borderBrush = TryFindResource("SuccessBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(46, 204, 113));
                textBrush = TryFindResource("SuccessBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(46, 204, 113));
                break;
            case WindowsServiceStatus.Paused:
                bgBrush = TryFindResource("WarningBgBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 241, 196, 15));
                borderBrush = TryFindResource("WarningBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(241, 196, 15));
                textBrush = TryFindResource("WarningBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(241, 196, 15));
                break;
            case WindowsServiceStatus.StartPending:
            case WindowsServiceStatus.StopPending:
            case WindowsServiceStatus.ContinuePending:
            case WindowsServiceStatus.PausePending:
                bgBrush = TryFindResource("AccentSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 52, 152, 219));
                borderBrush = TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(52, 152, 219));
                textBrush = TryFindResource("AccentBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(52, 152, 219));
                break;
            default:
                bgBrush = TryFindResource("BgSecondaryBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(40, 127, 140, 141));
                borderBrush = TryFindResource("BorderSubtleBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(127, 140, 141));
                textBrush = TryFindResource("TextSecondaryBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(189, 195, 199));
                break;
        }

        ServicePreviewStatusPill.Background = bgBrush;
        ServicePreviewStatusPill.BorderBrush = borderBrush;
        ServicePreviewStatusText.Foreground = textBrush;
    }

    private void ResultsListBox_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep)
        {
            var item = FindVisualParent<ListBoxItem>(dep);
            if (item?.DataContext is PaletteItemViewModel vm && vm.IsSelectable)
            {
                ResultsListBox.SelectedItem = vm;
                if (vm.IsServiceItem && vm.ServiceItem != null)
                {
                    _activeServicePreviewItem = vm.ServiceItem;
                }
            }
        }
    }

    private void ResultsListBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        WindowsServiceItem? svc = null;
        ClipboardHistoryItem? clip = null;

        if (e.OriginalSource is DependencyObject dep)
        {
            var item = FindVisualParent<ListBoxItem>(dep);
            if (item?.DataContext is PaletteItemViewModel vm && vm.IsSelectable)
            {
                ResultsListBox.SelectedItem = vm;
                svc = vm.ServiceItem;
                clip = vm.ClipboardItem;
            }
        }

        if (clip != null)
        {
            var menu = ServiceContextMenu ?? new ContextMenu();
            PopulateClipboardContextMenu(menu, clip);

            menu.PlacementTarget = ResultsListBox;
            menu.Placement = (e.CursorLeft >= 0 && e.CursorTop >= 0)
                ? PlacementMode.MousePoint
                : PlacementMode.Bottom;
            menu.IsOpen = true;
            e.Handled = true;
            return;
        }

        svc ??= GetSelectedServiceItem();

        if (svc != null)
        {
            var menu = ServiceContextMenu ?? new ContextMenu();
            PopulateServiceContextMenu(menu, svc);

            menu.PlacementTarget = ResultsListBox;
            menu.Placement = (e.CursorLeft >= 0 && e.CursorTop >= 0)
                ? PlacementMode.MousePoint
                : PlacementMode.Bottom;
            menu.IsOpen = true;
            e.Handled = true;
            return;
        }

        e.Handled = true;
    }

    private void PopulateClipboardContextMenu(ContextMenu menu, ClipboardHistoryItem clip)
    {
        menu.Items.Clear();

        var favItem = new MenuItem
        {
            Header = clip.IsPinned
                ? "☆ Remove from Favorites\t(Ctrl+F)"
                : "★ Add to Favorites\t(Ctrl+F)"
        };
        favItem.Click += (s, args) => ToggleClipboardFavorite(clip);
        menu.Items.Add(favItem);

        menu.Items.Add(new Separator());

        var pasteItem = new MenuItem { Header = "📋 Paste\t(Enter)" };
        pasteItem.Click += (s, args) =>
        {
            SafeClose();
            if (_clipboardService != null)
            {
                _ = _clipboardService.PasteItemAsync(clip, pasteAsPlainText: false, _targetHwnd);
            }
        };
        menu.Items.Add(pasteItem);

        if (clip.Type is ClipboardItemType.PlainText or ClipboardItemType.RichText)
        {
            var plainItem = new MenuItem { Header = "📝 Paste Plain Text\t(Shift+Enter)" };
            plainItem.Click += (s, args) =>
            {
                SafeClose();
                if (_clipboardService != null)
                {
                    _ = _clipboardService.PasteItemAsync(clip, pasteAsPlainText: true, _targetHwnd);
                }
            };
            menu.Items.Add(plainItem);
        }

        menu.Items.Add(new Separator());

        var deleteItem = new MenuItem { Header = "🗑 Delete\t(Del)" };
        deleteItem.Click += (s, args) =>
        {
            _clipboardService?.DeleteItem(clip.Id);
            FilterResults();
        };
        menu.Items.Add(deleteItem);
    }

    private void PopulateServiceContextMenu(ContextMenu menu, WindowsServiceItem svc)
    {
        menu.Items.Clear();

        var favItem = new MenuItem
        {
            Header = svc.IsFavorite
                ? "☆ Remove from Favorites\t(Ctrl+F)"
                : "★ Add to Favorites\t(Ctrl+F)"
        };
        favItem.Click += (s, args) => ToggleServiceFavorite(svc);
        menu.Items.Add(favItem);

        menu.Items.Add(new Separator());

        var startItem = new MenuItem { Header = "▶ Start Service\t(Ctrl+S)" };
        startItem.IsEnabled = svc.Status != WindowsServiceStatus.Running;
        startItem.Click += (s, args) => StartServiceAction(svc, runAsAdmin: false);
        menu.Items.Add(startItem);

        var stopItem = new MenuItem { Header = "⏹ Stop Service\t(Ctrl+T)" };
        stopItem.IsEnabled = svc.Status == WindowsServiceStatus.Running && svc.CanStop;
        stopItem.Click += (s, args) => StopServiceAction(svc, runAsAdmin: false);
        menu.Items.Add(stopItem);

        var restartItem = new MenuItem { Header = "🔄 Restart Service\t(Ctrl+R)" };
        restartItem.IsEnabled = svc.Status == WindowsServiceStatus.Running;
        restartItem.Click += (s, args) => RestartServiceAction(svc, runAsAdmin: false);
        menu.Items.Add(restartItem);

        menu.Items.Add(new Separator());

        var propItem = new MenuItem { Header = "⚙ Service Properties...\t(Alt+Enter)" };
        propItem.Click += (s, args) => OpenServiceProperties(svc);
        menu.Items.Add(propItem);

        var mmcItem = new MenuItem { Header = "Services MMC (services.msc) ↗" };
        mmcItem.Click += (s, args) =>
        {
            _serviceManager.OpenServicesMsc(svc.ServiceName);
            ShowInlineFeedback("Opened Services MMC ↗");
        };
        menu.Items.Add(mmcItem);

        menu.Items.Add(new Separator());

        if (svc.HasListeningPorts)
        {
            var copyPortsItem = new MenuItem { Header = $"🔌 Copy Listening Port(s) ({svc.PortsCopyText})" };
            copyPortsItem.Click += (s, args) =>
            {
                try
                {
                    Clipboard.SetText(svc.PortsCopyText);
                    ShowInlineFeedback($"Copied listening port(s): {svc.PortsCopyText} 🔌");
                }
                catch { }
            };
            menu.Items.Add(copyPortsItem);
        }

        var copyItem = new MenuItem { Header = "📋 Copy Service Key Name\t(Ctrl+C)" };
        copyItem.Click += (s, args) =>
        {
            try
            {
                Clipboard.SetText(svc.ServiceName);
                ShowInlineFeedback($"Copied service key ({svc.ServiceName})! 📋");
            }
            catch { }
        };
        menu.Items.Add(copyItem);
    }

    private void FavoriteRowBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PaletteItemViewModel vm })
        {
            if (vm.IsServiceItem && vm.ServiceItem != null)
            {
                ToggleServiceFavorite(vm.ServiceItem);
            }
            else if (vm.IsClipboardItem && vm.ClipboardItem != null)
            {
                ToggleClipboardFavorite(vm.ClipboardItem);
            }
        }
        e.Handled = true;
        SearchTextBox?.Focus();
    }

    private void ApplyFavoriteState(IEnumerable<WindowsServiceItem>? services)
    {
        if (services == null) return;
        foreach (var svc in services)
        {
            svc.IsFavorite = _favoriteServices.Contains(svc.ServiceName);
        }
    }

    internal void ToggleServiceFavorite(WindowsServiceItem svc)
    {
        if (svc == null || string.IsNullOrWhiteSpace(svc.ServiceName)) return;

        bool isNowFavorite;
        if (_favoriteServices.Contains(svc.ServiceName))
        {
            _favoriteServices.Remove(svc.ServiceName);
            isNowFavorite = false;
        }
        else
        {
            _favoriteServices.Add(svc.ServiceName);
            isNowFavorite = true;
        }

        svc.IsFavorite = isNowFavorite;
        PersistFavoriteServices();
        ShowInlineFeedback(isNowFavorite
            ? $"★ Added '{svc.DisplayName}' to Favorites"
            : $"Removed '{svc.DisplayName}' from Favorites");
        FilterResults(preserveServiceName: svc.ServiceName);
    }

    internal void ToggleClipboardFavorite(ClipboardHistoryItem clip)
    {
        if (clip == null || _clipboardService == null) return;

        _clipboardService.TogglePin(clip.Id);
        bool isNowFavorite = clip.IsPinned;
        ShowInlineFeedback(isNowFavorite
            ? "★ Added clip to Favorites"
            : "Removed clip from Favorites");
        FilterResults(preserveSelection: true);
    }

    private void PersistFavoriteServices()
    {
        var updatedList = _favoriteServices
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (Application.Current is App app && app.CachedSettings != null)
        {
            app.CachedSettings.FavoriteServices = [.. updatedList];
        }

        if (_repository == null) return;

        _ = Task.Run(async () =>
        {
            try
            {
                var settings = await _repository.LoadSettingsAsync().ConfigureAwait(false);
                settings.FavoriteServices = updatedList;
                await _repository.SaveSettingsAsync(settings).ConfigureAwait(false);
            }
            catch { }
        });
    }

    internal static double? MatchServicePort(WindowsServiceItem svc, string query)
    {
        if (svc == null || !svc.HasListeningPorts || string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        string trimmed = query.Trim();
        if (trimmed.StartsWith("port ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(5).Trim();
        }
        else if (trimmed.StartsWith("tcp ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed.Substring(4).Trim();
        }
        trimmed = trimmed.TrimStart(':');

        if (trimmed.Length == 0 || trimmed.Length > 5)
        {
            return null;
        }

        foreach (char ch in trimmed)
        {
            if (ch < '0' || ch > '9')
            {
                return null;
            }
        }

        if (!int.TryParse(trimmed, out int queryPort) || queryPort <= 0 || queryPort > 65535)
        {
            return null;
        }

        if (svc.ListeningPorts.Any(p => p.Port == queryPort))
        {
            return 220.0;
        }

        if (svc.ListeningPorts.Any(p => p.Port.ToString().StartsWith(trimmed, StringComparison.Ordinal)))
        {
            return 120.0;
        }

        return null;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        SetFilterPillCtrlHintsVisibility(Visibility.Collapsed);
        if (!_isLoaded) return;
        if (_isPinned || _isChildDialogOpen || _pendingServiceOperations.Count > 0) return;
        if ((DateTime.UtcNow - _activatedTimestamp).TotalMilliseconds < 200) return;
        SafeClose();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            if (e.OriginalSource is DependencyObject dep && FindVisualParent<Button>(dep) != null)
            {
                return;
            }
            try
            {
                DragMove();
            }
            catch (InvalidOperationException) { }
        }
    }

    private void CloseWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
    }

    private void WindowOuterBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            if (e.OriginalSource is DependencyObject dep)
            {
                if (FindVisualParent<TextBox>(dep) != null ||
                    FindVisualParent<Button>(dep) != null ||
                    FindVisualParent<ScrollBar>(dep) != null ||
                    FindVisualParent<ListBoxItem>(dep) != null ||
                    FindVisualParent<Thumb>(dep) != null)
                {
                    return;
                }
            }
            try
            {
                DragMove();
            }
            catch (InvalidOperationException) { }
        }
    }

    private void PinWindowBtn_Click(object sender, RoutedEventArgs e)
    {
        TogglePin();
    }

    private void TogglePin()
    {
        _isPinned = !_isPinned;
        UpdatePinButtonVisual();
        ShowInlineFeedback(_isPinned ? "Pinned 📌" : "Unpinned");
    }

    private void UpdatePinButtonVisual()
    {
        if (PinWindowIcon != null)
        {
            PinWindowIcon.Opacity = _isPinned ? 1.0 : 0.45;
        }
        if (PinWindowBtn != null)
        {
            PinWindowBtn.ToolTip = _isPinned
                ? "Unpin Window (Ctrl+Shift+P - currently pinned)"
                : "Pin Window (Ctrl+Shift+P - keep open on blur)";
            PinWindowBtn.Background = _isPinned
                ? (Brush)FindResource("AccentSubtleBrush")
                : Brushes.Transparent;
            PinWindowBtn.BorderBrush = _isPinned
                ? (Brush)FindResource("AccentBrush")
                : Brushes.Transparent;
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child) where T : DependencyObject
    {
        while (child != null)
        {
            if (child is T typed) return typed;
            child = VisualTreeHelper.GetParent(child);
        }
        return null;
    }

    private void CandidateCopyBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string val && !string.IsNullOrEmpty(val))
        {
            Clipboard.SetText(val);
            ShowInlineFeedback($"Copied '{val}' 📋");
        }
    }

    private void CandidatePasteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string val && !string.IsNullOrEmpty(val))
        {
            var calcItem = new TriggerItem
            {
                Id = Guid.NewGuid(),
                Name = val,
                Description = "Candidate solution",
                ActionType = ActionType.Snippet,
                Payload = new ActionPayload
                {
                    SnippetTemplate = val
                },
                IsEnabled = true
            };
            SafeClose();
            _ = _executor.ExecuteAsync(calcItem, ExecutionOverride.Standard, _targetHwnd);
        }
    }

    private void CalcParamChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string token)
        {
            string current = SearchTextBox.Text;
            var item = new CalcIntelliSenseItem
            {
                Text = token,
                DisplayText = token,
                Description = "",
                Kind = CalcIntelliSenseKind.Modifier
            };
            SearchTextBox.Text = CalcIntelliSenseService.ApplySuggestion(current, item);
            SearchTextBox.CaretIndex = SearchTextBox.Text.Length;
            SearchTextBox.Focus();
        }
    }

    private void PopulateParamChips(string query)
    {
        CalcParamChipsWrapPanel.Children.Clear();
        var lower = query.ToLowerInvariant();

        if (lower.Contains("pass") || lower.Contains("pw") || lower.Contains("pin"))
        {
            AddParamChip("16 chars", "16", "Set length to 16");
            AddParamChip("24 chars", "24", "Set length to 24");
            if (lower.Contains("nosym"))
                AddParamChip("+Symbols", "symbols", "Include special symbols");
            else
                AddParamChip("No Symbols", "nosym", "Exclude special symbols");

            if (lower.Contains("1337") || lower.Contains("leet"))
                AddParamChip("Phonetic b4", "b4", "Phonetic leetspeak substitutions");
            else
                AddParamChip("1337 Leet", "1337", "Visual leetspeak substitutions");

            if (!lower.Contains("safe"))
                AddParamChip("Safe (No Ambiguous)", "safe", "Exclude visually confusing characters");

            AddParamChip("10 Options", "count 10", "Generate 10 candidates");
            CalcParamChipsWrapPanel.Visibility = Visibility.Visible;
        }
        else if (lower.Contains("phrase"))
        {
            AddParamChip("4 words", "4", "Generate 4 words");
            AddParamChip("5 words", "5", "Generate 5 words");
            AddParamChip("Hyphen (-)", "sep -", "Separate with hyphens");
            AddParamChip("Space ( )", "sep space", "Separate with spaces");
            AddParamChip("Dot (.)", "sep .", "Separate with dots");
            AddParamChip("TitleCase", "title", "Capitalize each word");
            if (!lower.Contains("1337") && !lower.Contains("leet"))
                AddParamChip("1337 Leet", "1337", "Apply leetspeak");
            AddParamChip("10 Options", "count 10", "Generate 10 candidates");
            CalcParamChipsWrapPanel.Visibility = Visibility.Visible;
        }
        else if (lower.Contains("guid") || lower.Contains("uuid"))
        {
            if (!lower.Contains("v7")) AddParamChip("UUIDv7", "v7", "Time-ordered UUIDv7");
            if (!lower.Contains("upper")) AddParamChip("UPPERCASE", "upper", "Uppercase hex");
            if (!lower.Contains("nohyphen")) AddParamChip("No Hyphens", "nohyphen", "Compact without hyphens");
            if (!lower.Contains("braces")) AddParamChip("Braces {}", "braces", "Enclosed in braces");
            if (!lower.Contains("base64")) AddParamChip("Base64", "base64", "URL-safe Base64");
            AddParamChip("10 Options", "count 10", "Generate 10 candidates");
            CalcParamChipsWrapPanel.Visibility = Visibility.Visible;
        }
        else if (lower.Contains("roll"))
        {
            AddParamChip("3d6+2", "3d6+2", "Roll 3d6+2");
            AddParamChip("1d20+4", "1d20+4", "Roll 1d20+4");
            AddParamChip("1d20-2", "1d20-2", "Roll 1d20-2");
            AddParamChip("4d6", "4d6", "Roll 4d6");
            AddParamChip("2d10+5", "2d10+5", "Roll 2d10+5");
            AddParamChip("1d100", "1d100", "Roll d100");
            CalcParamChipsWrapPanel.Visibility = Visibility.Visible;
        }
        else
        {
            CalcParamChipsWrapPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void AddParamChip(string label, string token, string tooltip)
    {
        var btn = new Button
        {
            Content = label,
            Tag = token,
            ToolTip = tooltip,
            Style = (Style)FindResource("CalcCategoryChipStyle"),
            Margin = new Thickness(0, 0, 5, 4)
        };
        btn.Click += CalcParamChip_Click;
        CalcParamChipsWrapPanel.Children.Add(btn);
    }

    private CalculatorResult? _activeCalcResult;
    private PaletteItemViewModel? _activeCalcVm;
    private IReadOnlyList<AlternativeMeasurement>? _currentAlternatives;
    private string _selectedCategory = "All";

    private static int GetCategorySortOrder(string category)
    {
        return category.ToLowerInvariant() switch
        {
            "date formats" => 1,
            "common" => 2,
            "fractions" => 3,
            "physics" => 4,
            "space" => 5,
            "popculture" or "pop culture" => 6,
            "nature" => 7,
            "historical" => 8,
            "programmer" => 9,
            "math" => 10,
            _ => 100
        };
    }

    private Button CreateCategoryChip(string tag, string displayText)
    {
        var btn = new Button
        {
            Tag = tag,
            Style = (Style)FindResource("CalcCategoryChipStyle"),
            Content = new TextBlock { Text = displayText }
        };
        btn.Click += CategoryChip_Click;
        return btn;
    }

    private void PopulateCategoryChips(IReadOnlyList<AlternativeMeasurement> alternatives)
    {
        if (CategoryChipsContainer == null) return;
        CategoryChipsContainer.Children.Clear();

        // Always add "All" chip first
        CategoryChipsContainer.Children.Add(CreateCategoryChip("All", "All"));

        var presentCategories = alternatives
            .Select(a => a.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => GetCategorySortOrder(c))
            .ThenBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var cat in presentCategories)
        {
            string display = alternatives.FirstOrDefault(a => string.Equals(a.Category, cat, StringComparison.OrdinalIgnoreCase))?.DisplayCategory ?? cat;
            CategoryChipsContainer.Children.Add(CreateCategoryChip(cat, display));
        }
    }

    private void UpdateCategoryChipsUi()
    {
        if (CategoryChipsContainer == null) return;
        foreach (var child in CategoryChipsContainer.Children)
        {
            if (child is Button chip)
            {
                string tag = chip.Tag as string ?? "All";
                bool isSelected = string.Equals(tag, _selectedCategory, StringComparison.OrdinalIgnoreCase);
                if (isSelected)
                {
                    chip.Background = (Brush)FindResource("AccentSubtleBrush");
                    chip.BorderBrush = (Brush)FindResource("AccentBrush");
                    chip.Foreground = (Brush)FindResource("AccentBrush");
                }
                else
                {
                    chip.Background = (Brush)FindResource("BgTertiaryBrush");
                    chip.BorderBrush = (Brush)FindResource("BorderSubtleBrush");
                    chip.Foreground = (Brush)FindResource("TextSecondaryBrush");
                }
            }
        }
    }

    private double _previousWindowHeight = 520;
    private double _previousWindowTop = 0;

    private void OpenCalculatorUnitsOverlay(PaletteItemViewModel vm)
    {
        _activeCalcVm = vm;
        _currentAlternatives = vm.CalcResult?.Alternatives ?? Array.Empty<AlternativeMeasurement>();
        _selectedCategory = "All";

        bool isGen = IsGeneratorResult(vm.CalcResult);
        if (isGen)
        {
            UnitsDrawerTitleText.Text = "🎲 Generated Candidates & Variations";
            UnitsDrawerSubtitleText.Text = "Click 'Paste' to use candidate, or 'Copy' to copy to clipboard";
            DrawerRegenBatchBtn.Visibility = Visibility.Visible;
        }
        else
        {
            UnitsDrawerTitleText.Text = "🧮 Alternative Measurements & Conversions";
            UnitsDrawerSubtitleText.Text = "Click 'Paste' to use as result, or 'Copy' to copy value or full sentence";
            DrawerRegenBatchBtn.Visibility = Visibility.Collapsed;
        }

        PopulateCategoryChips(_currentAlternatives);
        UpdateCategoryChipsUi();

        if (!string.IsNullOrWhiteSpace(vm.CalcResult?.HierarchicalBreakdown))
        {
            HeroBreakdownCard.Visibility = Visibility.Visible;
            HeroHierarchicalValueText.Text = vm.CalcResult.HierarchicalBreakdown;
            HeroCumulativeValueText.Text = vm.CalcResult.CumulativeBreakdown ?? vm.CalcResult.HierarchicalBreakdown;
        }
        else
        {
            HeroBreakdownCard.Visibility = Visibility.Collapsed;
        }

        UnitsSearchTextBox.Text = string.Empty;
        ApplyAlternativesFilter();

        _previousWindowHeight = this.Height;
        _previousWindowTop = this.Top;

        double targetHeight = Math.Min(680, SystemParameters.WorkArea.Height - 60);
        if (targetHeight > this.Height)
        {
            double diff = targetHeight - this.Height;
            double newTop = this.Top - (diff / 2.0);
            if (newTop < SystemParameters.WorkArea.Top + 20)
            {
                newTop = SystemParameters.WorkArea.Top + 20;
            }
            this.Top = newTop;
            this.Height = targetHeight;
        }

        CalculatorUnitsOverlay.Visibility = Visibility.Visible;
        UnitsSearchTextBox.Focus();
    }

    private void CloseCalculatorUnitsOverlay()
    {
        CalculatorUnitsOverlay.Visibility = Visibility.Collapsed;
        if (Math.Abs(this.Height - _previousWindowHeight) > 1.0)
        {
            this.Height = _previousWindowHeight;
            this.Top = _previousWindowTop;
        }
        SearchTextBox.Focus();
    }

    private void CloseUnitsOverlayBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseCalculatorUnitsOverlay();
    }

    private void CategoryChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string cat)
        {
            _selectedCategory = cat;
            UpdateCategoryChipsUi();
            ApplyAlternativesFilter();
        }
    }

    private void UnitsSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyAlternativesFilter();
    }

    private void ApplyAlternativesFilter()
    {
        if (_currentAlternatives == null) return;
        var query = UnitsSearchTextBox.Text?.Trim() ?? string.Empty;
        var filtered = _currentAlternatives.Where(a =>
        {
            bool catMatch = _selectedCategory == "All" || string.Equals(a.Category, _selectedCategory, StringComparison.OrdinalIgnoreCase);
            if (!catMatch) return false;

            if (string.IsNullOrWhiteSpace(query)) return true;

            return a.FormattedValue.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   a.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   a.Category.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   a.DisplayCategory.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   (a.ConceptTitle != null && a.ConceptTitle.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                   (a.ConversationalSentence != null && a.ConversationalSentence.Contains(query, StringComparison.OrdinalIgnoreCase)) ||
                   a.Description.Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        UnitsItemsControl.ItemsSource = filtered;
    }

    private void SecondaryDetail_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBlock tb && tb.DataContext is PaletteItemViewModel vm && vm.IsCalculatorResult && vm.HasAlternatives)
        {
            OpenCalculatorUnitsOverlay(vm);
            e.Handled = true;
        }
    }

    private void CalcUnitPill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is AlternativeMeasurement alt)
        {
            try
            {
                Clipboard.SetText(alt.FormattedValue);
                ShowInlineFeedback($"Copied {alt.FormattedValue} to clipboard! 📋");
            }
            catch { }
            e.Handled = true;
        }
    }

    private void CalcMoreUnitsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is PaletteItemViewModel vm)
        {
            OpenCalculatorUnitsOverlay(vm);
            e.Handled = true;
        }
    }

    private void HeroHierarchicalPaste_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null && !string.IsNullOrWhiteSpace(_activeCalcVm.CalcResult?.HierarchicalBreakdown))
        {
            _activeCalcVm.Item.Payload.SnippetTemplate = _activeCalcVm.CalcResult.HierarchicalBreakdown;
            _activeCalcVm.Item.Name = $"{_activeCalcVm.CalcResult.HierarchicalBreakdown}  ({_activeCalcVm.CalcResult.Expression})";
            CloseCalculatorUnitsOverlay();
            ExecuteCurrentSelection(DetermineOverride());
        }
    }

    private void HeroHierarchicalCopyValue_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null && !string.IsNullOrWhiteSpace(_activeCalcVm.CalcResult?.HierarchicalBreakdown))
        {
            try
            {
                Clipboard.SetText(_activeCalcVm.CalcResult.HierarchicalBreakdown);
                ShowInlineFeedback($"Copied {_activeCalcVm.CalcResult.HierarchicalBreakdown} to clipboard! 📋");
                CloseCalculatorUnitsOverlay();
            }
            catch { }
        }
    }

    private void HeroHierarchicalCopySentence_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null)
        {
            string sentence = _activeCalcVm.CalcResult?.Alternatives?.FirstOrDefault(a => a.Label == "Time Breakdown")?.ConversationalSentence
                              ?? _activeCalcVm.CalcResult?.Description
                              ?? _activeCalcVm.CalcResult?.HierarchicalBreakdown
                              ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(sentence))
            {
                try
                {
                    Clipboard.SetText(sentence);
                    ShowInlineFeedback("Copied sentence to clipboard! 💬");
                    CloseCalculatorUnitsOverlay();
                }
                catch { }
            }
        }
    }

    private void HeroCumulativePaste_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null)
        {
            string val = _activeCalcVm.CalcResult?.CumulativeBreakdown ?? _activeCalcVm.CalcResult?.HierarchicalBreakdown ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(val))
            {
                _activeCalcVm.Item.Payload.SnippetTemplate = val;
                _activeCalcVm.Item.Name = $"{val}  ({_activeCalcVm.CalcResult?.Expression})";
                CloseCalculatorUnitsOverlay();
                ExecuteCurrentSelection(DetermineOverride());
            }
        }
    }

    private void HeroCumulativeCopyValue_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null)
        {
            string val = _activeCalcVm.CalcResult?.CumulativeBreakdown ?? _activeCalcVm.CalcResult?.HierarchicalBreakdown ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(val))
            {
                try
                {
                    Clipboard.SetText(val);
                    ShowInlineFeedback($"Copied {val} to clipboard! 📋");
                    CloseCalculatorUnitsOverlay();
                }
                catch { }
            }
        }
    }

    private void HeroCumulativeCopySentence_Click(object sender, RoutedEventArgs e)
    {
        if (_activeCalcVm != null)
        {
            string sentence = _activeCalcVm.CalcResult?.Alternatives?.FirstOrDefault(a => a.Label == "Days & Time")?.ConversationalSentence
                              ?? _activeCalcVm.CalcResult?.CumulativeBreakdown
                              ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(sentence))
            {
                try
                {
                    Clipboard.SetText(sentence);
                    ShowInlineFeedback("Copied sentence to clipboard! 💬");
                    CloseCalculatorUnitsOverlay();
                }
                catch { }
            }
        }
    }

    private void FlyoutUseUnitBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is AlternativeMeasurement alt && _activeCalcVm != null)
        {
            _activeCalcVm.Item.Payload.SnippetTemplate = alt.FormattedValue;
            _activeCalcVm.Item.Name = $"{alt.FormattedValue}  ({_activeCalcVm.CalcResult?.Expression ?? alt.Label})";
            CloseCalculatorUnitsOverlay();
            ExecuteCurrentSelection(DetermineOverride());
        }
    }

    private void FlyoutCopyValueBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is AlternativeMeasurement alt)
        {
            try
            {
                Clipboard.SetText(alt.FormattedValue);
                ShowInlineFeedback($"Copied {alt.FormattedValue} to clipboard! 📋");
                CloseCalculatorUnitsOverlay();
            }
            catch { }
        }
    }

    private void FlyoutCopySentenceBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is AlternativeMeasurement alt)
        {
            try
            {
                string sentence = !string.IsNullOrWhiteSpace(alt.ConversationalSentence)
                    ? alt.ConversationalSentence
                    : $"{_activeCalcVm?.CalcResult?.Expression ?? "Result"} is {alt.FormattedValue}.";
                Clipboard.SetText(sentence);
                ShowInlineFeedback("Copied sentence to clipboard! 💬");
                CloseCalculatorUnitsOverlay();
            }
            catch { }
        }
    }

    #region Calculator Generator Helpers & In-Place Regeneration

    private static bool IsGeneratorResult(CalculatorResult? result)
    {
        if (result == null) return false;
        var expr = result.Expression.TrimStart('=', ' ').Trim();
        return expr.StartsWith("guid", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("pass", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("phrase", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("pin", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("roll", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("rand", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("coin", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("flip", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("sha", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("md5", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("crc32", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("base64", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("url", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("slug", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("lorem", StringComparison.OrdinalIgnoreCase)
            || expr.StartsWith("mock", StringComparison.OrdinalIgnoreCase)
            || (result.Alternatives != null && result.Alternatives.Any(a => a.Label.StartsWith("Candidate", StringComparison.OrdinalIgnoreCase)));
    }

    private void RegenerateCurrentCalculatorResult()
    {
        if (SearchTextBox == null) return;
        string rawQuery = SearchTextBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawQuery)) return;

        var appSettings = (Application.Current as App)?.CachedSettings;
        var newResult = QuickCalculatorService.TryEvaluate(rawQuery, appSettings);
        if (newResult == null) return;

        _activeCalcResult = newResult;
        CalcResultValueText.Text = newResult.FormattedResult;
        CalcResultValueText.ToolTip = $"Calculation: {newResult.Expression.TrimStart('=', ' ').Trim()} = {newResult.FormattedResult} (Shift+Enter to paste, Enter to copy)";
        CalcResultDescText.Text = !string.IsNullOrWhiteSpace(newResult.Description) ? newResult.Description : "Calculation result";
        CalcResultDescText.ToolTip = CalcResultDescText.Text;

        if (_activeCalcVm != null)
        {
            _activeCalcVm.CalcResult = newResult;
            _activeCalcVm.Item.Name = $"{newResult.FormattedResult}  ({newResult.Expression})";
            _activeCalcVm.Item.Description = newResult.Description;
            _activeCalcVm.Item.Payload.SnippetTemplate = newResult.FormattedResult;
        }

        bool isGen = IsGeneratorResult(newResult);
        CalcResultRegenBtn.Visibility = isGen ? Visibility.Visible : Visibility.Collapsed;
        CalcResultSettingsBtn.Visibility = isGen ? Visibility.Visible : Visibility.Collapsed;
        CalcResultMoreUnitsText.Text = isGen ? "Candidates" : "Units";
        CalcResultMoreUnitsBtn.Visibility = (newResult.Alternatives != null && newResult.Alternatives.Count > 0) ? Visibility.Visible : Visibility.Collapsed;

        if (CalculatorUnitsOverlay.Visibility == Visibility.Visible && _activeCalcVm != null)
        {
            _currentAlternatives = newResult.Alternatives ?? Array.Empty<AlternativeMeasurement>();
            PopulateCategoryChips(_currentAlternatives);
            UpdateCategoryChipsUi();
            ApplyAlternativesFilter();
        }

        ShowInlineFeedback("Regenerated! 🔄");
    }

    private void CalcResultRegenBtn_Click(object sender, RoutedEventArgs e)
    {
        RegenerateCurrentCalculatorResult();
    }

    private void DrawerRegenBatchBtn_Click(object sender, RoutedEventArgs e)
    {
        RegenerateCurrentCalculatorResult();
    }

    private void CalcResultSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        SafeClose();
        (Application.Current as App)?.ShowApplicationSettingsWindow(ApplicationSettingsWindow.SettingsCategory.Generators);
    }

    #endregion

    public static List<TriggerItem> ResolveFolderActions(TriggerItem folder, IEnumerable<TriggerItem> allItems, bool includeSubfolders)
    {
        if (folder == null) return [];
        var itemsList = allItems.ToList();
        var result = new List<TriggerItem>();

        if (!includeSubfolders)
        {
            return itemsList
                .Where(x => x.ParentId == folder.Id && x.ActionType != ActionType.Folder && x.IsEnabled)
                .OrderBy(x => x.OrderIndex)
                .ThenBy(x => x.Name)
                .ToList();
        }

        var folderQueue = new Queue<TriggerItem>();
        folderQueue.Enqueue(folder);

        while (folderQueue.Count > 0)
        {
            var currFolder = folderQueue.Dequeue();
            var children = itemsList.Where(x => x.ParentId == currFolder.Id && x.IsEnabled).ToList();

            var actions = children.Where(x => x.ActionType != ActionType.Folder)
                                  .OrderBy(x => x.OrderIndex)
                                  .ThenBy(x => x.Name);
            result.AddRange(actions);

            var subfolders = children.Where(x => x.ActionType == ActionType.Folder)
                                     .OrderBy(x => x.OrderIndex)
                                     .ThenBy(x => x.Name);
            foreach (var sf in subfolders)
            {
                folderQueue.Enqueue(sf);
            }
        }

        return result;
    }

    public static bool FolderHasSubfolders(TriggerItem folder, IEnumerable<TriggerItem> allItems)
    {
        if (folder == null) return false;
        return allItems.Any(x => x.ParentId == folder.Id && x.ActionType == ActionType.Folder);
    }

    private void OpenFolderExecutionConfirmOverlay(TriggerItem folder)
    {
        _folderConfirmTargetFolder = folder;
        bool hasSubfolders = FolderHasSubfolders(folder, _allItems);
        FolderConfirmIncludeSubfoldersCheck.Visibility = hasSubfolders ? Visibility.Visible : Visibility.Collapsed;
        FolderConfirmIncludeSubfoldersCheck.IsChecked = true;

        UpdateFolderConfirmUi();
        FolderExecutionConfirmOverlay.Visibility = Visibility.Visible;
        FolderConfirmRunBtn.Focus();
    }

    private void UpdateFolderConfirmUi()
    {
        if (_folderConfirmTargetFolder == null) return;

        bool includeSubfolders = FolderConfirmIncludeSubfoldersCheck.IsChecked == true;
        _folderConfirmResolvedActions = ResolveFolderActions(_folderConfirmTargetFolder, _allItems, includeSubfolders);

        FolderConfirmTitleText.Text = $"Execute Folder: {_folderConfirmTargetFolder.Name}";
        int count = _folderConfirmResolvedActions.Count;
        FolderConfirmSubtitleText.Text = count == 1
            ? "The following 1 action will be executed:"
            : $"The following {count} actions will be executed sequentially:";
        FolderConfirmRunBtnText.Text = count > 0 ? $"Run All ({count})" : "Run All";
        FolderConfirmRunBtn.IsEnabled = count > 0;

        var previewItems = _folderConfirmResolvedActions.Select(action =>
        {
            string breadcrumb = string.Empty;
            if (action.ParentId.HasValue && action.ParentId.Value != _folderConfirmTargetFolder.Id && _folderPaths.TryGetValue(action.ParentId.Value, out var path))
            {
                breadcrumb = path;
            }
            return new FolderActionPreviewItem
            {
                Item = action,
                PathBreadcrumb = breadcrumb
            };
        }).ToList();

        FolderConfirmActionsList.ItemsSource = previewItems;
    }

    private void CloseFolderExecutionConfirmOverlay()
    {
        FolderExecutionConfirmOverlay.Visibility = Visibility.Collapsed;
        _folderConfirmTargetFolder = null;
        _folderConfirmResolvedActions.Clear();
        SearchTextBox.Focus();
    }

    private void CloseFolderConfirmBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseFolderExecutionConfirmOverlay();
    }

    private void FolderConfirmCancelBtn_Click(object sender, RoutedEventArgs e)
    {
        CloseFolderExecutionConfirmOverlay();
    }

    private void FolderConfirmIncludeSubfoldersCheck_Click(object sender, RoutedEventArgs e)
    {
        UpdateFolderConfirmUi();
    }

    private void FolderConfirmRunBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_folderConfirmResolvedActions.Count == 0)
        {
            CloseFolderExecutionConfirmOverlay();
            return;
        }

        var actionsToRun = _folderConfirmResolvedActions.ToList();
        SafeClose();

        _ = Task.Run(async () =>
        {
            foreach (var action in actionsToRun)
            {
                await _executor.ExecuteAsync(action, ExecutionOverride.Standard, _targetHwnd);
                await Task.Delay(100);
            }
        });
    }
}
