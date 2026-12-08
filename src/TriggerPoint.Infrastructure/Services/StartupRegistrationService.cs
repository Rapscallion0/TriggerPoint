using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using Serilog;
using TriggerPoint.Core.Models;

namespace TriggerPoint.Infrastructure.Services;

public static class StartupRegistrationService
{
    private static readonly ILogger Logger = Log.ForContext(typeof(StartupRegistrationService));

    public const string StartupRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string StartupApprovedRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    public const string AppRegistryValueName = "TriggerPoint";
    public const string ScheduledTaskName = "TriggerPoint";

    public static bool IsRunAtStartupConfigured()
    {
        try
        {
            if (HasRegistryRunEntry(RegistryHive.CurrentUser) || HasRegistryRunEntry(RegistryHive.LocalMachine))
            {
                return true;
            }

            return DoesScheduledTaskExist();
        }
        catch
        {
            return false;
        }
    }

    public static bool DoesScheduledTaskExist()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{ScheduledTaskName}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            proc.WaitForExit(2000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static string? QueryScheduledTaskXml()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{ScheduledTaskName}\" /XML",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            var xml = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(3000);
            return proc.ExitCode == 0 ? xml : null;
        }
        catch
        {
            return null;
        }
    }

    public static string BuildScheduledTaskXml(string exePath, string arguments, string? userSid = null)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            throw new ArgumentException("Executable path cannot be empty.", nameof(exePath));
        }

        string effectiveSid = !string.IsNullOrWhiteSpace(userSid)
            ? userSid.Trim()
            : GetCurrentUserSid();

        string trimmedExe = exePath.Trim().Trim('\"');
        string quotedCommand = $"\"{trimmedExe}\"";
        string escapedCommand = SecurityElement.Escape(quotedCommand) ?? quotedCommand;
        string trimmedArgs = (arguments ?? string.Empty).Trim();
        string escapedArgs = SecurityElement.Escape(trimmedArgs) ?? trimmedArgs;
        string escapedUser = SecurityElement.Escape(effectiveSid) ?? effectiveSid;

        string argumentsElement = string.IsNullOrEmpty(escapedArgs)
            ? string.Empty
            : $"{Environment.NewLine}      <Arguments>{escapedArgs}</Arguments>";

        string userIdElement = string.IsNullOrEmpty(escapedUser)
            ? string.Empty
            : $"{Environment.NewLine}      <UserId>{escapedUser}</UserId>";

        string triggerUserIdElement = string.IsNullOrEmpty(escapedUser)
            ? string.Empty
            : $"{Environment.NewLine}      <UserId>{escapedUser}</UserId>";

        return $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <URI>\{ScheduledTaskName}</URI>
  </RegistrationInfo>
  <Triggers>
    <LogonTrigger>
      <Enabled>true</Enabled>{triggerUserIdElement}
    </LogonTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">{userIdElement}
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>HighestAvailable</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <AllowHardTerminate>false</AllowHardTerminate>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
    <IdleSettings>
      <StopOnIdleEnd>false</StopOnIdleEnd>
      <RestartOnIdle>false</RestartOnIdle>
    </IdleSettings>
    <AllowStartOnDemand>true</AllowStartOnDemand>
    <Enabled>true</Enabled>
    <Hidden>false</Hidden>
    <RunOnlyIfIdle>false</RunOnlyIfIdle>
    <WakeToRun>false</WakeToRun>
    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
    <Priority>7</Priority>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{escapedCommand}</Command>{argumentsElement}
    </Exec>
  </Actions>
