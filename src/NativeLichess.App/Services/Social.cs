using NativeLichess.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NativeLichess.Lichess;

namespace NativeLichess.Services;

/// <summary>Following and messaging, shared by Players and Friends.</summary>
public static class Social
{
    private static bool _dialogOpen;

    /// <summary>Why a request about following or messaging failed, in plain words.</summary>
    public static string Explain(LichessException ex, string scope) => ex.StatusCode switch
    {
        401 or 403 when !AccountService.Current.HasScope(scope) =>
            "Your sign-in doesn't allow this yet. Sign out and sign in again in Settings to grant it.",
        429 => "Lichess is busy. Try again in a minute.",
        _ => ex.ShortMessage,
    };

    /// <summary>Follows or unfollows; returns an error to show, or null when it worked.</summary>
    public static async Task<string?> SetFollowingAsync(string username, bool follow)
    {
        try
        {
            if (follow) await AccountService.Current.Client.FollowAsync(username);
            else await AccountService.Current.Client.UnfollowAsync(username);
            return null;
        }
        catch (LichessException ex)
        {
            return Explain(ex, "follow:write");
        }
    }

    /// <summary>
    /// Asks for a message and sends it when the user presses Send. Returns a notice to show (sent, or
    /// the error), or null when cancelled.
    /// </summary>
    public static async Task<(string Text, bool Ok)?> ComposeMessageAsync(XamlRoot root, string username)
    {
        if (_dialogOpen) return null;
        var box = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 120,
            MaxLength = 8000,
            PlaceholderText = $"Write to {username}…",
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = $"Message {username}",
            Content = box,
            PrimaryButtonText = "Send",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        _dialogOpen = true;
        try
        {
            if (await dialog.ShowOneAsync() != ContentDialogResult.Primary) return null;
        }
        finally
        {
            _dialogOpen = false;
        }
        try
        {
            await AccountService.Current.Client.SendMessageAsync(username, box.Text.Trim());
            return ($"Message sent to {username}.", true);
        }
        catch (LichessException ex)
        {
            return ("Couldn't send the message: " + Explain(ex, "msg:write"), false);
        }
    }
}
