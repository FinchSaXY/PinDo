using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DeskCard
{
    internal sealed class ColorSwatchButton : Button
    {
        private Color selectedColor;

        internal event EventHandler ColorChanged;

        internal ColorSwatchButton(Color initialColor, string automationName)
        {
            Content = "选颜色";
            MinWidth = 70;
            MinHeight = 32;
            Padding = new Thickness(9, 3, 9, 3);
            HorizontalContentAlignment = HorizontalAlignment.Center;
            VerticalContentAlignment = VerticalAlignment.Center;
            FontWeight = FontWeights.SemiBold;
            Cursor = Cursors.Hand;
            FocusVisualStyle = null;
            ToolTip = "点击选择颜色";
            AutomationProperties.SetName(this, automationName);
            AutomationProperties.SetHelpText(this, "打开颜色选择窗口");
            Template = MakeTemplate();
            SelectedColor = initialColor;
            Click += OpenPicker;
        }

        internal Color SelectedColor
        {
            get { return selectedColor; }
            set
            {
                selectedColor = Color.FromRgb(value.R, value.G, value.B);
                Background = TaskEditor.Brush(selectedColor);
                Foreground = TaskEditor.Brush(TaskAppearance.NameInk(selectedColor));
            }
        }

        private void OpenPicker(object sender, RoutedEventArgs args)
        {
            var picker = new ColorPickerDialog(Window.GetWindow(this), SelectedColor);
            if (picker.ShowDialog() == true && picker.Result != SelectedColor)
            {
                SelectedColor = picker.Result;
                EventHandler handler = ColorChanged;
                if (handler != null)
                    handler(this, EventArgs.Empty);
            }
        }

        private static ControlTemplate MakeTemplate()
        {
            var frame = new FrameworkElementFactory(typeof(Border), "Frame");
            frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            frame.SetValue(Border.BorderBrushProperty, TaskEditor.Brush(0xAACFCB));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(FrameworkElement.HorizontalAlignmentProperty,
                new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            content.SetValue(FrameworkElement.VerticalAlignmentProperty,
                new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            frame.AppendChild(content);
            var template = new ControlTemplate(typeof(ColorSwatchButton)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, TaskEditor.Brush(0x47686C), "Frame"));
            template.Triggers.Add(hover);
            var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, TaskEditor.Brush(0x21756F), "Frame"));
            focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(2), "Frame"));
            template.Triggers.Add(focused);
            return template;
        }
    }

    internal sealed class ColorPickerDialog : Window
    {
        private static readonly Brush Ink = TaskEditor.Brush(0x183C43);
        private static readonly Brush Muted = TaskEditor.Brush(0x47686C);
        private static readonly Brush Accent = TaskEditor.Brush(0x21756F);
        private static readonly Brush Surface = TaskEditor.Brush(0xFAFEFD);
        private static readonly Brush Hover = TaskEditor.Brush(0xE0F3F1);
        private static readonly Brush Outline = TaskEditor.Brush(0xAACFCB);

        private readonly ColorPlane plane;
        private readonly Grid planeColors;
        private readonly Ellipse markerOutline;
        private readonly Ellipse marker;
        private readonly Border choice;
        private double hue;
        private double saturation;
        private double brightness;

        internal Color Result { get; private set; }

        internal ColorPickerDialog(Window owner, Color initial)
        {
            Title = "选择颜色";
            Owner = owner;
            Topmost = owner != null && owner.Topmost;
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.Height;
            UseLayoutRounding = true;
            Width = 384;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            FontSize = 13;
            Foreground = Ink;

            ReadRgb(initial, out hue, out saturation, out brightness);
            var panel = new StackPanel { Margin = new Thickness(22, 19, 22, 20) };
            KeyboardNavigation.SetTabNavigation(panel, KeyboardNavigationMode.Cycle);
            Content = new Border
            {
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(22),
                Background = new LinearGradientBrush(Color.FromRgb(240, 251, 249), Color.FromRgb(223, 245, 244), 55),
                Child = panel
            };
            panel.Children.Add(new TextBlock { Text = Title, FontSize = 22, FontWeight = FontWeights.SemiBold });

            plane = new ColorPlane { Focusable = true, Cursor = Cursors.Cross, Height = 176, Background = Brushes.Transparent };
            AutomationProperties.SetName(plane, "颜色平面");
            AutomationProperties.SetHelpText(plane, "左右调整饱和度，上下调整明度");
            var planeFrame = new Border
            {
                Child = plane,
                CornerRadius = new CornerRadius(8),
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 13, 0, 0)
            };
            plane.GotKeyboardFocus += delegate { planeFrame.BorderBrush = Accent; };
            plane.LostKeyboardFocus += delegate { planeFrame.BorderBrush = Outline; };
            planeColors = new Grid
            {
                IsHitTestVisible = false,
                Background = TaskEditor.Brush(FromHsv(hue, 1, 1))
            };
            planeColors.Children.Add(new Rectangle
            {
                Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0)
            });
            planeColors.Children.Add(new Rectangle
            {
                Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90)
            });
            plane.Children.Add(planeColors);
            var indicators = new Canvas { IsHitTestVisible = false };
            markerOutline = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.Black, StrokeThickness = 4 };
            indicators.Children.Add(markerOutline);
            marker = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2 };
            indicators.Children.Add(marker);
            plane.Children.Add(indicators);
            plane.SizeChanged += delegate
            {
                planeColors.Clip = new RectangleGeometry(new Rect(0, 0, plane.ActualWidth, plane.ActualHeight), 7, 7);
                PositionMarker();
            };
            plane.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
            {
                plane.Focus();
                plane.CaptureMouse();
                SelectPoint(args.GetPosition(plane));
                args.Handled = true;
            };
            plane.MouseMove += delegate(object sender, MouseEventArgs args)
            {
                if (plane.IsMouseCaptured && args.LeftButton == MouseButtonState.Pressed)
                    SelectPoint(args.GetPosition(plane));
            };
            plane.MouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs args)
            {
                if (plane.IsMouseCaptured)
                {
                    SelectPoint(args.GetPosition(plane));
                    plane.ReleaseMouseCapture();
                    args.Handled = true;
                }
            };
            plane.PreviewKeyDown += SelectWithKeyboard;
            panel.Children.Add(planeFrame);

            panel.Children.Add(new TextBlock { Text = "色相", Foreground = Muted, Margin = new Thickness(0, 11, 0, 4) });
            var spectrum = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
            for (int index = 0; index <= 6; index++)
                spectrum.GradientStops.Add(new GradientStop(FromHsv(index * 60, 1, 1), index / 6.0));
            spectrum.Freeze();
            var hueSlider = new Slider
            {
                Minimum = 0,
                Maximum = 360,
                Value = hue,
                SmallChange = 1,
                LargeChange = 18,
                IsMoveToPointEnabled = true,
                Height = 25,
                Background = spectrum,
                Template = CreateHueTemplate()
            };
            AutomationProperties.SetName(hueSlider, "色相");
            hueSlider.ValueChanged += delegate
            {
                hue = hueSlider.Value;
                planeColors.Background = TaskEditor.Brush(FromHsv(hue, 1, 1));
                RefreshColor();
            };
            panel.Children.Add(hueSlider);

            var previews = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            previews.ColumnDefinitions.Add(new ColumnDefinition());
            previews.ColumnDefinitions.Add(new ColumnDefinition());
            var current = MakePreview("当前颜色", "当前");
            current.Margin = new Thickness(0, 0, 4, 0);
            SetPreview(current, initial);
            previews.Children.Add(current);
            choice = MakePreview("选中颜色预览", "选中");
            choice.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(choice, 1);
            previews.Children.Add(choice);
            panel.Children.Add(previews);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };
            var cancel = TaskEditor.CreateButton("取消", Surface, Ink, Hover);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 8, 0);
            buttons.Children.Add(cancel);
            var confirm = TaskEditor.CreateButton("确定", Accent, Brushes.White, TaskEditor.Brush(0x1C6762));
            confirm.IsDefault = true;
            confirm.Click += delegate { DialogResult = true; };
            buttons.Children.Add(confirm);
            panel.Children.Add(buttons);

            RefreshColor();
            Loaded += delegate { plane.Focus(); };
        }

        private static Border MakePreview(string automationName, string label)
        {
            var preview = new Border
            {
                Height = 38, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = Outline,
                Child = new TextBlock
                {
                    Text = label, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                    FontWeight = FontWeights.SemiBold
                }
            };
            AutomationProperties.SetName(preview, automationName);
            return preview;
        }

        private static ControlTemplate CreateHueTemplate()
        {
            return (ControlTemplate)XamlReader.Parse(@"
                <ControlTemplate TargetType='Slider'
                    xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
                  <Grid Background='Transparent'>
                    <Border Height='9' Margin='6,0' VerticalAlignment='Center' CornerRadius='4'
                            Background='{TemplateBinding Background}' IsHitTestVisible='False' />
                    <Track x:Name='PART_Track'>
                      <Track.DecreaseRepeatButton>
                        <RepeatButton Command='Slider.DecreaseLarge' Opacity='0' Focusable='False' />
                      </Track.DecreaseRepeatButton>
                      <Track.Thumb>
                        <Thumb Width='12' Height='21'>
                          <Thumb.Template>
                            <ControlTemplate TargetType='Thumb'>
                              <Border Background='#FAFEFD' BorderBrush='#183C43'
                                      BorderThickness='1' CornerRadius='5' />
                            </ControlTemplate>
                          </Thumb.Template>
                        </Thumb>
                      </Track.Thumb>
                      <Track.IncreaseRepeatButton>
                        <RepeatButton Command='Slider.IncreaseLarge' Opacity='0' Focusable='False' />
                      </Track.IncreaseRepeatButton>
                    </Track>
                  </Grid>
                </ControlTemplate>");
        }

        private static void SetPreview(Border preview, Color color)
        {
            preview.Background = TaskEditor.Brush(color);
            ((TextBlock)preview.Child).Foreground = TaskEditor.Brush(TaskAppearance.NameInk(color));
        }

        private void SelectPoint(Point position)
        {
            if (plane.ActualWidth <= 0 || plane.ActualHeight <= 0)
                return;
            saturation = Clamp(position.X / plane.ActualWidth);
            brightness = 1 - Clamp(position.Y / plane.ActualHeight);
            RefreshColor();
        }

        private void SelectWithKeyboard(object sender, KeyEventArgs args)
        {
            const double step = .025;
            switch (args.Key)
            {
                case Key.Left: saturation = Clamp(saturation - step); break;
                case Key.Right: saturation = Clamp(saturation + step); break;
                case Key.Up: brightness = Clamp(brightness + step); break;
                case Key.Down: brightness = Clamp(brightness - step); break;
                default: return;
            }
            RefreshColor();
            args.Handled = true;
        }

        private void RefreshColor()
        {
            Result = FromHsv(hue, saturation, brightness);
            SetPreview(choice, Result);
            PositionMarker();
        }

        private void PositionMarker()
        {
            double left = saturation * plane.ActualWidth - marker.Width / 2;
            double top = (1 - brightness) * plane.ActualHeight - marker.Height / 2;
            Canvas.SetLeft(markerOutline, left);
            Canvas.SetTop(markerOutline, top);
            Canvas.SetLeft(marker, left);
            Canvas.SetTop(marker, top);
        }

        private static double Clamp(double value)
        {
            return Math.Max(0, Math.Min(1, value));
        }

        private static void ReadRgb(Color color, out double hue, out double saturation, out double brightness)
        {
            double red = color.R / 255.0;
            double green = color.G / 255.0;
            double blue = color.B / 255.0;
            brightness = Math.Max(red, Math.Max(green, blue));
            double range = brightness - Math.Min(red, Math.Min(green, blue));
            saturation = brightness == 0 ? 0 : range / brightness;
            hue = 0;
            if (range > 0)
            {
                if (brightness == red)
                    hue = 60 * ((green - blue) / range);
                else if (brightness == green)
                    hue = 60 * ((blue - red) / range + 2);
                else
                    hue = 60 * ((red - green) / range + 4);
                if (hue < 0)
                    hue += 360;
            }
        }

        private static Color FromHsv(double hue, double saturation, double brightness)
        {
            double chroma = saturation * brightness;
            double sector = hue / 60;
            double side = chroma * (1 - Math.Abs(sector % 2 - 1));
            double floor = brightness - chroma;
            switch ((int)sector % 6)
            {
                case 0: return Rgb(chroma + floor, side + floor, floor);
                case 1: return Rgb(side + floor, chroma + floor, floor);
                case 2: return Rgb(floor, chroma + floor, side + floor);
                case 3: return Rgb(floor, side + floor, chroma + floor);
                case 4: return Rgb(side + floor, floor, chroma + floor);
                default: return Rgb(chroma + floor, floor, side + floor);
            }
        }

        private static Color Rgb(double red, double green, double blue)
        {
            return Color.FromRgb((byte)Math.Round(Clamp(red) * 255), (byte)Math.Round(Clamp(green) * 255),
                (byte)Math.Round(Clamp(blue) * 255));
        }

        private sealed class ColorPlane : Grid
        {
            protected override AutomationPeer OnCreateAutomationPeer()
            {
                return new FrameworkElementAutomationPeer(this);
            }
        }
    }
}
