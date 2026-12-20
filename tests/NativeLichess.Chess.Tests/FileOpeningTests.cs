using System.Runtime.Versioning;
using Microsoft.Win32;
using NativeLichess.Lichess.Files;
using Xunit;

namespace NativeLichess.Chess.Tests;

public class FileOpeningTests
{
    [Fact]
    public void SplitsCommandLinesLikeWindows()
    {
        Assert.Equal([@"C:\Program Files\NativeLichess\NativeLichess.exe", @"C:\My Games\game one.pgn"],
            LaunchArguments.Split(@"""C:\Program Files\NativeLichess\NativeLichess.exe"" ""C:\My Games\game one.pgn"""));
        Assert.Equal(["a", "b c", "d"], LaunchArguments.Split("a  \"b c\"   d "));
        Assert.Equal([@"C:\dir\", "x"], LaunchArguments.Split(@"""C:\dir\\"" x"));
        Assert.Equal([@"say ""hi""", @"a\b"], LaunchArguments.Split(@"""say \""hi\"""" a\b"));
        Assert.Equal([""], LaunchArguments.Split("\"\""));
        Assert.Empty(LaunchArguments.Split("   "));
    }

    [Fact]
    public void FindsTheFileToOpen()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Games\a.pgn", @"C:\App\NativeLichess.exe" };
        bool exists(string path) => files.Contains(path);

        Assert.Equal(@"C:\Games\a.pgn", LaunchArguments.FilePath([@"C:\Games\a.pgn"], exists));
        Assert.Equal(@"C:\Games\a.pgn", LaunchArguments.FilePath(["--verbose", @"C:\Games\missing.pgn", @"""C:\Games\a.pgn"""], exists));
        Assert.Null(LaunchArguments.FilePath([], exists));
        // A redirected launch passes the whole command line, starting with the app itself.
        Assert.Equal(@"C:\Games\a.pgn", LaunchArguments.FilePath(@"""C:\App\NativeLichess.exe"" ""C:\Games\a.pgn""", exists));
        Assert.Null(LaunchArguments.FilePath(@"""C:\App\NativeLichess.exe""", exists));
    }

    [Fact]
    public void TellsFenFromPgn()
    {
        Assert.NotNull(BoardImport.Fen("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1"));
        Assert.NotNull(BoardImport.Fen("  8/8/8/4k3/8/8/4K3/8 w - - 0 1\r\n"));
        Assert.Null(BoardImport.Fen("1. e4 e5 2. Nf3"));
        Assert.Null(BoardImport.Fen("[Event \"Casual\"]\n\n1. e4 *"));
        Assert.Null(BoardImport.Fen("not a position"));
        Assert.True(BoardImport.CanOpen(@"C:\x\Game.PGN"));
        Assert.True(BoardImport.CanOpen(@"C:\x\notes.txt"));
        Assert.False(BoardImport.CanOpen(@"C:\x\picture.png"));
    }

    [Fact]
    public void RegistersPgnFilesForTheUserOnly()
    {
        if (!OperatingSystem.IsWindows()) return;
        RegisterAndUnregister();
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterAndUnregister()
    {
        // A private key under HKCU stands in for Software, so nothing real is touched.
        string root = @"Software\NativeLichessTests\" + Guid.NewGuid().ToString("N");
        try
        {
            var association = new PgnAssociation(@"C:\App\NativeLichess.exe", root, notifyShell: false);
            Assert.Equal(PgnAssociationState.None, association.State);
            Assert.False(association.UpdatePath()); // nothing to update before it's registered

            association.Register();
            Assert.Equal(PgnAssociationState.Ours, association.State);
            Assert.Null(association.OwnerName);
            using (var command = Registry.CurrentUser.OpenSubKey(root + @"\Classes\NativeLichess.pgn\shell\open\command"))
                Assert.Equal(@"""C:\App\NativeLichess.exe"" ""%1""", command!.GetValue(""));
            using (var openWith = Registry.CurrentUser.OpenSubKey(root + @"\Classes\.pgn\OpenWithProgids"))
                Assert.Contains("NativeLichess.pgn", openWith!.GetValueNames());

            // The app moved: the command follows it.
            var moved = new PgnAssociation(@"D:\Apps\NativeLichess\NativeLichess.exe", root, notifyShell: false);
            Assert.True(moved.UpdatePath());
            Assert.False(moved.UpdatePath());
            using (var command = Registry.CurrentUser.OpenSubKey(root + @"\Classes\NativeLichess.pgn\shell\open\command"))
                Assert.Equal(@"""D:\Apps\NativeLichess\NativeLichess.exe"" ""%1""", command!.GetValue(""));

            // An "Open with → Always" choice of another app wins, and is reported as such.
            using (var choice = Registry.CurrentUser.CreateSubKey(root + @"\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.pgn\UserChoice"))
                choice.SetValue("ProgId", @"Applications\ChessBase.exe");
            Assert.Equal(PgnAssociationState.UserChoiceElsewhere, moved.State);
            Assert.Equal("ChessBase", moved.OwnerName);
            Registry.CurrentUser.DeleteSubKeyTree(root + @"\Microsoft");

            // Unregistering removes only what is ours.
            moved.Unregister();
            Assert.Equal(PgnAssociationState.None, moved.State);
            Assert.Null(Registry.CurrentUser.OpenSubKey(root + @"\Classes\NativeLichess.pgn"));

            // Another app's association is reported, and left alone by Unregister.
            using (var other = Registry.CurrentUser.CreateSubKey(root + @"\Classes\Other.pgn"))
                other.SetValue("", "Other Chess");
            using (var ext = Registry.CurrentUser.CreateSubKey(root + @"\Classes\.pgn"))
                ext.SetValue("", "Other.pgn");
            Assert.Equal(PgnAssociationState.Other, moved.State);
            Assert.Equal("Other Chess", moved.OwnerName);
            moved.Unregister();
            using (var ext = Registry.CurrentUser.OpenSubKey(root + @"\Classes\.pgn"))
                Assert.Equal("Other.pgn", ext!.GetValue(""));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false);
            using var parent = Registry.CurrentUser.OpenSubKey(@"Software\NativeLichessTests", writable: true);
            if (parent is not null && parent.SubKeyCount == 0) Registry.CurrentUser.DeleteSubKey(@"Software\NativeLichessTests", throwOnMissingSubKey: false);
        }
    }
}
