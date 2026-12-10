using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Kept for scenes built before RoleAbilityKit existed. Behaves as a RoleAbilityKit locked to
    /// Assault, honouring the two GA asset slots it originally exposed.
    /// New characters should use RoleAbilityKit directly.
    /// </summary>
    [RequireComponent(typeof(RageModePassive))]
    public class RookAbilityKit : RoleAbilityKit
    {
        [SerializeField] private GameplayAbility _shoulderBash;
        [SerializeField] private GameplayAbility _flashbang;

        protected override void Start()
        {
            if (RoleSetInCode && _role != CharacterRole.Assault)
            {
                // Match setup picked another role for this character: behave as a plain RoleAbilityKit
                base.Start();
                return;
            }
            _role = CharacterRole.Assault;
            if (_ability1Override == null) _ability1Override = _shoulderBash;
            if (_ability2Override == null) _ability2Override = _flashbang;
            base.Start();
        }
    }
}
