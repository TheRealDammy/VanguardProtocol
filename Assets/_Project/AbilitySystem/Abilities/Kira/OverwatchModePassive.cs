using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Kira passive: holding still for 2s grants State.Stationary. CombatRules turns that tag into
    /// +50% damage for snipers, and the Sniper AI scores "stay put" higher while it holds.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class OverwatchModePassive : MonoBehaviour
    {
        [SerializeField] private float _timeToActivate = 2f;
        [SerializeField] private float _movementThreshold = 0.15f; // metres per second

        private CharacterBase _owner;
        private Vector3 _lastPosition;
        private float _stillTime;

        public float StillTime => _stillTime;

        private void Awake()
        {
            _owner = GetComponent<CharacterBase>();
            _lastPosition = transform.position;
        }

        private void Update()
        {
            if (_owner == null || !_owner.IsAlive) return;

            Vector3 delta = transform.position - _lastPosition;
            delta.y = 0f;
            _lastPosition = transform.position;
            float speed = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;

            if (speed > _movementThreshold)
            {
                _stillTime = 0f;
                _owner.Tags.RemoveTag(GameplayTags.State_Stationary);
                return;
            }

            _stillTime += Time.deltaTime;
            if (_stillTime >= _timeToActivate)
                _owner.Tags.AddTag(GameplayTags.State_Stationary);
        }
    }
}
