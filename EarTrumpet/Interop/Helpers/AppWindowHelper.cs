using System;
using System.Collections.Generic;
using System.Diagnostics;
using Windows.Win32;

namespace EarTrumpet.Interop.Helpers;

internal static class AppWindowHelper
{
    public static HashSet<string> GetProcessNamesWithVisibleWindow()
    {
        var processIds = new HashSet<uint>();
        PInvoke.EnumWindows((hwnd, _) =>
        {
            if (PInvoke.IsWindowVisible(hwnd) && PInvoke.GetWindowTextLength(hwnd) > 0)
            {
                unsafe
                {
                    uint processId;
                    if (PInvoke.GetWindowThreadProcessId(hwnd, &processId) != 0)
                    {
                        processIds.Add(processId);
                    }
                }
            }
            return true;
        }, IntPtr.Zero);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var processId in processIds)
        {
            try
            {
                using var process = Process.GetProcessById((int)processId);
                names.Add(process.ProcessName);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"AppWindowHelper GetProcessNamesWithVisibleWindow Failed: {ex.Message}");
            }
        }
        return names;
    }
}
