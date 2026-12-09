using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Sable Q: a quick roll that drops Sable into stealth for 3s. Stealth (Status.Invisible) is
    /// broken early by attacking or taking damage (OpportunistPassive owns those rules), and a
    /// Spotter mark always overrides it in the perception system.
    /// When the player plays Sable, the Roll key triggers Ghost Step if it is off cooldown.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Sable_GhostStep", menuName = "Vanguard Protocol/Abilities/Sable/Ghost Step")]
    public class GA_Sable_GhostStep : GameplayAbility
    {
        [Header("Ghost Step")]
        [SerializeField] private float _rollDistance = 3.5f;
        [SerializeField] private float _rollDuration = 0.25f;
        [SerializeField] private float _stealthDuration = 3f;

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Sable_GhostStep, "Ghost Step", 8f);
            AddTypeTag(GameplayTags.AbilityType_Stealth);
            AddTypeTag(GameplayTags.AbilityType_Mobility);
        }

        protected override GameplayEffect[] BuildDefaultEffects() => new[]
        {
            GameplayEffect.Create("Sable_Stealth", EffectDurationType.Duration, _stealthDuration)
                .GrantingTag(GameplayTags.Status_Invisible)
        };

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            var controller = owner.GetComponent<CharacterController>();
            var agent = owner.GetComponent<NavMeshAgent>();

            Vector3 dir = RollDirection(owner);
            TimedVisual.Pulse(owner.AimPoint, 1.2f, new Color(0.6f, 0.4f, 1f, 0.5f), 0.25f);
            ApplyEffectsTo(owner, owner);

            owner.Tags.AddTag(GameplayTags.State_Rolling);
            float speed = _rollDistance / _rollDuration;
            float elapsed = 0f;
            while (elapsed < _rollDuration && owner.IsAlive)
            {
                Vector3 motion = dir * speed * Time.deltaTime;
                if (controller != null && controller.enabled) controller.Move(motion);
                else if (agent != null && agent.isOnNavMesh) agent.Move(motion);
                elapsed += Time.deltaTime;
                yield return null;
            }
            owner.Tags.RemoveTag(GameplayTags.State_Rolling);
        }

        private static Vector3 RollDirection(CharacterBase owner)
        {
            var input = owner.GetComponent<PlayerInputHandler>();
            if (input != null && input.MoveInput != Vector2.zero)
                return (owner.transform.forward * input.MoveInput.y + owner.transform.right * input.MoveInput.x).normalized;

            // AI rolls diagonally towards its target's flank
            if (owner is AICharacterBase ai && ai.CurrentTarget != null)
            {
                Vector3 toTarget = Vector3.ProjectOnPlane(ai.CurrentTarget.transform.position - owner.transform.position, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, toTarget) * (Random.value > 0.5f ? 1f : -1f);
                return (toTarget + side).normalized;
            }
            return owner.transform.forward;
        }
    }
}
