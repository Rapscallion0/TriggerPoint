using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using TriggerPoint.Core.Models;
using TriggerPoint.Infrastructure.Win32;

namespace TriggerPoint.Infrastructure.Services;

public static class ServicePortResolver
{
    public static int DecodeNetworkPort(uint rawPort) =>
        (int)(((rawPort & 0xFF) << 8) | ((rawPort >> 8) & 0xFF));

    public static IReadOnlyList<ServiceListeningPort> BuildPortsForPid(
        int pid,
        IReadOnlyDictionary<int, List<int>> tcpPortsByPid,
        IReadOnlyDictionary<int, int> pidServiceCounts)
    {
        if (pid <= 0 || !tcpPortsByPid.TryGetValue(pid, out var ports) || ports.Count == 0)
        {
            return [];
        }

        bool isShared = pidServiceCounts.TryGetValue(pid, out int count) && count > 1;
        return ports
            .Where(p => p > 0)
            .Distinct()
            .OrderBy(p => p)
            .Select(p => new ServiceListeningPort(p, isShared))
            .ToList();
    }

    public static Dictionary<string, int> GetRunningServiceProcessIds()
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        IntPtr scm = IntPtr.Zero;
        IntPtr buffer = IntPtr.Zero;

        try
        {
            scm = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_ENUMERATE_SERVICE);
            if (scm == IntPtr.Zero)
            {
                return result;
            }

            uint bufSize = 65536;
            buffer = Marshal.AllocHGlobal((int)bufSize);
            uint resumeHandle = 0;

