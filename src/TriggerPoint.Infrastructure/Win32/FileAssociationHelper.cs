using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using Serilog;

namespace TriggerPoint.Infrastructure.Win32;

public static class FileAssociationHelper
{
    private static readonly ILogger Logger = Log.ForContext(typeof(FileAssociationHelper));

    public const string ImportPackageArgPrefix = "--import-package";
    public const string PackageExtension = ".tppack";
    public const string ProgId = "TriggerPoint.Package";

    private const string ExtensionKey = @"Software\Classes\.tppack";
    private const string ProgIdKey = @"Software\Classes\TriggerPoint.Package";
    private const string OpenCommandKey = @"Software\Classes\TriggerPoint.Package\shell\open\command";
    private const string FriendlyTypeName = "TriggerPoint Action Package";
    private const string OpenVerbLabel = "Import into TriggerPoint";

    public static bool IsRegistered()
    {
        try
        {
            using var extKey = Registry.CurrentUser.OpenSubKey(ExtensionKey, false);
            if (extKey?.GetValue("") is not string mappedProgId ||
                !string.Equals(mappedProgId, ProgId, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            using var cmdKey = Registry.CurrentUser.OpenSubKey(OpenCommandKey, false);
            return cmdKey?.GetValue("") is string cmd && !string.IsNullOrWhiteSpace(cmd);
        }
        catch (Exception ex)
        {
            Logger.Warning(ex, "Error checking .tppack file association registration.");
            return false;
        }
    }

    public static bool Register(string? executablePath = null, bool isPortable = false)
    {
        try
        {
            executablePath ??= Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                Logger.Warning("Cannot register .tppack file association: Executable path not found.");
                return false;
            }

            string openCmd = isPortable
                ? $"cmd.exe /c \"if exist \\\"{executablePath}\\\" (start \\\"\\\" \\\"{executablePath}\\\" {ImportPackageArgPrefix} \\\"%1\\\") else (reg delete \\\"HKCU\\{ExtensionKey}\\\" /f & reg delete \\\"HKCU\\{ProgIdKey}\\\" /f)\""
                : $"\"{executablePath}\" {ImportPackageArgPrefix} \"%1\"";

            using (var extKey = Registry.CurrentUser.CreateSubKey(ExtensionKey, true))
            {
                if (extKey != null)
                {
                    extKey.SetValue("", ProgId);
                    extKey.SetValue("Content Type", "application/json");
                }
            }

            using (var progIdKey = Registry.CurrentUser.CreateSubKey(ProgIdKey, true))
            {
                if (progIdKey != null)
                {
                    progIdKey.SetValue("", FriendlyTypeName);
                    progIdKey.SetValue("TriggerPointTargetPath", executablePath);
                    progIdKey.SetValue("TriggerPointPortable", isPortable ? 1 : 0, RegistryValueKind.DWord);

                    using (var iconKey = progIdKey.CreateSubKey("DefaultIcon", true))
                    {
                        iconKey?.SetValue("", $"{executablePath},0");
                    }

                    using (var openKey = progIdKey.CreateSubKey(@"shell\open", true))
                    {
                        if (openKey != null)
                        {
                            openKey.SetValue("", OpenVerbLabel);
                            openKey.SetValue("Icon", $"{executablePath},0");

                            using var cmdKey = openKey.CreateSubKey("command", true);
                            cmdKey?.SetValue("", openCmd);
                        }
                    }
                }
            }

            NotifyShellAssociationChanged();
            Logger.Information("Successfully registered .tppack file association (IsPortable={IsPortable}).", isPortable);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to register .tppack file association.");
            return false;
        }
    }

    public static void ReconcileOrphanedRegistrations(string? currentExePath = null, bool isPortable = false)
    {
        try
        {
            if (!IsRegistered()) return;

            currentExePath ??= Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (string.IsNullOrWhiteSpace(currentExePath)) return;

            using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey, false);
            if (key == null) return;

            var targetPath = key.GetValue("TriggerPointTargetPath") as string;
            var wasPortable = (key.GetValue("TriggerPointPortable") as int? ?? 0) == 1;

            if (wasPortable || isPortable)
            {
                if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath) ||
                    !string.Equals(targetPath, currentExePath, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Information("Reconciling stale .tppack file association from {OldPath} to {NewPath}", targetPath, currentExePath);
                    Register(currentExePath, isPortable);
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, ".tppack file association reconciliation encountered an error.");
        }
    }

    public static bool Unregister()
    {
        try
        {
            using (var extKey = Registry.CurrentUser.OpenSubKey(ExtensionKey, false))
            {
                if (extKey?.GetValue("") is string mappedProgId &&
                    string.Equals(mappedProgId, ProgId, StringComparison.OrdinalIgnoreCase))
                {
                    Registry.CurrentUser.DeleteSubKeyTree(ExtensionKey, false);
                }
            }

            Registry.CurrentUser.DeleteSubKeyTree(ProgIdKey, false);
            NotifyShellAssociationChanged();

            Logger.Information("Successfully unregistered .tppack file association.");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to unregister .tppack file association.");
            return false;
        }
    }

    public static bool UnregisterPortableIntegrations()
    {
        try
        {
            if (!IsRegistered()) return true;

            using var key = Registry.CurrentUser.OpenSubKey(ProgIdKey, false);
            var wasPortable = (key?.GetValue("TriggerPointPortable") as int? ?? 0) == 1;
            if (wasPortable)
            {
                return Unregister();
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Debug(ex, "Failed to clean up portable .tppack file association.");
            return false;
        }
    }

    private static void NotifyShellAssociationChanged()
    {
        try
        {
            NativeMethods.SHChangeNotify(NativeMethods.SHCNE_ASSOCCHANGED, NativeMethods.SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
    }
}
