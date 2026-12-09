using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Sable E: short-range shot that disables the target's abilities for 5s
    /// (Status.AbilityDisabled is checked by every ASC activation path, player and AI alike).
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Sable_NeuralDisruptor", menuName = "Vanguard Protocol/Abilities/Sable/Neural Disruptor")]
    public class GA_Sable_NeuralDisruptor : GameplayAbility
    {
        [Header("Neural Disruptor")]
        [SerializeField] private float _range = 12f;
        [SerializeField] private float _disableDuration = 5f;
        [SerializeField] private float _damageMultiplier = 1f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Sable_NeuralDisruptor, "Neural Disruptor", 12f);
            AddTypeTag(GameplayTags.AbilityType_CrowdControl);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Sable_Disrupted", EffectDurationType.Duration, _disableDuration)
                .GrantingTag(GameplayTags.Status_AbilityDisabled)
        };

        protected override bool CanActivateContext(AbilitySystemComponent asc)
        {
            if (asc.Owner is PlayerCharacter) return true;
            var ai = asc.Owner as AICharacterBase;
            return ai != null && ai.CurrentTarget != null
                   && Vector3.Distance(ai.transform.position, ai.CurrentTarget.transform.position) <= _range;
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            Vector3 origin = owner.AimPoint;
            Vector3 dir = AbilityCombatUtils.GetAimDirection(owner, _range);
            Vector3 end = origin + dir * _range;

            if (Physics.Raycast(origin, dir, out RaycastHit hit, _range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                var target = hit.collider.GetComponentInParent<CharacterBase>();
                if (target != null && target.IsAlive && AbilityCombatUtils.IsEnemy(owner, target))
                {
                    target.TakeDamage(owner.Attributes.attackDamage.CurrentValue * _damageMultiplier, owner);
                    ApplyEffectsTo(target, owner);
                    TimedVisual.Pulse(target.AimPoint, 1f, new Color(0.7f, 0.4f, 1f, 0.6f), 0.4f);
                }
            }

            TracerEffect.Spawn(origin, end, new Color(0.7f, 0.4f, 1f, 1f));
            yield break;
        }
    }
}
