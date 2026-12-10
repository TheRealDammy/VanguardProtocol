using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Match bar (top centre): combat clock (amber in the final minute), one pip per character per
    /// team that empties on elimination, and a phase line that also surfaces the Combat
    /// Director's mood so the player can feel the pacing system working.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MatchStatusHUD : MonoBehaviour
    {
        [SerializeField] private float _urgentSeconds = 60f;
        [SerializeField] private float _highAggression = 0.75f;
        [SerializeField] private float _lowAggression = 0.3f;

        private Label _timer, _phase;
        private VisualElement _bluePips, _redPips;
        private readonly Dictionary<CharacterBase, VisualElement> _pips = new Dictionary<CharacterBase, VisualElement>();

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _timer = hud.Q<Label>("match-timer");
            _phase = hud.Q<Label>("match-phase");
            _bluePips = hud.Q<VisualElement>("blue-pips");
            _redPips = hud.Q<VisualElement>("red-pips");

            var tm = TeamManager.Instance;
            if (tm == null) return;
            tm.OnCharacterRegistered += AddPip;
            tm.OnCharacterEliminated += HandleEliminated;
            foreach (Team team in new[] { Team.Blue, Team.Red })
                foreach (var c in tm.GetTeamMembers(team)) AddPip(c, team);
        }

        private void OnDestroy()
        {
            var tm = TeamManager.Instance;
            if (tm == null) return;
            tm.OnCharacterRegistered -= AddPip;
            tm.OnCharacterEliminated -= HandleEliminated;
        }

        private void AddPip(CharacterBase character, Team team)
        {
            if (character == null || _pips.ContainsKey(character)) return;
            var parent = team == Team.Blue ? _bluePips : _redPips;
            if (parent == null) return;
            var pip = Hud.Element("vp-pip", team == Team.Blue ? "vp-pip--friendly" : "vp-pip--hostile");
            if (!character.IsAlive) pip.AddToClassList("vp-pip--down");
            _pips[character] = pip;
            // Blue fills from the centre outwards: newest pip goes on the left
            if (team == Team.Blue) parent.Insert(0, pip); else parent.Add(pip);
        }

        private void HandleEliminated(CharacterBase character, Team team)
        {
            if (_pips.TryGetValue(character, out var pip)) pip.AddToClassList("vp-pip--down");
        }

        private void Update()
        {
            var msm = MatchStateManager.Instance;
            if (msm == null || _timer == null) return;

            float remaining = Mathf.Max(0f, msm.MaxMatchDuration - msm.CombatTimer);
            bool combat = msm.IsInCombat();
            _timer.text = combat || msm.IsResolved() ? Format(remaining) : Format(msm.MaxMatchDuration);
            _timer.EnableInClassList("vp-match-bar__timer--urgent", combat && remaining <= _urgentSeconds);

            if (_phase == null) return;
            if (msm.IsDeploying()) _phase.text = "DEPLOYING";
            else if (msm.IsResolved()) _phase.text = "MATCH OVER";
            else if (!combat) _phase.text = "";
            else
            {
                float aggression = CombatDirector.AggressionFor(Team.Red);
                _phase.text = aggression >= _highAggression ? "ENEMY PRESSING THE ATTACK"
                            : aggression <= _lowAggression ? "ENEMY REGROUPING" : "";
                _phase.EnableInClassList("vp-label--warning", aggression >= _highAggression);
            }
        }

        private static string Format(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return $"{s / 60}:{s % 60:00}";
        }
    }
}
