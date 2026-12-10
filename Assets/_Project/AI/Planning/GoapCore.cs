using System;
using System.Collections.Generic;
using System.Text;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;

namespace VanguardProtocol.AI.Planning
{
    /// <summary>
    /// World-state facts are Gameplay Tags (Fact.*). For planning speed each fact tag is mapped to
    /// a bit, so a whole world state is one ulong and applying an action is two bit operations.
    /// </summary>
    public static class GoapFacts
    {
        private static readonly Dictionary<GameplayTag, int> Bits = new Dictionary<GameplayTag, int>();
        private static readonly List<GameplayTag> ByBit = new List<GameplayTag>();

        public static ulong Bit(GameplayTag fact)
        {
            if (!Bits.TryGetValue(fact, out int bit))
            {
                if (ByBit.Count >= 64) throw new InvalidOperationException("GOAP supports at most 64 facts");
                bit = ByBit.Count;
                Bits[fact] = bit;
                ByBit.Add(fact);
            }
            return 1UL << bit;
        }

        public static ulong Set(ulong state, GameplayTag fact, bool value) => value ? state | Bit(fact) : state & ~Bit(fact);
        public static bool Has(ulong state, GameplayTag fact) => (state & Bit(fact)) != 0;

        public static int Count(ulong bits)
        {
            int n = 0;
            while (bits != 0) { bits &= bits - 1; n++; }
            return n;
        }

