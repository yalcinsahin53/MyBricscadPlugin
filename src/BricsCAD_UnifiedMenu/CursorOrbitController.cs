using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Bricscad.ApplicationServices;
using Bricscad.EditorInput;
using Teigha.Geometry;
using Teigha.Runtime;
using BcadApplication = Bricscad.ApplicationServices.Application;

[assembly: CommandClass(typeof(BricsCadUnifiedMenu.CursorOrbitCommands))]

namespace BricsCadUnifiedMenu;

public sealed class CursorOrbitCommands
{
    [CommandMethod("CURSORORBITTOGGLE")]
    public void ToggleCursorOrbit() => CursorOrbitController.Toggle();
    [CommandMethod("CURSORORBITON")]
    public void CursorOrbitOn() => CursorOrbitController.SetEnabled(true);
    [CommandMethod("CURSORORBITOFF")]
    public void CursorOrbitOff() => CursorOrbitController.SetEnabled(false);
}

internal static class CursorOrbitController
{
    private const int WhMouseLl = 14;
    private const int WmMButtonDown = 0x0207;
    private const int WmMButtonUp = 0x0208;
    private const int WmMouseMove = 0x0200;
    private const int VkShift = 0x10;
    private const double OrbitSensitivity = 0.006;

    private static readonly LowLevelMouseProc MouseProc = MouseHookCallback;
    private static IntPtr _mouseHook;
    private static SynchronizationContext? _uiContext;
    private static Document? _hookedDocument;
    private static Point3d? _lastCursorPoint;
    private static Point3d? _orbitPivot;
    private static bool _gestureActive;
    private static bool _cursorHidden;
    private static bool _cursorPositionCaptured;
    private static NativePoint _lockedCursorPosition;
    private static int _lastMouseX;
    private static int _lastMouseY;

    internal static bool Enabled { get; private set; }
    internal static void Toggle() => SetEnabled(!Enabled);

