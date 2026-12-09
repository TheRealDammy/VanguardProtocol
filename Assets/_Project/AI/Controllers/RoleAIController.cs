using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Utility;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>Named enemy behaviours layered on top of any role (GDD 5.2.2).</summary>
    public enum SpecialAIProfile
    {
        None,
        Hunter,    // ignores cover, pursues the lowest-HP enemy, long memory
        Tactician, // +15% ATK aura, forced focus fire, calls the retreat after two losses
        Ghost      // stealth hit-and-run; breaks off when spotted
    }

    /// <summary>
    /// Shared AI controller for every role. Builds the Utility action set and the matching BT
    /// subtrees, plugs them into the common root and handles Gameplay Events (pings, focus fire,
    /// retreat calls, cover destruction). Role subclasses only add biases and ability scoring.
    /// </summary>
    [RequireComponent(typeof(AICharacterBase))]
    public abstract class RoleAIController : MonoBehaviour
    {
        [Header("Behaviour")]
        [SerializeField] protected SpecialAIProfile _specialProfile = SpecialAIProfile.None;
        [SerializeField] protected bool _logUtilityScores = false;

        protected AICharacterBase _ai;
        protected BehaviourTree _bt;
        protected UtilityEvaluator _utility;
        protected WeaponComponent _weapon;

        protected BTContext Ctx => _bt != null ? _bt.Context : null;
        public SpecialAIProfile SpecialProfile => _specialProfile;

        private readonly Dictionary<string, BTNode> _dispatch = new Dictionary<string, BTNode>();
        private Vector3? _pendingRally;
        private float _coordinationTimer;
        private float _auraTimer;
        private int _alliesLost;
        private GameplayEffect _commandedEffect;

        protected const string TIMER_NO_COVER = "Timer.NoCover";
        protected const string TIMER_PEEK_COOLDOWN = "Timer.PeekCooldown";
        protected const string TIMER_REPOSITIONED = "Timer.Repositioned";

        // -- Role definition --
        protected abstract CharacterRole Role { get; }
        protected virtual bool IsSupportRole => false;
        protected virtual bool HoldsCloseRange => false;   // assault doesn't back off at short range
        protected virtual float AttackBias => 0f;
        protected virtual float CoverBias => 0f;
        protected virtual float FlankBias => 0f;
        protected virtual float HealRange => 8f;
        protected float PreferredRange => _weapon != null ? _weapon.Profile.preferredRange : 15f;

        /// <summary>Register role abilities with <see cref="RegisterAbility"/> and any extra actions.</summary>
        protected abstract void RegisterRoleActions();

        // ------------------------------------------------------------------ Lifecycle

        protected virtual void Awake()
        {
            _ai = GetComponent<AICharacterBase>();
            // Explicit checks, not '??': in the Editor a missing GetComponent returns a fake-null
            // object that the null-coalescing operator treats as valid.
            _bt = GetOrAdd<BehaviourTree>();
            _utility = GetOrAdd<UtilityEvaluator>();
            _weapon = GetOrAdd<WeaponComponent>();

            var kit = GetComponent<RoleAbilityKit>();
            if (kit == null)
            {
                kit = gameObject.AddComponent<RoleAbilityKit>();
                kit.SetRole(Role);
            }
        }

        protected virtual void Start()
        {
            RegisterCommonActions();
            RegisterRoleActions();

            _bt.Initialize(_ai, BTBuilder_Common.BuildRoot(new BTNode_UtilityDispatch(_dispatch)));

            if (_pendingRally.HasValue) Ctx.SetData(BTContext.KEY_RALLY_POINT, _pendingRally.Value);
            ApplySpecialProfile();

            if (_ai.AbilitySystem != null) _ai.AbilitySystem.OnGameplayEvent += HandleGameplayEvent;
            CoverObject.OnCoverDestroyed += HandleCoverDestroyed;
            _ai.OnKill += HandleKill;
        }

        protected virtual void OnDestroy()
        {
            CoverObject.OnCoverDestroyed -= HandleCoverDestroyed;
            if (TeamManager.Instance != null) TeamManager.Instance.OnTargetChanged -= HandleTacticianTargetChanged;
            if (_ai == null) return;
            if (_ai.AbilitySystem != null) _ai.AbilitySystem.OnGameplayEvent -= HandleGameplayEvent;
            _ai.OnKill -= HandleKill;
        }

        protected virtual void Update()
        {
            if (Ctx == null || !_ai.IsAlive) return;

            // Flanking coordination (GDD 8.4.2), enemy team only
            _coordinationTimer -= Time.deltaTime;
            if (_coordinationTimer <= 0f)
            {
                _coordinationTimer = 2f;
                if (_ai.GetTeam() == Team.Red && TeamCoordination.ShouldReroute(_ai, Ctx.GetTarget()))
                    Ctx.SetTimer(BTContext.TIMER_FORCE_FLANK, 5f);
            }

            if (_specialProfile == SpecialAIProfile.Tactician) TickTacticianAura();
            if (_specialProfile == SpecialAIProfile.Ghost) TickGhost();
        }

        // ------------------------------------------------------------------ Public API

        /// <summary>Deployment / adaptive pre-position point. Safe to call before Start.</summary>
        public void SetRallyPoint(Vector3 point)
        {
            _pendingRally = point;
            if (Ctx != null) Ctx.SetData(BTContext.KEY_RALLY_POINT, point);
        }

        public void SetSpecialProfile(SpecialAIProfile profile) => _specialProfile = profile;

        // ------------------------------------------------------------------ Registration helpers

        protected void RegisterAction(UtilityActionType type, string id, Func<BTContext, float> scorer, BTNode subtree)
        {
            _utility.RegisterAction(new ScoredAction(type, id, scorer));
            _dispatch[id] = subtree;
        }

        /// <summary>Register an ability as a utility action. <paramref name="context"/> adds to the base 40.</summary>
        protected void RegisterAbility(string id, GameplayTag abilityTag, Func<BTContext, float> context, BTNode customSubtree = null)
        {
            RegisterAction(UtilityActionType.UseAbility, id,
                ctx => CommonScoringFunctions.UseAbility(ctx, abilityTag, context),
                customSubtree ?? new BTTask_UseAbility(abilityTag));
        }

        private void RegisterCommonActions()
        {
            RegisterAction(UtilityActionType.AttackEnemy, "Attack",
                ctx => CommonScoringFunctions.AttackEnemy(ctx) + AttackBias,
                new BTAction("Attack", AttackTick));

            RegisterAction(UtilityActionType.TakeCover, "TakeCover",
                ctx =>
                {
                    if (_specialProfile == SpecialAIProfile.Hunter) return 0f; // ignores cover entirely
                    float s = CommonScoringFunctions.TakeCover(ctx) + CoverBias;
                    return ctx.IsTimerActive(TIMER_NO_COVER) ? s * 0.3f : s;
                },
                new BTAction("TakeCover", CoverTick));

            RegisterAction(UtilityActionType.FlankEnemy, "Flank",
                ctx => CommonScoringFunctions.FlankEnemy(ctx, IsSupportRole) + FlankBias,
                new BTAction("Flank", FlankTick));

            RegisterAction(UtilityActionType.Reposition, "Reposition",
                ctx => ctx.IsTimerActive(TIMER_REPOSITIONED) ? 0f : CommonScoringFunctions.Reposition(ctx),
                new BTAction("Reposition", RepositionTick));

            if (_ai.AbilitySystem != null)
            {
                RegisterAction(UtilityActionType.HealAlly, "HealAlly",
                    CommonScoringFunctions.HealAlly,
                    new BTTask_SupportAlly(HealRange, 0.6f));
            }

            _utility.enabled = true;
            if (_logUtilityScores) Debug.Log($"[{name}] Utility logging enabled");
        }

        // ------------------------------------------------------------------ Common subtrees

        /// <summary>Shoot what you can see; hold preferred range; strafe so you are not a statue.</summary>
        protected BTNodeStatus AttackTick(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;
            if (!ctx.Owner.StateMachine.IsInState(AIStateType.Engaging)) ctx.Owner.StateMachine.TransitionTo(AIStateType.Engaging);

            if (!BTCombat.CanShoot(ctx, out _, out _))
            {
                ctx.Owner.MoveTo(ctx.Owner.Perception.GetLastKnownPosition(target));
                return BTNodeStatus.Running;
            }

            BTCombat.TryFire(ctx);

            float dist = ctx.Owner.GetDistanceToTarget(target);
            if (dist > PreferredRange * 1.25f)
            {
                ctx.Owner.MoveTo(target.transform.position);
            }
            else if (!HoldsCloseRange && dist < PreferredRange * 0.5f)
            {
                Vector3 away = (ctx.Owner.transform.position - target.transform.position).normalized;
                ctx.Owner.MoveTo(SampleNavMesh(ctx.Owner.transform.position + away * 4f));
            }
            else if (!ctx.IsTimerActive(BTContext.TIMER_STRAFE))
            {
                Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - ctx.Owner.transform.position, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, toTarget) * (UnityEngine.Random.value > 0.5f ? 1f : -1f);
                ctx.SetData(BTContext.KEY_STRAFE_POINT, SampleNavMesh(ctx.Owner.transform.position + side * UnityEngine.Random.Range(2f, 4f)));
                ctx.SetTimer(BTContext.TIMER_STRAFE, UnityEngine.Random.Range(1.2f, 2.4f));
                ctx.Owner.MoveTo(ctx.TryGetData<Vector3>(BTContext.KEY_STRAFE_POINT));
            }
            return BTNodeStatus.Running;
        }

        /// <summary>SpatialQuery cover (re-evaluated every 2s), then peek-and-fire from it.</summary>
        protected BTNodeStatus CoverTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            bool stale = !ctx.TryGetData(BTContext.KEY_COVER_QUERY_TIME, out float queried) || Time.time - queried > 2f;
            if (!ctx.HasData(BTContext.KEY_COVER_POINT) || stale)
            {
                var result = SpatialQuery.FindCover(owner, target, owner.Perception.Known, 15f, PreferredRange * 0.6f, PreferredRange * 1.2f);
                ctx.SetData(BTContext.KEY_COVER_QUERY_TIME, Time.time);
                if (!result.found)
                {
                    ctx.SetTimer(TIMER_NO_COVER, 3f);
                    return BTNodeStatus.Failure;
                }
                ctx.SetData(BTContext.KEY_COVER_POINT, result.point);
                ctx.SetData(BTContext.KEY_COVER_OBJECT, result.cover);
            }

            Vector3 coverPoint = ctx.TryGetData<Vector3>(BTContext.KEY_COVER_POINT);
            if (Vector3.Distance(owner.transform.position, coverPoint) > 1f && !ctx.IsTimerActive(BTContext.TIMER_PEEK))
            {
                owner.MoveTo(coverPoint);
                BTCombat.TryFire(ctx, 0.6f);
                return BTNodeStatus.Running;
            }

            if (!owner.IsInCover) owner.SetCover(ctx.TryGetData<CoverObject>(BTContext.KEY_COVER_OBJECT));

            if (BTCombat.TryFire(ctx)) return BTNodeStatus.Running;

            // Peek: step 0.9m sideways for a moment to reacquire a sightline, then tuck back in
            if (!ctx.IsTimerActive(BTContext.TIMER_PEEK) && !ctx.IsTimerActive(TIMER_PEEK_COOLDOWN))
            {
                Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - coverPoint, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, toTarget) * (UnityEngine.Random.value > 0.5f ? 0.9f : -0.9f);
                ctx.SetData(BTContext.KEY_STRAFE_POINT, SampleNavMesh(coverPoint + side));
                ctx.SetTimer(BTContext.TIMER_PEEK, 1.2f);
                ctx.SetTimer(TIMER_PEEK_COOLDOWN, 3.5f);
            }

            owner.MoveTo(ctx.IsTimerActive(BTContext.TIMER_PEEK) ? ctx.TryGetData<Vector3>(BTContext.KEY_STRAFE_POINT) : coverPoint);
            return BTNodeStatus.Running;
        }

        protected BTNodeStatus FlankTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            if (!ctx.TryGetData(BTContext.KEY_FLANK_POINT, out Vector3 flank))
            {
                var result = SpatialQuery.FindFlankPoint(owner, target, Mathf.Clamp(PreferredRange, 6f, 18f));
                if (!result.found)
                {
                    ctx.SetTimer(BTContext.TIMER_FLANKED, 4f);
                    return BTNodeStatus.Failure;
                }
                flank = result.point;
                ctx.SetData(BTContext.KEY_FLANK_POINT, flank);
            }

            owner.StateMachine.TransitionTo(AIStateType.Flanking);
            owner.MoveTo(flank);
            BTCombat.TryFire(ctx, 0.8f);

            if (Vector3.Distance(owner.transform.position, flank) <= 1.5f)
            {
                owner.StateMachine.TransitionTo(AIStateType.Engaging);
                ctx.ClearData(BTContext.KEY_FLANK_POINT);
                ctx.ClearTimer(BTContext.TIMER_FORCE_FLANK);
                ctx.SetTimer(BTContext.TIMER_FLANKED, 6f);
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }

        protected BTNodeStatus RepositionTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            if (!ctx.TryGetData(BTContext.KEY_STRAFE_POINT, out Vector3 point) || !ctx.IsTimerActive(BTContext.TIMER_STRAFE))
            {
                var result = SpatialQuery.FindCover(owner, target, owner.Perception.Known, 15f, PreferredRange * 0.6f, PreferredRange * 1.2f);
                point = result.found && Vector3.Distance(result.point, owner.transform.position) > 3f
                    ? result.point
                    : SampleNavMesh(owner.transform.position + owner.transform.right * (UnityEngine.Random.value > 0.5f ? 4f : -4f));
                ctx.SetData(BTContext.KEY_STRAFE_POINT, point);
                ctx.SetTimer(BTContext.TIMER_STRAFE, 4f);
                ctx.InvalidateCover();
            }

            owner.MoveTo(point);
            BTCombat.TryFire(ctx, 0.8f);
            if (Vector3.Distance(owner.transform.position, point) <= 1.2f)
            {
                ctx.SetTimer(TIMER_REPOSITIONED, 5f);
                ctx.ClearTimer(BTContext.TIMER_STRAFE);
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }

        private T GetOrAdd<T>() where T : Component
        {
            var component = GetComponent<T>();
            if (component == null) component = gameObject.AddComponent<T>();
            return component;
        }

        protected static Vector3 SampleNavMesh(Vector3 point)
        {
            return NavMesh.SamplePosition(point, out NavMeshHit hit, 2f, NavMesh.AllAreas) ? hit.position : point;
        }

        // ------------------------------------------------------------------ Gameplay Events

        protected virtual void HandleGameplayEvent(GameplayTag eventTag, GameplayEventData data)
        {
            var ctx = Ctx;
            if (ctx == null || !_ai.IsAlive) return;

            if (eventTag == GameplayTags.Event_FocusFire)
            {
                if (TeamCoordination.HandleFocusFire(ctx, data)) _utility.EvaluateNow();
            }
            else if (eventTag == GameplayTags.Event_PingEnemy && data.target != null)
            {
                _ai.Perception.ReportEnemy(data.target, data.location);
                ctx.SetData(BTContext.KEY_FOCUS_TARGET, data.target);
                ctx.SetTimer(BTContext.TIMER_FOCUS, 5f); // GDD 6.2: prioritise the pinged enemy for 5s
                _utility.EvaluateNow();
            }
            else if (eventTag == GameplayTags.Event_PingPosition)
            {
                ctx.SetData(BTContext.KEY_PING_POSITION, SampleNavMesh(data.location));
                ctx.SetTimer(BTContext.TIMER_PING_MOVE, 12f);
            }
            else if (eventTag == GameplayTags.Event_PingDanger)
            {
                ctx.SetTimer(BTContext.TIMER_DANGER, 4f); // GDD 6.2: Aid Player for 4s
                // Non-healers help by turning on whoever is attacking the player
                var player = data.instigator;
                var attackers = TeamManager.Instance != null && player != null ? TeamManager.Instance.GetAttackersOf(player) : null;
                if (attackers != null && attackers.Count > 0)
                {
                    _ai.Perception.ReportEnemy(attackers[0], attackers[0].transform.position);
                    ctx.SetData(BTContext.KEY_FOCUS_TARGET, attackers[0]);
                    ctx.SetTimer(BTContext.TIMER_FOCUS, 4f);
                }
                _utility.EvaluateNow();
            }
            else if (eventTag == GameplayTags.Event_RetreatCalled)
            {
                ctx.SetTimer(BTContext.TIMER_RETREAT, BTBuilder_Common.RetreatDuration);
            }
            else if (eventTag == GameplayTags.Event_Reposition)
            {
                if (data.target != null && data.target == ctx.GetTarget()) ctx.SetTimer(BTContext.TIMER_FORCE_FLANK, 5f);
                _utility.EvaluateNow();
            }
            else if (eventTag == GameplayTags.Event_DirectorChanged)
            {
                _utility.EvaluateNow();
            }
            else if (eventTag == GameplayTags.Event_CharacterEliminated && _specialProfile == SpecialAIProfile.Tactician)
            {
                // GDD 5.2.2: the Tactician calls a retreat if two allies are eliminated
                if (data.target != _ai && ++_alliesLost == 2)
                {
                    TeamManager.Instance?.SendGameplayEventToTeam(_ai.GetTeam(), GameplayTags.Event_RetreatCalled,
                        new GameplayEventData { instigator = _ai, location = _ai.transform.position });
                    Debug.Log($"[Tactician] {_ai.DisplayName} called a retreat");
                }
            }
        }

        private void HandleCoverDestroyed(CoverObject cover, Vector3 position)
        {
            var ctx = Ctx;
            if (ctx == null) return;
            bool mine = ctx.TryGetData(BTContext.KEY_COVER_OBJECT, out CoverObject current) && current == cover;
            bool near = ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 p) && (p - position).sqrMagnitude < 16f;
            if (!mine && !near && _ai.CurrentCover != cover) return;

            ctx.InvalidateCover(); // GDD 8.3.2: immediately re-query
            _utility.EvaluateNow();
        }

        private void HandleKill(CharacterBase victim) => OnScoredKill(victim);

        protected virtual void OnScoredKill(CharacterBase victim) { }

        // ------------------------------------------------------------------ Special profiles

        private void ApplySpecialProfile()
        {
            switch (_specialProfile)
            {
                case SpecialAIProfile.Hunter:
                    Ctx.SetData(BTContext.KEY_HUNTER, true);
                    _ai.Perception.MemoryDuration = 20f; // tracks last known positions far longer
                    break;
                case SpecialAIProfile.Tactician:
                    Ctx.SetData(BTContext.KEY_TACTICIAN, true);
                    _commandedEffect = GameplayEffect.Create("Tactician_Commanded", EffectDurationType.Duration, 1f)
                        .GrantingTag(GameplayTags.Status_Commanded);
                    if (TeamManager.Instance != null) TeamManager.Instance.OnTargetChanged += HandleTacticianTargetChanged;
                    break;
            }
        }

        private void TickTacticianAura()
        {
            _auraTimer -= Time.deltaTime;
            if (_auraTimer > 0f) return;
            _auraTimer = 0.5f;
            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(_ai, _ai.transform.position, 10f))
                if (ally != _ai) ally.AbilitySystem?.ApplyEffect(_commandedEffect, _ai);
        }

        // Tactician "issues orders": when its own target changes, team-mates on that target spread out
        private void HandleTacticianTargetChanged(CharacterBase character, CharacterBase newTarget)
        {
            if (character != _ai || newTarget == null || !_ai.IsAlive) return;
            TeamManager.Instance?.SendGameplayEventToTeam(_ai.GetTeam(), GameplayTags.Event_Reposition,
                new GameplayEventData { instigator = _ai, target = newTarget, location = newTarget.transform.position },
                _ai.transform.position, Director.CombatDirector.CoordinationRadiusFor(_ai.GetTeam()), exclude: _ai);
        }

        // Ghost: spotted (marked) -> break off completely, re-stealth, reset
        private void TickGhost()
        {
            var ctx = Ctx;
            if (!_ai.Tags.HasTag(GameplayTags.Status_Marked) || ctx.IsTimerActive(BTContext.TIMER_DISENGAGE)) return;
            ctx.SetTimer(BTContext.TIMER_DISENGAGE, 6f);
            ctx.SetTimer(BTContext.TIMER_RETREAT, 5f);
            ctx.SetTarget(null);
            _ai.AbilitySystem.TryActivateAbility(GameplayTags.Ability_Sable_GhostStep);
        }

    }
}
