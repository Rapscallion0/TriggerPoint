using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TriggerPoint.Core.Contracts;
using TriggerPoint.Core.Models;
using TriggerPoint.Infrastructure.Services;
using TriggerPoint.UI.Views;
using Xunit;

namespace TriggerPoint.Tests;

public class CommandPaletteEnhancementsTests
{
    private class DummyExecutor : IActionExecutor
    {
        public Task ExecuteAsync(TriggerItem item, ExecutionOverride executionOverride = ExecutionOverride.Standard, IntPtr? targetHwnd = null) => Task.CompletedTask;
    }

    private class DummyServiceManager : IWindowsServiceManager
    {
        public List<WindowsServiceItem> Services { get; set; } = [];
        public IReadOnlyList<WindowsServiceItem> GetServices() => Services;
        public WindowsServiceStatus GetServiceStatus(string serviceName) => WindowsServiceStatus.Running;
        public Task<ServiceOperationResult> StartServiceAsync(string serviceName, bool runAsAdmin = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default) => Task.FromResult(new ServiceOperationResult(true, "", WindowsServiceStatus.Running));
        public Task<ServiceOperationResult> StopServiceAsync(string serviceName, bool runAsAdmin = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default) => Task.FromResult(new ServiceOperationResult(true, "", WindowsServiceStatus.Stopped));
        public Task<ServiceOperationResult> RestartServiceAsync(string serviceName, bool runAsAdmin = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default) => Task.FromResult(new ServiceOperationResult(true, "", WindowsServiceStatus.Running));
        public Task<ServiceOperationResult> ToggleServiceAsync(string serviceName, bool runAsAdmin = false, int timeoutSeconds = 30, CancellationToken cancellationToken = default) => Task.FromResult(new ServiceOperationResult(true, "", WindowsServiceStatus.Running));
    }

    private class InMemoryClipboardService : IClipboardHistoryService
    {
        public List<ClipboardHistoryItem> History { get; set; } = [];
        public void Start(IntPtr windowHandle) { }
        public void Stop() { }
        public bool IsRunning => true;
        public void ReloadSettings() { }
        public IReadOnlyList<ClipboardHistoryItem> GetHistory() => History;
        public Task AddItemAsync(ClipboardHistoryItem item) => Task.CompletedTask;
        public void PinItem(Guid id, bool isPinned)
        {
            var item = History.FirstOrDefault(x => x.Id == id);
            if (item != null) item.IsPinned = isPinned;
        }
        public void TogglePin(Guid id)
        {
            var item = History.FirstOrDefault(x => x.Id == id);
            if (item != null) item.IsPinned = !item.IsPinned;
        }
        public void DeleteItem(Guid id) => History.RemoveAll(x => x.Id == id);
        public void ClearHistory() => History.Clear();
        public int PurgeHistory(int? olderThanDays = null, int? keepCount = null, bool keepPinned = true) => 0;
        public long GetStorageUsageBytes() => 0;
        public long GetTotalStorageBytes() => 0;
        public void HandleClipboardUpdateMessage() { }
        public Task<bool> PasteItemAsync(ClipboardHistoryItem item, bool pasteAsPlainText, IntPtr? targetHwnd = null) => Task.FromResult(true);
        public event EventHandler? HistoryChanged { add { } remove { } }
        public void Dispose() { }
    }

    private class FakeSettingsRepository : IConfigRepository
    {
        public AppSettings Settings { get; set; } = new();
        public int SaveSettingsCount { get; private set; }

