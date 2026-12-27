using System;
using System.Threading.Tasks;
using LumiaLightroom.Data;
using LumiaLightroom.Models;
using LumiaLightroom.Services;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Popups;

namespace LumiaLightroom.Views
{
    /// <summary>
    /// 图层页：添加/删除文字与 emoji 贴纸图层，调整选中图层的大小与颜色；
    /// 位置在预览图上直接拖动。
    /// </summary>
    public sealed partial class LayersPage : UserControl
    {
        private static readonly Color[] LayerColors =
        {
            Colors.White,
            Colors.Black,
            Color.FromArgb(255, 0x1B, 0xA1, 0xE2),
            Color.FromArgb(255, 0xE5, 0x14, 0x00),
            Color.FromArgb(255, 0xFF, 0xC4, 0x0D),
            Color.FromArgb(255, 0x60, 0xA9, 0x17),
        };

        private static PhotoSession Session => PhotoSession.Current;

        private bool _updatingUi;
        private bool _subscribed;
        private OverlayLayer _sizeHistoryLayer;
        private long _sizeHistoryGeneration;
        private bool _sizeHistoryPushed;

        public LayersPage()
        {
            InitializeComponent();
            ThemeManager.ApplyVisuals(this);
            BuildStickerFlyout();
            BuildColorRow();
            SizeSlider.TrackEditHistory = false;
            SizeSlider.PointerPressed += OnSizePointerPressed;
            SizeSlider.PointerReleased += OnSizePointerEnded;
            SizeSlider.PointerCanceled += OnSizePointerEnded;
            SizeSlider.PointerCaptureLost += OnSizePointerEnded;
            SizeSlider.KeyDown += OnSizeKeyDown;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (!_subscribed)
            {
                Session.LayerSelectionChanged += OnLayerSelectionChanged;
                Session.PreviewInvalidated += OnSessionPreviewInvalidated;
                Session.SourceChanged += OnSessionSourceChanged;
                _subscribed = true;
            }
            RefreshSelectedUi();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_subscribed)
            {
                Session.LayerSelectionChanged -= OnLayerSelectionChanged;
                Session.PreviewInvalidated -= OnSessionPreviewInvalidated;
                Session.SourceChanged -= OnSessionSourceChanged;
                _subscribed = false;
            }
            ResetSizeHistory();
        }

        private void OnLayerSelectionChanged(object sender, EventArgs e) => RefreshSelectedUi();
        private void OnSessionPreviewInvalidated(object sender, EventArgs e) => RefreshSelectedUi();
        private void OnSessionSourceChanged(object sender, EventArgs e) => RefreshSelectedUi();

        private void BuildStickerFlyout()
        {
            var flyout = new MenuFlyout();
            foreach (string emoji in PresetData.Stickers)
            {
                var item = new MenuFlyoutItem { Text = emoji, FontSize = 22 };
                item.Click += (s, e) => AddLayer(emoji, isSticker: true);
                flyout.Items.Add(item);
            }
            StickerButton.Flyout = flyout;
        }

