# Multiplayer Stability Design Notes

## Status

1.3.1 targets Rogue Trader **1.7.2.2639**. The 18 active
components span 23 C# files including startup, installation and reporting code. Component
IDs below remain stable for comparison with 1.0.0.

## Installation and diagnostics

The main entry point checks its assembly version and the engine module before initializing
Harmony. Owlcat loads assemblies before calling individual mod entry points. A second
assembly built from Installation.cs with INSTALL_WATCH checks for an absent or unversioned
main DLL. It has no dependency on the main DLL and schedules a dismissible message on
Unity's canvas callback. It cannot prevent a legacy DLL from running, guarantee a warning
if neither new file is installed, or recover from an assembly loader failure.

DesyncWatch freezes the latest 600 ticks at the first potential mismatch. Two independent
rings hold up to 4,096 RNG state changes and 8,192 event runs. Adjacent repetitions retain
their count. A partial oldest tick is excluded from comparison. On transfer decision, room leave
or tick regression, the mod clears the histories. A later serious warning adds only new
history and a second state snapshot to that incident. A serious report without its first
snapshot is marked as such.

The main thread records observed serialized draws by tick and stream, distinguishing draws
outside simulation. Stack sampling is limited to four streams per tick per phase, reserving
capacity for GlobalUuid. Samples do not account for every caller. Worker draws, inlined
calls and diverted RNG are not counted. The event trace also records first fact attachments,
combat weather, charge paths, paused rotations and Tactician momentum within diagnostic limits.
Local hash ticks are not sender ticks. The bucket heuristic never controls gameplay.

In 1.3.0, each snapshot includes selected player roots (including Achievements and
ProcessionalMapState). Entity detail covers two distinct lists: PlayerState.CrossSceneState and
LoadedAreaState.MainState. Each gets 1,024 entity slots and, at escalation, 2,048 part/fact
hashes. Scene metadata includes the name, data flag and recorded/total counts. Preserve list
order. These are standalone fingerprints, not the game's rotating hash slice or full area hash.
Missing or truncated detail is not proof of absence. Measure detection cost on populated maps.

The detection tick can span two captures. The comparison tool excludes the final open tick.
For matching escalations it joins the two parts of the earlier boundary tick in order, merges
adjacent identical runs and respects each ring's truncation boundary. Legacy text parsing
stays inside the selected potential block. Reports from earlier schema-1 builds remain readable.

Only detached records go to the bounded background writer. A temporary file is replaced
on escalation. Only the last 12 matching report files are kept. The report uses a room
fingerprint rather than the lobby code. Treat local traces as private. Short-lived processes,
writer errors or queue pressure can leave incomplete evidence. No extra network traffic.

## Safety Rules

- No automatic resync and no suppression of the game's desync dialog.
- Simulation changes and sequenced barriers require the existing save-sender exact-build decision.
- Solo, unresolved, and incompatible sessions use the original simulation paths.
- UI guards and diagnostics do not change synchronized gameplay.
- The reviewed engine module is checked before patch discovery. A different module installs nothing.
- Harmony classes install independently. Any startup error invalidates the candidate for testing.
- Save payloads and the choice of Steam or Photon remain native. A compatibility failure
  can prevent LoadSave or refuse a download.

### Readiness and loading

The startup registry in MultiplayerStabilityMain requires the gameplay, compatibility and
sequenced barrier classes to return patched methods. A declined Prepare is not success.
FogGate must match seven distinct methods and the AI speed transpiler must match its getter.
UI and diagnostic hooks are not part of this decision. This observes our installation, not
the effective IL after later mods run. A failed installation does not imply rollback.

A healthy peer advertises its module ID; an incomplete one advertises an empty ID.
Lobby agreement alone does not enable fixes. In 1.7.2.2639, SaveNetManager.UploadSave
calls PhotonManager.CloseRoom before SendMessageToOthers(byte) with LoadSave (1).
The hook on that overload sends each peer a decision immediately before this message.
A false send result takes the game's normal send-failure path. The receiver uses the
actual sender at DownloadSave. Disabled decisions retain the v1 format. Enabled decisions use v2 and
include a fresh 16-byte ID used only by the loading protocol, never by simulation RNG.
A new decision replaces the pending one for that actor. Native LoadSave has no matching
ID; this relies on ordered delivery from one sender, not an atomic network transaction.

Starting in 1.7.2.2639, the sender requests a full scene reload for new players or
when SyncNetManager.WasDesync is set. SaveMetaData carries that decision to the other
players. DesyncWatch no longer clears WasDesync or rewrites the detection window.
After 100 consecutive comparable matches, a later mismatch that meets the native
serious threshold can produce another local report and dialog without repeating
the remote upload. The game owns the first warning and resets its own state.

For each lock point and ordinal, peers track incoming reaches and successful outgoing
enqueues independently. A queued message is not a delivery acknowledgement. Direct sends
avoid the empty-recipient success case in the broadcast API. Only the next ordinal can
arrive early. Departures remove the original player bit. A delayed frame with another
save ID is ignored. Lock frames (v3) distinguish a reach from a recovery reply. A peer
can answer a reach for the last completed ordinal once per second per requester, even
when it no longer polls that point. Only a peer waiting on that ordinal with a queued
reach to the responder can count the reply. Replies never trigger further replies.