        public Task<IReadOnlyList<TriggerItem>> LoadAsync() => Task.FromResult<IReadOnlyList<TriggerItem>>([]);
        public Task SaveAsync(IEnumerable<TriggerItem> items) => Task.CompletedTask;
        public Task<AppSettings> LoadSettingsAsync() => Task.FromResult(Settings.Clone());
        public Task SaveSettingsAsync(AppSettings settings)
        {
            Settings = settings.Clone();
            SaveSettingsCount++;
            return Task.CompletedTask;
        }
        public Task InitializeSetupAsync(ThemePreference theme, bool installStarterPack) => Task.CompletedTask;
        public Task<string?> CreatePreUpgradeBackupAsync(string oldVersion, string newVersion) => Task.FromResult<string?>(null);
        public Task ExportPackageAsync(string filePath, ConfigurationBackupPackage package) => Task.CompletedTask;
        public Task<ConfigurationBackupPackage> ReadPackageAsync(string filePath) => Task.FromResult(new ConfigurationBackupPackage());
        public Task<IReadOnlyList<RecycleBinItem>> LoadRecycleBinAsync() => Task.FromResult<IReadOnlyList<RecycleBinItem>>([]);
        public Task SaveRecycleBinAsync(IEnumerable<RecycleBinItem> items) => Task.CompletedTask;
        public Task MoveToRecycleBinAsync(IEnumerable<TriggerItem> items, IReadOnlyList<TriggerItem> allItems) => Task.CompletedTask;
        public Task MoveToRecycleBinAsync(TriggerItem item, IReadOnlyList<TriggerItem> allItems) => Task.CompletedTask;
        public Task<IReadOnlyList<TriggerItem>> RestoreFromRecycleBinAsync(IEnumerable<Guid> recycleBinItemIds) => Task.FromResult<IReadOnlyList<TriggerItem>>([]);
        public Task<TriggerItem?> RestoreFromRecycleBinAsync(Guid recycleBinItemId) => Task.FromResult<TriggerItem?>(null);
        public Task PermanentlyDeleteFromRecycleBinAsync(IEnumerable<Guid> recycleBinItemIds) => Task.CompletedTask;
        public Task PermanentlyDeleteFromRecycleBinAsync(Guid recycleBinItemId) => Task.CompletedTask;
        public Task EmptyRecycleBinAsync() => Task.CompletedTask;
        public Task PurgeRecycleBinAsync(int retentionDays) => Task.CompletedTask;
        public string ConfigFilePath => string.Empty;
        public string BackupFilePath => string.Empty;
        public string AppSettingsFilePath => string.Empty;
        public string RecycleBinFilePath => string.Empty;
    }

