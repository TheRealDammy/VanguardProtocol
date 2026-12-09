using System.Collections;
using UnityEngine;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>Rook E: thrown grenade that blinds enemies in radius for 2s after a short fuse.</summary>
    [CreateAssetMenu(fileName = "GA_Rook_Flashbang", menuName = "Vanguard Protocol/Abilities/Rook/Flashbang")]
    public class GA_Rook_Flashbang : GameplayAbility
    {
        [Header("Flashbang")]
        [SerializeField] private float _throwRange = 12f;
        [SerializeField] private float _blindRadius = 5f;
        [SerializeField] private float _fuseTime = 0.75f;
        [SerializeField] private float _blindDuration = 2f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Rook_Flashbang, "Flashbang", 8f);
            AddTypeTag(GameplayTags.AbilityType_CrowdControl);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Rook_Blind", EffectDurationType.Duration, _blindDuration)
                .GrantingTag(GameplayTags.Status_Blinded)
        };

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            Vector3 target = AbilityCombatUtils.GetAimPoint(owner, _throwRange);

            TimedVisual.Projectile(owner.AimPoint, target, Color.white, _fuseTime, 1.5f);
            yield return new WaitForSeconds(_fuseTime);

            TimedVisual.Pulse(target + Vector3.up * 0.5f, _blindRadius, new Color(1f, 1f, 1f, 0.6f), 0.3f);
            AbilityCombatUtils.ApplyEffectToEnemiesInRadius(owner, target, _blindRadius, Effects, "Flashbang");
        }
    }
}
