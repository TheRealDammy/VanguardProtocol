using System.Collections.Generic;
using UnityEngine;

namespace VanguardProtocol.Systems
{
    public enum MapZone
    {
        None,
        FlankCorridor, // Zone A: narrow lanes, cover heavy
        CentralPlaza,  // Zone B: open kill zone
        HighGround     // Zone C: elevated, sightlines over B
    }

    /// <summary>
    /// Tags a region of the arena (GDD 2.3). Used by telemetry (zone heatmap), the Adaptive AI
    /// (preferred zone) and the Sniper AI (high ground). Bounds are taken from the collider,
    /// or from the transform scale if there is none.
    /// </summary>
    public class ZoneVolume : MonoBehaviour
    {
        [SerializeField] private MapZone _zone = MapZone.CentralPlaza;

        private static readonly List<ZoneVolume> Zones = new List<ZoneVolume>();
        private Bounds _bounds;

        public MapZone Zone => _zone;
        public Bounds Bounds => _bounds;
        public Vector3 Centre => _bounds.center;

        public void SetZone(MapZone zone) => _zone = zone;

        private void OnEnable()
        {
            var col = GetComponent<Collider>();
            _bounds = col != null ? col.bounds : new Bounds(transform.position, transform.lossyScale);
            if (col != null) col.isTrigger = true;
            Zones.Add(this);
        }

        private void OnDisable() => Zones.Remove(this);

        public static MapZone ZoneAt(Vector3 position)
        {
            foreach (var z in Zones)
                if (z._bounds.Contains(position)) return z._zone;
            return MapZone.None;
        }

        public static bool TryGetZone(MapZone zone, out ZoneVolume volume)
        {
            foreach (var z in Zones)
            {
                if (z._zone == zone) { volume = z; return true; }
            }
            volume = null;
            return false;
        }

        private void OnDrawGizmos()
        {
            var col = GetComponent<Collider>();
            var b = col != null ? col.bounds : new Bounds(transform.position, transform.lossyScale);
            Gizmos.color = _zone switch
            {
                MapZone.FlankCorridor => new Color(0.2f, 0.6f, 1f, 0.15f),
                MapZone.CentralPlaza => new Color(1f, 0.8f, 0.2f, 0.15f),
                MapZone.HighGround => new Color(0.4f, 1f, 0.4f, 0.15f),
                _ => new Color(1f, 1f, 1f, 0.1f)
            };
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
