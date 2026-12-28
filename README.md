<img src="src/NativeLichess.App/Assets/AppIcon.png" width="128" alt="NativeLichess icon: an ivory king on a chessboard">

[![Build](https://github.com/syedibrahim369/NativeLichess-Windows/actions/workflows/build.yml/badge.svg)](https://github.com/syedibrahim369/NativeLichess-Windows/actions/workflows/build.yml)

# NativeLichess for Windows

A fully native Windows client for [Lichess](https://lichess.org), built with WinUI 3 and C# on .NET 10.
It is the Windows counterpart of the macOS app [NativeLichess](https://github.com/syedibrahim369/NativeLichess).

## Install

Download `NativeLichess-Setup-<version>-win-x64.exe` from the [latest release](https://github.com/syedibrahim369/NativeLichess-Windows/releases/latest) and run it. It installs for you only, without admin rights. To update, run the newer installer; your settings and sign-in are kept. To remove the app, use Settings → Apps in Windows.

The installer isn't code-signed yet, so Windows may say it "protected your PC": click **More info**, then **Run anyway**.

## Features

- **Play** on Lichess (quick pairing, challenges, the computer) or against Stockfish on this PC, including Chess960 and premoves
- **Puzzles** and **Timed Puzzles** (timed runs and streaks)
- **Training**: a coordinates trainer and endgame practice against Stockfish
- **Analysis board**: live Stockfish analysis (up to five lines, with the depth and threads set in Settings, and Lichess cloud evaluation when Stockfish isn't there), Play Best Move (Ctrl+Enter), the opening explorer (masters and Lichess games), Game Review with Stockfish (brilliant moves, blunders and accuracy), Learn from your mistakes (find a better move where each side went wrong), the opening's name as the moves are played, typing moves, a board editor, and playing on from any position
- **PGN files**: open them from File Explorer (the app offers to open `.pgn` files, for you only, and asks first), drop a file or PGN or FEN text onto the board, or use Open and Save; a second launch hands its file to the window that's already open
- **Captured pieces and material** (+N) beside the players, in games and on the analysis board
- **Lichess TV**, **Broadcasts** of over-the-board events, and **Studies** with their comments
- **Players** (profiles, rating history, leaderboards), **Friends** (who's online and playing) and arena **Tournaments**
- Board themes, piece sets, move sounds, and an update check against this repository's releases

The chess rules are written from scratch (no chess libraries): legal moves, Chess960 castling, FEN, SAN, UCI, PGN and draw rules, checked with perft.

## Building

Only the [.NET 10 SDK](https://dotnet.microsoft.com/download) is needed. Visual Studio is optional.

```powershell
./scripts/get-stockfish.ps1    # optional: Stockfish for Game Review, offline play and endgames
dotnet test
dotnet run --project src/NativeLichess.App
```

Tests that call lichess.org run only with `NATIVELICHESS_NETWORK_TESTS=1`.

## Releasing

```powershell
./scripts/publish.ps1          # or -Runtime win-arm64
```

This runs the tests and writes the installer, `artifacts/NativeLichess-Setup-<version>-<runtime>.exe`. It needs
[Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`). Publish it as a GitHub release tagged `v<version>`; the app's update
check looks for the latest release here.

GitHub Actions (`.github/workflows/build.yml`) runs the same steps on every push to `main`, every pull
request and on demand, and keeps the installer as a build artifact.

## Project layout

| Folder | What it is |
|---|---|
| `src/NativeLichess.Chess` | Chess rules engine |
| `src/NativeLichess.Lichess` | Lichess API client, Stockfish (UCI, including live analysis), game review, training, opening files and other UI-free logic |
| `src/NativeLichess.App` | WinUI 3 app |
| `tests/NativeLichess.Chess.Tests` | Tests, including perft and Stockfish checks |
| `scripts` | Getting Stockfish, publishing a release, drawing the app icon (`dotnet run --project scripts/AppIcon`) |

## License

GPLv3. See [LICENSE](LICENSE). Stockfish is GPLv3 too; piece set licences are in `src/NativeLichess.App/Assets/Pieces/README.md`. Opening names are from [lichess-org/chess-openings](https://github.com/lichess-org/chess-openings) (CC0).
