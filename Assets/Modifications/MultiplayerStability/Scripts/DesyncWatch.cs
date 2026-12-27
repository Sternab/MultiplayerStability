// Desync diagnostics. In the release build, the potential-desync handler list is empty, mismatches
// shorter than two seconds are silent, and the warning dialog fires once per session through the
// WasDesync latch. This component adds attribution without initiating a resync:
//   1. injects a logging IDesyncHandler into both handler lists of the live detection strategy;
//   2. records (tick, localHash) each tick and, on mismatch, logs every peer's reported hash plus a
//      clearly-labelled tick%5 bucket heuristic. SynchronizedData carries no sender tick, and a 32-bit
//      hash may match several local ticks, so this attribution never drives player-facing policy;
//   3. traces which serializable RNG streams advanced each sim tick, so randomState desyncs identify the
//      affected stream (e.g. Weather advancing per frame);
//   4. re-arms the once-per-session latch only after 100 consecutive checks with comparable peer hashes
//      and no vanilla mismatch callback, so later desyncs notify without repeating one unresolved fork;
//   5. marks transition-adjacent reports in the log. The vanilla UIDesyncHandler always remains active;
//   6. labels Owlcat's opt-in remote desync metadata with the mod version and compatibility state;
//   7. records observed main-thread RNG counts, sampled callers and semantic fact attachments;
//   8. freezes bounded histories and standalone state fingerprints at the first mismatch.
//      Serious reports extend the incident and add component detail. No new telemetry.
using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Kingmaker;
using Kingmaker.Controllers.Net;
using Kingmaker.Blueprints.Facts;
using Kingmaker.Blueprints;
using Kingmaker.UI.Models.UnitSettings;
using Kingmaker.EntitySystem;
using Kingmaker.EntitySystem.Entities.Base;
using Kingmaker.EntitySystem.Persistence;
using Kingmaker.GameModes;
using Kingmaker.Mechanics.Entities;
using Kingmaker.Networking;
using Kingmaker.Networking.Desync;
using Kingmaker.Networking.Hash;
using Kingmaker.Utility.Random;
using Kingmaker.Utility.StatefulRandom;
using StateHasher.Core;
using StateHasher.Core.Hashers;
using UnityEngine;

namespace MultiplayerStability
{
    internal static class DesyncWatch
    {
        private static readonly string[] BucketNames =
            { "player", "sceneEntities", "areaPersistent", "randomState", "syncData+signals" };

        private const int HashRingSize = 128;
        private static readonly int[] s_hashRingTick = new int[HashRingSize];
        private static readonly int[] s_hashRingHash = new int[HashRingSize];
        private static int s_hashRingCount;

        // Separate budgets: a busy buff tick cannot evict the stream history.
        private static readonly IncidentHistory Streams = new IncidentHistory(4096);
        private static readonly IncidentHistory Events = new IncidentHistory(8192);
        private static RandState[] s_prevStates;
        private static int s_lastObservedTick = int.MinValue;
        private static int s_historyStart = int.MinValue;
        private static IncidentReport s_first;
        private static string s_file;

        private static BaseDesyncDetectionStrategy s_strategy;
        private static BaseDesyncDetectionStrategy s_wiredStrategy;
        private static DateTime s_nextWireAttemptUtc;
        private static bool s_hadDesync;
        private static bool s_rearmReflectionErrorLogged;
        private const int RecoveryMatchingChecks = 100;
        private static bool s_mismatchObservedThisCheck;
        private static bool s_comparableHashesThisCheck;
        private static int s_consecutiveMatchingChecks;
        // Plain negative sentinel: MinValue sentinels overflowed the rate-limit subtraction TWICE (at int
        // width in 0.4.x and again at long width after a refactor), silencing every mismatch log.
        private static long s_lastMismatchLogTick = -1000000;

        // Transition proximity is diagnostic context only. It must not suppress a dialog: RuleSystem lives
        // in randomState, and SynchronizedData does not identify the sender tick needed to attribute a
        // reported 32-bit hash safely.
        private const int TransitionGraceTicks = 100;   // ~5s: "during or just-after" loading/cutscene/fade
        private static long s_lastTransitionTick = -1000000;

