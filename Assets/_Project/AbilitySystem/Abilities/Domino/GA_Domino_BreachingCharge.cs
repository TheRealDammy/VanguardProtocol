using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Domino E: plant a charge on the surface being aimed at (or the cover the AI's target is
    /// hiding behind). After 3s it destroys destructible cover and damages everyone nearby.
    /// Cover destruction raises CoverObject.OnCoverDestroyed, which forces affected AI to re-query.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Domino_BreachingCharge", menuName = "Vanguard Protocol/Abilities/Domino/Breaching Charge")]
    public class GA_Domino_BreachingCharge : GameplayAbility
    {
        [Header("Breaching Charge")]
        [SerializeField] private float _placeRange = 18f;
        [SerializeField] private float _fuseTime = 3f;
        [SerializeField] private float _coverRadius = 3f;
        [SerializeField] private float _damageRadius = 4f;
        [SerializeField] private float _damageMultiplier = 3f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Domino_BreachingCharge, "Breaching Charge", 15f);
            AddTypeTag(GameplayTags.AbilityType_Damage);
            AddTypeTag(GameplayTags.AbilityType_Utility);
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            Vector3 point = ChoosePlacement(owner);

            TimedVisual.Projectile(owner.AimPoint, point, new Color(1f, 0.4f, 0.1f, 1f), 0.4f, 1f);
            yield return new WaitForSeconds(0.4f);

            TimedVisual.GroundMarker(point, _damageRadius, new Color(1f, 0.3f, 0.1f, 0.35f), _fuseTime - 0.4f);
            yield return new WaitForSeconds(Mathf.Max(0f, _fuseTime - 0.4f));

            Detonate(owner, point);
        }

        private Vector3 ChoosePlacement(CharacterBase owner)
        {
            // AI: plant on the destructible cover closest to its target
            if (owner is AICharacterBase ai && ai.CurrentTarget != null)
            {
                var cover = CoverObject.FindNearest(ai.CurrentTarget.transform.position, 4f, destructibleOnly: true);
                if (cover != null) return cover.Bounds.ClosestPoint(owner.transform.position);
                return ai.CurrentTarget.transform.position;
            }

            return AbilityCombatUtils.GetAimPoint(owner, _placeRange);
        }

        private void Detonate(CharacterBase owner, Vector3 point)
        {
            TimedVisual.Pulse(point + Vector3.up * 0.5f, _damageRadius, new Color(1f, 0.45f, 0.1f, 0.7f), 0.4f);

            // Collect first: destroying cover mutates CoverObject.All
            var toDestroy = new System.Collections.Generic.List<CoverObject>();
            foreach (var cover in CoverObject.All)
            {
                if (cover == null || !cover.IsDestructible) continue;
                if ((cover.Bounds.ClosestPoint(point) - point).sqrMagnitude <= _coverRadius * _coverRadius)
                    toDestroy.Add(cover);
            }
            foreach (var cover in toDestroy) cover.DestroyCover();

            if (owner == null) return;
            float damage = owner.Attributes.attackDamage.CurrentValue * _damageMultiplier;
            foreach (var enemy in AbilityCombatUtils.FindEnemiesInRadius(owner, point, _damageRadius))
            {
                float falloff = 1f - Mathf.Clamp01(Vector3.Distance(point, enemy.transform.position) / _damageRadius) * 0.5f;
                enemy.TakeDamage(damage * falloff, owner);
            }
        }
    }
}
