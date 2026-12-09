using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Combat;

namespace VanguardProtocol.Characters
{
    /// <summary>Modifies a damage value in flight. Return the new amount.</summary>
    public delegate float DamageModifier(float amount, CharacterBase source, CharacterBase target);

    public class CharacterBase : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private AttributeSetConfig _attributeConfig;

        [Header("Identity")]
        [Tooltip("Shown in HUD and kill feed. Empty = GameObject name.")]
        [SerializeField] private string _displayName;

        // -- Core System --
        public AttributeSet Attributes { get; private set; }
        public GameplayTagContainer Tags { get; private set; }
        public AbilitySystemComponent AbilitySystem { get; private set; }
        public AttributeSetConfig Config => _attributeConfig;

        // -- Identity --
        public GameplayTag RoleTag { get; private set; }
        public GameplayTag TeamTag { get; private set; }
        public bool IsAlive { get; private set; } = true;
        public string DisplayName => string.IsNullOrEmpty(_displayName) ? gameObject.name : _displayName;
        public CharacterBase LastDamageSource { get; private set; }

        /// <summary>World position to aim at / trace to (chest height).</summary>
        public Vector3 AimPoint => transform.position + Vector3.up * 1.3f;

        // -- Events --
        public event Action<CharacterBase> OnDeath;
        public event Action<float, float> OnHealthChanged;             // (oldHealth, newHealth)
        public event Action<CharacterBase, float> OnDamageTaken;      // (source, effectiveAmount)
        public event Action<CharacterBase, float> OnDamageDealt;      // (target, effectiveAmount)
        public event Action<CharacterBase> OnKill;                    // (victim)

        private readonly List<DamageModifier> _outgoingDamageModifiers = new List<DamageModifier>();
        private readonly List<DamageModifier> _incomingDamageModifiers = new List<DamageModifier>();

        private bool _awoken;

        protected virtual void Awake()
        {
            _awoken = true;
            Tags = new GameplayTagContainer();
            // Normalise to a real null so '?.' is safe (Editor GetComponent can return a fake-null object)
            var asc = GetComponent<AbilitySystemComponent>();
            AbilitySystem = asc != null ? asc : null;

            if (_attributeConfig == null)
            {
                Debug.LogError($"[CharacterBase] {name} has no AttributeSetConfig assigned. Using defaults.", this);
                _attributeConfig = ScriptableObject.CreateInstance<AttributeSetConfig>();
            }

            Attributes = new AttributeSet(_attributeConfig);
            BindAttributeListeners();
            CombatRules.Register(this);
        }

        /// <summary>
        /// Runtime configuration for spawned characters. Call while the GameObject is inactive
        /// (before Awake) so every component binds to the final AttributeSet.
        /// </summary>
        public void InitialiseConfig(AttributeSetConfig config, string displayName)
        {
            if (!string.IsNullOrEmpty(displayName)) _displayName = displayName;
            if (config == null) return;

            _attributeConfig = config;
            if (_awoken)
            {
                Debug.LogWarning($"[CharacterBase] InitialiseConfig called after Awake on {name}; components bound earlier keep the old AttributeSet.", this);
                Attributes = new AttributeSet(config);
                BindAttributeListeners();
            }
        }

        private void BindAttributeListeners()
        {
            Attributes.health.OnValueChanged += (oldVal, newVal) =>
            {
                OnHealthChanged?.Invoke(oldVal, newVal);
                EvaluateLowHealthTag(newVal);

                if (newVal <= 0f)
                    HandleDeath();
            };

            // Max health must never be lower than current health
            Attributes.maxHealth.OnValueChanged += (_, newMax) =>
            {
                if (Attributes.health.CurrentValue > newMax)
                    Attributes.health.SetCurrentValue(newMax);
            };
        }

