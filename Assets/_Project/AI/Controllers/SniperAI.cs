using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Kira (Sniper, GDD 5.1.3): seeks high ground via SpatialQuery, holds still to build
    /// Overwatch Mode, falls back if an enemy closes within 15m. Adaptive AI: if the player keeps
    /// killing the sniper first, the enemy sniper relocates every 20s.
    /// </summary>
    public class SniperAI : RoleAIController
    {
        [SerializeField] private float _fallBackRange = 15f;
        [SerializeField] private float _relocateInterval = 20f;

        protected override CharacterRole Role => CharacterRole.Sniper;
        protected override float FlankBias => -30f;          // snipers don't flank
        protected override float CoverBias => -5f;

        private bool _relocates;

        protected override void Start()
        {
            base.Start();
            _relocates = _ai.GetTeam() == Team.Red && CombatDirector.Instance != null && CombatDirector.Instance.Plan.sniperRelocates;
            if (_relocates) Ctx.SetTimer(BTContext.TIMER_RELOCATE, _relocateInterval);
        }

        protected override float AttackBias
        {
            get
            {
                if (Ctx == null) return 0f;
                float bias = _ai.Tags.HasTag(GameplayTags.State_Stationary) ? 20f : 0f; // keep the Overwatch bonus
                if (EnemyTooClose(Ctx)) bias -= 25f;
                return bias;
            }
        }

        protected override void RegisterRoleActions()
        {
            // Take overwatch: move to elevated, distant firing position
            RegisterAction(Utility.UtilityActionType.Reposition, "Overwatch", ctx =>
            {
                if (ctx.GetTarget() == null) return 0f;
                if (_relocates && !ctx.IsTimerActive(BTContext.TIMER_RELOCATE)) return 75f; // adaptive relocation
                if (ctx.TryGetData(BTContext.KEY_OVERWATCH_POINT, out Vector3 p) && Vector3.Distance(p, ctx.Owner.transform.position) < 1.5f)
                    return 0f; // already there
                return ctx.Owner.Perception.IsVisible(ctx.GetTarget()) && ctx.Owner.HasLOS(ctx.GetTarget()) ? 25f : 55f;
            }, new BTAction("Overwatch", OverwatchTick));

            // Fall back when someone closes inside 15m
            RegisterAction(Utility.UtilityActionType.TakeCover, "FallBack", ctx => EnemyTooClose(ctx) ? 85f : 0f,
                new BTTask_Retreat(14f));

            RegisterAbility("Spotter", GameplayTags.Ability_Kira_Spotter, ctx =>
                ctx.GetTarget() != null && ctx.Owner.Perception.IsVisible(ctx.GetTarget()) && !ctx.GetTarget().Tags.HasTag(GameplayTags.Status_Marked) ? 15f : -100f);

            RegisterAbility("KillShot", GameplayTags.Ability_Kira_KillShot, ctx =>
            {
                var t = ctx.GetTarget();
                if (t == null || !ctx.Owner.Perception.IsVisible(t) || !ctx.Owner.HasLOS(t) || EnemyTooClose(ctx)) return -100f;
                float score = 15f;
                if (t.Tags.HasTag(GameplayTags.State_LowHealth)) score += 20f;
                if (ctx.Owner.GetDistanceToTarget(t) > _fallBackRange) score += 10f;
                return score;
            });
        }

        private BTNodeStatus OverwatchTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            bool relocating = _relocates && !ctx.IsTimerActive(BTContext.TIMER_RELOCATE);

            if (!ctx.TryGetData(BTContext.KEY_OVERWATCH_POINT, out Vector3 point) || relocating)
            {
                var result = SpatialQuery.FindHighGround(owner, ctx.GetTarget(), 40f, _fallBackRange);
                if (!result.found) return BTNodeStatus.Failure;
                point = result.point;
                ctx.SetData(BTContext.KEY_OVERWATCH_POINT, point);
                if (_relocates) ctx.SetTimer(BTContext.TIMER_RELOCATE, _relocateInterval);
            }

            owner.MoveTo(point);
            BTCombat.TryFire(ctx, 0.5f);
            if (Vector3.Distance(owner.transform.position, point) <= 1.2f)
            {
                owner.StopMoving();
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }

        private bool EnemyTooClose(BTContext ctx)
        {
            foreach (var enemy in ctx.Owner.Perception.Known)
                if (enemy != null && enemy.IsAlive && ctx.Owner.GetDistanceToTarget(enemy) < _fallBackRange && ctx.Owner.Perception.IsVisible(enemy))
                    return true;
            return false;
        }
    }
}
