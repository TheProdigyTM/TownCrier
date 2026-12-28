# Changelog

## 1.0.2
- **Fixed: some Quest Complete cards had a blank quest name.** The game sometimes hands over an empty name for a quest. Town Crier now sends the quest id as well, and the server looks up the real quest name. Update **both** DLLs (client and server), and keep your own `config.json`.

## 1.0.1
- Updating from 1.0.0: copy only the two DLLs and `package.json` over the old ones and keep your own `config.json` (the zip holds a stock config that would overwrite yours).
- New client setting `Names > LatinNames` (on by default): Russian player names, such as random scav names, now show in Latin letters in Discord. Turn it off to keep the original names.

## 1.0.0
First release of Town Crier, a rewrite of Discord Raid Feed for SPT 5.0 (server + client).

- Rebuilt for SPT 5.0 (net10.0, BepInEx 6). Server and client halves talk over the server's own routes using SPT's request helper.
- Embeds: Operator Down (killer, weapon, body part, headshot, distance, gear value lost), Boss Eliminated, Rare Loot Found, Successful Extraction (FIR loot value and total inventory value), Run Through, Quest Complete, Level Up, Achievement Unlocked.
- Kills and XP on the extraction and death embeds, with a breakdown like "11 (8 Scavs, 2 PMCs, 1 Boss)".
- Loot is valued from the server's own flea prices, no other mod needed.
- Secure container contents at raid start are ignored for loot and gear value.
- Settings (events on/off, loot minimum, ignored maps, minimum raid length) now live right in `config.json`. A hosted remote config is still supported if you want one.
- New `username` setting: posts show up as "Town Crier" without renaming the webhook in Discord. Blank uses the webhook's own name.
- No screenshots, by design. Posts are clean text embeds.
- Quiet log by default. Detailed lines only show with `Diagnostics > VerboseLog` in the client config. `SlowHookLog` (on by default) logs a short per-raid timing summary so you can see the mod costs next to nothing.
