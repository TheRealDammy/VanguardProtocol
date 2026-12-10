using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Echo (Medic, GDD 5.1.3): monitors team HP every 0.5s and breaks from combat to heal.
    /// Emergency Protocol is a heal-type ability, so the shared HealAlly action covers it and the
    /// SupportAlly goal outranks the fight when someone is critical. Combat Stim is a reflex:
    /// fired the moment an engaged ally nearby isn't stimmed, without interrupting the plan.
    /// </summary>
    public class MedicAI : RoleAIController
    {
        [SerializeField] private float _monitorInterval = 0.5f;
        [SerializeField] private float _healRange = 15f;

        protected override CharacterRole Role => CharacterRole.Medic;
        protected override bool IsSupportRole => true;
        protected override float HealRange => _healRange;

        private float _monitorTimer;

        protected override void Update()
        {
            base.Update();
            if (Ctx == null || !_ai.IsAlive) return;

            _monitorTimer -= Time.deltaTime;
            if (_monitorTimer > 0f) return;
            _monitorTimer = _monitorInterval;

            var tm = TeamManager.Instance;
            var critical = tm != null ? tm.GetLowestHPAlly(_ai.GetTeam()) : null;
            _ai.SetAllyNeed(critical != null && critical.GetHealthPercentage() < 0.9f ? critical : null);
            if (critical != null && critical.GetHealthPercentage() < 0.3f) _goap.RequestReplan("ally critical");
        }

        protected override void RegisterRoleActions()
        {
            RegisterReflex(F.Ability_Echo_CombatStim, ctx =>
            {
                var tm = TeamManager.Instance;
                if (tm == null) return false;
                foreach (var ally in tm.GetAliveTeamMembers(ctx.Owner.GetTeam()))
                {
                    if (ally.Tags.HasTag(F.Status_Stimmed) || !ally.Tags.HasTag(F.State_InCombat)) continue;
                    if (ctx.Owner.GetDistanceToTarget(ally) <= _healRange) return true;
                }
                return false;
            });
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
        {
            switch (action.Tactic)
            {
                case "Push": return 1.5f;
                case "HealAlly": return 0.7f;
                default: return 1f;
            }
        }
    }
}
