using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Planning;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.EditorTools
{
    /// <summary>
    /// Vanguard Protocol > Run GOAP Planner Self-Test: plans a few known situations with the real
    /// planner and checks the expected combos come out (no scene, no play mode needed).
    /// </summary>
    public static class GoapPlannerSelfTest
    {
        [MenuItem("Vanguard Protocol/Run GOAP Planner Self-Test")]
        public static void Run()
        {
            var goTo = A("GoToFiringPosition").Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .Sets(F.Fact_AtFiringPosition).Sets(F.Fact_TargetInRange);
            var engage = A("EngageFromPosition").Requires(F.Fact_HasTarget).Requires(F.Fact_AtFiringPosition)
                .Requires(F.Fact_WeaponLoaded).Requires(F.Fact_TargetInRange).Sets(F.Fact_TargetEliminated)
                .StateCost(st => (Has(st, F.Fact_TargetExposed) ? 0f : 3f) - (Has(st, F.Fact_TargetDisabled) ? 2f : 0f));
            var open = A("AttackInOpen").Requires(F.Fact_HasTarget).Requires(F.Fact_TargetVisible).Requires(F.Fact_WeaponLoaded)
                .Sets(F.Fact_TargetEliminated)
                .StateCost(st => (Has(st, F.Fact_TargetInCloseRange) ? -3f : 0f) - (Has(st, F.Fact_TargetDisabled) ? 2f : 0f)
                                 + (!Has(st, F.Fact_Safe) && !Has(st, F.Fact_Invisible) ? 2f : 0f));
            var reload = A("Reload").RequiresNot(F.Fact_WeaponLoaded).Sets(F.Fact_WeaponLoaded);
            var push = A("Push").Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_Healthy)
                .Sets(F.Fact_TargetInCloseRange).Sets(F.Fact_TargetVisible)
                .StateCost(st => Has(st, F.Fact_TargetDisabled) ? -2.5f : 0f);
            var flash = A("Flashbang").Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .RequiresNot(F.Fact_TargetDisabled).Sets(F.Fact_TargetDisabled);
            var breach = A("BreachingCharge").Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .RequiresNot(F.Fact_TargetExposed).Sets(F.Fact_TargetExposed);
            var ghost = A("GhostStep").Requires(F.Fact_HasTarget).RequiresNot(F.Fact_Invisible).Sets(F.Fact_Invisible).Sets(F.Fact_Safe);
            var ambush = A("Ambush").Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_Invisible)
                .Sets(F.Fact_TargetInCloseRange).Sets(F.Fact_TargetVisible).Sets(F.Fact_HasFlankAngle);

            var eliminate = GoapGoal.Create("Eliminate").Wants(F.Fact_TargetEliminated);
            ulong ready = S(F.Fact_HasTarget, F.Fact_KnowsTargetPosition, F.Fact_WeaponLoaded, F.Fact_Healthy);
            ulong exposed = ready | S(F.Fact_TargetExposed);

            int failures = 0;
            failures += Expect("Rifleman vs exposed target", exposed, eliminate,
                new[] { (goTo, 2f), (engage, 4f), (open, 7f), (push, 8f) }, "GoToFiringPosition > EngageFromPosition");
            failures += Expect("Empty magazine at position", (exposed & ~GoapFacts.Bit(F.Fact_WeaponLoaded)) | S(F.Fact_AtFiringPosition, F.Fact_TargetInRange), eliminate,
                new[] { (goTo, 2f), (engage, 4f), (reload, 1f), (open, 7f) }, "Reload > EngageFromPosition");
            failures += Expect("Rook (role-scaled costs)", ready, eliminate,
                new[] { (goTo, 3.4f), (engage, 4f), (open, 5.25f), (push, 3f), (flash, 2.5f) }, "Flashbang > Push > AttackInOpen");
            failures += Expect("Domino vs target in breakable cover", ready, eliminate,
                new[] { (goTo, 2f), (engage, 4f), (open, 7f), (breach, 1.5f), (push, 8f) }, "BreachingCharge > GoToFiringPosition > EngageFromPosition");
            failures += Expect("Sable", ready, eliminate,
                new[] { (goTo, 3.6f), (engage, 7f), (open, 5.25f), (ghost, 1.5f), (ambush, 1.5f), (push, 8f) }, "GhostStep > Ambush > AttackInOpen");

            if (failures == 0) Debug.Log("[GOAP self-test] All plans as expected.");
            else Debug.LogError($"[GOAP self-test] {failures} scenario(s) produced unexpected plans.");
        }

        private static GoapAction A(string id) => GoapAction.Create(id, null);
        private static bool Has(ulong s, GameplayTag t) => GoapFacts.Has(s, t);

        private static ulong S(params GameplayTag[] facts)
        {
            ulong s = 0;
            foreach (var f in facts) s |= GoapFacts.Bit(f);
            return s;
        }

        private static int Expect(string name, ulong state, GoapGoal goal, (GoapAction action, float cost)[] actions, string expected)
        {
            var list = new List<GoapAction>();
            var costs = new List<float>();
            foreach (var (action, cost) in actions) { list.Add(action); costs.Add(cost); }

            var plan = new List<GoapAction>();
            bool ok = GoapPlanner.Plan(state, goal.Desired, list, costs, plan, out float total);
            string got = ok ? string.Join(" > ", plan) : "NO PLAN";
            bool pass = got == expected;
            if (pass) Debug.Log($"[GOAP self-test] PASS {name}: {got} (cost {total:F1})");
            else Debug.LogError($"[GOAP self-test] FAIL {name}: expected {expected}, got {got}");
            return pass ? 0 : 1;
        }
    }
}
