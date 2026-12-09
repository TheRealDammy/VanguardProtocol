using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Domino passive: starts each match with 50 bonus armour. CharacterBase.TakeDamage already
    /// absorbs damage through Armor before Health, so the passive is a single attribute change.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class ArmourPlatingPassive : MonoBehaviour
    {
        [SerializeField] private float _bonusArmour = 50f;

        private void Start()
        {
            var owner = GetComponent<CharacterBase>();
            owner.Attributes.ApplyModification(new AttributeModification("Armor", ModificationType.Additive, _bonusArmour, owner));
        }
    }
}
