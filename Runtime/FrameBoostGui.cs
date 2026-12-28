// Skin and widgets for the in-game menu and the Post Processing panel. Everything is drawn from code, there are no image files.
//
// IMGUI calls OnGUI several times per frame (layout, input, repaint) and wants the same controls each time. So a widget always
// makes the same GUILayout calls, draws only on Repaint, and returns the new value without applying it.
using System.Collections.Generic;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("FrameBoost.PostProcessing")]

namespace FrameBoost
{
    internal sealed class FrameBoostGui
    {
        public static readonly Color Bg = Hex(0x0D0F14, 0.97f);
        public static readonly Color Card = Hex(0x171A22);
        public static readonly Color CardHi = Hex(0x1F2330);
        public static readonly Color Line = Hex(0x2B3040);
        public static readonly Color Text = Hex(0xECEEF3);
        public static readonly Color TextDim = Hex(0x8C92A4);
        public static readonly Color Accent = Hex(0x5B8CFF);
        public static readonly Color Nvidia = Hex(0x76B900);
        public static readonly Color Amd = Hex(0xED1C24);
        public static readonly Color Good = Hex(0x3DDC84);
        public static readonly Color Warn = Hex(0xFFB020);
        public static readonly Color Bad = Hex(0xFF5468);

        /// <summary>1 = the size at 1080p.</summary>
        public float Scale { get; private set; }
        public GUISkin Skin { get; private set; }

        public GUIStyle Window, Title, Subtitle, Label, LabelDim, Small, SmallWrap, SmallDim, Big, BigUnit, SectionTitle, Note, CardStyle,
            SegText, SegTextOn, BadgeText, Mono, CloseButton, TabText, TabTextOn, Field, SmallDimRight;

        readonly Dictionary<(uint fill, uint border, int radius, int borderWidth), Texture2D> _rounded =
            new Dictionary<(uint, uint, int, int), Texture2D>();
        readonly Dictionary<int, GUIStyle> _fillStyles = new Dictionary<int, GUIStyle>();
        readonly List<Object> _owned = new List<Object>();
        readonly Dictionary<int, float> _anim = new Dictionary<int, float>();

        /// <summary>Size at 1080p to screen pixels.</summary>
        public int Px(float v) => Mathf.Max(1, Mathf.RoundToInt(v * Scale));

