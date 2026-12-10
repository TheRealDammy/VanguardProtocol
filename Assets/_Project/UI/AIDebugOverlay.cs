using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// F1 toggles a live readout above every AI: current goal, running action, the rest of the
    /// plan, squad role and the danger it is standing in. This makes the GOAP planner visible
    /// in play, which is the point of the system for anyone watching.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class AIDebugOverlay : MonoBehaviour
    {
        [SerializeField] private bool _startVisible;
        [SerializeField] private float _maxDistance = 80f;

        private VisualElement _layer;
        private Camera _camera;
        private InputAction _toggle;
        private bool _visible;

        private class Entry { public VisualElement root; public Label goal, action, plan, meta; }
        private readonly Dictionary<GoapAgent, Entry> _entries = new Dictionary<GoapAgent, Entry>();

        private void Awake()
        {
            _toggle = new InputAction("ToggleAIDebug", InputActionType.Button, "<Keyboard>/f1");
        }

        private void OnEnable() => _toggle.Enable();
        private void OnDisable() => _toggle.Disable();
        private void OnDestroy() => _toggle?.Dispose();

        private void Start()
        {
            _layer = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("debug-layer");
            _visible = _startVisible;
            Hud.Show(_layer, _visible);
        }

        private void LateUpdate()
        {
            if (_layer == null) return;
            if (_toggle.WasPressedThisFrame())
            {
                _visible = !_visible;
                Hud.Show(_layer, _visible);
            }
            if (!_visible) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            foreach (var agent in FindObjectsByType<GoapAgent>(FindObjectsSortMode.None))
            {
                if (!_entries.TryGetValue(agent, out var e)) _entries[agent] = e = Create(agent);
                var owner = agent.Owner;
                bool show = owner != null && owner.IsAlive
                            && Vector3.Distance(_camera.transform.position, owner.transform.position) < _maxDistance;
                Vector2? p = show ? Hud.WorldToPanel(_layer, owner.transform.position + Vector3.up * 3.1f, _camera) : null;
                e.root.visible = p.HasValue;
                if (!p.HasValue) continue;
                Hud.Place(e.root, p.Value);

                e.goal.text = agent.CurrentGoal != null ? $"GOAL  {agent.CurrentGoal.Id}" : "GOAL  -";
                var action = agent.CurrentAction;
                e.action.text = action != null ? $"DO    {action.Id}" : "DO    (BT reflex / search)";
                e.plan.text = PlanTail(agent);

                var map = TacticalMap.Instance;
                float danger = map != null ? map.Danger(owner.GetTeam(), owner.transform.position) : 0f;
                e.meta.text = $"{SquadRole(owner)}  danger {danger:0.00}  hp {owner.GetHealthPercentage():P0}";
            }
        }

        private Entry Create(GoapAgent agent)
        {
            bool friendly = agent.Owner != null && TeamManager.Instance != null
                            && TeamManager.Instance.TryGetTeam(agent.Owner, out var team) && team == Team.Blue;
            var root = Hud.Element("vp-world-marker", "vp-debug", friendly ? "vp-debug--friendly" : "vp-debug--hostile");
            var e = new Entry
            {
                root = root,
                goal = Hud.Label("", "vp-debug__line", "vp-debug__goal"),
                action = Hud.Label("", "vp-debug__line"),
                plan = Hud.Label("", "vp-debug__line"),
                meta = Hud.Label("", "vp-debug__line")
            };
            root.Add(Hud.Label(agent.Owner != null ? agent.Owner.DisplayName.ToUpperInvariant() : agent.name, "vp-debug__line"));
            root.Add(e.goal);
            root.Add(e.action);
            root.Add(e.plan);
            root.Add(e.meta);
            _layer.Add(root);
            return e;
        }

        private static string PlanTail(GoapAgent agent)
        {
            var plan = agent.Plan;
            if (plan == null || plan.Count == 0) return "PLAN  -";
            var parts = new List<string>();
            for (int i = 0; i < plan.Count; i++) parts.Add(i == agent.PlanIndex ? $"[{plan[i].Id}]" : plan[i].Id);
            return "PLAN  " + string.Join(" > ", parts);
        }

        private static string SquadRole(CharacterBase c)
        {
            if (c.Tags.HasTag(GameplayTags.Squad_Anchor)) return "ANCHOR";
            if (c.Tags.HasTag(GameplayTags.Squad_Flanker)) return "FLANKER";
            if (c.Tags.HasTag(GameplayTags.Squad_Pusher)) return "PUSHER";
            return "-";
        }
    }
}
