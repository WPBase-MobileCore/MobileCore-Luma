# -*- coding: utf-8 -*-
from pathlib import Path

path = Path("src/LumiaLightroom/Views/PreviewControl.xaml.cs")
t = path.read_text(encoding="utf-8")

def must_replace(old, new, label):
    global t
    if old not in t:
        raise SystemExit("NOT FOUND: " + label)
    t = t.replace(old, new, 1)
    print("OK", label)

must_replace(
"""            StopInvalidateTimer();
            // 不 Dispose _source：所有权在 PhotoSession
            _source = null;
        }
""",
"""            StopInvalidateTimer();
            // 不 Dispose _source：所有权在 PhotoSession
            _source = null;
            DisposePreviewProxy();
        }
""",
"unload dispose proxy")

must_replace(
"""        private void OnAdjustChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // 曲线拖动期间会连续触发；若用 debounce，计时器会被不断重置导致松手前永不刷新。
            // 曲线与几何类变更立即重绘；普通滑块仍 debounce 以减负。
            string name = e != null ? e.PropertyName : null;
            bool immediate =
                name == "Curves" ||
                name == "RotationSteps" ||
                name == "CropLeft" || name == "CropTop" ||
                name == "CropRight" || name == "CropBottom" ||
                name == "FocusX" || name == "FocusY";
            ScheduleInvalidate(immediate: immediate);
        }
""",
"""        private void OnAdjustChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // 全部节流：手机上每帧立即 BuildGraph 会卡死 UI。
            ScheduleInvalidate(immediate: false);
        }
""",
"adjust debounce all")

must_replace(
"""            _source = null;
            UpdateSourceDisplay();
            ScheduleInvalidate(immediate: true);
            await LoadSourceAsync();
            ScheduleInvalidate(immediate: true);
        }
""",
"""            _source = null;
            DisposePreviewProxy();
            UpdateSourceDisplay();
            ScheduleInvalidate(immediate: true);
            await LoadSourceAsync();
            ScheduleInvalidate(immediate: true);
        }
""",
"source change dispose proxy")

must_replace(
"""        private async Task LoadSourceAsync()
        {
            int gen = Interlocked.Increment(ref _loadGeneration);
            CanvasBitmap bitmap = await Session.GetSourceBitmapAsync();
            // 若期间又发生换图/卸载，丢弃过期结果
            if (gen != _loadGeneration) return;
            _source = bitmap;
        }
""",
"""        private async Task LoadSourceAsync()
        {
            int gen = Interlocked.Increment(ref _loadGeneration);
            CanvasBitmap bitmap = await Session.GetSourceBitmapAsync();
            // 若期间又发生换图/卸载，丢弃过期结果
            if (gen != _loadGeneration) return;
            _source = bitmap;
            RebuildPreviewProxy();
        }

        /// <summary>渲染用图：优先降采样代理，降低滑块拖动时效果链成本。</summary>
        private CanvasBitmap GetRenderSource()
        {
            return _previewProxy ?? _source;
        }

        private void RebuildPreviewProxy()
        {
            DisposePreviewProxy();
            if (_source == null) return;

            float sw = (float)_source.Size.Width;
            float sh = (float)_source.Size.Height;
            float longEdge = Math.Max(sw, sh);
            if (longEdge <= PreviewMaxEdge || longEdge < 1f)
            {
                return; // 直接用原图
            }

            float scale = PreviewMaxEdge / longEdge;
            float outW = Math.Max(1f, (float)Math.Round(sw * scale));
            float outH = Math.Max(1f, (float)Math.Round(sh * scale));

            try
            {
                var device = CanvasDevice.GetSharedDevice();
                var rt = new CanvasRenderTarget(device, outW, outH, 96);
                using (var ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Colors.Transparent);
                    var dest = new Windows.Foundation.Rect(0, 0, outW, outH);
                    var src = new Windows.Foundation.Rect(0, 0, sw, sh);
                    ds.DrawImage(_source, dest, src, 1f, CanvasImageInterpolation.Linear);
                }
                _previewProxy = rt;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("RebuildPreviewProxy failed: " + ex.Message);
                DisposePreviewProxy();
            }
        }

        private void DisposePreviewProxy()
        {
            if (_previewProxy == null) return;
            try { _previewProxy.Dispose(); } catch { }
            _previewProxy = null;
        }
""",
"load + proxy helpers")

must_replace(
"""        private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            _layerHits.Clear();
            if (_source == null) return;
            double w = sender.ActualWidth;
            double h = sender.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var adj = Session.Adjust;
            var oriented = ImageProcessingService.GetOrientedSize(_source, adj);
            double srcW = oriented.Width;
            double srcH = oriented.Height;
            double scale = Math.Min(w / srcW, h / srcH);
            _drawW = srcW * scale;
            _drawH = srcH * scale;
            _dx = (w - _drawW) / 2;
            _dy = (h - _drawH) / 2;

            ICanvasImage graph = _showOriginal
                ? ImageProcessingService.BuildOriented(_source, adj)
                : ImageProcessingService.BuildGraph(sender, _source, adj, Session.SelectedLut, Session.AutoFocusMask);

            var scaled = new Transform2DEffect
            {
                Source = graph,
                TransformMatrix = Matrix3x2.CreateScale((float)scale),
            };
            args.DrawingSession.DrawImage(scaled, new Vector2((float)_dx, (float)_dy));

            if (!_showOriginal)
            {
                DrawLayers(sender, args.DrawingSession);
                DrawFocusIndicator(args.DrawingSession, adj);
            }

            if (DragTarget == PreviewDragTarget.Crop)
            {
                DrawCropOverlay(args.DrawingSession);
            }
        }
""",
"""        private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
        {
            _layerHits.Clear();
            CanvasBitmap renderSource = GetRenderSource();
            if (renderSource == null) return;
            double w = sender.ActualWidth;
            double h = sender.ActualHeight;
            if (w <= 0 || h <= 0) return;

            var adj = Session.Adjust;
            var oriented = ImageProcessingService.GetOrientedSize(renderSource, adj);
            double srcW = oriented.Width;
            double srcH = oriented.Height;
            if (srcW < 1 || srcH < 1) return;
            double scale = Math.Min(w / srcW, h / srcH);
            _drawW = srcW * scale;
            _drawH = srcH * scale;
            _dx = (w - _drawW) / 2;
            _dy = (h - _drawH) / 2;

            // 预览：效果链跑在降采样图上；导出仍用全分辨率源
            ICanvasImage graph = _showOriginal
                ? ImageProcessingService.BuildOriented(renderSource, adj)
                : ImageProcessingService.BuildGraph(sender, renderSource, adj, Session.SelectedLut, Session.AutoFocusMask);

            var dest = new Windows.Foundation.Rect(_dx, _dy, _drawW, _drawH);
            var srcRect = new Windows.Foundation.Rect(0, 0, srcW, srcH);
            args.DrawingSession.DrawImage(graph, dest, srcRect, 1f, CanvasImageInterpolation.Linear);

            if (!_showOriginal)
            {
                DrawLayers(sender, args.DrawingSession);
                DrawFocusIndicator(args.DrawingSession, adj);
            }

            if (DragTarget == PreviewDragTarget.Crop)
            {
                DrawCropOverlay(args.DrawingSession);
            }
        }
""",
"OnDraw proxy + rect draw")

path.write_text(t, encoding="utf-8")
print("DONE")
print("RebuildPreviewProxy", "RebuildPreviewProxy" in t)
print("GetRenderSource", "GetRenderSource" in t)
