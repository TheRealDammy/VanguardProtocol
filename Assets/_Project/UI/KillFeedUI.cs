using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    [RequireComponent(typeof(UIDocument))]
    public class KillFeedUI : MonoBehaviour
    {
        [SerializeField] private float _entryLifetime = 4f;
        [SerializeField] private float _fadeDuration = 0.5f;
        [SerializeField] private int _maxEntries = 5;

        private VisualElement _container;
        private readonly List<VisualElement> _entries = new();

        private void Awake()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;

            _container = new VisualElement();
            _container.style.position = Position.Absolute;
            _container.style.right = 30f;
            _container.style.top = 30f;
            _container.style.width = 240f;
            _container.style.alignItems = Align.FlexEnd;
            _container.pickingMode = PickingMode.Ignore;

            root.Add(_container);
        }

        private void Start()
        {
            if (TeamManager.Instance != null)
                TeamManager.Instance.OnKill += HandleKill;
        }

        private void OnDestroy()
        {
            if (TeamManager.Instance != null)
                TeamManager.Instance.OnKill -= HandleKill;
        }

        private static readonly Color BlueColour = new Color(0.45f, 0.65f, 1f);
        private static readonly Color RedColour = new Color(1f, 0.45f, 0.4f);

        // "Killer eliminated Victim", each name in its team colour
        private void HandleKill(CharacterBase killer, CharacterBase victim)
        {
            if (victim == null) return;
            var tm = TeamManager.Instance;

            var entry = new VisualElement();
            entry.style.flexDirection = FlexDirection.Row;
            entry.pickingMode = PickingMode.Ignore;
            if (killer != null && killer != victim)
            {
                entry.Add(NameLabel(killer, tm));
                entry.Add(Verb("eliminated"));
                entry.Add(NameLabel(victim, tm));
            }
            else
            {
                entry.Add(NameLabel(victim, tm));
                entry.Add(Verb("was eliminated"));
            }

            entry.style.backgroundColor = new Color(0f, 0f, 0f, 0.5f);
            entry.style.paddingLeft = 8f;
            entry.style.paddingRight = 8f;
            entry.style.paddingTop = 4f;
            entry.style.paddingBottom = 4f;
            entry.style.marginBottom = 4f;

            _container.Add(entry);
            _entries.Add(entry);

            if (_entries.Count > _maxEntries)
            {
                var oldest = _entries[0];
                _entries.RemoveAt(0);
                _container.Remove(oldest);
            }

            entry.schedule.Execute(() => FadeOut(entry))
                .StartingIn((long)(_entryLifetime * 1000));
        }

        private static Label Verb(string text)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.color = new Color(0.85f, 0.85f, 0.85f);
            label.style.fontSize = 13f;
            label.style.marginLeft = 6f;
            label.style.marginRight = 6f;
            return label;
        }

        private static Label NameLabel(CharacterBase character, TeamManager tm)
        {
            Team team = Team.Red;
            if (tm != null) tm.TryGetTeam(character, out team);
            var label = new Label(character.DisplayName) { pickingMode = PickingMode.Ignore };
            label.style.color = team == Team.Blue ? BlueColour : RedColour;
            label.style.fontSize = 14f;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            return label;
        }

        private void FadeOut(VisualElement entry)
        {
            entry.style.transitionProperty = new List<StylePropertyName> { new StylePropertyName("opacity") };
            entry.style.transitionDuration = new List<TimeValue> { new TimeValue(_fadeDuration, TimeUnit.Second) };
            entry.style.opacity = 0f;

            entry.schedule.Execute(() =>
            {
                _entries.Remove(entry);
                _container.Remove(entry);
            }).StartingIn((long)(_fadeDuration * 1000));
        }
    }
}