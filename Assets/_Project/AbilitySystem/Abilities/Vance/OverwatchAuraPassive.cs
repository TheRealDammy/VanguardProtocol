using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Vance passive: allies within 12m are Fortified (-10% damage taken).
    /// Re-applies a 1s Duration effect every 0.5s; because the ASC refreshes rather than stacks
    /// duration effects, the tag drops exactly ~1s after an ally leaves the radius.
    /// The damage reduction itself lives in CombatRules, keyed off Status.Fortified.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class OverwatchAuraPassive : MonoBehaviour
    {
        [SerializeField] private float _radius = 12f;
        [SerializeField] private float _interval = 0.5f;

        private CharacterBase _owner;
        private GameplayEffect _fortified;
        private float _timer;

        private void Awake()
        {
            _owner = GetComponent<CharacterBase>();
            _fortified = GameplayEffect.Create("Vance_Fortified", EffectDurationType.Duration, 1f)
                .GrantingTag(GameplayTags.Status_Fortified);
        }

        private void Update()
        {
            if (_owner == null || !_owner.IsAlive) return;

            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = _interval;

            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(_owner, _owner.transform.position, _radius))
                ally.AbilitySystem?.ApplyEffect(_fortified, _owner);
        }
    }
}