        /// <summary>Only works inside OnGUI. Does nothing when the skin already has this scale.</summary>
        public void Build(float scale)
        {
            if (Skin != null && Mathf.Approximately(scale, Scale))
                return;
            Dispose();
            Scale = scale;

            Skin = Object.Instantiate(GUI.skin);
            Skin.hideFlags = HideFlags.HideAndDontSave;
            _owned.Add(Skin);

            Window = new GUIStyle
            {
                normal = { background = Rounded(Bg, 14, Line, 1f) },
                onNormal = { background = Rounded(Bg, 14, Line, 1f) },
                border = Border(14),
                padding = new RectOffset(Px(18), Px(18), Px(14), Px(14)),
            };
            CardStyle = new GUIStyle
            {
                normal = { background = Rounded(Card, 10) },
                border = Border(10),
                padding = new RectOffset(Px(14), Px(14), Px(12), Px(12)),
                margin = new RectOffset(0, 0, Px(4), Px(8)),
            };

            Title = MakeText(20, Text, FontStyle.Bold);
            Subtitle = MakeText(12, TextDim);
            Label = MakeText(14, Text);
            LabelDim = MakeText(14, TextDim);
            Small = MakeText(12, Text);
            SmallDim = MakeText(12, TextDim);
            SmallDimRight = MakeText(12, TextDim);
            SmallDimRight.alignment = TextAnchor.MiddleRight;
            SmallWrap = MakeText(12, Text);
            SmallWrap.wordWrap = true; // needs its own style, IMGUI measures the wrapping during layout
            Big = MakeText(34, Text, FontStyle.Bold);
            BigUnit = MakeText(13, TextDim);
            SectionTitle = MakeText(11, TextDim, FontStyle.Bold);
            SectionTitle.margin = new RectOffset(0, 0, Px(10), Px(4));
            Note = MakeText(12, TextDim);
            Note.wordWrap = true;
            Note.richText = true;
            SegText = MakeText(13, TextDim, FontStyle.Bold);
            SegText.alignment = TextAnchor.MiddleCenter;
            SegTextOn = MakeText(13, Color.white, FontStyle.Bold);
            SegTextOn.alignment = TextAnchor.MiddleCenter;
            TabText = MakeText(13, TextDim, FontStyle.Bold);
            TabText.alignment = TextAnchor.MiddleCenter;
            TabTextOn = MakeText(13, Text, FontStyle.Bold);
            TabTextOn.alignment = TextAnchor.MiddleCenter;
            BadgeText = MakeText(10, Text, FontStyle.Bold);
            BadgeText.alignment = TextAnchor.MiddleCenter;
            Mono = MakeText(11, TextDim);
            Mono.wordWrap = true;
            CloseButton = MakeText(18, TextDim, FontStyle.Bold);
            CloseButton.alignment = TextAnchor.MiddleCenter;
            CloseButton.hover.textColor = Text;
            Field = MakeText(13, Text);
            Field.normal.background = Rounded(Card, 8, Line, 1f);
            Field.focused.background = Rounded(Card, 8, Accent, 1f);
            Field.focused.textColor = Text;
            Field.border = Border(8);
            Field.padding = new RectOffset(Px(10), Px(10), Px(6), Px(6));
            Field.fixedHeight = Px(30);

            // IMGUI finds the thumb by its name in the skin, so change it in place.
            Skin.verticalScrollbar.normal.background = Rounded(Hex(0x000000, 0f), 3);
            Skin.verticalScrollbar.fixedWidth = Px(6);
            Skin.verticalScrollbar.border = Border(3);
            Skin.verticalScrollbar.margin = new RectOffset(Px(6), 0, 0, 0);
            Skin.verticalScrollbar.padding = new RectOffset(0, 0, 0, 0);
            Skin.verticalScrollbarThumb.normal.background = Rounded(Line, 3);
            Skin.verticalScrollbarThumb.fixedWidth = Px(6);
            Skin.verticalScrollbarThumb.border = Border(3);
            Skin.verticalScrollbarUpButton.fixedHeight = 0;
            Skin.verticalScrollbarDownButton.fixedHeight = 0;
            Skin.scrollView.padding = new RectOffset(0, 0, 0, 0);
            Skin.label = Label;
        }

        public void Dispose()
        {
            foreach (Object o in _owned)
                if (o != null)
                    Object.Destroy(o);
            _owned.Clear();
            _rounded.Clear();
            _fillStyles.Clear();
            Skin = null;
        }

        GUIStyle MakeText(int size, Color color, FontStyle style = FontStyle.Normal)
        {
            return new GUIStyle
            {
                fontSize = Px(size),
                fontStyle = style,
                normal = { textColor = color },
                wordWrap = false,
                clipping = TextClipping.Clip,
                margin = new RectOffset(0, 0, Px(2), Px(2)),
                padding = new RectOffset(0, 0, 0, 0),
                alignment = TextAnchor.MiddleLeft,
            };
        }

        // Corner radius plus one pixel, this part of Rounded() is not stretched.
        RectOffset Border(int radius)
        {
            int b = Px(radius) + 1;
            return new RectOffset(b, b, b, b);
        }


