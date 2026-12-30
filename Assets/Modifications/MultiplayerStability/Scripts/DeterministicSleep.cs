// Deterministic awake census for multiplayer.
//
// Rogue Trader 1.7 adds a separate authored-bounds frustum, but sleeping still also reads local fog,
// corpse visibility, and fade-driven awake timers. Those inputs can differ between peers. The awake set
// affects death resolution, target counts, turn triggers, attacks of opportunity, and combat joins.
//
// In multiplayer, a replacing prefix computes one final verdict per unit:
//   - combat and combat-capable units use synchronized flags and party distance;
//   - ambient units that cannot join combat retain the vanilla camera/fog verdict;
//   - holds cover dying units, nearby cutscene actors and ships; branch precedence is below;
//   - finally-dead units receive the synchronized IsDeathRevealed=true policy.
// Verdicts are staged before mutation, then applied in entity-pool order. AwakeTimer values age once
// per synchronized simulation step. A replacing prefix avoids the repeated IsSleeping writes and
// View.UpdateViewActive calls caused by the earlier postfix implementation.
//
// Solo runs the original method. Multiplayer use requires exact version parity across peers.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Kingmaker;
using Kingmaker.AreaLogic.Cutscenes;
using Kingmaker.Controllers;
using Kingmaker.Controllers.Combat;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.Mechanics.Entities;
using Kingmaker.Networking;
using Kingmaker.View;

namespace MultiplayerStability
{
    [HarmonyPatch(typeof(SleepingUnitsController), nameof(SleepingUnitsController.Tick))]
    internal static class SleepingUnitsController_Tick_DeterministicSleep_Patch
    {
        private const float FarDistanceSq = 40f * 40f; // Combat-capable bystanders.
        // Performance policy for ambient loops, not an engine visibility threshold.
        private const float CutsceneHoldDistanceSq = 25f * 25f;

        private static readonly List<AbstractUnitEntity> s_awake = new List<AbstractUnitEntity>();
        private static readonly List<AbstractUnitEntity> s_pendingUnits = new List<AbstractUnitEntity>();
        private static readonly List<bool> s_pendingSleep = new List<bool>();
        private static bool s_loggedActive;
        private static bool s_loggedError;
        private static int s_censusTicks;

        // Both changing setters can call UpdateViewActive. A replacing prefix avoids the
        // second change from a postfix. The old Thassera census (96 awake vs 128) measured
        // a net difference, not the number of view activations or their cost.
        private static bool Prefix()
        {
            try
            {
                if (!MultiplayerCompatibility.SimulationFixesEnabled)
                    return true;                                 // solo/unresolved/mixed: vanilla Tick
                // Join checks can read the previous census before combat starts. Keep
                // join candidates on the distance policy even outside combat.
                bool combatMode = Game.Instance.Player.IsInCombat;
                int vanillaAwake = Game.Instance.State.AllAwakeUnits.Count;
                int heldCount = 0;
                float dt = Game.Instance.TimeController.DeltaTime;
                s_awake.Clear();
                s_pendingUnits.Clear();
                s_pendingSleep.Clear();
                foreach (var unit in Game.Instance.State.AllUnits)
                {
                    bool dying = unit.HitPointsLeft <= 0 && !unit.LifeState.IsFinallyDead;
                    // A hold affects sleep only. CutscenePlayerData.CheckIsAnyAnchorActive
                    // separately reads fog and uses its own distance threshold.
                    bool cutsceneHeld = InActiveCutscene(unit) && NearParty(unit, CutsceneHoldDistanceSq);
                    if (cutsceneHeld)
                        heldCount++;
                    // The ground radius is too short for separated ships.
                    bool held = dying || cutsceneHeld || (unit is StarshipEntity);
                    // In the ambient branch, a hold overrides the final vanilla verdict.
                    bool sleep = combatMode || IsCombatCapable(unit)
                        ? ShouldSleepDeterministic(unit, held)
                        : (VanillaShouldSleep(unit) && !held);
                    s_pendingUnits.Add(unit);
                    s_pendingSleep.Add(sleep);
                }
                // Match vanilla's corpse-then-sleep write order (both can refresh the view).
                for (int i = 0; i < s_pendingUnits.Count; i++)
                {
                    var unit = s_pendingUnits[i];
                    // 1.7 combines its new deterministic frustum with IsVisibleForPlayer here.
                    // The visibility term is still local. Preserve the shared always-revealed policy;
                    // corpse-heavy maps remain a performance test because views can stay active longer.
                    if (unit.LifeState.IsFinallyDead)
                        unit.LifeState.IsDeathRevealed = true;
                    bool sleep = s_pendingSleep[i];
                    unit.IsSleeping = sleep;
                    if (!sleep)
                        s_awake.Add(unit);
                }
                Game.Instance.State.SetNewAwakeUnits(s_awake);
                string censusMessage = null;
                if (++s_censusTicks >= 1200 || !s_loggedActive)
                {
                    s_censusTicks = 0;
                    s_loggedActive = true;
                    censusMessage = "[DetSleep] census: awake " + s_awake.Count
                        + " (prev-tick census " + vanillaAwake + "), cutsceneHeld " + heldCount
                        + ", combatMode=" + combatMode + ".";
                }
                // Read timers before decrementing. Unlike vanilla, we also age timers
                // on suppressed or camera-frozen units. Do this last to avoid double
                // decrement if a verdict throws and vanilla runs instead.
                for (int i = 0; i < s_pendingUnits.Count; i++)
                {
                    var unit = s_pendingUnits[i];
                    if (unit.AwakeTimer >= 0f)
                        unit.AwakeTimer -= dt;
                }
                if (censusMessage != null)
                    MultiplayerStabilityMain.LogNoThrow(censusMessage);
                return false;                                    // census applied -- skip vanilla's pass
            }
            catch (Exception e)
            {
                if (!s_loggedError)
                {
                    s_loggedError = true;
                    // Verdict failures precede our writes. Apply failures can leave partial state.
                    MultiplayerStabilityMain.LogNoThrow(
                        "[DetSleep][ERR] census rebuild failed, vanilla pass runs instead: " + e);
                }
                return true;                                     // fail-open: vanilla Tick executes
            }
        }