        private void EvaluateLowHealthTag(float currentHealth)
        {
            float max = Attributes.maxHealth.CurrentValue;
            bool isLowHealth = max > 0f && currentHealth > 0f && currentHealth / max <= 0.3f;

            if (isLowHealth) Tags.AddTag(GameplayTags.State_LowHealth);
            else Tags.RemoveTag(GameplayTags.State_LowHealth);
        }

        // -- Identity --

        public void SetRole(GameplayTag roleTag)
        {
            if (RoleTag.IsValid()) Tags.RemoveTag(RoleTag);
            RoleTag = roleTag;
            Tags.AddTag(roleTag);
        }

        public void SetTeam(GameplayTag teamTag)
        {
            if (TeamTag.IsValid()) Tags.RemoveTag(TeamTag);
            TeamTag = teamTag;
            Tags.AddTag(teamTag);
        }

        // -- Damage modifiers (passives, auras, buffs hook in here) --

        public void AddOutgoingDamageModifier(DamageModifier modifier) => _outgoingDamageModifiers.Add(modifier);
        public void RemoveOutgoingDamageModifier(DamageModifier modifier) => _outgoingDamageModifiers.Remove(modifier);
        public void AddIncomingDamageModifier(DamageModifier modifier) => _incomingDamageModifiers.Add(modifier);
        public void RemoveIncomingDamageModifier(DamageModifier modifier) => _incomingDamageModifiers.Remove(modifier);

        // -- Damage (modifiers, then armour absorption) --

        public void TakeDamage(float rawDamage, CharacterBase source = null)
        {
            if (!IsAlive || rawDamage <= 0f) return;

            float damage = rawDamage;
            if (source != null)
            {
                foreach (var mod in source._outgoingDamageModifiers.ToArray())
                    damage = mod(damage, source, this);
            }
            foreach (var mod in _incomingDamageModifiers.ToArray())
                damage = mod(damage, source, this);

            if (damage <= 0f) return;

            float absorbedDamage = Mathf.Min(damage, Attributes.armor.CurrentValue);
            float effectiveDamage = damage - absorbedDamage;

            if (absorbedDamage > 0f)
            {
                Attributes.ApplyModification(new AttributeModification("Armor", ModificationType.Additive, -absorbedDamage, source));
            }

            if (source != null) LastDamageSource = source;

            if (effectiveDamage > 0f)
            {
                bool wasAlive = IsAlive;
                Tags.AddTag(GameplayTags.State_InCombat);

                OnDamageTaken?.Invoke(source, effectiveDamage);
                source?.OnDamageDealt?.Invoke(this, effectiveDamage);

                Attributes.ApplyModification(new AttributeModification("Health", ModificationType.Additive, -effectiveDamage, source));

                if (wasAlive && !IsAlive && source != null)
                    source.OnKill?.Invoke(this);
            }
        }

        public void Heal(float healAmount, CharacterBase source = null)
        {
            if (!IsAlive || healAmount <= 0f) return;
            Attributes.ApplyModification(new AttributeModification("Health", ModificationType.Additive, healAmount, source));
        }

        public float GetHealthPercentage()
        {
            float max = Attributes.maxHealth.CurrentValue;
            return max > 0f ? Attributes.health.CurrentValue / max : 0f;
        }

        // -- Death Handling --

        private void HandleDeath()
        {
            if (!IsAlive) return;

            IsAlive = false;
            Tags.RemoveTag(GameplayTags.State_LowHealth);
            Tags.RemoveTag(GameplayTags.State_InCombat);
            Tags.AddTag(GameplayTags.State_Downed);

            OnDeath?.Invoke(this);
            OnDeathVisuals();
        }

        /// <summary>
        /// Placeholder death presentation until animations exist: colliders off (bodies never block
        /// shots or cover queries) and the capsule tips over.
        /// </summary>
        protected virtual void OnDeathVisuals()
        {
            foreach (var col in GetComponentsInChildren<Collider>())
                col.enabled = false;

            transform.rotation = Quaternion.Euler(90f, transform.eulerAngles.y, 0f);
            transform.position += Vector3.down * 0.5f;
        }
    }
}
