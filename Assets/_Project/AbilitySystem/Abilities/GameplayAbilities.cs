using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem
{
    /// <summary>
    /// Base class for every activatable ability (GAS "GameplayAbility" equivalent).
    ///
    /// Abilities are ScriptableObjects so they can be authored as assets, but every concrete
    /// ability also defines its defaults in code (<see cref="Configure"/>), so a kit works with
    /// no assets at all. Inspector values act as overrides.
    ///
    /// The ASC clones the asset on grant, so runtime state (cooldown, isActive) is per character.
    /// </summary>
    public abstract class GameplayAbility : ScriptableObject
    {
        [Header("Identity")]
        public string abilityName = "New Ability";
        public Texture2D icon;

        // Set in Configure(). Not serialized: GameplayTag has readonly fields, and the tag is
        // part of the ability's identity, not a tuning value.
        [System.NonSerialized] public GameplayTag abilityTag;

        [Header("Cooldown")]
        [Tooltip("Seconds. 0 = use this ability's code default.")]
        [SerializeField] private float _cooldownOverride = 0f;

        [Header("Effects")]
        [Tooltip("Optional override. Empty = use the effects this ability builds in code.")]
        public GameplayEffect[] effectsToApply;

        // -- Runtime state (per clone) --
        [System.NonSerialized] public bool isActive = false;
        [System.NonSerialized] public float lastActivationTime = -999f;

        [System.NonSerialized] private float _defaultCooldown = 1f;
        [System.NonSerialized] private GameplayEffect[] _defaultEffects;
        [System.NonSerialized] private readonly HashSet<GameplayTag> _typeTags = new HashSet<GameplayTag>();
        [System.NonSerialized] private readonly List<GameplayTag> _requiredTags = new List<GameplayTag>();
        [System.NonSerialized] private readonly List<GameplayTag> _blockedTags = new List<GameplayTag>();

        public float cooldownDuration => _cooldownOverride > 0f ? _cooldownOverride : _defaultCooldown;

        /// <summary>Effects actually applied: the inspector override if set, otherwise the code defaults.</summary>
        public GameplayEffect[] Effects
        {
            get
            {
                if (effectsToApply != null && effectsToApply.Length > 0) return effectsToApply;
                return _defaultEffects ??= BuildDefaultEffects() ?? new GameplayEffect[0];
            }
        }

        protected virtual void OnEnable()
        {
            _typeTags.Clear();
            _requiredTags.Clear();
            _blockedTags.Clear();
            Configure();
        }

        // -- Configuration (called from OnEnable, including on the per-character clone) --

        /// <summary>Set identity, default cooldown and type tags. Do not write serialized fields here.</summary>
        protected abstract void Configure();

        /// <summary>Build the effects this ability applies when no override is assigned.</summary>
        protected virtual GameplayEffect[] BuildDefaultEffects() => null;

        protected void SetIdentity(GameplayTag tag, string displayName, float defaultCooldown)
        {
            abilityTag = tag;
            _defaultCooldown = defaultCooldown;
            if (string.IsNullOrEmpty(abilityName) || abilityName == "New Ability")
                abilityName = displayName;
        }

        /// <summary>Category tags (AbilityType.Heal, AbilityType.Mobility...) let AI query by intent.</summary>
        protected void AddTypeTag(GameplayTag typeTag) => _typeTags.Add(typeTag);
        protected void AddRequiredTag(GameplayTag tag) => _requiredTags.Add(tag);
        protected void AddBlockedTag(GameplayTag tag) => _blockedTags.Add(tag);

        public bool HasTypeTag(GameplayTag typeTag) => _typeTags.Contains(typeTag);

        // -- Public API --

        public bool CanActivate(AbilitySystemComponent asc)
        {
            if (isActive) return false;
            if (!IsCoolDownReady(asc)) return false;
            if (!MeetsTagRequirements(asc)) return false;
            return CanActivateContext(asc);
        }

        /// <summary>Ability-specific context check (needs a target, needs an injured ally...).</summary>
        protected virtual bool CanActivateContext(AbilitySystemComponent asc) => true;

        /// <summary>Cooldown scaled by the owner's AbilityCooldownRate attribute.</summary>
        public float GetEffectiveCooldown(AbilitySystemComponent asc)
        {
            float rate = asc != null && asc.Owner != null && asc.Owner.Attributes != null
                ? Mathf.Max(0.01f, asc.Owner.Attributes.abilityCooldownRate.CurrentValue)
                : 1f;
            return cooldownDuration / rate;
        }

        public float GetCooldownRemaining(AbilitySystemComponent asc)
        {
            return Mathf.Max(0f, GetEffectiveCooldown(asc) - (Time.time - lastActivationTime));
        }

        /// <summary>Unscaled remaining cooldown. Prefer the ASC overload.</summary>
        public float GetCooldownRemaining() => GetCooldownRemaining(null);

        public bool IsCoolDownReady(AbilitySystemComponent asc) => GetCooldownRemaining(asc) <= 0f;

        // Called by AbilitySystemComponent when activating this ability
        public void TryActivate(AbilitySystemComponent asc)
        {
            if (!CanActivate(asc)) return;

            lastActivationTime = Time.time;
            isActive = true;

            asc.Owner.Tags.AddTag(GameplayTags.Ability_Active);
            asc.StartAbilityCoroutine(AbilityCoroutine(asc));
        }

        public void EndAbility(AbilitySystemComponent asc)
        {
            if (!isActive) return;
            isActive = false;
            asc.Owner.Tags.RemoveTag(GameplayTags.Ability_Active);
            OnAbilityEnded(asc);
        }

        protected abstract IEnumerator ActivateAbility(AbilitySystemComponent asc);

        // Cleanup when the ability ends; overridden by abilities that hold state (stealth, channels)
        protected virtual void OnAbilityEnded(AbilitySystemComponent asc) { }

        // -- Helpers for derived abilities --

        /// <summary>True while the player holds this ability's input (charge / channel abilities). Always false for AI.</summary>
        protected bool IsInputHeld(AbilitySystemComponent asc)
        {
            var input = asc.Owner.GetComponent<PlayerInputHandler>();
            if (input == null) return false;
            int slot = asc.GetAllAbilities().IndexOf(this);
            return input.IsAbilitySlotHeld(slot);
        }

        protected void ApplyEffectsTo(CharacterBase target, CharacterBase source)
        {
            if (target == null) return;
            var asc = target.AbilitySystem;
            if (asc == null) return;
            foreach (var effect in Effects)
                asc.ApplyEffect(effect, source);
        }

        // -- Private --

        private IEnumerator AbilityCoroutine(AbilitySystemComponent asc)
        {
            try
            {
                yield return ActivateAbility(asc);
            }
            finally
            {
                EndAbility(asc);
            }
        }

        private bool MeetsTagRequirements(AbilitySystemComponent asc)
        {
            var tags = asc.Owner.Tags;
            foreach (var req in _requiredTags)
                if (!tags.HasTag(req)) return false;
            foreach (var block in _blockedTags)
                if (tags.HasTag(block)) return false;
            return true;
        }
    }
}
