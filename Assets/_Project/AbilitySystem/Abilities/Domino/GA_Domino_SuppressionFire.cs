using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Domino Q: hold to fire an LMG burst. Every enemy hit is Slowed (MoveSpeed x0.6 for 2s).
    /// Slowed is a Duration effect with a Multiplicative modifier; the ASC records the applied
    /// delta and reverts it on expiry, so stacking speed buffs and debuffs stays correct.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Domino_SuppressionFire", menuName = "Vanguard Protocol/Abilities/Domino/Suppression Fire")]
    public class GA_Domino_SuppressionFire : GameplayAbility
    {
        [Header("Suppression Fire")]
        [SerializeField] private float _maxDuration = 2.5f;
        [SerializeField] private float _aiDuration = 2f;
        [SerializeField] private float _fireInterval = 0.08f;
        [SerializeField] private float _range = 45f;
        [SerializeField] private float _spreadDegrees = 3.5f;
        [SerializeField] private float _damageMultiplier = 0.45f;
        [SerializeField] private float _slowMultiplier = 0.6f;
        [SerializeField] private float _slowDuration = 2f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Domino_SuppressionFire, "Suppression Fire", 10f);
            AddTypeTag(GameplayTags.AbilityType_CrowdControl);
            AddTypeTag(GameplayTags.AbilityType_Damage);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Domino_Slowed", EffectDurationType.Duration, _slowDuration)
                .WithModifier("MoveSpeed", ModificationType.Multiplicative, _slowMultiplier)
                .GrantingTag(GameplayTags.Status_Slowed)
        };

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            bool isPlayer = owner is PlayerCharacter;
            float elapsed = 0f;
            float nextShot = 0f;

            while (owner.IsAlive && elapsed < (isPlayer ? _maxDuration : _aiDuration))
            {
                if (owner.Tags.HasTag(GameplayTags.Status_Staggered)) yield break;
                if (isPlayer && elapsed > 0.2f && !IsInputHeld(asc)) yield break; // release ends the burst

                if (elapsed >= nextShot)
                {
                    nextShot += _fireInterval;
                    FireBullet(owner);
                }

                elapsed += Time.deltaTime;
                yield return null;
            }
        }

        private void FireBullet(CharacterBase owner)
        {
            Vector3 origin = owner.AimPoint + owner.transform.forward * 0.4f;
            Vector3 dir = AbilityCombatUtils.GetAimDirection(owner, _range);
            Vector2 r = Random.insideUnitCircle * Mathf.Tan(_spreadDegrees * Mathf.Deg2Rad);
            dir = (Quaternion.LookRotation(dir) * new Vector3(r.x, r.y, 1f)).normalized;

            Vector3 end = origin + dir * _range;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, _range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                var target = hit.collider.GetComponentInParent<CharacterBase>();
                if (target != null && target.IsAlive && AbilityCombatUtils.IsEnemy(owner, target))
                {
                    target.TakeDamage(owner.Attributes.attackDamage.CurrentValue * _damageMultiplier, owner);
                    ApplyEffectsTo(target, owner);
                }
            }
            TracerEffect.Spawn(origin, end, new Color(1f, 0.6f, 0.2f, 1f));
        }
    }
}
