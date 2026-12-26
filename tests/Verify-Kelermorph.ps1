# Compile the production hooks against a small equipment model. Native damage,
# AI priorities, action points and reloading still require an in-game check.
$ErrorActionPreference = 'Stop'
$file = Join-Path $PSScriptRoot '..\Assets\Modifications\MultiplayerStability\Scripts\KelermorphWeaponFix.cs'
$source = Get-Content -Raw -LiteralPath $file
Add-Type -TypeDefinition ($source + @'

namespace HarmonyLib { public class HarmonyPatch : Attribute { public HarmonyPatch(Type t, string m) {} } }
namespace Kingmaker.AI { public class DecisionContext { public void InitUnit(BaseUnitEntity unit) {} } }
namespace Kingmaker.PubSubSystem { public static class EventInvokerExtensions { public static object MechanicEntity; } }
namespace Kingmaker.Blueprints.Root
{
    public class BlueprintWarhammerRoot
    {
        public static BlueprintWarhammerRoot Instance = new BlueprintWarhammerRoot();
        public BlueprintWarhammerRoot CombatRoot => this;
        public BlueprintWarhammerRoot AdditionalLimbsAbilityGroup => this;
        public string Get() => "limb";
    }
}
namespace Kingmaker.EntitySystem.Entities
{
    using System.Collections.Generic;
    public class Shot
    {
        public Shot Data => this;
        public List<string> AbilityGroups = new List<string> { "right", "left" };
    }
    public class BaseUnitEntity
    {
        public bool IsPreviewUnit;
        public BaseUnitEntity OriginalBlueprint => this;
        public string AssetGuid = "088bf0d11c3d49fb8e370022f2af9910";
        public BaseUnitEntity Abilities => this;
        public Shot[] RawFacts = { new Shot(), new Shot(), new Shot() };
        public BaseUnitEntity Facts => this;
        public List<EnableAttackWithPairedWeapon> List = new List<EnableAttackWithPairedWeapon>();
    }
}
namespace Kingmaker.UnitLogic.FactLogic
{
    public class EnableAttackWithPairedWeapon
    {
        public EnableAttackWithPairedWeapon Runtime => this;
        public BaseUnitEntity Owner;
        public EnableAttackWithPairedWeapon Blueprint => this;
        public string AssetGuid = "1b26e486d9974b9ca26d055413fb3e01";
        public bool IsActive = true;
        public int Refreshes;
        public void CallComponents<T>(Action<T> action) where T : class => action(this as T);
        public void HandleUnitWeaponReimplemented() {}
        public void HandleUnitChangeActiveEquipmentSet()
        {
            Refreshes++;
            var shots = Owner.RawFacts;
            shots[0].AbilityGroups.Remove("left");
            shots[1].AbilityGroups.Remove("right");
            shots[2].AbilityGroups.Remove("right");
            shots[2].AbilityGroups.Remove("left");
            shots[2].AbilityGroups.Add("limb");
            MultiplayerStability.KelermorphWeaponFix.WeaponGroups.Postfix(this);
        }
    }
}
namespace MultiplayerStability
{
    using System.Collections.Generic;
    using Fix = KelermorphWeaponFix;
    static class MultiplayerCompatibility { public static bool SimulationFixesEnabled; }
    static class MultiplayerStabilityMain
    {
        public static void LogNoThrow(string s) { if (s.Contains("[ERR]")) throw new Exception(s); }
    }
    public static class TestKelermorph
    {
        static void Require(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }
        public static void Run()
        {
            var boss = new BaseUnitEntity();
            var feature = new EnableAttackWithPairedWeapon { Owner = boss };
            boss.List.Add(feature);
            var preview = new BaseUnitEntity { IsPreviewUnit = true };
            EventInvokerExtensions.MechanicEntity = preview;
            Action vanilla = () => {
                Require(Fix.WeaponEvent.Prefix(feature), "Unrelated session or owner filtered");
                Fix.BeforeDecision.Prefix(boss);
                Require(feature.Refreshes == 0, "Unexpected AI refresh");
            };
            Fix.Installed = true;
            vanilla();
            MultiplayerCompatibility.SimulationFixesEnabled = true;
            Fix.Installed = false;
            vanilla();
            Fix.Installed = true;
            string id = boss.AssetGuid;
            boss.AssetGuid = "another-unit";
            vanilla();
            boss.AssetGuid = id;
            boss.IsPreviewUnit = true;
            vanilla();
            boss.IsPreviewUnit = false;
            feature.IsActive = false;
            Fix.BeforeDecision.Prefix(boss);
            Require(feature.Refreshes == 0, "Inactive feature used");
            feature.IsActive = true;
            EventInvokerExtensions.MechanicEntity = null;
            Require(Fix.WeaponEvent.Prefix(feature), "Missing sender blocked");
            EventInvokerExtensions.MechanicEntity = boss;
            Require(Fix.WeaponEvent.Prefix(feature), "Owner event blocked");
            EventInvokerExtensions.MechanicEntity = preview;
            Require(!Fix.WeaponEvent.Prefix(feature), "Preview event reached live boss");

            foreach (string order in new[] { "201", "210", "012", "021", "102", "120" })
            {
                boss.RawFacts = new[] { new Shot(), new Shot(), new Shot() };
                var spent = new HashSet<string>();
                foreach (char slot in order)
                {
                    Fix.BeforeDecision.Prefix(boss);
                    var groups = boss.RawFacts[slot - '0'].AbilityGroups;
                    Require(groups.Count == 1 && spent.Add(groups[0]), "Blocked unused pistol: " + order);
                    for (int i = 0; i < 11; ++i) feature.HandleUnitChangeActiveEquipmentSet();
                    foreach (var shot in boss.RawFacts)
                        Require(shot.AbilityGroups.Count == 1, "Repeated refresh duplicated a group");
                    Require(spent.Contains(groups[0]), "Spent pistol unlocked");
                }
                Require(spent.SetEquals(new[] { "right", "left", "limb" }), "Wrong weapon groups");
            }
            var extra = boss.RawFacts[2].AbilityGroups;
            extra.AddRange(new[] { "custom", "limb", "custom", "limb" });
            Fix.WeaponGroups.Postfix(feature);
            Require(string.Join(",", extra) == "limb,custom,custom", "Unrelated group changed");
        }
    }
}
'@)
[MultiplayerStability.TestKelermorph]::Run()
Write-Host 'PASS: all six pistol orders, repeated refreshes, event routing, feature and session gates.'
