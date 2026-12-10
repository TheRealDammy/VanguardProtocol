using UnityEngine;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Self-animating placeholder VFX: expanding pulses (heal, flash, detonation), thrown
    /// projectiles and ground markers. Built from primitives at runtime so abilities read
    /// clearly before real VFX exist. Swap the spawn calls for particle prefabs later.
    /// </summary>
    public class TimedVisual : MonoBehaviour
    {
        private static Material _material;

        private Renderer _renderer;
        private MaterialPropertyBlock _mpb;
        private Color _color;
        private float _startTime;
        private float _duration;
        private Vector3 _startScale;
        private Vector3 _endScale;
        private Vector3 _from;
        private Vector3 _to;
        private float _arcHeight;
        private bool _moves;
        private Transform _follow;

        // -- Factory --

        /// <summary>Sphere that grows from 0 to <paramref name="radius"/> and fades out.</summary>
        public static TimedVisual Pulse(Vector3 position, float radius, Color color, float duration = 0.4f)
        {
            var v = Create(PrimitiveType.Sphere, position, color, duration);
            if (v == null) return null;
            v._startScale = Vector3.one * 0.2f;
            v._endScale = Vector3.one * radius * 2f;
            return v;
        }

        /// <summary>Small sphere travelling on an arc (grenades, charges).</summary>
        public static TimedVisual Projectile(Vector3 from, Vector3 to, Color color, float duration, float arcHeight = 2f)
        {
            var v = Create(PrimitiveType.Sphere, from, color, duration);
            if (v == null) return null;
            v._startScale = v._endScale = Vector3.one * 0.25f;
            v._from = from;
            v._to = to;
            v._arcHeight = arcHeight;
            v._moves = true;
            return v;
        }

        /// <summary>Flat disc on the ground (pings, planted charges, aura radius).</summary>
        public static TimedVisual GroundMarker(Vector3 position, float radius, Color color, float duration)
        {
            var v = Create(PrimitiveType.Cylinder, position + Vector3.up * 0.02f, color, duration);
            if (v == null) return null;
            v._startScale = v._endScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            return v;
        }

        /// <summary>Thin vertical beam above a world point (ping marker).</summary>
        public static TimedVisual Beam(Vector3 position, Color color, float duration, float height = 6f)
        {
            var v = Create(PrimitiveType.Cylinder, position + Vector3.up * height * 0.5f, color, duration);
            if (v == null) return null;
            v._startScale = v._endScale = new Vector3(0.12f, height * 0.5f, 0.12f);
            return v;
        }

        public TimedVisual Following(Transform target)
        {
            _follow = target;
            return this;
        }

        private static TimedVisual Create(PrimitiveType type, Vector3 position, Color color, float duration)
        {
            if (!Application.isPlaying) return null;
            if (_material == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return null;
                _material = new Material(shader);
            }

            var go = GameObject.CreatePrimitive(type);
            go.name = "VFX_" + type;
            var col = go.GetComponent<Collider>();
            if (col != null) Destroy(col); // visuals must never block raycasts or NavMesh

            go.transform.position = position;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = _material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var v = go.AddComponent<TimedVisual>();
            v._renderer = r;
            v._mpb = new MaterialPropertyBlock();
            v._color = color;
            v._duration = Mathf.Max(0.01f, duration);
            v._startTime = Time.time;
            v._startScale = v._endScale = go.transform.localScale;
            v.Apply(0f);
            return v;
        }

        private void Update()
        {
            float t = (Time.time - _startTime) / _duration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            Apply(t);
        }

        private void Apply(float t)
        {
            transform.localScale = Vector3.Lerp(_startScale, _endScale, t);

            if (_moves)
            {
                Vector3 p = Vector3.Lerp(_from, _to, t);
                p.y += Mathf.Sin(t * Mathf.PI) * _arcHeight;
                transform.position = p;
            }
            else if (_follow != null)
            {
                transform.position = new Vector3(_follow.position.x, transform.position.y, _follow.position.z);
            }

            // Projectiles stay solid; pulses and markers fade out
            float alpha = _moves ? _color.a : _color.a * (1f - t);
            _mpb.SetColor("_Color", new Color(_color.r, _color.g, _color.b, alpha));
            _renderer.SetPropertyBlock(_mpb);
        }
    }
}
