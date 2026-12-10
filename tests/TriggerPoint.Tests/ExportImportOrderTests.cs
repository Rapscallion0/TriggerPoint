using System;
using System.Collections.Generic;
using System.Linq;
using TriggerPoint.Core.Models;
using TriggerPoint.UI.Theme;
using TriggerPoint.UI.Views;
using Xunit;

namespace TriggerPoint.Tests;

public class ExportImportOrderTests
{
    private static TriggerItem Folder(Guid id, string name, int orderIndex, Guid? parentId = null) => new()
    {
        Id = id,
        Name = name,
        ActionType = ActionType.Folder,
        OrderIndex = orderIndex,
        ParentId = parentId
    };

    private static TriggerItem Snippet(Guid id, string name, int orderIndex, Guid? parentId = null) => new()
    {
        Id = id,
        Name = name,
        ActionType = ActionType.Snippet,
        OrderIndex = orderIndex,
        ParentId = parentId
    };

    [Fact]
    public void BuildOrderedTree_OrdersRootsAndChildrenByOrderIndex()
    {
        var starterId = Guid.NewGuid();
        var helpId = Guid.NewGuid();
        var adoId = Guid.NewGuid();
        var f3500Id = Guid.NewGuid();
        var f3600Id = Guid.NewGuid();
        var smsHtmlId = Guid.NewGuid();
        var smsMembersId = Guid.NewGuid();
        var smsUsersId = Guid.NewGuid();

        // Intentionally shuffled relative to OrderIndex (simulates items reordered in main tree)
        var items = new List<TriggerItem>
        {
            Folder(adoId, "ADO/Ticket", 20),
            Snippet(smsUsersId, "SMS Users", 10, f3500Id),
            Folder(f3600Id, "3600", 12, helpId),
            Snippet(smsMembersId, "SMS Members", 5, f3500Id),
            Folder(f3500Id, "3500", 8, helpId),
            Folder(helpId, "Help", 10),
            Snippet(smsHtmlId, "SmsHtmlEditor", 2, helpId),
            Folder(starterId, "Starter Pack", 1)
        };

        var (roots, _) = ExportPackageDialog.BuildOrderedTree(items, scopeItem: null);

        Assert.Equal(["Starter Pack", "Help", "ADO/Ticket"], roots.Select(r => r.Name));

        var helpNode = roots[1];
        Assert.Equal(["SmsHtmlEditor", "3500", "3600"], helpNode.Children.Select(c => c.Name));

        var f3500Node = helpNode.Children[1];
        Assert.Equal(["SMS Members", "SMS Users"], f3500Node.Children.Select(c => c.Name));
    }

    [Fact]
    public void BuildOrderedTree_WithScopedFolder_PreservesOrderIndexAcrossNestedLevels()
    {
        var otherFolderId = Guid.NewGuid();
        var helpId = Guid.NewGuid();
        var f3500Id = Guid.NewGuid();
        var f3600Id = Guid.NewGuid();
        var smsHtmlId = Guid.NewGuid();
        var c1 = Guid.NewGuid();
        var c2 = Guid.NewGuid();

        var helpFolder = Folder(helpId, "Help", 5);
        var items = new List<TriggerItem>
        {
            Folder(otherFolderId, "Other", 1),
            Folder(f3600Id, "3600", 30, helpId),
            Snippet(c2, "SMS Users", 20, f3500Id),
            helpFolder,
            Snippet(smsHtmlId, "SmsHtmlEditor", 10, helpId),
            Folder(f3500Id, "3500", 20, helpId),
            Snippet(c1, "SMS Members", 10, f3500Id)
        };

        var (roots, _) = ExportPackageDialog.BuildOrderedTree(items, scopeItem: helpFolder);

        var root = Assert.Single(roots);
        Assert.Equal("Help", root.Name);
        Assert.Equal(["SmsHtmlEditor", "3500", "3600"], root.Children.Select(c => c.Name));
        Assert.Equal(["SMS Members", "SMS Users"], root.Children[1].Children.Select(c => c.Name));
    }

