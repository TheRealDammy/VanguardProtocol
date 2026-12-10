using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.BehaviourTrees
{
    /// <summary>
    /// Target selection. Only enemies this AI actually knows about (perception) are candidates.
    /// Priority: focus order (ping / focus fire) > profile override (Hunter) > ThreatScorer.
    /// Re-evaluates every 0.3s (GDD 8.1) rather than every tick.
    /// </summary>
    public class BTTask_FindTarget : BTNode
    {
        public const float EvaluationInterval = 0.3f;

        /// <summary>(who, oldTarget, newTarget, reason). Telemetry logs every switch.</summary>
        public static event Action<AICharacterBase, CharacterBase, CharacterBase, string> OnTargetSwitched;

        private float _nextEvaluation;

        public BTTask_FindTarget() : base("Find Target") { }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var current = ctx.GetTarget();

            if (owner.Tags.HasTag(GameplayTags.Status_Blinded))
            {
                if (current != null) Switch(ctx, null, "Blinded");
                return BTNodeStatus.Failure;
            }

            bool currentValid = current != null && current.IsAlive && owner.Perception.Knows(current);
            if (currentValid && Time.time < _nextEvaluation) return BTNodeStatus.Success;
            _nextEvaluation = Time.time + EvaluationInterval;

            var known = owner.Perception.Known;
            if (known.Count == 0)
            {
                if (current != null) Switch(ctx, null, "Lost contact");
                return BTNodeStatus.Failure;
            }

            // 1. Focus order (enemy ping for teammates, focus fire for enemies)
            if (ctx.IsTimerActive(BTContext.TIMER_FOCUS) && ctx.TryGetData(BTContext.KEY_FOCUS_TARGET, out CharacterBase focus)
                && focus != null && focus.IsAlive && owner.Perception.Knows(focus))
            {
                if (focus != current) Switch(ctx, focus, "Focus order");
                return BTNodeStatus.Success;
            }

            // 2. Hunter profile: always pursue the lowest-HP enemy it knows of
            if (ctx.TryGetData(BTContext.KEY_HUNTER, out bool hunter) && hunter)
            {
                CharacterBase weakest = null;
                float lowest = float.MaxValue;
                foreach (var e in known)
                {
                    if (e == null || !e.IsAlive) continue;
                    float hp = e.GetHealthPercentage();
                    if (hp < lowest) { lowest = hp; weakest = e; }
                }
                if (weakest != null && weakest != current) Switch(ctx, weakest, "Hunter: lowest HP");
                return weakest != null ? BTNodeStatus.Success : BTNodeStatus.Failure;
            }

            // 3. Threat score
            var best = ThreatScorer.GetHighestThreat(owner, known, owner.GetTeam(), out float score);
            if (best == null) return BTNodeStatus.Failure;
            if (best != current) Switch(ctx, best, $"Threat score {score:F0}");
            return BTNodeStatus.Success;
        }

        private static void Switch(BTContext ctx, CharacterBase target, string reason)
        {
            var old = ctx.GetTarget();
            ctx.SetTarget(target);
            OnTargetSwitched?.Invoke(ctx.Owner, old, target, reason);

            // Enemy coordination (GDD 8.4.1): announce the new target to nearby team-mates
            if (target != null)
                TeamCoordination.AnnounceTarget(ctx, target);
        }
    }

    /// <summary>Move until within range of the current target.</summary>
    public class BTTask_MoveToTarget : BTNode
    {
        private readonly float _acceptableRange;

        public BTTask_MoveToTarget(float acceptableRange = 15f) : base("MoveToTarget")
        {
            _acceptableRange = acceptableRange;
        }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            if (ctx.Owner.GetDistanceToTarget(target) <= _acceptableRange)
            {
                ctx.Owner.StopMoving();
                return BTNodeStatus.Success;
            }

            ctx.Owner.MoveTo(ctx.Owner.Perception.GetLastKnownPosition(target));
            return BTNodeStatus.Running;
        }
    }

    /// <summary>Move to a Vector3 stored on the blackboard.</summary>
    public class BTTask_MoveToKey : BTNode
    {
        private readonly string _key;
        private readonly float _tolerance;

        public BTTask_MoveToKey(string key, float tolerance = 1f) : base($"MoveTo[{key}]")
        {
            _key = key;
            _tolerance = tolerance;
        }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            if (!ctx.TryGetData(_key, out Vector3 point)) return BTNodeStatus.Failure;
            if (Vector3.Distance(ctx.Owner.transform.position, point) <= _tolerance)
            {
                ctx.Owner.StopMoving();
                return BTNodeStatus.Success;
            }
            ctx.Owner.MoveTo(point);
            return BTNodeStatus.Running;
        }
    }

    public class BTTask_FaceTarget : BTNode
    {
        public BTTask_FaceTarget() : base("FaceTarget") { }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;
            ctx.Owner.FaceTowards(target.transform.position);
            return BTNodeStatus.Success;
        }
    }

    /// <summary>Shared firing rule: only shoot what you can actually see, within weapon range.</summary>
    public static class BTCombat
    {
        public static bool CanShoot(BTContext ctx, out CharacterBase target, out WeaponComponent weapon)
        {
            target = ctx.GetTarget();
            weapon = ctx.Owner.GetComponent<WeaponComponent>();
            if (!PlayerCharacter.CombatAllowed || target == null || weapon == null || !target.IsAlive) return false;
            // Acquired = in sight long enough to have reacted (PerceptionComponent reaction model)
            if (!ctx.Owner.Perception.IsAcquired(target) || !ctx.Owner.HasLOS(target)) return false;
            return ctx.Owner.GetDistanceToTarget(target) <= weapon.Profile.range;
        }

        /// <summary>
        /// Engage if possible: hands the target to the AIShooter, which fires in bursts at the
        /// weapon's own rate. Returns true while engaging.
        /// </summary>
        public static bool TryFire(BTContext ctx, float accuracyMultiplier = 1f)
        {
            if (!CanShoot(ctx, out var target, out var weapon)) return false;
            var shooter = ctx.Owner.GetComponent<AI.Combat.AIShooter>();
            if (shooter == null) return weapon.TryFireAt(target, accuracyMultiplier);
            ctx.Owner.SetCrouched(false);
            shooter.Engage(target, accuracyMultiplier);
            return true;
        }
    }

    /// <summary>Fire the weapon at the target if it is visible and in range. Running while engaged.</summary>
    public class BTTask_FireAtTarget : BTNode
    {
        private readonly float _accuracy;

        public BTTask_FireAtTarget(float accuracyMultiplier = 1f) : base("FireAtTarget")
        {
            _accuracy = accuracyMultiplier;
        }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            if (!BTCombat.CanShoot(ctx, out _, out _)) return BTNodeStatus.Failure;
            BTCombat.TryFire(ctx, _accuracy);
            return BTNodeStatus.Running;
        }
    }

    /// <summary>
    /// Self-preservation (GDD 8.2.1 Retreating): move to cover away from the threat via
    /// SpatialQuery, falling back to straight-line distance if no cover exists.
    /// </summary>
    public class BTTask_Retreat : BTNode
    {
        private readonly float _fallbackDistance;
        private Vector3? _destination;

        public BTTask_Retreat(float fallbackDistance = 10f) : base("Retreat")
        {
            _fallbackDistance = fallbackDistance;
        }

        public override void OnEnter() => _destination = null;

        public override BTNodeStatus Tick(BTContext ctx)
        {
            var owner = ctx.Owner;
            if (_destination == null)
            {
                var threat = ctx.GetTarget();
                if (threat == null && owner.Perception.Known.Count > 0) threat = owner.Perception.Known[0];

                if (threat != null)
                {
                    var result = SpatialQuery.FindCover(owner, threat, owner.Perception.Known, 18f, 12f, 25f);
                    if (result.found)
                    {
                        _destination = result.point;
                        ctx.SetData(BTContext.KEY_COVER_OBJECT, result.cover);
                    }
                }

                if (_destination == null)
                {
                    Vector3 away = threat != null ? (owner.transform.position - threat.transform.position).normalized : -owner.transform.forward;
                    _destination = owner.transform.position + away * _fallbackDistance;
                }
            }

            owner.MoveTo(_destination.Value);
            BTCombat.TryFire(ctx, 0.6f); // suppressive fire while falling back (GDD 8.2.1)
            if (owner.HasReachedDestination(1f))
            {
                owner.StopMoving();
                if (ctx.TryGetData(BTContext.KEY_COVER_OBJECT, out CoverObject cover) && cover != null) owner.SetCover(cover);
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }
    }

    /// <summary>
    /// Support an ally with a heal-type ability: pick the ally in need, move to a safe heal position
    /// within range (SpatialQuery), then activate whichever heal ability is ready.
    /// Uses the real ability system, so cooldowns and Status.AbilityDisabled apply to AI too.
    /// </summary>
    public class BTTask_SupportAlly : BTNode
    {
        private readonly float _healRange;
        private readonly float _needThreshold;
        private Vector3? _healPosition;
        private float _requeryTime;

        public BTTask_SupportAlly(float healRange = 8f, float needThreshold = 0.5f) : base("SupportAlly")
        {
            _healRange = healRange;
            _needThreshold = needThreshold;
        }

        public override void OnEnter() => _healPosition = null;

        public override BTNodeStatus Tick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var tm = TeamManager.Instance;
            if (tm == null) return BTNodeStatus.Failure;

            var ally = FindAllyInNeed(ctx, tm);
            if (ally == null) return BTNodeStatus.Failure;
            owner.SetAllyNeed(ally);

            if (!owner.AbilitySystem.TryGetReadyAbilityOfType(GameplayTags.AbilityType_Heal, out var heal))
                return BTNodeStatus.Failure;

            float distance = Vector3.Distance(owner.transform.position, ally.transform.position);
            if (distance > _healRange * 0.85f)
            {
                if (_healPosition == null || Time.time > _requeryTime)
                {
                    _requeryTime = Time.time + 1f;
                    var result = SpatialQuery.FindHealPosition(owner, ally, ctx.GetTarget(), _healRange);
                    _healPosition = result.found ? result.point : ally.transform.position;
                }
                owner.MoveTo(_healPosition.Value);
                return BTNodeStatus.Running;
            }

            owner.StopMoving();
            owner.FaceTowards(ally.transform.position);
            return owner.AbilitySystem.TryActivateAbility(heal.abilityTag) ? BTNodeStatus.Success : BTNodeStatus.Failure;
        }

        private CharacterBase FindAllyInNeed(BTContext ctx, TeamManager tm)
        {
            var team = ctx.Owner.GetTeam();

            // Danger ping: the player is the patient
            if (ctx.IsTimerActive(BTContext.TIMER_DANGER))
            {
                var player = tm.GetPlayer(team);
                if (player != null && player.IsAlive && player.GetHealthPercentage() < 0.95f) return player;
            }

            var lowest = tm.GetLowestHPAlly(team);
            return lowest != null && lowest.GetHealthPercentage() < _needThreshold ? lowest : null;
        }
    }

    /// <summary>Activate one specific ability (facing the target first if there is one).</summary>
    public class BTTask_UseAbility : BTNode
    {
        private readonly GameplayTag _abilityTag;

        public BTTask_UseAbility(GameplayTag abilityTag) : base($"Use[{abilityTag}]")
        {
            _abilityTag = abilityTag;
        }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            if (!PlayerCharacter.CombatAllowed) return BTNodeStatus.Failure;
            // AI abilities aim at CurrentTarget themselves (AbilityCombatUtils), so no facing step is needed
            return ctx.Owner.AbilitySystem.TryActivateAbility(_abilityTag) ? BTNodeStatus.Success : BTNodeStatus.Failure;
        }
    }

    /// <summary>
    /// Enemy coordination (GDD 8.4): focus fire announcements and approach-vector deconfliction.
    /// Message passing over the Gameplay Event channel; nobody holds references to anybody else.
    /// </summary>
    public static class TeamCoordination
    {
        public const float FocusFireComplianceChance = 0.4f;
        public const float FocusDuration = 4f;

        /// <summary>Raised whenever an AI broadcasts focus fire: (source, target, forced).</summary>
        public static event Action<AICharacterBase, CharacterBase, bool> OnFocusFireBroadcast;

        public static void AnnounceTarget(BTContext ctx, CharacterBase target)
        {
            var owner = ctx.Owner;
            var tm = TeamManager.Instance;
            if (tm == null || owner.GetTeam() != Team.Red) return; // player team takes orders via pings

            bool forced = ctx.TryGetData(BTContext.KEY_TACTICIAN, out bool tactician) && tactician;
            float radius = Director.CombatDirector.CoordinationRadiusFor(Team.Red);

            tm.SendGameplayEventToTeam(Team.Red, GameplayTags.Event_FocusFire,
                new GameplayEventData { instigator = owner, target = target, location = target.transform.position, magnitude = forced ? 1f : 0f },
                owner.transform.position, radius, exclude: owner);
            OnFocusFireBroadcast?.Invoke(owner, target, forced);
        }

        /// <summary>Receiver side: decide whether to redirect to an announced target.</summary>
        public static bool HandleFocusFire(BTContext ctx, GameplayEventData data)
        {
            var owner = ctx.Owner;
            var target = data.target;
            if (target == null || !target.IsAlive || target == ctx.GetTarget()) return false;

            bool forced = data.magnitude >= 1f; // Tactician: 100% compliance
            if (!forced)
            {
                var current = ctx.GetTarget();
                if (current != null && current.IsAlive)
                {
                    // Am I already on a higher-threat target? Then ignore.
                    float currentScore = ThreatScorer.ComputeScore(owner, current, owner.GetTeam());
                    float announcedScore = ThreatScorer.ComputeScore(owner, target, owner.GetTeam());
                    if (currentScore >= announcedScore) return false;
                }
                // TargetingPenalty (-40 for 2+ attackers) inside ThreatScorer already discourages a third
                if (UnityEngine.Random.value > FocusFireComplianceChance) return false;
            }

            ctx.SetData(BTContext.KEY_FOCUS_TARGET, target);
            ctx.SetTimer(BTContext.TIMER_FOCUS, FocusDuration);
            return true;
        }

        /// <summary>
        /// GDD 8.4.2: if another enemy approaches my target along nearly the same vector, the one
        /// with the higher instance id is rerouted into a flank. Returns true if this AI should flank.
        /// </summary>
        public static bool ShouldReroute(AICharacterBase owner, CharacterBase target)
        {
            var tm = TeamManager.Instance;
            if (tm == null || target == null) return false;

            Vector3 myApproach = Vector3.ProjectOnPlane(owner.transform.position - target.transform.position, Vector3.up).normalized;
            foreach (var ally in tm.GetAliveTeamMembers(owner.GetTeam()))
            {
                if (ally == owner || !(ally is AICharacterBase other) || other.CurrentTarget != target) continue;
                Vector3 theirs = Vector3.ProjectOnPlane(other.transform.position - target.transform.position, Vector3.up).normalized;
                if (Vector3.Angle(myApproach, theirs) < 25f && owner.GetInstanceID() > other.GetInstanceID())
                    return true;
            }
            return false;
        }
    }
}