            while (true)
            {
                bool ok = NativeMethods.EnumServicesStatusEx(
                    scm,
                    NativeMethods.SC_ENUM_PROCESS_INFO,
                    NativeMethods.SERVICE_WIN32,
                    NativeMethods.SERVICE_ACTIVE,
                    buffer,
                    bufSize,
                    out uint bytesNeeded,
                    out uint servicesReturned,
                    ref resumeHandle,
                    null);

                int err = ok ? 0 : Marshal.GetLastWin32Error();

                if (servicesReturned > 0)
                {
                    int entrySize = Marshal.SizeOf<NativeMethods.ENUM_SERVICE_STATUS_PROCESS>();
                    for (int i = 0; i < servicesReturned; i++)
                    {
                        var entryPtr = IntPtr.Add(buffer, i * entrySize);
                        var entry = Marshal.PtrToStructure<NativeMethods.ENUM_SERVICE_STATUS_PROCESS>(entryPtr);
                        int pid = (int)entry.ServiceStatusProcess.dwProcessId;
                        if (pid > 0 && entry.lpServiceName != IntPtr.Zero)
                        {
                            string? svcName = Marshal.PtrToStringUni(entry.lpServiceName);
                            if (!string.IsNullOrWhiteSpace(svcName))
                            {
                                result[svcName] = pid;
                            }
                        }
                    }
                }

                if (ok)
                {
                    break;
                }

                if (err == NativeMethods.ERROR_MORE_DATA && bytesNeeded > 0)
                {
                    if (bytesNeeded > bufSize)
                    {
                        Marshal.FreeHGlobal(buffer);
                        buffer = Marshal.AllocHGlobal((int)bytesNeeded);
                        bufSize = bytesNeeded;
                    }
                    continue;
                }

                break;
            }
        }
        catch
        {
            // Ignore restricted environment failures
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
            if (scm != IntPtr.Zero)
            {
                NativeMethods.CloseServiceHandle(scm);
            }
        }

        return result;
    }

    public static int GetServiceProcessId(string serviceName)
    {
        if (string.IsNullOrWhiteSpace(serviceName)) return 0;

        IntPtr scm = IntPtr.Zero;
        IntPtr svc = IntPtr.Zero;
        try
        {
            scm = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_ENUMERATE_SERVICE);
            if (scm == IntPtr.Zero) return 0;

            svc = NativeMethods.OpenService(scm, serviceName, NativeMethods.SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return 0;

            if (NativeMethods.QueryServiceStatusEx(
                svc,
                NativeMethods.SC_STATUS_PROCESS_INFO,
                out var statusProc,
                (uint)Marshal.SizeOf<NativeMethods.SERVICE_STATUS_PROCESS>(),
                out _))
            {
                return (int)statusProc.dwProcessId;
            }
        }
        catch
        {
            // Ignore SCM query restrictions
        }
        finally
        {
            if (svc != IntPtr.Zero) NativeMethods.CloseServiceHandle(svc);
            if (scm != IntPtr.Zero) NativeMethods.CloseServiceHandle(scm);
        }

        return 0;
    }

    public static Dictionary<int, List<int>> GetListeningTcpPortsByPid()
    {
        var map = new Dictionary<int, HashSet<int>>();
        CollectTcpListenersForAddressFamily(NativeMethods.AF_INET, isIpv6: false, map);
        CollectTcpListenersForAddressFamily(NativeMethods.AF_INET6, isIpv6: true, map);

        var sorted = new Dictionary<int, List<int>>(map.Count);
        foreach (var (pid, portSet) in map)
        {
            var list = portSet.OrderBy(p => p).ToList();
            sorted[pid] = list;
        }
        return sorted;
    }

    private static void CollectTcpListenersForAddressFamily(
        int addressFamily,
        bool isIpv6,
        Dictionary<int, HashSet<int>> target)
    {
        IntPtr buffer = IntPtr.Zero;
        try
        {
            int bufSize = 0;
            uint res = NativeMethods.GetExtendedTcpTable(
                IntPtr.Zero,
                ref bufSize,
                sort: false,
                addressFamily,
                NativeMethods.TCP_TABLE_OWNER_PID_LISTENER);

            if (res != NativeMethods.ERROR_INSUFFICIENT_BUFFER || bufSize <= 0)
            {
                return;
            }

            buffer = Marshal.AllocHGlobal(bufSize);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                res = NativeMethods.GetExtendedTcpTable(
                    buffer,
                    ref bufSize,
                    sort: false,
                    addressFamily,
                    NativeMethods.TCP_TABLE_OWNER_PID_LISTENER);

                if (res == 0)
                {
                    break;
                }

                if (res == NativeMethods.ERROR_INSUFFICIENT_BUFFER && bufSize > 0)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = Marshal.AllocHGlobal(bufSize);
                    continue;
                }

                return;
            }

            if (res != 0) return;

            int rowCount = Marshal.ReadInt32(buffer);
            IntPtr rowPtr = IntPtr.Add(buffer, sizeof(int));

            if (!isIpv6)
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_TCPROW_OWNER_PID>();
                for (int i = 0; i < rowCount; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_TCPROW_OWNER_PID>(rowPtr);
                    AddPortEntry(target, (int)row.dwOwningPid, DecodeNetworkPort(row.dwLocalPort));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
            else
            {
                int rowSize = Marshal.SizeOf<NativeMethods.MIB_TCP6ROW_OWNER_PID>();
                for (int i = 0; i < rowCount; i++)
                {
                    var row = Marshal.PtrToStructure<NativeMethods.MIB_TCP6ROW_OWNER_PID>(rowPtr);
                    AddPortEntry(target, (int)row.dwOwningPid, DecodeNetworkPort(row.dwLocalPort));
                    rowPtr = IntPtr.Add(rowPtr, rowSize);
                }
            }
        }
        catch
        {
            // Ignore IP helper errors on unsupported stacks
        }
        finally
        {
            if (buffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    private static void AddPortEntry(Dictionary<int, HashSet<int>> target, int pid, int port)
    {
        if (pid <= 0 || port <= 0) return;
        if (!target.TryGetValue(pid, out var set))
        {
            set = [];
            target[pid] = set;
        }
        set.Add(port);
    }

    public static (Dictionary<string, int> ServicePids, Dictionary<string, IReadOnlyList<ServiceListeningPort>> ServicePorts) ResolveAllServicePorts()
    {
        var servicePids = GetRunningServiceProcessIds();
        if (servicePids.Count == 0)
        {
            return (servicePids, new Dictionary<string, IReadOnlyList<ServiceListeningPort>>(StringComparer.OrdinalIgnoreCase));
        }

        var pidCounts = new Dictionary<int, int>();
        foreach (var pid in servicePids.Values)
        {
            pidCounts[pid] = pidCounts.GetValueOrDefault(pid, 0) + 1;
        }

        var tcpPortsByPid = GetListeningTcpPortsByPid();
        var servicePorts = new Dictionary<string, IReadOnlyList<ServiceListeningPort>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (svcName, pid) in servicePids)
        {
            var ports = BuildPortsForPid(pid, tcpPortsByPid, pidCounts);
            if (ports.Count > 0)
            {
                servicePorts[svcName] = ports;
            }
        }

        return (servicePids, servicePorts);
    }
}
