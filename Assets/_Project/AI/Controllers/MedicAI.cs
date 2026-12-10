using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Echo (Medic, GDD 5.1.3): monitors the whole team's HP every 0.5s, prioritises the most
    /// critically injured ally and will break from combat to heal. Stays mobile.
    /// </summary>
    public class MedicAI : RoleAIController
    {
        [SerializeField] private float _monitorInterval = 0.5f;
        [SerializeField] private float _healRange = 15f;

        protected override CharacterRole Role => CharacterRole.Medic;
        protected override bool IsSupportRole => true;
        protected override float HealRange => _healRange;
        protected override float AttackBias => -5f;

        private float _monitorTimer;
        private CharacterBase _mostCritical;

        protected override void Update()
        {
            base.Update();
            if (Ctx == null || !_ai.IsAlive) return;

            // Team HP service (GDD: every 0.5s)
            _monitorTimer -= Time.deltaTime;
            if (_monitorTimer > 0f) return;
            _monitorTimer = _monitorInterval;

            var tm = TeamManager.Instance;
            _mostCritical = tm != null ? tm.GetLowestHPAlly(_ai.GetTeam()) : null;
            _ai.SetAllyNeed(_mostCritical != null && _mostCritical.GetHealthPercentage() < 0.9f ? _mostCritical : null);
        }

        protected override void RegisterRoleActions()
        {
            // Emergency Protocol: break from combat for the most critical ally
            RegisterAbility("EmergencyProtocol", GameplayTags.Ability_Echo_EmergencyProtocol, ctx =>
            {
                var patient = ctx.Owner.CurrentAllyNeed;
                if (patient == null) return -100f;
                float hp = patient.GetHealthPercentage();
                if (hp > 0.7f) return -100f;
                float score = (1f - hp) * 70f;
                if (patient is PlayerCharacter) score += 10f;
                if (ctx.Owner.GetDistanceToTarget(patient) > _healRange) score -= 20f; // HealAlly handles the walk
                return score;
            });

            // Combat Stim: buff an engaged ally who is not already stimmed
            RegisterAbility("CombatStim", GameplayTags.Ability_Echo_CombatStim, ctx =>
            {
                var tm = TeamManager.Instance;
                if (tm == null) return -100f;
                foreach (var ally in tm.GetAliveTeamMembers(ctx.Owner.GetTeam()))
                {
                    if (ally.Tags.HasTag(GameplayTags.Status_Stimmed) || !ally.Tags.HasTag(GameplayTags.State_InCombat)) continue;
                    if (ctx.Owner.GetDistanceToTarget(ally) <= _healRange) return 10f;
                }
                return -100f;
            });
        }
    }
}
