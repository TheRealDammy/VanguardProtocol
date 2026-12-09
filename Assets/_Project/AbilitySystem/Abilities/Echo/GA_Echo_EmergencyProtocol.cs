using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>Echo Q: instant burst heal on one ally (crosshair target, else the most injured in range).</summary>
    [CreateAssetMenu(fileName = "GA_Echo_EmergencyProtocol", menuName = "Vanguard Protocol/Abilities/Echo/Emergency Protocol")]
    public class GA_Echo_EmergencyProtocol : GameplayAbility
    {
        [Header("Emergency Protocol")]
        [SerializeField] private float _range = 15f;
        [SerializeField] private float _healAmount = 40f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Echo_EmergencyProtocol, "Emergency Protocol", 6f);
            AddTypeTag(GameplayTags.AbilityType_Heal);
        }

        protected override bool CanActivateContext(AbilitySystemComponent asc)
        {
            var target = AbilityCombatUtils.GetSupportTarget(asc.Owner, _range, includeSelf: true);
            return target != null && target.GetHealthPercentage() < 0.99f;
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            var target = AbilityCombatUtils.GetSupportTarget(owner, _range, includeSelf: true);
            if (target == null) yield break;

            TracerEffect.Spawn(owner.AimPoint, target.AimPoint, new Color(0.3f, 1f, 0.5f, 1f));
            TimedVisual.Pulse(target.AimPoint, 1.5f, new Color(0.3f, 1f, 0.5f, 0.5f), 0.35f);
            target.Heal(_healAmount, owner);
        }
    }
}
