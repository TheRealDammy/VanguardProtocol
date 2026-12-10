using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using F = VanguardProtocol.AbilitySystem.GameplayTags;

namespace VanguardProtocol.AI
{
    /// <summary>
    /// Sable (Saboteur, GDD 5.1.3): stealth hit-and-run and ability denial.
    ///   GhostStep        sets Invisible (+ Safe): opener for an ambush, or an escape for Survive
    ///   Ambush           requires Invisible: close in unseen, sets TargetInCloseRange + HasFlankAngle
    ///   NeuralDisruptor  sets TargetAbilitiesDisabled; engaging an enemy with heals/shields costs
    ///                    more until it's done, so the planner disrupts ability users first
    /// Typical plan: GhostStep > Ambush > AttackInOpen (Opportunist 2x opener).
    /// Adaptive AI: if the player rarely uses abilities, disruption gets more expensive (GDD 8.5).
    /// </summary>
    public class SaboteurAI : RoleAIController
    {
        [SerializeField] private float _disruptRange = 12f;

        protected override CharacterRole Role => CharacterRole.Saboteur;
        protected override bool HoldsCloseRange => true;

        private bool _deprioritiseDisruption;
        private bool _targetHasKeyAbilities; // refreshed each frame; read by planned-state costs

        protected override void Start()
        {
            base.Start();
            _deprioritiseDisruption = _ai.GetTeam() == Team.Red && CombatDirector.Instance != null
                                      && CombatDirector.Instance.Plan.deprioritiseDisruption;
        }

        protected override void Update()
        {
            base.Update();
            if (Ctx != null) _targetHasKeyAbilities = TargetHasKeyAbilities(Ctx);
        }

        protected override void RegisterRoleActions()
        {
            // Fighting an enemy that can heal or shield is harder until its abilities are shut off.
            // Planned-state cost: a NeuralDisruptor earlier in the plan removes the surcharge.
            System.Func<ulong, float> undisrupted = st =>
                _targetHasKeyAbilities && !_deprioritiseDisruption && !GoapFacts.Has(st, F.Fact_TargetAbilitiesDisabled) ? 2.5f : 0f;
            FindAction("EngageFromPosition")?.StateCost(undisrupted);
            FindAction("AttackInOpen")?.StateCost(undisrupted);

            AbilityAction("GhostStep", F.Ability_Sable_GhostStep)
                .Requires(F.Fact_HasTarget).RequiresNot(F.Fact_Invisible)
                .Sets(F.Fact_Invisible).Sets(F.Fact_Safe)
                .Cost(1.5f);

            _goap.AddAction(GoapAction.Create("Ambush", new BTAction("Ambush", PushTick))
                .Requires(F.Fact_HasTarget).Requires(F.Fact_KnowsTargetPosition).Requires(F.Fact_Invisible)
                .Sets(F.Fact_TargetInCloseRange).Sets(F.Fact_HasFlankAngle).Sets(F.Fact_TargetVisible)
                .Cost(1.5f)
                .AsTactic("Ambush")
                .Timeout(8f));

            AbilityAction("NeuralDisruptor", F.Ability_Sable_NeuralDisruptor)
                .Requires(F.Fact_HasTarget).Requires(F.Fact_TargetVisible).RequiresNot(F.Fact_TargetAbilitiesDisabled)
                .Sets(F.Fact_TargetAbilitiesDisabled)
                .Cost(1.5f).CostModifier(_ => _deprioritiseDisruption ? 3f : 0f)
                .When(ctx => ctx.Owner.GetDistanceToTarget(ctx.GetTarget()) <= _disruptRange && TargetHasKeyAbilities(ctx));
        }

        protected override float RoleCostScale(GoapAction action, BTContext ctx)
        {
            if (action.Tactic == "Flank") return 0.6f;
            if (action.Tactic == "GoToFiringPosition") return 1.3f;
            return 1f;
        }

        // "Retreats to stealth after each kill"
        protected override void OnScoredKill(CharacterBase victim)
        {
            if (Ctx == null) return;
            Ctx.SetTimer(BTContext.TIMER_RETREAT, 3f);
            _ai.AbilitySystem.TryActivateAbility(F.Ability_Sable_GhostStep);
        }
    }
}