        internal static void Wire()
        {
            if (s_strategy == null && DateTime.UtcNow < s_nextWireAttemptUtc)
                return;
            try
            {
                var sync = PhotonManager.Sync;
                var live = AccessTools.Field(typeof(SyncNetManager), "m_DesyncDetectionStrategy")
                    ?.GetValue(sync) as BaseDesyncDetectionStrategy;
                if (live == null)
                {
                    s_strategy = null;
                    s_nextWireAttemptUtc = DateTime.UtcNow.AddSeconds(5);
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DesyncWatch][WARN] detection strategy unavailable; retrying in five seconds.");
                    return;
                }
                s_strategy = live;
                if (ReferenceEquals(live, s_wiredStrategy))
                    return;

                InjectHandler(live, "m_PotentialDesyncHandler", "potential");
                InjectHandler(live, "m_SeriousDesyncHandler", "serious");
                s_wiredStrategy = live;
                s_nextWireAttemptUtc = DateTime.MinValue;
                MultiplayerStabilityMain.LogNoThrow(
                    "[DesyncWatch] Logging handlers injected into " + live.GetType().Name + ".");
            }
            catch (Exception e)
            {
                s_strategy = null;
                s_nextWireAttemptUtc = DateTime.UtcNow.AddSeconds(5);
                MultiplayerStabilityMain.LogNoThrow(
                    "[DesyncWatch][ERR] wire failed; retrying in five seconds: " + e);
            }
        }

        private static void InjectHandler(
            BaseDesyncDetectionStrategy strategy,
            string fieldName,
            string kind)
        {
            var field = AccessTools.Field(strategy.GetType(), fieldName);
            if (field == null)
                throw new MissingFieldException(strategy.GetType().FullName, fieldName);

            var existing = field.GetValue(strategy) as IDesyncHandler;
            var ours = new LoggingDesyncHandler(kind);
            // The vanilla handlers are CompositeDesyncHandlers over a mutable list -- append when possible,
            // otherwise wrap whatever is there in a new composite.
            var collectors = (existing is CompositeDesyncHandler)
                ? AccessTools.Field(typeof(CompositeDesyncHandler), "m_Collectors")
                    ?.GetValue(existing) as List<IDesyncHandler>
                : null;
            if (collectors != null)
            {
                for (int i = 0; i < collectors.Count; i++)
                {
                    if (collectors[i] is LoggingDesyncHandler logging && logging.m_Kind == kind)
                        return;
                }
                collectors.Add(ours);
                return;
            }
            if (existing is LoggingDesyncHandler direct && direct.m_Kind == kind)
                return;

            var list = new List<IDesyncHandler>();
            if (existing != null)
                list.Add(existing);
            list.Add(ours);
            field.SetValue(strategy, new CompositeDesyncHandler(list));
        }

        // These independent roots localize a difference. They do not reconstruct
        // the game's aggregate hash. Never resolve or create a missing part.
        private static void CaptureScene(SceneEntitiesState scene, string root, IncidentSnapshot snapshot)
        {
            try
            {
                if (scene?.AllEntityData == null)
                {
                    snapshot.Errors.Add(root + ": unavailable");
                    return;
                }
                CaptureEntities(scene, root, snapshot);
            }
            catch (Exception ex)
            {
                snapshot.Errors.Add(root + ": " + ex.GetType().Name);
            }
        }

