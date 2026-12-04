# Path of Optimizing

A Windows app for Path of Exile 1 that finds better passive tree swaps for your build. It doesn't touch your gear or jewels, and it shows you every change step by step on the tree.

It runs on top of your installed [Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding), so every number (DPS, Effective Hit Pool, max hit, resistances) is the same number PoB would show you.

![Step by step guide on the tree](docs/images/02-guide-step.png)

## What it does

You pick a build and a goal (more DPS, more Effective Hit Pool, survive the biggest hit, or a mix). The optimizer then tries swaps: take a few points out of one place, spend them somewhere else, keep the swap only if the build actually gets better.

A swap is refused if it:

- drops any other stat (life, ES, mana, unreserved mana, armour, block, suppression...) by more than the limit you set (5% by default)
- uncaps a resistance or breaks the attribute requirements of your gear
- makes PoB show a new warning, like auras you can no longer reserve
- removes a node you protected (right-click it on the tree)

By default it also keeps nodes that PoB can't value right now: effects that need a Configuration option that is off (Fortify without "Are you Fortified?", Leech without "Are you Leeching?", charges, enemy conditions...) and lines PoB doesn't calculate at all. PoB counts those as zero, so without this the optimizer would see them as free points.

Your items, jewels, gems and PoB configuration are never changed. Cluster jewel passives are part of the search, the same as regular nodes.

### Optimized respec

The normal search only swaps small branches near your current tree. **Optimized respec** goes further: it rebuilds the tree from the class start, keeping only the ascendancy, sockets with jewels, protected nodes and keystones (unless you allow swapping them), and spends your points again one path at a time, guided by your gear and jewels. Then it:

1. compares that tree with your current tree after the normal swaps, and keeps the better one;
2. tears down parts of the route (a whole region, or the weakest branches) and rebuilds them, keeping a round only if it's better and still follows every rule;
3. shows the new tree as a single step in the guide, since in game it is a respec.

It takes a few minutes and uses the same rules as the normal search. If no new tree beats yours, your tree stays as it is and the app tells you why.

## Features

- **Optimized respec.** Rebuilds the whole tree from the class start around your gear and jewels and keeps it only if it beats your current one. You can watch it live: green rings on what joins, red on what leaves.
- **Tree guide.** Walk through the swaps one at a time. The tree is drawn by PoB itself, with red rings on what leaves and green rings on what joins. The arrow keys work too.
- **Exact numbers.** Every swap and every node shows the real change, like `Effective Hit Pool +4,219 (+8.6%)`. Hovering a node gives the same "Allocating this node will give you" comparison PoB shows, made by PoB's own function.
- **Anoint suggestions.** Tests every notable that takes oils on your amulet, with PoB's own calculation, and lists the best ones for the chosen goal with the oils needed. Click one to apply it.
- **Edit the tree yourself.** Left-click a node to remove or add the point, like in PoB (masteries ask for the effect). Ctrl+Z and Ctrl+Y undo and redo, like PoB. Works on the optimized tree too.
- **Protected nodes.** Right-click any node to lock it. Locks are saved per build.
- **PoB sidebar stats.** The same stat list PoB shows, for each step, with the change from your original build next to every line.
- **Calcs.** The sections of PoB's Calcs tab for the current tree.
- **Items and gems.** See and change what PoB calculates with: swap items between the ones in your build, turn flasks on, switch item and skill sets, paste an item copied in game (Ctrl+C), change gem level and quality, turn gems and groups on or off, and pick the main skill and its part. The Gems tab shows how much of the hit is physical, fire, cold, lightning or chaos. Tooltips are PoB's own. Every change goes into the stats and the optimizations; your saved build is not touched.
- **Configuration.** PoB's Configuration tab with the same options. The app lists the options your build uses that are off, with what each one would change (for example `Have you Blocked Recently?` → `Effective Hit Pool +2,017`), and warns you when the whole tab is empty.
- **Jewels and clusters.** Hover a socket to see the jewel, its mods and how much it gives your build. Cluster nodes show which jewel they come from.
- **Imports.** Your saved PoB builds, a PoB code or link (pobb.in, pastebin, poe.ninja, pob.codes, maxroll), or a character from your PoE account.
- **Build list.** Rename, duplicate or delete builds (deleted ones go to the Recycle Bin). The list follows the folder on its own.
- **Export.** Copy the new PoB code or save the build under any name in your PoB folder. Overwriting a file always asks first.
- **Automatic updates** from the GitHub releases, with a SHA-256 check of the download.
- English and Portuguese.

| | |
|---|---|
| ![Final result](docs/images/03-final-result.png) | ![Swap list](docs/images/04-swap-list.png) |
| ![Configuration](docs/images/05-configuration.png) | ![Calcs](docs/images/06-calcs.png) |

## Download

[Download PathOfOptimizing.exe](https://github.com/Sayuuryi/PathOfOptimizing/releases/latest/download/PathOfOptimizing.exe) (always the latest version) and run it. It's a single file, no install needed.

You only download it once. The app checks GitHub for a new version every time it opens, and the **Check for updates** button turns into **Install** when there is one. It downloads the new file, checks it and reopens by itself.

You need:

- Windows 10 or 11, 64-bit
- Path of Building Community installed (the app finds it in `%APPDATA%\Path of Building Community`)

## How it works

The app starts a small engine that loads PoB's own Lua code from your PoB folder with LuaJIT, the same way PoB does. The optimizer, the tree drawing and every stat go through PoB's functions. Nothing is written to the PoB folder: optimized builds are saved as new files in your Builds folder only when you click Save.

## Building from source

Requires the .NET 10 SDK.

```sh
dotnet publish src/App/App.csproj -c Release -r win-x64 -o out
```

The output is a single `out/PathOfOptimizing.exe`.

Tests (Python 3, need PoB installed):

```sh
python -I tests/pob_intacto.py   # PoB folder is not modified
python -I tests/verificar.py     # optimizer results match PoB's own numbers
```

## Credits

- [Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding) for the data, calculations and tree art, all read from your local install.
- [Liberation Sans](https://github.com/liberationfonts/liberation-fonts), the font PoB uses, under the SIL Open Font License (`src/App/Fontes/LICENSE-LiberationFonts.txt`).

This is a fan-made tool. It is not affiliated with or endorsed by Grinding Gear Games or the Path of Building team.
