using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Domino (Breacher, GDD 5.1.3): suppresses the most dangerous visible enemy (highest
    /// AttackDamage attribute) and breaches the cover enemies hide behind.
    /// </summary>
    public class BreacherAI : RoleAIController
    {
        protected override CharacterRole Role => CharacterRole.Breacher;
        protected override float CoverBias => 0f;

        protected override void RegisterRoleActions()
        {
            // Suppression: retarget to the highest-ATK visible enemy, then fire the burst
            RegisterAbility("SuppressionFire", GameplayTags.Ability_Domino_SuppressionFire, ctx =>
            {
                var dangerous = MostDangerousVisible(ctx);
                if (dangerous == null) return -100f;
                float score = 10f;
                if (dangerous.Tags.HasTag(GameplayTags.Status_Slowed)) score -= 30f;
                if (ctx.Owner.GetDistanceToTarget(dangerous) > 40f) score -= 100f;
                return score;
            }, new BTSequence("Suppress", new System.Collections.Generic.List<BTNode>
            {
                new BTAction("TargetMostDangerous", ctx =>
                {
                    var d = MostDangerousVisible(ctx);
                    if (d == null) return BTNodeStatus.Failure;
                    if (d != ctx.GetTarget()) ctx.SetTarget(d);
                    return BTNodeStatus.Success;
                }),
                new BTTask_UseAbility(GameplayTags.Ability_Domino_SuppressionFire)
            }));

            // Breach: the target is hiding behind destructible cover
            RegisterAbility("BreachingCharge", GameplayTags.Ability_Domino_BreachingCharge, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || ctx.Owner.GetDistanceToTarget(t) > 18f) return -100f;
                var cover = CoverObject.FindNearest(t.transform.position, 3f, destructibleOnly: true);
                if (cover == null) return -100f;
                return t.Tags.HasTag(GameplayTags.State_InCover) ? 30f : 10f;
            });
        }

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
