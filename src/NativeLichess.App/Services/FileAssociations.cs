using NativeLichess.Controls;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NativeLichess.Lichess.Files;

namespace NativeLichess.Services;

/// <summary>
/// Opening .pgn files from Explorer. The app asks once, at first launch (and Settings has a button);
/// it never claims .pgn files without the user saying yes.
/// </summary>
public static class FileAssociations
{
    public static PgnAssociation Pgn { get; } = new(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NativeLichess.exe"));

    /// <summary>A sentence for Settings about who opens .pgn files now.</summary>
    public static string Describe() => Pgn.State switch
    {
        PgnAssociationState.Ours => "NativeLichess opens .pgn files.",
        PgnAssociationState.UserChoiceElsewhere => $"Windows still opens .pgn files with {Pgn.OwnerName ?? "another app"}, which you chose before. " + HowToSwitch,
        PgnAssociationState.Other => $".pgn files open with {Pgn.OwnerName ?? "another app"}.",
        _ => "Nothing opens .pgn files yet.",
    };

    private const string HowToSwitch = "To change it, right-click a .pgn file, choose Open with → Choose another app, pick NativeLichess and select Always.";

    /// <summary>
    /// At startup: keeps an earlier registration pointing at this copy of the app, and the first time,
    /// asks whether to open .pgn files with it.
    /// </summary>
    public static async Task OfferOnFirstLaunchAsync(XamlRoot root)
    {
        try
        {
            Pgn.UpdatePath();
            if (AppSettings.Current.PgnAssociationAsked) return;
            AppSettings.Current.PgnAssociationAsked = true;
            if (Pgn.State == PgnAssociationState.Ours) return;
            await Task.Delay(1500); // let the window settle first
            await AskAndRegisterAsync(root);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            // registry not writable: nothing to offer
        }
    }

    /// <summary>Asks (saying which app opens .pgn files now, if any) and registers if the user agrees.</summary>
    public static async Task<bool> AskAndRegisterAsync(XamlRoot root)
    {
        string? owner = Pgn.State is PgnAssociationState.Other or PgnAssociationState.UserChoiceElsewhere ? Pgn.OwnerName : null;
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Open PGN files with NativeLichess?",
            Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = (owner is null
                    ? "Double-clicking a .pgn file in File Explorer would open it on the analysis board."
                    : $".pgn files open with {owner} at the moment. Double-clicking one would open it on the analysis board instead.")
                    + "\n\nThis only changes it for you on this PC, and you can change it back in Settings.",
            },
            PrimaryButtonText = "Open them with NativeLichess",
            CloseButtonText = "Not now",
            DefaultButton = ContentDialogButton.Primary,
        };
        ContentDialogResult answer;
        try
        {
            answer = await dialog.ShowOneAsync();
        }
        catch (COMException)
        {
            return false; // another dialog is open; Settings can do it later
        }
        if (answer != ContentDialogResult.Primary) return false;

        Pgn.Register();
        if (Pgn.State == PgnAssociationState.UserChoiceElsewhere)
        {
            var info = new ContentDialog
            {
                XamlRoot = root,
                Title = "One more step",
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"Windows keeps your earlier choice of {Pgn.OwnerName ?? "another app"} for .pgn files. {HowToSwitch}" },
                CloseButtonText = "OK",
            };
            try { await info.ShowOneAsync(); } catch (COMException) { }
        }
        return true;
    }
}
