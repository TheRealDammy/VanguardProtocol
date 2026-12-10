using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>Rook Q: dash forward, damage and stagger enemies at the end of the dash.</summary>
    [CreateAssetMenu(fileName = "GA_Rook_ShoulderBash", menuName = "Vanguard Protocol/Abilities/Rook/Shoulder Bash")]
    public class GA_Rook_ShoulderBash : GameplayAbility
    {
        [Header("Shoulder Bash")]
        [SerializeField] private float _dashDistance = 4f;
        [SerializeField] private float _dashDuration = 0.2f;
        [SerializeField] private float _staggerRadius = 2.5f;
        [SerializeField] private float _staggerDuration = 1f;
        [SerializeField] private float _damageMultiplier = 1f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Rook_ShoulderBash, "Shoulder Bash", 4f);
            AddTypeTag(GameplayTags.AbilityType_Mobility);
            AddTypeTag(GameplayTags.AbilityType_CrowdControl);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Rook_Stagger", EffectDurationType.Duration, _staggerDuration)
                .GrantingTag(GameplayTags.Status_Staggered)
        };

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            var controller = owner.GetComponent<CharacterController>();
            var agent = owner.GetComponent<NavMeshAgent>();

            // Dash towards the aim (player) or target (AI), flattened to the ground plane
            Vector3 dir = Vector3.ProjectOnPlane(AbilityCombatUtils.GetAimDirection(owner, _dashDistance * 3f), Vector3.up).normalized;
            if (dir == Vector3.zero) dir = owner.transform.forward;
            owner.transform.rotation = Quaternion.LookRotation(dir);

            float speed = _dashDistance / _dashDuration;
            float elapsed = 0f;
            owner.Tags.AddTag(GameplayTags.State_Rolling);

            while (elapsed < _dashDuration && owner.IsAlive)
            {
                Vector3 motion = dir * speed * Time.deltaTime;
                if (controller != null && controller.enabled) controller.Move(motion);
                else if (agent != null && agent.isOnNavMesh) agent.Move(motion);

                elapsed += Time.deltaTime;
                yield return null;
            }

            owner.Tags.RemoveTag(GameplayTags.State_Rolling);

            Vector3 impact = owner.transform.position + dir * 0.8f;
            TimedVisual.Pulse(impact + Vector3.up, _staggerRadius, new Color(1f, 0.8f, 0.2f, 0.5f), 0.25f);

            foreach (var enemy in AbilityCombatUtils.FindEnemiesInRadius(owner, impact, _staggerRadius))
            {
                enemy.TakeDamage(owner.Attributes.attackDamage.CurrentValue * _damageMultiplier, owner);
                ApplyEffectsTo(enemy, owner);
            }
        }
    }
}
