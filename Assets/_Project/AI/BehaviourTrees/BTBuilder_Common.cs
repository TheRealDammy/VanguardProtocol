using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.BehaviourTrees
{
    /// <summary>
    /// The common root every role shares (GDD 5.1.2), as a reactive priority selector:
    ///
    ///   1. Staggered            hold still
    ///   2. Deployment           move to rally point, weapons locked
    ///   3. Self-preservation    HP below the Director's retreat threshold: cover, 6s or until 40% HP,
    ///                           then an 8s cooldown before retreating again
    ///   4. Ping: move           (player team) go where the player pinged
    ///   5. Aid / support        heal-capable AI helps the player (danger ping) or any critical ally
    ///   6. Engage               known enemy: pick target, run the role's Utility dispatch
    ///   7. Search               head for the last known enemy position
    ///   8. Advance / idle       move towards the fight via SpatialQuery
    ///
    /// The selector re-evaluates from the top every tick, so higher priorities interrupt lower ones.
    /// </summary>
    public static class BTBuilder_Common
    {
        public const float RetreatDuration = 6f;
        public const float RetreatExitHealth = 0.4f;
        public const float RetreatCooldown = 8f;

        public static BTNode BuildRoot(BTNode roleCombatSubtree)
        {
            return new BTSelector("Root", new List<BTNode>
            {
                // 1. Staggered: frozen
                new BTCondition("IsStaggered",
                    ctx => ctx.Owner.Tags.HasTag(GameplayTags.Status_Staggered),
                    new BTAction("StaggeredHold", ctx =>
                    {
                        ctx.Owner.StopMoving();
                        return BTNodeStatus.Running;
                    })),

                // 2. Deployment: get into position, no shooting yet
                new BTCondition("IsDeploying",
                    ctx => MatchStateManager.Instance != null && MatchStateManager.Instance.IsDeploying(),
                    new BTAction("Deploy", ctx =>
                    {
                        if (ctx.TryGetData(BTContext.KEY_RALLY_POINT, out Vector3 rally)) ctx.Owner.MoveTo(rally);
                        return BTNodeStatus.Running;
                    })),

                // 3. Self-preservation
                new BTCondition("ShouldRetreat", ShouldRetreat,
                    new BTSequence("Retreat", new List<BTNode>
                    {
                        new BTAction("EnterRetreat", ctx =>
                        {
                            ctx.Owner.StateMachine.TransitionTo(AIStateType.Retreating);
                            return BTNodeStatus.Success;
                        }),
                        new BTTask_Retreat(10f),
                        new BTAction("HoldInCover", ctx =>
                        {
                            BTCombat.TryFire(ctx, 0.8f); // return fire from cover while recovering
                            return BTNodeStatus.Running;
                        })
                    })),

                // 4. Ping: move order from the player
                new BTCondition("HasMoveOrder",
                    ctx => ctx.IsTimerActive(BTContext.TIMER_PING_MOVE) && ctx.HasData(BTContext.KEY_PING_POSITION),
                    new BTSequence("FollowMoveOrder", new List<BTNode>
                    {
                        new BTAction("EnterReposition", ctx =>
                        {
                            ctx.Owner.StateMachine.TransitionTo(AIStateType.Engaging);
                            return BTNodeStatus.Success;
                        }),
                        new BTTask_MoveToKey(BTContext.KEY_PING_POSITION, 1.5f),
                        new BTAction("OrderComplete", ctx =>
                        {
                            ctx.ClearTimer(BTContext.TIMER_PING_MOVE);
                            return BTNodeStatus.Success;
                        })
                    })),

                // 5. Aid player / support a critical ally
                new BTCondition("ShouldSupport", ShouldSupport,
                    new BTSequence("Support", new List<BTNode>
                    {
                        new BTAction("EnterSupport", ctx =>
                        {
                            ctx.Owner.StateMachine.TransitionTo(AIStateType.Supporting);
                            return BTNodeStatus.Success;
                        }),
                        new BTTask_SupportAlly(8f, 0.3f)
                    })),

                // 6. Engage
                new BTCondition("KnowsEnemies",
                    ctx => ctx.Owner.Perception.Known.Count > 0 && !ctx.Owner.Tags.HasTag(GameplayTags.Status_Blinded),
                    new BTSequence("Engage", new List<BTNode>
                    {
                        new BTAction("EnterEngaging", ctx =>
                        {
                            if (ctx.Owner.StateMachine.IsInState(AIStateType.Idle) || ctx.Owner.StateMachine.IsInState(AIStateType.Supporting)
                                || ctx.Owner.StateMachine.IsInState(AIStateType.Retreating))
                                ctx.Owner.StateMachine.TransitionTo(AIStateType.Engaging);
                            return BTNodeStatus.Success;
                        }),
                        new BTTask_FindTarget(),
                        roleCombatSubtree
                    })),

                // 7. Search: last known position
                new BTCondition("HasLead",
                    ctx => ctx.Owner.Perception.TryGetMostRecentLead(out _),
                    new BTAction("Search", ctx =>
                    {
                        ctx.Owner.Perception.TryGetMostRecentLead(out Vector3 lead);
                        ctx.Owner.StateMachine.TransitionTo(AIStateType.Engaging);
                        ctx.Owner.MoveTo(lead);
                        return BTNodeStatus.Running;
                    })),

                // 8. Advance towards the fight / hold
                new BTAction("Advance", Advance)
            });
        }

        private static bool ShouldRetreat(BTContext ctx)
        {
            var owner = ctx.Owner;

            if (ctx.IsTimerActive(BTContext.TIMER_RETREAT))
            {
                if (owner.GetHealthPercentage() >= RetreatExitHealth) EndRetreat(ctx); // healed: back in
                else return true;
            }

            // Assault rage: fights on at low HP instead of retreating (GDD 5.1.3)
            if (ctx.TryGetData(BTContext.KEY_IGNORE_LOW_HP, out bool ignore) && ignore) return false;
            if (ctx.IsTimerActive(BTContext.TIMER_RETREAT_COOLDOWN)) return false;

            float threshold = CombatDirector.RetreatThresholdFor(owner.GetTeam());
            if (owner.GetHealthPercentage() < threshold && owner.Perception.Known.Count > 0)
            {
                ctx.SetTimer(BTContext.TIMER_RETREAT, RetreatDuration);
                ctx.SetTimer(BTContext.TIMER_RETREAT_COOLDOWN, RetreatDuration + RetreatCooldown);
                return true;
            }
            return false;
        }

        private static void EndRetreat(BTContext ctx)
        {
            ctx.ClearTimer(BTContext.TIMER_RETREAT);
            ctx.SetTimer(BTContext.TIMER_RETREAT_COOLDOWN, RetreatCooldown);
        }

        private static bool ShouldSupport(BTContext ctx)
        {
            var owner = ctx.Owner;
            var tm = TeamManager.Instance;
            if (tm == null) return false;
            if (!owner.AbilitySystem.TryGetReadyAbilityOfType(GameplayTags.AbilityType_Heal, out _)) return false;

            var team = owner.GetTeam();
            var player = tm.GetPlayer(team);

            // GDD 6.2 Danger ping: aid the player for 4s
            if (ctx.IsTimerActive(BTContext.TIMER_DANGER) && player != null && player.IsAlive && player.GetHealthPercentage() < 0.95f)
                return true;

            // GDD 5.1.2 Priority 2: player below 30%
            if (player != null && player.IsAlive && player.GetHealthPercentage() < 0.3f) return true;

            var lowest = tm.GetLowestHPAlly(team);
            return lowest != null && lowest.GetHealthPercentage() < 0.3f;
        }

        private static BTNodeStatus Advance(BTContext ctx)
        {
            var owner = ctx.Owner;
            if (!owner.StateMachine.IsInState(AIStateType.Idle)) owner.StateMachine.TransitionTo(AIStateType.Idle);

            // Rally point first (adaptive pre-position / role position), then towards the enemy team
            if (ctx.TryGetData(BTContext.KEY_RALLY_POINT, out Vector3 rally)
                && Vector3.Distance(owner.transform.position, rally) > 2f)
            {
                owner.MoveTo(rally);
                return BTNodeStatus.Running;
            }

            var tm = TeamManager.Instance;
            if (tm == null) { owner.StopMoving(); return BTNodeStatus.Running; }

            // Search pattern: drift towards the enemy team's general area (no exact positions)
            Vector3 goal = Vector3.zero;
            var enemies = tm.GetAliveEnemies(owner.GetTeam());
            if (enemies.Count > 0)
            {
                foreach (var e in enemies) goal += e.transform.position;
                goal /= enemies.Count;
                goal += new Vector3(Mathf.Sin(Time.time * 0.3f + owner.GetInstanceID()), 0f, Mathf.Cos(Time.time * 0.2f)) * 6f;
            }

            if (owner.HasReachedDestination(1.5f))
            {
                var step = SpatialQuery.FindAdvancePoint(owner, goal, 8f);
                if (step.found) owner.MoveTo(step.point);
            }
            return BTNodeStatus.Running;
        }
    }
}