        // 1.7.2.2639 SleepingUnitsController.ShouldBeSleeping, with timer aging deferred.
        private static bool VanillaShouldSleep(AbstractUnitEntity unit)
        {
#pragma warning disable 612
            if (!unit.IsInGame || unit.Blueprint.IsFake || (unit.Suppressed && !unit.IsInCombat))
#pragma warning restore 612
                return true;
            if (!unit.Sleepless && unit.FreezeOutsideCamera && !unit.IsInCombat
                && CutsceneControlledUnit.IsFreezingAllowed(unit) && !unit.IsInCameraFrustumDeterministic)
                return true;
            if (unit.AwakeTimer >= 0f)
                return false;                    // read-only: aging happens in the apply pass
            return !unit.Sleepless && CutsceneControlledUnit.IsSleepingAllowed(unit)
                && ((unit.IsExtra && !unit.IsDead && (unit.IsInFogOfWar || !unit.IsInCameraFrustumDeterministic))
                    || (unit.IsInFogOfWar && !unit.IsInCombat && unit.Commands.Empty));
        }

        private static bool ShouldSleepDeterministic(AbstractUnitEntity unit, bool held)
        {
            // Non-game and fake units take precedence over holds in this branch.
#pragma warning disable 612
            if (!unit.IsInGame || unit.Blueprint.IsFake)
#pragma warning restore 612
                return true;
            if (held || unit.IsInCombat)
                return false;
            if (unit.Suppressed)
                return true;
            // For remaining units suppression precedes Sleepless, as in vanilla.
            if (unit.Sleepless)
                return false;
            if (unit.AwakeTimer >= 0f)
                return false;
            // No command-queue exemption: far scripted approaches may pause mid-walk.
            return !NearParty(unit, FarDistanceSq);
        }

        // Inspect the active entry, not the local pause flag.
        private static bool InActiveCutscene(AbstractUnitEntity unit)
        {
            var controlled = unit.CutsceneControlledUnit;
            return controlled != null && controlled.GetCurrentlyActive() != null;
        }

        private static bool NearParty(AbstractUnitEntity unit, float sqDistance)
        {
            var party = Game.Instance.Player.PartyAndPets;
            for (int i = 0; i < party.Count; i++)
            {
                if ((unit.Position - party[i].Position).sqrMagnitude <= sqDistance)
                    return true;
            }
            return false;
        }

        // "Could this unit enter combat?" This uses the engine's current public join predicate so the
        // deterministic census covers the same candidate set on game build 1.7.2.2639, including its
        // remote-companion exclusion. Re-audit the predicate and its inputs after an engine update.
        private static bool IsCombatCapable(AbstractUnitEntity unit)
        {
            var baseUnit = unit as BaseUnitEntity;
            return baseUnit != null && UnitCombatJoinController.CanJoinCombat(baseUnit);
        }
    }

    // EntityFader.Visible can call Wake during a fade. Restore the timer around the
    // entire setter, including nested writes. A setter call does not prove Wake ran.
    [HarmonyPatch(typeof(EntityFader), nameof(EntityFader.Visible), MethodType.Setter)]
    internal static class EntityFader_Visible_NoSimWake_Patch
    {
        private static bool s_loggedActive;

        private static void Prefix(EntityFader __instance, out float? __state)
        {
            __state = null;
            try
            {
                if (!MultiplayerCompatibility.SimulationFixesEnabled)
                    return;
                var view = __instance.Entity as UnitEntityView;
                var data = view != null ? view.EntityData : null;
                if (data != null)
                {
                    __state = data.AwakeTimer;
                    if (!s_loggedActive)
                    {
                        MultiplayerStabilityMain.LogNoThrow(
                            "[DetSleep] FaderWakeCancel active; monitoring the fade setter.");
                        s_loggedActive = true;
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static Exception Finalizer(
            EntityFader __instance,
            float? __state,
            Exception __exception)
        {
            if (__state == null)
                return __exception;
            try
            {
                var view = __instance.Entity as UnitEntityView;
                var data = view != null ? view.EntityData : null;
                if (data != null)
                    data.AwakeTimer = __state.Value;
            }
            catch (Exception)
            {
            }
            return __exception;
        }
    }
}
