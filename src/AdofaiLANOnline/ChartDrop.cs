using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace AdofaiLANOnline
{
    internal static class ChartDrop
    {
        private const uint DropFiles = 0x0233;
        private const uint NcDestroy = 0x0082;
        private const int ExStyle = -20;
        private const int AcceptFiles = 0x10;
        private const uint AllFiles = 0xffffffff;
        private static readonly UIntPtr SubclassId = new UIntPtr(1);
        // The window keeps a native pointer to this callback until removed on the UI thread.
        private static readonly SubclassProc DropWindowProc = OnWindowMessage;
        private static IntPtr window;
        private static uint windowThread;
        private static uint lastAttempt;
        private static bool enabled;
        private static string pendingPath;

        internal static bool IsWindows => Environment.OSVersion.Platform == PlatformID.Win32NT;

        internal static bool TryTake(out string path)
        {
            path = enabled ? pendingPath : null;
            pendingPath = null;
            return path != null;
        }

        internal static void SetEnabled(bool value)
        {
            if (!IsWindows) return;
            if (window != IntPtr.Zero && GetCurrentThreadId() != windowThread) return;

            if (value && !enabled)
                lastAttempt = unchecked((uint)Environment.TickCount - 1000);
            enabled = value;
            if (!value)
            {
                pendingPath = null;
                Detach();
                return;
            }

            if (window != IntPtr.Zero) return;
            var now = unchecked((uint)Environment.TickCount);
            if (unchecked(now - lastAttempt) < 1000) return;
            lastAttempt = now;

            var hwnd = FindGameWindow(true);
            // A window already accepting WM_DROPFILES owns those messages. Preserve it.
            // Any existing OLE drop target also remains registered and takes precedence.
            if (hwnd == IntPtr.Zero || (GetWindowLong(hwnd, ExStyle) & AcceptFiles) != 0 ||
                !SetWindowSubclass(hwnd, DropWindowProc, SubclassId, UIntPtr.Zero)) return;

            window = hwnd;
            windowThread = GetCurrentThreadId();
            DragAcceptFiles(hwnd, true);
        }

        private static void Detach()
        {
            if (window == IntPtr.Zero) return;
            DragAcceptFiles(window, false);
            if (RemoveWindowSubclass(window, DropWindowProc, SubclassId))
            {
                window = IntPtr.Zero;
                windowThread = 0;
            }
        }

        private static IntPtr OnWindowMessage(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam,
            UIntPtr subclassId, UIntPtr data)
        {
            if (hwnd == window && message == NcDestroy)
            {
                Detach();
                window = IntPtr.Zero;
                windowThread = 0;
                pendingPath = null;
            }
            else if (hwnd == window && message == DropFiles)
            {
                var drop = new IntPtr(unchecked((long)wParam.ToUInt64()));
                try
                {
                    if (enabled && DragQueryFile(drop, AllFiles, null, 0) == 1)
                    {
                        var length = DragQueryFile(drop, 0, null, 0);
                        if (length > 0 && length < 32768)
                        {
                            var path = new StringBuilder((int)length + 1);
                            if (DragQueryFile(drop, 0, path, (uint)path.Capacity) == length &&
                                ChartSelection.TryGetLocalPath(path.ToString(), out var localPath))
                                pendingPath = localPath;
                        }
                    }
                }
                catch (Exception)
                {
                    // A malformed drop or unavailable path cannot unwind into the native window procedure.
                }
                finally
                {
                    DragFinish(drop);
                }
                return IntPtr.Zero;
            }
            return DefSubclassProc(hwnd, message, wParam, lParam);
        }

        internal static IntPtr FindGameWindow(bool sameThread)
        {
            var pid = GetCurrentProcessId();
            var hwnd = IntPtr.Zero;
            EnumThreadWindows(GetCurrentThreadId(), (candidate, _) =>
            {
                if (!IsGameWindow(candidate, pid)) return true;
                hwnd = candidate;
                return false;
            }, IntPtr.Zero);
            if (hwnd != IntPtr.Zero || sameThread) return hwnd;

            using (var process = Process.GetCurrentProcess())
            {
                var candidate = process.MainWindowHandle;
                return IsGameWindow(candidate, pid) ? candidate : IntPtr.Zero;
            }
        }

        private static bool IsGameWindow(IntPtr hwnd, uint pid)
        {
            if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out var ownerPid) == 0 ||
                ownerPid != pid || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero)
                return false;
            var className = new StringBuilder(128);
            return GetClassName(hwnd, className, className.Capacity) != 0 &&
                string.Equals(className.ToString(), "UnityWndClass", StringComparison.Ordinal);
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam,
            UIntPtr subclassId, UIntPtr data);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool EnumWindowProc(IntPtr hwnd, IntPtr parameter);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr id, UIntPtr data);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, UIntPtr id);

        [DllImport("comctl32.dll", ExactSpelling = true)]
        private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern uint GetCurrentProcessId();

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumThreadWindows(uint thread, EnumWindowProc callback, IntPtr parameter);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);

        [DllImport("user32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

        [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW", ExactSpelling = true)]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void DragAcceptFiles(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool accept);

        [DllImport("shell32.dll", EntryPoint = "DragQueryFileW", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern uint DragQueryFile(IntPtr drop, uint file, StringBuilder path, uint capacity);

        [DllImport("shell32.dll", ExactSpelling = true)]
        private static extern void DragFinish(IntPtr drop);
    }
}
