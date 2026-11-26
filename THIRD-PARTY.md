# Third-party components

| File | What | Notes |
|---|---|---|
| `src/lib/TpacToolMax.Lib.dll` | .tpac item serialisation; a fork of TpacTool (github.com/szszss/TpacTool) | binary only, no source or licence text came with the copy used here |
| `src/lib/LZ4.dll`, `src/lib/LZ4pn.dll` | lz4net, LZ4 compression | |
| System.Drawing.Common | image decoding | MIT, NuGet |

TpacImporter does not ship any TaleWorlds data: template items are read from the user's own game install at run time.
