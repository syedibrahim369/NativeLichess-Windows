using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace NativeLichess;

/// <summary>
/// Starts the app, keeping it to one window: when NativeLichess is already running, a second launch (opening
/// a .pgn file from Explorer, say) hands its file to the running copy and exits.
/// </summary>
public static partial class Program
{
    private const string InstanceKey = "NativeLichess-main";

    [STAThread]
    private static int Main(string[] args)
    {
        WinRT.ComWrappersSupport.InitializeComWrappers();
        if (RedirectedToRunningInstance()) return 0;

        Application.Start(callback =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            _ = new App();
        });
        return 0;
    }

    /// <summary>True if another copy is running and now has this launch; false if this is the main copy.</summary>
    private static bool RedirectedToRunningInstance()
    {
        AppInstance main;
        try
        {
            main = AppInstance.FindOrRegisterForKey(InstanceKey);
        }
        catch (COMException)
        {
            return false; // can't tell: just start
        }
        if (main.IsCurrent)
        {
            main.Activated += (_, activation) => App.OnRedirected(activation);
            return false;
        }

        var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
        // Wait for the hand-over without blocking COM on this STA thread (as the Windows App SDK samples do).
        IntPtr done = CreateEvent(IntPtr.Zero, bManualReset: true, bInitialState: false, null);
        _ = Task.Run(() =>
        {
            try { main.RedirectActivationToAsync(activation).AsTask().Wait(TimeSpan.FromSeconds(10)); }
            catch (Exception ex) when (ex is AggregateException or COMException) { }
            SetEvent(done);
        });
        _ = CoWaitForMultipleObjects(0, 15_000, 1, [done], out _);
        CloseHandle(done);

        // This launch is in the foreground, so it may bring the running copy forward.
        try
        {
            using var process = Process.GetProcessById((int)main.ProcessId);
            if (process.MainWindowHandle != IntPtr.Zero)
            {
                ShowWindow(process.MainWindowHandle, 9 /* SW_RESTORE */);
                SetForegroundWindow(process.MainWindowHandle);
            }
        }
        catch (ArgumentException)
        {
            // it exited meanwhile
        }
        return true;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateEventW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr CreateEvent(IntPtr lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, string? lpName);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetEvent(IntPtr hEvent);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("ole32.dll")]
    private static partial uint CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, uint nHandles, IntPtr[] pHandles, out uint dwIndex);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(IntPtr hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
