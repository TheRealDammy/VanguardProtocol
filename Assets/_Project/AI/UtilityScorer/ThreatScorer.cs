using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Weighted target selection (GDD 8.1). Every AI on both teams ranks candidates with this.
    /// Teammate AI uses a modified PlayerPriority term: bonus for whoever is attacking the player.
    /// </summary>
    public static class ThreatScorer
    {
        private const float MaxRange = 50f;
        private const float DamageDealtWeight = 2.0f;
        private const float PlayerPriorityBonus = 50f;
        private const float LowHealthModifier = 30f;
        private const float TargetingPenalty = -40f;
        private const float MarkedBonus = 15f;
        private const float CurrentTargetStickiness = 10f; // hysteresis: avoid flip-flopping between equals

        // Damage each character has DEALT this match (attacker -> total). Populated by TeamManager.
        private static readonly Dictionary<CharacterBase, float> DamageRegistry = new Dictionary<CharacterBase, float>();

        public static void RegisterDamage(CharacterBase attacker, float damage)
        {
            if (attacker == null) return;
            DamageRegistry.TryGetValue(attacker, out float total);
            DamageRegistry[attacker] = total + damage;
        }

        public static float GetDamageDealt(CharacterBase attacker)
        {
            return attacker != null && DamageRegistry.TryGetValue(attacker, out float total) ? total : 0f;
        }

        public static void Reset() => DamageRegistry.Clear();

        public static CharacterBase GetHighestThreat(AICharacterBase evaluator, IReadOnlyList<CharacterBase> candidates, Team evaluatorTeam)
        {
            return GetHighestThreat(evaluator, candidates, evaluatorTeam, out _);
        }

        public static CharacterBase GetHighestThreat(AICharacterBase evaluator, IReadOnlyList<CharacterBase> candidates, Team evaluatorTeam, out float bestScore)
        {
            bestScore = float.MinValue;
            if (candidates == null || candidates.Count == 0) return null;

            CharacterBase best = null;
            foreach (var candidate in candidates)
            {
                if (candidate == null || !candidate.IsAlive) continue;
                float score = ComputeScore(evaluator, candidate, evaluatorTeam);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }
            return best;
        }

        public static float ComputeScore(AICharacterBase evaluator, CharacterBase candidate, Team evaluatorTeam)
        {
            float score = 0f;

            // Active threats take priority
            score += GetDamageDealt(candidate) * DamageDealtWeight;

            // Inverse distance
            float distance = Vector3.Distance(evaluator.transform.position, candidate.transform.position);
            score += (1f - Mathf.Clamp01(distance / MaxRange)) * 100f;

            var tm = TeamManager.Instance;
            var player = tm != null ? tm.GetPlayer(evaluatorTeam) : null;

            if (player != null)
            {
                // Teammate variant (GDD 8.1.2): +50 to whichever enemy is targeting the player
                if (tm.GetCurrentTarget(candidate) == player) score += PlayerPriorityBonus;
            }
            else if (candidate is PlayerCharacter)
            {
                // Enemy variant: stay player-focused
                score += PlayerPriorityBonus;
            }

            if (candidate.Tags.HasTag(GameplayTags.State_LowHealth)) score += LowHealthModifier;
            if (candidate.Tags.HasTag(GameplayTags.Status_Marked)) score += MarkedBonus;

            // Distribute focus: penalise targets already engaged by 2+ allies (excluding me)
            if (tm != null && tm.GetTargetingCount(candidate, evaluatorTeam, evaluator) >= 2)
                score += TargetingPenalty;

            if (evaluator.CurrentTarget == candidate) score += CurrentTargetStickiness;

            return score;
        }
    }
}
