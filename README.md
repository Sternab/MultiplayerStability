# Multiplayer Stability

Targeted co-op desync fixes and diagnostics for **Warhammer 40,000: Rogue Trader**.

**[Download 1.3.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.3.0) for Rogue Trader 1.7.2.2549.**
Close the game and update every player with the same ZIP. For older builds, use the table below.

| Rogue Trader | Multiplayer Stability |
|---|---|
| 1.7.2.2549 | [1.3.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.3.0) |
| 1.7.2.2442 | [1.1.3](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.3) |
| 1.7.1.5 | [1.1.2](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.2) |
| 1.7.1.1 or 1.7.1.2340 | [1.1.1](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.1) |
| 1.7.0.2260 | [1.1.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.0) |
| 1.6.1.514 | [1.0.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.0.0) |

**Testers:** Replace the private 1.3.0 build with the release ZIP on every machine.
The version label is the same, but the private build lacks the loading-screen fix.

## What The Mod Changes

Rogue Trader 1.7 implements many fixes previously supplied by this mod. Those patches have been
removed, including the custom Steam transfer. Fast save transfer now belongs to the game.

The remaining mod covers fog-dependent mechanics, charge-cache reuse, dash delivery, sleep
consistency, pause consensus, dialogue commands, loading-screen randomness and loading barriers. It also
keeps bounded diagnostics for investigating desyncs. It never starts a resync automatically or
suppresses the game's warning dialog.

Native dialogue inspection, augmentation barks, achievement rewards, and projectile behavior are
no longer replaced by the old mod workarounds.

## Requirements

- The game build matching your mod version above. On an unrecognized engine module, the mod
  logs an error and installs no patches.
- The same Multiplayer Stability version and compiled DLL on every player.
- Matching gameplay-affecting mods. The compatibility handshake does not certify other mods.
- Back up your saves before updating.

There are no required mod dependencies. GOG and four-to-six-player sessions remain unverified.

## Installation

**Updating:** Close Rogue Trader on every machine. If the game reports an installation problem,
remove just the `Modifications\MultiplayerStability` folder, then reinstall from the fresh ZIP.
Do not merge it into an old installation. A version shown in the Mods menu only identifies the manifest.

### ModFinder