        private static void CaptureEntities(SceneEntitiesState scene, string root, IncidentSnapshot snapshot)
        {
            // Reserve a separate budget for each root. Preserve native list order in the report.
            const int entityLimit = 1024;
            int componentLimit = snapshot.Components.Count + 2048;
            var entities = scene.AllEntityData;
            int count = Math.Min(entityLimit, entities.Count);
            if (count < entities.Count)
                snapshot.Truncated = true;
            snapshot.Scenes.Add(root + "/scene = " + scene.SceneName);
            snapshot.Scenes.Add(root + "/hasData = " + scene.HasEntityData);
            snapshot.Scenes.Add(root + "/recorded = " + count + "/" + entities.Count);
            for (int index = 0; index < count; index++)
            {
                var entity = entities[index];
                if (entity == null)
                {
                    snapshot.Entities.Add(root + "/<null> = null");
                    continue;
                }
                string id = root + "/" + entity.GetType().Name + "#" + (entity.UniqueId ?? "?");
                AddHash(snapshot.Entities, id, entity);
                if (snapshot.Stage != "serious")
                    continue;
                try
                {
                    foreach (var part in entity.Parts.GetAll<EntityPart>())
                    {
                        if (snapshot.Components.Count >= componentLimit) { snapshot.Truncated = true; break; }
                        if (!(part is PartUnitUISettings))
                            AddHash(snapshot.Components, id + "/part/" + part.GetType().Name, part);
                    }
                    foreach (var fact in entity.Facts.List)
                    {
                        if (snapshot.Components.Count >= componentLimit) { snapshot.Truncated = true; break; }
                        if (fact?.Blueprint != null && fact.Blueprint.IsGameState())
                            AddHash(snapshot.Components, id + "/fact/" + fact.Blueprint.name
                                + "#" + fact.UniqueId, fact);
                    }
                }
                catch (Exception ex)
                {
                    snapshot.Truncated = true;
                    if (snapshot.Errors.Count < 8)
                        snapshot.Errors.Add(id + ": " + ex.GetType().Name);
                }
            }
        }

        // Hash selected class-valued roots from Player.GetHash128. A paired
        // diff can therefore narrow a player-bucket fork to dialogue, etudes, inventory, weather, timers,
        // entity parts, or another major subsystem. Inline scalar and collection fields are deliberately
        // not decomposed here, and these standalone hashes do not concatenate into the aggregate Player
        // hash.
        private static void CapturePlayer(HashableState data, IncidentSnapshot snapshot)
        {
            try
            {
                Player player = data.player;
                if (player == null)
                    return;

                var lines = snapshot.Player;
                AddHash(lines, "Achievements", player.Achievements);
                AddHash(lines, "ProcessionalMapState", player.ProcessionalMapState);
                AddHash(lines, "AiCollectedDataStorage", player.AiCollectedDataStorage);
                AddHash(lines, "AugmentationsWindowBlocked", player.AugmentationsWindowBlocked);
                AddHash(lines, "CannotAccessContracts", player.CannotAccessContracts);
                AddHash(lines, "CargoState", player.CargoState);
                AddHash(lines, "CharacterInfoWindowBlocked", player.CharacterInfoWindowBlocked);
                AddHash(lines, "ColoniesState", player.ColoniesState);
                AddHash(lines, "CombatRandomEncounterState", player.CombatRandomEncounterState);
                AddHash(lines, "Combativity", player.Combativity);
                AddHash(lines, "CompanionStories", player.CompanionStories);
                AddHash(lines, "Dialog", player.Dialog);
                AddHash(lines, "EtudesSystem", player.EtudesSystem);
                AddHash(lines, "Facts", player.Facts);
                AddHash(lines, "GlobalMapRandomGenerationState", player.GlobalMapRandomGenerationState);
                AddHash(lines, "InventoryWindowBlocked", player.InventoryWindowBlocked);
                AddHash(lines, "MinDifficultyController", player.MinDifficultyController);
                AddHash(lines, "PSNObjects", player.PSNObjects);
                AddHash(lines, "Parts", player.Parts);
                AddHash(lines, "PlayerShip", player.PlayerShip);
                AddHash(lines, "ProfitFactor", player.ProfitFactor);
                AddHash(lines, "QuestBook", player.QuestBook);
                AddHash(lines, "Scrap", player.Scrap);
                AddHash(lines, "ServiceWindowsBlocked", player.ServiceWindowsBlocked);
                AddHash(lines, "SharedStash", player.SharedStash);
                AddHash(lines, "SharedVendorTables", player.SharedVendorTables);
                AddHash(lines, "StarSystemsState", player.StarSystemsState);
                AddHash(lines, "Timers", player.Timers);
                AddHash(lines, "TraumasModification", player.TraumasModification);
                AddHash(lines, "UISettings", player.UISettings);
                AddHash(lines, "UnlockableFlags", player.UnlockableFlags);
                AddHash(lines, "VendorsData", player.VendorsData);
                AddHash(lines, "WarpTravelState", player.WarpTravelState);
                AddHash(lines, "Weather", player.Weather);
                AddHash(lines, "Wind", player.Wind);
            }
            catch (Exception ex)
            {
                snapshot.Errors.Add("player: " + ex.GetType().Name);
            }
            finally { RecursiveReferences.Reset(); }
        }

