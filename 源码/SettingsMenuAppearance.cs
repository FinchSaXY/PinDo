using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private static readonly ControlTemplate SettingsMenuTemplate = CreateSettingsMenuTemplate();
        private static readonly ControlTemplate SettingsActionTemplate = CreateSettingsActionTemplate();

        private static void StyleSettingsMenu(ContextMenu menu)
        {
            menu.Template = SettingsMenuTemplate;
            menu.MinWidth = 130;
            menu.VerticalOffset = 4;
            menu.UseLayoutRounding = true;
            menu.Background = TaskEditor.Brush(0xF0FBF9);
            menu.BorderBrush = TaskEditor.Brush(0xAACFCB);
            menu.BorderThickness = new Thickness(1);
            menu.Padding = new Thickness(5);

            foreach (object entry in menu.Items)
            {
                var item = entry as MenuItem;
                if (item == null || item.HasItems || item.IsCheckable || item.Icon != null)
                    continue;

                item.Template = SettingsActionTemplate;
                item.MinHeight = 32;
                item.Padding = new Thickness(10, 4, 10, 4);
                item.Margin = new Thickness(0, 1, 0, 1);
                item.Background = Brushes.Transparent;
                item.Foreground = TaskEditor.Brush(0x183C43);
                item.FocusVisualStyle = null;
            }
        }

        private static ControlTemplate CreateSettingsMenuTemplate()
        {
            var panel = new FrameworkElementFactory(typeof(Border));
            panel.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            panel.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            panel.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            panel.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            panel.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var items = new FrameworkElementFactory(typeof(ItemsPresenter));
            items.SetValue(KeyboardNavigation.DirectionalNavigationProperty, KeyboardNavigationMode.Cycle);
            panel.AppendChild(items);
            return new ControlTemplate(typeof(ContextMenu)) { VisualTree = panel };
        }

        private static ControlTemplate CreateSettingsActionTemplate()
        {
            var chrome = new FrameworkElementFactory(typeof(Border), "Chrome");
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            chrome.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            chrome.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            chrome.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var header = new FrameworkElementFactory(typeof(ContentPresenter));
            header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            header.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            header.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            chrome.AppendChild(header);

            var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = chrome };
            var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Border.BackgroundProperty, TaskEditor.Brush(0xDCEFED), "Chrome"));
            template.Triggers.Add(highlighted);
            var focused = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focused.Setters.Add(new Setter(Border.BorderBrushProperty, TaskEditor.Brush(0x21756F), "Chrome"));
            template.Triggers.Add(focused);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .57, "Chrome"));
            template.Triggers.Add(disabled);
            return template;
        }
    }
}
