using System;
using System.Collections.Generic;

namespace VanguardProtocol.Systems.Telemetry
{
    // Plain DTOs serialised with Newtonsoft. No Unity types (Vector3 has self-referencing
    // properties that break Newtonsoft), so positions are stored as float[3].

    [Serializable]
    public class MatchTelemetry
    {
        public int version = 1;
        public string startedAtUtc;
        public string scene;
        public int sessionMatchIndex;
        public string winner;
        public float combatDuration;
        public List<string> adaptiveRules = new List<string>();
        public List<CharacterSummary> characters = new List<CharacterSummary>();
        public List<TelemetryEvent> events = new List<TelemetryEvent>();
        public List<float[]> aggressionCurve = new List<float[]>();       // [time, aggression]
        public Dictionary<string, Dictionary<string, int>> utilityDecisions = new Dictionary<string, Dictionary<string, int>>(); // actor -> GOAP action id -> times executed (name kept for file compatibility)
        public Dictionary<string, Dictionary<string, float>> zoneTime = new Dictionary<string, Dictionary<string, float>>();     // team -> zone -> seconds
        public Heatmap heatmap = new Heatmap();
        public int droppedEvents;
    }

    [Serializable]
    public class CharacterSummary
    {
        public string name;
        public string role;
        public string team;
        public bool isPlayer;
        public int kills;
        public int deaths;
        public float damageDealt;
        public float damageTaken;
        public int abilitiesUsed;
        public int targetSwitches;
        public int spatialQueries;
        public float timeAlive;
    }

    [Serializable]
    public class TelemetryEvent
    {
        public float t;           // seconds since combat started (negative during deployment)
        public string type;       // Kill, Ability, TargetSwitch, SpatialQuery, UtilityDecision, StateChange, FocusFire, Ping, Director, CoverDestroyed
        public string actor;
        public string target;
        public string detail;
        public float[] pos;
    }

    [Serializable]
    public class Heatmap
    {
        public float cellSize = 2f;
        public int originX;
        public int originZ;
        public int width;
        public int height;
        public Dictionary<string, int[]> cells = new Dictionary<string, int[]>(); // team -> row-major counts
    }
}
