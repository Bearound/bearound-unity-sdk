using UnityEngine;

namespace BearoundProof
{
    // The test player uses the built-in IMGUI module. Draw in physical pixels to keep text sharp.
    public sealed partial class ProofRunner
    {
        GUIStyle _label;
        float _scale, _left, _top, _height, _bodyHeight, _bodyStart;
        readonly DashboardScroll _motion = new DashboardScroll();
        float _scroll { get => _motion.Offset; set => _motion.Offset = value; }
        bool _drag, _down, _insideBody;
        bool Scrolling => _motion.Dragging || _motion.Moving;
        int _activeRate;
        double _fastUntil;

        void ConfigureDrawing()
        {
            useGUILayout = false;
            _activeRate = Mathf.Clamp(Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value), 60, 120);
            Application.targetFrameRate = 60;
        }

        void Update()
        {
            _motion.Advance(Time.unscaledDeltaTime);
            if (_down || Scrolling) _fastUntil = Time.realtimeSinceStartupAsDouble + .5;
            int rate = Time.realtimeSinceStartupAsDouble < _fastUntil ? _activeRate : 60;
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }

        void StopGesture()
        {
            _motion.Cancel();
            _drag = _down = false;
        }

        Rect Area(float x, float y, float w, float h) =>
            new Rect(_left + x * _scale, _top + y * _scale, w * _scale, h * _scale);

        void OnGUI()
        {
            if (_label == null) _label = new GUIStyle { clipping = TextClipping.Clip, richText = false };
            var safe = Screen.safeArea;
            _scale = Mathf.Min(safe.width / 390f, safe.height / 510f);
            if (_scale <= 0) return;
            _left = safe.center.x - 195 * _scale;
            _top = Screen.height - safe.yMax;
            _height = safe.height / _scale;
            var e = Event.current;
            var now = Time.realtimeSinceStartupAsDouble;
            if (e.type == EventType.MouseDown)
            {
                bool inBody = e.mousePosition.y >= _bodyStart && e.mousePosition.y <= _bodyStart + _bodyHeight * _scale;
                _down = true;
                // A touch used to stop momentum must not also pin a beacon or toggle scanning.
                _drag = inBody && _motion.Moving;
                _motion.Cancel();
                if (inBody) _motion.Begin(e.mousePosition.y / _scale, now);
                return;
            }
            if (_down && e.type == EventType.MouseDrag)
            {
                _motion.Move(e.mousePosition.y / _scale, now);
                _drag |= _motion.Dragging;
                return;
            }
            if (e.type == EventType.ScrollWheel)
            {
                StopGesture();
                _scroll += e.delta.y * 18;
                return;
            }
            if (e.rawType == EventType.MouseUp)
            {
                _motion.Release(now);
                if (_drag || !_down) { _down = false; return; }
            }
            else if (e.type != EventType.Repaint) return;
            Box(-_left / _scale, -_top / _scale, Screen.width / _scale, Screen.height / _scale, Background);
            DrawPage();
            if (e.rawType == EventType.MouseUp) _down = false;
        }

        void BeginBody(float y, float height)
        {
            _insideBody = true;
            _bodyHeight = height;
            _bodyStart = _top + y * _scale;
            GUI.BeginGroup(Area(0, y, 390, height));
            _left = 0;
            _top = -_scroll * _scale;
        }

        void EndBody(float contentHeight)
        {
            _insideBody = false;
            GUI.EndGroup();
            _motion.Max = contentHeight - _bodyHeight;
        }

        bool Visible(float y, float h) => y + h >= _scroll && y < _scroll + _bodyHeight;

        bool Tap(float x, float y, float w, float h)
        {
            var e = Event.current;
            if (!_down || _drag || e.type != EventType.MouseUp || !Area(x, y, w, h).Contains(e.mousePosition)) return false;
            if (_insideBody && (e.mousePosition.y < 0 || e.mousePosition.y > _bodyHeight * _scale)) return false;
            e.Use();
            return true;
        }

        void Box(float x, float y, float w, float h, Color color, float radius = 0)
        {
            if (Event.current.type != EventType.Repaint || (_insideBody && !Visible(y, h))) return;
            GUI.DrawTexture(Area(x, y, w, h), Texture2D.whiteTexture, ScaleMode.StretchToFill,
                true, 0, color, 0, radius * _scale);
        }

        void Text(float x, float y, float width, string value, int size, Color color,
            bool bold = false, TextAnchor anchor = TextAnchor.MiddleLeft)
        {
            if (Event.current.type != EventType.Repaint || (_insideBody && !Visible(y - 17, 34))) return;
            _label.fontSize = Mathf.RoundToInt(size * _scale);
            _label.normal.textColor = color;
            _label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            _label.alignment = anchor;
            GUI.Label(Area(x, y - 17, width, 34), value, _label);
        }

        void Center(float y, string text, int size, Color color, bool bold = false) =>
            Text(16, y, 358, text, size, color, bold, TextAnchor.MiddleCenter);

        bool ActionButton(float y, string title, Color color, bool allowed = true)
        {
            bool enabled = _ready && !_busy && allowed;
            Box(16, y, 358, 41, enabled ? color : Divider, 21);
            Center(y + 20, title, 15, enabled ? _dark ? Rgb(0x131B27) : Color.white : Muted, true);
            return enabled && Tap(16, y - 2, 358, 45);
        }

        void Stroke(float x, float y, float x2, float y2, float width, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            var before = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(y2 - y, x2 - x) * Mathf.Rad2Deg, Area(x, y, 0, 0).position);
            Box(x, y - width / 2, new Vector2(x2 - x, y2 - y).magnitude, width, color);
            GUI.matrix = before;
        }

        void PermissionIcon(float x, float y, int icon, Color color)
        {
            if (icon == 0)
            {
                for (int i = 0; i < 6; i++) Box(x - 6 + i, y + i, 12 - i * 2, 2, color);
                Box(x - 6, y - 8, 12, 12, color, 6);
                Box(x - 2, y - 4, 4, 4, Panel, 2);
            }
            else if (icon == 1)
            {
                Stroke(x, y - 8, x, y + 8, 1.7f, color);
                Stroke(x, y - 8, x + 4, y - 4, 1.7f, color);
                Stroke(x, y + 8, x + 4, y + 4, 1.7f, color);
                Stroke(x - 5, y - 5, x + 4, y + 4, 1.7f, color);
                Stroke(x - 5, y + 5, x + 4, y - 4, 1.7f, color);
            }
            else
            {
                Box(x - 5, y - 7, 10, 11, color, 5);
                Box(x - 5, y - 2, 10, 6, color);
                Box(x - 7, y + 3, 14, 2, color, 1);
                Box(x - 1.5f, y + 6, 3, 2, color, 1);
            }
        }

        void SensorIcon(float x, float y)
        {
            Box(x - 2, y - 2, 4, 4, Ink, 2);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                for (int r = 5; r <= 10; r += 5)
                {
                    Stroke(x + sign * r, y - r * .32f, x + sign * r, y + r * .32f, 1.8f, Ink);
                    Stroke(x + sign * r, y - r * .32f, x + sign * r * .7f, y - r * .7f, 1.8f, Ink);
                    Stroke(x + sign * r, y + r * .32f, x + sign * r * .7f, y + r * .7f, 1.8f, Ink);
                }
            }
        }
    }
}
