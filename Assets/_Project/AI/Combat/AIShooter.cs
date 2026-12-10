using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Combat
{
    /// <summary>
    /// The AI's trigger finger. Behaviour (BT/Utility) only states an intent: "shoot this target"
    /// or "suppress that point" for the next moment. This component turns intent into fire at the
    /// weapon's own rate, independent of the BT tick:
    ///
    ///   Bursts        fire N rounds, pause, repeat (per-weapon tuning)
    ///   Aim settle    accuracy ramps up the longer the same target stays in sight: first shots
    ///                 at a target that just appeared mostly miss, sustained exposure gets punished
    ///   Penalties     moving, suppressed, blinded
    ///   Reloads       automatic on empty, tactical when safe; both shout for cover
    /// </summary>
    [RequireComponent(typeof(AICharacterBase))]
    public class AIShooter : MonoBehaviour
    {
        [SerializeField] private float _intentDuration = 0.25f;
        [Tooltip("Accuracy multiplier on the first shot at a newly sighted target.")]
        [SerializeField] private float _unsettledAccuracy = 0.45f;
        [SerializeField] private float _movingAccuracy = 0.65f;
        [SerializeField] private float _suppressedAccuracy = 0.6f;

        private AICharacterBase _owner;
        private WeaponComponent _weapon;

        private CharacterBase _intentTarget;
        private float _intentAccuracy = 1f;
        private Vector3? _suppressPoint;
        private float _intentUntil;

        private int _burstRemaining;
        private float _burstPauseUntil;

        private CharacterBase _settleTarget;
        private float _settleStart;
        private float _settleLastSeen;

        public WeaponComponent Weapon => _weapon;
        public bool HasIntent => Time.time < _intentUntil;
        public bool IsSuppressing => HasIntent && _suppressPoint.HasValue;
        public float LastShotTime { get; private set; } = -999f;

        private void Awake()
        {
            _owner = GetComponent<AICharacterBase>();
            _weapon = GetComponent<WeaponComponent>();
            if (_weapon == null) _weapon = gameObject.AddComponent<WeaponComponent>();
        }

        private void OnEnable() { if (_weapon != null) _weapon.OnReloadStarted += HandleReloadStarted; }
        private void OnDisable() { if (_weapon != null) _weapon.OnReloadStarted -= HandleReloadStarted; }

        // ------------------------------------------------------------------ Intent API

        /// <summary>Keep shooting this target for the next moment. Re-call every BT tick to sustain.</summary>
        public void Engage(CharacterBase target, float accuracyMultiplier = 1f)
        {
            if (target == null) return;
            _intentTarget = target;
            _suppressPoint = null;
            _intentAccuracy = accuracyMultiplier;
            _intentUntil = Time.time + _intentDuration;
        }

        /// <summary>Suppressive fire at a point (last known position, the cover a target is behind).</summary>
        public void Suppress(Vector3 point)
        {
            _intentTarget = null;
            _suppressPoint = point;
            _intentUntil = Time.time + _intentDuration;
        }

        public void CeaseFire() => _intentUntil = 0f;

        /// <summary>Reload now if the magazine is below the threshold. Call when out of sight.</summary>
        public bool TacticalReload(float belowFraction = 0.5f)
        {
            if (_weapon == null || _weapon.IsReloading || _weapon.AmmoFraction >= belowFraction) return false;
            return _weapon.StartReload();
        }

        /// <summary>0..1 how settled the aim is on the current target.</summary>
        public float AimSettle
        {
            get
            {
                if (_settleTarget == null || _weapon == null) return 0f;
                return Mathf.Clamp01((Time.time - _settleStart) / Mathf.Max(0.1f, _weapon.Profile.aiAimSettleTime));
            }
        }

        // ------------------------------------------------------------------ Firing

        private void Update()
        {
            if (_owner == null || !_owner.IsAlive || _weapon == null) return;
            TrackSettle();

            if (!HasIntent || !PlayerCharacter.CombatAllowed) return;
            if (_owner.IsCrouched) return; // pop up first (the combat behaviour decides when)
            if (Time.time < _burstPauseUntil || !_weapon.CanFire) return;

            if (_burstRemaining <= 0)
            {
                var burst = _weapon.Profile.aiBurst;
                _burstRemaining = Random.Range(Mathf.Max(1, burst.x), Mathf.Max(burst.x, burst.y) + 1);
            }

            bool fired;
            if (_suppressPoint.HasValue)
            {
                fired = _weapon.TryFireAtPoint(_suppressPoint.Value, 1.5f);
            }
            else
            {
                if (_intentTarget == null || !_intentTarget.IsAlive) { CeaseFire(); return; }
                _owner.FaceTowards(_intentTarget.transform.position);
                fired = _weapon.TryFireAt(_intentTarget, CurrentAccuracy());
            }

            if (!fired) return;
            LastShotTime = Time.time;
            if (--_burstRemaining <= 0)
            {
                var pause = _weapon.Profile.aiBurstPause;
                _burstPauseUntil = Time.time + Random.Range(pause.x, pause.y);
            }
        }

        private float CurrentAccuracy()
        {
            float accuracy = _intentAccuracy * Mathf.Lerp(_unsettledAccuracy, 1f, AimSettle);
            if (_owner.Agent != null && _owner.Agent.velocity.sqrMagnitude > 1f) accuracy *= _movingAccuracy;
            if (_owner.Tags.HasTag(GameplayTags.Status_Suppressed)) accuracy *= _suppressedAccuracy;
            return accuracy;
        }

        /// <summary>Aim settles while the same target stays visible; a short break keeps most of it.</summary>
        private void TrackSettle()
        {
            var target = _owner.CurrentTarget;
            bool visible = target != null && _owner.Perception.IsVisible(target);

            if (target != _settleTarget)
            {
                _settleTarget = target;
                _settleStart = Time.time;
            }
            if (visible) _settleLastSeen = Time.time;
            else if (Time.time - _settleLastSeen > 1f) _settleStart = Time.time; // lost the sight picture
        }

        private void HandleReloadStarted()
        {
            _burstRemaining = 0;
            var squad = SquadCoordinator.For(_owner.GetTeam());
            if (squad == null || squad.EngagedCount == 0) return;

            Callouts.Say(_owner, CalloutType.Reloading);
            var target = _owner.CurrentTarget;
            var tm = TeamManager.Instance;
            if (target != null && tm != null)
                tm.SendGameplayEventToTeam(_owner.GetTeam(), GameplayTags.Event_CoverMe,
                    new GameplayEventData { instigator = _owner, target = target, location = _owner.Perception.GetLastKnownPosition(target) },
                    exclude: _owner);
        }
    }
}
