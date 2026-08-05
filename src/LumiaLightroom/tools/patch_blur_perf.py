# -*- coding: utf-8 -*-
from pathlib import Path
import re

p = Path("src/LumiaLightroom/Views/PreviewControl.xaml.cs")
t = p.read_text(encoding="utf-8")

# constants
t = t.replace("private const int InvalidateDebounceMs = 66;", "private const int InvalidateDebounceMs = 80;")
t = t.replace("private const int InvalidateDebounceMs = 33;", "private const int InvalidateDebounceMs = 80;")
t = t.replace("private const float PreviewMaxEdge = 960f;", "private const float PreviewMaxEdge = 720f;")
t = t.replace("private const float PreviewMaxEdge = 720f;", "private const float PreviewMaxEdge = 720f;")

if "_settleTimer" not in t:
    t = t.replace(
        "private DispatcherTimer _invalidateTimer;",
        "private DispatcherTimer _invalidateTimer;\n        private DispatcherTimer _settleTimer;\n        private bool _previewFast = true;",
    )

# OnAdjustChanged
t2, n = re.subn(
    r"private void OnAdjustChanged\(object sender, System\.ComponentModel\.PropertyChangedEventArgs e\)\s*\{[\s\S]*?\n        \}\n",
    """private void OnAdjustChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            // 拖动中走轻量预览；松手后再出高质量虚化
            _previewFast = true;
            string name = e != null ? e.PropertyName : null;
            if (name == "BlurMode" || name == "BlurStrength")
            {
                RebuildPreviewProxy();
            }
            ScheduleInvalidate(immediate: false);
            ScheduleSettle();
        }
""",
    t,
    count=1,
)
print("OnAdjustChanged", n)
t = t2

# adaptive proxy size in RebuildPreviewProxy
old = """            float longEdge = Math.Max(sw, sh);
            if (longEdge <= PreviewMaxEdge || longEdge < 1f)
            {
                return; // 直接用原图
            }

            float scale = PreviewMaxEdge / longEdge;
"""
new = """            float longEdge = Math.Max(sw, sh);
            // 虚化开启时进一步缩小代理图，高斯模糊成本近似随像素线性涨
            float maxEdge = PreviewMaxEdge;
            if (Session.Adjust != null && Session.Adjust.BlurMode != 0 && Session.Adjust.BlurStrength > 0)
            {
                maxEdge = 480f;
            }
            if (longEdge <= maxEdge || longEdge < 1f)
            {
                return; // 直接用原图
            }

            float scale = maxEdge / longEdge;
"""
if old in t:
    t = t.replace(old, new, 1)
    print("proxy adaptive OK")
else:
    print("proxy adaptive MISSING")

# ScheduleSettle after StopInvalidateTimer
if "ScheduleSettle" not in t:
    needle = """        private void StopInvalidateTimer()
        {
            if (_invalidateTimer == null) return;
            _invalidateTimer.Stop();
        }
"""
    insert = """        private void StopInvalidateTimer()
        {
            if (_invalidateTimer == null) return;
            _invalidateTimer.Stop();
        }

        /// <summary>滑块停手后切换到完整虚化路径。</summary>
        private void ScheduleSettle()
        {
            if (_settleTimer == null)
            {
                _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                _settleTimer.Tick += (s, e) =>
                {
                    _settleTimer.Stop();
                    if (_previewFast)
                    {
                        _previewFast = false;
                        PreviewCanvas.Invalidate();
                    }
                };
            }
            _settleTimer.Stop();
            _settleTimer.Start();
        }
"""
    if needle not in t:
        raise SystemExit("StopInvalidateTimer not found")
    t = t.replace(needle, insert, 1)
    print("ScheduleSettle OK")

# BuildGraph call with previewFast
count = 0
for a, b in [
    (
        "ImageProcessingService.BuildGraph(sender, renderSource, adj, Session.SelectedLut, Session.AutoFocusMask);",
        "ImageProcessingService.BuildGraph(sender, renderSource, adj, Session.SelectedLut, Session.AutoFocusMask, _previewFast);",
    ),
    (
        "ImageProcessingService.BuildGraph(sender, _source, adj, Session.SelectedLut, Session.AutoFocusMask);",
        "ImageProcessingService.BuildGraph(sender, _source, adj, Session.SelectedLut, Session.AutoFocusMask, _previewFast);",
    ),
]:
    if a in t:
        t = t.replace(a, b)
        count += 1
print("BuildGraph replacements", count)

# unload settle stop
t = t.replace(
    "StopInvalidateTimer();\n            // 不 Dispose _source：所有权在 PhotoSession",
    "StopInvalidateTimer();\n            if (_settleTimer != null) _settleTimer.Stop();\n            // 不 Dispose _source：所有权在 PhotoSession",
)

p.write_text(t, encoding="utf-8")
print("written")
print("_previewFast", "_previewFast" in t)
print("ScheduleSettle", "ScheduleSettle" in t)
print("call", "AutoFocusMask, _previewFast" in t)

mp = Path("src/LumiaLightroom/Package.appxmanifest")
mt = mp.read_text(encoding="utf-8")
mt = mt.replace('Version="0.3.7.0"', 'Version="0.3.8.0"')
mt = mt.replace('Version="0.3.6.0"', 'Version="0.3.8.0"')
mp.write_text(mt, encoding="utf-8")
print("manifest", '0.3.8.0' in mt)
