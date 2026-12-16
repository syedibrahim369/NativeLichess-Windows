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
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1280, 860));

        AddSectionShortcuts();
        Nav.SelectedItem = Nav.MenuItems[0];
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
        ContentFrame.Navigate(typeof(PlaceholderPage), tag, new EntranceNavigationTransitionInfo());
    }
}
