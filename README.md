# Multiplayer Stability

Targeted co-op desync fixes and diagnostics for **Warhammer 40,000: Rogue Trader**.

**For Rogue Trader 1.7.2.2442, use Multiplayer Stability 1.1.3.** Update every player together.
Version 1.1.2 installs no patches on this game build.

| Rogue Trader | Multiplayer Stability |
|---|---|
| 1.7.2.2442 | [1.1.3](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.3) |
| 1.7.1.5 | [1.1.2](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.2) |
| 1.7.1.1 or 1.7.1.2340 | [1.1.1](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.1) |
| 1.7.0.2260 | [1.1.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.1.0) |
| 1.6.1.514 | [1.0.0](https://github.com/Sternab/MultiplayerStability/releases/tag/v1.0.0) |

Version 1.1.3 passed offline build, patch compatibility and package checks. In-game startup
and multiplayer testing are pending.

## What Changes In 1.1

Rogue Trader 1.7 implements many fixes previously supplied by this mod. Those patches have been
removed, including the custom Steam transfer. Fast save transfer now belongs to the game.

The remaining mod covers fog-dependent mechanics, charge-cache reuse, dash delivery, sleep
consistency, pause consensus, dialogue command handling, and sequenced loading barriers. It also
keeps bounded diagnostics for investigating desyncs. It never starts a resync automatically or
suppresses the game's warning dialog.

Native dialogue inspection, augmentation barks, achievement rewards, and projectile behavior are
no longer replaced by the old mod workarounds.

## Requirements

- The game build matching your mod version above. On an unrecognized engine module, the mod
  logs an error and installs no patches.
- The same Multiplayer Stability version and compiled DLL on every player.
- Matching gameplay-affecting mods. The compatibility handshake does not certify other mods.
- Save backups. Multiplayer validation of this port is still pending.

There are no required mod dependencies. GOG and four-to-six-player sessions remain unverified.

## Installation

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

At startup, search `GameLogFull.txt` (see [log location](#troubleshooting-and-reports)) for:

```text
[MPStability] [Init] Multiplayer Stability 1.1.3; engine 1.7.2.2442; save transport is native.
[MPStability] [Init] Patches applied (42 classes).
```

Do not continue if the line reports `FAILED`, or if any Multiplayer Stability line contains
`[Init][ERR]`, `PATTERN NOT FOUND`, or a component `[ERR]`. Patch classes load independently, so one
startup failure can leave a multi-class component only partly active.

Before a save-transfer launch, peers exchange their compiled module IDs. The peer that starts the
save checks those identities and the advertised manifest versions, then sends one reliable
compatibility decision directly to each other peer before the game's `LoadSave` message. Decisions
are keyed by sender so vanilla's non-owner and simultaneous save-start behavior remains available:

- matching manifest versions and compiled module IDs enable simulation fixes and custom
  protocols;
- a missing or different build selects vanilla simulation and barrier behavior for compatible
  clients that support this protocol (0.9.0 and later);
- if a peer advertises Multiplayer Stability but the save-sender decision is missing or invalid, the
  client refuses the load rather than enter play with a different policy.

Look for `[Compat] Compatible` on every peer when testing the fixes. Pre-0.9 builds do not understand
this decision and remain unsupported in mixed-version sessions. The module ID identifies the
compiled assembly but does not prove that every Harmony patch installed correctly, so clean startup
logs are still required.


## Known Limitations

- Local fog, view state, physics membership, and movement completion remain engine-level inputs.
  The retained patches address particular branches, not every source of nondeterminism.
- Hidden AI turns use the ordinary AI speed instead of the fog-dependent 16x branch.
- The sleep policy keeps combat-relevant units consistent by distance and keeps corpses revealed;
  NPC-dense and corpse-heavy areas still need performance checks.
- Dash effects resolve from the endpoint. A local completion tick can still differ.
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

## Uninstalling

The mod adds no save-required content or blueprints. Disable or remove it on every machine before
the next session. Existing saves then use vanilla multiplayer behavior.


## Building

The standalone code build uses the installed game's managed assemblies without changing any shared
Unity editor references:

```powershell
.\Build.ps1 -GameRoot "PATH_TO_ROGUE_TRADER" -UnityEditor "PATH_TO_UNITY_6000.0.64f1"
```

It writes the DLL and symbols to ignored `artifacts/`. It does not package assets, install anything,
or publish. It refuses an unreviewed `Code.dll`.

For a complete Unity package, use a **separate project** extracted from the target build's
`Modding/WhRtModificationTemplate.tar`, copy this repository's mod directory into it, and run
`Assets > Modification Tools > Build`. Do not overwrite another mod project's editor references.
Include `Blueprints/README.txt` in the package because installers may discard an empty directory.

The offline target test accepts a local dnSpy/dnlib installation:

```powershell
.\tests\Verify-Compatibility.ps1 -Managed "GAME\WH40KRT_Data\Managed" -ModDll ".\artifacts\MultiplayerStability.dll" -Dnlib "PATH_TO_DNLIB.dll"
```

The test reads metadata only. It checks patch bindings, critical fields, IL match counts, and engine
member references. In-game startup and paired multiplayer testing are separate requirements.
No game assemblies or decompiled code belong in this repository.

## Credits

- Built with Owlcat Games' Rogue Trader modification template.
- Developed from paired multiplayer logs, decompiled code review, and community testing.
- This is an unofficial fan modification. Warhammer 40,000 and related marks belong to Games
  Workshop. Rogue Trader belongs to Owlcat Games.

## License

MIT. See [LICENSE](LICENSE).
