using System.Collections.Generic;
using UnityEngine;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Pooled bullet tracer. Readable Chaos pillar: every shot, hit or miss, is visible.
    /// Built at runtime with a LineRenderer, so no prefab is required.
    /// </summary>
    public class TracerEffect : MonoBehaviour
    {
        private const float Lifetime = 0.07f;
        private static readonly Stack<TracerEffect> Pool = new Stack<TracerEffect>();
        private static Material _material;
        private static Transform _poolRoot;

        private LineRenderer _line;
        private float _expireTime;
        private Color _color;

        public static void Spawn(Vector3 from, Vector3 to, Color color)
        {
            if (!Application.isPlaying) return;

            TracerEffect tracer = Pool.Count > 0 ? Pool.Pop() : Create();
            if (tracer == null) return;

            tracer._color = color;
            tracer._expireTime = Time.time + Lifetime;
            tracer._line.SetPosition(0, from);
            tracer._line.SetPosition(1, to);
            tracer._line.startColor = color;
            tracer._line.endColor = color;
            tracer.gameObject.SetActive(true);
        }

        private static TracerEffect Create()
        {
            if (_poolRoot == null)
            {
                _poolRoot = new GameObject("[TracerPool]").transform;
            }
            if (_material == null)
            {
                // Sprites/Default honours vertex colour + alpha, which the line fade relies on
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
                if (shader == null) return null;
                _material = new Material(shader);
            }

            var go = new GameObject("Tracer");
            go.transform.SetParent(_poolRoot, false);
            var line = go.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.startWidth = 0.03f;
            line.endWidth = 0.015f;
            line.sharedMaterial = _material;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var tracer = go.AddComponent<TracerEffect>();
            tracer._line = line;
            return tracer;
        }

        private void Update()
        {
            float remaining = _expireTime - Time.time;
            if (remaining <= 0f)
            {
                gameObject.SetActive(false);
                Pool.Push(this);
                return;
            }

            float alpha = remaining / Lifetime;
            var c = new Color(_color.r, _color.g, _color.b, _color.a * alpha);
            _line.startColor = c;
            _line.endColor = c;
        }

        private void OnDestroy()
        {
            // Scene reload destroys pooled tracers; drop stale references
            Pool.Clear();
        }
    }
}