</Task>";
    }

    public static bool ScheduledTaskNeedsRepair(string? currentTaskXml, string expectedExePath, string expectedArgs)
    {
        if (string.IsNullOrWhiteSpace(currentTaskXml))
        {
            return true;
        }

        // Task Scheduler defaults DisallowStartIfOnBatteries and StopIfGoingOnBatteries to true if omitted,
        // and defaults ExecutionTimeLimit to PT72H unless explicitly set to PT0S.
        if (!currentTaskXml.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", StringComparison.OrdinalIgnoreCase) ||
            !currentTaskXml.Contains("<StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>", StringComparison.OrdinalIgnoreCase) ||
            !currentTaskXml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(expectedExePath))
        {
            string cleanExe = expectedExePath.Trim().Trim('\"');
            if (!currentTaskXml.Contains(cleanExe, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (!string.IsNullOrWhiteSpace(expectedArgs))
        {
            string cleanArgs = expectedArgs.Trim();
            if (!currentTaskXml.Contains(cleanArgs, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static void ConfigureStartup(bool enable, bool runAsAdmin, bool startMinimized, string? exePath = null, bool allowUacPrompt = true)
    {
        try
        {
            exePath ??= Environment.ProcessPath;
            string args = BuildStartupArguments(startMinimized);

            if (enable && runAsAdmin)
            {
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    string? existingXml = QueryScheduledTaskXml();
                    bool needsTaskUpdate = ScheduledTaskNeedsRepair(existingXml, exePath, args);
                    bool hasHklmDuplicate = HasRegistryRunEntry(RegistryHive.LocalMachine);
                    if (needsTaskUpdate || hasHklmDuplicate)
                    {
                        ConfigureTaskSchedulerXmlStartup(exePath, args, clearHklmRunKey: true, allowUacPrompt: allowUacPrompt);
                    }
                }

                DeleteRegistryRunEntry(RegistryHive.CurrentUser);
                if (WindowsServiceManager.IsRunningElevated())
                {
                    DeleteRegistryRunEntry(RegistryHive.LocalMachine);
                }
                return;
            }

            if (DoesScheduledTaskExist())
            {
                DeleteScheduledTask(allowUacPrompt: allowUacPrompt);
            }

            if (enable)
            {
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true)
                                    ?? Registry.CurrentUser.CreateSubKey(StartupRegistryKey, true);
                    key?.SetValue(AppRegistryValueName, $"\"{exePath}\" {args}");
                    EnsureStartupApprovedEnabled();
                }
            }
            else
            {
                DeleteRegistryRunEntry(RegistryHive.CurrentUser);
            }

            // Clean duplicate/unwanted entry in HKLM if writable
            DeleteRegistryRunEntry(RegistryHive.LocalMachine);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to update Windows startup configuration.");
        }
    }

    public static void ReconcileStartupIfNeeded(AppSettings settings, bool isPortable)
    {
#if DEBUG
        // Never overwrite the installed startup configuration when debugging from source.
        return;
#else
        try
        {
            if (isPortable || settings == null) return;

            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) ||
                exePath.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
                exePath.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string expectedArgs = BuildStartupArguments(settings.StartMinimized);

            if (settings.RunAtStartup && settings.RunAsAdminAtStartup)
            {
                var currentXml = QueryScheduledTaskXml();
                bool needsTaskRepair = ScheduledTaskNeedsRepair(currentXml, exePath, expectedArgs);
                bool hasDuplicateRun = HasRegistryRunEntry(RegistryHive.CurrentUser) || HasRegistryRunEntry(RegistryHive.LocalMachine);

                if ((needsTaskRepair || hasDuplicateRun) && WindowsServiceManager.IsRunningElevated())
                {
                    Logger.Information("Reconciling elevated Windows startup configuration (TaskRepair={NeedsRepair}, DuplicateRun={HasDuplicate}).",
                        needsTaskRepair, hasDuplicateRun);
                    ConfigureStartup(true, true, settings.StartMinimized, exePath, allowUacPrompt: false);
                }
                else if (HasRegistryRunEntry(RegistryHive.CurrentUser))
                {
                    DeleteRegistryRunEntry(RegistryHive.CurrentUser);
                }
            }
            else if (settings.RunAtStartup && !settings.RunAsAdminAtStartup)
            {
                string expectedValue = $"\"{exePath}\" {expectedArgs}";
                string? currentHkcu = GetRegistryRunValue(RegistryHive.CurrentUser);
                if (!string.Equals(currentHkcu, expectedValue, StringComparison.OrdinalIgnoreCase))
                {
                    using var key = Registry.CurrentUser.OpenSubKey(StartupRegistryKey, true)
                                    ?? Registry.CurrentUser.CreateSubKey(StartupRegistryKey, true);
                    key?.SetValue(AppRegistryValueName, expectedValue);
                }
                EnsureStartupApprovedEnabled();
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to reconcile Windows startup configuration.");
        }
#endif
    }

    public static string BuildStartupArguments(bool startMinimized)
        => "--autostart" + (startMinimized ? " --minimized" : "");

    private static string GetCurrentUserSid()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User != null)
            {
                return identity.User.Value;
            }
        }
        catch { }

        return $"{Environment.UserDomainName}\\{Environment.UserName}";
    }

    private static void ConfigureTaskSchedulerXmlStartup(string exePath, string args, bool clearHklmRunKey, bool allowUacPrompt)
    {
        string xmlContent = BuildScheduledTaskXml(exePath, args);
        string tempXmlPath = Path.Combine(Path.GetTempPath(), $"TriggerPoint_Task_{Guid.NewGuid():N}.xml");

        try
        {
            File.WriteAllText(tempXmlPath, xmlContent, Encoding.Unicode);

            if (WindowsServiceManager.IsRunningElevated())
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = $"/Create /TN \"{ScheduledTaskName}\" /XML \"{tempXmlPath}\" /F",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(5000);

                if (clearHklmRunKey)
                {
                    DeleteRegistryRunEntry(RegistryHive.LocalMachine);
                }
            }
            else if (allowUacPrompt)
            {
                string regCleanupCmd = clearHklmRunKey
                    ? $" && reg.exe delete \"HKLM\\{StartupRegistryKey}\" /v \"{AppRegistryValueName}\" /f >nul 2>&1 & exit /b 0"
                    : string.Empty;

                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = $"/c \"schtasks.exe /Create /TN \\\"{ScheduledTaskName}\\\" /XML \\\"{tempXmlPath}\\\" /F{regCleanupCmd}\"",
                    CreateNoWindow = true,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(10000);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to configure XML Task Scheduler startup for TriggerPoint.");
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                {
                    File.Delete(tempXmlPath);
                }
            }
            catch { }
        }
    }

    private static void DeleteScheduledTask(bool allowUacPrompt)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Delete /TN \"{ScheduledTaskName}\" /F",
                CreateNoWindow = true,
                UseShellExecute = false
            };

            if (!WindowsServiceManager.IsRunningElevated())
            {
                if (!allowUacPrompt) return;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Hidden;
            }

            using var proc = Process.Start(psi);
            proc?.WaitForExit(5000);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Failed to delete Task Scheduler entry for TriggerPoint.");
        }
    }

    private static bool HasRegistryRunEntry(RegistryHive hive) =>
        !string.IsNullOrWhiteSpace(GetRegistryRunValue(hive));

    private static string? GetRegistryRunValue(RegistryHive hive)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var subKey = baseKey.OpenSubKey(StartupRegistryKey, false);
                var val = subKey?.GetValue(AppRegistryValueName) as string;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }
            catch { }
        }
        return null;
    }

    private static void DeleteRegistryRunEntry(RegistryHive hive)
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var subKey = baseKey.OpenSubKey(StartupRegistryKey, true);
                subKey?.DeleteValue(AppRegistryValueName, false);
            }
            catch { /* Ignore non-writable HKLM when un-elevated */ }
        }
    }

    private static void EnsureStartupApprovedEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupApprovedRegistryKey, true);
            if (key?.GetValue(AppRegistryValueName) is byte[] data && data.Length > 0 && data[0] != 0x02)
            {
                key.DeleteValue(AppRegistryValueName, false);
            }
        }
        catch { }
    }
}
