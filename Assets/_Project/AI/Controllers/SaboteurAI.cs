using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Sable (Saboteur, GDD 5.1.3): Ghost Steps before every engagement, disrupts enemy ability
    /// users first, and slips back into stealth after each kill.
    /// Adaptive AI: if the player rarely uses abilities, disruption is deprioritised in favour of
    /// aggression (the GDD assigns this rule to the "Medic"; it belongs on the disruptor role).
    /// </summary>
    public class SaboteurAI : RoleAIController
    {
        [SerializeField] private float _disruptRange = 12f;

        protected override CharacterRole Role => CharacterRole.Saboteur;
        protected override float FlankBias => 20f;
        protected override float AttackBias => _deprioritiseDisruption ? 10f : 0f;

        private bool _deprioritiseDisruption;

        protected override void Start()
        {
            base.Start();
            _deprioritiseDisruption = _ai.GetTeam() == Team.Red && CombatDirector.Instance != null
                                      && CombatDirector.Instance.Plan.deprioritiseDisruption;
        }

        protected override void RegisterRoleActions()
        {
            // Ghost Step before engaging: target known but not yet in our face
            RegisterAbility("GhostStep", GameplayTags.Ability_Sable_GhostStep, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || ctx.Owner.Tags.HasTag(GameplayTags.Status_Invisible)) return -100f;
                float d = ctx.Owner.GetDistanceToTarget(t);
                float score = d > 8f ? 20f : -10f;
                if (ctx.Owner.IsTakingDamage) score += 20f; // escape tool too
                return score;
            });

            // Neural Disruptor: enemy ability users first (healers, shields, snipers)
            RegisterAbility("NeuralDisruptor", GameplayTags.Ability_Sable_NeuralDisruptor, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || !ctx.Owner.Perception.IsVisible(t) || ctx.Owner.GetDistanceToTarget(t) > _disruptRange) return -100f;
                if (t.Tags.HasTag(GameplayTags.Status_AbilityDisabled)) return -100f;

                float score = 5f;
                var asc = t.AbilitySystem;
                if (asc != null && (asc.HasAbilityOfType(GameplayTags.AbilityType_Heal) || asc.HasAbilityOfType(GameplayTags.AbilityType_Defensive)))
                    score += 25f;
                if (t is PlayerCharacter) score += 10f;
                if (_deprioritiseDisruption) score -= 35f;
                return score;
            });
        }

        // "Retreats to stealth after each kill"
        protected override void OnScoredKill(CharacterBase victim)
        {
            if (Ctx == null) return;
            Ctx.SetTimer(BTContext.TIMER_RETREAT, 3f);
            _ai.AbilitySystem.TryActivateAbility(GameplayTags.Ability_Sable_GhostStep);
        }
    }
}
