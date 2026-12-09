using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Rook (Assault, GDD 5.1.3): closes distance aggressively and flanks. With Rage Mode active
    /// (low HP) it fights harder instead of retreating: the low-HP retreat is suppressed and
    /// attack scoring rises.
    /// </summary>
    public class AssaultAI : RoleAIController
    {
        [Header("Assault")]
        [SerializeField] private float _bashMinRange = 4f;
        [SerializeField] private float _bashMaxRange = 8f;

        protected override CharacterRole Role => CharacterRole.Assault;
        protected override bool HoldsCloseRange => true;
        protected override float AttackBias => _ai.Tags.HasTag(GameplayTags.State_LowHealth) ? 25f : 10f;
        protected override float CoverBias => -10f;
        protected override float FlankBias => 10f;

        protected override void Start()
        {
            base.Start();
            Ctx.SetData(BTContext.KEY_IGNORE_LOW_HP, true); // Rage Mode: becomes more aggressive at low HP
        }

        protected override void RegisterRoleActions()
        {
            // Shoulder Bash: gap closer + stagger, only in its range band
            RegisterAbility("ShoulderBash", GameplayTags.Ability_Rook_ShoulderBash, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || !ctx.Owner.Perception.IsVisible(t)) return -100f;
                float d = ctx.Owner.GetDistanceToTarget(t);
                return d >= _bashMinRange && d <= _bashMaxRange ? 25f : -100f;
            });

            // Flashbang: blind a visible target that's beyond SMG range or dug into cover
            RegisterAbility("Flashbang", GameplayTags.Ability_Rook_Flashbang, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || !ctx.Owner.Perception.IsVisible(t)) return -100f;
                float d = ctx.Owner.GetDistanceToTarget(t);
                if (d > 12f) return -100f;
                float score = d > PreferredRange ? 20f : 0f;
                if (t.Tags.HasTag(GameplayTags.State_InCover)) score += 15f;
                if (t.Tags.HasTag(GameplayTags.Status_Blinded)) score -= 100f;
                return score;
            });
        }
    }
}
