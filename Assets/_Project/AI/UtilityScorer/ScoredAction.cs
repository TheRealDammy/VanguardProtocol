using System;
using VanguardProtocol.AI.BehaviourTrees;

namespace VanguardProtocol.AI.Utility
{
    /// <summary>
    /// One candidate action for the Utility layer. <see cref="Id"/> is the dispatch key (so two
    /// abilities can both be UseAbility); <see cref="ActionType"/> is the category for telemetry.
    /// </summary>
    public class ScoredAction
    {
        public UtilityActionType ActionType { get; }
        public string Id { get; }
        public string Label => Id;
        public float LastScore { get; private set; }

        private readonly Func<BTContext, float> _scorer;

        public ScoredAction(UtilityActionType type, string id, Func<BTContext, float> scorer)
        {
            ActionType = type;
            Id = id;
            _scorer = scorer;
        }

        public float Evaluate(BTContext ctx)
        {
            LastScore = _scorer(ctx);
            return LastScore;
        }
    }
}
