using Microsoft.UI.Xaml.Controls;

namespace NativeLichess.Controls;

public static class Dialogs
{
    private static bool _open;

    /// <summary>
    /// Shows a dialog, unless one is already open: a window can only show one, and asking for a second
    /// throws. That counts as cancelled (None).
    /// </summary>
    public static async Task<ContentDialogResult> ShowOneAsync(this ContentDialog dialog)
    {
        if (_open) return ContentDialogResult.None;
        _open = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _open = false;
        }
    }
}