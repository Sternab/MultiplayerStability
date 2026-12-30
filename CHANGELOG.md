# Changelog

This file records public milestones. Point releases that only corrected builds, diagnostics, or
documentation are grouped with the behavior they support.

## 1.3.1 (2026-12-30)

- Updated for Rogue Trader 1.7.2.2639. Use 1.3.0 on game build 1.7.2.2549.
- Preserved the game's new full scene reload after a desync. The mod now tracks
  repeat warnings locally instead of clearing the game's desync flag after 100
  matching checks. The game still decides when to reload scenes.

## 1.3.0 (2026-12-27)

- Loading-screen tips and companion choices now use local UI randomness in compatible
  co-op sessions. Different numbers of choices could cause a desync on area transitions,
  observed when leaving the Roaring Pit in Commorragh.
- Fixed a loading barrier that could release one player after a failed send. Track successful
  sends per recipient and ignore lock messages from previous save transfers.
- A player who finished a loading step can still answer a retry from a player who missed
  that step's message. The reply cannot advance the next step.
- Slow loads keep waiting. A sustained local failure to queue a required message requests
  a local co-op exit after at least 30 attempts and 30 seconds.
- Check required patch installation as well as DLL and manifest identity. Make the decision
  immediately before the native LoadSave message. Save compression and transport stay native.
- Report main-area and cross-scene entity lists separately. Include achievement and processional
  map fingerprints. Compare entity order and split ticks without borrowing records from later incidents.
- No change to combat, dialogue or movement rules. Still targets Rogue Trader 1.7.2.2549.
  Update everyone together, including players who tested the private 1.3.0 build.

## 1.2.1 (2026-12-26)

