# Multiplayer Stability Design Notes

## Status

1.1.3 targets the Code.dll from public Rogue Trader **1.7.2.2442**. Compilation, static compatibility
checks and package verification passed. No game was launched for this release. Startup and paired
multiplayer validation are pending. The 1.1.0 startup result below applies only to 1.7.0.2260.

The release contains **15 retained components across 17 C# files**, including the entry point and
engine-build guard. Historical component IDs below remain stable for comparison with 1.0.0.

## Safety Rules

- No automatic resync and no suppression of the game's desync dialog.
- Simulation changes and sequenced barriers require the existing save-sender exact-build decision.
- Solo, unresolved, and incompatible sessions use the original simulation paths.
- UI guards and diagnostics do not change synchronized gameplay.
- The reviewed engine module is checked before patch discovery. A different module installs nothing.
- Harmony classes install independently. Any startup error invalidates the candidate for testing.
- Native save transport is never intercepted or reconfigured by this version.

The compatibility handshake remains at `SaveNetManager.UploadSave/DownloadSave`, which retain
their task contracts. It no longer controls the game's transport choice. The native coordinator
selects Steam or Photon independently.

## Retained Components

| ID | Component | 1.7 behavior and evidence |
|---|---|---|
| C01 | MultiplayerCompatibility | Same all-to-all module identity and save-sender epoch decision; API targets checked against 1.7. |
| C04 | DesyncWatch | Logs hash buckets, RNG fingerprints, child/entity hashes, UUID callers, and transition context; no dialog suppression. |
| C07 | SequencedLocks | Identity/retry/abort/progress policy retained; native LockNetManager is unchanged at the reviewed methods. |
| C08 | DeterministicSleep | Distance policy for combat-relevant units, cutscene/starship holds, corpse reveal, and fade-wake cancellation remain. Ambient predicate updated to the 1.7 deterministic frustum and combat exception. |
| C09 | FogGateFix | Seven method sites, one getter each. The previous two movement reads now live separately in TickMovement and CurrentMaxSpeed. |
| C10 | DashDeliveryFix | Endpoint delivery and UniqueId ordering retained. Exact new HandleNecessaryTargets signature includes isMoving. |
| C12 | LeakDetector | Logs candidate out-of-tick hashed draws and tracks in-tick UUID callers. Native weather effects are no longer an activation test. |
| C14 | LocalTimeScaleFix | Only the fog-dependent AI fast-forward patch remains. Local pause-bind slow motion is fixed natively. |
| C20 | WeatherCombatExitDiag | The profile-override-dependent simulation decision remains; diagnostic only. |
| C21 | TrapPauseDiag | Keyed pause-episode breadcrumbs and exception logging only. Native IK null checks replace our containment. |
| C23 | ChargePathDiag | Partial cache suppression and bounded resolution logs moved to TurnBasedPathfindingService. Exact hits and final attack behavior remain intact. |
| C24 | TacticianDiag | Records existing remainder and event order without creating data. The engine now saves/hashes the remainder. |
| C27 | PauseConsensusFix | Existing loading guard and transfer-epoch roster retained. Native code adds a loading-screen guard but still derives the ready mask from local ActivePlayers. |
| C28 | DialogAnswerCommandFix | Existing offered-answer/cue-occurrence policy retained; native command-side drop guards remain. |
| C29 | UiLifecycleGuards | Only the experience display's disposed-unit guard remains. Other captured paths are repaired natively. |

The older paired captures establish the defect mechanisms and prior mitigations. They do not
validate these patches against new content, changed surrounding code, or the new transfer stack.

### Charge Regression Boundary

The cache patch only returns null from `FindPartialCachedPath`. It does not skip charge delivery,
move the caster, or suppress the final attack. Full cache hits still include target identity.
The dash patch still waits for the mechanics endpoint before handling targets. This preserves the
correction for the early version that attacked from the starting position and therefore missed.

Test charges into occupied cells, parries, repeated targeting previews, and destructible cover.
Confirm the final attack occurs, not merely that movement finishes without a desync.

### Sleep Policy

1.7 separates authored simulation bounds from animated renderer bounds. That improves the camera
input, but local fog still affects sleeping, local visibility still affects corpse reveal, and
EntityFader still wakes units during fades. The existing distance policy is retained for those risks.

The ambient predicate now mirrors the reviewed 1.7 clauses, including `!IsInCombat` on camera
freezing and `IsInCameraFrustumDeterministic`. Timer aging remains the documented uniform policy:
each non-negative timer ages once after the staged apply pass. Compute failures leave state
untouched; apply failures can leave partial flag writes before vanilla reruns.

