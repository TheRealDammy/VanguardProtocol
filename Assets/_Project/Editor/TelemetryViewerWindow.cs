using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;
using VanguardProtocol.Systems.Telemetry;

namespace VanguardProtocol.EditorTools
{
    /// <summary>
    /// Reads the JSON files TelemetryRecorder writes and shows them as summary, timeline,
    /// Director aggression curve, positional heatmap and utility decision breakdown.
    /// The AI's reasoning becomes something you can inspect after the match.
    /// </summary>
    public class TelemetryViewerWindow : EditorWindow
    {
        private static readonly string[] Tabs = { "Summary", "Timeline", "Director", "Heatmap", "Decisions" };

        private string[] _files = Array.Empty<string>();
        private int _fileIndex;
        private MatchTelemetry _data;
        private string _loadError;
        private int _tab;
        private Vector2 _scroll;
        private int _eventTypeFilter;
        private string _actorFilter = "";
        private int _heatTeam;

        [MenuItem("Vanguard Protocol/Telemetry Viewer")]
        public static void Open()
        {
            var window = GetWindow<TelemetryViewerWindow>("Telemetry");
            window.minSize = new Vector2(520f, 360f);
            window.RefreshFiles();
        }

        private void OnEnable() => RefreshFiles();

        private void RefreshFiles()
        {
            string folder = TelemetryRecorder.TelemetryFolder;
            _files = Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).ToArray()
                : Array.Empty<string>();
            _fileIndex = Mathf.Clamp(_fileIndex, 0, Mathf.Max(0, _files.Length - 1));
            Load();
        }

        private void Load()
        {
            _data = null;
            _loadError = null;
            if (_files.Length == 0) return;
            try
            {
                _data = JsonConvert.DeserializeObject<MatchTelemetry>(File.ReadAllText(_files[_fileIndex]));
            }
            catch (Exception e)
            {
                _loadError = e.Message;
            }
        }

        private void OnGUI()
        {
            EditorGUILayout.BeginHorizontal();
            if (_files.Length > 0)
            {
                int picked = EditorGUILayout.Popup(_fileIndex, _files.Select(Path.GetFileName).ToArray());
                if (picked != _fileIndex) { _fileIndex = picked; Load(); }
            }
            else
            {
                GUILayout.Label("No telemetry yet: play a match to completion.");
            }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Refresh", GUILayout.Width(70f))) RefreshFiles();
            if (GUILayout.Button("Open Folder", GUILayout.Width(90f)))
            {
                Directory.CreateDirectory(TelemetryRecorder.TelemetryFolder);
                EditorUtility.RevealInFinder(TelemetryRecorder.TelemetryFolder);
            }
            EditorGUILayout.EndHorizontal();

            if (_loadError != null) { EditorGUILayout.HelpBox($"Could not read file: {_loadError}", MessageType.Error); return; }
            if (_data == null) return;

            _tab = GUILayout.Toolbar(_tab, Tabs);
            EditorGUILayout.Space();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            switch (_tab)
            {
                case 0: DrawSummary(); break;
                case 1: DrawTimeline(); break;
                case 2: DrawDirector(); break;
                case 3: DrawHeatmap(); break;
                case 4: DrawDecisions(); break;
            }
            EditorGUILayout.EndScrollView();
        }

        // ------------------------------------------------------------------ Tabs

