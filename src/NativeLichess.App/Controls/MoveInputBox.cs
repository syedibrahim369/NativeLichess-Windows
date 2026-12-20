using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using NativeLichess.Chess;
using Windows.System;

namespace NativeLichess.Controls;

/// <summary>
/// A box for typing a move instead of dragging it: SAN ("Nf3", "exd5", "O-O", "e8=Q") or UCI
/// ("g1f3"), then Enter. A move that isn't legal leaves the text in place and says why.
/// </summary>
public sealed partial class MoveInputBox : TextBox
{
    public MoveInputBox()
    {
        PlaceholderText = "Type a move (e.g. Nf3) and press Enter";
        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas");
        IsSpellCheckEnabled = false;
        IsTextPredictionEnabled = false;
        KeyDown += OnKeyDown;
        TextChanged += (_, _) => HideError();
        LostFocus += (_, _) => HideError();
        Unloaded += (_, _) => HideError();
        _errorTimer.Interval = TimeSpan.FromSeconds(3);
        _errorTimer.Tick += (_, _) => HideError();
    }

    private readonly Microsoft.UI.Xaml.DispatcherTimer _errorTimer = new();
    private ToolTip? _error;

    private void HideError()
    {
        _errorTimer.Stop();
        if (_error is null) return;
        _error.IsOpen = false;
        ToolTipService.SetToolTip(this, null);
        _error = null;
    }

    /// <summary>The position the typed move is played in; null disables typing moves.</summary>
    public Func<Position?>? PositionSource { get; set; }

    /// <summary>A legal move was typed.</summary>
    public event EventHandler<Move>? MoveEntered;

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        // Ctrl+Enter belongs to the page (Play best move on the analysis board).
        if (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down)) return;
        e.Handled = true;
        if (PositionSource?.Invoke() is not Position position) return;
        string text = Text;
        if (text.Trim().Length == 0) return;
        if (position.ParseTyped(text) is Move move)
        {
            Text = "";
            MoveEntered?.Invoke(this, move);
        }
        else
        {
            HideError();
            _error = new ToolTip { Content = $"“{text.Trim()}” isn't a legal move here." };
            ToolTipService.SetToolTip(this, _error);
            _error.IsOpen = true;
            _errorTimer.Start();
        }
    }
}
