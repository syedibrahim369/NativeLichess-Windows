# Stockfish

Game Review runs [Stockfish](https://stockfishchess.org/) on your PC. The build copies
`engine/stockfish.exe` into the app's `Engine` folder.

The executable is about 100 MB, too big for Git, so it isn't in the repository. To get it, run:

```powershell
./scripts/get-stockfish.ps1
```

The script downloads the official Stockfish 19 release for Windows x64
(`stockfish-windows-x86-64-universal.zip` from github.com/official-stockfish/Stockfish), checks its
SHA-256 checksum and puts `stockfish.exe` here.

Stockfish is free software under the GNU General Public License version 3 (see `Copying.txt`),
written by the Stockfish developers (see `AUTHORS.txt`). Its source code is at
https://github.com/official-stockfish/Stockfish/tree/sf_19.