        private void DrawSummary()
        {
            EditorGUILayout.LabelField($"Match {_data.sessionMatchIndex} | {_data.scene}", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Winner", _data.winner ?? "-");
            EditorGUILayout.LabelField("Combat duration", $"{_data.combatDuration:F1}s");
            EditorGUILayout.LabelField("Events", _data.droppedEvents > 0 ? $"{_data.events.Count} (+{_data.droppedEvents} dropped)" : _data.events.Count.ToString());

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Adaptive AI rules active", EditorStyles.boldLabel);
            if (_data.adaptiveRules.Count == 0) EditorGUILayout.LabelField("  none (first match or no pattern detected)");
            foreach (var rule in _data.adaptiveRules) EditorGUILayout.LabelField("  • " + rule, EditorStyles.wordWrappedLabel);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Characters", EditorStyles.boldLabel);
            Row("Name", "Team", "Role", "K/D", "Dmg out", "Dmg in", "Abilities", "Target sw.", "Queries");
            foreach (var c in _data.characters.OrderBy(c => c.team).ThenBy(c => c.name))
                Row(c.isPlayer ? c.name + " (P)" : c.name, c.team, c.role.Replace("Role.", ""), $"{c.kills}/{c.deaths}",
                    c.damageDealt.ToString("F0"), c.damageTaken.ToString("F0"), c.abilitiesUsed.ToString(),
                    c.targetSwitches.ToString(), c.spatialQueries.ToString());

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Zone time (s)", EditorStyles.boldLabel);
            foreach (var team in _data.zoneTime)
                EditorGUILayout.LabelField(team.Key, string.Join("   ", team.Value.Select(z => $"{z.Key} {z.Value:F0}")));
        }

        private void DrawTimeline()
        {
            var types = new[] { "All" }.Concat(_data.events.Select(e => e.type).Distinct().OrderBy(t => t)).ToArray();
            EditorGUILayout.BeginHorizontal();
            _eventTypeFilter = Mathf.Clamp(EditorGUILayout.Popup("Type", _eventTypeFilter, types), 0, types.Length - 1);
            _actorFilter = EditorGUILayout.TextField("Actor", _actorFilter);
            EditorGUILayout.EndHorizontal();

            string type = types[_eventTypeFilter];
            int shown = 0;
            foreach (var e in _data.events)
            {
                if (type != "All" && e.type != type) continue;
                if (!string.IsNullOrEmpty(_actorFilter) && (e.actor == null || e.actor.IndexOf(_actorFilter, StringComparison.OrdinalIgnoreCase) < 0)) continue;
                string target = string.IsNullOrEmpty(e.target) ? "" : $" → {e.target}";
                EditorGUILayout.LabelField($"{e.t,7:F1}s  {e.type,-15} {e.actor}{target}  {e.detail}");
                if (++shown >= 1000) { EditorGUILayout.HelpBox("Showing first 1000 matches. Narrow the filter.", MessageType.Info); break; }
            }
        }

        private void DrawDirector()
        {
            EditorGUILayout.LabelField("Combat Director aggression (0-1) over combat time", EditorStyles.boldLabel);
            var curve = _data.aggressionCurve;
            if (curve.Count == 0) { EditorGUILayout.LabelField("No samples (no Combat Director in scene?)"); return; }

            Rect area = GUILayoutUtility.GetRect(position.width - 30f, 160f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(area, new Color(0.12f, 0.12f, 0.12f));
            float barWidth = Mathf.Max(1f, area.width / curve.Count);
            for (int i = 0; i < curve.Count; i++)
            {
                float a = curve[i][1];
                float h = area.height * Mathf.Clamp01(a);
                EditorGUI.DrawRect(new Rect(area.x + i * barWidth, area.y + area.height - h, Mathf.Max(1f, barWidth - 0.5f), h),
                    Color.Lerp(new Color(0.3f, 0.7f, 1f), new Color(1f, 0.3f, 0.25f), a));
            }
            GUI.Label(new Rect(area.x + 4f, area.y + 2f, 200f, 18f), "1.0");
            GUI.Label(new Rect(area.x + 4f, area.y + area.height - 18f, 200f, 18f), $"0.0   (0s → {curve[curve.Count - 1][0]:F0}s)");

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Director decisions", EditorStyles.boldLabel);
            foreach (var e in _data.events.Where(e => e.type == "Director"))
                EditorGUILayout.LabelField($"{e.t,7:F1}s  {e.detail}");
        }

        private void DrawHeatmap()
        {
            var map = _data.heatmap;
            if (map == null || map.width == 0 || map.cells.Count == 0) { EditorGUILayout.LabelField("No position samples."); return; }

            var teams = map.cells.Keys.OrderBy(k => k).ToArray();
            _heatTeam = Mathf.Clamp(GUILayout.Toolbar(_heatTeam, teams), 0, teams.Length - 1);
            var grid = map.cells[teams[_heatTeam]];
            int max = Mathf.Max(1, grid.Max());

            float cell = Mathf.Clamp(Mathf.Min((position.width - 40f) / map.width, 380f / map.height), 2f, 16f);
            Rect area = GUILayoutUtility.GetRect(map.width * cell, map.height * cell);
            EditorGUI.DrawRect(new Rect(area.x, area.y, map.width * cell, map.height * cell), new Color(0.1f, 0.1f, 0.1f));

            Color hot = teams[_heatTeam] == "Red" ? new Color(1f, 0.25f, 0.2f) : new Color(0.25f, 0.6f, 1f);
            for (int z = 0; z < map.height; z++)
                for (int x = 0; x < map.width; x++)
                {
                    int count = grid[z * map.width + x];
                    if (count == 0) continue;
                    float t = Mathf.Sqrt((float)count / max); // sqrt keeps cold cells visible
                    // Flip z so +Z (world forward) is up
                    EditorGUI.DrawRect(new Rect(area.x + x * cell, area.y + (map.height - 1 - z) * cell, cell, cell),
                        Color.Lerp(new Color(0.15f, 0.15f, 0.15f), hot, t));
                }

            EditorGUILayout.LabelField($"{map.width}x{map.height} cells of {map.cellSize}m, origin ({map.originX * map.cellSize}, {map.originZ * map.cellSize}), peak {max} samples");
        }

        private void DrawDecisions()
        {
            EditorGUILayout.LabelField("Utility actions chosen (counted on change)", EditorStyles.boldLabel);
            foreach (var actor in _data.utilityDecisions.OrderBy(a => a.Key))
            {
                EditorGUILayout.LabelField(actor.Key, EditorStyles.boldLabel);
                int total = Mathf.Max(1, actor.Value.Values.Sum());
                foreach (var action in actor.Value.OrderByDescending(a => a.Value))
                {
                    Rect r = GUILayoutUtility.GetRect(position.width - 30f, 18f, GUILayout.ExpandWidth(true));
                    float fraction = (float)action.Value / total;
                    EditorGUI.DrawRect(new Rect(r.x + 140f, r.y + 3f, (r.width - 200f) * fraction, r.height - 6f), new Color(0.35f, 0.65f, 0.4f));
                    GUI.Label(new Rect(r.x + 8f, r.y, 130f, r.height), action.Key);
                    GUI.Label(new Rect(r.x + r.width - 55f, r.y, 55f, r.height), $"{action.Value} ({fraction:P0})");
                }
            }
        }

        private static void Row(params string[] cells)
        {
            EditorGUILayout.BeginHorizontal();
            for (int i = 0; i < cells.Length; i++)
                GUILayout.Label(cells[i], GUILayout.Width(i == 0 ? 120f : 70f));
            EditorGUILayout.EndHorizontal();
        }
    }
}