    internal static void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) { UnifiedMenuExtension.UpdateOrbitButtonState(enabled); return; }
        if (enabled)
        {
            _uiContext = SynchronizationContext.Current;
            if (!InstallMouseHook()) { WriteMessage("\n[3D Döndürme] Mouse yakalama sistemi başlatılamadı."); return; }
            Enabled = true; HookActiveDocument();
            WriteMessage("\n[3D Döndürme] AÇIK. Shift + orta tuş ile imleç pivotlu görünüş döndürme etkin.");
        }
        else
        {
            StopOrbitGesture(); Enabled = false; UninstallMouseHook(); UnhookDocument();
            WriteMessage("\n[3D Döndürme] KAPALI. BricsCAD varsayılan mouse davranışı etkin.");
        }
        UnifiedMenuExtension.UpdateOrbitButtonState(Enabled);
    }

    internal static void Pulse() { if (Enabled) HookActiveDocument(); }
    internal static void Shutdown() { StopOrbitGesture(); Enabled = false; UninstallMouseHook(); UnhookDocument(); }

    private static void HookActiveDocument()
    {
        try
        {
            var active = BcadApplication.DocumentManager.MdiActiveDocument;
            if (ReferenceEquals(active, _hookedDocument)) return;
            UnhookDocument(); _hookedDocument = active;
            if (_hookedDocument != null) _hookedDocument.Editor.PointMonitor += OnPointMonitor;
            _lastCursorPoint = null;
        }
        catch { }
    }

    private static void UnhookDocument()
    {
        try { if (_hookedDocument != null) _hookedDocument.Editor.PointMonitor -= OnPointMonitor; } catch { }
        _hookedDocument = null; _lastCursorPoint = null;
    }

    private static void OnPointMonitor(object sender, PointMonitorEventArgs e)
    {
        if (!Enabled || _gestureActive) return;
        try
        {
            object context = e.Context;
            foreach (string name in new[] { "ComputedPoint", "RawPoint", "Point" })
            {
                PropertyInfo? p = context.GetType().GetProperty(name);
                if (p?.GetValue(context) is Point3d point) { _lastCursorPoint = point; return; }
            }
        }
        catch { }
    }

    private static IntPtr MouseHookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && Enabled && IsBricsCadForeground())
            {
                int message = wParam.ToInt32();
                if (message == WmMButtonDown && IsShiftPressed() && !_gestureActive)
                {
                    if (GetCursorPos(out NativePoint p))
                    {
                        _lockedCursorPosition = p; _cursorPositionCaptured = true;
                        _lastMouseX = p.X; _lastMouseY = p.Y;
                    }
                    _gestureActive = true; PostToUi(StartOrbitGesture); return new IntPtr(1);
                }
                if (message == WmMouseMove && _gestureActive)
                {
                    var data = Marshal.PtrToStructure<MouseHookData>(lParam);
                    int dx = data.Point.X - _lastMouseX, dy = data.Point.Y - _lastMouseY;
                    _lastMouseX = data.Point.X; _lastMouseY = data.Point.Y;
                    if (dx != 0 || dy != 0) PostToUi(() => ApplyOrbitDelta(dx, dy));
                    return new IntPtr(1);
                }
                if (message == WmMButtonUp && _gestureActive)
                {
                    PostToUi(StopOrbitGesture); return new IntPtr(1);
                }
            }
        }
        catch { }
        return CallNextHookEx(_mouseHook, code, wParam, lParam);
    }

    private static void StartOrbitGesture()
    {
        try
        {
            var document = BcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null) { _gestureActive = false; RestoreSystemCursor(); return; }
            _orbitPivot = _lastCursorPoint ?? document.Editor.GetCurrentView().Target;
            HideSystemCursor();
            WriteMessage("\n[3D Döndürme] Pivot kilitlendi. Fare delta değerleri görünüşe uygulanıyor.");
        }
        catch (System.Exception ex) { _gestureActive = false; RestoreSystemCursor(); WriteMessage($"\\n[3D Döndürme] Başlatma hatası: {ex.Message}"); }
    }

    private static void ApplyOrbitDelta(int dx, int dy)
    {
        if (!_gestureActive || !_orbitPivot.HasValue) return;
        try
        {
            var document = BcadApplication.DocumentManager.MdiActiveDocument;
            if (document == null) return;
            using var view = document.Editor.GetCurrentView();
            Point3d pivot = _orbitPivot.Value;
            Vector3d direction = view.ViewDirection.GetNormal();
            Vector3d right = direction.CrossProduct(Vector3d.ZAxis);
            if (right.Length < 1e-9) right = direction.CrossProduct(Vector3d.XAxis);
            right = right.GetNormal();

            double yaw = -dx * OrbitSensitivity;
            double pitch = dy * OrbitSensitivity;
            Matrix3d rotation = Matrix3d.Rotation(yaw, Vector3d.ZAxis, pivot)
                * Matrix3d.Rotation(pitch, right, pivot);

            view.Target = view.Target.TransformBy(rotation);
            view.ViewDirection = view.ViewDirection.TransformBy(rotation);
            document.Editor.SetCurrentView(view);
        }
        catch { }
    }

    private static void StopOrbitGesture()
    {
        if (!_gestureActive && !_cursorHidden) return;
        _gestureActive = false; _orbitPivot = null; RestoreSystemCursor();
    }

    private static bool InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return true;
        using Process process = Process.GetCurrentProcess();
        using ProcessModule? module = process.MainModule;
        _mouseHook = SetWindowsHookEx(WhMouseLl, MouseProc, GetModuleHandle(module?.ModuleName), 0);
        return _mouseHook != IntPtr.Zero;
    }

    private static void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero) return;
        try { UnhookWindowsHookEx(_mouseHook); } catch { }
        _mouseHook = IntPtr.Zero;
    }

    private static void HideSystemCursor()
    {
        if (_cursorHidden) return;
        while (ShowCursor(false) >= 0) { }
        _cursorHidden = true;
    }

    private static void RestoreSystemCursor()
    {
        if (_cursorPositionCaptured) { SetCursorPos(_lockedCursorPosition.X, _lockedCursorPosition.Y); _cursorPositionCaptured = false; }
        if (_cursorHidden) { while (ShowCursor(true) < 0) { } _cursorHidden = false; }
    }

    private static bool IsShiftPressed() => (GetAsyncKeyState(VkShift) & 0x8000) != 0;
    private static bool IsBricsCadForeground()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        GetWindowThreadProcessId(foreground, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    private static void PostToUi(Action action) => (_uiContext ?? new SynchronizationContext()).Post(_ => action(), null);
    private static void WriteMessage(string message) { try { BcadApplication.DocumentManager.MdiActiveDocument?.Editor.WriteMessage(message); } catch { } }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData { public NativePoint Point; public uint MouseData; public uint Flags; public uint Time; public UIntPtr ExtraInfo; }

    private delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int virtualKey);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern int ShowCursor([MarshalAs(UnmanagedType.Bool)] bool show);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] private static extern IntPtr GetModuleHandle(string? moduleName);
}