        /// <summary>A rounded rectangle that can be stretched with <see cref="Border"/>.</summary>
        public Texture2D Rounded(Color fill, float radius, Color border = default, float borderWidth = 0f)
        {
            int r = Px(radius);
            var key = (Pack(fill), Pack(border), r, Mathf.RoundToInt(borderWidth * 8f));
            if (_rounded.TryGetValue(key, out Texture2D cached) && cached != null)
                return cached;

            // d is the distance to the edge, negative inside. 0.5 - d gives a soft edge one pixel wide.
            int size = r * 2 + 4;
            float bw = borderWidth * Scale;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave,
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float fx = x + 0.5f, fy = y + 0.5f;
                    float cx = Mathf.Clamp(fx, r, size - r), cy = Mathf.Clamp(fy, r, size - r);
                    float d = Mathf.Sqrt((fx - cx) * (fx - cx) + (fy - cy) * (fy - cy)) - r;
                    float coverage = Mathf.Clamp01(0.5f - d);
                    Color c = fill;
                    if (bw > 0f)
                        c = Color.Lerp(border, fill, Mathf.Clamp01(0.5f - (d + bw)));
                    c.a *= coverage;
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true); // the CPU copy is not needed any more
            _rounded[key] = tex;
            _owned.Add(tex);
            return tex;
        }

        static uint Pack(Color c)
        {
            Color32 v = c;
            return ((uint)v.r << 24) | ((uint)v.g << 16) | ((uint)v.b << 8) | v.a;
        }

        /// <summary>Draws a filled rounded rectangle, on Repaint only.</summary>
        public void Fill(Rect rect, Color color, float radius)
        {
            if (Event.current.type != EventType.Repaint || color.a <= 0f || rect.width <= 0f || rect.height <= 0f)
                return;
            int r = Mathf.Max(1, Mathf.Min(Px(radius), Mathf.FloorToInt(Mathf.Min(rect.width, rect.height) * 0.5f)));
            if (!_fillStyles.TryGetValue(r, out GUIStyle style))
            {
                Texture2D tex = Rounded(Color.white, r / Scale);
                int b = Mathf.Max(1, (tex.width - 2) / 2);
                style = new GUIStyle { normal = { background = tex }, border = new RectOffset(b, b, b, b) };
                _fillStyles[r] = style;
            }
            Color prev = GUI.color;
            float alpha = prev.a * color.a * (GUI.enabled ? 1f : 0.4f);
            GUI.color = new Color(prev.r * color.r, prev.g * color.g, prev.b * color.b, alpha);
            style.Draw(rect, false, false, false, false);
            GUI.color = prev;
        }

        float Animate(int id, float target)
        {
            if (!_anim.TryGetValue(id, out float v))
                v = target;
            // OnGUI runs several times per frame, move only once.
            if (Event.current == null || Event.current.type == EventType.Repaint)
                v = Mathf.MoveTowards(v, target, Time.unscaledDeltaTime * 8f);
            _anim[id] = v;
            return v;
        }


        public void Section(string title)
        {
            GUILayout.Label(title.ToUpperInvariant(), SectionTitle);
        }

        /// <summary>Label on the left, switch on the right. Returns the new value.</summary>
        public bool Switch(string label, bool value, bool enabled = true, string hint = null, Color? accent = null)
        {
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && enabled;
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label(label, GUI.enabled ? Label : LabelDim);
            if (!string.IsNullOrEmpty(hint))
                GUILayout.Label(hint, Note);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            Rect r = GUILayoutUtility.GetRect(Px(44), Px(24), GUILayout.Width(Px(44)), GUILayout.Height(Px(24)));
            r.y += Px(2);
            int id = GUIUtility.GetControlID(FocusType.Passive, r);
            float t = Animate(id, value ? 1f : 0f);
            Color on = accent ?? Accent;
            Fill(r, Color.Lerp(Line, on, t), 12);
            float knob = Px(18);
            var k = new Rect(Mathf.Lerp(r.x + Px(3), r.xMax - Px(3) - knob, t), r.y + (r.height - knob) * 0.5f, knob, knob);
            Fill(k, Text, 9);
            if (GUI.Button(r, GUIContent.none, GUIStyle.none))
                value = !value;
            GUILayout.EndHorizontal();
            GUI.enabled = prevEnabled;
            return value;
        }

