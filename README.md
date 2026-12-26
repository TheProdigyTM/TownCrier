# Town Crier: Raid Reports for Discord (SPT 5.0)

Your server's own town crier. It watches your players' raids and posts the juicy moments to a Discord channel: who died and to what, who killed a boss, who walked out with a fortune, who levelled up.

Built and tested on a Fika server. It uses the game's own raid hooks, so it is meant to work on plain SPT too. **Needs a server mod and a client plugin**, both in one zip.

## What it posts

| Embed | What's in it |
|---|---|
| Operator Down | Player, level, map, raid time, killer, weapon, body part, headshot, distance, gear value lost, kills, XP |
| Boss Eliminated | Boss, weapon, body part, headshot, distance, raid time |
| Rare Loot Found | Item, quantity, value |
| Successful Extraction | FIR loot value, total inventory value, kills (with a Scav / PMC / boss breakdown), XP |
| Run Through | Raid summary |
| Quest Complete | Quest name |
| Level Up | New level |
| Achievement Unlocked | Achievement and rarity |

No screenshots, on purpose. Everyone's PC times them differently, so you get clean text embeds that always work.

## Install
1. Download the zip and, with the server and game OFF, extract it into your SPT folder. You end up with:
   - `BepInEx\plugins\TownCrier\TownCrier.Client.dll`
   - `SPT_Runtime\user\mods\TownCrier\` (the server half)
2. Start the server once so it can write its config, then stop it.
3. Open `SPT_Runtime\user\mods\TownCrier\config\config.json` and replace `WEBHOOK_URL` with your Discord webhook.
4. Start the server. Each player that should report raids needs the **client DLL** (the BepInEx part). If you use a sync tool for your friends' game folders, put the client folder on its list.

**Updating an existing install?** Don't extract the whole zip over it: the zip holds a fresh `config.json` that would replace yours (webhook and all). Copy only `TownCrier.Client.dll`, `TownCrier.Server.dll` and `package.json` from the zip and keep your own `config.json`.

## Settings (`config\config.json`, server)
- `webhooks`: one or more Discord webhooks (`name`, `url`). Every event goes to each of them.
- `username`: the name posts show in Discord. Default `Town Crier`, so you don't have to rename the webhook in Discord. Leave it blank (`""`) to use the webhook's own name. Discord doesn't allow names containing "discord" or "clyde".
- `settings.events`: turn each embed type on or off (`deaths`, `extracts`, `runThroughs`, `loot`, `quests`, `bossKills`, `levelUps`, `achievements`).
- `settings.loot.minimumValue`: Rare Loot only posts items worth at least this many roubles. Default 500,000. The client also skips anything under 100,000, so values below that make no difference.
- `settings.filters`: `minimumRaidDuration` (seconds, 0 = off) and `ignoredMaps` (for example `["factory4_day"]`).
- `configUrl` (per webhook, optional): a link to a hosted JSON with the same `settings` block, if you want to change things without touching the server. Leave it empty to use the local settings.
- Settings are read at server start.

## Client settings (BepInEx config)
- `General > Enabled`: master switch.
- `Events`: switch each kind of event on or off per player.
- `Diagnostics > SlowHookLog` (default on): logs how long this mod's hooks take, plus a one-line summary at the start of each raid. It costs next to nothing, turn it off if you like.
- `Diagnostics > VerboseLog` (default off): detailed hook lines for chasing problems.

## How it counts
- **Gear Value Lost**: value of what you spawned with and still carried when you died.
- **FIR Loot Value**: what you picked up in raid.
- **Total Inventory Value**: everything counted, meaning spawn gear plus found loot.
- Anything in your **secure container at raid start** is ignored for good. Loot you find still counts, even if you move it into the secure container.
- **Names**: Russian (Cyrillic) names, like random scav names, are shown in Latin letters by default. Turn off `Names > LatinNames` in the client config to post them as the game has them.
- **Prices** come from the server's own flea price table, so no other mod is needed. Items without a flea price count as 0.
- A kill on yourself shows as "Self-inflicted". Cyrillic bot names are turned into Latin letters when the game can't translate them.
- **Bosses reported:** Reshala, Killa, Glukhar, Sanitar, Tagilla, Knight, Shturman, Zryachiy, Kaban, Kollontay, Partisan, Cultist Priest and Santa.

## Building from source
You need the .NET 10 SDK and an SPT 5.0 install. The projects read the SPT and BepInEx DLLs from your install (read only, nothing is copied into it).
Run `BUILD.bat`, or `BUILD.bat "C:\path\to\your\SPT"` if your install isn't at `D:\SPT 5.0`. The zip lands in `Server\bin\TownCrier.zip`.

## 💬 Join the Discord

Found a bug? Got an idea? Want to yell at the bots? Come hang out in Goob's Workshop, where I take requests and break things on purpose: https://discord.gg/S4J2jrF7q2

## Credits
Town Crier is a rewrite for SPT 5.0 based on **Discord Raid Feed by ShaneeexD** (MIT). The idea, the event structure and the original code come from that mod, and its copyright notice is kept in `LICENSE`. Released with ShaneeexD's blessing: he was asked first and said go ahead. Thanks for the original! Loot valuation was inspired by Loot Net by 20fpsguy; no Loot Net code is used.

Made by TheProdigalGoob. MIT licensed.

