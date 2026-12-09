using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Applies a role to a character: role tag, two abilities (slot 0 = Q, slot 1 = E), passive
    /// component and weapon profile, all from <see cref="RoleCatalog"/>. Inspector overrides let
    /// designers swap in authored GA_ assets without touching code.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AbilitySystemComponent))]
    public class RoleAbilityKit : MonoBehaviour
    {
        [SerializeField] protected CharacterRole _role = CharacterRole.Assault;

        [Header("Optional ability asset overrides")]
        [SerializeField] protected GameplayAbility _ability1Override;
        [SerializeField] protected GameplayAbility _ability2Override;

        public CharacterRole Role => _role;
        public RoleInfo Info => RoleCatalog.Get(_role);
        public bool IsApplied { get; private set; }

        /// <summary>True once a spawner or match setup chose the role in code.</summary>
        protected bool RoleSetInCode { get; private set; }

        /// <summary>Set the role before Start (spawner) or call Apply again after changing it.</summary>
        public void SetRole(CharacterRole role)
        {
            _role = role;
            RoleSetInCode = true;
            if (IsApplied)
                Debug.LogWarning($"[RoleAbilityKit] Role changed on {name} after the kit was applied; abilities were not re-granted.", this);
        }

        protected virtual void Start()
        {
            Apply();
        }

        public void Apply()
        {
            if (IsApplied) return;
            IsApplied = true;

            var info = Info;
            var character = GetComponent<CharacterBase>();
            var asc = GetComponent<AbilitySystemComponent>();

            character.SetRole(info.roleTag);

            asc.GrantAbility(_ability1Override != null ? _ability1Override : info.ability1());
            asc.GrantAbility(_ability2Override != null ? _ability2Override : info.ability2());

            if (info.passive != null && GetComponent(info.passive) == null)
                gameObject.AddComponent(info.passive);

            var weapon = GetComponent<WeaponComponent>();
            if (weapon == null) weapon = gameObject.AddComponent<WeaponComponent>();
            weapon.SetProfile(info.weapon());
        }
    }
}