[ModFinder](https://www.nexusmods.com/warhammer40kroguetrader/mods/146) is the recommended installer.
For public releases:

1. Download the release ZIP matching your game version from
   [GitHub Releases](https://github.com/Sternab/MultiplayerStability/releases).
2. Drag the unchanged ZIP onto ModFinder's **Drag zips here to install** area.
3. Confirm that Multiplayer Stability is installed and enabled on every machine.
4. Launch the game, enable the mod from **Mods** if required, and restart when prompted.

### Manual

1. Close the game and download the release ZIP.
2. Create:
   `%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\Modifications\MultiplayerStability`
3. Extract the ZIP contents into that folder.
4. Confirm this file exists:
   `...\MultiplayerStability\OwlcatModificationManifest.json`
5. Open this file in a text editor:
   `%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\OwlcatModificationManagerSettings.json`
6. Add `"MultiplayerStability"` to the `EnabledModifications` array. Keep any existing mod names
   and other settings; separate names with commas. If this is your only enabled mod, the entry is
   `"EnabledModifications": ["MultiplayerStability"]`.
7. Save the file, launch the game, and confirm the startup line in
   [Multiplayer Check](#multiplayer-check) below. Repeat these steps on every player's machine.

If the settings file does not exist, create it with the following contents. Make sure its filename
ends in `.json`, not `.json.txt`:

```json
{
  "EnabledModifications": ["MultiplayerStability"]
}
```

Extracting the files alone does not enable the mod. Without the settings entry, it may not appear
on the in-game Mods page or load its patches.

Do not extract directly into `Modifications`, and avoid a doubled
`MultiplayerStability\MultiplayerStability` folder.

Do not mix mod versions in a co-op session.

## Multiplayer Check

For 1.3.0, check that `Assemblies` contains both `MultiplayerStability.dll` and
`MultiplayerStability.InstallCheck.dll`. At startup, search `GameLogFull.txt`
(see [log location](#troubleshooting-and-reports)) for:

```text
[MPStability] [Init] Multiplayer Stability 1.3.0; engine 1.7.2.2549; save transport is native.
[MPStability] [Init] Required hooks ready (7 fog sites, 1 AI speed site).
[MPStability] [Init] Patches applied (45 classes).
```

Do not continue if the line reports `FAILED`, or if any Multiplayer Stability line contains
`[Init][ERR]`, `PATTERN NOT FOUND`, or a component `[ERR]`. Patch classes load independently, so one
startup failure can leave a multi-class component only partly active.

Lobby checks are preliminary. After the save starts, look for `[Compat] Compatible: save upload epoch`
on the sender and `[Compat] Compatible: save download epoch` on each receiver.
The first loading screen that uses the fix logs `[LoadingScreenRng]` once per game launch.

- The sender checks manifest versions, compiled module IDs and required hook readiness. An
  incomplete installation or unresolved identity selects vanilla rules for peers that receive
  the disabled decision. This does not verify other mods or changes made after startup.
- A missing or invalid decision can block the load. Check `[Compat][BLOCKED]` and all players'
  startup logs. A sampled RNG call alone does not indicate a connection error.
- A slow player is not a timeout. If a player cannot queue a required barrier message at all
  after at least 30 attempts and 30 seconds, the mod requests a local exit from co-op.
  Look for `[SeqLock][ERR]`. Save the logs from each machine before retrying.

## Known Limitations

- Local fog, view state, physics membership, and movement completion remain engine-level inputs.
  The retained patches address particular branches, not every source of nondeterminism.
- Hidden AI turns use the ordinary AI speed instead of the fog-dependent 16x branch.
- The sleep policy keeps combat-relevant units consistent by distance and keeps corpses revealed;
  NPC-dense and corpse-heavy areas still need performance checks.
- Dash delivery uses the charging flag and precomputed targets. It does not recheck live
  distance. The completion tick can still differ.
- A repeated dialogue answer can match a later presentation of the same option. No change to
  dialogue acceptance or dash delivery is included in 1.3.0.
- Weather combat-exit decisions and unequal momentum events remain diagnostic investigations.
  The engine now saves/hashes the Tactician remainder and fixes the invalid healing context.
- Successful compilation, target checks, and startup testing do not establish multiplayer correctness.

See [DESIGN_NOTES.md](DESIGN_NOTES.md) for retained policies and native replacements.

## Troubleshooting and Reports

The full game log is:

```text
%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\GameLogFull.txt
```

To find it, press **Win+R**, paste the folder path below, and press Enter:

`%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader`

**Desyncs:** Collect the matching `mps-*.json` from each player as well. The last 12 incidents
are kept locally in:

`%USERPROFILE%\AppData\LocalLow\Owlcat Games\Warhammer 40000 Rogue Trader\MultiplayerStability\Reports`

Use the filename printed by `[DesyncWatch]`. A serious mismatch updates the first report, so
collect it after the warning. Lobby, connection and installation failures may have no JSON report.
These files contain simulation identifiers and event traces. Review them before sharing privately.
The mod does not upload the files or change Owlcat's own statistics setting.

Report problems through [GitHub Issues](https://github.com/Sternab/MultiplayerStability/issues).
For desyncs, freezes, or transfer failures:

1. Keep a copy of `GameLogFull.txt` from **every player, including the host**, before launching the
   game again. Collect logs from the same session and label them by player or host/client role.
2. Describe what happened, the area and action involved, and the approximate time. For a desync,
   record the action immediately before the first dialog.
3. Include the game version, installed mod versions, and startup patch result from every machine.
   ZIP the logs if they are large.
4. Keep the full logs private until account identifiers have been removed.

Logs from long sessions without desyncs are useful too: they show whether fixes were exercised
without errors.

After a Rogue Trader update, treat the mod as unverified until its Harmony targets and reflected
members have been reviewed against the new build.

### Comparing Reports

The optional [comparison tool](tools/compare_reports.py) uses Python 3.9+ with no dependencies.
Run it from the repository, not the game's Mods menu. Give it one file per player:

```powershell
python tools/compare_reports.py host.json client.json
python tools/compare_reports.py --tick 5146546 host.txt client.txt third.txt
```

The second command is for older full logs with both RNG and UUID traces. Use the potential
mismatch tick. Do not mix text logs with JSON. The tool compares complete ticks, reports order and count
differences separately, and uses matching escalations to finish a split detection tick.
It cannot prove the initiating call or recover missing records. Entity detail covers the
cross-scene and main-area lists, not every state the game hashes.

## Uninstalling

The mod adds no save-required content or blueprints. Disable or remove it on every machine before
the next session. Existing saves then use vanilla multiplayer behavior.


## Building

The standalone code build uses the installed game's managed assemblies without changing any shared
Unity editor references:

```powershell
.\Build.ps1 -GameRoot "PATH_TO_ROGUE_TRADER" -UnityEditor "PATH_TO_UNITY_6000.0.64f1"
```

The build produces both DLLs and their symbols in ignored `artifacts/`. It checks the asset,
both assembly versions and the engine hash. It does not install, launch or publish anything.
Use PowerShell 7 for the offline checks and the code-only package:

```powershell
pwsh -File tests/Verify-Compatibility.ps1 -Managed "GAME\WH40KRT_Data\Managed" -ModDll "artifacts\MultiplayerStability.dll" -Dnlib "PATH_TO_DNLIB.dll"
pwsh -File tests/Verify-Installation.ps1
pwsh -File tests/Verify-Diagnostics.ps1
pwsh -File tests/Verify-Network.ps1
pwsh -File tests/Verify-PsychicBodyglove.ps1
pwsh -File tests/Verify-Kelermorph.ps1
python -B -m unittest discover -s tests
pwsh -File tools/Package.ps1 -BaseArchive "PATH_TO_ORIGINAL_1.1.3_RELEASE_ZIP"
```

The package script reuses five unchanged files from the verified 1.1.3 release, never the old DLL.
It refuses to overwrite an existing ZIP. The template's normal Unity build alone does not create
the independent install checker. Use a separate template project for future asset changes.
Do not include game assemblies, decompiled code or player captures in this repository.

## Credits

- Built with Owlcat Games' Rogue Trader modification template.
- Developed from paired multiplayer logs, decompiled code review, and community testing.
- This is an unofficial fan modification. Warhammer 40,000 and related marks belong to Games
  Workshop. Rogue Trader belongs to Owlcat Games.

## License

MIT. See [LICENSE](LICENSE).
