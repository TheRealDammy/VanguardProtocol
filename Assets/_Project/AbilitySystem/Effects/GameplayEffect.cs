using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem
{
    public enum EffectDurationType
    {
        Instant,
        Duration,
        Infinite
    }

    [System.Serializable]
    public class AttributeModifierConfig
    {
        public string attributeName;
        public float magnitude;
        public ModificationType modType;
    }

    [CreateAssetMenu(fileName = "GE_", menuName = "Vanguard Protocol/Gameplay Effect")]
    public class GameplayEffect : ScriptableObject
    {
        [Header("Identity")]
        public string effectName = "New Effect";

        [Header("Duration")]
        public EffectDurationType durationType = EffectDurationType.Instant;
        public float duration = 0f; // ignored if instant or infinite
        public float period = 0f;   // > 0 = periodic tick (heal/damage over time)

        [Header("Modifiers")]
        public List<AttributeModifierConfig> attributeModifiers = new List<AttributeModifierConfig>();

        [Header("Tags")]
        public List<string> grantedTags = new List<string>();  // Added to the target while the effect is active
        public List<string> requiredTags = new List<string>(); // Target must have these for the effect to apply
        public List<string> blockedTags = new List<string>();  // Target with any of these is immune

        // -- Runtime factory --
        // Lets abilities define their effects in code, so a role kit works without authored assets.

        public static GameplayEffect Create(string name, EffectDurationType type, float duration = 0f, float period = 0f)
        {
            var effect = CreateInstance<GameplayEffect>();
            effect.name = name;
            effect.effectName = name;
            effect.durationType = type;
            effect.duration = duration;
            effect.period = period;
            return effect;
        }

        public GameplayEffect WithModifier(string attribute, ModificationType modType, float magnitude)
        {
            attributeModifiers.Add(new AttributeModifierConfig { attributeName = attribute, modType = modType, magnitude = magnitude });
            return this;
        }

        public GameplayEffect GrantingTag(GameplayTag tag)
        {
            grantedTags.Add(tag.name);
            return this;
        }

        public GameplayEffect BlockedBy(GameplayTag tag)
        {
            blockedTags.Add(tag.name);
            return this;
        }
    }

    // Runtime instance of an applied Duration/Infinite GameplayEffect
    public class ActiveGameplayEffect
    {
        public GameplayEffect spec;
        public CharacterBase source;
        public CharacterBase target;
        public float remainingDuration;
        public float nextTickTime; // for periodic effects
        public List<GameplayTag> grantedTags = new List<GameplayTag>();

        // Attribute deltas applied when a non-periodic duration effect started; reverted on expiry.
        // This is what makes "Slowed for 3s" restore MoveSpeed afterwards.
        public readonly Dictionary<string, float> appliedDeltas = new Dictionary<string, float>();

        public ActiveGameplayEffect(GameplayEffect spec, CharacterBase source, CharacterBase target)
        {
            this.spec = spec;
            this.source = source;
            this.target = target;
            remainingDuration = spec.duration;
            nextTickTime = spec.period > 0f ? spec.period : float.MaxValue;
            foreach (var tagName in spec.grantedTags)
                grantedTags.Add(new GameplayTag(tagName));
        }
    }
}
