using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Shared plumbing for the HUD controllers. Layout and styling live in HUD.uxml and
    /// Vanguard.uss; controllers only find their elements by name, toggle classes and write data.
    /// </summary>
    public static class Hud
    {
        public const string Hidden = "vp-hidden";
        private static bool _warned;
        private static Texture2D _vignette;

        /// <summary>The "hud-root" element of the HUD.uxml layout, or null (with one warning) if the
        /// UIDocument has no layout assigned.</summary>
        public static VisualElement Root(UIDocument document, Object context)
        {
            var root = document != null ? document.rootVisualElement : null;
            var hud = root != null ? root.Q<VisualElement>("hud-root") : null;
            if (hud == null && !_warned)
            {
                _warned = true;
                Debug.LogWarning("[HUD] The UIDocument has no HUD.uxml layout. Assign Assets/_Project/UI/Layouts/HUD.uxml " +
                                 "as its Source Asset, or run Vanguard Protocol > Upgrade Scene HUD.", context);
            }
            return hud;
        }

        public static void Show(VisualElement element, bool visible)
        {
            if (element != null) element.EnableInClassList(Hidden, !visible);
        }

        /// <summary>World position to panel coordinates; null if behind the camera.</summary>
        public static Vector2? WorldToPanel(VisualElement anyElement, Vector3 world, Camera camera)
        {
            if (anyElement == null || anyElement.panel == null || camera == null) return null;
            Vector3 viewport = camera.WorldToViewportPoint(world);
            if (viewport.z <= 0f) return null;
            return RuntimePanelUtils.CameraTransformWorldToPanel(anyElement.panel, world, camera);
        }

        public static void Place(VisualElement element, Vector2 panelPosition)
        {
            element.style.left = panelPosition.x;
            element.style.top = panelPosition.y;
        }

        public static Color TeamColour(Team team) =>
            team == Team.Blue ? new Color(0.33f, 0.77f, 1f) : new Color(1f, 0.32f, 0.28f);

        /// <summary>Radial alpha gradient used by the screen vignettes (generated once, no asset needed).</summary>
        public static Texture2D VignetteTexture
        {
            get
            {
                if (_vignette != null) return _vignette;
                const int size = 128;
                _vignette = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) / size * 2f - 1f;
                        float dy = (y + 0.5f) / size * 2f - 1f;
                        float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421f;
                        float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1f, d));
                        _vignette.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                    }
                _vignette.Apply();
                return _vignette;
            }
        }

        public static Label Label(string text, params string[] classes)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) label.AddToClassList(c);
            return label;
        }

        public static VisualElement Element(params string[] classes)
        {
            var element = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var c in classes) element.AddToClassList(c);
            return element;
        }

        /// <summary>Builds the bar structure the theme expects (bar > trail + fill [+ text]).</summary>
        public static VisualElement Bar(bool withText, params string[] classes)
        {
            var bar = Element("vp-bar");
            foreach (var c in classes) bar.AddToClassList(c);
            bar.Add(Element("vp-bar__trail"));
            bar.Add(Element("vp-bar__fill"));
            if (withText) bar.Add(Label("", "vp-bar__text"));
            return bar;
        }
    }

    /// <summary>
    /// Drives a themed bar (fill + delayed damage trail + optional text). The trail holds for a
    /// moment after damage, then drains, so big hits read clearly.
    /// </summary>
    public class BarView
    {
        private readonly VisualElement _root;
        private readonly VisualElement _fill;
        private readonly VisualElement _trail;
        private readonly Label _text;

        private float _target = 1f;
        private float _shown = 1f;
        private float _trailValue = 1f;
        private float _trailHold;

        /// <summary>Below this fraction the bar gets the vp-bar--low class (negative: never).</summary>
        public float LowThreshold { get; set; } = -1f;
        public bool IsValid => _root != null;

        public BarView(VisualElement root)
        {
            _root = root;
            if (root == null) return;
            _fill = root.Q<VisualElement>(className: "vp-bar__fill");
            _trail = root.Q<VisualElement>(className: "vp-bar__trail");
            _text = root.Q<Label>(className: "vp-bar__text");
            root.schedule.Execute(Tick).Every(16);
        }

        public void Set(float fraction, string text = null)
        {
            if (_root == null) return;
            fraction = Mathf.Clamp01(fraction);
            if (fraction < _target) _trailHold = 0.4f;
            _target = fraction;
            if (text != null && _text != null) _text.text = text;
            if (LowThreshold >= 0f) _root.EnableInClassList("vp-bar--low", fraction < LowThreshold);
        }

        public void SetInstant(float fraction)
        {
            Set(fraction);
            _shown = _trailValue = _target;
            Apply();
        }

        private void Tick()
        {
            float dt = Time.unscaledDeltaTime;
            _shown = Mathf.MoveTowards(_shown, _target, dt * 2.5f);
            if (_target > _trailValue) _trailValue = _shown;
            else if (_trailHold > 0f) _trailHold -= dt;
            else _trailValue = Mathf.MoveTowards(_trailValue, _target, dt * 0.9f);
            Apply();
        }

        private void Apply()
        {
            if (_fill != null) _fill.style.width = Length.Percent(_shown * 100f);
            if (_trail != null) _trail.style.width = Length.Percent(Mathf.Max(_trailValue, _shown) * 100f);
        }
    }
}
