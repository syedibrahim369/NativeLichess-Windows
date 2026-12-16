using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using NativeLichess.Pages;
using Windows.System;

namespace NativeLichess;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SizeToScreen(1280, 860);

        AddSectionShortcuts();
        Nav.SelectedItem = Nav.MenuItems[0];

        Services.AccountService.Current.PropertyChanged += (_, _) => UpdateAccountItem();
        UpdateAccountItem();
    }

    /// <summary>The sidebar's bottom item shows who is signed in.</summary>
    private void UpdateAccountItem()
    {
        var account = Services.AccountService.Current.Account;
        AccountItem.Content = account?.DisplayName ?? "Sign in";
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>
    /// Opens at the given size in logical pixels (AppWindow.Resize takes physical pixels, so scale by DPI),
    /// capped to 92% of the screen's work area and centered.
    /// </summary>
    private void SizeToScreen(int logicalWidth, int logicalHeight)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        double scale = GetDpiForWindow(hwnd) / 96.0;
        var work = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(AppWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary).WorkArea;
        int width = (int)Math.Min(logicalWidth * scale, work.Width * 0.92);
        int height = (int)Math.Min(logicalHeight * scale, work.Height * 0.92);
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height));
    }

    /// <summary>Ctrl+1..6 jump to each section; Ctrl+, opens Settings.</summary>
    private void AddSectionShortcuts()
    {
        for (int i = 0; i < Nav.MenuItems.Count; i++)
        {
            var item = (NavigationViewItem)Nav.MenuItems[i];
            var accelerator = new KeyboardAccelerator { Key = VirtualKey.Number1 + i, Modifiers = VirtualKeyModifiers.Control };
            accelerator.Invoked += (_, e) => { Nav.SelectedItem = item; e.Handled = true; };
            Nav.KeyboardAccelerators.Add(accelerator);
        }

        var settings = new KeyboardAccelerator { Key = (VirtualKey)188, Modifiers = VirtualKeyModifiers.Control }; // Ctrl+,
        settings.Invoked += (_, e) => { Nav.SelectedItem = Nav.SettingsItem; e.Handled = true; };
        Nav.KeyboardAccelerators.Add(settings);
        Nav.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        string tag = args.IsSettingsSelected ? "Settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "Play";
        var page = tag switch
        {
            "Analysis" => typeof(AnalysisPage),
            "Settings" or "Account" => typeof(SettingsPage),
            _ => typeof(PlaceholderPage),
        };
        ContentFrame.Navigate(page, tag, new EntranceNavigationTransitionInfo());
    }
}
