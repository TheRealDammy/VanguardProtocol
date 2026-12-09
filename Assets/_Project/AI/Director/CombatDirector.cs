using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Director
{
    /// <summary>
    /// Real-time pacing for the enemy team (GDD 8.6), inspired by Left 4 Dead's AI Director.
    /// It never commands individual AI. It only moves four parameters that enemy utility scoring
    /// and perception read, then announces the change as a Gameplay Event. Enemies react through
    /// their existing BT logic, which keeps the Director decoupled and the behaviour emergent.
    /// </summary>
    [DefaultExecutionOrder(-80)]
    public class CombatDirector : MonoBehaviour
    {
        public static CombatDirector Instance { get; private set; }

        [Header("Defaults (GDD 8.6.1)")]
        [SerializeField] private float _baseAggression = 0.6f;
        [SerializeField] private float _baseCoordinationRadius = 20f;
        [SerializeField] private float _baseAbilityUseFrequency = 1f;
        [SerializeField] private float _baseRetreatThreshold = 0.25f;

        [Header("Rules (GDD 8.6.2)")]
        [SerializeField] private float _pressureReleaseAmount = 0.15f;
        [SerializeField] private float _pressureReleaseDuration = 8f;
        [SerializeField] private float _quickDoubleKillWindow = 15f;
        [SerializeField] private float _quickDoubleKillBonus = 0.2f;
        [SerializeField] private float _finalPushTime = 240f;
        [SerializeField] private float _finalPushCoordinationRadius = 40f;

        public float AggressionLevel { get; private set; }
        public float CoordinationRadius { get; private set; }
        public float AbilityUseFrequency { get; private set; }
        public float RetreatThreshold { get; private set; }
        public bool FinalPushActive { get; private set; }
        public AdaptationPlan Plan { get; private set; } = AdaptationPlan.Default;

        /// <summary>(time, aggression) sampled every second for telemetry.</summary>
        public IReadOnlyList<Vector2> AggressionCurve => _curve;

        public event Action<string> OnDirectorChanged; // reason

        private float _permanentAggression;
        private float _pressureReleaseUntil;
        private float _struggleRetreatUntil;
        private float _lastRedEliminationTime = -999f;
        private float _sampleTimer;
        private readonly List<Vector2> _curve = new List<Vector2>();
        private CharacterBase _player;
        private bool _prePositioned;

        public static float CoordinationRadiusFor(Team team)
        {
            if (team == Team.Red && Instance != null) return Instance.CoordinationRadius;
            return 20f;
        }

        public static float AggressionFor(Team team)
        {
            if (team == Team.Red && Instance != null) return Instance.AggressionLevel;
            return 0.6f;
        }

        public static float AbilityFrequencyFor(Team team)
        {
            if (team == Team.Red && Instance != null) return Instance.AbilityUseFrequency;
            return 1f;
        }

        public static float RetreatThresholdFor(Team team)
        {
            if (team == Team.Red && Instance != null) return Instance.RetreatThreshold;
            return 0.25f;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;

            Plan = SessionPatternTracker.BuildPlan();
            _permanentAggression = _baseAggression * Plan.aggressionScale;
            CoordinationRadius = Mathf.Max(_baseCoordinationRadius, Plan.coordinationRadius);
            AbilityUseFrequency = _baseAbilityUseFrequency;
            RetreatThreshold = _baseRetreatThreshold;
            AggressionLevel = _permanentAggression;

            foreach (var reason in Plan.reasons)
                Debug.Log($"[CombatDirector] Adaptive AI: {reason}");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_player != null) _player.OnHealthChanged -= HandlePlayerHealthChanged;
            var msm = MatchStateManager.Instance;
            if (msm != null) msm.OnMatchStarted -= ApplyPrePosition;
            var tm = TeamManager.Instance;
            if (tm != null) tm.OnCharacterEliminated -= HandleEliminated;
        }

        private void Start()
        {
            var tm = TeamManager.Instance;
            if (tm == null) return;
            tm.OnCharacterEliminated += HandleEliminated;
            tm.OnCharacterRegistered += (c, t) => TryBindPlayer(c);
            foreach (var c in tm.GetTeamMembers(Team.Blue)) TryBindPlayer(c);

            var msm = MatchStateManager.Instance;
            if (msm != null)
            {
                msm.OnMatchStarted += ApplyPrePosition;
                if (msm.IsDeploying()) ApplyPrePosition();
            }
        }

        // Adaptive rule: the player keeps favouring a zone -> one enemy deploys there (soft counter).
        // Prefers a flexible role; never the sniper, who has its own high-ground logic.
        private void ApplyPrePosition()
        {
            if (Plan.prePositionZone == MapZone.None || _prePositioned) return;
            if (!ZoneVolume.TryGetZone(Plan.prePositionZone, out var zone)) return;
            var tm = TeamManager.Instance;
            if (tm == null) return;

            RoleAIController chosen = null;
            int bestRank = int.MaxValue;
            foreach (var member in tm.GetAliveTeamMembers(Team.Red))
            {
                var controller = member.GetComponent<RoleAIController>();
                if (controller == null || member.RoleTag == GameplayTags.Role_Sniper) continue;
                int rank = member.RoleTag == GameplayTags.Role_Saboteur || member.RoleTag == GameplayTags.Role_Assault ? 0
                         : member.RoleTag == GameplayTags.Role_Breacher ? 1 : 2;
                if (rank < bestRank) { bestRank = rank; chosen = controller; }
            }
            if (chosen == null) return;

            Vector3 point = zone.Centre;
            if (NavMesh.SamplePosition(point, out var hit, 6f, NavMesh.AllAreas)) point = hit.position;
            chosen.SetRallyPoint(point);
            _prePositioned = true;
            Debug.Log($"[CombatDirector] Adaptive AI: {chosen.name} pre-positions in {Plan.prePositionZone}");
        }

        private void TryBindPlayer(CharacterBase character)
        {
            if (_player != null || !(character is PlayerCharacter)) return;
            _player = character;
            _player.OnHealthChanged += HandlePlayerHealthChanged;
        }

        private void Update()
        {
            var msm = MatchStateManager.Instance;
            if (msm != null && !msm.IsInCombat()) return;

            float combatTime = msm != null ? msm.CombatTimer : Time.timeSinceLevelLoad;

            // Rule: match exceeds 4 minutes -> climactic final push
            if (!FinalPushActive && combatTime >= _finalPushTime)
            {
                FinalPushActive = true;
                CoordinationRadius = _finalPushCoordinationRadius;
                Announce("Final push: match passed 4 minutes");
            }

            Recalculate();

            _sampleTimer -= Time.deltaTime;
            if (_sampleTimer <= 0f)
            {
                _sampleTimer = 1f;
                _curve.Add(new Vector2(combatTime, AggressionLevel));
            }
        }

        private void Recalculate()
        {
            float aggression = _permanentAggression;
            if (Time.time < _pressureReleaseUntil) aggression -= _pressureReleaseAmount;
            if (FinalPushActive) aggression = 1f;
            AggressionLevel = Mathf.Clamp01(aggression);

            // Struggling player -> enemies disengage earlier
            RetreatThreshold = Time.time < _struggleRetreatUntil ? _baseRetreatThreshold + 0.1f : _baseRetreatThreshold;
        }

        // Rule: player HP < 30% -> aggression -0.15 for 8s (pressure release)
        private void HandlePlayerHealthChanged(float oldHp, float newHp)
        {
            if (_player == null || !_player.IsAlive) return;
            float max = _player.Attributes.maxHealth.CurrentValue;
            if (max <= 0f) return;

            bool crossedLow = oldHp / max >= 0.3f && newHp / max < 0.3f;
            if (!crossedLow) return;

            _pressureReleaseUntil = Time.time + _pressureReleaseDuration;
            _struggleRetreatUntil = Time.time + _pressureReleaseDuration;
            Announce("Pressure release: player below 30% HP");
        }

        // Rule: player's team kills 2 enemies < 15s apart -> surviving enemies +0.2 aggression
        private void HandleEliminated(CharacterBase character, Team team)
        {
            if (team != Team.Red) return;

            if (Time.time - _lastRedEliminationTime < _quickDoubleKillWindow)
            {
                _permanentAggression = Mathf.Clamp01(_permanentAggression + _quickDoubleKillBonus);
                Announce("Quick double elimination: remaining enemies become more aggressive");
            }
            _lastRedEliminationTime = Time.time;
        }

        private void Announce(string reason)
        {
            Recalculate();
            Debug.Log($"[CombatDirector] {reason} | Aggression {AggressionLevel:F2}, Coordination {CoordinationRadius:F0}m, Retreat {RetreatThreshold:P0}");
            OnDirectorChanged?.Invoke(reason);
            var tm = TeamManager.Instance;
            if (tm != null)
                tm.SendGameplayEventToTeam(Team.Red, GameplayTags.Event_DirectorChanged, new GameplayEventData { magnitude = AggressionLevel });
        }
    }
}
