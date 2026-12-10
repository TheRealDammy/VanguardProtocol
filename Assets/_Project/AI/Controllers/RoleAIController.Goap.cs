using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// GOAP model shared by every role: the sensor that turns the situation into Fact.* tags, the
    /// goals (utility-scored), the common actions, and the cost scaling that layers role, squad
    /// role, Combat Director and in-match tactic memory on top of each AI's personality.
    ///
    /// Example plans the planner finds on its own:
    ///   Eliminate (target dug in)   : BreachingCharge > GoToFiringPosition > EngageFromPosition
    ///   Eliminate (Rook, close)     : Flashbang > Push > AttackInOpen
    ///   Eliminate (Sable)           : GhostStep > Ambush > AttackInOpen
    ///   Eliminate (empty magazine)  : Reload > EngageFromPosition
    ///   Survive (pinned in the open): SuppressiveCover   or   TakeCover   or   Retreat
    ///   Suppress (team-mate moving) : Suppress
    /// </summary>
    public abstract partial class RoleAIController
    {
        protected const float CloseRange = 9f;

        private const string TacticFlank = "Flank";
        private const string TacticPush = "Push";
        private const string TacticOpen = "AttackInOpen";
        private const string TacticCover = "TakeCover";
        private const string TacticRetreat = "Retreat";

        private static bool Has(ulong state, GameplayTag fact) => GoapFacts.Has(state, fact);

        /// <summary>Current sensed value of a fact.</summary>
        protected bool Fact(GameplayTag fact) => _goap != null && GoapFacts.Has(_goap.State, fact);

        // ------------------------------------------------------------------ Setup

        private void ConfigurePlanner()
        {
            _goap.Sensor = SenseWorld;
            _goap.CostScale = ScaleCost;
            _goap.ReplanOnChange = GoapFacts.Bit(F.Fact_HasTarget) | GoapFacts.Bit(F.Fact_TargetVisible)
                                   | GoapFacts.Bit(F.Fact_TargetDisabled) | GoapFacts.Bit(F.Fact_TargetSuppressed)
                                   | GoapFacts.Bit(F.Fact_TargetExposed) | GoapFacts.Bit(F.Fact_Safe)
                                   | GoapFacts.Bit(F.Fact_WeaponLoaded) | GoapFacts.Bit(F.Fact_Healthy)
                                   | GoapFacts.Bit(F.Fact_AllyNeedsHealing) | GoapFacts.Bit(F.Fact_Invisible)
                                   | GoapFacts.Bit(F.Fact_TargetInCloseRange);

            RegisterGoals();
            RegisterCommonActions();

            GoapAgent.OnActionFailed += HandleActionFailed;
            _ai.OnDeath += HandleDeathDuringAction;
        }

        private void RegisterGoals()
        {
            // Get out of the line of fire when it's actually threatening
            _goap.AddGoal(GoapGoal.Create("Survive").Wants(F.Fact_Safe).Priority(ctx =>
            {
                if (!Fact(F.Fact_HasTarget)) return 0f;
                var o = ctx.Owner;
                float p = 0f;
                float hp = o.GetHealthPercentage();
                if (hp < 0.35f) p += 45f;
                if (o.Tags.HasTag(F.Status_Suppressed)) p += 30f;
                if (o.IsTakingDamage && hp < 0.6f) p += 25f;
                if (!Fact(F.Fact_WeaponLoaded) && Fact(F.Fact_TargetVisible)) p += 20f; // reloading in the open
                p += SurviveBonus(ctx);
                if (ctx.TryGetData(BTContext.KEY_IGNORE_LOW_HP, out bool rage) && rage) p *= 0.5f;
                if (_specialProfile == SpecialAIProfile.Hunter) p *= 0.4f;
                return p * CommonCaution(ctx);
            }));

            // Kill the current target
            _goap.AddGoal(GoapGoal.Create("Eliminate").Wants(F.Fact_TargetEliminated).Priority(ctx =>
                Fact(F.Fact_HasTarget) ? 50f * (0.75f + 0.5f * CombatDirector.AggressionFor(ctx.Owner.GetTeam())) : 0f));

            // Keep the target's head down while a squad-mate moves or reloads
            _goap.AddGoal(GoapGoal.Create("PinTarget").Wants(F.Fact_TargetSuppressed).Priority(ctx =>
            {
                if (!Fact(F.Fact_HasTarget) || Fact(F.Fact_TargetVisible) || !Fact(F.Fact_KnowsTargetPosition)) return 0f;
                if (ctx.IsTimerActive(TIMER_COVER_ME)) return 64f;
                if (_ai.Tags.HasTag(F.Squad_Anchor) && _squad != null && _squad.MoverCount > 0) return 57f;
                return 0f;
            }));

            // Heal whoever needs it (only roles with a heal ability ever score)
            _goap.AddGoal(GoapGoal.Create("SupportAlly").Wants(F.Fact_AllyHealed).Priority(ctx =>
            {
                if (!Fact(F.Fact_AllyNeedsHealing)) return 0f;
                var tm = TeamManager.Instance;
                var lowest = tm != null ? tm.GetLowestHPAlly(ctx.Owner.GetTeam()) : null;
                float hp = lowest != null ? lowest.GetHealthPercentage() : 1f;
                float p = hp < 0.3f ? 78f : 46f;
                if (lowest is PlayerCharacter) p += 6f;
                if (ctx.IsTimerActive(BTContext.TIMER_DANGER)) p += 15f;
                return p;
            }));

            // Use quiet moments to top up the magazine
            _goap.AddGoal(GoapGoal.Create("Rearm").Wants(F.Fact_WeaponLoaded).Priority(ctx =>
                !Fact(F.Fact_WeaponLoaded) && !Fact(F.Fact_TargetVisible) ? 55f : 0f));
        }

        private void RegisterCommonActions()
        {
            _goap.AddAction(GoapAction.Create("GoToFiringPosition", new BTAction("GoToFiringPosition", GoToFiringPositionTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .Sets(F.Fact_AtFiringPosition).Sets(F.Fact_TargetInRange)
                .Cost(2f).StateCost(st => Has(st, F.Fact_TargetExposed) ? 0f : 0.8f)
                .When(_ => _specialProfile != SpecialAIProfile.Hunter)
                .Timeout(30f));

            _goap.AddAction(GoapAction.Create("EngageFromPosition", new BTAction("EngageFromPosition", EngageTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_AtFiringPosition).Requires(F.Fact_WeaponLoaded).Requires(F.Fact_TargetInRange)
                .Sets(F.Fact_TargetEliminated)
                .Cost(4f).StateCost(st =>
                {
                    float m = 0f;
                    if (!Has(st, F.Fact_TargetExposed)) m += 3f;     // dug in: worth breaching / flanking first
                    if (Has(st, F.Fact_HasFlankAngle)) m -= 1.5f;    // ...or hitting from the side
                    if (Has(st, F.Fact_TargetSuppressed)) m -= 1.5f;
                    if (Has(st, F.Fact_TargetDisabled)) m -= 2f;
                    if (Has(st, F.Fact_TargetMarked)) m -= 1f;
                    return m;
                })
                .Timeout(40f));

            _goap.AddAction(GoapAction.Create(TacticOpen, new BTAction(TacticOpen, AttackInOpenTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_TargetVisible).Requires(F.Fact_WeaponLoaded)
                .Sets(F.Fact_TargetEliminated)
                .Cost(7f).StateCost(st =>
                {
                    float m = 0f;
                    if (Has(st, F.Fact_TargetInCloseRange) && HoldsCloseRange) m -= 3f;
                    if (Has(st, F.Fact_TargetDisabled)) m -= 2f;
                    if (Has(st, F.Fact_HasFlankAngle)) m -= 1.5f;
                    if (!Has(st, F.Fact_Safe) && !Has(st, F.Fact_Invisible)) m += 2f;
                    return m;
                })
                .Timeout(30f));

            _goap.AddAction(GoapAction.Create("Reload", new BTAction("Reload", ReloadTick))
                .RequiresNot(F.Fact_WeaponLoaded)
                .Sets(F.Fact_WeaponLoaded)
                .Cost(1f).StateCost(st => !Has(st, F.Fact_InCover) && Has(st, F.Fact_TargetVisible) ? 2f : 0f)
                .Timeout(6f));

            _goap.AddAction(GoapAction.Create(TacticCover, new BTAction(TacticCover, TakeCoverTick))
                .Requires(F.Fact_HasTarget)
                .Sets(F.Fact_Safe).Sets(F.Fact_InCover)
                .Cost(2.5f)
                .When(ctx => _specialProfile != SpecialAIProfile.Hunter && !ctx.IsTimerActive(TIMER_NO_COVER))
                .Timeout(12f));

            _goap.AddAction(GoapAction.Create(TacticRetreat, new BTTask_Retreat(12f))
                .Sets(F.Fact_Safe)
                .Cost(6f)
                .Timeout(10f));

            _goap.AddAction(GoapAction.Create(TacticFlank, new BTAction(TacticFlank, FlankTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_Healthy)
                .RequiresNot(F.Fact_HasFlankAngle)
                .Sets(F.Fact_HasFlankAngle).Sets(F.Fact_AtFiringPosition).Sets(F.Fact_TargetInRange)
                .Cost(6.5f).StateCost(st => Has(st, F.Fact_TargetExposed) ? 0f : -2f)
                .CostModifier(ctx => ctx.IsTimerActive(BTContext.TIMER_FORCE_FLANK) ? -3f : 0f) // GDD 8.4.2 lane deconfliction
                .When(ctx =>
                {
                    var t = ctx.GetTarget();
                    if (ctx.IsTimerActive(BTContext.TIMER_FLANKED) || _ai.Tags.HasTag(F.Squad_Anchor)) return false;
                    if (_squad != null && (_squad.AliveCount < 2 || _squad.HasFlanker(t, _ai))) return false;
                    return true;
                })
                .Timeout(16f));

            _goap.AddAction(GoapAction.Create(TacticPush, new BTAction(TacticPush, PushTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_Healthy)
                .Sets(F.Fact_TargetInCloseRange).Sets(F.Fact_TargetVisible)
                .Cost(5f).CostModifier(ctx => (HoldsCloseRange ? 0f : 3f) + (Squad.IsVulnerable(ctx.GetTarget()) ? -1.5f : 0f))
                .StateCost(st => Has(st, F.Fact_TargetDisabled) ? -2.5f : 0f)
                .Timeout(8f));

            _goap.AddAction(GoapAction.Create("Suppress", new BTAction("Suppress", SuppressTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_WeaponLoaded)
                .RequiresNot(F.Fact_TargetVisible)
                .Sets(F.Fact_TargetSuppressed)
                .Cost(2.5f)
                .When(ctx =>
                {
                    var t = ctx.GetTarget();
                    if (t == null) return false;
                    Vector3 aim = ctx.Owner.Perception.GetLastKnownPosition(t) + Vector3.up * 1.1f;
                    return Vector3.Distance(ctx.Owner.transform.position, aim) < 45f && SpatialQuery.HasClearLine(ctx.Owner.AimPoint, aim);
                })
                .Timeout(5f));

            _goap.AddAction(GoapAction.Create("Investigate", new BTAction("Investigate", InvestigateTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition)
                .RequiresNot(F.Fact_TargetVisible)
                .Sets(F.Fact_TargetVisible)
                .Cost(4f)
                .Timeout(12f));

            _goap.AddAction(GoapAction.Create("HealAlly", new BTTask_SupportAlly(HealRange, 0.6f))
                .Requires(F.Fact_AllyNeedsHealing)
                .Sets(F.Fact_AllyHealed)
                .Cost(1.5f)
                .When(ctx => ctx.Owner.AbilitySystem.TryGetReadyAbilityOfType(F.AbilityType_Heal, out _))
                .Timeout(10f));
        }

        // ------------------------------------------------------------------ Role hooks

        /// <summary>Add a role ability as a GOAP action: valid only while the ability is ready.</summary>
        protected GoapAction AbilityAction(string id, GameplayTag abilityTag, BTNode customNode = null)
        {
            var action = GoapAction.Create(id, customNode ?? new BTTask_UseAbility(abilityTag))
                .When(_ => PlayerCharacter.CombatAllowed && _ai.AbilitySystem.IsAbilityReady(abilityTag))
                .Timeout(customNode != null ? 10f : 2f);
            _goap.AddAction(action);
            return action;
        }

        // -- Reflexes: abilities that help whatever the plan is (buffs, marks) fire without planning --

        private readonly System.Collections.Generic.List<(GameplayTag tag, System.Func<BTContext, bool> when, System.Action<BTContext> before)> _reflexes
            = new System.Collections.Generic.List<(GameplayTag, System.Func<BTContext, bool>, System.Action<BTContext>)>();
        private float _reflexTimer;

        /// <summary>
        /// An ability fired opportunistically, alongside the current plan, whenever its condition
        /// holds (e.g. Spotter on a newly seen target, Combat Stim on an engaged ally).
        /// </summary>
        protected void RegisterReflex(GameplayTag abilityTag, System.Func<BTContext, bool> when, System.Action<BTContext> before = null)
            => _reflexes.Add((abilityTag, when, before));

        private void UpdateReflexes()
        {
            var ctx = Ctx;
            if (ctx == null || _reflexes.Count == 0 || !PlayerCharacter.CombatAllowed) return;
            _reflexTimer -= Time.deltaTime;
            if (_reflexTimer > 0f) return;
            _reflexTimer = 0.4f;

            foreach (var reflex in _reflexes)
            {
                if (!_ai.AbilitySystem.IsAbilityReady(reflex.tag) || !reflex.when(ctx)) continue;
                reflex.before?.Invoke(ctx);
                if (_ai.AbilitySystem.TryActivateAbility(reflex.tag)) return; // one per tick
            }
        }

        /// <summary>A registered action by id, so roles can extend shared actions (extra costs / conditions).</summary>
        protected GoapAction FindAction(string id)
        {
            foreach (var a in _goap.Actions) if (a.Id == id) return a;
            return null;
        }

        /// <summary>Role cost tuning (multiplier). Override per role.</summary>
        protected virtual float RoleCostScale(GoapAction action, BTContext ctx) => 1f;

        /// <summary>Extra Survive priority (e.g. sniper with an enemy inside 15m).</summary>
        protected virtual float SurviveBonus(BTContext ctx) => 0f;

        private float ScaleCost(GoapAction action, BTContext ctx)
        {
            float scale = RoleCostScale(action, ctx);
            string tactic = action.Tactic;

            // Squad roles (SquadCoordinator)
            if (tactic == TacticFlank)
            {
                if (_ai.Tags.HasTag(F.Squad_Flanker)) scale *= 0.45f;
                if (IsSupportRole) scale *= 1.6f;
            }
            if (tactic == TacticPush && _ai.Tags.HasTag(F.Squad_Pusher)) scale *= 0.5f;

            // Combat Director: aggression makes risky tactics cheaper and defensive ones dearer
            float aggression = CombatDirector.AggressionFor(_ai.GetTeam());
            if (tactic == TacticFlank || tactic == TacticPush || tactic == TacticOpen) scale *= 1.25f - 0.5f * aggression;
            if (tactic == TacticCover || tactic == TacticRetreat) scale *= 0.75f + 0.5f * aggression;

            // Hunter: relentless
            if (_specialProfile == SpecialAIProfile.Hunter && (tactic == TacticPush || tactic == TacticOpen)) scale *= 0.5f;

            // What the player has punished this match
            if (_squad != null) scale *= _squad.TacticPenalty(tactic);
            return scale;
        }

        private float CommonCaution(BTContext ctx) => 1.25f - 0.5f * CombatDirector.AggressionFor(ctx.Owner.GetTeam());

        // ------------------------------------------------------------------ In-match learning

        private void HandleDeathDuringAction(CharacterBase _)
        {
            var action = _goap != null ? _goap.CurrentAction : null;
            if (action != null && _squad != null) _squad.PunishTactic(action.Tactic, 0.6f);
        }

        private void HandleActionFailed(GoapAgent agent, GoapAction action)
        {
            if (agent != _goap || _squad == null) return;
            if (_ai.IsTakingDamage) _squad.PunishTactic(action.Tactic, 0.2f); // bailed out under fire
        }

        // ------------------------------------------------------------------ Sensor

        private ulong SenseWorld(BTContext ctx)
        {
            var o = ctx.Owner;
            var t = ctx.GetTarget();
            ulong s = 0;

            bool hasTarget = t != null && t.IsAlive;
            s = GoapFacts.Set(s, F.Fact_HasTarget, hasTarget);
            if (hasTarget)
            {
                float d = o.GetDistanceToTarget(t);
                s = GoapFacts.Set(s, F.Fact_TargetVisible, o.Perception.IsAcquired(t) && o.HasLOS(t));
                s = GoapFacts.Set(s, F.Fact_KnowsTargetPosition, o.Perception.Knows(t));
                s = GoapFacts.Set(s, F.Fact_TargetInRange, d <= EngagementBand.y * 1.15f);
                s = GoapFacts.Set(s, F.Fact_TargetInCloseRange, d <= CloseRange);
                s = GoapFacts.Set(s, F.Fact_TargetExposed, !t.Tags.HasTag(F.State_InCover));
                s = GoapFacts.Set(s, F.Fact_TargetSuppressed, t.Tags.HasTag(F.Status_Suppressed));
                s = GoapFacts.Set(s, F.Fact_TargetDisabled, t.Tags.HasTag(F.Status_Blinded) || t.Tags.HasTag(F.Status_Staggered));
                s = GoapFacts.Set(s, F.Fact_TargetMarked, t.Tags.HasTag(F.Status_Marked));
                s = GoapFacts.Set(s, F.Fact_TargetAbilitiesDisabled, t.Tags.HasTag(F.Status_AbilityDisabled));
                s = GoapFacts.Set(s, F.Fact_HasFlankAngle, HasFlankAngle(o, t));
            }

            s = GoapFacts.Set(s, F.Fact_AtFiringPosition, IsAtFiringPosition(ctx));
            s = GoapFacts.Set(s, F.Fact_InCover, o.IsInCover);
            s = GoapFacts.Set(s, F.Fact_Safe, IsSafe(o));
            var weapon = _shooter != null ? _shooter.Weapon : null;
            s = GoapFacts.Set(s, F.Fact_WeaponLoaded, weapon == null || (!weapon.IsReloading && weapon.AmmoFraction > 0.2f));
            s = GoapFacts.Set(s, F.Fact_Healthy, o.GetHealthPercentage() > 0.4f);
            s = GoapFacts.Set(s, F.Fact_Invisible, o.Tags.HasTag(F.Status_Invisible));

            bool allyNeeds = AllyNeedsHealing(o);
            s = GoapFacts.Set(s, F.Fact_AllyNeedsHealing, allyNeeds);
            s = GoapFacts.Set(s, F.Fact_AllyHealed, !allyNeeds);
            return s;
        }

        /// <summary>
        /// Safe = not standing in a known line of fire (TacticalMap), not being hit, not pinned.
        /// Crouched behind cover counts the map's standing exposure at a fraction.
        /// </summary>
        private bool IsSafe(AICharacterBase o)
        {
            if (o.TimeSinceDamaged < 1f) return false;
            if (o.Tags.HasTag(F.Status_Suppressed) && !o.IsInCover) return false;
            var map = TacticalMap.Instance;
            float danger = map != null ? map.Danger(o.GetTeam(), o.transform.position) : 0f;
            if (o.IsCrouched && o.IsInCover) danger *= 0.3f;
            return danger < 0.45f;
        }

        /// <summary>Behind or beside the target, or at a clearly different angle from team-mates on it.</summary>
        private bool HasFlankAngle(AICharacterBase o, CharacterBase t)
        {
            Vector3 fromTarget = Vector3.ProjectOnPlane(o.transform.position - t.transform.position, Vector3.up).normalized;
            if (Vector3.Angle(t.transform.forward, fromTarget) > 110f) return true;
            if (_squad == null) return false;

            bool anyMate = false;
            foreach (var m in _squad.Members)
            {
                if (m == null || m == o || !m.IsAlive || m.CurrentTarget != t) continue;
                anyMate = true;
                Vector3 theirs = Vector3.ProjectOnPlane(m.transform.position - t.transform.position, Vector3.up).normalized;
                if (Vector3.Angle(fromTarget, theirs) < 60f) return false;
            }
            return anyMate;
        }

        private bool AllyNeedsHealing(AICharacterBase o)
        {
            if (!o.AbilitySystem.HasAbilityOfType(F.AbilityType_Heal)) return false;
            var tm = TeamManager.Instance;
            if (tm == null) return false;
            foreach (var ally in tm.GetAliveTeamMembers(o.GetTeam()))
                if (ally.GetHealthPercentage() < 0.6f && Vector3.Distance(ally.transform.position, o.transform.position) < 30f) return true;
            return false;
        }

        protected static bool TargetHasKeyAbilities(BTContext ctx)
        {
            var asc = ctx.GetTarget() != null ? ctx.GetTarget().AbilitySystem : null;
            return asc != null && (asc.HasAbilityOfType(F.AbilityType_Heal) || asc.HasAbilityOfType(F.AbilityType_Defensive));
        }
    }
}
