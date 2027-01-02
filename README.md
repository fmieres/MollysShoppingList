# Molly's Shopping List

A Dalamud plugin for FFXIV. Paste a shopping list or a MakePlace file, plan the route, and it travels between worlds and buys everything from the market board, within the price limits you set.

## Install

1. In game, type `/xlsettings` and open **Experimental**.
2. Under **Custom Plugin Repositories**, add these, then save:
   - `https://raw.githubusercontent.com/fmieres/MollysShoppingList/main/repo.json`
   - `https://github.com/NightmareXIV/MyDalamudPlugins/raw/main/pluginmaster.json` for Lifestream (required, does the travelling)
   - `https://puni.sh/api/repository/veyn` for vnavmesh (recommended, walks the last steps)
3. Type `/xlplugins` and install **Molly's Shopping List**, **Lifestream** and **vnavmesh**.

## Use

1. Type `/molly` and paste your list, one item per line: `Stone Partition x12` or `Stone Partition: 12`.
2. Press **Plan route** and check the stops and prices.
3. Press start. **Practice run** is on at first: it travels and checks prices, but buys nothing. Turn it off in **Settings** to buy for real.

- Items that cost more than your limit are skipped and listed under what wasn't bought. The limit is 10% by default. Set it on the **Route** page by price range, or for one item.
- Items that can't be sold on the market, or that an NPC sells for less, are left out and shown separately.
- When the next stop won't fit in your bags, it visits others that do first. When none do, it goes to the house or address you chose and waits for **Continue**.
- It uses the market board's own windows, so leave them alone while it runs. It waits 1 to 3 seconds before every search.
- **Pause** and **Skip world** in the top bar do just that. A world that turns you away 3 times is skipped, and it is left out of new routes for an hour.
- **End run** in the top bar stops everything at once.

| Command | |
|---|---|
| `/molly` | Opens the window |
| `/molly stop` | Ends the run |
| `/molly pause` | Pauses the run |
| `/molly skip` | Skips the current world |
| `/molly continue` | Continues after a pause |

If something goes wrong, the logs are under **Settings → Logs**. They never contain character names.

## After a game update

Start the game once so that Dalamud and the other plugins update, then run `./patch-check.ps1`. It builds the plugin against the new Dalamud and checks that the game functions, game data and plugin calls it uses are still there. Then do one practice run in game: a run ends by itself if the market board is not read exactly as the server sent it.

## Credits

Prices come from [Universalis](https://universalis.app). Built with [ECommons](https://github.com/NightmareXIV/ECommons) (MIT) and [RebornMaterial](https://github.com/LTS-FFXIV/RebornMaterial) (LGPL-3.0-or-later).
