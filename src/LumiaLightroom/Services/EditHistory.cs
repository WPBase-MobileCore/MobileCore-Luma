using System;
using System.Collections.Generic;
using LumiaLightroom.Models;
using Windows.UI;

namespace LumiaLightroom.Services
{
    /// <summary>
    /// 编辑快照：调色参数 + 裁剪 + LUT + 图层。不含位图本身。
    /// </summary>
    public sealed class EditSnapshot
    {
        public double Exposure, Contrast, Highlights, Shadows, Whites, Blacks;
        public double Temperature, Tint, Saturation, Vibrance, Hue;
        public double SplitHighlights, SplitShadows;
        public double Clarity, Sharpness, Grain, Fade;
        public int RotationSteps;
        public int BlurMode;
        public double BlurStrength, FocusRadius, FocusX, FocusY;
        public double Mosaic, Vignette;
        public double CropLeft, CropTop, CropRight, CropBottom;
        public double[] CurveMaster, CurveR, CurveG, CurveB;

        public string LutName;
        public double LutIntensity = 100;

        public List<LayerSnapshot> Layers = new List<LayerSnapshot>();
    }

    public sealed class LayerSnapshot
    {
        public string Text;
        public bool IsSticker;
        public double X, Y, Size;
        public byte A, R, G, B;
    }

    /// <summary>
    /// 有限深度撤销栈。Push 前应 Capture 当前态；Undo 还原上一态。
    /// 换片时 Clear。
    /// </summary>
    public sealed class EditHistory
    {
        public const int MaxDepth = 30;

        private readonly List<EditSnapshot> _stack = new List<EditSnapshot>();

        public int Count => _stack.Count;
        public bool CanUndo => _stack.Count > 0;

        public event EventHandler Changed;

        public void Clear()
        {
            if (_stack.Count == 0) return;
            _stack.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Push(EditSnapshot snapshot)
        {
            if (snapshot == null) return;
            _stack.Add(snapshot);
            while (_stack.Count > MaxDepth)
            {
                _stack.RemoveAt(0);
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public EditSnapshot Pop()
        {
            if (_stack.Count == 0) return null;
            int i = _stack.Count - 1;
            var s = _stack[i];
            _stack.RemoveAt(i);
            Changed?.Invoke(this, EventArgs.Empty);
            return s;
        }

        public static EditSnapshot Capture(PhotoSession session)
        {
            if (session == null) return null;
            var adj = session.Adjust;
            var snap = new EditSnapshot
            {
                Exposure = adj.Exposure,
                Contrast = adj.Contrast,
                Highlights = adj.Highlights,
                Shadows = adj.Shadows,
                Whites = adj.Whites,
                Blacks = adj.Blacks,
                Temperature = adj.Temperature,
                Tint = adj.Tint,
                Saturation = adj.Saturation,
                Vibrance = adj.Vibrance,
                Hue = adj.Hue,
                SplitHighlights = adj.SplitHighlights,
                SplitShadows = adj.SplitShadows,
                Clarity = adj.Clarity,
                Sharpness = adj.Sharpness,
                Grain = adj.Grain,
                Fade = adj.Fade,
                RotationSteps = adj.RotationSteps,
                BlurMode = adj.BlurMode,
                BlurStrength = adj.BlurStrength,
                FocusRadius = adj.FocusRadius,
                FocusX = adj.FocusX,
                FocusY = adj.FocusY,
                Mosaic = adj.Mosaic,
                Vignette = adj.Vignette,
                CropLeft = adj.CropLeft,
                CropTop = adj.CropTop,
                CropRight = adj.CropRight,
                CropBottom = adj.CropBottom,
                CurveMaster = CloneCurve(adj.CurveMaster),
                CurveR = CloneCurve(adj.CurveR),
                CurveG = CloneCurve(adj.CurveG),
                CurveB = CloneCurve(adj.CurveB),
                LutName = session.SelectedLut?.Name,
                LutIntensity = session.SelectedLut?.Intensity ?? 100,
            };

            foreach (var layer in session.Layers)
            {
                Color c = layer.Color;
                snap.Layers.Add(new LayerSnapshot
                {
                    Text = layer.Text,
                    IsSticker = layer.IsSticker,
                    X = layer.X,
                    Y = layer.Y,
                    Size = layer.Size,
                    A = c.A, R = c.R, G = c.G, B = c.B,
                });
            }
            return snap;
        }

        public static void Restore(PhotoSession session, EditSnapshot snap, IReadOnlyList<LutPreset> lutCatalog)
        {
            if (session == null || snap == null) return;
            var adj = session.Adjust;

            CopyCurve(snap.CurveMaster, adj.CurveMaster);
            CopyCurve(snap.CurveR, adj.CurveR);
            CopyCurve(snap.CurveG, adj.CurveG);
            CopyCurve(snap.CurveB, adj.CurveB);
            adj.NotifyCurveChanged();

            adj.Exposure = snap.Exposure;
            adj.Contrast = snap.Contrast;
            adj.Highlights = snap.Highlights;
            adj.Shadows = snap.Shadows;
            adj.Whites = snap.Whites;
            adj.Blacks = snap.Blacks;
            adj.Temperature = snap.Temperature;
            adj.Tint = snap.Tint;
            adj.Saturation = snap.Saturation;
            adj.Vibrance = snap.Vibrance;
            adj.Hue = snap.Hue;
            adj.SplitHighlights = snap.SplitHighlights;
            adj.SplitShadows = snap.SplitShadows;
            adj.Clarity = snap.Clarity;
            adj.Sharpness = snap.Sharpness;
            adj.Grain = snap.Grain;
            adj.Fade = snap.Fade;
            adj.RotationSteps = snap.RotationSteps;
            adj.BlurMode = snap.BlurMode;
            adj.BlurStrength = snap.BlurStrength;
            adj.FocusRadius = snap.FocusRadius;
            adj.FocusX = snap.FocusX;
            adj.FocusY = snap.FocusY;
            adj.Mosaic = snap.Mosaic;
            adj.Vignette = snap.Vignette;
            adj.CropLeft = snap.CropLeft;
            adj.CropTop = snap.CropTop;
            adj.CropRight = snap.CropRight;
            adj.CropBottom = snap.CropBottom;

            // LUT
            LutPreset match = null;
            if (!string.IsNullOrEmpty(snap.LutName) && lutCatalog != null)
            {
                foreach (var p in lutCatalog)
                {
                    if (p.Name == snap.LutName)
                    {
                        match = p;
                        break;
                    }
                }
            }
            if (match != null)
            {
                match.Intensity = snap.LutIntensity;
                session.SelectedLut = match.HasGrade ? match : null;
            }
            else
            {
                session.SelectedLut = null;
            }

            session.Layers.Clear();
            session.SelectedLayer = null;
            foreach (var ls in snap.Layers)
            {
                session.Layers.Add(new OverlayLayer
                {
                    Text = ls.Text,
                    IsSticker = ls.IsSticker,
                    X = ls.X,
                    Y = ls.Y,
                    Size = ls.Size,
                    Color = Color.FromArgb(ls.A, ls.R, ls.G, ls.B),
                });
            }

            session.InvalidatePreview();
        }

        private static double[] CloneCurve(double[] src)
        {
            if (src == null) return CurveMath.Identity();
            var d = new double[src.Length];
            Array.Copy(src, d, src.Length);
            return d;
        }

        private static void CopyCurve(double[] src, double[] dst)
        {
            if (src == null || dst == null) return;
            int n = Math.Min(src.Length, dst.Length);
            for (int i = 0; i < n; i++) dst[i] = src[i];
        }
    }
}
