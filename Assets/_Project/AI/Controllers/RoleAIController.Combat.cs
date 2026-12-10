using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Combat;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Combat behaviours shared by every role, as the BT nodes behind GOAP actions. Each tick
    /// returns Running while working, Success when its effect is achieved, Failure when it can't
    /// be (the agent then replans). The core idea: an AI never fights from wherever it
    /// happens to be standing. It asks SpatialQuery.FindFiringPosition for a spot it can shoot
    /// from AND hide at, earns a squad move token, bounds there cover-to-cover, then fights with
    /// the rhythm the position allows:
    ///
    ///   PopUp  (waist-high cover)  crouch -> stand and burst -> crouch, reload while down
    ///   Peek   (tall cover)        hide -> side-step out and burst -> back
    ///   Open   (no cover)          short strafes while firing
    ///
    /// Positions expire, get abandoned when a known enemy can see the hiding spot (flanked), and
    /// are re-queried after repeated pop-ups with no target, so the AI keeps moving with purpose
    /// rather than standing still or walking straight at the player.
    /// </summary>
    public abstract partial class RoleAIController
    {
        // -- Blackboard keys owned by the combat behaviours --
        protected const string KEY_STANCE = "Combat.Stance";
        private const string KEY_PEEK_POINT = "Combat.PeekPoint";
        private const string KEY_POS_ARRIVED = "Combat.Arrived";
        private const string KEY_POS_EXPIRES = "Combat.Expires";
        private const string KEY_POPPED = "Combat.Popped";
        private const string KEY_POP_SAW_TARGET = "Combat.PopSaw";
        private const string KEY_FAILED_POPS = "Combat.FailedPops";
        private const string KEY_BOUND_POINT = "Combat.BoundPoint";
        private const string KEY_SAFE_POINT = "Combat.SafePoint";
        private const string KEY_SAFE_COVER = "Combat.SafeCover";
        private const string KEY_SAFE_TIME = "Combat.SafeTime";
        private const string KEY_FLANK_VIA = "Combat.FlankVia";
        private const string KEY_FLANK_STARTED = "Combat.FlankStarted";
        private const string KEY_PUSH_STARTED = "Combat.PushStarted";
        private const string KEY_LAST_SHOT_CHANCE = "Combat.LastShotChance";
        private const string KEY_SUPPRESS_STARTED = "Combat.SuppressStarted";

        private const string TIMER_PHASE = "Combat.Phase";
        private const string TIMER_REQUERY = "Combat.Requery";
        private const string TIMER_EXPOSURE = "Combat.Exposure";
        private const string TIMER_BOUND_HOLD = "Combat.BoundHold";
        private const string TIMER_SAFE_HOLD = "Combat.SafeHold";
        protected const string TIMER_COVER_ME = "Combat.CoverMe";

        protected AIShooter _shooter;
        protected Squads.Squad _squad;

        /// <summary>Engagement band for firing positions, from the weapon's preferred range.</summary>
        protected virtual Vector2 EngagementBand => new Vector2(PreferredRange * 0.6f, PreferredRange * 1.35f);

        /// <summary>Seconds a position is held before the AI considers relocating.</summary>
        protected virtual Vector2 PositionHoldTime => _ai.Tags.HasTag(GameplayTags.Squad_Anchor) ? new Vector2(12f, 18f) : new Vector2(7f, 12f);

        // ------------------------------------------------------------------ Fight

        /// <summary>GOAP GoToFiringPosition: query a firing position (if none) and travel to it. Success on arrival.</summary>
        protected BTNodeStatus GoToFiringPositionTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;
            if (!owner.StateMachine.IsInState(AIStateType.Engaging)) owner.StateMachine.TransitionTo(AIStateType.Engaging);

            if (!ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 position))
            {
                if (ctx.IsTimerActive(TIMER_REQUERY)) return BTNodeStatus.Running;
                ctx.SetTimer(TIMER_REQUERY, 1f);
                if (!QueryFiringPosition(ctx, target, owner.transform.position, 14f)) return BTNodeStatus.Failure;
                position = ctx.TryGetData<Vector3>(BTContext.KEY_COVER_POINT);
            }

            if (FlatDistance(owner.transform.position, position) <= 1f)
            {
                Arrive(ctx, position);
                return BTNodeStatus.Success;
            }
            return TravelToPosition(ctx, target, position);
        }

        /// <summary>
        /// GOAP EngageFromPosition: fight from the reached position with its stance rhythm.
        /// Success when the target dies. Clearing the position (flanked, useless, expired for a
        /// better one) makes AtFiringPosition false, so the agent replans a move.
        /// </summary>
        protected BTNodeStatus EngageTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null || !target.IsAlive) return BTNodeStatus.Success;
            if (!ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 position)) return BTNodeStatus.Failure;
            if (FlatDistance(owner.transform.position, position) > 1.5f) return BTNodeStatus.Failure;
            if (!owner.StateMachine.IsInState(AIStateType.Engaging)) owner.StateMachine.TransitionTo(AIStateType.Engaging);
            if (!ctx.HasData(KEY_POS_ARRIVED)) Arrive(ctx, position);

            // Held long enough: is there a clearly better spot now? (same spot = stay)
            if (ctx.TryGetData(KEY_POS_EXPIRES, out float expires) && Time.time > expires && !ctx.IsTimerActive(TIMER_REQUERY))
            {
                ctx.SetTimer(TIMER_REQUERY, 1f);
                if (!QueryFiringPosition(ctx, target, position, 14f)) ctx.SetData(KEY_POS_EXPIRES, Time.time + 4f);
                if (FlatDistance(owner.transform.position, ctx.TryGetData<Vector3>(BTContext.KEY_COVER_POINT)) > 1.5f)
                {
                    Callouts.Say(owner, CalloutType.Moving);
                    return BTNodeStatus.Failure; // new position chosen: replan the move
                }
            }

            return HoldPosition(ctx, target, position);
        }

        /// <summary>GOAP AttackInOpen: no cover, just fight. Fails if the target stays out of sight.</summary>
        protected BTNodeStatus AttackInOpenTick(BTContext ctx)
        {
            var target = ctx.GetTarget();
            if (target == null || !target.IsAlive) return BTNodeStatus.Success;
            if (!ctx.Owner.StateMachine.IsInState(AIStateType.Engaging)) ctx.Owner.StateMachine.TransitionTo(AIStateType.Engaging);

            if (BTCombat.CanShoot(ctx, out _, out _)) ctx.SetData(KEY_LAST_SHOT_CHANCE, Time.time);
            else if (Time.time - ctx.TryGetData<float>(KEY_LAST_SHOT_CHANCE) > 2.5f) return BTNodeStatus.Failure;

            OpenFight(ctx, target);
            return BTNodeStatus.Running;
        }

        /// <summary>GOAP Reload: reload now, from cover if we have it.</summary>
        protected BTNodeStatus ReloadTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var weapon = _shooter.Weapon;
            if (weapon == null) return BTNodeStatus.Failure;
            _shooter.CeaseFire();
            owner.StopMoving();
            if (owner.IsInCover) owner.SetCrouched(true);

            if (weapon.IsReloading) return BTNodeStatus.Running;
            if (weapon.AmmoFraction >= 0.99f) return BTNodeStatus.Success;
            return weapon.StartReload() ? BTNodeStatus.Running : BTNodeStatus.Failure;
        }

        /// <summary>GOAP Investigate: go where the target is predicted to be (TacticalMap), carefully.</summary>
        protected BTNodeStatus InvestigateTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;
            if (owner.Perception.IsAcquired(target)) return BTNodeStatus.Success;

            var map = TacticalMap.Instance;
            Vector3 predicted = map != null ? map.PredictPosition(owner.GetTeam(), target, 1f) : owner.Perception.GetLastKnownPosition(target);
            Vector3 toMe = Vector3.ProjectOnPlane(owner.transform.position - predicted, Vector3.up).normalized;
            Vector3 goal = SampleNavMesh(predicted + toMe * Mathf.Clamp(PreferredRange * 0.5f, 4f, 10f));

            if (_squad != null && !_squad.RequestMove(owner, 4f)) { owner.StopMoving(); return BTNodeStatus.Running; }
            owner.SetCrouched(false);
            owner.SetSpeedMultiplier(0.9f); // careful
            MoveCurved(owner, goal, target);

            if (FlatDistance(owner.transform.position, goal) < 1.5f)
            {
                if (_squad != null) _squad.EndMove(owner);
                return BTNodeStatus.Failure; // nothing here: the planner tries something else
            }
            return BTNodeStatus.Running;
        }

        /// <summary>Choose a firing position near <paramref name="around"/>. Roles can override (sniper: high ground).</summary>
        protected virtual bool QueryFiringPosition(BTContext ctx, CharacterBase target, Vector3 around, float radius)
        {
            var band = EngagementBand;
            var result = SpatialQuery.FindFiringPosition(ctx.Owner, target, ctx.Owner.Perception.Known, band.x, band.y, radius, around);
            if (!result.found) return false;
            bool same = ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 current) && (result.point - current).sqrMagnitude < 2.25f;
            SetFiringPosition(ctx, result, keepArrival: same);
            return true;
        }

        private void Arrive(BTContext ctx, Vector3 position)
        {
            var owner = ctx.Owner;
            owner.SetSpeedMultiplier(1f);
            if (_squad != null) { _squad.EndMove(owner); _squad.Reserve(owner, position); }
            ctx.ClearData(KEY_BOUND_POINT);
            if (ctx.HasData(KEY_POS_ARRIVED)) return;

            ctx.SetData(KEY_POS_ARRIVED, Time.time);
            var hold = PositionHoldTime;
            ctx.SetData(KEY_POS_EXPIRES, Time.time + Random.Range(hold.x, hold.y));
            ctx.SetData(KEY_FAILED_POPS, 0);
            var cover = ctx.TryGetData<CoverObject>(BTContext.KEY_COVER_OBJECT);
            if (cover != null) owner.SetCover(cover);
        }

        /// <summary>True when standing on the current firing position (GOAP fact AtFiringPosition).</summary>
        protected bool IsAtFiringPosition(BTContext ctx)
            => ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 p) && FlatDistance(ctx.Owner.transform.position, p) <= 1.5f;

        private BTNodeStatus TravelToPosition(BTContext ctx, CharacterBase target, Vector3 position)
        {
            var owner = ctx.Owner;

            // Holding at an intermediate bound point
            if (ctx.IsTimerActive(TIMER_BOUND_HOLD))
            {
                owner.StopMoving();
                Shoot(ctx, 1f);
                return BTNodeStatus.Running;
            }

            bool exposedInOpen = !owner.IsInCover && (owner.IsTakingDamage || owner.Tags.HasTag(GameplayTags.Status_Suppressed));
            if (_squad != null && !_squad.RequestMove(owner, 5f, urgent: exposedInOpen))
            {
                // Overwatch: a squad-mate is moving, so this one holds and covers
                owner.StopMoving();
                if (!Shoot(ctx, 1f) && owner.IsInCover && !owner.IsCrouched) owner.SetCrouched(true);
                return BTNodeStatus.Running;
            }

            // Long moves are split into cover-to-cover bounds
            Vector3 destination = position;
            if (Vector3.Distance(owner.transform.position, position) > 14f)
            {
                if (!ctx.TryGetData(KEY_BOUND_POINT, out Vector3 bound) || FlatDistance(owner.transform.position, bound) < 1.2f)
                {
                    if (ctx.HasData(KEY_BOUND_POINT))
                    {
                        // Arrived at a bound: pause, let the squad move, then continue
                        ctx.ClearData(KEY_BOUND_POINT);
                        ctx.SetTimer(TIMER_BOUND_HOLD, Random.Range(0.6f, 1.3f));
                        if (_squad != null) _squad.EndMove(owner);
                        if (CoverObject.FindNearest(owner.transform.position, 1.8f, false) != null) owner.SetCrouched(true);
                        return BTNodeStatus.Running;
                    }
                    var step = SpatialQuery.FindAdvancePoint(owner, position, 10f);
                    bound = step.found ? step.point : position;
                    ctx.SetData(KEY_BOUND_POINT, bound);
                }
                destination = bound;
            }

            bool seen = target.IsAlive && SpatialQuery.HasClearLine(target.AimPoint, owner.AimPoint);
            owner.SetSpeedMultiplier(seen ? 1.3f : 1.1f); // sprint across open ground
            MoveCurved(owner, destination, target);
            Shoot(ctx, 0.8f);
            return BTNodeStatus.Running;
        }

        private BTNodeStatus HoldPosition(BTContext ctx, CharacterBase target, Vector3 position)
        {
            var owner = ctx.Owner;
            var stance = ctx.TryGetData<FiringStance>(KEY_STANCE);

            // Flanked: an enemy can see the hiding spot. Abandon it now.
            if (stance != FiringStance.Open && !ctx.IsTimerActive(TIMER_EXPOSURE))
            {
                ctx.SetTimer(TIMER_EXPOSURE, 0.5f);
                bool hiding = !ctx.TryGetData<bool>(KEY_POPPED);
                if (hiding && SpatialQuery.IsExposedWhileHiding(position, owner.Perception.Known, stance == FiringStance.PopUp))
                {
                    Callouts.Say(owner, CalloutType.Flanked);
                    ClearFiringPosition(ctx);
                    return BTNodeStatus.Running;
                }
            }

            // Pops with nothing to shoot: the position doesn't work against this target
            if (ctx.TryGetData(KEY_FAILED_POPS, out int failed) && failed >= 3)
            {
                ClearFiringPosition(ctx);
                return BTNodeStatus.Running;
            }

            switch (stance)
            {
                case FiringStance.PopUp: return PopUpCycle(ctx, target);
                case FiringStance.Peek: return PeekCycle(ctx, target, position);
                default: return OpenFight(ctx, target, anchor: position);
            }
        }

        private BTNodeStatus PopUpCycle(BTContext ctx, CharacterBase target)
        {
            var owner = ctx.Owner;
            bool popped = ctx.TryGetData<bool>(KEY_POPPED);

            if (!ctx.IsTimerActive(TIMER_PHASE))
            {
                if (popped)
                {
                    EndPop(ctx);
                    owner.SetCrouched(true);
                    float down = Random.Range(0.7f, 1.4f);
                    if (owner.Tags.HasTag(GameplayTags.Status_Suppressed)) down *= 1.8f; // pinned: stays down
                    ctx.SetTimer(TIMER_PHASE, down);
                    _shooter.TacticalReload(0.45f);
                }
                else if (!(_shooter.Weapon != null && _shooter.Weapon.IsReloading))
                {
                    BeginPop(ctx);
                    owner.SetCrouched(false);
                    ctx.SetTimer(TIMER_PHASE, Random.Range(1.4f, 2.4f));
                }
                popped = ctx.TryGetData<bool>(KEY_POPPED);
            }

            if (popped)
            {
                if (Shoot(ctx, 1f)) ctx.SetData(KEY_POP_SAW_TARGET, true);
            }
            else _shooter.CeaseFire();
            return BTNodeStatus.Running;
        }

        private BTNodeStatus PeekCycle(BTContext ctx, CharacterBase target, Vector3 position)
        {
            var owner = ctx.Owner;
            bool popped = ctx.TryGetData<bool>(KEY_POPPED);

            if (!ctx.IsTimerActive(TIMER_PHASE))
            {
                if (popped)
                {
                    EndPop(ctx);
                    float hidden = Random.Range(0.8f, 1.5f);
                    if (owner.Tags.HasTag(GameplayTags.Status_Suppressed)) hidden *= 1.8f;
                    ctx.SetTimer(TIMER_PHASE, hidden);
                    _shooter.TacticalReload(0.45f);
                }
                else if (!(_shooter.Weapon != null && _shooter.Weapon.IsReloading))
                {
                    BeginPop(ctx);
                    ctx.SetTimer(TIMER_PHASE, Random.Range(1.3f, 2.2f));
                }
                popped = ctx.TryGetData<bool>(KEY_POPPED);
            }

            Vector3 peek = ctx.TryGetData(KEY_PEEK_POINT, out Vector3 p) ? p : position;
            owner.MoveTo(popped ? peek : position);
            if (popped)
            {
                if (Shoot(ctx, 1f)) ctx.SetData(KEY_POP_SAW_TARGET, true);
            }
            else _shooter.CeaseFire();
            return BTNodeStatus.Running;
        }

        private static void BeginPop(BTContext ctx)
        {
            ctx.SetData(KEY_POPPED, true);
            ctx.SetData(KEY_POP_SAW_TARGET, false);
        }

        private static void EndPop(BTContext ctx)
        {
            ctx.SetData(KEY_POPPED, false);
            if (!ctx.TryGetData<bool>(KEY_POP_SAW_TARGET))
                ctx.SetData(KEY_FAILED_POPS, ctx.TryGetData<int>(KEY_FAILED_POPS) + 1);
            else
                ctx.SetData(KEY_FAILED_POPS, 0);
        }

        /// <summary>No usable position (or the Hunter): fight in the open with irregular strafes.</summary>
        private BTNodeStatus OpenFight(BTContext ctx, CharacterBase target, Vector3? anchor = null)
        {
            var owner = ctx.Owner;
            owner.SetCrouched(false);

            if (!Shoot(ctx, 1f))
            {
                // No shot: close in on the last known position, but never in a straight line
                Vector3 lkp = owner.Perception.GetLastKnownPosition(target);
                if (_squad != null && !_squad.RequestMove(owner, 4f)) { owner.StopMoving(); return BTNodeStatus.Running; }
                Vector3 toMe = Vector3.ProjectOnPlane(owner.transform.position - lkp, Vector3.up).normalized;
                Vector3 goal = lkp + toMe * Mathf.Max(4f, PreferredRange * 0.6f);
                owner.SetSpeedMultiplier(1.15f);
                MoveCurved(owner, SampleNavMesh(goal), target);
                if (anchor.HasValue) ClearFiringPosition(ctx); // the anchor had no shot either
                return BTNodeStatus.Running;
            }

            owner.SetSpeedMultiplier(0.8f); // walk while shooting
            float distance = owner.GetDistanceToTarget(target);
            if (!HoldsCloseRange && distance < PreferredRange * 0.45f)
            {
                Vector3 away = Vector3.ProjectOnPlane(owner.transform.position - target.transform.position, Vector3.up).normalized;
                owner.MoveTo(SampleNavMesh(owner.transform.position + away * 4f));
            }
            else if (!ctx.IsTimerActive(BTContext.TIMER_STRAFE))
            {
                // Irregular strafes: random side, length and timing, tethered to the anchor
                Vector3 centre = anchor ?? owner.transform.position;
                Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - centre, Vector3.up).normalized;
                Vector3 side = Vector3.Cross(Vector3.up, toTarget) * (Random.value > 0.5f ? 1f : -1f);
                float length = anchor.HasValue ? Random.Range(0.8f, 1.6f) : Random.Range(1.5f, 3.5f);
                Vector3 forwardBias = HoldsCloseRange && distance > PreferredRange ? toTarget * Random.Range(1f, 2.5f) : Vector3.zero;
                ctx.SetData(BTContext.KEY_STRAFE_POINT, SampleNavMesh(centre + side * length + forwardBias));
                ctx.SetTimer(BTContext.TIMER_STRAFE, Random.Range(0.7f, 1.8f));
                owner.MoveTo(ctx.TryGetData<Vector3>(BTContext.KEY_STRAFE_POINT));
            }
            return BTNodeStatus.Running;
        }

        /// <summary>Use a point found by a role-specific query as the firing position.</summary>
        protected void SetCustomFiringPosition(BTContext ctx, Vector3 point, FiringStance stance)
        {
            bool same = ctx.TryGetData(BTContext.KEY_COVER_POINT, out Vector3 current) && (point - current).sqrMagnitude < 2.25f;
            SetFiringPosition(ctx, new SpatialQueryResult { found = true, point = point, stance = stance }, keepArrival: same);
        }

        private void SetFiringPosition(BTContext ctx, SpatialQueryResult result, bool keepArrival)
        {
            ctx.SetData(BTContext.KEY_COVER_POINT, result.point);
            if (result.cover != null) ctx.SetData(BTContext.KEY_COVER_OBJECT, result.cover);
            else ctx.ClearData(BTContext.KEY_COVER_OBJECT);
            ctx.SetData(KEY_STANCE, result.stance);
            ctx.SetData(KEY_PEEK_POINT, result.peekPoint);
            ctx.SetData(BTContext.KEY_COVER_QUERY_TIME, Time.time);
            if (!keepArrival)
            {
                ctx.ClearData(KEY_POS_ARRIVED);
                ctx.ClearData(KEY_POS_EXPIRES);
                ctx.SetData(KEY_POPPED, false);
            }
            else
            {
                var hold = PositionHoldTime;
                ctx.SetData(KEY_POS_EXPIRES, Time.time + Random.Range(hold.x, hold.y));
            }
            if (_squad != null) _squad.Reserve(ctx.Owner, result.point);
        }

        private void ClearFiringPosition(BTContext ctx)
        {
            ctx.InvalidateCover();
            ctx.ClearData(KEY_POS_ARRIVED);
            ctx.ClearData(KEY_POS_EXPIRES);
            ctx.ClearData(KEY_BOUND_POINT);
            ctx.SetData(KEY_POPPED, false);
            ctx.ClearTimer(TIMER_REQUERY);
            ctx.Owner.SetCrouched(false);
            if (_squad != null) _squad.Release(ctx.Owner);
        }

        // ------------------------------------------------------------------ Take cover (defensive)

        protected BTNodeStatus TakeCoverTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            if (ctx.TryGetData(KEY_SAFE_TIME, out float chosenAt) && Time.time - chosenAt > 8f)
            {
                ctx.ClearData(KEY_SAFE_POINT); // stale from an interrupted retreat to cover
                ctx.ClearData(TIMER_SAFE_HOLD + ".set");
            }

            if (!ctx.TryGetData(KEY_SAFE_POINT, out Vector3 safe))
            {
                var result = SpatialQuery.FindCover(owner, target, owner.Perception.Known, 15f, EngagementBand.x, EngagementBand.y);
                if (!result.found) { ctx.SetTimer(TIMER_NO_COVER, 3f); return BTNodeStatus.Failure; }
                safe = result.point;
                ctx.SetData(KEY_SAFE_POINT, safe);
                ctx.SetData(KEY_SAFE_COVER, result.cover);
                ctx.SetData(KEY_SAFE_TIME, Time.time);
                if (owner.IsTakingDamage) Callouts.Say(owner, CalloutType.TakingFire);
            }

            if (FlatDistance(owner.transform.position, safe) > 1f)
            {
                if (_squad != null) _squad.RequestMove(owner, 4f, urgent: true);
                owner.SetSpeedMultiplier(1.35f);
                owner.MoveTo(safe);
                Shoot(ctx, 0.6f);
                return BTNodeStatus.Running;
            }

            // In cover: get small, reload, wait for the pressure to drop
            if (_squad != null) _squad.EndMove(owner);
            owner.SetSpeedMultiplier(1f);
            owner.SetCover(ctx.TryGetData<CoverObject>(KEY_SAFE_COVER));
            owner.SetCrouched(true);
            _shooter.CeaseFire();
            _shooter.TacticalReload(0.7f);

            if (!ctx.HasData(TIMER_SAFE_HOLD + ".set"))
            {
                ctx.SetData(TIMER_SAFE_HOLD + ".set", true);
                ctx.SetTimer(TIMER_SAFE_HOLD, Random.Range(1.5f, 3f));
            }
            if (ctx.IsTimerActive(TIMER_SAFE_HOLD) || owner.Tags.HasTag(GameplayTags.Status_Suppressed)) return BTNodeStatus.Running;

            // Recovered: hand over to Fight, which will likely re-use this spot (stickiness)
            ctx.ClearData(KEY_SAFE_POINT);
            ctx.ClearData(TIMER_SAFE_HOLD + ".set");
            return BTNodeStatus.Success;
        }

        // ------------------------------------------------------------------ Flank

        protected BTNodeStatus FlankTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            if (_squad != null && !_squad.TryClaimFlank(owner, target))
            {
                ctx.SetTimer(BTContext.TIMER_FLANKED, 3f);
                return BTNodeStatus.Failure;
            }

            if (!ctx.TryGetData(BTContext.KEY_FLANK_POINT, out Vector3 flank))
            {
                var result = SpatialQuery.FindFlankPoint(owner, target, Mathf.Clamp(PreferredRange, 8f, 18f));
                if (!result.found)
                {
                    EndFlank(ctx, 5f);
                    return BTNodeStatus.Failure;
                }
                flank = result.point;
                ctx.SetData(BTContext.KEY_FLANK_POINT, flank);
                ctx.SetData(KEY_FLANK_STARTED, Time.time);

                var route = SpatialQuery.FindFlankRoute(owner, target, flank);
                if (route.found) ctx.SetData(KEY_FLANK_VIA, route.peekPoint);
                else ctx.ClearData(KEY_FLANK_VIA);
                ClearFiringPosition(ctx);
            }

            if (Time.time - ctx.TryGetData<float>(KEY_FLANK_STARTED) > 14f) { EndFlank(ctx, 6f); return BTNodeStatus.Failure; }

            owner.StateMachine.TransitionTo(AIStateType.Flanking);
            if (_squad != null) _squad.RequestMove(owner, 6f, urgent: true);
            owner.SetSpeedMultiplier(1.3f);

            if (ctx.TryGetData(KEY_FLANK_VIA, out Vector3 via)) owner.MoveToVia(via, flank);
            else owner.MoveTo(flank);

            // Flankers stay quiet until they have a close shot
            if (owner.GetDistanceToTarget(target) < PreferredRange * 1.1f) Shoot(ctx, 0.9f);

            if (FlatDistance(owner.transform.position, flank) <= 1.5f)
            {
                owner.StateMachine.TransitionTo(AIStateType.Engaging);
                EndFlank(ctx, 8f);
                // Fight from the new angle: best position close to here, or right here in the open
                if (!QueryFiringPosition(ctx, target, owner.transform.position, 6f))
                    SetFiringPosition(ctx, new SpatialQueryResult { found = true, point = owner.transform.position, stance = FiringStance.Open }, false);
                Arrive(ctx, ctx.TryGetData<Vector3>(BTContext.KEY_COVER_POINT));
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }

        private void EndFlank(BTContext ctx, float cooldown)
        {
            ctx.ClearData(BTContext.KEY_FLANK_POINT);
            ctx.ClearData(KEY_FLANK_VIA);
            ctx.ClearTimer(BTContext.TIMER_FORCE_FLANK);
            ctx.SetTimer(BTContext.TIMER_FLANKED, cooldown);
            ctx.Owner.SetSpeedMultiplier(1f);
            if (_squad != null) { _squad.ReleaseFlank(ctx.Owner); _squad.EndMove(ctx.Owner); }
        }

        // ------------------------------------------------------------------ Push

        protected BTNodeStatus PushTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null || !target.IsAlive) return BTNodeStatus.Failure;

            if (!ctx.HasData(KEY_PUSH_STARTED))
            {
                ctx.SetData(KEY_PUSH_STARTED, Time.time);
                ClearFiringPosition(ctx);
                Callouts.Say(owner, CalloutType.Pushing);
            }

            if (Time.time - ctx.TryGetData<float>(KEY_PUSH_STARTED) > 7f)
            {
                ctx.ClearData(KEY_PUSH_STARTED);
                owner.SetSpeedMultiplier(1f);
                return BTNodeStatus.Failure;
            }

            if (_squad != null) _squad.RequestMove(owner, 3f, urgent: true);
            float desired = Mathf.Clamp(PreferredRange * 0.5f, 4f, 10f);
            float distance = owner.GetDistanceToTarget(target);
            Vector3 lkp = owner.Perception.GetLastKnownPosition(target);

            if (distance <= desired * 1.15f && owner.Perception.IsAcquired(target))
            {
                ctx.ClearData(KEY_PUSH_STARTED);
                owner.SetSpeedMultiplier(1f);
                Shoot(ctx, 0.95f);
                return BTNodeStatus.Success; // in their face: AttackInOpen takes it from here
            }

            if (distance > desired)
            {
                owner.SetSpeedMultiplier(1.3f);
                Vector3 toMe = Vector3.ProjectOnPlane(owner.transform.position - lkp, Vector3.up).normalized;
                MoveCurved(owner, SampleNavMesh(lkp + toMe * desired * 0.8f), target);
            }
            else if (!ctx.IsTimerActive(BTContext.TIMER_STRAFE))
            {
                owner.SetSpeedMultiplier(1f);
                Vector3 side = Vector3.Cross(Vector3.up, (lkp - owner.transform.position).normalized) * (Random.value > 0.5f ? 2.5f : -2.5f);
                owner.MoveTo(SampleNavMesh(owner.transform.position + side));
                ctx.SetTimer(BTContext.TIMER_STRAFE, Random.Range(0.6f, 1.2f));
            }

            Shoot(ctx, 0.95f);
            return BTNodeStatus.Running;
        }

        // ------------------------------------------------------------------ Suppress

        protected BTNodeStatus SuppressTick(BTContext ctx)
        {
            var owner = ctx.Owner;
            var target = ctx.GetTarget();
            if (target == null) return BTNodeStatus.Failure;

            owner.StopMoving();
            owner.SetCrouched(false);
            if (Shoot(ctx, 1f)) return BTNodeStatus.Running; // it showed itself: shoot it

            Vector3 aim = owner.Perception.GetLastKnownPosition(target) + Vector3.up * 1.1f;
            if (!SpatialQuery.HasClearLine(owner.AimPoint, aim)) { ctx.ClearData(KEY_SUPPRESS_STARTED); return BTNodeStatus.Failure; }

            if (!ctx.HasData(KEY_SUPPRESS_STARTED)) ctx.SetData(KEY_SUPPRESS_STARTED, Time.time);
            owner.FaceTowards(aim);
            _shooter.Suppress(aim);
            Callouts.Say(owner, CalloutType.Suppressing);

            if (target.Tags.HasTag(GameplayTags.Status_Suppressed) || Time.time - ctx.TryGetData<float>(KEY_SUPPRESS_STARTED) > 2.5f)
            {
                ctx.ClearData(KEY_SUPPRESS_STARTED);
                return BTNodeStatus.Success;
            }
            return BTNodeStatus.Running;
        }

        // ------------------------------------------------------------------ Helpers

        /// <summary>Hand a shot to the AIShooter if the target is acquired. True if engaging.</summary>
        protected bool Shoot(BTContext ctx, float accuracy)
        {
            if (!BTCombat.CanShoot(ctx, out var target, out _)) return false;
            ctx.Owner.SetCrouched(false);
            _shooter.Engage(target, accuracy);
            return true;
        }

        /// <summary>
        /// Long moves bend away from the target's line of fire: a via point offset sideways from the
        /// straight route (the side with more cover wins). Short moves go direct.
        /// </summary>
        protected static void MoveCurved(AICharacterBase owner, Vector3 destination, CharacterBase threat)
        {
            Vector3 start = owner.transform.position;
            float length = FlatDistance(start, destination);
            if (length < 8f || threat == null) { owner.MoveTo(destination); return; }
            if (owner.IsTravellingVia && (owner.FinalDestination - destination).sqrMagnitude < 4f) return;
            if (owner.LastCurvedDestination.HasValue && (owner.LastCurvedDestination.Value - destination).sqrMagnitude < 4f)
            {
                owner.MoveTo(destination); // already bent this route once: finish it
                return;
            }

            Vector3 dir = Vector3.ProjectOnPlane(destination - start, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, dir);
            Vector3 mid = (start + destination) * 0.5f;
            float offset = Mathf.Clamp(length * 0.3f, 2.5f, 7f);

            Vector3 left = SampleNavMesh(mid - side * offset);
            Vector3 right = SampleNavMesh(mid + side * offset);

            // Prefer the side that crosses fewer known lines of fire (TacticalMap), then cover, then chance
            var map = TacticalMap.Instance;
            Team team = owner.GetTeam();
            float leftDanger = map != null ? map.DangerAlong(team, start, left) + map.DangerAlong(team, left, destination) : 0f;
            float rightDanger = map != null ? map.DangerAlong(team, start, right) + map.DangerAlong(team, right, destination) : 0f;
            float leftScore = -leftDanger * 3f + (CoverObject.FindNearest(left, 3f, false) != null ? 0.6f : 0f) + Random.value * 0.5f;
            float rightScore = -rightDanger * 3f + (CoverObject.FindNearest(right, 3f, false) != null ? 0.6f : 0f) + Random.value * 0.5f;
            owner.MoveToVia(leftScore >= rightScore ? left : right, destination);
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }
    }
}