        /// <summary>A row of buttons with one selected. A null mask means all are enabled.</summary>
        public int Segmented(int selected, string[] options, bool[] enabledMask = null, Color? accent = null, float height = 30f)
        {
            Rect r = GUILayoutUtility.GetRect(0, Px(height), GUILayout.ExpandWidth(true), GUILayout.Height(Px(height)));
            r.y += Px(2);
            r.height -= Px(2);
            Fill(r, Card, 8);
            float w = r.width / options.Length;
            bool prevEnabled = GUI.enabled;
            for (int i = 0; i < options.Length; i++)
            {
                bool on = i == selected;
                GUI.enabled = prevEnabled && (enabledMask == null || enabledMask[i]);
                var cell = new Rect(r.x + w * i, r.y, w, r.height);
                if (on)
                    Fill(new Rect(cell.x + Px(3), cell.y + Px(3), cell.width - Px(6), cell.height - Px(6)), accent ?? Accent, 6);
                else if (GUI.enabled && cell.Contains(Event.current.mousePosition))
                    Fill(new Rect(cell.x + Px(3), cell.y + Px(3), cell.width - Px(6), cell.height - Px(6)), CardHi, 6);
                GUIStyle style = on ? SegTextOn : SegText;
                Color prev = GUI.color;
                if (!GUI.enabled)
                    GUI.color = new Color(prev.r, prev.g, prev.b, prev.a * 0.4f);
                GUI.Label(cell, options[i], style);
                GUI.color = prev;
                if (GUI.Button(cell, GUIContent.none, GUIStyle.none))
                    selected = i;
            }
            GUI.enabled = prevEnabled;
            return selected;
        }

        public int Tabs(int selected, string[] tabs)
        {
            Rect r = GUILayoutUtility.GetRect(0, Px(34), GUILayout.ExpandWidth(true), GUILayout.Height(Px(34)));
            float w = r.width / tabs.Length;
            Fill(new Rect(r.x, r.yMax - Px(1), r.width, Px(1)), Line, 0.5f);
            for (int i = 0; i < tabs.Length; i++)
            {
                var cell = new Rect(r.x + w * i, r.y, w, r.height);
                bool on = i == selected;
                GUI.Label(cell, tabs[i], on ? TabTextOn : TabText);
                if (on)
                    Fill(new Rect(cell.x + w * 0.2f, r.yMax - Px(3), w * 0.6f, Px(3)), Accent, 1.5f);
                if (GUI.Button(cell, GUIContent.none, GUIStyle.none))
                    selected = i;
            }
            return selected;
        }

        public float Slider(string label, float value, float min, float max, System.Func<float, string> format, bool enabled = true, float step = 0f)
        {
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && enabled;
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUI.enabled ? Label : LabelDim);
            GUILayout.FlexibleSpace();
            GUILayout.Label(format(value), SmallDim);
            GUILayout.EndHorizontal();

