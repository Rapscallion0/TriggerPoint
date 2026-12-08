using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using TriggerPoint.Core.Models;
using TriggerPoint.Core.Services;
using TriggerPoint.Infrastructure.Persistence;
using TriggerPoint.Infrastructure.Services;
using Xunit;

namespace TriggerPoint.Tests;

public class ClipboardHistoryServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AppPathsService _appPaths;
    private readonly JsonConfigRepository _configRepo;

    public ClipboardHistoryServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "TriggerPoint_ClipTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _appPaths = new AppPathsService(args: [], baseAppDirectory: _tempDir, customAppDataPath: _tempDir);
        _configRepo = new JsonConfigRepository(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public void ClipboardHistoryItem_ModelProperties_InitializeCorrectly()
    {
        var item = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Test snippet",
            PreviewText = "Test snippet",
            SizeBytes = 12,
            SourceProcessName = "code"
        };

        Assert.NotEqual(Guid.Empty, item.Id);
        Assert.False(item.IsPinned);
        Assert.Equal("Test snippet", item.PlainText);
        Assert.Equal("code", item.SourceProcessName);
        Assert.Equal(12, item.SizeBytes);
        Assert.Equal(ClipboardItemType.PlainText, item.Type);
    }

    [Fact]
    public void ClipboardHistoryDataStore_SerializationRoundtrip_PreservesAllItems()
    {
        var store = new ClipboardHistoryDataStore
        {
            Version = 1,
            Items =
            [
                new ClipboardHistoryItem
                {
                    Type = ClipboardItemType.PlainText,
                    PlainText = "Alpha",
                    PreviewText = "Alpha",
                    IsPinned = true
                },
                new ClipboardHistoryItem
                {
                    Type = ClipboardItemType.RichText,
                    PlainText = "Beta",
                    RichText = "{\\rtf1\\ansi Beta}",
                    PreviewText = "Beta",
                    IsPinned = false
                },
                new ClipboardHistoryItem
                {
                    Type = ClipboardItemType.FileList,
                    FilePaths = ["C:\\test1.txt", "C:\\test2.txt"],
                    PlainText = "C:\\test1.txt\r\nC:\\test2.txt",
                    PreviewText = "2 files: test1.txt, test2.txt",
                    IsPinned = false
                }
            ]
        };

        var json = JsonSerializer.Serialize(store);
        var deserialized = JsonSerializer.Deserialize<ClipboardHistoryDataStore>(json);

        Assert.NotNull(deserialized);
        Assert.Equal(3, deserialized.Items.Count);
        Assert.Equal("Alpha", deserialized.Items[0].PlainText);
        Assert.True(deserialized.Items[0].IsPinned);
        Assert.Equal(ClipboardItemType.RichText, deserialized.Items[1].Type);
        Assert.Equal("{\\rtf1\\ansi Beta}", deserialized.Items[1].RichText);
        Assert.Equal(ClipboardItemType.FileList, deserialized.Items[2].Type);
        Assert.Equal(2, deserialized.Items[2].FilePaths?.Count);
    }

    [Fact]
    public async Task ClipboardHistoryService_AddItemAsync_DeduplicatesAndPromotesToTop()
    {
        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        var item1 = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Hello World",
            PreviewText = "Hello World"
        };

        var item2 = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Second Item",
            PreviewText = "Second Item"
        };

        await service.AddItemAsync(item1);
        await service.AddItemAsync(item2);

        var history = service.GetHistory();
        Assert.Equal(2, history.Count);
        Assert.Equal("Second Item", history[0].PlainText);
        Assert.Equal("Hello World", history[1].PlainText);

        // Add duplicate of item1
        var item1Dup = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Hello World",
            PreviewText = "Hello World"
        };

        await service.AddItemAsync(item1Dup);

        history = service.GetHistory();
        Assert.Equal(2, history.Count);
        Assert.Equal("Hello World", history[0].PlainText); // Promoted to top
        Assert.Equal("Second Item", history[1].PlainText);
    }

    [Fact]
    public async Task ClipboardHistoryService_PinItem_And_TogglePin_UpdatesPinState()
    {
        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        var item = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Important Clip",
            PreviewText = "Important Clip"
        };

        await service.AddItemAsync(item);
        var id = service.GetHistory()[0].Id;

        // Verify initial state
        Assert.False(service.GetHistory()[0].IsPinned);

        // Toggle pin
        service.TogglePin(id);
        Assert.True(service.GetHistory()[0].IsPinned);

        // Toggle pin again
        service.TogglePin(id);
        Assert.False(service.GetHistory()[0].IsPinned);

        // Pin explicitly
        service.PinItem(id, true);
        Assert.True(service.GetHistory()[0].IsPinned);
    }

    [Fact]
    public async Task ClipboardHistoryService_PurgeHistory_KeepsPinnedItems()
    {
        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        var pinned = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Pinned Note",
            PreviewText = "Pinned Note"
        };
        var unpinned1 = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Temp 1",
            PreviewText = "Temp 1"
        };
        var unpinned2 = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Temp 2",
            PreviewText = "Temp 2"
        };

        await service.AddItemAsync(pinned);
        await service.AddItemAsync(unpinned1);
        await service.AddItemAsync(unpinned2);

        // Pin the first item
        var pinnedId = service.GetHistory().First(i => i.PlainText == "Pinned Note").Id;
        service.PinItem(pinnedId, true);

        Assert.Equal(3, service.GetHistory().Count);

        // Purge unpinned items
        int purged = service.PurgeHistory(olderThanDays: 0, keepPinned: true);
        Assert.Equal(2, purged);

        var remaining = service.GetHistory();
        Assert.Single(remaining);
        Assert.Equal("Pinned Note", remaining[0].PlainText);
        Assert.True(remaining[0].IsPinned);
    }

    [Fact]
    public async Task ClipboardHistoryService_DeleteItem_RemovesSpecificItem()
    {
        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        var item1 = new ClipboardHistoryItem { Type = ClipboardItemType.PlainText, PlainText = "Keep Me", PreviewText = "Keep Me" };
        var item2 = new ClipboardHistoryItem { Type = ClipboardItemType.PlainText, PlainText = "Delete Me", PreviewText = "Delete Me" };

        await service.AddItemAsync(item1);
        await service.AddItemAsync(item2);

        var deleteId = service.GetHistory().First(i => i.PlainText == "Delete Me").Id;
        service.DeleteItem(deleteId);

        var remaining = service.GetHistory();
        Assert.Single(remaining);
        Assert.Equal("Keep Me", remaining[0].PlainText);
    }

    [Fact]
    public async Task ClipboardHistoryService_StorageCalculation_CalculatesFileSizes()
    {
        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        var item = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Storage Test Payload",
            PreviewText = "Storage Test Payload"
        };

        await service.AddItemAsync(item);

        long bytes = service.GetStorageUsageBytes();
        Assert.True(bytes > 0);
        Assert.Equal(bytes, service.GetTotalStorageBytes());
    }

    [Fact]
    public void ClipboardHistoryItem_FileList_DisplayTitle_FormatsSingleAndMultipleFiles()
    {
        // Single file
        var single = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"C:\Users\Documents\Report.docx"]
        };
        Assert.Equal("Report.docx", single.DisplayTitle);

        // Two files
        var two = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"C:\Users\Documents\Report.docx", @"C:\Users\Documents\Summary.xlsx"]
        };
        Assert.Equal("Report.docx, Summary.xlsx", two.DisplayTitle);

        // Three or more files
        var three = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"C:\Users\Documents\Report.docx", @"C:\Users\Documents\Summary.xlsx", @"C:\Users\Documents\Notes.txt", @"C:\Users\Documents\Data.csv"]
        };
        Assert.Equal("Report.docx, Summary.xlsx (+2 more)", three.DisplayTitle);
    }

    [Fact]
    public void ClipboardHistoryItem_FileList_DirectoryAndSummary_ResolvesDirectory()
    {
        // Same directory
        var sameDir = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"C:\Users\Documents\Report.docx", @"C:\Users\Documents\Summary.xlsx"]
        };
        Assert.Equal(@"C:\Users\Documents", sameDir.PrimaryDirectoryPath);
        Assert.Equal(@"2 files • C:\Users\Documents", sameDir.FilesSummaryText);

        // Different directories
        var diffDir = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"C:\FolderA\File1.txt", @"D:\FolderB\File2.txt"]
        };
        Assert.Null(diffDir.PrimaryDirectoryPath);
        Assert.Equal("2 files • 2 files across multiple locations", diffDir.FilesSummaryText);
    }

    [Fact]
    public void TrayIconService_FormatClipboardMenuText_FormatsCorrectly()
    {
        Assert.Equal("Clipboard History (Ctrl+Shift+V)", TriggerPoint.UI.Services.TrayIconService.FormatClipboardMenuText("Ctrl+Shift+V"));
        Assert.Equal("Clipboard History", TriggerPoint.UI.Services.TrayIconService.FormatClipboardMenuText(null));
        Assert.Equal("Clipboard History", TriggerPoint.UI.Services.TrayIconService.FormatClipboardMenuText(""));
    }

    [Fact]
    public void AppSettings_Normalize_SupportsUnlimitedAndCustomClipboardLimits()
    {
        var unlimited = new AppSettings
        {
            ClipboardMaxItems = 0,
            ClipboardMaxTotalStorageMb = 0,
            ClipboardRetentionDays = 0
        };
        unlimited.Normalize();

        Assert.Equal(0, unlimited.ClipboardMaxItems);
        Assert.Equal(0, unlimited.ClipboardMaxTotalStorageMb);
        Assert.Equal(0, unlimited.ClipboardRetentionDays);

        var validCustom = new AppSettings
        {
            ClipboardMaxItems = 1250,
            ClipboardMaxTotalStorageMb = 750,
            ClipboardRetentionDays = 365
        };
        validCustom.Normalize();

        Assert.Equal(1250, validCustom.ClipboardMaxItems);
        Assert.Equal(750, validCustom.ClipboardMaxTotalStorageMb);
        Assert.Equal(365, validCustom.ClipboardRetentionDays);

        var outOfBounds = new AppSettings
        {
            ClipboardMaxItems = 2,
            ClipboardMaxTotalStorageMb = 4,
            ClipboardRetentionDays = -10
        };
        outOfBounds.Normalize();

        Assert.Equal(5, outOfBounds.ClipboardMaxItems);
        Assert.Equal(10, outOfBounds.ClipboardMaxTotalStorageMb);
        Assert.Equal(1, outOfBounds.ClipboardRetentionDays);

        var upperBounds = new AppSettings
        {
            ClipboardMaxItems = 99999,
            ClipboardMaxTotalStorageMb = 50000,
            ClipboardRetentionDays = 5000
        };
        upperBounds.Normalize();

        Assert.Equal(50000, upperBounds.ClipboardMaxItems);
        Assert.Equal(10240, upperBounds.ClipboardMaxTotalStorageMb);
        Assert.Equal(3650, upperBounds.ClipboardRetentionDays);
    }

    [Fact]
    public async Task ClipboardHistoryService_TotalStorageThreshold_EvictsOldestUnpinnedAndPreservesFavorites()
    {
        var settings = new AppSettings
        {
            ClipboardMaxItems = 100,
            ClipboardMaxTotalStorageMb = 10,
            ClipboardRetentionDays = 30
        };
        await _configRepo.SaveSettingsAsync(settings);
        _appPaths.EnsureDirectoriesCreated();

        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        string CreateDummyClipFile(string name, int bytesCount)
        {
            string path = Path.Combine(_appPaths.ClipboardClipsDirectory, name);
            File.WriteAllBytes(path, new byte[bytesCount]);
            return path;
        }

        string oldPath = CreateDummyClipFile("old.png", 4_500_000);
        string pinnedPath = CreateDummyClipFile("pinned.png", 6_000_000);
        string midPath = CreateDummyClipFile("mid.png", 3_500_000);
        string newPath = CreateDummyClipFile("new.png", 3_500_000);

        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.Image,
            ImagePath = oldPath,
            ImageWidth = 100,
            ImageHeight = 100,
            SizeBytes = 4_500_000,
            PreviewText = "Old Image"
        });
        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.Image,
            ImagePath = pinnedPath,
            ImageWidth = 101,
            ImageHeight = 101,
            SizeBytes = 6_000_000,
            IsPinned = true,
            PreviewText = "Favorite Image"
        });
        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.Image,
            ImagePath = midPath,
            ImageWidth = 102,
            ImageHeight = 102,
            SizeBytes = 3_500_000,
            PreviewText = "Mid Image"
        });
        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.Image,
            ImagePath = newPath,
            ImageWidth = 103,
            ImageHeight = 103,
            SizeBytes = 3_500_000,
            PreviewText = "New Image"
        });

        var remaining = service.GetHistory();
        Assert.DoesNotContain(remaining, i => i.PreviewText == "Old Image");
        Assert.False(File.Exists(oldPath));

        Assert.Contains(remaining, i => i.PreviewText == "Favorite Image" && i.IsPinned);
        Assert.True(File.Exists(pinnedPath));

        Assert.Contains(remaining, i => i.PreviewText == "Mid Image");
        Assert.Contains(remaining, i => i.PreviewText == "New Image");
    }

    [Fact]
    public async Task ClipboardHistoryService_UnlimitedClipCount_WithStorageThreshold_EnforcesStorageOnly()
    {
        var settings = new AppSettings
        {
            ClipboardMaxItems = 0, // Unlimited clip count
            ClipboardMaxTotalStorageMb = 10,
            ClipboardRetentionDays = 0
        };
        await _configRepo.SaveSettingsAsync(settings);

        var service = new ClipboardHistoryService(_appPaths, _configRepo);
        string smallPayload = new string('A', 2048);

        // Add more than legacy default (50) small clips; all should be kept while well under 10 MB
        for (int i = 0; i < 65; i++)
        {
            await service.AddItemAsync(new ClipboardHistoryItem
            {
                Type = ClipboardItemType.PlainText,
                PlainText = $"{i}_{smallPayload}",
                PreviewText = $"Small #{i}",
                SizeBytes = 2048
            });
        }

        Assert.Equal(65, service.GetHistory().Count);

        // Now add three 4 MB payloads (~12 MB + 65 small clips > 10 MB budget)
        for (int i = 0; i < 3; i++)
        {
            await service.AddItemAsync(new ClipboardHistoryItem
            {
                Type = ClipboardItemType.PlainText,
                PlainText = $"Large_{i}",
                PreviewText = $"Large #{i}",
                SizeBytes = 4_000_000
            });
        }

        var remaining = service.GetHistory();
        long remainingUnpinnedBytes = remaining
            .Where(i => !i.IsPinned)
            .Sum(ClipboardHistoryService.EstimateItemStorageBytes);

        Assert.True(remainingUnpinnedBytes <= 10L * 1024L * 1024L);
        Assert.Contains(remaining, i => i.PreviewText == "Large #2");
        Assert.DoesNotContain(remaining, i => i.PreviewText == "Small #0");
    }

    [Fact]
    public async Task ClipboardHistoryService_FileListItem_DoesNotCountExternalFileSizeAgainstStorageQuota()
    {
        var settings = new AppSettings
        {
            ClipboardMaxItems = 100,
            ClipboardMaxTotalStorageMb = 10,
            ClipboardRetentionDays = 30
        };
        await _configRepo.SaveSettingsAsync(settings);

        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "First snippet",
            PreviewText = "First snippet",
            SizeBytes = 1024
        });

        var hugeFileList = new ClipboardHistoryItem
        {
            Type = ClipboardItemType.FileList,
            FilePaths = [@"D:\Media\UltraLargeArchive.iso"],
            PlainText = @"D:\Media\UltraLargeArchive.iso",
            PreviewText = "UltraLargeArchive.iso",
            SizeBytes = 20L * 1024L * 1024L * 1024L // 20 GB referenced file size on disk
        };

        Assert.True(ClipboardHistoryService.EstimateItemStorageBytes(hugeFileList) < 1024);

        await service.AddItemAsync(hugeFileList);

        var remaining = service.GetHistory();
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, i => i.PreviewText == "First snippet");
        Assert.Contains(remaining, i => i.PreviewText == "UltraLargeArchive.iso");
    }

    [Fact]
    public async Task ClipboardHistoryService_RetentionDaysZero_NeverExpiresItems()
    {
        var foreverSettings = new AppSettings
        {
            ClipboardMaxItems = 50,
            ClipboardMaxTotalStorageMb = 0,
            ClipboardRetentionDays = 0 // Forever
        };
        await _configRepo.SaveSettingsAsync(foreverSettings);

        var service = new ClipboardHistoryService(_appPaths, _configRepo);

        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Ancient Unpinned",
            PreviewText = "Ancient Unpinned",
            CapturedAt = DateTime.UtcNow.AddDays(-800),
            IsPinned = false
        });
        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Ancient Favorite",
            PreviewText = "Ancient Favorite",
            CapturedAt = DateTime.UtcNow.AddDays(-800),
            IsPinned = true
        });
        await service.AddItemAsync(new ClipboardHistoryItem
        {
            Type = ClipboardItemType.PlainText,
            PlainText = "Within One Year",
            PreviewText = "Within One Year",
            CapturedAt = DateTime.UtcNow.AddDays(-200),
            IsPinned = false
        });

        Assert.Equal(3, service.GetHistory().Count);

        // Switching to 1 year (365 days) expires the 800-day unpinned item while retaining 200-day and pinned items
        await _configRepo.SaveSettingsAsync(new AppSettings
        {
            ClipboardMaxItems = 50,
            ClipboardMaxTotalStorageMb = 0,
            ClipboardRetentionDays = 365
        });
        service.ReloadSettings();

        var afterOneYearRule = service.GetHistory();
        Assert.Equal(2, afterOneYearRule.Count);
        Assert.DoesNotContain(afterOneYearRule, i => i.PlainText == "Ancient Unpinned");
        Assert.Contains(afterOneYearRule, i => i.PlainText == "Ancient Favorite");
        Assert.Contains(afterOneYearRule, i => i.PlainText == "Within One Year");
    }

    [Fact]
    public async Task ClipboardHistoryService_ReloadSettings_ImmediatelyPrunesWhenLimitsLowered()
    {
        var initial = new AppSettings
        {
            ClipboardMaxItems = 100,
            ClipboardMaxTotalStorageMb = 0,
            ClipboardRetentionDays = 30
        };
        await _configRepo.SaveSettingsAsync(initial);

        var service = new ClipboardHistoryService(_appPaths, _configRepo);
        for (int i = 0; i < 10; i++)
        {
            await service.AddItemAsync(new ClipboardHistoryItem
            {
                Type = ClipboardItemType.PlainText,
                PlainText = $"Clip {i}",
                PreviewText = $"Clip {i}",
                SizeBytes = 200
            });
        }
        Assert.Equal(10, service.GetHistory().Count);

        bool historyChangedRaised = false;
        service.HistoryChanged += (_, _) => historyChangedRaised = true;

        await _configRepo.SaveSettingsAsync(new AppSettings
        {
            ClipboardMaxItems = 5,
            ClipboardMaxTotalStorageMb = 0,
            ClipboardRetentionDays = 30
        });
        service.ReloadSettings();

        var remaining = service.GetHistory();
        Assert.True(historyChangedRaised);
        Assert.Equal(5, remaining.Count);
        Assert.Equal("Clip 9", remaining[0].PlainText);
        Assert.Equal("Clip 5", remaining[^1].PlainText);
    }
}
