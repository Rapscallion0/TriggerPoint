using System;
using System.Collections.Generic;
using System.Linq;

namespace TriggerPoint.Core.Models;

public enum WindowsServiceStatus
{
    Unknown = 0,
    Stopped = 1,
    StartPending = 2,
    StopPending = 3,
    Running = 4,
    ContinuePending = 5,
    PausePending = 6,
    Paused = 7
}

public enum ServiceOperation
{
    Toggle = 0,
    Start = 1,
    Stop = 2,
    Restart = 3
}

public sealed record ServiceListeningPort(int Port, bool IsSharedProcess = false);

public sealed class WindowsServiceItem
{
    public string ServiceName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public WindowsServiceStatus Status { get; set; } = WindowsServiceStatus.Unknown;

    public string StatusText => Status switch
    {
        WindowsServiceStatus.Running => "Running",
        WindowsServiceStatus.Stopped => "Stopped",
        WindowsServiceStatus.Paused => "Paused",
        WindowsServiceStatus.StartPending => "Starting...",
        WindowsServiceStatus.StopPending => "Stopping...",
        WindowsServiceStatus.ContinuePending => "Continuing...",
        WindowsServiceStatus.PausePending => "Pausing...",
        _ => "Unknown"
    };

    public string StatusBadgeEmoji => Status switch
    {
        WindowsServiceStatus.Running => "🟢",
        WindowsServiceStatus.Stopped => "⚪",
        WindowsServiceStatus.Paused => "🟡",
        WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => "🔄",
        WindowsServiceStatus.StopPending or WindowsServiceStatus.PausePending => "⏳",
        _ => "⚪"
    };

    public string StartType { get; init; } = "Automatic";
    public bool CanStop { get; init; } = true;
    public bool CanPauseAndContinue { get; init; } = false;
    public bool CanShutdown { get; init; } = false;
    public int ProcessId { get; init; }
    public IReadOnlyList<ServiceListeningPort> ListeningPorts { get; init; } = [];
    public bool IsFavorite { get; set; }

    public bool HasListeningPorts => ListeningPorts != null && ListeningPorts.Count > 0;
    public string PortsCompactText => FormatPortsCompact(ListeningPorts);
    public string PortsDetailText => FormatPortsDetail(ListeningPorts);
    public string PortsCopyText => ListeningPorts == null || ListeningPorts.Count == 0
        ? string.Empty
        : string.Join(", ", ListeningPorts.Select(p => p.Port));

    public static string FormatPortsCompact(IReadOnlyList<ServiceListeningPort>? ports)
    {
        if (ports == null || ports.Count == 0) return string.Empty;
        if (ports.Count == 1) return $":{ports[0].Port}";
        if (ports.Count == 2) return $":{ports[0].Port}, :{ports[1].Port}";
        return $":{ports[0].Port}, :{ports[1].Port} (+{ports.Count - 2})";
    }

    public static string FormatPortsDetail(IReadOnlyList<ServiceListeningPort>? ports)
    {
        if (ports == null || ports.Count == 0) return "None";
        string joined = string.Join(", ", ports.Select(p => p.Port));
        bool anyShared = ports.Any(p => p.IsSharedProcess);
        return anyShared ? $"TCP {joined} (shared host process)" : $"TCP {joined}";
    }
}

public sealed class WindowsServiceDetails
{
    public string ServiceName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public WindowsServiceStatus Status { get; set; } = WindowsServiceStatus.Unknown;

    public string StatusText => Status switch
    {
        WindowsServiceStatus.Running => "Running",
        WindowsServiceStatus.Stopped => "Stopped",
        WindowsServiceStatus.Paused => "Paused",
        WindowsServiceStatus.StartPending => "Starting...",
        WindowsServiceStatus.StopPending => "Stopping...",
        WindowsServiceStatus.ContinuePending => "Continuing...",
        WindowsServiceStatus.PausePending => "Pausing...",
        _ => "Unknown"
    };

    public string StatusBadgeEmoji => Status switch
    {
        WindowsServiceStatus.Running => "🟢",
        WindowsServiceStatus.Stopped => "⚪",
        WindowsServiceStatus.Paused => "🟡",
        WindowsServiceStatus.StartPending or WindowsServiceStatus.ContinuePending => "🔄",
        WindowsServiceStatus.StopPending or WindowsServiceStatus.PausePending => "⏳",
        _ => "⚪"
    };

    public string StartType { get; init; } = "Automatic";
    public string Description { get; init; } = string.Empty;
    public string BinaryPath { get; init; } = string.Empty;
    public string ServiceAccount { get; init; } = string.Empty;
    public int ProcessId { get; init; } = 0;
    public IReadOnlyList<ServiceListeningPort> ListeningPorts { get; init; } = [];
    public string PortsDetailText => WindowsServiceItem.FormatPortsDetail(ListeningPorts);
    public bool CanStop { get; init; } = true;
    public bool CanPauseAndContinue { get; init; } = false;
    public bool CanShutdown { get; init; } = false;
}

public record ServiceOperationResult(bool Success, string Message, WindowsServiceStatus NewStatus);