- Targets a separate desync in the Void Shadows Kelermorph fight reported in
  [#3](https://github.com/Sternab/MultiplayerStability/issues/3). The boss now ignores
  unrelated weapon updates and refreshes its own weapon groups before choosing an attack.
- Keeps the three pistols on independent cooldowns. No changes to ammo, action points,
  player weapons or other enemies. Offline tests passed; co-op confirmation is pending.
- Still targets Rogue Trader 1.7.2.2549. Update all players together.

## 1.2.0 (2026-12-26)

- Checks the manifest against the compiled DLL at startup. An independent checker can warn
  about an old or missing main DLL. Close Rogue Trader before updating.
- Distinguishes a refused save transfer from a compatible fallback to vanilla behavior.
- Saves the first desync snapshot locally. A serious mismatch adds later events and component
  fingerprints to the same file. Repeated events are counted without losing their order.
- Limits RNG caller sampling and keeps the most recent 12 reports. A separate offline tool
  compares reports or legacy full logs from the same incident.
- Prevents a Navigator ability critical hit on another unit from consuming the wearer's
  Psychic Bodyglove protection in compatible co-op sessions. Addresses the repeated buff
  applications reported in [#3](https://github.com/Sternab/MultiplayerStability/issues/3).
  Multiplayer confirmation is pending.
- Targets Rogue Trader 1.7.2.2549. No network protocol changes.

## 1.1.3 (2026-12-17)

- Adds support for Rogue Trader 1.7.2.2442. Version 1.1.2 installs no patches on this
  game build. Update all players together.
- Updates the engine checks and recompiles against the new game assemblies. No changes
  to gameplay patches, network protocols or native save transfer.
- Verification is offline only. In-game startup and multiplayer testing are pending.

## 1.1.2 (2026-12-15)

- Adds support for Rogue Trader 1.7.1.5. The game changed its engine module ID, so 1.1.1
  installs no patches on this build. Update everyone in your co-op group together.
- Recompiled against the new game assemblies and updated the engine checks. No gameplay,
  save transfer or network protocol changes.
- Offline checks passed for all 42 patch classes, 48 targets, eight transpiler patterns,
  173 engine references, repeat builds and the release ZIP. Startup and multiplayer testing
  are pending.

## 1.1.1 (2026-12-11)

- Updates compatibility to public Rogue Trader 1.7.1.1. Version 1.1.0 declines this new engine
  module and installs no patches; all co-op players should update together.
- Reviews the hotfix changes, updates the exact-build guard and build/test assertions, and
  recompiles against the current game assemblies. No new gameplay policy or patch is introduced.
- The existing combat-capable sleep check uses the engine's updated remote-companion exclusion.
  Its replicated ambient sleep predicate and all retained patch target methods are unchanged.
- Offline checks passed: 42 patch classes, 48 target bindings, eight transpiler patterns,
  173 engine member references, same-output repeat-build hashes, and release archive verification.
  No game was launched for this release. Startup and paired multiplayer validation are pending.

- Compatibility rechecked on 2026-12-12 for public game build 1.7.1.2340: Code.dll retains its
  exact hash and module ID, all offline target checks passed, and recompilation produced the
  same DLL as released 1.1.1. Documentation and release notes updated; no new mod version,
  replacement asset, or game launch.

## 1.1.0 (2026-12-08)

- Ports the remaining fixes to the public Rogue Trader 1.7.0.2260 build for Processional of the Damned.
  Use 1.0.0 for the older 1.6.1.514 game build; update all co-op players together.
- Removes patches now covered natively, including the custom save-transfer stack. The game now owns
  Steam transfer, fallback, integrity checks, and acknowledgement pumping.
- Retires preview/RNG/order/projectile workarounds, native lifecycle fixes, and the old dialogue,
  augmentation-bark, achievement-reward, and Proving Ground containments.
- Moves charge-cache suppression to TurnBasedPathfindingService. Exact cache hits and charge's final
  attack path are preserved.
- Splits the movement fog patch across TickMovement and CurrentMaxSpeed. Updates the ambient sleep
  predicate to the new deterministic frustum and combat exception.
- Keeps the AI fog time-scale fix, but removes the now-native pause-bind slow-motion patch.
- Trap rotation is diagnostic-only; the experience display retains its disposed-unit guard.
- Adds a reviewed-engine guard and metadata compatibility test. The port compiles against current
  game assemblies without replacing the shared editor references.
- Tactician diagnostics now describe the natively saved/hashed remainder correctly.
- Verified the public build's Steam identity and assembly changes. Compilation, repeat-build hashes,
  42 patch classes, 48 target bindings, eight transpiler patterns, and real in-game startup passed.
  Paired multiplayer testing of this port is still pending; startup success is not a desync-free guarantee.

## 1.0.0

- First stable release, following extended community testing and a tester-reported full campaign
  without a desync. This is a release milestone, not a claim that every possible desync is fixed.
- Promotes the 0.9.8 runtime unchanged. The release ZIP retains the same DLL and content bytes;
  only the external manifest version changes. No new gameplay, networking, or diagnostic changes.
- Updated the README for the stable release, including the manual activation steps and log-reporting
  instructions added since 0.9.8. Existing limitations and per-fix evidence labels remain in place.
- Update every player's installation to 1.0.0 together. The compatibility check still requires
  matching manifest versions and compiled module IDs, even though the runtime is unchanged.

## 0.9.8

- Added an exact-parity correction for the Cyber Eagle's Proving Ground extra-turn marker. Paired
  three-player v0.9.7 logs recorded the host replacing the final bonus 16 times while both clients
  replaced it 15 times for the same Officer-granted Abelard turn. At tick 5146543 the logs recorded
  608/592/592 `GlobalUuid` draws, a difference of 16 (corrected from 11). The potential
  mismatch was reported at tick 5146546.
- Only the current Proving Ground marker owned by the granted-turn unit may now execute. Detached,
  disposed, and stale marker callbacks are rejected. The final replace-stacking bonus remains the
  same, while redundant remove-and-recreate cycles and their UUID allocation are removed.
- The patch is limited to `EaglePet_ProvingGround_Ally_Marker_Buff`. Other extra-turn triggers,
  solo play, and incompatible sessions remain vanilla. Post-fix multiplayer validation is pending.
- The earlier all-unit ordering fix remains useful for equal marker membership, but cannot repair
  the 16-versus-15 subscriber-count mismatch exposed by this capture.

## 0.9.7

- Repaired the invalid rule trigger used by the Master Tactician talent Comfort in Conformity.
  `TacticalAdvantagePassive` is a global momentum subscriber, but it triggered the heal through a
  mechanics context that was not necessarily current. The resulting `Fact context differs from
  current context` exception occurred after the passive had updated its saved momentum remainder
  and Tactical Advantage buff. Rogue Trader catches exceptions per rulebook subscriber, so later
  subscribers still ran; the exception prevented this passive's intended heal.
- Under exact multiplayer parity, valid contexts retain the original trigger. When the context fails
  the same validation used by `RuleReason`, only that heal call uses the engine's established
  fact-reason pattern before `Rulebook.Trigger`. Tactician arithmetic, buffs, heal amount, target,
  and conditions are unchanged; solo and incompatible sessions remain vanilla.
- Paired v0.8.23 logs recorded the exception repeatedly for Eogann before an isolated Eogann entity
  fork. A later report associates Eogann with desyncs after Officer-granted extra turns. Those older
  exceptions occurred on both peers, so they do not prove the cause of that fork. Context validity
  could still differ on another event, but the fix's effect on the reported desync remains a
  post-fix field question. The existing Tactician remainder diagnostic remains active.

## 0.9.6

- Generalized the previously narrow Proving Ground fix to every
  `ContextActionOnAllUnitsInCombat` target pass. Rogue Trader executes these actions in unsorted
  `AllBaseUnits` order; exact-parity multiplayer now sorts the fully filtered list by `UniqueId`
  before random selection or sequential actions. Targets, filters, and action counts are unchanged.
- Paired v0.9.5 Lex Imperialis palace captures exposed two new buff forks that point back to this
  primitive:
  `VC2_Mercenary_FocusOnTarget_Link_Buff` left one companion hash different, and
  `UndertakerVindictorFlamer_EnemyBuff` advanced `GlobalUuid` a different number of times. The
  shipped blueprint pack confirms that both DLC families use all-unit combat actions. Post-fix
  palace validation remains required, and sorting cannot repair unequal target membership.
- Corrected the `GlobalUuid` evidence dump to emit the newest 700 retained records. Its previous
  oldest-first cap discarded the decisive tick whenever a dense buff shower filled the 1,024-entry
  ring; diagnostics remain log-only.
- Added exact-parity coalescing for concurrent `BundlesLoadService.RequestBundleAsync` calls. The
  first caller retains Rogue Trader's complete loading path; duplicate requests for the same bundle
  await that in-flight task instead of replacing its pending `BundleData` and starting a second
  Unity load.
- This addresses the three-player v0.9.5 FeudalWorld capture where the host alone received Unity's
  duplicate-AssetBundle rejection, failed to spawn `FW_Blacksmith`, and omitted the blacksmith's
  on-spawn cutscene. Both clients matched each other, and every other ambient spawn and cutscene
  count matched across all three peers.
- Dark Heresy's newer `BundlesLoadService` independently uses the same per-bundle in-flight task
  policy. This is source corroboration, not post-fix Rogue Trader field validation.

## 0.9.5

- Added an ungated vendor construction guard for equipment callbacks received after `VendorVM`
  subscribes to EventBus but before its constructor assigns `StashVM`. This removes the exact paired
  exception family recorded in the v0.9.4 long-session logs without changing valid vendor updates.
- Added an exact-parity party-pet spawner cleanup. When `PartyPetSpawner.MyData.OnDispose` holds a
  unit reference that no longer resolves, the mod now runs the base spawner `Clear()` path instead
  of throwing before `HasSpawned` and the serialized reference are cleared. The captured exceptions
  were symmetric, so their relationship to desync remains a post-fix field question.
- Added serious-only standalone hashes for the class-valued child roots used by the generated
  `Player.GetHash128` method. This is bounded diagnostic decomposition for unresolved player-bucket
  forks; it does not change simulation and does not decompose inline scalar or collection fields.

## 0.9.4

- Added ungated, subset-safe UI lifecycle guards for null or disposed units in `SurfaceHUDVM`,
  `CharInfoExperienceVM`, `InventoryDollAdditionalStatsVM`, and
  `InventoryDollAdditionalStatsPCView`. The guards remove the exact exception paths recorded on
  both peers in the paired v0.9.2 folder-3 capture while leaving valid callbacks and simulation
  behavior unchanged. Their effect on the two associated desync episodes still requires field
  validation.

## 0.9.3

- Stabilized cooperative pause consensus against the exact actor roster already validated for the
  save-transfer epoch. Rogue Trader derives `PlayersReadyMask` from each peer's local
  `ActivePlayers` list; the paired v0.9.2 capture recorded one unmatched accepted Pause transition
  immediately before a load-adjacent fork.
- Backported Dark Heresy's loading-screen guard for local pause requests using Rogue Trader's
  equivalent loading flags. The stable epoch roster also covers the short post-hide interval before
  local active-player lists converge.
- Replaced two local transient early returns in `DialogAnswerGameCommand` with semantic acceptance:
  the answer must still be offered by the current cue, and only the first synchronized answer
  command for that cue occurrence is accepted. Commands that pass vanilla's guards remain on the
  vanilla path.
- Added raw in-tick `GlobalUuid` call-site attribution to DesyncWatch. This closes the diagnostic gap
  for `ItemEntity`, `AbilityData`, and other UUID callers that do not pass through
  `EntityFact.Attach`. Medikit behavior is unchanged pending exact caller evidence.

These prevention changes require post-fix multiplayer validation.

## 0.9.2

- Prevented the `There Is Only War...` cabin reward from branching shared inventory according to
  each peer's local platform achievements. Exact-parity multiplayer now suppresses only the
  convicted amulet grant; solo and all other achievement and inventory actions remain unchanged.
- Canonicalized the ally-marker registration order for the Cyber Eagle's Proving Ground feature.
  Three-player captures showed identical RNG and seven identical replacement-buff applications,
  but a different final parent context on each peer because the unsorted all-unit order selected a
  different last marker.
- Reworked DesyncWatch recovery around explicit hash-comparison evidence. It now requires 100
  consecutive checks where every synchronized player supplied a hash and vanilla reported no
  mismatch. A 42-tick gap between mismatch reports can no longer re-arm repeated dialogs and
  telemetry for one unresolved fork.
- Recorded the first three-player v0.9.1 field evidence for the corrected compatibility decision,
  accelerated save transfer, sequenced loading locks, trap containment, and charge-cache guard.

These three new prevention changes require post-fix multiplayer validation.

## 0.9.1 (hotfix)

- Fixed the 0.9.0 load refusal. The compatibility decision used
  `PhotonManager.SendMessageToOthers` before `CloseRoom` populated its target list, so the call
  returned success without sending to either client. Decisions are now sent directly to every peer.
- Changed build identity exchange from client-to-owner to all-to-all and keyed pending decisions by
  save sender. This preserves vanilla's ability for a non-owner to start a save and its lower-actor
  winner when peers start simultaneously.
- Replaced the answer-tree RNG wrapper with a no-side-effect multiplayer UI policy. The query can
  trigger and persist an uncached party skill check, so exact-parity multiplayer now omits only the
  nested-answer marker instead of executing the mutating traversal under local RNG.
- Added accepted-transfer tombstones and periodic completion queries. A client can replay COMPLETE
  after repacking has unregistered vanilla's type-24 receiver, avoiding an ambiguous Photon resend.
- Added generation-based transfer-booster cleanup on lobby join and room leave so abandoned tasks
  cannot leak or later decrement a new session's transfer count.
- Restored loading-barrier progress reporting from sequenced state, capped routine charge-path
  diagnostics at 64 records, and labeled Owlcat's opt-in desync telemetry with the mod version and
  compatibility state.
- Documented and enforced a non-empty packaged `Blueprints` folder so installers do not discard it
  and trigger OwlcatModification's code-only-mod directory warning.

## 0.9.0 (review build)

- Added peer build reports and a host-authored compatibility decision at each save-transfer epoch.
  Matching manifest versions and compiled module IDs enable simulation fixes and custom protocols
  together; incompatible 0.9 peers use vanilla behavior.
- Added framed compatibility messages with sender, module, version, and roster validation. A failed
  host send or a missing decision from a peer that advertises the mod stops the load instead of
  entering play with different policies.
- Added transfer magic, protocol version, transfer IDs, ordered-offset checks, a 512 MiB bound,
  SHA-256 validation, receiver acceptance ACK/NACK, cancellation, idle timeout, and per-peer Photon
  fallback.
- Added sequence identity, retransmission, timeout, and abort behavior to selected loading locks.
- Removed transition-flap dialog suppression. DesyncWatch now records transition context while the
  vanilla dialog remains authoritative.
- Made bucket attribution collision-aware and diagnostic-only, added tick-regression and room
  resets, and replaced local entity labels with stable type and ID labels.
- Added standalone per-entity hash chunks, retryable diagnostic wiring, per-call-site RNG leak
  budgets, and non-mutating Tactician remainder reads.
- Hardened reflective targets, transpiler match counts, context disposal, finalizers, and logging
  failure paths across the patch set.
- Preserved a projectile's frozen end position after launch so the geometry fix cannot restore
  homing behavior.

This aggregate build has passed source review and compilation but has not completed post-fix
multiplayer field validation.

## 0.8.29 to 0.8.32

- Added charge-path source diagnostics for the reported charge, attack, parry, and same-tile
  desync.
- Disabled target-blind partial charge-path cache reuse in multiplayer. Exact target-checked cache
  hits remain enabled; other paths are recomputed.
- Added Tactician momentum diagnostics for the hash-omitted `MomentumThisCombat` remainder.
- Hardened charge-fix activation reporting and documented the three required health signals:
  successful patch startup, `[ChargeFix] Active`, and no multiplayer `partial-cache` result.

## 0.8.26 to 0.8.28

- Added null-safe containment for the paused trap-detection IK reset that could throw after a
  simulation orientation write and abort command processing.
- Kept the trap diagnostic active as a validator.
- Separated reflection drift, known null state, logging failure, and real reset exceptions so each
  follows an explicit failure path.

## 0.8.20 to 0.8.25

- Added a third dialogue inspection guard for `HasNextUnselectedAnswers`.
- Added keyed trap and pause diagnostics with per-pause budgets and per-tick invocation ordinals.
- Prevented the client-only augmentation screen bark from writing hashed played-banter state.
- Extended preview-copy RNG isolation through item copying and UUID creation.
- Added explicit errors for failed disposal of non-stateful RNG contexts.

## 0.8.18 to 0.8.19

- Added a log-only diagnostic for combat-exit weather selection.
- Recorded both weather controllers, target inclemency gates, veil state, profile override state,
  current effect, and pre/post Weather stream fingerprints.

## 0.8.16 to 0.8.17

- Guarded action-bar role and room callbacks against unitless player slots.
- Removed the instantaneous multiplayer gate from teardown callbacks because player count has
  already changed when a 2-to-1 departure is reported.

## 0.8.15

- Removed the camera-frustum substitute from AI turn fast-forward. Multiplayer AI turns now stay at
  1x because frustum tests depend on local renderer bounds.
- Removed a global deterministic dialogue-cue replacement that changed real narrative selection.
- Changed finally-dead corpse reveal state to a synchronized policy.

## 0.8.11 to 0.8.14

- Routed idle-animation variety away from the hashed `Animation3` stream.
- Isolated Harmony initialization per patch class so one failed target does not disable the whole
  mod.
- Added the first action-bar guard for high-volume disconnect exception logging.

## 0.8.7 to 0.8.10

- Prevented dialogue answer-preview getters from advancing the hashed `DialogSystem` stream during
  UI refresh.
- Added transition-flap dialog policy based on live state attribution and accepted game-mode
  transitions. This policy was removed in 0.9.0.

## 0.8.0 to 0.8.6

- Audited client-local view state reaching simulation.
- Expanded fog-gate fixes to movement, awareness, ricochet, and line-of-sight mechanics.
- Replaced the multiplayer awake census with a single-write deterministic pass.
- Added deterministic range-query ordering.
- Removed local visibility and pause-bind writes from hashed game time.
- Replaced view-bone projectile geometry with entity-derived positions.

## 0.7.x

- Isolated UI preview units from hashed UUID creation, aura membership, fact attachment, and global
  rulebook subscriptions.
- Added Steam Networking Messages save transfer with Photon control and fallback.
- Added the out-of-tick hashed RNG leak detector.
- Added transition-window desync diagnostics and delayed warnings for confirmed transient flaps.
  Warning suppression was removed in 0.9.0; transition context remains diagnostic.

## 0.5.x to 0.6.x

- Added sequenced loading barriers.
- Added the first deterministic awake census and distance-based scene-loop sleep policy.
- Added the original fog-gate mechanics patch.

## 0.3.x to 0.4.x

- Added DesyncWatch episode, RNG, bucket, and entity diagnostics.
- Fixed render-loop weather draws reaching the hashed Weather stream.
- Fixed view-dependent projectile aim-bone draws that caused burst-fire desyncs.
