using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.ServiceProcess;
using System.Threading.Tasks;
using Serilog;
using TriggerPoint.Core.Contracts;
using TriggerPoint.Core.Models;

namespace TriggerPoint.Infrastructure.Services;

public class WindowsServiceManager : IWindowsServiceManager
{
    private readonly ILogger _logger = Log.ForContext<WindowsServiceManager>();
    private readonly object _cacheLock = new();
    private IReadOnlyList<WindowsServiceItem>? _cachedServices;
    private DateTime _cacheTimestampUtc = DateTime.MinValue;
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    public static bool IsRunningElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public bool TryGetCachedServices(out IReadOnlyList<WindowsServiceItem>? services)
    {
        lock (_cacheLock)
        {
            services = _cachedServices;
            return services != null;
        }
    }

    public void InvalidateCache()
    {
        lock (_cacheLock)
        {
            _cachedServices = null;
            _cacheTimestampUtc = DateTime.MinValue;
        }
    }

    public IReadOnlyList<WindowsServiceItem> GetServices()
    {
        lock (_cacheLock)
        {
            if (_cachedServices != null && DateTime.UtcNow - _cacheTimestampUtc < CacheTtl)
            {
                return _cachedServices;
            }
        }

        var result = new List<WindowsServiceItem>();
        try
        {
            var (servicePids, servicePorts) = ServicePortResolver.ResolveAllServicePorts();
            var controllers = ServiceController.GetServices();
            foreach (var sc in controllers)
            {
                using (sc)
                {
                    string startType = ReadStartTypeFromRegistry(sc.ServiceName);
                    bool canStop = sc.Status == ServiceControllerStatus.Running;
                    bool canPause = false;
                    bool canShutdown = false;

                    int pid = servicePids.GetValueOrDefault(sc.ServiceName, 0);
                    IReadOnlyList<ServiceListeningPort> listeningPorts =
                        servicePorts.TryGetValue(sc.ServiceName, out var ports) ? ports : [];

                    result.Add(new WindowsServiceItem
                    {
                        ServiceName = sc.ServiceName,
                        DisplayName = string.IsNullOrWhiteSpace(sc.DisplayName) ? sc.ServiceName : sc.DisplayName,
                        Status = (WindowsServiceStatus)(int)sc.Status,
                        StartType = startType,
                        CanStop = canStop,
                        CanPauseAndContinue = canPause,
                        CanShutdown = canShutdown,
                        ProcessId = pid,
                        ListeningPorts = listeningPorts
                    });
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to enumerate Windows services.");
        }

        var ordered = result.OrderBy(s => s.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        lock (_cacheLock)
        {
            _cachedServices = ordered;
            _cacheTimestampUtc = DateTime.UtcNow;
        }
        return ordered;
    }

    private static string ReadStartTypeFromRegistry(string serviceName)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", false);
            if (key?.GetValue("Start") is int startVal)
            {
                return startVal switch
                {
                    0 => "Boot",
                    1 => "System",
                    2 => "Automatic",
                    3 => "Manual",
                    4 => "Disabled",
                    _ => "Automatic"
                };
            }
        }
        catch { }
        return "Automatic";
    }

    public WindowsServiceStatus GetServiceStatus(string serviceName)
    {
        return GetCurrentStatus(serviceName);
    }

    public async Task<ServiceOperationResult> StartServiceAsync(
        string serviceName, 
        bool runAsAdmin = false, 
        int timeoutSeconds = 30, 
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return new ServiceOperationResult(false, "Service name cannot be empty.", WindowsServiceStatus.Unknown);

        int timeout = timeoutSeconds > 0 ? timeoutSeconds : 30;

        if (!runAsAdmin && IsRunningElevated())
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Running)
                {
                    return new ServiceOperationResult(true, $"Service '{serviceName}' is already running.", WindowsServiceStatus.Running);
                }

                sc.Start();
                await WaitForStatusWithCancellationAsync(sc, ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeout), cancellationToken);
                InvalidateCache();
                return new ServiceOperationResult(true, $"Service '{serviceName}' started successfully.", (WindowsServiceStatus)(int)sc.Status);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Direct start of service '{ServiceName}' failed; attempting elevated fallback.", serviceName);
            }
        }

        return await ExecuteElevatedServiceCommandAsync(serviceName, "start", timeout, cancellationToken);
    }

    public async Task<ServiceOperationResult> StopServiceAsync(
        string serviceName, 
        bool runAsAdmin = false, 
        int timeoutSeconds = 30, 
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return new ServiceOperationResult(false, "Service name cannot be empty.", WindowsServiceStatus.Unknown);

        int timeout = timeoutSeconds > 0 ? timeoutSeconds : 30;

        if (!runAsAdmin && IsRunningElevated())
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Stopped)
                {
                    return new ServiceOperationResult(true, $"Service '{serviceName}' is already stopped.", WindowsServiceStatus.Stopped);
                }

                if (!sc.CanStop)
                {
                    return new ServiceOperationResult(false, $"Service '{serviceName}' does not accept stop control.", (WindowsServiceStatus)(int)sc.Status);
                }

                sc.Stop();
                await WaitForStatusWithCancellationAsync(sc, ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeout), cancellationToken);
                InvalidateCache();
                return new ServiceOperationResult(true, $"Service '{serviceName}' stopped successfully.", (WindowsServiceStatus)(int)sc.Status);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Direct stop of service '{ServiceName}' failed; attempting elevated fallback.", serviceName);
            }
        }

        return await ExecuteElevatedServiceCommandAsync(serviceName, "stop", timeout, cancellationToken);
    }

    public async Task<ServiceOperationResult> RestartServiceAsync(
        string serviceName, 
        bool runAsAdmin = false, 
        int timeoutSeconds = 30, 
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return new ServiceOperationResult(false, "Service name cannot be empty.", WindowsServiceStatus.Unknown);

        int timeout = timeoutSeconds > 0 ? timeoutSeconds : 30;

        if (!runAsAdmin && IsRunningElevated())
        {
            try
            {
                using var sc = new ServiceController(serviceName);
                if (sc.Status == ServiceControllerStatus.Running)
                {
                    sc.Stop();
                    await WaitForStatusWithCancellationAsync(sc, ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(timeout), cancellationToken);
                }

                sc.Start();
                await WaitForStatusWithCancellationAsync(sc, ServiceControllerStatus.Running, TimeSpan.FromSeconds(timeout), cancellationToken);
                InvalidateCache();
                return new ServiceOperationResult(true, $"Service '{serviceName}' restarted successfully.", (WindowsServiceStatus)(int)sc.Status);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Direct restart of service '{ServiceName}' failed; attempting elevated fallback.", serviceName);
            }
        }

        return await ExecuteElevatedServiceCommandAsync(serviceName, "restart", timeout, cancellationToken);
    }

    public async Task<ServiceOperationResult> ToggleServiceAsync(
        string serviceName, 
        bool runAsAdmin = false, 
        int timeoutSeconds = 30, 
        CancellationToken cancellationToken = default)
    {
        var status = GetCurrentStatus(serviceName);
        if (status == WindowsServiceStatus.Running || status == WindowsServiceStatus.StartPending)
        {
            return await StopServiceAsync(serviceName, runAsAdmin, timeoutSeconds, cancellationToken);
        }
        else
        {
            return await StartServiceAsync(serviceName, runAsAdmin, timeoutSeconds, cancellationToken);
        }
    }

    private static async Task WaitForStatusWithCancellationAsync(
        ServiceController sc,
        ServiceControllerStatus desiredStatus,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sc.Refresh();
            if (sc.Status == desiredStatus) return;
            await Task.Delay(250, cancellationToken);
        }
        sc.Refresh();
        if (sc.Status != desiredStatus)
        {
            throw new System.TimeoutException($"Service '{sc.ServiceName}' did not reach {desiredStatus} within {timeout.TotalSeconds:F0} seconds.");
        }
    }

    private async Task<ServiceOperationResult> ExecuteElevatedServiceCommandAsync(
        string serviceName, 
        string operation, 
        int timeoutSeconds, 
        CancellationToken cancellationToken)
    {
        try
        {
            ProcessStartInfo psi;
            if (operation.Equals("restart", StringComparison.OrdinalIgnoreCase))
            {
                psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c net stop \"{serviceName}\" & net start \"{serviceName}\"",
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
            }
            else
            {
                psi = new ProcessStartInfo
                {
                    FileName = "net.exe",
                    Arguments = $"{operation} \"{serviceName}\"",
                    Verb = "runas",
                    UseShellExecute = true,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
            }

            var proc = Process.Start(psi);
            if (proc == null)
            {
                return new ServiceOperationResult(false, "Failed to launch elevated service command.", GetCurrentStatus(serviceName));
            }

            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            try
            {
                await proc.WaitForExitAsync(linkedCts.Token);
            }
            catch (OperationCanceledException)
            {
                try { if (!proc.HasExited) proc.Kill(); } catch { }
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                return new ServiceOperationResult(false, $"Service '{serviceName}' {operation} timed out after {timeoutSeconds}s.", GetCurrentStatus(serviceName));
            }

            var newStatus = GetCurrentStatus(serviceName);
            bool success = proc.ExitCode == 0 ||
                (operation == "start" && newStatus == WindowsServiceStatus.Running) ||
                (operation == "stop" && newStatus == WindowsServiceStatus.Stopped) ||
                (operation == "restart" && newStatus == WindowsServiceStatus.Running);

            string msg = success
                ? $"Service '{serviceName}' {operation} completed successfully."
                : $"Service '{serviceName}' {operation} finished with exit code {proc.ExitCode}.";

            InvalidateCache();
            return new ServiceOperationResult(success, msg, newStatus);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // ERROR_CANCELLED (User cancelled UAC prompt)
            return new ServiceOperationResult(false, "Administrator elevation prompt was cancelled.", GetCurrentStatus(serviceName));
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to execute elevated service operation '{Operation}' for '{ServiceName}'.", operation, serviceName);
            return new ServiceOperationResult(false, $"Error executing {operation}: {ex.Message}", GetCurrentStatus(serviceName));
        }
    }

    private WindowsServiceStatus GetCurrentStatus(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return (WindowsServiceStatus)(int)sc.Status;
        }
        catch
        {
            return WindowsServiceStatus.Unknown;
        }
    }

    public WindowsServiceDetails? GetServiceDetails(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return null;

        try
        {
            using var sc = new ServiceController(serviceName);
            string displayName = sc.DisplayName;
            var status = (WindowsServiceStatus)(int)sc.Status;
            string startType = "Automatic";
            bool canStop = true;
            bool canPause = false;
            bool canShutdown = false;

            try { startType = sc.StartType.ToString(); } catch { }
            try { canStop = sc.CanStop; } catch { }
            try { canPause = sc.CanPauseAndContinue; } catch { }
            try { canShutdown = sc.CanShutdown; } catch { }

            string description = string.Empty;
            string binaryPath = string.Empty;
            string serviceAccount = string.Empty;

            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}", false);
                if (key != null)
                {
                    description = key.GetValue("Description") as string ?? string.Empty;
                    var rawImagePath = key.GetValue("ImagePath") as string ?? string.Empty;
                    binaryPath = !string.IsNullOrWhiteSpace(rawImagePath)
                        ? Environment.ExpandEnvironmentVariables(rawImagePath)
                        : string.Empty;
                    serviceAccount = key.GetValue("ObjectName") as string ?? string.Empty;

                    if (key.GetValue("DelayedAutoStart") is int delayed && delayed == 1 && startType.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
                    {
                        startType = "Automatic (Delayed Start)";
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Debug(ex, "Failed to read registry metadata for service '{ServiceName}'.", serviceName);
            }

            int processId = status == WindowsServiceStatus.Running
                ? ServicePortResolver.GetServiceProcessId(serviceName)
                : 0;

            if (processId == 0 && status == WindowsServiceStatus.Running && !string.IsNullOrWhiteSpace(binaryPath))
            {
                try
                {
                    string exeName = binaryPath.Trim('\"', ' ');
                    int spaceIdx = exeName.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                    if (spaceIdx > 0) exeName = exeName.Substring(0, spaceIdx + 4).Trim('\"');
                    string procName = System.IO.Path.GetFileNameWithoutExtension(exeName);
                    if (!string.Equals(procName, "svchost", StringComparison.OrdinalIgnoreCase))
                    {
                        var procs = Process.GetProcessesByName(procName);
                        if (procs.Length == 1) processId = procs[0].Id;
                    }
                }
                catch { }
            }

            IReadOnlyList<ServiceListeningPort> listeningPorts = [];
            if (processId > 0)
            {
                var runningPids = ServicePortResolver.GetRunningServiceProcessIds();
                var pidCounts = new Dictionary<int, int>();
                foreach (var p in runningPids.Values)
                {
                    pidCounts[p] = pidCounts.GetValueOrDefault(p, 0) + 1;
                }
                var tcpPortsByPid = ServicePortResolver.GetListeningTcpPortsByPid();
                listeningPorts = ServicePortResolver.BuildPortsForPid(processId, tcpPortsByPid, pidCounts);
            }

            return new WindowsServiceDetails
            {
                ServiceName = serviceName,
                DisplayName = string.IsNullOrWhiteSpace(displayName) ? serviceName : displayName,
                Status = status,
                StartType = startType,
                Description = description,
                BinaryPath = binaryPath,
                ServiceAccount = serviceAccount,
                ProcessId = processId,
                ListeningPorts = listeningPorts,
                CanStop = canStop,
                CanPauseAndContinue = canPause,
                CanShutdown = canShutdown
            };
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Failed to retrieve service details for '{ServiceName}'.", serviceName);
            return null;
        }
    }

    public void OpenServicesMsc(string? serviceName = null)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "services.msc",
                UseShellExecute = true
            });
            _logger.Information("Launched services.msc");
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to launch services.msc");
        }
    }
}
