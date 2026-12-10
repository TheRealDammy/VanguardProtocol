using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Combat;

namespace VanguardProtocol.Characters
{
    public enum CharacterRole
    {
        Assault,   // Rook
        Support,   // Vance
        Sniper,    // Kira
        Breacher,  // Domino
        Medic,     // Echo
        Saboteur   // Sable
    }

    /// <summary>The three core functions the composition logic guarantees a team covers (GDD 3.2).</summary>
    public enum RoleFunction
    {
        Frontline, // Assault, Breacher
        Utility,   // Support, Medic, Saboteur
        Overwatch  // Sniper
    }

    /// <summary>Everything needed to build or configure a character of a given role.</summary>
    public class RoleInfo
    {
        public CharacterRole role;
        public string characterName;
        public GameplayTag roleTag;
        public RoleFunction function;
        public Func<WeaponProfile> weapon;
        public Func<GameplayAbility> ability1;
        public Func<GameplayAbility> ability2;
        public Type passive;
        public Type aiController;
        public Color color;

        // Attribute defaults (used when spawning without an authored AttributeSetConfig)
        public float maxHealth = 100f;
        public float armor = 0f;
        public float attackDamage = 12f;
        public float moveSpeed = 5f;
        public float cooldownRate = 1f;

        public AttributeSetConfig CreateAttributeConfig()
        {
            var config = ScriptableObject.CreateInstance<AttributeSetConfig>();
            config.name = $"Attributes_{characterName}";
            config.maxHealth = maxHealth;
            config.armor = armor;
            config.attackDamage = attackDamage;
            config.moveSpeed = moveSpeed;
            config.abilityCooldownRate = cooldownRate;
            return config;
        }
    }

    /// <summary>
    /// Data table for the roster (GDD 3.1). Role identity lives here once; spawners, kits, HUD and
    /// composition logic all read it. AI controller types are resolved by name to keep the
    /// Characters layer free of a compile-time dependency on the AI layer.
    /// </summary>
    public static class RoleCatalog
    {
        private static readonly Dictionary<CharacterRole, RoleInfo> Roles = new Dictionary<CharacterRole, RoleInfo>
        {
            [CharacterRole.Assault] = new RoleInfo
            {
                role = CharacterRole.Assault, characterName = "Rook", roleTag = GameplayTags.Role_Assault, function = RoleFunction.Frontline,
                weapon = WeaponProfile.SMGShotgun,
                ability1 = () => ScriptableObject.CreateInstance<GA_Rook_ShoulderBash>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Rook_Flashbang>(),
                passive = typeof(RageModePassive), aiController = ResolveAI("AssaultAI"),
                color = new Color(0.85f, 0.35f, 0.25f),
                maxHealth = 120f, attackDamage = 12f, moveSpeed = 5.2f
            },
            [CharacterRole.Support] = new RoleInfo
            {
                role = CharacterRole.Support, characterName = "Vance", roleTag = GameplayTags.Role_Support, function = RoleFunction.Utility,
                weapon = WeaponProfile.AssaultRifle,
                ability1 = () => ScriptableObject.CreateInstance<GA_Vance_SuppressiveCover>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Vance_FieldKit>(),
                passive = typeof(OverwatchAuraPassive), aiController = ResolveAI("SupportAI"),
                color = new Color(0.35f, 0.65f, 0.95f),
                maxHealth = 110f, attackDamage = 11f, moveSpeed = 4.8f
            },
            [CharacterRole.Sniper] = new RoleInfo
            {
                role = CharacterRole.Sniper, characterName = "Kira", roleTag = GameplayTags.Role_Sniper, function = RoleFunction.Overwatch,
                weapon = WeaponProfile.SniperRifle,
                ability1 = () => ScriptableObject.CreateInstance<GA_Kira_Spotter>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Kira_KillShot>(),
                passive = typeof(OverwatchModePassive), aiController = ResolveAI("SniperAI"),
                color = new Color(0.55f, 0.9f, 1f),
                maxHealth = 85f, attackDamage = 12f, moveSpeed = 4.6f
            },
            [CharacterRole.Breacher] = new RoleInfo
            {
                role = CharacterRole.Breacher, characterName = "Domino", roleTag = GameplayTags.Role_Breacher, function = RoleFunction.Frontline,
                weapon = WeaponProfile.LightMachineGun,
                ability1 = () => ScriptableObject.CreateInstance<GA_Domino_SuppressionFire>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Domino_BreachingCharge>(),
                passive = typeof(ArmourPlatingPassive), aiController = ResolveAI("BreacherAI"),
                color = new Color(0.95f, 0.6f, 0.2f),
                maxHealth = 110f, attackDamage = 12f, moveSpeed = 4.3f
            },
            [CharacterRole.Medic] = new RoleInfo
            {
                role = CharacterRole.Medic, characterName = "Echo", roleTag = GameplayTags.Role_Medic, function = RoleFunction.Utility,
                weapon = WeaponProfile.PistolRifle,
                ability1 = () => ScriptableObject.CreateInstance<GA_Echo_EmergencyProtocol>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Echo_CombatStim>(),
                passive = typeof(TriagePassive), aiController = ResolveAI("MedicAI"),
                color = new Color(0.4f, 0.95f, 0.55f),
                maxHealth = 95f, attackDamage = 10f, moveSpeed = 5.3f
            },
            [CharacterRole.Saboteur] = new RoleInfo
            {
                role = CharacterRole.Saboteur, characterName = "Sable", roleTag = GameplayTags.Role_Saboteur, function = RoleFunction.Utility,
                weapon = WeaponProfile.SilencedRifle,
                ability1 = () => ScriptableObject.CreateInstance<GA_Sable_GhostStep>(),
                ability2 = () => ScriptableObject.CreateInstance<GA_Sable_NeuralDisruptor>(),
                passive = typeof(OpportunistPassive), aiController = ResolveAI("SaboteurAI"),
                color = new Color(0.7f, 0.45f, 1f),
                maxHealth = 90f, attackDamage = 12f, moveSpeed = 5.4f
            },
        };

        public static RoleInfo Get(CharacterRole role) => Roles[role];

        public static IEnumerable<RoleInfo> All => Roles.Values;

        public static RoleFunction FunctionOf(CharacterRole role) => Roles[role].function;

        public static bool TryGetRole(GameplayTag roleTag, out CharacterRole role)
        {
            foreach (var info in Roles.Values)
            {
                if (info.roleTag == roleTag) { role = info.role; return true; }
            }
            role = CharacterRole.Assault;
            return false;
        }

        private static Type ResolveAI(string typeName)
        {
            return Type.GetType($"VanguardProtocol.AI.{typeName}");
        }
    }
}
