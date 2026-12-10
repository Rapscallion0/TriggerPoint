using System.Windows;
using System.Windows.Media;
using TriggerPoint.Core.Models;

namespace TriggerPoint.UI.Theme;

/// <summary>
/// Centralized icon glyphs and semantic theme brushes for <see cref="ActionType"/> values.
/// </summary>
public static class ActionTypeVisuals
{
    public static string GetIconSymbol(ActionType actionType) => actionType switch
    {
        ActionType.Folder => "📁",
        ActionType.Shell => "⚡",
        ActionType.Snippet => "📝",
        ActionType.Workflow => "🔀",
        ActionType.Macro => "🔴",
        ActionType.Service => "⚙️",
        _ => "▶"
    };

    public static string GetIconBrushResourceKey(ActionType actionType) => actionType switch
    {
        ActionType.Folder => "FolderBrush",
        ActionType.Shell => "ShellBrush",
        ActionType.Snippet => "SnippetBrush",
        ActionType.Workflow => "WorkflowBrush",
        ActionType.Macro => "ErrorBrush",
        ActionType.Service => "AccentBrush",
        _ => "TextSecondaryBrush"
    };

    public static Brush GetIconBrush(ActionType actionType)
    {
        string resourceKey = GetIconBrushResourceKey(actionType);
        if (Application.Current?.TryFindResource(resourceKey) is Brush themedBrush)
        {
            return themedBrush;
        }

        return actionType switch
        {
            ActionType.Folder => Brushes.Goldenrod,
            ActionType.Shell => Brushes.SkyBlue,
            ActionType.Snippet => Brushes.MediumSeaGreen,
            ActionType.Workflow => Brushes.MediumPurple,
            ActionType.Macro => Brushes.Crimson,
            ActionType.Service => Brushes.CornflowerBlue,
            _ => Brushes.Gray
        };
    }
}