This remains a deliberate behavior change. Far scripted approaches, populated narrative areas,
starships, and corpse-heavy maps are required regression tests.

In 1.7.1.1, `CanJoinCombat` also excludes uncontrollable remote companions. The mod calls the
engine predicate rather than duplicating it, so that exclusion is preserved. The new predicate
reads companion state, party membership, and mechanic features, not local ownership or visibility.
The ambient sleep method itself is unchanged. The frustum controller adds missing-view guards;
the mod does not replace that controller or remove those guards.

## Retired Components

The old implementations remain in git history, not in the 1.1 build.

| Former component | Native replacement observed |
|---|---|
| C02 TransferBooster / C03 Steam transfer | Native transfer coordinator, Steam/Photon strategies, per-peer fallback, acceptance checks, integrity checking, and acknowledgement pump. |
| C05 Weather RNG | Visual weather timing and lightning placement use the non-hashed FX stream. |
| C06 Projectile RNG / C16 Projectile position | Visual aim RNG and separate ImpactPoint/GetViewTargetPoint paths; the random-locator mechanics helper is removed. |
| C11 PreviewGhostFix / C13 PreviewRulebookGuard | Whole preview-copy RNG scope, preview fact scope, aura exclusion, and global registration guard. |
| C15 DeterministicOrderFix / C26 AllUnitsCombatOrderFix | Default sorted range queries and fully filtered all-unit list sorting. |
| C17 DialogRngFix | Preview RNG scopes and AnswerTreePreview prevent the known uncached show-check write while retaining the UI feature. |
| C18 IdleAnimationRngFix | All eleven reviewed idle draws use IdleStatefulRandom. |
| C19 ActionBarRoleSpamFix | Native null-safe role and room refreshes. |
| C22 AugmentationBarkFix | A synchronized bark command preserves the bark and shared bookkeeping. |
| C25 AchievementRewardFix | Gameplay conditions read UnlockedGameAchievements. Multiplayer unlock requests are owner-issued synchronized commands. |
| C30 PartyPetSpawnerFix | Native null-safe pet cleanup still invokes base disposal. |
| C31 BundleLoadRaceFix | Native in-flight bundle task coalescing. |
| C32 TacticianContextFix | Fact-owned heal rule trigger; remainder persistence and hashing are also native. |
| C33 ProvingGroundExtraTurnFix | Ally marker has no components and is shadow-deleted; the feature owns the revised trigger. |

### Blueprint Follow-Up

The first DLL-only comparison could not settle C25/C33. The follow-up checked the supplied template
and the installed runtime blueprint pack:

- `b742a077d9d246c6ab4a3ae4a99d1372`, the old Proving Ground marker, contains no trigger.
  The feature `cd1bc2285bb54db78734297bc404684c` now holds the extra-turn logic.
- The cabin reward action `4b2873a33dea4a26a4087d8941f10238` was not simply deleted. It moved to
  `Trophies` (`4e3fada23c5e46c88c940d97bd701296`). Its condition now reads the game's shared
  achievement collection rather than the mutable local platform list.
- The new collection initializes from loaded save achievements before platform synchronization,
  participates in game-state hashing, and receives owner-issued synchronized unlock commands.

These findings justify retiring the two narrow workarounds. They are not a full audit of every new
achievement or Proving Ground interaction. No proprietary blueprint exports are included here.

## Validation

### 1.1.3 on Rogue Trader 1.7.2.2442

On 2026-12-17 the installed game matched public Steam build `27476554`, Windows depot
2186681 manifest `3996991959900680658`. Compared with 1.7.1.5, the normalized Code.dll
decompile had 110 changed files, 13 additions and one removal. Two classes we patch
changed: `Game` resets the ability targeting cache during teardown, and
`UnitMovementAgentBase` can force a path blocker refresh. Neither change touches
our target methods. The sleep predicate is unchanged.

Offline checks covered 42 Harmony classes, 48 bindings, eight transpiler patterns,
173 engine member references, the RNG hook and selected reflected fields. Repeat builds
at the same output path matched. All seven ZIP entries matched staging, including
five unchanged data and configuration files from 1.1.2. These checks do not establish
whether the game's co-op fixes resolve specific multiplayer scenarios.

### 1.1.2 on Rogue Trader 1.7.1.5

