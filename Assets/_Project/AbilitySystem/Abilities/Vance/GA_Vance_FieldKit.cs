using System.Collections;
using UnityEngine;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>Vance E: AoE heal pulse centred on Vance. Heals every ally (and Vance) within 8m.</summary>
    [CreateAssetMenu(fileName = "GA_Vance_FieldKit", menuName = "Vanguard Protocol/Abilities/Vance/Field Kit")]
    public class GA_Vance_FieldKit : GameplayAbility
    {
        [Header("Field Kit")]
        [SerializeField] private float _radius = 8f;
        [SerializeField] private float _healAmount = 30f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Vance_FieldKit, "Field Kit", 12f);
            AddTypeTag(GameplayTags.AbilityType_Heal);
        }

        protected override bool CanActivateContext(AbilitySystemComponent asc)
        {
            // AI only fires it when someone in range actually needs it; the player may pop it freely
            if (asc.Owner is Characters.PlayerCharacter) return true;
            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(asc.Owner, asc.Owner.transform.position, _radius))
                if (ally.GetHealthPercentage() < 0.8f) return true;
            return false;
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            TimedVisual.Pulse(owner.transform.position + Vector3.up * 0.5f, _radius, new Color(0.3f, 1f, 0.45f, 0.35f), 0.5f);

            foreach (var ally in AbilityCombatUtils.FindAlliesInRadius(owner, owner.transform.position, _radius))
                ally.Heal(_healAmount, owner);

            yield break;
        }
    }
}
