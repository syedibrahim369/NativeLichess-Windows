using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NativeLichess.Chess;

namespace NativeLichess.Pages;

/// <summary>Stands in for each section until it is built.</summary>
public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        string section = e.Parameter as string ?? "";
        TitleText.Text = section switch
        {
            "TimedPuzzles" => "Timed Puzzles",
            "TV" => "Lichess TV",
            _ => section,
        };
        BodyText.Text = $"Coming soon. The rules engine is wired in: the starting position has {Position.Initial.LegalMoves.Count} legal moves.";
    }
}
