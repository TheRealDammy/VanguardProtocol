using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Echo E: stim an ally for 12s: +25% move speed and Status.Stimmed (+20% damage via CombatRules).
    /// Targets the crosshair ally, else the nearest engaged ally, else Echo.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Echo_CombatStim", menuName = "Vanguard Protocol/Abilities/Echo/Combat Stim")]
    public class GA_Echo_CombatStim : GameplayAbility
    {
        [Header("Combat Stim")]
        [SerializeField] private float _range = 15f;
        [SerializeField] private float _duration = 12f;
        [SerializeField] private float _speedMultiplier = 1.25f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Echo_CombatStim, "Combat Stim", 18f);
            AddTypeTag(GameplayTags.AbilityType_Buff);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Echo_Stim", EffectDurationType.Duration, _duration)
                .WithModifier("MoveSpeed", ModificationType.Multiplicative, _speedMultiplier)
                .GrantingTag(GameplayTags.Status_Stimmed)
                .BlockedBy(GameplayTags.Status_Stimmed)
        };

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            var target = ChooseTarget(owner);

            TimedVisual.Pulse(target.AimPoint, 1.2f, new Color(1f, 0.85f, 0.2f, 0.5f), 0.35f);
            ApplyEffectsTo(target, owner);
            yield break;
        }

        private CharacterBase ChooseTarget(CharacterBase owner)
        {
            // Prefer an ally who is fighting and not already stimmed
            CharacterBase best = null;
            float bestScore = float.MinValue;
            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(owner, owner.transform.position, _range))
            {
                if (ally.Tags.HasTag(GameplayTags.Status_Stimmed)) continue;
                float score = (ally.Tags.HasTag(GameplayTags.State_InCombat) ? 10f : 0f)
                              + (ally is PlayerCharacter ? 5f : 0f)
                              + (ally == owner ? -3f : 0f)
                              - Vector3.Distance(owner.transform.position, ally.transform.position) * 0.1f;
                if (score > bestScore) { bestScore = score; best = ally; }
            }

            if (owner is PlayerCharacter)
            {
                var aimed = AbilityCombatUtils.GetSupportTarget(owner, _range, includeSelf: false);
                if (aimed != null && !aimed.Tags.HasTag(GameplayTags.Status_Stimmed)) return aimed;
            }
            return best != null ? best : owner;
        }
    }
}