A slow peer causes a warning at 30 seconds and continued retries.
A required recipient with no successful local enqueue after at least 30 attempts and
30 seconds triggers the native StopPlaying path locally. Switching halfway to vanilla
cannot recover an occurrence another peer already left. There is no forced remote kick.

## Retained Components

| ID | Component | 1.7 behavior and evidence |
|---|---|---|
| C01 | MultiplayerCompatibility | Required hook readiness, module identity and save-sender decision. |
| C04 | DesyncWatch | Logs hash buckets, RNG fingerprints, child/entity hashes, UUID callers, and transition context; no dialog suppression. |
| C07 | SequencedLocks | Save-specific ordinals, enqueue tracking, retries and progress. No mid-barrier fallback. |
| C08 | DeterministicSleep | Distance policy for combat-relevant units, cutscene/starship holds, corpse reveal, and fade-wake cancellation remain. Ambient predicate updated to the 1.7 deterministic frustum and combat exception. |
| C09 | FogGateFix | Seven method sites, one getter each. The previous two movement reads now live separately in TickMovement and CurrentMaxSpeed. |
| C10 | DashDeliveryFix | Endpoint delivery and UniqueId ordering retained. Exact new HandleNecessaryTargets signature includes isMoving. |
| C12 | LeakDetector | Main-thread draw counts and sampled call sites in multiplayer. No changes to RNG behavior. |
| C14 | LocalTimeScaleFix | Only the fog-dependent AI fast-forward patch remains. Local pause-bind slow motion is fixed natively. |
| C20 | WeatherCombatExitDiag | The profile-override-dependent simulation decision remains; diagnostic only. |
| C21 | TrapPauseDiag | Keyed pause-episode breadcrumbs and exception logging only. Native IK null checks replace our containment. |
| C23 | ChargePathDiag | Partial cache suppression and bounded resolution logs moved to TurnBasedPathfindingService. Exact matches retain target checks. Test the final attack separately. |
| C24 | TacticianDiag | Records existing remainder and event order without creating data. The engine now saves/hashes the remainder. |
| C27 | PauseConsensusFix | Existing loading guard and transfer-epoch roster retained. Native code adds a loading-screen guard but still derives the ready mask from local ActivePlayers. |
| C28 | DialogAnswerCommandFix | Existing offered-answer/cue-occurrence policy retained; native command-side drop guards remain. |
| C29 | UiLifecycleGuards | Only the experience display's disposed-unit guard remains. Other captured paths are repaired natively. |
| C34 | PsychicBodygloveFix | Restricts the armour's fake-critical callback to hits on the wearer. |
| C35 | KelermorphWeaponFix | Isolates the boss's equipment notifications and refreshes its three pistol groups before AI selection. |
| C36 | LoadingScreenRngFix | Redirects the loading screen's serialized random stream to the local UI stream after the exact-build decision. |

### Loading screen RNG

On the Roaring Pit exit, two reports showed six versus three LoadingScreen draws
at tick 3765252. It was the only recorded stream that differed at 3765264. The first
different local randomState hashes followed at 3765268. Both samples included
ShowEmptyAreaScreen, but they do not identify which hint or portrait branch varied.

LoadingScreenVM.Random supplies the UI with a serialized stream on normal loads.
The postfix replaces only that result with PFStatefulRandom.UI, which the engine
excludes from serialization. ResetUI, ExceptionReporter and other substituted
results pass through. The hash calculation and random stream list are unchanged.

The older paired captures establish the defect mechanisms and prior mitigations. They do not
validate these patches against new content, changed surrounding code, or the new transfer stack.

### Psychic Bodyglove

