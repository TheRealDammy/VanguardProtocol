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
        public Vector3 AimPoint => transform.position + Vector3.up * (IsCrouched ? CrouchedAimHeight : StandingAimHeight);

        public const float StandingAimHeight = 1.3f;
        public const float CrouchedAimHeight = 0.75f;
        /// <summary>Low profile: collider and body shrink so shots pass over waist-high cover.</summary>
        public bool IsCrouched { get; private set; }

        /// <summary>0..1 incoming-fire pressure from near misses and hits; decays over time.</summary>
        public float Suppression { get; private set; }
        public event Action<CharacterBase, float> OnSuppressed; // (source, amount) per near miss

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

        // -- Crouch (AI behind cover; generic so the player can use it later) --

        public void SetCrouched(bool crouched)
        {
            if (crouched == IsCrouched || !IsAlive) return;
            IsCrouched = crouched;

            float height = crouched ? 1.15f : 2f;
            var capsule = GetComponent<CapsuleCollider>();
            if (capsule != null) { capsule.height = height; capsule.center = new Vector3(0f, height * 0.5f, 0f); }
            var controller = GetComponent<CharacterController>();
            if (controller != null) { controller.height = height; controller.center = new Vector3(0f, height * 0.5f, 0f); }

            // Greybox body (CharacterFactory "Body" capsule): squash so the visual matches the hitbox
            var body = transform.Find("Body");
            if (body != null)
            {
                body.localScale = new Vector3(body.localScale.x, crouched ? 0.58f : 1f, body.localScale.z);
                body.localPosition = new Vector3(0f, crouched ? 0.58f : 1f, 0f);
            }
            var visor = transform.Find("Visor");
            if (visor != null) visor.localPosition = new Vector3(0f, crouched ? 0.98f : 1.55f, visor.localPosition.z);

            if (crouched) Tags.AddTag(GameplayTags.State_Crouched);
            else Tags.RemoveTag(GameplayTags.State_Crouched);
        }

        // -- Suppression: near misses build pressure (GDD 4.1 cover-based combat) --

        private const float SuppressedThreshold = 0.55f;
        private const float SuppressionDecayPerSecond = 0.35f;

        public void AddSuppression(float amount, CharacterBase source)
        {
            if (!IsAlive || amount <= 0f) return;
            // Being in cover halves the pressure: cover is how you fight under fire
            if (Tags.HasTag(GameplayTags.State_InCover)) amount *= 0.5f;
            Suppression = Mathf.Clamp01(Suppression + amount);
            if (Suppression >= SuppressedThreshold) Tags.AddTag(GameplayTags.Status_Suppressed);
            OnSuppressed?.Invoke(source, amount);
        }

        protected virtual void Update()
        {
            if (Suppression <= 0f) return;
            Suppression = Mathf.Max(0f, Suppression - SuppressionDecayPerSecond * Time.deltaTime);
            if (Suppression < SuppressedThreshold * 0.6f) Tags.RemoveTag(GameplayTags.Status_Suppressed);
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