    [Fact]
    public void CollectSelectedInTreeOrder_ReturnsCheckedItemsInDepthFirstOrderIndexOrder()
    {
        var helpId = Guid.NewGuid();
        var f3500Id = Guid.NewGuid();
        var f3600Id = Guid.NewGuid();
        var smsHtmlId = Guid.NewGuid();
        var smsMembersId = Guid.NewGuid();

        var items = new List<TriggerItem>
        {
            Folder(f3600Id, "3600", 3, helpId),
            Snippet(smsMembersId, "SMS Members", 0, f3500Id),
            Folder(f3500Id, "3500", 2, helpId),
            Snippet(smsHtmlId, "SmsHtmlEditor", 1, helpId),
            Folder(helpId, "Help", 0)
        };

        var (roots, _) = ExportPackageDialog.BuildOrderedTree(items, scopeItem: null);
        // Uncheck 3500 folder but keep its child checked
        roots[0].Children[1].IsChecked = false;

        var selected = ExportPackageDialog.CollectSelectedInTreeOrder(roots);

        Assert.Equal(["Help", "SmsHtmlEditor", "SMS Members", "3600"], selected.Select(s => s.Name));
    }

    [Fact]
    public void OrderItemsHierarchically_OrdersShuffledPackageItemsInDepthFirstOrderIndexOrder()
    {
        var helpId = Guid.NewGuid();
        var f3500Id = Guid.NewGuid();
        var f3600Id = Guid.NewGuid();
        var smsHtmlId = Guid.NewGuid();
        var smsMembersId = Guid.NewGuid();
        var smsUsersId = Guid.NewGuid();

        var packageItems = new List<TriggerItem>
        {
            Snippet(smsUsersId, "SMS Users", 2, f3500Id),
            Folder(f3600Id, "3600", 3, helpId),
            Snippet(smsHtmlId, "SmsHtmlEditor", 1, helpId),
            Folder(helpId, "Help", 0),
            Snippet(smsMembersId, "SMS Members", 1, f3500Id),
            Folder(f3500Id, "3500", 2, helpId)
        };

        var ordered = ImportPackageDialog.OrderItemsHierarchically(packageItems);

        Assert.Equal(
            ["Help", "SmsHtmlEditor", "3500", "SMS Members", "SMS Users", "3600"],
            ordered.Select(i => i.Name));
    }

    [Fact]
    public void ActionTypeIconsAndBrushes_MatchMainApplicationAcrossAllActionTypes()
    {
        foreach (ActionType actionType in Enum.GetValues<ActionType>())
        {
            var item = new TriggerItem { Id = Guid.NewGuid(), Name = "Test", ActionType = actionType };
            var mainVm = new TriggerTreeItemViewModel(item);
            var exportVm = new ExportTreeItemViewModel(item);
            var importVm = new ImportReviewItemViewModel(item);

            string expectedSymbol = ActionTypeVisuals.GetIconSymbol(actionType);
            Assert.Equal(expectedSymbol, mainVm.IconSymbol);
            Assert.Equal(expectedSymbol, exportVm.IconSymbol);
            Assert.Equal(expectedSymbol, importVm.IconSymbol);
        }

        Assert.Equal("📁", ActionTypeVisuals.GetIconSymbol(ActionType.Folder));
        Assert.Equal("⚡", ActionTypeVisuals.GetIconSymbol(ActionType.Shell));
        Assert.Equal("📝", ActionTypeVisuals.GetIconSymbol(ActionType.Snippet));
        Assert.Equal("🔀", ActionTypeVisuals.GetIconSymbol(ActionType.Workflow));
        Assert.Equal("🔴", ActionTypeVisuals.GetIconSymbol(ActionType.Macro));
        Assert.Equal("⚙️", ActionTypeVisuals.GetIconSymbol(ActionType.Service));

        Assert.Equal("FolderBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Folder));
        Assert.Equal("ShellBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Shell));
        Assert.Equal("SnippetBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Snippet));
        Assert.Equal("WorkflowBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Workflow));
        Assert.Equal("ErrorBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Macro));
        Assert.Equal("AccentBrush", ActionTypeVisuals.GetIconBrushResourceKey(ActionType.Service));
    }
}
