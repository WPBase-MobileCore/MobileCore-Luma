using System;
using System.Collections.Generic;
using LumiaLightroom.Data;
using LumiaLightroom.Services;
using Microsoft.Graphics.Canvas;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 导出页：先选保存路径，再按所选格式/质量/尺寸用与预览相同的效果链
    /// 全分辨率渲染（调整 + LUT + 虚化 + 图层）后写出文件。
    /// </summary>
    public sealed partial class ExportPage : UserControl
    {
        public static ExportPage Current { get; private set; }

        private bool _exporting;
        private bool _sizesReady;
        private bool _pendingPhoneExport;
        private CanvasBitmapFileFormat _pendingPhoneFormat;

        public ExportPage()
        {
            try
            {
                InitializeComponent();
                ThemeManager.ApplyVisuals(this);
                Current = this;
                Loaded += OnLoaded;
            }
            catch (Exception ex)
            {
                App.LogCrash("ExportPage.ctor", ex);
                throw;
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            try
            {
                EnsureSizes();
                UpdateQualityText();
            }
            catch (Exception ex)
            {
                App.LogCrash("ExportPage.Loaded", ex);
                if (StatusText != null)
                {
                    StatusText.Text = "导出页初始化失败：" + ex.Message;
                }
            }
        }

        private void EnsureSizes()
        {
            if (_sizesReady || SizeCombo == null) return;
            SizeCombo.Items.Clear();
            IReadOnlyList<string> sizes = PresetData.ExportSizes;
            if (sizes != null)
            {
                foreach (string s in sizes)
                {
                    SizeCombo.Items.Add(s);
                }
            }
            if (SizeCombo.Items.Count > 0)
            {
                SizeCombo.SelectedIndex = 0;
            }
            _sizesReady = true;
        }

        private void OnQualityChanged(object sender, LumiaLightroom.Controls.TouchSlider.ValueChangedEventArgs e)
        {
            UpdateQualityText();
        }

        private void UpdateQualityText()
        {
            if (QualityValueText == null || QualitySlider == null) return;
            QualityValueText.Text = ((int)Math.Round(QualitySlider.Value)).ToString();
        }

        private async void OnExportClick(object sender, RoutedEventArgs e)
        {
            if (_exporting) return;
            _exporting = true;
            if (ExportButton != null) ExportButton.IsEnabled = false;

            try
            {
                EnsureSizes();

                var session = PhotoSession.Current;
                CanvasBitmap src = await session.GetSourceBitmapAsync();
                if (src == null)
                {
                    SetStatus("没有可导出的图片");
                    return;
                }

                // 1) 先选路径：取消则不渲染，避免大图白算
                string baseName = session.Photo != null && !string.IsNullOrEmpty(session.Photo.Title)
                    ? session.Photo.Title
                    : "export";

                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                    SuggestedFileName = baseName + "_MobileCoreLuma",
                };

                CanvasBitmapFileFormat format;
                if (FormatPng != null && FormatPng.IsChecked == true)
                {
                    picker.FileTypeChoices.Add("PNG 图片", new List<string> { ".png" });
                    format = CanvasBitmapFileFormat.Png;
                }
                else if (FormatTiff != null && FormatTiff.IsChecked == true)
                {
                    picker.FileTypeChoices.Add("TIFF 图片", new List<string> { ".tiff" });
                    format = CanvasBitmapFileFormat.Tiff;
                }
                else
                {
                    picker.FileTypeChoices.Add("JPEG 图片", new List<string> { ".jpg" });
                    format = CanvasBitmapFileFormat.Jpeg;
                }

                #if WINDOWS_PHONE_APP
                _pendingPhoneFormat = format;
                _pendingPhoneExport = true;
                picker.PickSaveFileAndContinue();
                return;
                #else
                StorageFile file = await picker.PickSaveFileAsync();
                if (file == null)
                {
                    SetStatus("已取消");
                    return;
                }

                await ExportToFileAsync(file, format);
                #endif
            }
            catch (Exception ex)
            {
                App.LogCrash("ExportClick", ex);
                System.Diagnostics.Debug.WriteLine("Export failed: " + ex);
                SetStatus("导出失败：" + ex.Message);
            }
            finally
            {
                _exporting = false;
                if (ExportButton != null) ExportButton.IsEnabled = true;
            }
        }

        public static async void ContinueFileSave(FileSavePickerContinuationEventArgs args)
        {
            ExportPage page = Current;
            if (page == null || args == null || !page._pendingPhoneExport) return;

            page._pendingPhoneExport = false;
            if (args.File == null)
            {
                page.SetStatus("已取消");
                return;
            }

            page._exporting = true;
            if (page.ExportButton != null) page.ExportButton.IsEnabled = false;
            try
            {
                await page.ExportToFileAsync(args.File, page._pendingPhoneFormat);
            }
            catch (Exception ex)
            {
                App.LogCrash("ExportContinuation", ex);
                page.SetStatus("导出失败：" + ex.Message);
            }
            finally
            {
                page._exporting = false;
                if (page.ExportButton != null) page.ExportButton.IsEnabled = true;
            }
        }

        private async System.Threading.Tasks.Task ExportToFileAsync(StorageFile file, CanvasBitmapFileFormat format)
        {
                var session = PhotoSession.Current;
                CanvasBitmap src = await session.GetSourceBitmapAsync();
                if (src == null)
                {
                    SetStatus("没有可导出的图片");
                    return;
                }

                SetStatus("正在渲染…");

                var adj = session.Adjust;
                var oriented = ImageProcessingService.GetOrientedSize(src, adj);
                double w = oriented.Width;
                double h = oriented.Height;
                if (w < 1) w = 1;
                if (h < 1) h = 1;

                double longEdge = Math.Max(w, h);
                double targetLong = longEdge;
                int sizeIndex = SizeCombo != null ? SizeCombo.SelectedIndex : 0;
                switch (sizeIndex)
                {
                    case 1: targetLong = 4096; break;
                    case 2: targetLong = 2048; break;
                    case 3: targetLong = 1024; break;
                    case 4: targetLong = 720; break;
                }

                double scale = Math.Min(1.0, targetLong / longEdge);
                int outW = Math.Max(1, (int)Math.Round(w * scale));
                int outH = Math.Max(1, (int)Math.Round(h * scale));

                // 手机内存紧张时避免超大原尺寸导出 OOM
                const int maxPixels = 12 * 1000 * 1000; // ~12MP
                long pixels = (long)outW * outH;
                if (pixels > maxPixels)
                {
                    double shrink = Math.Sqrt((double)maxPixels / pixels);
                    outW = Math.Max(1, (int)Math.Round(outW * shrink));
                    outH = Math.Max(1, (int)Math.Round(outH * shrink));
                }

                var device = CanvasDevice.GetSharedDevice();
                using (var rt = new CanvasRenderTarget(device, outW, outH, 96))
                {
                    using (var ds = rt.CreateDrawingSession())
                    {
                        ds.Clear(Colors.Black);
                        // 导出用完整效果链；DrawImage 缩放，避免额外 Transform2D
                        ICanvasImage graph = ImageProcessingService.BuildGraph(
                            device, src, adj, session.SelectedLut, session.AutoFocusMask, previewFast: false);

                        var dest = new Windows.Foundation.Rect(0, 0, outW, outH);
                        var srcRect = new Windows.Foundation.Rect(0, 0, w, h);
                        ds.DrawImage(graph, dest, srcRect, 1f, CanvasImageInterpolation.Linear);
                        ImageProcessingService.DrawLayers(device, ds, session.Layers, 0, 0, outW, outH);
                    }

                    SetStatus("正在写入…");
                    using (IRandomAccessStream stream = await file.OpenAsync(FileAccessMode.ReadWrite))
                    {
                        stream.Size = 0;
                        if (format == CanvasBitmapFileFormat.Jpeg)
                        {
                            double q = QualitySlider != null ? QualitySlider.Value : 92;
                            float quality = (float)(q / 100.0);
                            if (quality < 0.01f) quality = 0.01f;
                            if (quality > 1f) quality = 1f;
                            await rt.SaveAsync(stream, format, quality);
                        }
                        else
                        {
                            await rt.SaveAsync(stream, format);
                        }
                    }

                    try
                    {
                        StorageFile workCopy = await WorksLibrary.Current.AddFromExportAsync(file);
                        SetStatus(workCopy != null
                            ? "已导出 " + outW + "×" + outH + " → 已加入作品"
                            : "已导出 " + outW + "×" + outH + "，但未能加入作品");
                    }
                    catch (Exception addEx)
                    {
                        App.LogCrash("Export.AddWorks", addEx);
                        SetStatus("已导出 " + outW + "×" + outH + " → " + file.Name);
                    }
                }
        }

        private void SetStatus(string text)
        {
            if (StatusText != null) StatusText.Text = text ?? "";
        }
    }
}
