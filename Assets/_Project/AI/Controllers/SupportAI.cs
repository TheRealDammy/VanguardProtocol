using UnityEngine;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Vance (Support, GDD 5.1.3): holds the midline and keeps the team alive.
    ///   SuppressiveCover  sets Safe + InCover: the cheapest answer to Survive when pinned in the open,
    ///                     preferred when two allies are fighting nearby (it shields both)
    ///   FieldKit          is a heal-type ability, so the shared HealAlly action uses it
    /// </summary>
    public class SupportAI : RoleAIController
    {
        [SerializeField] private float _fieldKitRadius = 8f;

        protected override CharacterRole Role => CharacterRole.Support;
        protected override bool IsSupportRole => true;
        protected override float HealRange => _fieldKitRadius;

        protected override void RegisterRoleActions()
        {
            AbilityAction("SuppressiveCover", F.Ability_Vance_SuppressiveCover)
                .Requires(F.Fact_HasTarget).RequiresNot(F.Fact_InCover)
                .Sets(F.Fact_Safe).Sets(F.Fact_InCover)
                .Cost(1.5f).CostModifier(ctx => CountAlliesEngagedNearby(ctx.Owner, 8f) >= 2 ? -0.8f : 0f);
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
        {
            switch (action.Tactic)
            {
                case "Push": return 1.6f;
                case "Suppress": return 0.8f; // holds the midline, keeps heads down
                default: return 1f;
            }
        }

        private static int CountAlliesEngagedNearby(AICharacterBase owner, float radius)
        {
            int count = 0;
            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(owner, owner.transform.position, radius))
                if (ally.Tags.HasTag(F.State_InCombat)) count++;
            return count;
        }
    }
}
