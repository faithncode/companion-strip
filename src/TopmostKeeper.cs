using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CompanionStrip
{
    /// <summary>
    /// Keeps a window above applications that start or come forward later. The
    /// topmost style alone is not enough: another topmost window, or a launch at
    /// sign-in, can leave the strip underneath. Never activates the window, so
    /// keyboard focus stays where it is.
    /// </summary>
    internal sealed class TopmostKeeper : IDisposable
    {
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOOWNERZORDER = 0x0200;
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const int GUI_INMENUMODE = 0x0004;

        private delegate void WinEventProc(IntPtr hook, uint type, IntPtr window,
            int objectId, int childId, uint thread, uint time);

        [StructLayout(LayoutKind.Sequential)]
        private struct GuiThreadInfo
        {
            public int Size;
            public int Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int CaretLeft, CaretTop, CaretRight, CaretBottom;
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc,
            uint process, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);

        private readonly Form form;
        private readonly Func<bool> paused;
        private readonly Timer timer = new Timer { Interval = 500 };
        // Held in a field so the garbage collector cannot free it while hooked.
        private readonly WinEventProc onForeground;
        private IntPtr hook;

        /// <summary>Create on the UI thread. paused: our own menu or dialog is open.</summary>
        public TopmostKeeper(Form form, Func<bool> paused)
        {
            this.form = form;
            this.paused = paused;
            onForeground = (h, type, window, objectId, childId, thread, time) => Raise();
            // Out-of-context hook: delivered on this thread, nothing is injected.
            hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, onForeground, 0, 0, 0);
            // Covers windows that raise themselves without a foreground change.
            timer.Tick += (s, e) => Raise();
            timer.Start();
            Raise();
        }

        private void Raise()
        {
            if (form.IsDisposed || !form.IsHandleCreated || paused()) return;

            // Do not jump over a menu that is open in the application in front.
            var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (GetGUIThreadInfo(0, ref info) && (info.Flags & GUI_INMENUMODE) != 0) return;

            // Already on top under the pointer: leave our tooltip in front.
            if (WindowFromPoint(Cursor.Position) == form.Handle) return;

            SetWindowPos(form.Handle, HWND_TOPMOST, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        }

        public void Dispose()
        {
            timer.Dispose();
            if (hook != IntPtr.Zero) UnhookWinEvent(hook);
            hook = IntPtr.Zero;
        }
    }
}
