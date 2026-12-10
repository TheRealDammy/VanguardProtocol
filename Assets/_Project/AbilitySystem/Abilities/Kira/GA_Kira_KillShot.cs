using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Kira E: hold to charge (up to 2s), release for a heavy penetrating shot.
    /// Player charge follows the held input; AI charges for a fixed time while holding still,
    /// which also makes the shot readable and counterable (State.Charging is visible to the player).
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Kira_KillShot", menuName = "Vanguard Protocol/Abilities/Kira/Kill Shot")]
    public class GA_Kira_KillShot : GameplayAbility
    {
        [Header("Kill Shot")]
        [SerializeField] private float _maxCharge = 2f;
        [SerializeField] private float _aiChargeTime = 1.4f;
        [SerializeField] private float _minDamageMultiplier = 2f;
        [SerializeField] private float _maxDamageMultiplier = 6f;
        [SerializeField] private float _range = 120f;
        [SerializeField] private int _maxPenetrations = 2;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Kira_KillShot, "Kill Shot", 10f);
            AddTypeTag(GameplayTags.AbilityType_Damage);
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            bool isPlayer = owner is PlayerCharacter;
            float charge = 0f;

            owner.Tags.AddTag(GameplayTags.State_Charging);
            if (owner is AICharacterBase ai) ai.StopMoving();

            var marker = TimedVisual.Pulse(owner.AimPoint, 0.6f, new Color(0.6f, 0.9f, 1f, 0.6f), isPlayer ? _maxCharge : _aiChargeTime);
            marker?.Following(owner.transform);

            while (owner.IsAlive && charge < _maxCharge)
            {
                if (owner.Tags.HasTag(GameplayTags.Status_Staggered)) break; // a stagger interrupts the charge
                if (isPlayer ? !IsInputHeld(asc) : charge >= _aiChargeTime) break;

                charge += Time.deltaTime;
                yield return null;
            }

            owner.Tags.RemoveTag(GameplayTags.State_Charging);
            if (!owner.IsAlive || owner.Tags.HasTag(GameplayTags.Status_Staggered)) yield break;

            float t = Mathf.Clamp01(charge / _maxCharge);
            float damage = owner.Attributes.attackDamage.CurrentValue * Mathf.Lerp(_minDamageMultiplier, _maxDamageMultiplier, t);
            FirePenetrating(owner, damage);
        }

        private void FirePenetrating(CharacterBase owner, float damage)
        {
            Vector3 origin = owner.AimPoint;
            Vector3 dir = AbilityCombatUtils.GetAimDirection(owner, _range);
            var hits = Physics.RaycastAll(origin, dir, _range, Physics.DefaultRaycastLayers);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

            Vector3 end = origin + dir * _range;
            int penetrated = 0;
            var damaged = new HashSet<CharacterBase>();

            foreach (var hit in hits)
            {
                if (hit.collider.isTrigger) continue;
                var c = hit.collider.GetComponentInParent<CharacterBase>();
                if (c == owner) continue;

                if (c == null)
                {
                    end = hit.point; // world geometry stops the round
                    break;
                }

                if (damaged.Add(c) && c.IsAlive && AbilityCombatUtils.IsEnemy(owner, c))
                {
                    c.TakeDamage(damage, owner);
                    if (++penetrated >= _maxPenetrations) { end = hit.point; break; }
                }
            }

            TracerEffect.Spawn(origin, end, new Color(0.6f, 0.95f, 1f, 1f));
            TimedVisual.Pulse(end, 0.8f, new Color(0.6f, 0.95f, 1f, 0.6f), 0.2f);
        }
    }
}
