using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Domino (Breacher, GDD 5.1.3): pins the most dangerous enemy and removes the cover others hide behind.
    ///   SuppressionFire  reflex: retargets to the highest-ATK visible enemy and slows it
    ///   BreachingCharge  sets TargetExposed when the target hides behind destructible cover,
    ///                    which removes the "dug in" cost from EngageFromPosition
    /// Typical plan vs a target in cover: BreachingCharge > GoToFiringPosition > EngageFromPosition.
    /// </summary>
    public class BreacherAI : RoleAIController
    {
        protected override CharacterRole Role => CharacterRole.Breacher;

        protected override void RegisterRoleActions()
        {
            // Pin the most dangerous visible enemy whenever possible (reflex: helps any plan)
            RegisterReflex(F.Ability_Domino_SuppressionFire,
                ctx =>
                {
                    var d = MostDangerousVisible(ctx);
                    return d != null && !d.Tags.HasTag(F.Status_Suppressed) && ctx.Owner.GetDistanceToTarget(d) <= 40f;
                },
                ctx =>
                {
                    var d = MostDangerousVisible(ctx);
                    if (d != null && d != ctx.GetTarget()) ctx.SetTarget(d);
                });

            AbilityAction("BreachingCharge", F.Ability_Domino_BreachingCharge)
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).RequiresNot(F.Fact_TargetExposed)
                .Sets(F.Fact_TargetExposed)
                .Cost(1.5f)
                .When(ctx =>
                {
                    var t = ctx.GetTarget();
                    return t != null && ctx.Owner.GetDistanceToTarget(t) <= 18f
                           && CoverObject.FindNearest(t.transform.position, 3f, destructibleOnly: true) != null;
                });
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
            => action.Tactic == "Suppress" ? 0.7f : 1f;

        private static CharacterBase MostDangerousVisible(BTContext ctx)
        {
            CharacterBase best = null;
            float bestAtk = float.MinValue;
            foreach (var enemy in ctx.Owner.Perception.Known)
            {
                if (enemy == null || !enemy.IsAlive || !ctx.Owner.Perception.IsVisible(enemy)) continue;
                float atk = enemy.Attributes.attackDamage.CurrentValue;
                if (atk > bestAtk) { bestAtk = atk; best = enemy; }
            }
            return best;
        }
    }
}
