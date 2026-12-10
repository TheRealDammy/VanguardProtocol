using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Rook (Assault, GDD 5.1.3): closes distance and fights up close. Rage Mode means low HP makes
    /// it more aggressive, not less (Survive priority halved, BT retreat suppressed).
    /// Abilities are planner actions, so they're used as steps toward a kill:
    ///   Flashbang     sets TargetDisabled  -> makes Push and AttackInOpen cheap
    ///   ShoulderBash  sets TargetDisabled  (close range gap-closer)
    /// Typical plan: Flashbang > Push > AttackInOpen.
    /// </summary>
    public class AssaultAI : RoleAIController
    {
        [Header("Assault")]
        [SerializeField] private float _bashMinRange = 3f;
        [SerializeField] private float _bashMaxRange = 9f;
        [SerializeField] private float _flashMaxRange = 14f;

        protected override CharacterRole Role => CharacterRole.Assault;
        protected override bool HoldsCloseRange => true;

        protected override void Start()
        {
            base.Start();
            Ctx.SetData(BTContext.KEY_IGNORE_LOW_HP, true); // Rage Mode
        }

        protected override void RegisterRoleActions()
        {
            AbilityAction("ShoulderBash", F.Ability_Rook_ShoulderBash)
                .Requires(F.Fact_HasTarget).Requires(F.Fact_TargetVisible).Requires(F.Fact_TargetInCloseRange)
                .RequiresNot(F.Fact_TargetDisabled)
                .Sets(F.Fact_TargetDisabled)
                .Cost(1.5f)
                .When(ctx => InBand(ctx, _bashMinRange, _bashMaxRange));

            AbilityAction("Flashbang", F.Ability_Rook_Flashbang)
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .RequiresNot(F.Fact_TargetDisabled)
                .Sets(F.Fact_TargetDisabled)
                .Cost(2.5f)
                .When(ctx => InBand(ctx, 4f, _flashMaxRange) && ctx.Owner.HasLOS(ctx.GetTarget()));
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
        {
            switch (action.Tactic)
            {
                case "Push": return 0.6f;
                case "AttackInOpen": return 0.75f;
                case "GoToFiringPosition": return 1.3f;
                case "TakeCover": return 1.5f;
                default: return 1f;
            }
        }

        private static bool InBand(BTContext ctx, float min, float max)
        {
            var t = ctx.GetTarget();
            if (t == null) return false;
            float d = ctx.Owner.GetDistanceToTarget(t);
            return d >= min && d <= max;
        }
    }
}