        private static void AddHash<T>(List<string> lines, string name, T value)
            where T : class, IHashable
        {
            try
            {
                RecursiveReferences.Reset();
                lines.Add(name + " = " + ClassHasher<T>.GetHash128(value));
            }
            catch (Exception ex)
            {
                lines.Add(name + " = <ERR " + ex.GetType().Name + ">");
            }
            finally
            {
                RecursiveReferences.Reset();
            }
        }

        private sealed class LoggingDesyncHandler : IDesyncHandler
        {
            internal readonly string m_Kind;
            public LoggingDesyncHandler(string kind) { m_Kind = kind; }

            public void RaiseDesync(HashableState data, DesyncMeta meta)
            {
                try
                {
                    bool transitionAdjacent = InTransitionWindow();
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DesyncWatch] ===== " + m_Kind.ToUpper() + " DESYNC detected @tick "
                        + meta.Tick + " players=" + meta.PlayersCount
                        + " transitionAdjacent=" + transitionAdjacent + " =====");
                    Capture(data, meta, m_Kind, transitionAdjacent);
                }
                catch (Exception e)
                {
                    MultiplayerStabilityMain.LogNoThrow("[DesyncWatch][ERR] handler: " + e);
                }
            }
        }

        private static void Capture(HashableState data, DesyncMeta meta, string stage, bool transition)
        {
            string room = IncidentReport.RoomTag(meta.RoomId ?? string.Empty);
            int actor = PhotonManager.Instance.LocalClientId;
            bool extend = stage == "serious" && s_first != null && s_first.Room == room
                && s_first.Actor == actor && meta.Tick >= s_first.First.Tick;
            int from = Math.Max(s_historyStart + 1, meta.Tick - IncidentReport.HistoryTicks + 1);
            var snapshot = new IncidentSnapshot
            {
                Stage = stage, Tick = meta.Tick, Transition = transition,
                Compatibility = MultiplayerCompatibility.State.ToString(),
                Events = Events.Capture(from, extend), Streams = Streams.Capture(from, extend)
            };
            try
            {
                snapshot.Area = Game.Instance.CurrentlyLoadedArea?.AssetGuid;
                foreach (var peer in Game.Instance.SynchronizedDataController.SynchronizedData.Players)
                    foreach (var command in peer.Commands)
                        if (!command.IsEmpty)
                            snapshot.PeerHashes.Add(peer.Player.Index + ":" + command.stateHash.ToString("X8"));
            }
            catch (Exception ex) { snapshot.Errors.Add("context: " + ex.GetType().Name); }
            CapturePlayer(data, snapshot);
            CaptureScene(data.sceneEntitiesState, "crossScene", snapshot);
            CaptureScene(data.areaPersistentState?.MainState, "areaMain", snapshot);

            var report = new IncidentReport
            {
                Engine = EngineBuildGuard.SupportedVersion, Version = Installation.Version,
                Module = typeof(DesyncWatch).Module.ModuleVersionId.ToString(),
                Room = room, Actor = actor, Players = meta.PlayersCount,
                First = extend ? s_first.First : snapshot, Serious = extend ? snapshot : null
            };
            if (!extend)
                s_file = IncidentWriter.NewName(meta.Tick);
            s_first = stage == "potential" ? report : null;
            string directory = System.IO.Path.Combine(Application.persistentDataPath, "MultiplayerStability", "Reports");
            bool queued = IncidentWriter.Enqueue(directory, s_file, report);
            MultiplayerStabilityMain.LogNoThrow("[DesyncWatch] " + (queued ? "Queued " : "[ERR] Writer busy; skipped ")
                + s_file + " stage=" + stage + " actor=" + actor + " firstTick=" + report.First.Tick
                + " entities=" + snapshot.Entities.Count + " components=" + snapshot.Components.Count
                + " truncated=" + snapshot.Truncated + " errors=" + snapshot.Errors.Count);
        }

        internal static void ResetTrace()
        {
            s_hashRingCount = 0;
            Streams.Reset();
            Events.Reset();
            s_historyStart = int.MinValue;
            s_first = null;
            s_file = null;
            s_prevStates = null;
            s_lastObservedTick = int.MinValue;
            s_lastMismatchLogTick = -1000000;
            s_lastTransitionTick = -1000000;
        }

        internal static void ResetRuntimeState(string reason)
        {
            ResetTrace();
            s_hadDesync = false;
            s_rearmReflectionErrorLogged = false;
            s_mismatchObservedThisCheck = false;
            s_comparableHashesThisCheck = false;
            s_consecutiveMatchingChecks = 0;
            // The game can replace the strategy object across network sessions. Force the next simulation
            // tick to resolve the live object; InjectHandler is idempotent if the instance was retained.
            s_strategy = null;
            MultiplayerStabilityMain.LogNoThrow(
                "[DesyncWatch] Runtime history reset (" + reason + ").");
        }

        // Once per simulation tick (prefix on SyncStateCheckerController's tick, main thread), just before
        // vanilla computes the tick hash: record which serializable RNG streams moved since last tick.
        internal static void OnSimTick()
        {
            try
            {
                if (!NetworkingManager.IsMultiplayer)
                    return;
                if (s_strategy == null)
                    Wire();
                int tick = Game.Instance.RealTimeController.CurrentNetworkTick;
                if (s_lastObservedTick != int.MinValue && tick < s_lastObservedTick)
                    ResetRuntimeState("network tick regression " + s_lastObservedTick + " -> " + tick);
                s_lastObservedTick = tick;
                if (s_historyStart == int.MinValue)
                    s_historyStart = tick; // First observed tick can be incomplete.
                string writeError = IncidentWriter.TakeError();
                if (writeError != null)
                    MultiplayerStabilityMain.LogNoThrow("[DesyncWatch][ERR] Local report write: " + writeError);
                var streams = PFStatefulRandom.Serializable;
                if (s_prevStates == null || s_prevStates.Length != streams.Length)
                {
                    s_prevStates = new RandState[streams.Length];
                    for (int i = 0; i < streams.Length; i++)
                        s_prevStates[i] = streams[i].State;
                }
                else
                {
                    for (int i = 0; i < streams.Length; i++)
                    {
                        var cur = streams[i].State;
                        var prev = s_prevStates[i];
                        if (cur.x == prev.x && cur.y == prev.y && cur.z == prev.z && cur.w == prev.w)
                            continue;
                        Streams.Record(tick, "rng", streams[i].Name,
                            cur.x.ToString("X8") + "/" + cur.y.ToString("X8") + "/"
                            + cur.z.ToString("X8") + "/" + cur.w.ToString("X8"));
                        s_prevStates[i] = cur;
                    }
                }

                if (IsTransitionActive())
                    s_lastTransitionTick = tick;
            }
            catch (Exception)
            {
            }
        }

        // True while a loading/fade screen is up or a cutscene mode is active -- the contexts where
        // frame-timing RNG flaps happen. LoadingProcess covers loading + fade; CurrentMode covers scripted
        // cutscene sequences (which advance the Cutscene/CutsceneAttack streams from view timing).
        private static bool IsTransitionActive()
        {
            try
            {
                var lp = LoadingProcess.Instance;
                if (lp != null && (lp.IsLoadingInProcess || lp.IsLoadingScreenActive))
                    return true;
                var mode = Game.Instance.CurrentMode;
                return mode == GameModeType.Cutscene || mode == GameModeType.CutsceneGlobalMap;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // In or just-after a transition (grace window absorbs the settle-out after an area load completes).
        private static bool InTransitionWindow()
        {
            try
            {
                long now = Game.Instance.RealTimeController.CurrentNetworkTick;
                return now - s_lastTransitionTick <= TransitionGraceTicks;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // Record the local tick used by split hashing. A matching 32-bit hash
        // suggests a bucket; it does not identify the sender's tick.
        internal static void RecordLocalHash(int hash)
        {
            if (!MultiplayerStabilityMain.OnGameThread) return;
            try
            {
                int slot = s_hashRingCount++ % HashRingSize;
                s_hashRingTick[slot] = Game.Instance.RealTimeController.CurrentNetworkTick;
                s_hashRingHash[slot] = hash;
                int tick = s_hashRingTick[slot];
                if (NetworkingManager.IsMultiplayer)
                    Events.Record(tick, "localHash", BucketNames[(tick % 5 + 5) % 5], hash.ToString("X8"));
            }
            catch (Exception)
            {
            }
        }

        // Prefix/postfix on SyncStateCheckerController.CheckHash. Comparable hashes are sampled before
        // vanilla's comparison; HandleActorsState marks the exact calls where vanilla found a mismatch.
        internal static void BeforeCheckHash()
        {
            try
            {
                s_mismatchObservedThisCheck = false;
                s_comparableHashesThisCheck = HaveComparablePeerHashes();
            }
            catch (Exception)
            {
                s_mismatchObservedThisCheck = false;
                s_comparableHashesThisCheck = false;
            }
        }

        internal static void AfterCheckHash()
        {
            try
            {
                ReArmOnSustainedMatch();
            }
            catch (Exception)
            {
            }
            finally
            {
                s_mismatchObservedThisCheck = false;
                s_comparableHashesThisCheck = false;
            }
        }

        // HandleActorsState has one caller in this game build: CheckHash's confirmed mismatch branch.
        // Mark it in a prefix so a failure inside downstream reporting cannot be mistaken for recovery.
        internal static void OnMismatchObserved()
        {
            s_mismatchObservedThisCheck = true;
            s_consecutiveMatchingChecks = 0;
        }

        // Report observed mismatches after the native handler returns.
        internal static void OnMismatchReported()
        {
            try
            {
                int tick = Game.Instance.RealTimeController.CurrentNetworkTick;
                // long arithmetic: with the int.MinValue sentinel, int subtraction overflows negative and
                // silently swallowed every mismatch log in the first two field captures.
                if ((long)tick - s_lastMismatchLogTick < 20)   // one line per second while diverged
                    return;
                s_lastMismatchLogTick = tick;

                var players = Game.Instance.SynchronizedDataController.SynchronizedData.Players;
                var sb = new StringBuilder("[DesyncWatch] hash mismatch @tick ").Append(tick).Append(": ");
                foreach (var pc in players)
                {
                    int hash = 0;
                    bool have = false;
                    foreach (var sd in pc.Commands)
                    {
                        if (!sd.IsEmpty) { hash = sd.stateHash; have = true; }
                    }
                    if (have)
                        sb.Append('P').Append(pc.Player.Index).Append('=').Append(hash.ToString("X8")).Append(' ');
                }
                sb.Append("-> ").Append(InferBucket(players));
                sb.Append(" transitionAdjacent=").Append(InTransitionWindow());
                MultiplayerStabilityMain.LogNoThrow(sb.ToString());
            }
            catch (Exception)
            {
            }
        }

        private static string InferBucket(List<PlayerCommands<SynchronizedData>> players)
        {
            var reportedHashes = new HashSet<int>();
            foreach (var pc in players)
            {
                foreach (var sd in pc.Commands)
                {
                    if (!sd.IsEmpty)
                        reportedHashes.Add(sd.stateHash);
                }
            }

            int n = Math.Min(s_hashRingCount, HashRingSize);
            int first = Math.Max(0, s_hashRingCount - n);
            int? bucket = null;
            int matches = 0;
            for (int i = first; i < s_hashRingCount; i++)
            {
                int slot = i % HashRingSize;
                if (!reportedHashes.Contains(s_hashRingHash[slot]))
                    continue;

                int candidate = ((s_hashRingTick[slot] % BucketNames.Length) + BucketNames.Length)
                    % BucketNames.Length;
                matches++;
                if (!bucket.HasValue)
                    bucket = candidate;
                else if (bucket.Value != candidate)
                {
                    return "bucket=? (ambiguous hash-only heuristic; " + matches
                        + "+ local matches span multiple buckets)";
                }
            }

            if (!bucket.HasValue)
            {
                return "bucket=? (no local hash match)";
            }

            string bucketName = BucketNames[bucket.Value];
            return "bucket~=" + bucketName + " (hash-only heuristic; " + matches
                + " local match" + (matches == 1 ? "" : "es") + ", sender tick unavailable)";
        }

        private static bool HaveComparablePeerHashes()
        {
            var players = Game.Instance.SynchronizedDataController.SynchronizedData.Players;
            int playerCount = 0;
            foreach (var pc in players)
            {
                playerCount++;
                bool haveHash = false;
                foreach (var sd in pc.Commands)
                {
                    if (!sd.IsEmpty)
                    {
                        haveHash = true;
                        break;
                    }
                }

                if (!haveHash)
                    return false;
            }

            return playerCount >= 2;
        }

        // Vanilla's HasDesync is a report-window predicate, not a recovery signal. ReportState starts a
        // fresh potential window when two mismatch reports are 42 ticks apart, making HasDesync false
        // for that call even though the peers remain forked. The v0.9.1 capture hit that exact cadence,
        // and the old edge check re-armed the dialog three times for one incident.
        //
        // Re-arming (not proof of full recovery) requires 100 consecutive checks where every synchronized player
        // supplied a hash and vanilla did not call its sole mismatch handler. Missing/incomplete hash
        // samples break the streak rather than counting as agreement.
        private static void ReArmOnSustainedMatch()
        {
            var strat = s_strategy;
            if (strat == null)
                return;

            if (s_mismatchObservedThisCheck)
            {
                s_consecutiveMatchingChecks = 0;
                if (strat.HasDesync || strat.WasDesync)
                    s_hadDesync = true;
                return;
            }

            if (strat.WasDesync)
                s_hadDesync = true;

            if (!s_hadDesync || !strat.WasDesync)
            {
                s_consecutiveMatchingChecks = 0;
                return;
            }

            if (!s_comparableHashesThisCheck)
            {
                s_consecutiveMatchingChecks = 0;
                return;
            }

            if (++s_consecutiveMatchingChecks < RecoveryMatchingChecks)
                return;

            var setter = AccessTools.PropertySetter(
                typeof(BaseDesyncDetectionStrategy), "WasDesync");
            var firstField = AccessTools.Field(strat.GetType(), "m_DesyncTickFirst");
            var lastField = AccessTools.Field(strat.GetType(), "m_DesyncTickLast");
            if (setter == null || firstField == null || lastField == null)
            {
                if (!s_rearmReflectionErrorLogged)
                {
                    s_rearmReflectionErrorLogged = true;
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DesyncWatch][ERR] recovery latch members not found; later "
                        + "desync notifications may remain latched.");
                }
                s_consecutiveMatchingChecks = 0;
                return;
            }

            try
            {
                setter.Invoke(strat, new object[] { false });
                firstField.SetValue(strat, -32768);
                lastField.SetValue(strat, -32768);
            }
            catch (Exception e)
            {
                if (!s_rearmReflectionErrorLogged)
                {
                    s_rearmReflectionErrorLogged = true;
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DesyncWatch][ERR] recovery latch reset failed; later desync "
                        + "notifications may remain latched: " + e.Message);
                }
                s_consecutiveMatchingChecks = 0;
                return;
            }

            s_hadDesync = false;
            s_consecutiveMatchingChecks = 0;
            MultiplayerStabilityMain.LogNoThrow(
                "[DesyncWatch] Desync episode recovered (100 consecutive comparable "
                + "hash checks matched); notifications re-armed.");
        }

        internal static void RecordEvent(string kind, string key, string value = "")
        {
            if (!MultiplayerStabilityMain.OnGameThread) return;
            try
            {
                if (NetworkingManager.IsMultiplayer)
                    Events.Record(Game.Instance.RealTimeController.CurrentNetworkTick, kind, key, value);
            }
            catch (Exception) { }
        }
    }

    [HarmonyPatch]
    internal static class SyncStateCheckerController_Tick_RngTrace_Patch
    {
        private static System.Reflection.MethodBase TargetMethod()
            => AccessTools.Method(typeof(SyncStateCheckerController), "Kingmaker.Controllers.Interfaces.IControllerTick.Tick");
        private static void Prefix() => DesyncWatch.OnSimTick();
    }

    [HarmonyPatch]
    internal static class SyncStateCheckerController_CheckHash_Attribution_Patch
    {
        private static System.Reflection.MethodBase TargetMethod()
            => AccessTools.Method(typeof(SyncStateCheckerController), "CheckHash");
        private static void Prefix() => DesyncWatch.BeforeCheckHash();
        private static void Postfix() => DesyncWatch.AfterCheckHash();
    }

    // Semantic supplement for GlobalUuid attribution: name each freshly attached fact by blueprint and
    // owner. Raw non-fact callers are sampled by LeakDetector at Rand.Get.
    [HarmonyPatch(typeof(EntityFact), nameof(EntityFact.Attach))]
    internal static class EntityFact_Attach_UuidTrace_Patch
    {
        private static void Prefix(EntityFact __instance, out bool __state)
        {
            __state = false;
            try
            {
                // An empty ID identifies a candidate creation. Preview RNG can be diverted.
                __state = MultiplayerStabilityMain.OnGameThread && NetworkingManager.IsMultiplayer
                    && __instance != null
                    && string.IsNullOrEmpty(__instance.UniqueId);
            }
            catch (Exception)
            {
                // Diagnostic only: never make EntityFact.Attach fail.
            }
        }

        private static void Postfix(EntityFact __instance, bool __state)
        {
            if (!__state)
                return;
            try
            {
                var bp = __instance.Blueprint;
                var owner = __instance.Owner;
                // Distinguish preview owners from live entities with the same blueprint.
                string who;
                var ownerUnit = owner as AbstractUnitEntity;
                if (ownerUnit != null)
                    who = "@" + (ownerUnit.Blueprint != null ? ownerUnit.Blueprint.name : "?")
                        + "#" + (ownerUnit.UniqueId ?? "?")
                        + (ownerUnit.IsPreviewUnit ? "[PREVIEW]" : "");
                else
                {
                    var ownerEntity = owner as Entity;
                    who = ownerEntity != null
                        ? "@" + ownerEntity.GetType().Name + "#" + (ownerEntity.UniqueId ?? "?")
                        : owner != null ? "@" + owner.GetType().Name : "";
                }
                DesyncWatch.RecordEvent("fact", (bp != null ? bp.name : "?") + who);
            }
            catch (Exception)
            {
            }
        }
    }

    [HarmonyPatch(typeof(HashCalculator), nameof(HashCalculator.GetStateHashByNewMethod))]
    internal static class HashCalculator_GetStateHashByNewMethod_Ring_Patch
    {
        private static void Postfix(int __result) => DesyncWatch.RecordLocalHash(__result);
    }

    [HarmonyPatch(typeof(SyncNetManager), nameof(SyncNetManager.HandleActorsState))]
    internal static class SyncNetManager_HandleActorsState_Attribution_Patch
    {
        private static void Prefix() => DesyncWatch.OnMismatchObserved();
        private static void Postfix() => DesyncWatch.OnMismatchReported();
    }

    [HarmonyPatch(typeof(ModsNetManager), nameof(ModsNetManager.OnLeave))]
    internal static class ModsNetManager_OnLeave_DesyncWatchReset_Patch
    {
        private static void Postfix() => DesyncWatch.ResetRuntimeState("room leave");
    }

    // Keep Owlcat's opt-in desync upload active. Adding explicit mod metadata is more useful than
    // suppressing upstream reports and prevents a modded capture from looking like an unmodified session.
    [HarmonyPatch(typeof(ReleasePropsCollector), nameof(ReleasePropsCollector.Collect))]
    internal static class ReleasePropsCollector_MultiplayerStabilityTag_Patch
    {
        private static void Postfix(Dictionary<string, string> __result)
        {
            try
            {
                if (__result == null)
                    return;
                __result["mod_multiplayer_stability_version"] =
                    MultiplayerStabilityMain.Modification?.Manifest?.Version ?? "<unknown>";
                __result["mod_multiplayer_stability_compatibility"] =
                    MultiplayerCompatibility.State.ToString();
            }
            catch (Exception)
            {
                // Telemetry metadata is diagnostic only.
            }
        }
    }
}
