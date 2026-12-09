using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem
{
    /// <summary>Payload for Gameplay Events (pings, focus fire, director pacing changes).</summary>
    public struct GameplayEventData
    {
        public CharacterBase instigator;
        public CharacterBase target;
        public Vector3 location;
        public float magnitude;
    }

    public class AbilitySystemComponent : MonoBehaviour
    {
        // -- Owner --
        public CharacterBase Owner { get; private set; }

        // -- Abilities (grant order = input slot order) --
        private readonly List<GameplayAbility> _grantedAbilities = new List<GameplayAbility>();

        // -- Active Duration Effects --
        private readonly List<ActiveGameplayEffect> _activeEffects = new List<ActiveGameplayEffect>();

        // -- Events --
        public event Action<GameplayAbility> OnAbilityActivated;
        public event Action<GameplayAbility> OnAbilityCooldownStarted;
        public event Action<GameplayAbility> OnAbilityGranted;
        public event Action<GameplayEffect> OnEffectApplied;
        public event Action<ActiveGameplayEffect> OnEffectRemoved;

        /// <summary>GAS-style Gameplay Event channel. Ping, focus fire and director messages arrive here.</summary>
        public event Action<GameplayTag, GameplayEventData> OnGameplayEvent;

        private void Awake()
        {
            Owner = GetComponent<CharacterBase>();
        }

        private void Update()
        {
            TickActiveEffects();
        }

        // -- Ability Management --

        /// <summary>Grants a clone of the ability so cooldown/active state is per character. Returns the clone.</summary>
        public GameplayAbility GrantAbility(GameplayAbility ability)
        {
            if (ability == null) return null;

            var existing = GetAbilityByTag(ability.abilityTag);
            if (existing != null) return existing;

            var instance = Instantiate(ability);
            instance.name = ability.name;
            _grantedAbilities.Add(instance);
            OnAbilityGranted?.Invoke(instance);
            return instance;
        }

        public void RemoveAbility(GameplayTag abilityTag)
        {
            _grantedAbilities.RemoveAll(a => a.abilityTag == abilityTag);
        }

        public bool TryActivateAbility(GameplayTag abilityTag)
        {
            if (Owner == null || !Owner.IsAlive) return false;
            if (Owner.Tags.HasTag(GameplayTags.Ability_Blocked)) return false;
            if (Owner.Tags.HasTag(GameplayTags.Status_AbilityDisabled)) return false;
            if (Owner.Tags.HasTag(GameplayTags.Status_Staggered)) return false;

            var ability = GetAbilityByTag(abilityTag);
            if (ability == null || !ability.CanActivate(this)) return false;

            ability.TryActivate(this);
            OnAbilityActivated?.Invoke(ability);
            OnAbilityCooldownStarted?.Invoke(ability);
            return true;
        }

        public bool TryActivateSlot(int slot)
        {
            var ability = GetAbilityInSlot(slot);
            return ability != null && TryActivateAbility(ability.abilityTag);
        }

        public GameplayAbility GetAbilityByTag(GameplayTag tag)
        {
            return _grantedAbilities.Find(a => a.abilityTag == tag);
        }

        public GameplayAbility GetAbilityInSlot(int slot)
        {
            return slot >= 0 && slot < _grantedAbilities.Count ? _grantedAbilities[slot] : null;
        }

        public float GetCooldownRemaining(GameplayTag abilityTag)
        {
            var ability = GetAbilityByTag(abilityTag);
            return ability != null ? ability.GetCooldownRemaining(this) : 0f;
        }

        public bool IsAbilityReady(GameplayTag abilityTag)
        {
            if (Owner == null || !Owner.IsAlive) return false;
            if (Owner.Tags.HasTag(GameplayTags.Status_AbilityDisabled)) return false;
            var ability = GetAbilityByTag(abilityTag);
            return ability != null && ability.CanActivate(this);
        }

        /// <summary>Intent query for AI: "do I have a heal ready?" without knowing which role I am.</summary>
        public bool TryGetReadyAbilityOfType(GameplayTag typeTag, out GameplayAbility ability)
        {
            ability = null;
            if (Owner == null || !Owner.IsAlive || Owner.Tags.HasTag(GameplayTags.Status_AbilityDisabled))
                return false;

            foreach (var a in _grantedAbilities)
            {
                if (a.HasTypeTag(typeTag) && a.CanActivate(this))
                {
                    ability = a;
                    return true;
                }
            }
            return false;
        }

        public bool HasAbilityOfType(GameplayTag typeTag)
        {
            foreach (var a in _grantedAbilities)
                if (a.HasTypeTag(typeTag)) return true;
            return false;
        }

        public List<GameplayAbility> GetAllAbilities() => _grantedAbilities;

        // Called by GameplayAbility to route its coroutine through this MonoBehaviour
        public void StartAbilityCoroutine(IEnumerator coroutine)
        {
            StartCoroutine(coroutine);
        }

        // -- Gameplay Events --

        public void HandleGameplayEvent(GameplayTag eventTag, GameplayEventData data)
        {
            OnGameplayEvent?.Invoke(eventTag, data);
        }

        // -- Effect Management --

        public void ApplyEffect(GameplayEffect effect, CharacterBase source)
        {
            if (effect == null || Owner == null || !Owner.IsAlive) return;
            if (!CanApplyEffect(effect)) return;

            switch (effect.durationType)
            {
                case EffectDurationType.Instant:
                    ApplyModifiers(effect, source, null);
                    break;
                case EffectDurationType.Duration:
                case EffectDurationType.Infinite:
                    ApplyDurationEffect(effect, source);
                    break;
            }

            OnEffectApplied?.Invoke(effect);
        }

        public void RemoveEffectByName(string effectName)
        {
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                if (_activeEffects[i].spec.effectName == effectName)
                    ExpireEffect(_activeEffects[i]);
            }
        }

        public void RemoveEffectsGrantingTag(GameplayTag tag)
        {
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                if (_activeEffects[i].grantedTags.Contains(tag))
                    ExpireEffect(_activeEffects[i]);
            }
        }

        public bool HasActiveEffect(string effectName)
        {
            return _activeEffects.Exists(e => e.spec.effectName == effectName);
        }

        // -- Internal Logic --

        private bool CanApplyEffect(GameplayEffect effect)
        {
            foreach (var tagName in effect.requiredTags)
                if (!Owner.Tags.HasTag(new GameplayTag(tagName))) return false;

            foreach (var tagName in effect.blockedTags)
                if (Owner.Tags.HasTag(new GameplayTag(tagName))) return false;

            return true;
        }

        private void ApplyModifiers(GameplayEffect effect, CharacterBase source, ActiveGameplayEffect trackDeltas)
        {
            foreach (var mod in effect.attributeModifiers)
            {
                var attribute = Owner.Attributes.GetAttribute(mod.attributeName);
                if (attribute == null) continue;

                float before = attribute.CurrentValue;
                Owner.Attributes.ApplyModification(new AttributeModification(mod.attributeName, mod.modType, mod.magnitude, source));

                if (trackDeltas != null)
                {
                    trackDeltas.appliedDeltas.TryGetValue(mod.attributeName, out float existing);
                    trackDeltas.appliedDeltas[mod.attributeName] = existing + (attribute.CurrentValue - before);
                }
            }
        }

        private void ApplyDurationEffect(GameplayEffect effect, CharacterBase source)
        {
            // Re-applying an active effect refreshes its duration instead of stacking it
            var existing = _activeEffects.Find(e => e.spec == effect);
            if (existing != null)
            {
                existing.remainingDuration = effect.duration;
                existing.source = source;
                return;
            }

            var activeEffect = new ActiveGameplayEffect(effect, source, Owner);
            foreach (var tag in activeEffect.grantedTags)
                Owner.Tags.AddTag(tag);

            // Periodic effects tick (HoT/DoT). Non-periodic duration effects apply once and revert on expiry.
            bool revertOnExpire = effect.period <= 0f;
            ApplyModifiers(effect, source, revertOnExpire ? activeEffect : null);

            _activeEffects.Add(activeEffect);
        }

        private void TickActiveEffects()
        {
            for (int i = _activeEffects.Count - 1; i >= 0; i--)
            {
                if (i >= _activeEffects.Count) continue; // a tick can remove effects (death)
                var activeEffect = _activeEffects[i];

                if (activeEffect.spec.period > 0f)
                {
                    activeEffect.nextTickTime -= Time.deltaTime;
                    if (activeEffect.nextTickTime <= 0f)
                    {
                        ApplyModifiers(activeEffect.spec, activeEffect.source, null);
                        activeEffect.nextTickTime += activeEffect.spec.period;
                    }
                }

                if (activeEffect.spec.durationType == EffectDurationType.Infinite) continue;

                activeEffect.remainingDuration -= Time.deltaTime;
                if (activeEffect.remainingDuration <= 0f)
                    ExpireEffect(activeEffect);
            }
        }

        private void ExpireEffect(ActiveGameplayEffect activeEffect)
        {
            if (!_activeEffects.Remove(activeEffect)) return;

            // Revert temporary stat changes. Health is never reverted (a heal is not taken back).
            foreach (var kvp in activeEffect.appliedDeltas)
            {
                if (kvp.Key == "Health" || Mathf.Approximately(kvp.Value, 0f)) continue;
                Owner.Attributes.ApplyModification(new AttributeModification(kvp.Key, ModificationType.Additive, -kvp.Value, activeEffect.source));
            }

            foreach (var tag in activeEffect.grantedTags)
            {
                // Another active effect may still grant the same tag
                if (!_activeEffects.Exists(e => e.grantedTags.Contains(tag)))
                    Owner.Tags.RemoveTag(tag);
            }

            OnEffectRemoved?.Invoke(activeEffect);
        }
    }
}
