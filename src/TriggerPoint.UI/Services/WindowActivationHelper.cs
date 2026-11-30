using System;
using System.Windows;
using System.Windows.Interop;
using TriggerPoint.Infrastructure.Win32;

namespace TriggerPoint.UI.Services;

/// <summary>
/// Reliably brings TriggerPoint popup/overlay windows to the foreground and grants keyboard focus,
/// even when triggered after global hotkey handling or across window thread boundaries.
/// </summary>
public static class WindowActivationHelper
{
    public static void ForceForegroundAndFocus(Window? window)
    {
        if (window == null) return;

        try
        {
            var handle = new WindowInteropHelper(window).EnsureHandle();
            if (handle == IntPtr.Zero) return;

            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

            uint currentThreadId = NativeMethods.GetCurrentThreadId();
            IntPtr foregroundHwnd = NativeMethods.GetForegroundWindow();
            uint foregroundThreadId = foregroundHwnd != IntPtr.Zero
                ? NativeMethods.GetWindowThreadProcessId(foregroundHwnd, out _)
                : 0;

            bool attached = false;
            if (currentThreadId != foregroundThreadId && foregroundThreadId != 0)
            {
                attached = NativeMethods.AttachThreadInput(currentThreadId, foregroundThreadId, true);
            }

            try
            {
                NativeMethods.BringWindowToTop(handle);
                NativeMethods.SetForegroundWindow(handle);
            }
            finally
            {
                if (attached)
                {
                    NativeMethods.AttachThreadInput(currentThreadId, foregroundThreadId, false);
                }
            }

            window.Activate();
            window.Focus();
        }
        catch
        {
            try
            {
                window.Activate();
                window.Focus();
            }
            catch { }
        }
    }
}