            Rect r = GUILayoutUtility.GetRect(0, Px(22), GUILayout.ExpandWidth(true), GUILayout.Height(Px(22)));
            float thumb = Px(18);
            float t = Mathf.InverseLerp(min, max, value);
            var track = new Rect(r.x, r.center.y - Px(3), r.width, Px(6));
            Fill(track, Line, 3);
            Fill(new Rect(track.x, track.y, thumb * 0.5f + t * (r.width - thumb), track.height), Accent, 3);
            var sliderStyle = new GUIStyle { fixedHeight = r.height };
            var thumbStyle = new GUIStyle { fixedWidth = thumb, fixedHeight = thumb };
            var k = new Rect(r.x + t * (r.width - thumb), r.center.y - thumb * 0.5f, thumb, thumb);
            Fill(k, Text, 9);
            // Only change the value when the user moves the slider. Otherwise opening a tab would round values set by a script.
            bool changedBefore = GUI.changed;
            GUI.changed = false;
            float v = GUI.HorizontalSlider(r, value, min, max, sliderStyle, thumbStyle);
            bool changed = GUI.changed;
            GUI.changed = changedBefore || changed;
            GUI.enabled = prevEnabled;
            if (!changed)
                return value;
            if (step > 0f)
                v = Mathf.Round(v / step) * step;
            return Mathf.Clamp(v, min, max);
        }

        public void Badge(string text, Color color)
        {
            var content = new GUIContent(text);
            Vector2 size = BadgeText.CalcSize(content);
            Rect r = GUILayoutUtility.GetRect(size.x + Px(14), Px(20), GUILayout.Width(size.x + Px(14)), GUILayout.Height(Px(20)));
            r.y += Px(2);
            r.height -= Px(2);
            Fill(r, new Color(color.r, color.g, color.b, 0.18f), 9);
            Color prev = BadgeText.normal.textColor;
            BadgeText.normal.textColor = color;
            GUI.Label(r, content, BadgeText);
            BadgeText.normal.textColor = prev;
        }

        /// <summary>An empty value is shown as a dash.</summary>
        public void InfoRow(string key, string value, Color? valueColor = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(key, SmallDim, GUILayout.Width(Px(150)));
            Color prev = SmallWrap.normal.textColor;
            SmallWrap.normal.textColor = valueColor ?? Text; // read when the label is drawn, so this is safe
            GUILayout.Label(string.IsNullOrEmpty(value) ? "—" : value, SmallWrap);
            SmallWrap.normal.textColor = prev;
            GUILayout.EndHorizontal();
        }

        /// <summary>Wrapped text, may contain tags like &lt;b&gt;.</summary>
        public void NoteText(string text, Color? color = null)
        {
            Color prev = Note.normal.textColor;
            Note.normal.textColor = color ?? TextDim;
            GUILayout.Label(text, Note);
            Note.normal.textColor = prev;
        }

        /// <summary>Width at 1080p, 0 = fit the text.</summary>
        public bool Button(string text, float width = 0f)
        {
            var content = new GUIContent(text);
            Vector2 size = SegText.CalcSize(content);
            float w = width > 0f ? Px(width) : size.x + Px(24);
            Rect r = GUILayoutUtility.GetRect(w, Px(30), GUILayout.Width(w), GUILayout.Height(Px(30)));
            bool hover = GUI.enabled && r.Contains(Event.current.mousePosition);
            Fill(r, hover ? Line : CardHi, 8);
            GUI.Label(r, content, hover ? TabTextOn : SegText);
            return GUI.Button(r, GUIContent.none, GUIStyle.none);
        }

        /// <summary>
        /// Checkbox, name, short summary and an arrow. The checkbox and the rest of the row are clicked separately.
        /// canToggle = false locks only the checkbox.
        /// </summary>
        public void EffectRow(string name, string summary, bool on, bool canToggle, bool expanded, Color accent,
            out bool toggled, out bool expandToggled)
        {
            Rect r = GUILayoutUtility.GetRect(0, Px(38), GUILayout.ExpandWidth(true), GUILayout.Height(Px(38)));
            r.y += Px(2);
            r.height -= Px(2);
            bool hover = r.Contains(Event.current.mousePosition);
            Fill(r, expanded || hover ? CardHi : Card, 8);

            var box = new Rect(r.x + Px(10), r.center.y - Px(9), Px(18), Px(18));
            bool prevEnabled = GUI.enabled;
            GUI.enabled = prevEnabled && canToggle;
            Fill(box, on ? accent : Line, 5);
            if (on)
                Fill(new Rect(box.x + Px(5), box.y + Px(5), box.width - Px(10), box.height - Px(10)), Text, 2);
            toggled = GUI.Button(box, GUIContent.none, GUIStyle.none);
            GUI.enabled = prevEnabled;

            var arrow = new Rect(r.xMax - Px(28), r.y, Px(20), r.height);
            var label = new Rect(box.xMax + Px(10), r.y, arrow.x - box.xMax - Px(14), r.height);
            GUI.Label(label, name, on ? Label : LabelDim);
            GUI.Label(label, summary, SmallDimRight);
            GUI.Label(arrow, expanded ? "▼" : "►", SegText);
            var rest = new Rect(box.xMax + Px(4), r.y, r.xMax - box.xMax - Px(4), r.height);
            expandToggled = GUI.Button(rest, GUIContent.none, GUIStyle.none);
        }

        /// <summary>0xRRGGBB</summary>
        public static Color Hex(int rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);
    }
}