        /// <summary>"Fact.A, !Fact.B" for debugging and telemetry.</summary>
        public static string Describe(ulong mustBeTrue, ulong mustBeFalse)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < ByBit.Count; i++)
            {
                ulong b = 1UL << i;
                if ((mustBeTrue & b) != 0) sb.Append(sb.Length > 0 ? ", " : "").Append(ByBit[i].name.Replace("Fact.", ""));
                if ((mustBeFalse & b) != 0) sb.Append(sb.Length > 0 ? ", !" : "!").Append(ByBit[i].name.Replace("Fact.", ""));
            }
            return sb.ToString();
        }
    }

    /// <summary>A set of required facts (true) and forbidden facts (false).</summary>
    public struct GoapConditions
    {
        public ulong mustBeTrue;
        public ulong mustBeFalse;

        public bool SatisfiedBy(ulong state) => (state & mustBeTrue) == mustBeTrue && (state & mustBeFalse) == 0;

        /// <summary>Planner heuristic: how many facts still disagree.</summary>
        public int Unsatisfied(ulong state) => GoapFacts.Count(~state & mustBeTrue) + GoapFacts.Count(state & mustBeFalse);

        public override string ToString() => GoapFacts.Describe(mustBeTrue, mustBeFalse);
    }

    /// <summary>
    /// One thing an AI can do: symbolic preconditions and effects for the planner, a procedural
    /// validity check and a context-sensitive cost for the real world, and the BT node that executes
    /// it. Built fluently:
    /// <code>
    /// GoapAction.Create("Flashbang", new BTTask_UseAbility(tag))
    ///     .Requires(Fact_HasTarget).RequiresNot(Fact_TargetDisabled)
    ///     .Sets(Fact_TargetDisabled).Cost(2.5f).When(ctx => InRange(ctx, 14f));
    /// </code>
    /// </summary>
    public class GoapAction
    {
        public string Id { get; }
        public BTNode Node { get; }
        public GoapConditions Preconditions;
        public ulong SetsBits;
        public ulong ClearsBits;
        public float MaxDuration { get; private set; } = 25f;
        /// <summary>Squad-level tactic label ("Flank", "Push"...) used for in-match learning.</summary>
        public string Tactic { get; private set; }

        private float _baseCost = 1f;
        private Func<BTContext, float> _costModifier;
        private Func<ulong, float> _stateCost;
        private Func<BTContext, bool> _valid;

        private GoapAction(string id, BTNode node)
        {
            Id = id;
            Node = node;
            Tactic = id;
        }

        public static GoapAction Create(string id, BTNode node) => new GoapAction(id, node);

        public GoapAction Requires(GameplayTag fact) { Preconditions.mustBeTrue |= GoapFacts.Bit(fact); return this; }
        public GoapAction RequiresNot(GameplayTag fact) { Preconditions.mustBeFalse |= GoapFacts.Bit(fact); return this; }
        public GoapAction Sets(GameplayTag fact) { SetsBits |= GoapFacts.Bit(fact); ClearsBits &= ~GoapFacts.Bit(fact); return this; }
        public GoapAction Clears(GameplayTag fact) { ClearsBits |= GoapFacts.Bit(fact); SetsBits &= ~GoapFacts.Bit(fact); return this; }
        public GoapAction Cost(float baseCost) { _baseCost = baseCost; return this; }
        /// <summary>Added to the base cost each time the planner considers the action (stacks).</summary>
        public GoapAction CostModifier(Func<BTContext, float> modifier)
        {
            var previous = _costModifier;
            _costModifier = previous == null ? modifier : ctx => previous(ctx) + modifier(ctx);
            return this;
        }

        /// <summary>
        /// Cost that depends on the PLANNED world state at this step (not the current one), so
        /// earlier steps can make later ones cheaper: Flashbang sets TargetDisabled, which makes the
        /// Push after it cheap. This is what lets ability combos emerge from the planner. Stacks.
        /// </summary>
        public GoapAction StateCost(Func<ulong, float> cost)
        {
            var previous = _stateCost;
            _stateCost = previous == null ? cost : st => previous(st) + cost(st);
            return this;
        }

        public float CostInState(ulong plannedState) => _stateCost != null ? _stateCost(plannedState) : 0f;

        /// <summary>Procedural precondition: things the symbolic state can't express (range, cooldowns). Stacks (AND).</summary>
        public GoapAction When(Func<BTContext, bool> valid)
        {
            var previous = _valid;
            _valid = previous == null ? valid : ctx => previous(ctx) && valid(ctx);
            return this;
        }
        public GoapAction Timeout(float seconds) { MaxDuration = seconds; return this; }
        public GoapAction AsTactic(string tactic) { Tactic = tactic; return this; }

        public bool IsValid(BTContext ctx) => _valid == null || _valid(ctx);
        public float BaseCost(BTContext ctx) => Math.Max(0.1f, _baseCost + (_costModifier != null ? _costModifier(ctx) : 0f));
        public ulong Apply(ulong state) => (state | SetsBits) & ~ClearsBits;

        public override string ToString() => Id;
    }

    /// <summary>A desired world state and how much the AI wants it right now (utility-scored).</summary>
    public class GoapGoal
    {
        public string Id { get; }
        public GoapConditions Desired;
        private Func<BTContext, float> _priority = _ => 0f;

        private GoapGoal(string id) => Id = id;

        public static GoapGoal Create(string id) => new GoapGoal(id);
        public GoapGoal Wants(GameplayTag fact) { Desired.mustBeTrue |= GoapFacts.Bit(fact); return this; }
        public GoapGoal WantsNot(GameplayTag fact) { Desired.mustBeFalse |= GoapFacts.Bit(fact); return this; }
        public GoapGoal Priority(Func<BTContext, float> priority) { _priority = priority; return this; }

        public float GetPriority(BTContext ctx) => _priority(ctx);
        public override string ToString() => Id;
    }

    /// <summary>
    /// Forward A* over bit-packed world states. Action sets are small (10-20) and plans short (1-5
    /// steps), so a linear open list beats a heap at this size and allocates nothing per frame
    /// apart from the node pool.
    /// </summary>
    public static class GoapPlanner
    {
        private const int MaxNodes = 512;
        private const int MaxDepth = 6;

        private struct Node
        {
            public ulong state;
            public float g;
            public float f;
            public int parent;
            public int action;
            public int depth;
            public bool closed;
        }

        private static readonly Node[] Pool = new Node[MaxNodes];
        private static readonly Dictionary<ulong, int> Visited = new Dictionary<ulong, int>();

        /// <summary>Cheapest action sequence from <paramref name="start"/> to the goal, or false.</summary>
        public static bool Plan(ulong start, GoapConditions goal, IReadOnlyList<GoapAction> actions, IReadOnlyList<float> costs,
                                List<GoapAction> result, out float totalCost)
        {
            result.Clear();
            totalCost = 0f;
            if (goal.SatisfiedBy(start)) return true;

            Visited.Clear();
            int count = 0;
            Pool[count++] = new Node { state = start, g = 0f, f = goal.Unsatisfied(start), parent = -1, action = -1 };
            Visited[start] = 0;

            while (true)
            {
                // Cheapest open node
                int current = -1;
                float best = float.MaxValue;
                for (int i = 0; i < count; i++)
                    if (!Pool[i].closed && Pool[i].f < best) { best = Pool[i].f; current = i; }
                if (current < 0) return false;

                var node = Pool[current];
                if (goal.SatisfiedBy(node.state))
                {
                    totalCost = node.g;
                    for (int n = current; Pool[n].parent >= 0; n = Pool[n].parent) result.Add(actions[Pool[n].action]);
                    result.Reverse();
                    return true;
                }

                Pool[current].closed = true;
                if (node.depth >= MaxDepth) continue;

                for (int a = 0; a < actions.Count; a++)
                {
                    var action = actions[a];
                    if (!action.Preconditions.SatisfiedBy(node.state)) continue;
                    ulong next = action.Apply(node.state);
                    if (next == node.state) continue; // changes nothing: never useful in a plan

                    float g = node.g + Math.Max(0.05f, costs[a] + action.CostInState(node.state));
                    if (Visited.TryGetValue(next, out int existing))
                    {
                        if (Pool[existing].g <= g) continue;
                        Pool[existing].g = g;
                        Pool[existing].f = g + goal.Unsatisfied(next);
                        Pool[existing].parent = current;
                        Pool[existing].action = a;
                        Pool[existing].depth = node.depth + 1;
                        Pool[existing].closed = false;
                        continue;
                    }

                    if (count >= MaxNodes) return false;
                    Pool[count] = new Node { state = next, g = g, f = g + goal.Unsatisfied(next), parent = current, action = a, depth = node.depth + 1 };
                    Visited[next] = count;
                    count++;
                }
            }
        }
    }
}
