using System.Collections.Generic;

namespace VanguardProtocol.AI.BehaviourTrees
{
    /// <summary>
    /// Bridge between the Utility layer and the BT. Reads the selected action id from the
    /// blackboard and ticks that action's subtree; when the selection changes, the old subtree is
    /// exited cleanly before the new one starts. Always returns Running, so the dispatch only
    /// stops when a higher-priority BT branch (stagger, retreat, ping) interrupts it.
    /// </summary>
    public class BTNode_UtilityDispatch : BTNode
    {
        private readonly Dictionary<string, BTNode> _subtrees;
        private BTNode _activeSubtree;
        private string _activeId;

        public string ActiveActionId => _activeId;

        public BTNode_UtilityDispatch(Dictionary<string, BTNode> subtrees) : base("UtilityDispatch")
        {
            _subtrees = subtrees;
        }

        public override void OnEnter()
        {
            _activeSubtree = null;
            _activeId = null;
        }

        public override BTNodeStatus Tick(BTContext ctx)
        {
            string selected = ctx.TryGetData<string>(BTContext.KEY_SELECTED_ACTION_ID);
            if (string.IsNullOrEmpty(selected) || !_subtrees.TryGetValue(selected, out var subtree))
                return BTNodeStatus.Running;

            if (subtree != _activeSubtree)
            {
                _activeSubtree?.OnExit(BTNodeStatus.Failure);
                _activeSubtree = subtree;
                _activeId = selected;
                _activeSubtree.OnEnter();
            }

            var status = _activeSubtree.Tick(ctx);
            if (status != BTNodeStatus.Running)
            {
                // Finished (ability fired, destination reached): restart it next tick unless
                // the utility layer picks something else in the meantime.
                _activeSubtree.OnExit(status);
                _activeSubtree = null;
                _activeId = null;
            }

            return BTNodeStatus.Running;
        }

        public override void OnExit(BTNodeStatus status)
        {
            _activeSubtree?.OnExit(status);
            _activeSubtree = null;
            _activeId = null;
        }
    }
}
