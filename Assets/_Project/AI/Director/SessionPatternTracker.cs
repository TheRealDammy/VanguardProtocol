using System.Collections.Generic;
using System.Linq;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Director
{
    /// <summary>One finished match, from the player's point of view (GDD 8.5.1 FPlayerPatternData).</summary>
    public class MatchPatternRecord
    {
        public string firstTargetRole;       // role tag of the first enemy the player eliminated
        public MapZone preferredZone;        // zone the player spent the most time in
        public int abilityUses;
        public float survivalTime;           // seconds the player stayed alive in combat
        public float matchDuration;
        public bool playerWon;
    }

    /// <summary>What the Adaptive AI will change for the next match.</summary>
    public struct AdaptationPlan
    {
        public bool sniperRelocates;          // player killed the sniper first 2+ matches
        public MapZone prePositionZone;       // player keeps favouring this zone
        public bool deprioritiseDisruption;   // player rarely uses abilities
        public float aggressionScale;         // < 1 when the player is dying fast
        public float coordinationRadius;      // > 20 on a win streak
        public List<string> reasons;

        public static AdaptationPlan Default => new AdaptationPlan
        {
            prePositionZone = MapZone.None, aggressionScale = 1f, coordinationRadius = 20f, reasons = new List<string>()
        };
    }

    /// <summary>
    /// Session-persistent player pattern data (GDD 8.5). Static, so it survives the scene reload
    /// used for replay, and resets when the game restarts: the AI adapts to how the player is
    /// playing today, not to a permanent profile.
    /// </summary>
    public static class SessionPatternTracker
    {
        private static readonly List<MatchPatternRecord> Records = new List<MatchPatternRecord>();

        public static IReadOnlyList<MatchPatternRecord> Matches => Records;

        public static void AddRecord(MatchPatternRecord record)
        {
            if (record != null) Records.Add(record);
        }

        public static void Clear() => Records.Clear();

        public static float AverageSurvivalTime => Records.Count == 0 ? 0f : Records.Average(r => r.survivalTime);

        public static int CurrentWinStreak
        {
            get
            {
                int streak = 0;
                for (int i = Records.Count - 1; i >= 0 && Records[i].playerWon; i--) streak++;
                return streak;
            }
        }

        public static AdaptationPlan BuildPlan()
        {
            var plan = AdaptationPlan.Default;
            if (Records.Count == 0) return plan;

            // 1. Player kills the sniper first in 2+ matches -> enemy sniper relocates every 20s
            int sniperFirst = Records.Count(r => r.firstTargetRole == "Role.Sniper");
            if (sniperFirst >= 2)
            {
                plan.sniperRelocates = true;
                plan.reasons.Add($"Player eliminated the sniper first in {sniperFirst} matches: enemy sniper relocates every 20s");
            }

            // 2. Player favours a zone -> pre-position one enemy there (soft counter)
            var zoneGroups = Records.Where(r => r.preferredZone != MapZone.None)
                                    .GroupBy(r => r.preferredZone)
                                    .OrderByDescending(g => g.Count()).FirstOrDefault();
            if (zoneGroups != null && zoneGroups.Count() >= 2 && zoneGroups.Count() * 2 > Records.Count)
            {
                plan.prePositionZone = zoneGroups.Key;
                plan.reasons.Add($"Player favours {zoneGroups.Key}: one enemy pre-positions there");
            }

            // 3. Player rarely uses abilities -> disruption is wasted, reallocate to aggression
            float usesPerMinute = Records.Sum(r => r.abilityUses) / System.Math.Max(1f, Records.Sum(r => r.matchDuration) / 60f);
            if (usesPerMinute < 1f)
            {
                plan.deprioritiseDisruption = true;
                plan.reasons.Add($"Player uses {usesPerMinute:F1} abilities/min: enemy saboteur favours aggression over disruption");
            }

            // 4. Player dies quickly (< 60s average) -> 20% less initial aggression
            if (AverageSurvivalTime > 0f && AverageSurvivalTime < 60f)
            {
                plan.aggressionScale = 0.8f;
                plan.reasons.Add($"Average survival {AverageSurvivalTime:F0}s: initial aggression -20%");
            }

            // 5. Player wins 3 in a row -> enemies coordinate over 30m instead of 20m
            if (CurrentWinStreak >= 3)
            {
                plan.coordinationRadius = 30f;
                plan.reasons.Add($"Win streak {CurrentWinStreak}: coordination radius 20m -> 30m");
            }

            return plan;
        }
    }
}
