using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Utility
{
    /// <summary>
    /// GDD 8.7.1 scoring functions. Base values and modifiers follow the design table; the Combat
    /// Director's AggressionLevel (enemy team only) then scales aggressive actions up and defensive
    /// ones down, which is how the Director influences behaviour without issuing commands.
    /// </summary>
    public static class CommonScoringFunctions
    {
        /// <summary>0.75x .. 1.25x across Aggression 0..1 (default 0.6 gives ~1.05x).</summary>
        public static float AggressionScale(BTContext ctx) => 0.75f + 0.5f * CombatDirector.AggressionFor(ctx.Owner.GetTeam());
        public static float CautionScale(BTContext ctx) => 1.25f - 0.5f * CombatDirector.AggressionFor(ctx.Owner.GetTeam());

        // Score_AttackEnemy: base 50. +20 if enemy threatens the player. +15 if clear LOS. -30 if AI HP < 30%.
        public static float AttackEnemy(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null) return 0f;

            float score = 50f;

            var tm = TeamManager.Instance;
            var player = tm?.GetPlayer(ctx.Owner.GetTeam());
            if (player != null && tm.GetCurrentTarget(target) == player) score += 20f;

            if (ctx.Owner.Perception.IsVisible(target) && ctx.Owner.HasLOS(target)) score += 15f;
            if (ctx.Owner.GetHealthPercentage() < 0.3f) score -= 30f;

            return score * AggressionScale(ctx);
        }

        // Score_TakeCover: base 30. +40 if taking damage. +20 if current position has poor cover. -20 if already in cover.
        public static float TakeCover(BTContext ctx)
        {
            if (ctx.GetTarget() == null) return 0f;
            float score = 30f;

            if (ctx.Owner.IsTakingDamage) score += 40f;

            if (ctx.Owner.IsInCover)
            {
                score -= 20f;
                // Cover still good? If the target can see us here, it isn't.
                if (ctx.Owner.HasLOS(ctx.GetTarget()) && ctx.Owner.IsTakingDamage) score += 20f;
            }
            else
            {
                score += 20f; // standing in the open is poor cover
            }

            return score * CautionScale(ctx);
        }

        // Score_HealAlly: base 0. +80 if any ally < 25% HP and a heal is ready. +20 per additional injured ally.
        public static float HealAlly(BTContext ctx)
        {
            var tm = TeamManager.Instance;
            if (tm == null || !ctx.Owner.AbilitySystem.TryGetReadyAbilityOfType(GameplayTags.AbilityType_Heal, out _))
                return 0f;

            float score = 0f;
            int injured = 0;
            foreach (var ally in tm.GetAliveTeamMembers(ctx.Owner.GetTeam()))
            {
                float hp = ally.GetHealthPercentage();
                if (hp < 0.25f) { score = Mathf.Max(score, 80f); injured++; }
                else if (hp < 0.6f) injured++;
            }
            if (injured > 1) score += 20f * (injured - 1);
            if (score <= 0f && injured > 0) score = 35f; // moderate need still worth a heal between fights
            return score;
        }

        // Score_FlankEnemy: base 20. +30 if a valid flank point exists. +15 if HP > 60%. -40 if Support or Medic.
        public static float FlankEnemy(BTContext ctx, bool isSupportRole)
        {
            var target = ctx.GetTarget();
            if (target == null) return 0f;
            if (ctx.IsTimerActive(BTContext.TIMER_FLANKED)) return 5f; // just finished a flank

            float score = 20f;

            // A flank point is only useful if we can't already shoot the target from here
            bool alreadyHaveShot = ctx.Owner.Perception.IsVisible(target) && ctx.Owner.HasLOS(target);
            if (!alreadyHaveShot) score += 30f;

            if (ctx.Owner.GetHealthPercentage() > 0.6f) score += 15f;
            if (isSupportRole) score -= 40f;
            if (target.Tags.HasTag(GameplayTags.State_InCover)) score += 15f;

            // GDD 8.4.2: approach vector overlap with a team-mate -> forced reroute
            if (ctx.IsTimerActive(BTContext.TIMER_FORCE_FLANK)) score += 60f;

            return score * AggressionScale(ctx);
        }

        // Score_UseAbility: base 40, modulated by the ability's own context function; 0 if not ready.
        public static float UseAbility(BTContext ctx, GameplayTag abilityTag, System.Func<BTContext, float> contextModifier = null)
        {
            if (!PlayerCharacter.CombatAllowed || !ctx.Owner.AbilitySystem.IsAbilityReady(abilityTag)) return 0f;

            float score = 40f;
            if (contextModifier != null) score += contextModifier(ctx);
            return Mathf.Max(0f, score) * CombatDirector.AbilityFrequencyFor(ctx.Owner.GetTeam());
        }

        // Score_Reposition: base 10. +25 if in the same cover > 8s (avoid camping). +20 if a better cover position exists within 15m.
        public static float Reposition(BTContext ctx)
        {
            if (ctx.GetTarget() == null) return 0f;
            float score = 10f;

            if (ctx.Owner.IsInCover && ctx.Owner.StateMachine.TimeInState > 8f) score += 25f;

            var cover = ctx.Owner.CurrentCover;
            if (cover == null || cover.CoverRating < 0.5f)
            {
                var nearest = CoverObject.FindNearest(ctx.Owner.transform.position, 15f, destructibleOnly: false);
                if (nearest != null && nearest != cover) score += 20f;
            }
            return score;
        }

        /// <summary>Preferred-range helper: 1 at the preferred distance, falling off either side.</summary>
        public static float RangeFit(float distance, float preferred)
        {
            if (preferred <= 0f) return 1f;
            float ratio = distance / preferred;
            return Mathf.Clamp01(1f - Mathf.Abs(1f - ratio));
        }
    }
}
