using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Sable passive, and owner of the stealth rules:
    ///  - Attacking or taking damage breaks Status.Invisible early.
    ///  - An attack made from stealth deals 2x (CombatRules). If stealth instead ends by timing
    ///    out or by taking damage, Status.Opportunist keeps that 2x for the next hit.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class OpportunistPassive : MonoBehaviour
    {
        [SerializeField] private float _opportunityWindow = 4f;

        private CharacterBase _owner;
        private WeaponComponent _weapon;
        private float _opportunityExpires;
        private bool _brokenByAttack;

        private void Start()
        {
            _owner = GetComponent<CharacterBase>();
            _weapon = GetComponent<WeaponComponent>();

            _owner.Tags.OnTagRemoved += HandleTagRemoved;
            _owner.OnDamageTaken += HandleDamageTaken;
            _owner.OnDamageDealt += HandleDamageDealt;
            if (_weapon != null) _weapon.OnFired += BreakStealth;
        }

        private void OnDestroy()
        {
            if (_owner == null) return;
            _owner.Tags.OnTagRemoved -= HandleTagRemoved;
            _owner.OnDamageTaken -= HandleDamageTaken;
            _owner.OnDamageDealt -= HandleDamageDealt;
            if (_weapon != null) _weapon.OnFired -= BreakStealth;
        }

        private void Update()
        {
            if (_opportunityExpires > 0f && Time.time > _opportunityExpires)
            {
                _opportunityExpires = 0f;
                _owner.Tags.RemoveTag(GameplayTags.Status_Opportunist);
            }
        }

        private void HandleTagRemoved(GameplayTag tag)
        {
            if (tag != GameplayTags.Status_Invisible || !_owner.IsAlive) return;
            if (_brokenByAttack) { _brokenByAttack = false; return; } // the opener already used the bonus
            _owner.Tags.AddTag(GameplayTags.Status_Opportunist);
            _opportunityExpires = Time.time + _opportunityWindow;
        }

        private void HandleDamageTaken(CharacterBase source, float amount) => BreakStealth(false);

        // Ability damage (Neural Disruptor, Kill Shot...) also counts as attacking
        private void HandleDamageDealt(CharacterBase target, float amount) => BreakStealth(true);

        private void BreakStealth() => BreakStealth(true); // weapon fired (hit or miss)

        private void BreakStealth(bool byAttack)
        {
            if (!_owner.Tags.HasTag(GameplayTags.Status_Invisible)) return;
            _brokenByAttack = byAttack;
            _owner.AbilitySystem?.RemoveEffectsGrantingTag(GameplayTags.Status_Invisible);
            _owner.Tags.RemoveTag(GameplayTags.Status_Invisible);
        }
    }
}
