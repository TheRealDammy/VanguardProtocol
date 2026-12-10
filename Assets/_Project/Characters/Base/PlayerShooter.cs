using System;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Player trigger: converts the camera-centre aim into a WeaponComponent shot fired from the
    /// muzzle. Camera ray finds what the crosshair is on; the shot travels muzzle -> that point,
    /// so cover between the character and the target still blocks it.
    /// Hold to fire; the weapon profile's fire interval sets the rate.
    /// </summary>
    public class PlayerShooter : MonoBehaviour
    {
        [Header("Config")]
        [Tooltip("Max aim distance for the camera ray.")]
        [SerializeField] private float _range = 100f;
        [Tooltip("Legacy setting. Aim and shots now hit all geometry so cover works; kept so existing scenes load.")]
        [SerializeField] private LayerMask _hitMask;

        [Header("References")]
        [SerializeField] private Transform _firePoint;

        public event Action OnFired;
        public event Action<CharacterBase, float> OnHit;

        private PlayerInputHandler _inputHandler;
        private CharacterBase _character;
        private WeaponComponent _weapon;
        private Camera _mainCamera;

        public WeaponComponent Weapon => _weapon;

        private void Awake()
        {
            _inputHandler = GetComponentInParent<PlayerInputHandler>();
            _character = GetComponentInParent<CharacterBase>();
            _weapon = _character.GetComponent<WeaponComponent>();
            if (_weapon == null) _weapon = _character.gameObject.AddComponent<WeaponComponent>();
        }

        private void OnEnable()
        {
            if (_weapon == null) return;
            _weapon.OnFired += RaiseFired;
            _weapon.OnHit += RaiseHit;
        }

        private void OnDisable()
        {
            if (_weapon == null) return;
            _weapon.OnFired -= RaiseFired;
            _weapon.OnHit -= RaiseHit;
        }

        private void Start()
        {
            _mainCamera = Camera.main;
        }

        private void Update()
        {
            if (_character == null || !_character.IsAlive || _mainCamera == null) return;
            if (!PlayerCharacter.CombatAllowed) return;
            if (_character.Tags.HasTag(GameplayTags.Ability_Active) && _character.Tags.HasTag(GameplayTags.State_Charging)) return;
            if (_inputHandler.ReloadPressed) _weapon.StartReload();
            if (!_inputHandler.FireHeld || !_weapon.CanFire) return;

            Vector3 aimPoint = GetAimPoint();
            Vector3 origin = _firePoint != null ? _firePoint.position : _weapon.MuzzlePosition;
            _weapon.FireAlong(origin, (aimPoint - origin).normalized, _inputHandler.ADSHeld);
        }

        /// <summary>World point under the crosshair, ignoring the player's own colliders.</summary>
        public Vector3 GetAimPoint()
        {
            Ray ray = _mainCamera.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f));
            var hits = Physics.RaycastAll(ray.origin, ray.direction, _range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

            float nearest = float.MaxValue;
            Vector3 point = ray.GetPoint(_range);
            foreach (var hit in hits)
            {
                if (hit.distance >= nearest) continue;
                if (hit.collider.GetComponentInParent<CharacterBase>() == _character) continue;
                nearest = hit.distance;
                point = hit.point;
            }
            return point;
        }

        private void RaiseFired() => OnFired?.Invoke();
        private void RaiseHit(CharacterBase target, float damage) => OnHit?.Invoke(target, damage);
    }
}
