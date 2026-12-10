using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Squads;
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

        // Score_Fight: the default combat action (firing position + pop/peek rhythm).
        // Base 55. +15 with a target acquired. +10 Anchor. -25 if pinned in the open. -20 at low HP.
        public static float Fight(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null) return 0f;

            float score = 55f;
            if (ctx.Owner.Perception.IsAcquired(target)) score += 15f;
            if (ctx.Owner.Tags.HasTag(GameplayTags.Squad_Anchor)) score += 10f;
            if (ctx.Owner.Tags.HasTag(GameplayTags.Status_Suppressed) && !ctx.Owner.IsInCover) score -= 25f;

            bool rage = ctx.TryGetData(BTContext.KEY_IGNORE_LOW_HP, out bool ignore) && ignore;
            if (!rage && ctx.Owner.GetHealthPercentage() < 0.3f) score -= 20f;

            return score * AggressionScale(ctx);
        }

        // Score_Push: close on a vulnerable target. Pusher role 70, otherwise only close-range roles.
        public static float Push(BTContext ctx, bool closeRangeRole)
        {
            var target = ctx.GetTarget();
            if (target == null || !ctx.Owner.Perception.Knows(target)) return 0f;
            if (ctx.Owner.GetHealthPercentage() < 0.35f) return 0f;

            bool pusher = ctx.Owner.Tags.HasTag(GameplayTags.Squad_Pusher);
            if (!pusher && !(closeRangeRole && Squad.IsVulnerable(target))) return 0f;

            float score = pusher ? 70f : 55f;
            if (target.GetHealthPercentage() < 0.2f) score += 20f;
            if (target.Tags.HasTag(GameplayTags.Status_Blinded) || target.Tags.HasTag(GameplayTags.Status_Staggered)) score += 15f;
            return score * AggressionScale(ctx);
        }

        // Score_Suppress: no shot on the target, but a clear line to where it's hiding.
        // Base 25. +40 when a squad-mate asked for cover. +10 Anchor. +10 target in cover.
        public static float Suppress(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null || !ctx.Owner.Perception.Knows(target)) return 0f;
            if (ctx.Owner.Perception.IsAcquired(target)) return 0f; // Fight handles direct shots

            Vector3 aim = ctx.Owner.Perception.GetLastKnownPosition(target) + Vector3.up * 1.1f;
            if (Vector3.Distance(ctx.Owner.transform.position, aim) > 40f) return 0f;
            if (!SpatialQuery.HasClearLine(ctx.Owner.AimPoint, aim)) return 0f;

            float score = 25f;
            if (ctx.IsTimerActive("Combat.CoverMe")) score += 40f;
            if (ctx.Owner.Tags.HasTag(GameplayTags.Squad_Anchor)) score += 10f;
            if (target.Tags.HasTag(GameplayTags.State_InCover)) score += 10f;
            return score;
        }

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

        // Score_TakeCover (defensive): break line of sight when hurt or pinned in the open.
        // Base 15. +45 suppressed. +35 taking damage. +20 below 40% HP. -50 if already hidden in cover.
        public static float TakeCover(BTContext ctx)
        {
            if (ctx.GetTarget() == null) return 0f;
            var owner = ctx.Owner;
            float score = 15f;

            if (owner.Tags.HasTag(GameplayTags.Status_Suppressed)) score += 45f;
            if (owner.IsTakingDamage) score += 35f;
            if (owner.GetHealthPercentage() < 0.4f) score += 20f;
            if (owner.IsInCover && (owner.IsCrouched || !owner.IsTakingDamage)) score -= 50f;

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
        public static float FlankEnemy(BTContext ctx, bool isSupportRole) => FlankEnemy(ctx, isSupportRole, null);

        public static float FlankEnemy(BTContext ctx, bool isSupportRole, Squad squad)
        {
            var target = ctx.GetTarget();
            if (target == null) return 0f;
            if (ctx.IsTimerActive(BTContext.TIMER_FLANKED)) return 5f; // just finished a flank
            if (squad != null && squad.HasFlanker(target, ctx.Owner)) return 0f; // one flanker per target

            float score = 20f;

            // A flank point is only useful if we can't already shoot the target from here
            bool alreadyHaveShot = ctx.Owner.Perception.IsVisible(target) && ctx.Owner.HasLOS(target);
            if (!alreadyHaveShot) score += 30f;

            if (ctx.Owner.GetHealthPercentage() > 0.6f) score += 15f;
            if (isSupportRole) score -= 40f;
            if (target.Tags.HasTag(GameplayTags.State_InCover)) score += 15f;

            // GDD 8.4.2: approach vector overlap with a team-mate -> forced reroute
            if (ctx.IsTimerActive(BTContext.TIMER_FORCE_FLANK)) score += 60f;

            // Squad: the assigned flanker goes; the anchor stays put
            if (ctx.Owner.Tags.HasTag(GameplayTags.Squad_Flanker)) score += 40f;
            if (ctx.Owner.Tags.HasTag(GameplayTags.Squad_Anchor)) score -= 30f;
            if (squad != null && squad.AliveCount < 2) score -= 20f; // nobody to pin the target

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