    private static void EnsureApplicationAndThemeResources()
    {
        if (Application.Current == null)
        {
            new Application();
        }

        if (!Application.Current!.Resources.MergedDictionaries.Any(d => d.Source?.OriginalString?.Contains("ThemeResources.xaml") == true))
        {
            Application.Current!.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TriggerPoint;component/Theme/ThemeResources.xaml", UriKind.Absolute)
            });
        }
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? caughtEx = null;
        var thread = new Thread(() =>
        {
            try
            {
                EnsureApplicationAndThemeResources();
                action();
            }
            catch (Exception ex)
            {
                caughtEx = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join(10000);

        if (caughtEx != null)
        {
            throw new InvalidOperationException($"STA test failed: {caughtEx.Message}", caughtEx);
        }
    }

    [Fact]
    public void EscapeKey_ClearsSearchTextFirst_ThenClosesOnSecondPress()
    {
        RunOnStaThread(() =>
        {
            var view = new CommandPaletteView([], new DummyExecutor(), repository: null, serviceManager: new DummyServiceManager(), clipboardService: new InMemoryClipboardService());
            bool closed = false;
            view.Closed += (_, _) => closed = true;

            Assert.Equal(Visibility.Collapsed, view.ClearSearchBtn.Visibility);

            view.SearchTextBox.Text = "notepad";
            Assert.Equal(Visibility.Visible, view.ClearSearchBtn.Visibility);

            using var hwnd = new HwndSource(0, 0, 0, 0, 0, "", IntPtr.Zero);
            var esc1 = new KeyEventArgs(Keyboard.PrimaryDevice, hwnd, 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            view.RaiseEvent(esc1);

            Assert.True(esc1.Handled);
            Assert.False(closed);
            Assert.Equal(string.Empty, view.SearchTextBox.Text);
            Assert.Equal(Visibility.Collapsed, view.ClearSearchBtn.Visibility);

            var esc2 = new KeyEventArgs(Keyboard.PrimaryDevice, hwnd, 0, Key.Escape)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
            view.RaiseEvent(esc2);

            Assert.True(esc2.Handled);
            Assert.True(closed);
        });
    }

    [Fact]
    public void ClearSearchButton_Click_ClearsSearchText()
    {
        RunOnStaThread(() =>
        {
            var view = new CommandPaletteView([], new DummyExecutor(), repository: null, serviceManager: new DummyServiceManager(), clipboardService: new InMemoryClipboardService());
            view.SearchTextBox.Text = "chrome";
            Assert.Equal(Visibility.Visible, view.ClearSearchBtn.Visibility);

            view.ClearSearchBtn.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

            Assert.Equal(string.Empty, view.SearchTextBox.Text);
            Assert.Equal(Visibility.Collapsed, view.ClearSearchBtn.Visibility);
            view.Close();
        });
    }

    [Fact]
    public void ServiceFavorites_TogglePersistsAndGroupsFavoritesAtTop()
    {
        RunOnStaThread(() =>
        {
            var repo = new FakeSettingsRepository();
            var svcMgr = new DummyServiceManager
            {
                Services =
                [
                    new WindowsServiceItem { ServiceName = "AlphaSvc", DisplayName = "Alpha Service", Status = WindowsServiceStatus.Running },
                    new WindowsServiceItem { ServiceName = "ZuluSvc", DisplayName = "Zulu Service", Status = WindowsServiceStatus.Stopped }
                ]
            };

            var view = new CommandPaletteView(
                [],
                new DummyExecutor(),
                repository: repo,
                serviceManager: svcMgr,
                clipboardService: new InMemoryClipboardService(),
                initialFilter: CommandPaletteFilterType.Service);

            view.FilterResults();
            var initial = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.ToList();
            Assert.DoesNotContain(initial, x => x.IsSectionHeader);

            view.ToggleServiceFavorite(svcMgr.Services[1]);

            Assert.True(svcMgr.Services[1].IsFavorite);
            Assert.False(svcMgr.Services[0].IsFavorite);

            var grouped = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.ToList();
            Assert.Equal(4, grouped.Count);
            Assert.True(grouped[0].IsSectionHeader);
            Assert.Equal("FAVORITES (1)", grouped[0].SectionHeaderText);
            Assert.Equal("ZuluSvc", grouped[1].ServiceItem?.ServiceName);
            Assert.True(grouped[2].IsSectionHeader);
            Assert.Equal("ALL SERVICES (1)", grouped[2].SectionHeaderText);
            Assert.Equal("AlphaSvc", grouped[3].ServiceItem?.ServiceName);

            // Wait briefly for background SaveSettingsAsync to complete
            for (int i = 0; i < 20 && repo.SaveSettingsCount == 0; i++)
            {
                Thread.Sleep(25);
            }
            Assert.Contains("ZuluSvc", repo.Settings.FavoriteServices);

            // Toggle off and verify empty headers disappear
            view.ToggleServiceFavorite(svcMgr.Services[1]);
            Assert.False(svcMgr.Services[1].IsFavorite);
            var ungrouped = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.ToList();
            Assert.DoesNotContain(ungrouped, x => x.IsSectionHeader);

            view.Close();
        });
    }

    [Fact]
    public void ClipboardFavorites_UnifiedWithPinned_GroupsFavoritesAtTop()
    {
        RunOnStaThread(() =>
        {
            var clip1 = new ClipboardHistoryItem { Id = Guid.NewGuid(), PreviewText = "First Clip", PlainText = "First Clip", CapturedAt = DateTime.UtcNow.AddMinutes(-1) };
            var clip2 = new ClipboardHistoryItem { Id = Guid.NewGuid(), PreviewText = "Older Clip", PlainText = "Older Clip", CapturedAt = DateTime.UtcNow.AddMinutes(-10) };

            var clipSvc = new InMemoryClipboardService { History = [clip1, clip2] };
            var view = new CommandPaletteView(
                [],
                new DummyExecutor(),
                repository: null,
                serviceManager: new DummyServiceManager(),
                clipboardService: clipSvc,
                initialFilter: CommandPaletteFilterType.Clipboard);

            view.FilterResults();
            view.ToggleClipboardFavorite(clip2);

            Assert.True(clip2.IsPinned);
            var grouped = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.ToList();
            Assert.Equal(4, grouped.Count);
            Assert.True(grouped[0].IsSectionHeader);
            Assert.Equal("FAVORITES (1)", grouped[0].SectionHeaderText);
            Assert.Equal(clip2.Id, grouped[1].ClipboardItem?.Id);
            Assert.True(grouped[1].IsFavorite);
            Assert.True(grouped[2].IsSectionHeader);
            Assert.Equal("RECENT CLIPS (1)", grouped[2].SectionHeaderText);
            Assert.Equal(clip1.Id, grouped[3].ClipboardItem?.Id);

            view.Close();
        });
    }

    [Fact]
    public void ServicePortResolver_DecodeNetworkPort_AndFormatPorts()
    {
        // Port 80 = 0x0050 -> network byte order DWORD is 0x5000
        Assert.Equal(80, ServicePortResolver.DecodeNetworkPort(0x5000));
        // Port 443 = 0x01BB -> network byte order DWORD is 0xBB01
        Assert.Equal(443, ServicePortResolver.DecodeNetworkPort(0xBB01));
        // Port 1433 = 0x0599 -> network byte order DWORD is 0x9905
        Assert.Equal(1433, ServicePortResolver.DecodeNetworkPort(0x9905));

        var portsByPid = new Dictionary<int, List<int>>
        {
            [101] = [443, 80, 443, 8080],
            [202] = [135]
        };
        var pidCounts = new Dictionary<int, int>
        {
            [101] = 1,
            [202] = 4
        };

        var dedicated = ServicePortResolver.BuildPortsForPid(101, portsByPid, pidCounts);
        Assert.Equal([80, 443, 8080], dedicated.Select(p => p.Port));
        Assert.All(dedicated, p => Assert.False(p.IsSharedProcess));
        Assert.Equal(":80, :443 (+1)", WindowsServiceItem.FormatPortsCompact(dedicated));
        Assert.Equal("TCP 80, 443, 8080", WindowsServiceItem.FormatPortsDetail(dedicated));

        var shared = ServicePortResolver.BuildPortsForPid(202, portsByPid, pidCounts);
        Assert.Single(shared);
        Assert.True(shared[0].IsSharedProcess);
        Assert.Equal(":135", WindowsServiceItem.FormatPortsCompact(shared));
        Assert.Equal("TCP 135 (shared host process)", WindowsServiceItem.FormatPortsDetail(shared));
    }

    [Fact]
    public void ServiceSearch_MatchesListeningPortNumber()
    {
        RunOnStaThread(() =>
        {
            var svcMgr = new DummyServiceManager
            {
                Services =
                [
                    new WindowsServiceItem
                    {
                        ServiceName = "W3SVC",
                        DisplayName = "World Wide Web Publishing Service",
                        Status = WindowsServiceStatus.Running,
                        ListeningPorts = [new ServiceListeningPort(80), new ServiceListeningPort(443)]
                    },
                    new WindowsServiceItem
                    {
                        ServiceName = "MSSQLSERVER",
                        DisplayName = "SQL Server (MSSQLSERVER)",
                        Status = WindowsServiceStatus.Running,
                        ListeningPorts = [new ServiceListeningPort(1433)]
                    }
                ]
            };

            var view = new CommandPaletteView(
                [],
                new DummyExecutor(),
                repository: null,
                serviceManager: svcMgr,
                clipboardService: new InMemoryClipboardService(),
                initialFilter: CommandPaletteFilterType.Service);

            view.SearchTextBox.Text = ":443";
            var match443 = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.Where(x => x.IsServiceItem).ToList();
            Assert.Single(match443);
            Assert.Equal("W3SVC", match443[0].ServiceItem?.ServiceName);

            view.SearchTextBox.Text = "1433";
            var all1433 = (view.ResultsListBox.ItemsSource as IEnumerable<PaletteItemViewModel>)!.Where(x => x.IsSelectable).ToList();
            var svc1433 = all1433.Where(x => x.IsServiceItem).ToList();
            Assert.Single(svc1433);
            Assert.Equal("MSSQLSERVER", all1433[0].ServiceItem?.ServiceName);

            view.Close();
        });
    }
}
