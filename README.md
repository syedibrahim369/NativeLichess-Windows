# NativeLichess for Windows

A fully native Windows client for [Lichess](https://lichess.org), built with WinUI 3 and C# on .NET 10.
It is the Windows counterpart of the macOS app [NativeLichess](https://github.com/syedibrahim369/NativeLichess).

## Status

Early development.

- [x] Chess rules engine (no chess libraries): legal moves, Chess960 castling, FEN, SAN, UCI, PGN, draw rules
- [x] App shell with navigation
- [ ] Board, analysis, TV, puzzles, players, play, game review, settings

## Building

Only the [.NET 10 SDK](https://dotnet.microsoft.com/download) is needed. Visual Studio is optional.

```powershell
dotnet test
dotnet run --project src/NativeLichess.App
```

## Project layout

| Folder | What it is |
|---|---|
| `src/NativeLichess.Chess` | Chess rules engine |
| `src/NativeLichess.App` | WinUI 3 app |
| `tests/NativeLichess.Chess.Tests` | Engine tests, including perft |

## License

GPLv3. See [LICENSE](LICENSE).
