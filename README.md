<img src="src/NativeLichess.App/Assets/AppIcon.png" width="128" alt="NativeLichess icon: an ivory king on a chessboard">

# NativeLichess for Windows

A fully native Windows client for [Lichess](https://lichess.org), built with WinUI 3 and C# on .NET 10.
It is the Windows counterpart of the macOS app [NativeLichess](https://github.com/syedibrahim369/NativeLichess).

## Features

- **Play** on Lichess (quick pairing, challenges, the computer) or against Stockfish on this PC, including Chess960 and premoves
- **Puzzles** and **Timed Puzzles** (timed runs and streaks)
- **Training**: a coordinates trainer and endgame practice against Stockfish
- **Analysis board**: cloud evaluation, the opening explorer (masters and Lichess games), Game Review with Stockfish (brilliant moves, blunders and accuracy), typing moves, PGN files, a board editor, and playing on from any position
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

This runs the tests and writes a self-contained `artifacts/NativeLichess-<version>-<runtime>.zip`
(unzip and run `NativeLichess.exe`). Publish it as a GitHub release tagged `v<version>`; the app's update
check looks for the latest release here.

## Project layout

| Folder | What it is |
|---|---|
| `src/NativeLichess.Chess` | Chess rules engine |
| `src/NativeLichess.Lichess` | Lichess API client, Stockfish (UCI), game review, training and other UI-free logic |
| `src/NativeLichess.App` | WinUI 3 app |
| `tests/NativeLichess.Chess.Tests` | Tests, including perft and Stockfish checks |
| `scripts` | Getting Stockfish, publishing a release, drawing the app icon (`dotnet run --project scripts/AppIcon`) |

## License

GPLv3. See [LICENSE](LICENSE). Stockfish is GPLv3 too; piece set licences are in `src/NativeLichess.App/Assets/Pieces/README.md`.
