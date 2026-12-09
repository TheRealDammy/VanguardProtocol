using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Marks geometry as cover for the SpatialQuery system (GDD 8.3). CoverRating (0-1) feeds the
    /// LOS-block score. Destructible cover broadcasts <see cref="OnCoverDestroyed"/> so any AI using
    /// it re-queries immediately instead of standing behind nothing.
    /// </summary>
    [DisallowMultipleComponent]
    public class CoverObject : MonoBehaviour
    {
        [Range(0f, 1f)]
        [SerializeField] private float _coverRating = 1f;
        [SerializeField] private bool _destructible = true;
        [Tooltip("Seconds before this cover removes itself. 0 = permanent. Used by deployables.")]
        [SerializeField] private float _lifetime = 0f;

        private static readonly List<CoverObject> ActiveCover = new List<CoverObject>();

        /// <summary>Static broadcast: (cover, world position). Listeners invalidate cached cover points.</summary>
        public static event Action<CoverObject, Vector3> OnCoverDestroyed;

        public static IReadOnlyList<CoverObject> All => ActiveCover;
        public float CoverRating => _coverRating;
        public bool IsDestructible => _destructible;
        public Bounds Bounds { get; private set; }

        private float _expireTime;
        private bool _destroyed;

        public void Configure(float rating, bool destructible, float lifetime)
        {
            _coverRating = Mathf.Clamp01(rating);
            _destructible = destructible;
            _lifetime = lifetime;
            _expireTime = lifetime > 0f ? Time.time + lifetime : 0f;
        }

        private void OnEnable()
        {
            if (!ActiveCover.Contains(this)) ActiveCover.Add(this);
            RefreshBounds();
            if (_lifetime > 0f && _expireTime <= 0f) _expireTime = Time.time + _lifetime;
        }

        private void OnDisable()
        {
            ActiveCover.Remove(this);
        }

        private void Update()
        {
            if (_expireTime > 0f && Time.time >= _expireTime)
                DestroyCover(); // deployables expire through the same path so AI re-plans
        }

        public void RefreshBounds()
        {
            var col = GetComponent<Collider>();
            Bounds = col != null ? col.bounds : new Bounds(transform.position, Vector3.one);
        }

        public void DestroyCover()
        {
            if (_destroyed) return;
            _destroyed = true;
            Vector3 position = transform.position;
            ActiveCover.Remove(this);
            OnCoverDestroyed?.Invoke(this, position);
            TimedVisual.Pulse(position + Vector3.up, 2.5f, new Color(1f, 0.5f, 0.1f, 0.6f), 0.35f);
            Destroy(gameObject);
        }

        /// <summary>Nearest active cover to a point, optionally destructible only.</summary>
        public static CoverObject FindNearest(Vector3 point, float maxDistance, bool destructibleOnly)
        {
            CoverObject best = null;
            float bestDist = maxDistance * maxDistance;
            foreach (var cover in ActiveCover)
            {
                if (cover == null || (destructibleOnly && !cover._destructible)) continue;
                float d = (cover.Bounds.ClosestPoint(point) - point).sqrMagnitude;
                if (d < bestDist) { bestDist = d; best = cover; }
            }
            return best;
        }
    }
}
