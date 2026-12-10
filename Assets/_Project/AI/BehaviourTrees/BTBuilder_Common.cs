using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Squads;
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
    ///   6. Engage               known enemy: pick target, then the GOAP agent plans and runs actions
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
                            // Return fire from cover while recovering; otherwise stay low
                            if (!BTCombat.TryFire(ctx, 0.8f) && ctx.Owner.IsInCover) ctx.Owner.SetCrouched(true);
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

                // 7. Search: last known position, then sweep around it
                new BTCondition("HasLead",
                    ctx => ctx.Owner.Perception.TryGetMostRecentLead(out _),
                    new BTAction("Search", Search)),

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

        private const string KEY_SEARCH_LEAD = "Search.Lead";
        private const string KEY_SEARCH_POINT = "Search.Point";
        private const string TIMER_SEARCH_SWEEP = "Search.Sweep";

        /// <summary>
        /// Lost contact: approach the last known position along a bent route (not the straight
        /// line the enemy last saw), then check a few points around it before giving up.
        /// </summary>
        private static BTNodeStatus Search(BTContext ctx)
        {
            var owner = ctx.Owner;
            owner.Perception.TryGetMostRecentLead(out Vector3 lead);
            owner.StateMachine.TransitionTo(AIStateType.Engaging);
            owner.SetCrouched(false);
            owner.SetSpeedMultiplier(1f);

            bool newLead = !ctx.TryGetData(KEY_SEARCH_LEAD, out Vector3 knownLead) || (knownLead - lead).sqrMagnitude > 9f;
            if (newLead)
            {
                ctx.SetData(KEY_SEARCH_LEAD, lead);
                ctx.ClearData(KEY_SEARCH_POINT);
                Callouts.Say(owner, CalloutType.LostContact);

                Vector3 start = owner.transform.position;
                Vector3 dir = Vector3.ProjectOnPlane(lead - start, Vector3.up);
                if (dir.magnitude > 10f)
                {
                    Vector3 side = Vector3.Cross(Vector3.up, dir.normalized) * (Random.value > 0.5f ? 1f : -1f);
                    Vector3 via = (start + lead) * 0.5f + side * Mathf.Min(6f, dir.magnitude * 0.25f);
                    if (UnityEngine.AI.NavMesh.SamplePosition(via, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas))
                    {
                        owner.MoveToVia(hit.position, lead);
                        return BTNodeStatus.Running;
                    }
                }
                owner.MoveTo(lead);
                return BTNodeStatus.Running;
            }

            if (Vector3.Distance(owner.transform.position, lead) > 2.5f && !ctx.HasData(KEY_SEARCH_POINT))
            {
                if (!owner.IsTravellingVia) owner.MoveTo(lead);
                return BTNodeStatus.Running;
            }

            // Sweep: a new point near the lead every few seconds
            if (!ctx.IsTimerActive(TIMER_SEARCH_SWEEP) || owner.HasReachedDestination(1f))
            {
                Vector3 offset = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * Random.Range(3f, 7f);
                if (UnityEngine.AI.NavMesh.SamplePosition(lead + offset, out var hit, 2f, UnityEngine.AI.NavMesh.AllAreas))
                {
                    ctx.SetData(KEY_SEARCH_POINT, hit.position);
                    owner.MoveTo(hit.position);
                }
                ctx.SetTimer(TIMER_SEARCH_SWEEP, Random.Range(2f, 3.5f));
            }
            return BTNodeStatus.Running;
        }

        private static BTNodeStatus Advance(BTContext ctx)
        {
            var owner = ctx.Owner;
            if (!owner.StateMachine.IsInState(AIStateType.Idle)) owner.StateMachine.TransitionTo(AIStateType.Idle);
            owner.SetCrouched(false);
            ctx.ClearData(KEY_SEARCH_LEAD);

            // Rally point first (adaptive pre-position / role position), then towards the enemy team
            if (ctx.TryGetData(BTContext.KEY_RALLY_POINT, out Vector3 rally)
                && Vector3.Distance(owner.transform.position, rally) > 2f)
            {
                owner.MoveTo(rally);
                return BTNodeStatus.Running;
            }

            var tm = TeamManager.Instance;
            if (tm == null) { owner.StopMoving(); return BTNodeStatus.Running; }

            // Squad formation: Blue escorts the player, Red follows its point man
            var squad = SquadCoordinator.For(owner.GetTeam());
            if (squad != null && squad.TryGetFormationPoint(owner, out Vector3 slot, out var leader))
            {
                float gap = Vector3.Distance(owner.transform.position, slot);
                if (gap > 2.5f)
                {
                    if (UnityEngine.AI.NavMesh.SamplePosition(slot, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) slot = hit.position;
                    owner.SetSpeedMultiplier(gap > 8f ? 1.25f : 1f); // catch up, then match pace
                    owner.MoveTo(slot);
                }
                else owner.StopMoving();
                return BTNodeStatus.Running;
            }
            owner.SetSpeedMultiplier(0.9f); // point man moves carefully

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
