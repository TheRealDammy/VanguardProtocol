using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Combat;
using VanguardProtocol.AI.Perception;
using VanguardProtocol.AI.Squads;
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
    public abstract partial class RoleAIController : MonoBehaviour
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
            _shooter = GetOrAdd<AIShooter>();

            var kit = GetComponent<RoleAbilityKit>();
            if (kit == null)
            {
                kit = gameObject.AddComponent<RoleAbilityKit>();
                kit.SetRole(Role);
            }
        }

        protected virtual void Start()
        {
            _squad = SquadCoordinator.For(_ai.GetTeam());
            if (_squad != null) _squad.Add(_ai);
            PerceptionComponent.OnEnemyAcquired += HandleEnemyAcquired;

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
            PerceptionComponent.OnEnemyAcquired -= HandleEnemyAcquired;
            if (_squad != null) _squad.Remove(_ai);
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
            RegisterCombatActions(); // Fight, TakeCover, Flank, Push, Suppress (RoleAIController.Combat.cs)

            if (_ai.AbilitySystem != null)
            {
                RegisterAction(UtilityActionType.HealAlly, "HealAlly",
                    CommonScoringFunctions.HealAlly,
                    new BTTask_SupportAlly(HealRange, 0.6f));
            }

            _utility.enabled = true;
            if (_logUtilityScores) Debug.Log($"[{name}] Utility logging enabled");
        }

        private void HandleEnemyAcquired(AICharacterBase observer, CharacterBase enemy)
        {
            if (observer != _ai || _squad == null) return;
            // First eyes on in the squad calls it
            if (_squad.EngagedCount <= 1) Callouts.Say(_ai, CalloutType.Contact);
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
            else if (eventTag == GameplayTags.Event_CoverMe && data.target != null)
            {
                // A squad-mate is moving or reloading: keep its target's head down
                if (_ai.Perception.Knows(data.target))
                {
                    ctx.SetData(BTContext.KEY_FOCUS_TARGET, data.target);
                    ctx.SetTimer(BTContext.TIMER_FOCUS, 3f);
                    ctx.SetTimer(TIMER_COVER_ME, 3f);
                    _utility.EvaluateNow();
                }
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
