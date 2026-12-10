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
    ///
    /// Magazines make reloads a tactical window for both sides, and every bullet that passes
    /// close to an enemy adds suppression, so volume of fire matters even when it misses.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class WeaponComponent : MonoBehaviour
    {
        [SerializeField] private WeaponProfile _profile = WeaponProfile.AssaultRifle();
        [Tooltip("Muzzle position for tracers. Defaults to chest height.")]
        [SerializeField] private Transform _muzzle;
        [SerializeField] private LayerMask _hitMask = Physics.DefaultRaycastLayers;

        [Tooltip("Infinite ammo (testing).")]
        [SerializeField] private bool _infiniteAmmo;

        private const float NearMissRadius = 1.6f;
        private const float SuppressionPerNearMiss = 0.12f;

        public WeaponProfile Profile => _profile;
        public float NextFireTime { get; private set; }
        public int Ammo { get; private set; }
        public int MagazineSize => _profile.magazineSize;
        public bool IsReloading { get; private set; }
        /// <summary>0..1 progress of the current reload.</summary>
        public float ReloadProgress => IsReloading ? Mathf.Clamp01(1f - (_reloadEndTime - Time.time) / Mathf.Max(0.01f, _profile.reloadTime)) : 0f;
        public float AmmoFraction => _profile.magazineSize > 0 ? (float)Ammo / _profile.magazineSize : 1f;

        public bool CanFire => _owner != null && _owner.IsAlive && Time.time >= NextFireTime && !IsReloading
                               && (Ammo > 0 || _infiniteAmmo || _profile.magazineSize <= 0)
                               && !_owner.Tags.HasTag(GameplayTags.Status_Staggered);

        public event Action OnFired;
        public event Action<CharacterBase, float> OnHit; // (target, damage)
        public event Action<CharacterBase, Vector3, float> OnHitAt; // (target, hit point, damage) for damage numbers
        public event Action OnReloadStarted;
        public event Action OnReloadFinished;
        public event Action<int, int> OnAmmoChanged; // (ammo, magazine)

        private float _reloadEndTime;

        /// <summary>Global gunfire stimulus for AI hearing: (shooter, position, audible radius).</summary>
        public static event Action<CharacterBase, Vector3, float> OnAnyShotFired;

        private CharacterBase _owner;

        private void Awake()
        {
            _owner = GetComponent<CharacterBase>();
            Ammo = _profile.magazineSize;
        }

        private void Update()
        {
            if (!IsReloading || Time.time < _reloadEndTime) return;
            IsReloading = false;
            Ammo = _profile.magazineSize;
            if (_owner != null) _owner.Tags.RemoveTag(GameplayTags.State_Reloading);
            OnReloadFinished?.Invoke();
            OnAmmoChanged?.Invoke(Ammo, _profile.magazineSize);
        }

        public void SetProfile(WeaponProfile profile)
        {
            if (profile == null) return;
            _profile = profile.Clone();
            Ammo = _profile.magazineSize;
            OnAmmoChanged?.Invoke(Ammo, _profile.magazineSize);
        }

        /// <summary>Start a reload. Returns false if already full, reloading or dead.</summary>
        public bool StartReload()
        {
            if (IsReloading || _owner == null || !_owner.IsAlive || _profile.magazineSize <= 0 || Ammo >= _profile.magazineSize) return false;
            IsReloading = true;
            _reloadEndTime = Time.time + _profile.reloadTime;
            _owner.Tags.AddTag(GameplayTags.State_Reloading);
            OnReloadStarted?.Invoke();
            return true;
        }

        public void CancelReload()
        {
            if (!IsReloading) return;
            IsReloading = false;
            if (_owner != null) _owner.Tags.RemoveTag(GameplayTags.State_Reloading);
        }

        private void ConsumeRound()
        {
            if (_infiniteAmmo || _profile.magazineSize <= 0) return;
            Ammo = Mathf.Max(0, Ammo - 1);
            OnAmmoChanged?.Invoke(Ammo, _profile.magazineSize);
            if (Ammo == 0) StartReload(); // auto-reload on empty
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
            ConsumeRound();
            return true;
        }

        /// <summary>
        /// Suppressive fire at a point (AI): no target needed, wide spread. Used on last-known
        /// positions and on cover an enemy is hiding behind, to pin them while a team-mate moves.
        /// </summary>
        public bool TryFireAtPoint(Vector3 point, float spreadRadius = 1.2f)
        {
            if (!CanFire) return false;
            NextFireTime = Time.time + _profile.fireInterval;

            Vector3 origin = MuzzlePosition;
            for (int i = 0; i < Mathf.Max(1, _profile.pellets); i++)
            {
                Vector3 p = point + UnityEngine.Random.insideUnitSphere * spreadRadius;
                TraceShot(origin, (p - origin).normalized);
            }

            OnFired?.Invoke();
            OnAnyShotFired?.Invoke(_owner, origin, _profile.hearingRadius);
            ConsumeRound();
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
            ConsumeRound();
            return true;
        }

        private void TraceShot(Vector3 origin, Vector3 direction)
        {
            Vector3 end = origin + direction * _profile.range;
            CharacterBase hitCharacter = null;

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

                    hitCharacter = target;
                    target.TakeDamage(damage, _owner);
                    target.AddSuppression(SuppressionPerNearMiss * 2f, _owner);
                    OnHit?.Invoke(target, damage);
                    OnHitAt?.Invoke(target, hit.point, damage);
                }
            }

            ApplyNearMisses(origin, end, hitCharacter);
            TracerEffect.Spawn(origin, end, _profile.tracerColor);
        }

        /// <summary>Every enemy the bullet passed close to feels it (at most 5 others: cheap).</summary>
        private void ApplyNearMisses(Vector3 origin, Vector3 end, CharacterBase hitCharacter)
        {
            var tm = Systems.TeamManager.Instance;
            if (tm == null || _owner == null || !tm.TryGetTeam(_owner, out var team)) return;

            Vector3 segment = end - origin;
            float lengthSq = segment.sqrMagnitude;
            if (lengthSq < 0.01f) return;

            foreach (var enemy in tm.GetAliveEnemies(team))
            {
                if (enemy == hitCharacter) continue;
                Vector3 p = enemy.AimPoint;
                float t = Mathf.Clamp01(Vector3.Dot(p - origin, segment) / lengthSq);
                float distance = Vector3.Distance(p, origin + segment * t);
                if (distance > NearMissRadius) continue;
                enemy.AddSuppression(SuppressionPerNearMiss * (1f - distance / NearMissRadius * 0.5f), _owner);
            }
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
