using System.Collections;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Kira Q: mark every enemy in line of sight for 8s. Marked enemies are visible to Kira's whole
    /// team through the perception system (and stealth does not hide them). That is the GDD's
    /// "shares vision with teammates" expressed as a single tag.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Kira_Spotter", menuName = "Vanguard Protocol/Abilities/Kira/Spotter")]
    public class GA_Kira_Spotter : GameplayAbility
    {
        [Header("Spotter")]
        [SerializeField] private float _range = 60f;
        [SerializeField] private float _markDuration = 8f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Kira_Spotter, "Spotter", 16f);
            AddTypeTag(GameplayTags.AbilityType_Detection);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Kira_Marked", EffectDurationType.Duration, _markDuration)
                .GrantingTag(GameplayTags.Status_Marked)
        };

        protected override bool CanActivateContext(AbilitySystemComponent asc)
        {
            if (asc.Owner is PlayerCharacter) return true;
            return CountVisibleEnemies(asc.Owner) > 0; // AI never wastes it on an empty sightline
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            TimedVisual.Pulse(owner.AimPoint, 3f, new Color(1f, 0.3f, 0.3f, 0.4f), 0.3f);

            foreach (var enemy in GetEnemies(owner))
            {
                if (Vector3.Distance(owner.transform.position, enemy.transform.position) > _range) continue;
                if (!AbilityCombatUtils.HasLineOfSight(owner.AimPoint, enemy)) continue;

                ApplyEffectsTo(enemy, owner);
                TimedVisual.Beam(enemy.transform.position, new Color(1f, 0.25f, 0.25f, 0.6f), _markDuration, 3.5f)?.Following(enemy.transform);
            }
            yield break;
        }

        private int CountVisibleEnemies(CharacterBase owner)
        {
            int count = 0;
            foreach (var enemy in GetEnemies(owner))
            {
                if (enemy.Tags.HasTag(GameplayTags.Status_Marked)) continue;
                if (Vector3.Distance(owner.transform.position, enemy.transform.position) > _range) continue;
                if (AbilityCombatUtils.HasLineOfSight(owner.AimPoint, enemy)) count++;
            }
            return count;
        }

        private static System.Collections.Generic.List<CharacterBase> GetEnemies(CharacterBase owner)
        {
            if (TeamManager.Instance == null || !TeamManager.Instance.TryGetTeam(owner, out var team))
                return new System.Collections.Generic.List<CharacterBase>();
            return TeamManager.Instance.GetAliveEnemies(team);
        }
    }
}
