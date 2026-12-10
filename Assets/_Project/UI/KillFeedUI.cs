using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>Kill feed (top right): "Killer eliminated Victim" in team colours; the player's kills are highlighted.</summary>
    [RequireComponent(typeof(UIDocument))]
    public class KillFeedUI : MonoBehaviour
    {
        [SerializeField] private int _maxEntries = 5;
        [SerializeField] private float _entryLifetime = 6f;

        private VisualElement _feed;
        private readonly List<VisualElement> _entries = new List<VisualElement>();
        private CharacterBase _player;

        private void Start()
        {
            _feed = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("kill-feed");
            _player = FindAnyObjectByType<PlayerCharacter>();
            if (TeamManager.Instance != null) TeamManager.Instance.OnKill += HandleKill;
        }

        private void OnDestroy()
        {
            if (TeamManager.Instance != null) TeamManager.Instance.OnKill -= HandleKill;
        }

        private void HandleKill(CharacterBase killer, CharacterBase victim)
        {
            if (_feed == null || victim == null) return;
            var tm = TeamManager.Instance;

            var entry = Hud.Element("vp-kill");
            if (killer != null && killer == _player) entry.AddToClassList("vp-kill--mine");

            if (killer != null && killer != victim)
            {
                entry.Add(Name(killer, tm));
                entry.Add(Hud.Label("eliminated", "vp-kill__verb"));
                entry.Add(Name(victim, tm));
            }
            else
            {
                entry.Add(Name(victim, tm));
                entry.Add(Hud.Label("was eliminated", "vp-kill__verb"));
            }

            _feed.Add(entry);
            _entries.Add(entry);
            while (_entries.Count > _maxEntries) Remove(_entries[0]);

            entry.schedule.Execute(() => Fade(entry)).StartingIn((long)(_entryLifetime * 1000f));
        }

        private static Label Name(CharacterBase character, TeamManager tm)
        {
            Team team = Team.Red;
            if (tm != null) tm.TryGetTeam(character, out team);
            var label = Hud.Label(character.DisplayName, "vp-kill__name", team == Team.Blue ? "vp-label--friendly" : "vp-label--hostile");
            return label;
        }

        private void Fade(VisualElement entry)
        {
            if (!_entries.Contains(entry)) return;
            entry.AddToClassList("vp-kill--fading");
            entry.schedule.Execute(() => Remove(entry)).StartingIn(400);
        }

        private void Remove(VisualElement entry)
        {
            _entries.Remove(entry);
            entry.RemoveFromHierarchy();
        }
    }
}
