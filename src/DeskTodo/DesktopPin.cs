using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DeskTodo
{
    /// <summary>
    /// Keeps the widget on the desktop layer: above the wallpaper and icons, below every other window,
    /// out of the taskbar and Alt+Tab. When Windows "shows the desktop" (Win+D) the widget is lifted
    /// for as long as that lasts, so it stays visible.
    /// </summary>
    internal sealed class DesktopPin : IDisposable
    {
        private readonly Window _window;
        private readonly bool _alwaysOnTop;
        private readonly uint _ownPid = (uint)Environment.ProcessId;

        private IntPtr _hwnd;
        private HwndSource? _probe;          // hidden window that always stays at the bottom; tells us when the desktop got raised above it
        private IntPtr _hook;
        private Native.WinEventDelegate? _callback;
        private DispatcherTimer? _timer;
        private bool _raised;
        private DateTime _peekUntil = DateTime.MinValue;
        private bool _peekHold;

        public DesktopPin(Window window, bool alwaysOnTop)
        {
            _window = window;
            _alwaysOnTop = alwaysOnTop;
        }

        public void Attach()
        {
            _hwnd = new WindowInteropHelper(_window).Handle;
            if (_hwnd == IntPtr.Zero) return;

            // Tool window: no taskbar button, not in Alt+Tab.
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE).ToInt64();
            Native.SetWindowLongPtr(_hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW));

            if (_alwaysOnTop)
            {
                _window.Topmost = true;
                return;
            }

            HwndSource.FromHwnd(_hwnd)?.AddHook(WindowHook);

            var p = new HwndSourceParameters("DeskTodoProbe")
            {
                WindowStyle = Native.WS_POPUP | Native.WS_DISABLED,
                ExtendedWindowStyle = (int)(Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE),
                PositionX = 0, PositionY = 0, Width = 0, Height = 0
            };
            _probe = new HwndSource(p);
            _probe.AddHook(ProbeHook);
            SendToBottom(_probe.Handle);
            SendToBottom(_hwnd);

            _callback = OnForegroundChanged;
            _hook = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _callback, 0, 0, Native.WINEVENT_OUTOFCONTEXT);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, __) => Evaluate();
            _timer.Start();
        }

        /// <summary>Bring the widget in front of other windows for a few seconds (used by the tray icon).</summary>
        public void Peek(double seconds = 6)
        {
            if (_alwaysOnTop) return;
            _peekUntil = DateTime.UtcNow.AddSeconds(seconds);
            Evaluate();
        }

        private static void SendToBottom(IntPtr hwnd) =>
            Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);

        private IntPtr WindowHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Whatever tries to change our z-order (a click, activation), stay at the bottom.
            if (msg == Native.WM_WINDOWPOSCHANGING && !_raised) ForceBottom(lParam);
            return IntPtr.Zero;
        }

        private IntPtr ProbeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_WINDOWPOSCHANGING) ForceBottom(lParam);
            return IntPtr.Zero;
        }

        private static void ForceBottom(IntPtr lParam)
        {
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
            if ((wp.flags & Native.SWP_NOZORDER) != 0) return;
            wp.hwndInsertAfter = Native.HWND_BOTTOM;
            Marshal.StructureToPtr(wp, lParam, false);
        }

        private void OnForegroundChanged(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
        {
            // Let the shell finish rearranging windows, then look.
            _window.Dispatcher.BeginInvoke(new Action(Evaluate), DispatcherPriority.Background);
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            later.Tick += (_, __) => { later.Stop(); Evaluate(); };
            later.Start();
        }

        private void Evaluate()
        {
            if (_hwnd == IntPtr.Zero || _alwaysOnTop) return;
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                bool fgOurs = fg != IntPtr.Zero && Native.ProcessOf(fg) == _ownPid;

                bool peek = DateTime.UtcNow < _peekUntil || (_peekHold && fgOurs);
                _peekHold = peek;

                bool want = peek || IsShowDesktop(fg);
                if (want && !_raised)
                {
                    _raised = true;
                    Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
                else if (!want && _raised)
                {
                    _raised = false;
                    Native.SetWindowPos(_hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                    SendToBottom(_hwnd);
                }
            }
            catch
            {
                // Never let a z-order check take the app down.
            }
        }

        /// <summary>True while Windows is in "show desktop" mode, i.e. the desktop has been lifted above normal windows.</summary>
        private bool IsShowDesktop(IntPtr fg)
        {
            if (_probe == null) return false;
            IntPtr probe = _probe.Handle;

            IntPtr shell = Native.GetShellWindow();
            if (shell == IntPtr.Zero) shell = Native.FindWindow("Progman", null);
            if (shell == IntPtr.Zero) return false;
            uint shellPid = Native.ProcessOf(shell);
            bool iconsInShell = Native.FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;

            IntPtr worker = IntPtr.Zero, w = IntPtr.Zero;
            for (int i = 0; i < 500; i++)
            {
                w = Native.FindWindowEx(IntPtr.Zero, w, "WorkerW", null);
                if (w == IntPtr.Zero) break;
                if (!Native.IsWindowVisible(w) || Native.ProcessOf(w) != shellPid) continue;
                if (iconsInShell || Native.FindWindowEx(w, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                {
                    worker = w;
                    break;
                }
            }

            if (worker != IntPtr.Zero && Native.IsBelow(probe, worker)) return true;

            // Newer Windows builds can lift the desktop window itself.
            if (iconsInShell && fg != IntPtr.Zero)
            {
                string cls = Native.ClassOf(fg);
                if ((cls == "Progman" || cls == "WorkerW") && Native.IsBelow(probe, shell)) return true;
            }
            return false;
        }

        public void Dispose()
        {
            _timer?.Stop();
            if (_hook != IntPtr.Zero) { Native.UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
            _probe?.Dispose();
            _probe = null;
        }
    }
}
