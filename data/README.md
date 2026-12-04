# Game data notes

`achievement-slots.csv` is the only data file this tool needs.

```
character,slot,count
```

* `character` - character index, `0`..`22` (one record per character in the save).
* `slot` - the game's `savedataSlot` number from `Achievement.csv` (`1`..`1023`).
* `count` - how many times that condition has to be met for the reward to be granted.

Where it comes from
-------------------

The official numbers live in `System/str_*/Achievement.csv` inside `data014.bin` of the
game. That file is copyrighted game content, so it is **not** redistributed here. This
repository only ships the derived numbers above (a lookup table of integers), which is
what the tool actually needs.

To rebuild the table from your own installation:

1. Open `data014.bin` (the `System` archive) with
   [MBTL.BIN.Tool](https://github.com/Ekey/MBTL.BIN.Tool) or any compatible extractor.
2. Copy out `System/str_jp/Achievement.csv` (`str_en` for English).
3. Run:

   ```powershell
   .\tools\Import-GameData.ps1 -AchievementCsv .\tmp\Achievement.csv
   ```

The table may be UTF-8 (with or without BOM) or UTF-16 (with or without BOM, as Excel writes it).
The script writes `data/achievement-slots.csv` in the same format, and prints how many
counters it found. If a game update changes the table, re-run it.

How the offsets are used
------------------------

For a counter row `(character, slot, count)` the plaintext offset is

```
offset = (44 + 4 * character) * 512 + 0x108 + 2 * (slot - 1)      // big endian u16
```

A character record is 2048 bytes, so only slots `1..892` physically fit; larger slots would land in
the next character's record and are refused by the tool. Every row in the shipped table is `<= 804`.

See [../docs/SAVEFORMAT.md](../docs/SAVEFORMAT.md) for how that was established.
