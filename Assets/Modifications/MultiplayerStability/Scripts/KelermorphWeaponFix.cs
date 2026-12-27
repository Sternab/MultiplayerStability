using System;
using HarmonyLib;
using Kingmaker.AI;
using Kingmaker.Blueprints.Root;
using Kingmaker.EntitySystem.Entities;
using Kingmaker.PubSubSystem;
using Kingmaker.UnitLogic.FactLogic;

namespace MultiplayerStability
{
    // Issue #3, second incident: the host fired all three pistols, while both clients
    // stopped after Dead Shot and a reload. Only the host logged duplicate limb groups.
    internal static class KelermorphWeaponFix
    {
        private const string Boss = "088bf0d11c3d49fb8e370022f2af9910";
        private const string TwoWeaponFighting = "1b26e486d9974b9ca26d055413fb3e01";
        private static bool s_loggedRefresh;
        private static bool s_loggedError;

        // Filtering foreign events without a deterministic refresh could leave all
        // three weapons on the shared blueprint cooldown. Install as a set.
        internal static bool Installed;
        private static bool Enabled => Installed && MultiplayerCompatibility.SimulationFixesEnabled;

        private static bool IsBoss(BaseUnitEntity unit)
            => unit != null && !unit.IsPreviewUnit && unit.OriginalBlueprint?.AssetGuid == Boss;

        private static void ReportError(Exception e)
        {
            if (s_loggedError) return;
            s_loggedError = true;
            MultiplayerStabilityMain.LogNoThrow("[KelermorphFix][ERR] " + e.Message);
        }

        // IUnitWeaponReimplementedHandler is global, unlike the other two equipment
        // handlers on this component. A preview equipping a weapon can reach a live boss.
        [HarmonyPatch(typeof(EnableAttackWithPairedWeapon), nameof(EnableAttackWithPairedWeapon.HandleUnitWeaponReimplemented))]
        internal static class WeaponEvent
        {
            internal static bool Prefix(EnableAttackWithPairedWeapon __instance)
            {
                if (!Enabled) return true;
                try
                {
                    var sender = EventInvokerExtensions.MechanicEntity;
                    if (sender == null) return true;
                    var owner = __instance.Runtime.Owner;
                    return ReferenceEquals(owner, sender) || !IsBoss(owner);
                }
                catch (Exception e)
                {
                    ReportError(e);
                    return true;
                }
            }
        }

        // The native refresh appends AdditionalLimbs on each pass. Keep the first
        // occurrence across each of the boss's abilities, not just the pistol bursts.
        // Preserve other groups and timers.
        [HarmonyPatch(typeof(EnableAttackWithPairedWeapon), "UpdateAbilityWeaponGroups")]
        internal static class WeaponGroups
        {
            internal static void Postfix(EnableAttackWithPairedWeapon __instance)
            {
                if (!Enabled) return;
                try
                {
                    var owner = __instance.Runtime.Owner;
                    if (!IsBoss(owner)) return;
                    var limb = BlueprintWarhammerRoot.Instance.CombatRoot.AdditionalLimbsAbilityGroup.Get();
                    if (limb == null) return;
                    foreach (var ability in owner.Abilities.RawFacts)
                    {
                        var groups = ability.Data.AbilityGroups;
                        int first = groups.IndexOf(limb);
                        if (first < 0) continue;
                        for (int i = groups.Count - 1; i > first; i--)
                            if (ReferenceEquals(groups[i], limb))
                                groups.RemoveAt(i);
                    }
                }
                catch (Exception e) { ReportError(e); }
            }
        }

        [HarmonyPatch(typeof(DecisionContext), nameof(DecisionContext.InitUnit))]
        internal static class BeforeDecision
        {
            internal static void Prefix(BaseUnitEntity __0)
            {
                if (!Enabled) return;
                try
                {
                    if (!IsBoss(__0)) return;
                    foreach (var fact in __0.Facts.List)
                    {
                        if (!fact.IsActive || fact.Blueprint?.AssetGuid != TwoWeaponFighting) continue;
                        // CallComponents supplies the fact's runtime owner. On this build the
                        // local callback only refreshes groups; it does not raise an event.
                        fact.CallComponents<EnableAttackWithPairedWeapon>(Refresh);
                        break;
                    }
                }
                catch (Exception e) { ReportError(e); }
            }

            private static void Refresh(EnableAttackWithPairedWeapon component)
            {
                component.HandleUnitChangeActiveEquipmentSet();
                if (s_loggedRefresh) return;
                s_loggedRefresh = true;
                MultiplayerStabilityMain.LogNoThrow("[KelermorphFix] Refreshed paired weapons before AI selection.");
            }
        }
    }
}
