using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Combat;
using VanguardProtocol.AI.Perception;
using VanguardProtocol.Systems;

namespace VanguardProtocol.Characters
{
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(AbilitySystemComponent))]
    public class AICharacterBase : CharacterBase
    {
        [Header("AI Config")]
        [Tooltip("Team used if nothing registers this character (MatchBootstrapper normally does).")]
        [SerializeField] private Team _team;
        [SerializeField] private float _turnSpeed = 10f;

        // -- Components --
        public NavMeshAgent Agent { get; private set; }
        public AIStateMachine StateMachine { get; private set; }
        public PerceptionComponent Perception { get; private set; }

        // -- Targeting --
        public CharacterBase CurrentTarget { get; private set; }
        public CharacterBase CurrentAllyNeed { get; private set; }

        private float _lastDamageTime = -999f;
        private CoverObject _currentCover;

        // -- Queried by scoring functions --
        public bool IsTakingDamage => Time.time - _lastDamageTime < 1.5f;
        public float TimeSinceDamaged => Time.time - _lastDamageTime;
        public bool IsInCover => Tags.HasTag(GameplayTags.State_InCover);
        public CoverObject CurrentCover => _currentCover;

        protected override void Awake()
        {
            base.Awake();

            Agent = GetComponent<NavMeshAgent>();
            StateMachine = GetComponent<AIStateMachine>();
            if (StateMachine == null) StateMachine = gameObject.AddComponent<AIStateMachine>();
            Perception = GetComponent<PerceptionComponent>();
            if (Perception == null) Perception = gameObject.AddComponent<PerceptionComponent>();

            Agent.speed = Attributes.moveSpeed.CurrentValue;
            Attributes.moveSpeed.OnValueChanged += (_, newValue) => Agent.speed = newValue * _speedMultiplier;
        }

        private void Start()
        {
            Agent.speed = Attributes.moveSpeed.CurrentValue;
            OnDamageTaken += (_, _) => _lastDamageTime = Time.time;

            // Fallback registration for scenes without a MatchBootstrapper
            if (TeamManager.Instance != null && !TeamManager.Instance.TryGetTeam(this, out _))
                TeamManager.Instance.RegisterCharacter(this, _team);
        }

        private void LateUpdate()
        {
            if (!IsAlive || Agent == null || !Agent.enabled) return;

            // While engaged, face the target and strafe; otherwise face the direction of travel.
            bool faceTarget = CurrentTarget != null && CurrentTarget.IsAlive && StateMachine != null
                              && !StateMachine.IsInState(AIStateType.Idle) && !StateMachine.IsInState(AIStateType.Retreating);
            Agent.updateRotation = !faceTarget;

            if (faceTarget) FaceTowards(CurrentTarget.transform.position);
        }

        public void FaceTowards(Vector3 point)
        {
            Vector3 dir = point - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), _turnSpeed * Time.deltaTime);
        }

        // -- Navigation --

        public bool CanMove => IsAlive && Agent != null && Agent.enabled && Agent.isOnNavMesh
                               && !Tags.HasTag(GameplayTags.Status_Staggered)
                               && !Tags.HasTag(GameplayTags.State_Charging);

        public void MoveTo(Vector3 destination)
        {
            _via = null;
            SetAgentDestination(destination);
        }

        /// <summary>
        /// Two-leg move: through <paramref name="via"/>, then on to <paramref name="destination"/>.
        /// Bends routes (flanks, curved approaches) instead of walking the straight NavMesh line.
        /// </summary>
        public void MoveToVia(Vector3 via, Vector3 destination)
        {
            if (_via.HasValue && (_finalDestination - destination).sqrMagnitude < 0.25f) return; // already on it
            LastCurvedDestination = destination;
            _via = via;
            _finalDestination = destination;
            SetAgentDestination(via);
        }

        public bool IsTravellingVia => _via.HasValue;
        /// <summary>Destination of the last bent route, so a route is only bent once.</summary>
        public Vector3? LastCurvedDestination { get; private set; }
        public Vector3 FinalDestination => _via.HasValue ? _finalDestination : (Agent != null && Agent.hasPath ? Agent.destination : transform.position);

        /// <summary>Multiplier on the MoveSpeed attribute (sprinting between cover, walking while firing).</summary>
        public void SetSpeedMultiplier(float multiplier)
        {
            _speedMultiplier = Mathf.Clamp(multiplier, 0.2f, 2f);
            if (Agent != null) Agent.speed = Attributes.moveSpeed.CurrentValue * _speedMultiplier;
        }

        private void SetAgentDestination(Vector3 destination)
        {
            if (!CanMove) return;
            Agent.isStopped = false;
            if (!Agent.hasPath || (Agent.destination - destination).sqrMagnitude > 0.25f)
                Agent.SetDestination(destination);
        }

        private Vector3? _via;
        private Vector3 _finalDestination;
        private float _speedMultiplier = 1f;

        protected override void Update()
        {
            base.Update();
            if (!IsAlive || Agent == null || !Agent.enabled || !Agent.isOnNavMesh) return;

            // Second leg of a MoveToVia
            if (_via.HasValue && !Agent.pathPending && (Agent.remainingDistance < 1.5f || (transform.position - _via.Value).sqrMagnitude < 2.25f))
            {
                _via = null;
                SetAgentDestination(_finalDestination);
            }

            bool moving = Agent.velocity.sqrMagnitude > 0.5f;

            // You can't stay crouched while running between positions
            if (moving && IsCrouched) SetCrouched(false);

            // Cover tag follows the body, not the behaviour: leaving the cover clears it
            if (_currentCover != null && moving && !_currentCover.Bounds.Contains(transform.position)
                && Vector3.Distance(_currentCover.Bounds.ClosestPoint(transform.position), transform.position) > 2.5f)
                SetCover(null);
        }

        public void StopMoving()
        {
            _via = null;
            if (Agent == null || !Agent.enabled || !Agent.isOnNavMesh) return;
            Agent.isStopped = true;
            Agent.ResetPath();
        }

        public bool HasReachedDestination(float threshold = 0.5f)
        {
            if (Agent == null || !Agent.enabled || !Agent.isOnNavMesh) return true;
            if (Agent.pathPending) return false;
            return !Agent.hasPath || Agent.remainingDistance <= Mathf.Max(threshold, Agent.stoppingDistance);
        }

        public float GetDistanceToTarget(Vector3 point) => Vector3.Distance(transform.position, point);

        public float GetDistanceToTarget(CharacterBase other)
        {
            if (other == null) return float.MaxValue;
            return Vector3.Distance(transform.position, other.transform.position);
        }

        // -- Cover bookkeeping (SpatialQuery uses this for the occupancy penalty) --

        public void SetCover(CoverObject cover)
        {
            _currentCover = cover;
            if (cover != null) Tags.AddTag(GameplayTags.State_InCover);
            else Tags.RemoveTag(GameplayTags.State_InCover);
        }

        // -- Targeting --

        public void SetTarget(CharacterBase target)
        {
            CurrentTarget = target;
            if (TeamManager.Instance != null)
                TeamManager.Instance.SetCharcterTarget(this, target);
        }

        public void ClearTarget() => SetTarget(null);

        public void SetAllyNeed(CharacterBase ally) => CurrentAllyNeed = ally;

        // -- Line of Sight --

        public bool HasLOS(CharacterBase target) => AbilityCombatUtils.HasLineOfSight(AimPoint, target);

        public Team GetTeam()
        {
            if (TeamManager.Instance != null && TeamManager.Instance.TryGetTeam(this, out var team)) return team;
            return _team;
        }

        public void SetDefaultTeam(Team team) => _team = team;

        protected override void OnDeathVisuals()
        {
            if (Agent != null)
            {
                if (Agent.enabled && Agent.isOnNavMesh) Agent.isStopped = true;
                Agent.enabled = false; // stop the agent snapping the body back onto the NavMesh
            }
            SetTarget(null);
            base.OnDeathVisuals();
        }
    }
}
