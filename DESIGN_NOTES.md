# Multiplayer Stability Design Notes

## Status

1.1.0 targets the public Rogue Trader **1.7.0.2260** build. Static compatibility checks and an
isolated in-game startup test passed. Nothing in this document is a claim of post-port multiplayer
validation.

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

The code compiles directly against the public 1.7.0.2260 assemblies, without changing the shared
Unity project. The metadata test passed with:

- 42 Harmony patch classes and 48 target bindings;
- one matching getter at each of seven fog sites and the AI time-scale site;
- 173 engine member references, the manual RNG hook, and selected private fields used by reflection.

The installed Steam build ID `27227578` and Windows depot manifest `126874561063902456` matched
the public branch on 2026-12-08. Compared with the reviewed media build, only two bug-report UI
classes and `MovePartyItemsAction` changed in the Code.dll decompile; no retained patch target
changed. The other eleven reviewed assemblies retained their hashes.

Recommended paired multiplayer regression coverage:

1. Clean startup: seven FogGate lines, one TimeScaleFix line, diagnostics armed, no patch errors.
2. Exact compatibility decision, native Steam transfer, Photon fallback where available, reconnect.
3. Charges that still attack at the endpoint, including parries and destructible cover.
4. Officer extra turns with Cyber Eagle, Tactician healing, and different platform achievements.
5. Dialogue inspection/selection, augmentation UI, traps, and area transitions.
6. Narrative-area and corpse-heavy-map performance.

On 2026-12-08 a real game startup test on 1.7.0.2260 installed all 42 patch classes, reported all
eight expected transpiler sites, initialized both diagnostics, and reached the startup-complete
marker. The test used a separate profile with only this native mod enabled; shared UMM loading was
skipped for that process. It loaded no campaign, sent no UI input, and closed normally. All 78
monitored normal-profile save/mod files retained their hashes.

The game log also contained a Steam Workshop installer NullReferenceException before this mod
initialized, identified by the project owner as the known stale-subscription issue after Workshop
support was removed. Missing encyclopedia/AssetBundle messages also appeared; their cause is not
established by this test. None prevented startup. Chargen-time RNG
candidate records are diagnostic observations, not evidence of a multiplayer divergence.

No multiplayer session has been performed for this port. The release package contains the tested
DLL and manifest plus unchanged content bundles, localization, settings, and the Blueprints keep-file
from the public 1.0.0 package. Repeat compilation produced an identical DLL; archive entry hashes
were checked against the staged package.

## Build And Publication

The runtime guard checks Code.dll module ID `3f099293-9d65-4571-8c8b-a99e5da16482`.
The build script additionally checks SHA-256
`BD71024258E9CE8DF33D8B585D6DB4E1422D81A3E31D156FA75DA24820BA745F`.

These identify the reviewed public build, not every future 1.7 update. Compare new assemblies and
rerun tests before changing the guard. No script in this repository pushes, tags, uploads, or creates
a release.
