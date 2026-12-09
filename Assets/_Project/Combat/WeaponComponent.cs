using System;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Hitscan weapon shared by player and AI. The player aims with the camera (PlayerShooter);
    /// AI calls <see cref="TryFireAt"/>, which rolls accuracy by distance so misses are real
    /// shots that land near the target rather than silent no-ops.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class WeaponComponent : MonoBehaviour
    {
        [SerializeField] private WeaponProfile _profile = WeaponProfile.AssaultRifle();
        [Tooltip("Muzzle position for tracers. Defaults to chest height.")]
        [SerializeField] private Transform _muzzle;
        [SerializeField] private LayerMask _hitMask = Physics.DefaultRaycastLayers;

        public WeaponProfile Profile => _profile;
        public float NextFireTime { get; private set; }
        public bool CanFire => _owner != null && _owner.IsAlive && Time.time >= NextFireTime
                               && !_owner.Tags.HasTag(GameplayTags.Status_Staggered);

        public event Action OnFired;
        public event Action<CharacterBase, float> OnHit; // (target, damage)

        /// <summary>Global gunfire stimulus for AI hearing: (shooter, position, audible radius).</summary>
        public static event Action<CharacterBase, Vector3, float> OnAnyShotFired;

        private CharacterBase _owner;

        private void Awake()
        {
            _owner = GetComponent<CharacterBase>();
        }

        public void SetProfile(WeaponProfile profile)
        {
            if (profile != null) _profile = profile.Clone();
        }

        public void SetHitMask(LayerMask mask) => _hitMask = mask;

        public Vector3 MuzzlePosition => _muzzle != null ? _muzzle.position : _owner.AimPoint + transform.forward * 0.4f;

        /// <summary>Fire along a ray (player). Spread is applied here.</summary>
        public bool FireAlong(Vector3 origin, Vector3 direction, bool aiming)
        {
            if (!CanFire) return false;
            NextFireTime = Time.time + _profile.fireInterval;

            float spread = _profile.spreadDegrees * (aiming ? _profile.adsSpreadMultiplier : 1f);
            for (int i = 0; i < Mathf.Max(1, _profile.pellets); i++)
            {
                Vector3 dir = ApplySpread(direction, spread);
                TraceShot(origin, dir);
            }

            OnFired?.Invoke();
            OnAnyShotFired?.Invoke(_owner, origin, _profile.hearingRadius);
            return true;
        }

        /// <summary>Fire at a character (AI). Accuracy falls off with distance; blinded shooters are much worse.</summary>
        public bool TryFireAt(CharacterBase target, float accuracyMultiplier = 1f)
        {
            if (target == null || !CanFire) return false;
            NextFireTime = Time.time + _profile.fireInterval;

            Vector3 origin = MuzzlePosition;
            Vector3 aim = target.AimPoint;
            float distance = Vector3.Distance(origin, aim);
            float t = Mathf.Clamp01(distance / Mathf.Max(1f, _profile.range));
            float hitChance = Mathf.Lerp(_profile.aiAccuracyNear, _profile.aiAccuracyFar, t) * accuracyMultiplier;
            if (_owner.Tags.HasTag(GameplayTags.Status_Blinded)) hitChance *= 0.2f;
            if (target.Tags.HasTag(GameplayTags.State_Rolling)) hitChance *= 0.5f;

            for (int i = 0; i < Mathf.Max(1, _profile.pellets); i++)
            {
                Vector3 point = aim;
                if (UnityEngine.Random.value > hitChance)
                {
                    // Deliberate miss: offset outside the target's capsule
                    Vector2 offset = UnityEngine.Random.insideUnitCircle.normalized * UnityEngine.Random.Range(0.7f, 1.6f);
                    point += transform.right * offset.x + Vector3.up * offset.y;
                }
                TraceShot(origin, (point - origin).normalized);
            }

            OnFired?.Invoke();
            OnAnyShotFired?.Invoke(_owner, origin, _profile.hearingRadius);
            return true;
        }

        private void TraceShot(Vector3 origin, Vector3 direction)
        {
            Vector3 end = origin + direction * _profile.range;

            if (Physics.Raycast(origin, direction, out RaycastHit hit, _profile.range, _hitMask, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                var target = hit.collider.GetComponentInParent<CharacterBase>();
                if (target != null && target != _owner && target.IsAlive && AbilityCombatUtils.IsEnemy(_owner, target))
                {
                    float falloffStart = _profile.range * 0.4f;
                    float falloffT = Mathf.InverseLerp(falloffStart, _profile.range, hit.distance);
                    float damage = _owner.Attributes.attackDamage.CurrentValue * _profile.damageMultiplier
                                   * Mathf.Lerp(1f, _profile.rangeFalloff, falloffT);

                    target.TakeDamage(damage, _owner);
                    OnHit?.Invoke(target, damage);
                }
            }

            TracerEffect.Spawn(origin, end, _profile.tracerColor);
        }

        private static Vector3 ApplySpread(Vector3 direction, float halfAngle)
        {
            if (halfAngle <= 0f) return direction;
            Vector2 r = UnityEngine.Random.insideUnitCircle * Mathf.Tan(halfAngle * Mathf.Deg2Rad);
            Quaternion basis = Quaternion.LookRotation(direction);
            return (basis * new Vector3(r.x, r.y, 1f)).normalized;
        }
    }
}