        private void BuildColorRow()
        {
            foreach (Color c in LayerColors)
            {
                var swatch = new Border
                {
                    Width = 28,
                    Height = 28,
                    Margin = new Thickness(0, 0, 8, 0),
                    Background = new SolidColorBrush(c),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x55, 0x55, 0x55)),
                    BorderThickness = new Thickness(1),
                };
                Color captured = c;
                swatch.Tapped += (s, e) =>
                {
                    OverlayLayer layer = Session.SelectedLayer;
                    if (layer == null || (layer.Color.A == captured.A &&
                        layer.Color.R == captured.R && layer.Color.G == captured.G &&
                        layer.Color.B == captured.B))
                    {
                        return;
                    }
                    ResetSizeHistory();
                    Session.PushHistory();
                    layer.Color = captured;
                    Session.InvalidatePreview();
                };
                ColorRow.Children.Add(swatch);
            }
        }

        private async void OnAddTextClick(object sender, RoutedEventArgs e)
        {
            string text = await ShowTextInputAsync();
            if (!string.IsNullOrWhiteSpace(text))
            {
                AddLayer(text.Trim(), isSticker: false);
            }
        }

        /// <summary>
        /// WP8.1 没有 Windows 10 的 ContentDialog，这里用 Popup 保留文字输入能力。
        /// </summary>
        private async Task<string> ShowTextInputAsync()
        {
            var input = new TextBox
            {
                MaxLength = 60,
                AcceptsReturn = false,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(0, 10, 0, 12),
            };

            var cancel = new Button
            {
                Content = "取消",
                MinWidth = 80,
                Margin = new Thickness(0, 0, 8, 0),
            };
            var add = new Button
            {
                Content = "添加",
                MinWidth = 80,
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            buttons.Children.Add(cancel);
            buttons.Children.Add(add);

            var content = new StackPanel { Width = 300 };
            content.Children.Add(new TextBlock
            {
                Text = "添加文字",
                FontSize = 20,
                Foreground = Application.Current.Resources["TextPrimaryBrush"] as Brush,
            });
            content.Children.Add(input);
            content.Children.Add(buttons);

            var card = new Border
            {
                Background = Application.Current.Resources["SurfaceBrush"] as Brush,
                Padding = new Thickness(16),
                Child = content,
            };
            var popup = new Popup
            {
                Child = card,
                IsLightDismissEnabled = false,
            };

            var result = new TaskCompletionSource<string>();
            cancel.Click += (s, e) =>
            {
                popup.IsOpen = false;
                result.TrySetResult(null);
            };
            add.Click += (s, e) =>
            {
                popup.IsOpen = false;
                result.TrySetResult(input.Text);
            };

            Windows.Foundation.Rect bounds = Window.Current.Bounds;
            popup.HorizontalOffset = Math.Max(0, (bounds.Width - 332) / 2);
            popup.VerticalOffset = Math.Max(0, (bounds.Height - 150) / 2);
            popup.IsOpen = true;
            input.Focus(FocusState.Programmatic);
            return await result.Task;
        }

        private void AddLayer(string text, bool isSticker)
        {
            Session.PushHistory();
            var layer = new OverlayLayer
            {
                Text = text,
                IsSticker = isSticker,
                Size = isSticker ? 0.14 : 0.09,
            };
            Session.Layers.Add(layer);
            Session.SelectedLayer = layer;
            RefreshSelectedUi();
            Session.InvalidatePreview();
        }

        private void OnDeleteLayerClick(object sender, RoutedEventArgs e)
        {
            OverlayLayer layer = Session.SelectedLayer;
            if (layer != null)
            {
                Session.PushHistory();
                Session.Layers.Remove(layer);
                Session.SelectedLayer = null;
                RefreshSelectedUi();
                Session.InvalidatePreview();
            }
        }

        private void OnSizeChanged(object sender, LumiaLightroom.Controls.TouchSlider.ValueChangedEventArgs e)
        {
            if (_updatingUi) return;
            OverlayLayer layer = Session.SelectedLayer;
            if (layer == null || Math.Abs(e.NewValue / 100.0 - layer.Size) < 0.0001) return;

            if (_sizeHistoryGeneration != Session.EditGeneration ||
                !ReferenceEquals(_sizeHistoryLayer, layer))
            {
                ResetSizeHistory();
            }
            if (!_sizeHistoryPushed)
            {
                _sizeHistoryLayer = layer;
                _sizeHistoryGeneration = Session.EditGeneration;
                _sizeHistoryPushed = true;
                Session.PushHistory();
            }

            layer.Size = e.NewValue / 100.0;
            Session.InvalidatePreview();
        }

        private void OnSizePointerPressed(object sender, PointerRoutedEventArgs e)
        {
            ResetSizeHistory();
        }

        private void OnSizePointerEnded(object sender, PointerRoutedEventArgs e)
        {
            ResetSizeHistory();
        }

        private void OnSizeKeyDown(object sender, KeyRoutedEventArgs e)
        {
            // TouchSlider has already applied this key step when this handler runs.
            ResetSizeHistory();
        }

        private void ResetSizeHistory()
        {
            _sizeHistoryLayer = null;
            _sizeHistoryPushed = false;
        }

        private void RefreshSelectedUi()
        {
            OverlayLayer layer = Session.SelectedLayer;
            if (_sizeHistoryGeneration != Session.EditGeneration ||
                !ReferenceEquals(_sizeHistoryLayer, layer))
            {
                ResetSizeHistory();
            }

            _updatingUi = true;
            try
            {
                if (layer != null)
                {
                    SelectedLayerText.Text = (layer.IsSticker ? "贴纸：" : "文字：") + layer.Text;
                    SizeSlider.Value = Math.Round(layer.Size * 100);
                }
                else
                {
                    SelectedLayerText.Text = "（未选中图层）";
                }
            }
            finally
            {
                _updatingUi = false;
            }
        }
    }
}
