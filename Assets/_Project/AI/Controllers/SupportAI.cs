using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Vance (Support, GDD 5.1.3): holds the midline, monitors ally health through Field Kit
    /// scoring, and deploys Suppressive Cover when two allies share an engagement or Vance is
    /// taking fire.
    /// </summary>
    public class SupportAI : RoleAIController
    {
        [SerializeField] private float _fieldKitRadius = 8f;

        protected override CharacterRole Role => CharacterRole.Support;
        protected override bool IsSupportRole => true;
        protected override float CoverBias => 5f;
        protected override float HealRange => _fieldKitRadius;

        protected override void RegisterRoleActions()
        {
            RegisterAbility("SuppressiveCover", GameplayTags.Ability_Vance_SuppressiveCover, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null) return -100f;
                float score = ctx.Owner.IsTakingDamage ? 20f : 0f;
                if (CountAlliesEngagedNearby(ctx.Owner, 8f) >= 2) score += 25f; // two allies in one engagement zone
                if (ctx.Owner.IsInCover) score -= 30f;
                return score > 0f ? score : -100f;
            });

            RegisterAbility("FieldKit", GameplayTags.Ability_Vance_FieldKit, ctx =>
            {
                int injured = 0;
                float worst = 1f;
                foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(ctx.Owner, ctx.Owner.transform.position, _fieldKitRadius))
                {
                    float hp = ally.GetHealthPercentage();
                    if (hp < 0.75f) injured++;
                    worst = Mathf.Min(worst, hp);
                }
                if (injured == 0) return -100f;
                return 10f * injured + (1f - worst) * 40f; // more injured allies and worse wounds -> higher
            });
        }

        private static int CountAlliesEngagedNearby(AICharacterBase owner, float radius)
        {
            int count = 0;
            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(owner, owner.transform.position, radius))
                if (ally.Tags.HasTag(GameplayTags.State_InCombat)) count++;
            return count;
        }
    }
}