On 2026-12-15 the installed game matched public Steam build `27392449` and Windows depot
2186681 manifest `7611048307565798213`. Comparing the normalized Code.dll decompiles against
the module shared by 1.7.1.1 and 1.7.1.2340 identified one changed file out of 10,606.
`OutOfCasterTurnFactActivator` now excludes the preparation turn and clears the effect when
preparation starts or turn-based mode ends. No retained patch target or replicated sleep
predicate changed. This comparison covers Code.dll, not the game's blueprint or narrative data.

The mod compiled directly against the installed game assemblies without changing the shared
Unity project. The metadata test passed with:

- 42 Harmony patch classes and 48 target bindings;
- one matching getter at each of seven fog sites and the AI time-scale site;
- 173 engine member references, the manual RNG hook, and selected private fields used by reflection.

Two builds at the same output path produced identical DLLs. All seven ZIP entries matched
staging. The five files other than the DLL and manifest matched the published 1.1.1 ZIP.

### Earlier Builds

The 1.7.1.1 check used installed Steam build `27316751`. During verification on 2026-12-11 the public app build
advanced to `27320328`, but its Windows depot manifest remained `6290071578505816865`, matching
the installed and reviewed Windows files. Code.dll retained the reviewed hash and module ID.
Compared with 1.7.0.2260, the normalized Code.dll decompile has
24 changed files and one added file (including generated metadata). All retained patch target
methods and the replicated ambient sleep predicate are unchanged. Nearby changes include combat
eligibility, missing-view guards, movement/pathfinding, and synchronized Twitch rewards. These
were reviewed without introducing another gameplay workaround.

On 2026-12-12 the installed and public Steam build was `27331672`, with Windows depot manifest
`7683300750979110412` and game version 1.7.1.2340. Its Code.dll was byte-identical to the
1.7.1.1 module. The released 1.1.1 DLL passed all metadata checks against this
installation; rebuilding at the same output path produced the exact released DLL hash
`60B2D949DF79036A3936B494CA56E5B5B20E2E59999B468AEFDF635ACF20DA27`.
No code, manifest, tag, or release ZIP was changed. This is an offline compatibility recheck,
not a gameplay or blueprint regression test. The 1.1.1 startup label read `engine 1.7.1.1`.

### Recommended Multiplayer Tests

1. Clean startup: seven FogGate lines, one TimeScaleFix line, diagnostics armed, no patch errors.
2. Exact compatibility decision, native Steam transfer, Photon fallback where available, reconnect.
3. Charges that still attack at the endpoint, including parries and destructible cover.
4. Officer extra turns with Cyber Eagle, Tactician healing, and different platform achievements.
5. Dialogue inspection/selection, augmentation UI, traps, and area transitions.
6. Narrative-area and corpse-heavy-map performance.

### Previous Test Results

For 1.1.0 only, on 2026-12-08 a real game startup test on 1.7.0.2260 installed all 42 patch classes, reported all
eight expected transpiler sites, initialized both diagnostics, and reached the startup-complete
marker. The test used a separate profile with only this native mod enabled; shared UMM loading was
skipped for that process. It loaded no campaign, sent no UI input, and closed normally. All 78
monitored normal-profile save/mod files retained their hashes.

The game log also contained a Steam Workshop installer NullReferenceException before this mod
initialized, identified by the project owner as the known stale-subscription issue after Workshop
support was removed. Missing encyclopedia/AssetBundle messages also appeared; their cause is not
established by this test. None prevented startup. Chargen-time RNG
candidate records are diagnostic observations, not evidence of a multiplayer divergence.

No startup or multiplayer session was performed for 1.1.1. Its release package contains the
statically checked DLL and updated manifest plus unchanged content bundles, localization, settings,
and the Blueprints keep-file from public 1.1.0. Repeat compilation to the same output path produced
an identical DLL; archive entry hashes were checked against staging and unchanged assets against
the previous release. Builds using a different output directory embed a different portable-PDB
path, so that comparison is not a byte-reproducibility guarantee across output locations.

## Build And Publication

The runtime guard checks Code.dll module ID `403eec2d-f455-4166-b0ce-fe546f0594a2`.
The build script additionally checks SHA-256
`FF4DF01A58BE78BD8D4429D78F13F43EC95273B9ABE0C48947FEC60D2D629480`.

These identify the reviewed 1.7.2.2442 module, not every future 1.7 update. Compare new assemblies and
rerun tests before changing the guard. No script in this repository pushes, tags, uploads, or creates
a release.
