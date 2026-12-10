using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Kira (Sniper, GDD 5.1.3): takes high ground, holds still for Overwatch Mode, falls back when
    /// an enemy closes inside 15m. As planner actions:
    ///   TakeOverwatch  sets AtFiringPosition + TargetInRange (cheaper than a normal firing position)
    ///   Spotter        reflex: marks any newly acquired target for the whole team
    ///   KillShot       sets TargetEliminated from the overwatch position
    /// Adaptive AI: if the player keeps killing the sniper first, it relocates every 20s.
    /// </summary>
    public class SniperAI : RoleAIController
    {
        [SerializeField] private float _fallBackRange = 15f;
        [SerializeField] private float _relocateInterval = 20f;

        protected override CharacterRole Role => CharacterRole.Sniper;
        protected override Vector2 PositionHoldTime => _relocates ? new Vector2(_relocateInterval, _relocateInterval) : new Vector2(14f, 22f);

        private bool _relocates;

        protected override void Start()
        {
            base.Start();
            _relocates = _ai.GetTeam() == Team.Red && CombatDirector.Instance != null && CombatDirector.Instance.Plan.sniperRelocates;
        }

        protected override void RegisterRoleActions()
        {
            _goap.AddAction(GoapAction.Create("TakeOverwatch", new BTAction("TakeOverwatch", OverwatchTick))
                .Requires(F.Fact_HasTarget)
                .Sets(F.Fact_AtFiringPosition).Sets(F.Fact_TargetInRange)
                .Cost(2f)
                .When(ctx => !EnemyTooClose(ctx))
                .Timeout(30f));

            // Marking helps the whole team whatever the plan is: reflex, not a plan step
            RegisterReflex(F.Ability_Kira_Spotter, ctx =>
            {
                var t = ctx.GetTarget();
                return t != null && ctx.Owner.Perception.IsAcquired(t) && !t.Tags.HasTag(F.Status_Marked);
            });

            AbilityAction("KillShot", F.Ability_Kira_KillShot)
                .Requires(F.Fact_HasTarget).Requires(F.Fact_TargetVisible).Requires(F.Fact_AtFiringPosition)
                .Sets(F.Fact_TargetEliminated)
                .Cost(3f).CostModifier(ctx => ctx.GetTarget() != null && ctx.GetTarget().Tags.HasTag(F.State_LowHealth) ? -1.5f : 0f)
                .When(ctx => !EnemyTooClose(ctx));
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
        {
            switch (action.Tactic)
            {
                case "GoToFiringPosition": return 2f;   // prefers overwatch spots
                case "Flank":
                case "Push":
                case "AttackInOpen": return 3f;
                case "Retreat": return EnemyTooClose(ctx) ? 0.4f : 1f;
                default: return 1f;
            }
        }

        protected override float SurviveBonus(BTContext ctx) => EnemyTooClose(ctx) ? 55f : 0f;

        /// <summary>Snipers pick firing positions from the high-ground query, never the generic one.</summary>
        protected override bool QueryFiringPosition(BTContext ctx, CharacterBase target, Vector3 around, float radius)
        {
            var result = SpatialQuery.FindHighGround(ctx.Owner, target, 40f, _fallBackRange);
            if (!result.found) return base.QueryFiringPosition(ctx, target, around, radius);
            SetCustomFiringPosition(ctx, result.point, FiringStance.Open);
            ctx.SetData(BTContext.KEY_OVERWATCH_POINT, result.point);
            return true;
        }

        /// <summary>Move to the best high-ground point, then hand over to EngageFromPosition (Open stance).</summary>
        private BTNodeStatus OverwatchTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            if (!ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 point))
            {
                if (!QueryFiringPosition(ctx, ctx.GetTarget(), owner.transform.position, 40f)) return BTNodeStatus.Failure;
                point = ctx.TryGetData<Vector3>(BTContext.KEY_COVER_POINT);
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