In [issue #3](https://github.com/Sternab/MultiplayerStability/issues/3), the earliest observed differences
were at ticks 3914103 and 4033354. The host attached `PsychicBodyglove_CountBuff` to Cassia
seven and five times respectively. Both clients attached it once per incident. Those extra
attachments are consistent with 96 and 64 extra recorded GlobalUuid draws. The traces do not establish
why callback counts differed. The separate 21:29 mismatch did not have this signature.

`AbilityCriticalHit` raises `IFakeCriticalHandler` on the attacker. Global subscribers also
receive it. Unlike a target-side attack rule, `WarhammerWeaponHitTriggerTarget.HandleFakeCritical`
does not check that the wearer was hit. The bodyglove effect applies a counter to its caster
which removes the protection. C34 skips only this effect's callback when the target is
another unit. It leaves incoming hits, damage nullification and other equipment alone.

Test from a pre-combat save with the armour equipped. Use Lidless Stare against multiple
enemies and check for the first `[BodygloveFix]` skip. Confirm the next incoming critical
hit still consumes protection normally. A cast without a critical hit need not log a skip.

### Kelermorph pistols

At 21:29 in issue #3, all three peers fired Dead Shot at Kibellah. Only the host logged
ten duplicate AdditionalLimbs cooldowns. The first mismatch was at tick 3927117. After
reloading, the host fired Suppressor and Liberator while both clients ended the turn.
The first recorded RNG difference came later, at 3927165.

The host built a preview with weapons at 3927088. Weapon rebuild notifications reach
unrelated paired-weapon owners, but the logs do not identify every refresh. The three
burst abilities start with the same primary and secondary groups. The native paired-weapon
refresh separates them by slot and appends AdditionalLimbs every time. Filtering events
or removing duplicates alone cannot guarantee that the first refresh happened.

C35 is limited to the live Kelermorph Avenger boss in exact-build co-op. All three hooks
must install. It rejects foreign weapon rebuilds, runs the active Two Weapon Fighting
component's own group refresh before AI selection and removes only duplicate AdditionalLimbs
entries. It never clears cooldowns or chooses an attack. The first refresh logs
`[KelermorphFix]`. Test from before the fight with one player inspecting a character.
Compare the boss's attacks across peers, including after a reload. Ammo, action points
and available targets still determine which attacks the AI uses.

### Charge Regression Boundary

The cache patch only returns null from `FindPartialCachedPath`. It does not skip charge delivery,
move the caster, or suppress the final attack. Full cache hits still include target identity.
The dash patch uses IsCharging rather than the new isMoving argument. On the normal path,
the endpoint is written before the flag clears. Cleanup can also clear it. All remaining
precomputed targets are delivered without rechecking distance, including targets that moved.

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
starships, and corpse-heavy maps are required regression tests. The 25 m cutscene hold is not
a guarantee of playback: CheckIsAnyAnchorActive separately tests local fog and a 24.2 m radius.

In 1.7.1.1, `CanJoinCombat` also excludes uncontrollable remote companions. The mod calls the
engine predicate rather than duplicating it, so that exclusion is preserved. The new predicate
reads companion state, party membership, and mechanic features, not local ownership or visibility.
The ambient sleep method itself is unchanged. The frustum controller adds missing-view guards;
the mod does not replace that controller or remove those guards.

## Retired Components

These implementations were retired in 1.1. Their source remains in git history.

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

### 1.3.1 compatibility review

Reviewed the public Windows build 27786841, depot 2186681 manifest 3554785129145810103.
Compared with 1.7.2.2549, 28 of 10,619 C# files in the Code.dll export changed after
ignoring token and address comments. The new CloseRoom parameter does not change
the LoadSave send hook. The compatibility check verifies the sender's WasDesync
read, the metadata write and the receiver's call to CloseRoom. The loading-screen
getter and sleep predicate are unchanged. The experience event now filters the
unit before UpdateData, but UpdateData still needs the disposed-unit guard.

Test a late join and a reload after a serious desync in co-op. Compare the
PhotonManager.CloseRoom forceReloadAllScenes log on the sender and receiver.
An isolated startup cannot verify the paired reload.

### 1.3.0 validation

The two independent transfer reset hooks were removed and the loading screen getter
was added. Expect 45 classes and 51 target bindings. Verify-Network compiles the
production startup, handshake, loading screen and lock code with
substitute Harmony results, game objects, a clock and a rejecting transport. It checks
the six-versus-three draw case, recovery replies, duplicate suppression and rejection
of stale saves and ordinals. These tests do not exercise live Photon delivery.

The private two-player build completed six save loads and 14 barriers per player,
including a non-host load. It produced the Prison incident above. The new getter
still needs a paired test of that transition on the release build.

### 1.2.1 offline checks

46 Harmony classes, 52 target bindings, eight transpiler patterns and 196 engine references
resolved. The compatibility test also checks that the equipment callback only forwards
to the group refresh. The isolated cooldown test exercised all six firing orders with
repeated updates and existing duplicate entries. This does not test a live AI turn.

### 1.2.0 offline checks

Compared with 1.7.2.2442, the normalized Code.dll decompile has 39 changed files and one
addition. Changes in Game and TurnController do not touch the patched methods. Both
critical-hit handlers are unchanged. The installed blueprint pack still links the effect's
target trigger to the counter and the counter's removal action to the effect.

The offline checks covered both assembly versions, entry points, 43 Harmony classes and
49 target bindings. On the archived three-peer
0.9.7 incident at tick 5146546 the comparator identified GlobalUuid at 5146543, with
608/592/592 draws and 16/15/15 Proving Ground buff records on Abelard. This tests the
legacy reader, not current game behavior. In-game startup, UI and paired validation are pending.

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

The runtime guard checks Code.dll module ID `a50d09c8-baa5-4ad2-b8cd-03a8bf88362f`.
The build script additionally checks SHA-256
`9C1D98B892D8CDEF1643796E3123CAF37DE81BF0CA1D96CC1276E713B37655E3`.

These identify the reviewed 1.7.2.2639 module, not every future 1.7 update. Compare new assemblies and
rerun tests before changing the guard. No script in this repository pushes, tags, uploads, or creates
a release.
