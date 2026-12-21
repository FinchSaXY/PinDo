using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    public sealed partial class TaskEditor
    {
        private void CanPasteCompletionNote(object sender, CanExecuteRoutedEventArgs args)
        {
            if (args.Command != ApplicationCommands.Paste || GetCompletionImageClipboard() == null)
                return;

            args.CanExecute = true;
            args.Handled = true;
        }

        private void PasteCompletionNote(object sender, ExecutedRoutedEventArgs args)
        {
            if (args.Command == ApplicationCommands.Paste && PasteCompletionImage(GetCompletionImageClipboard()))
                args.Handled = true;
        }

        private static IDataObject GetCompletionImageClipboard()
        {
            try
            {
                IDataObject data = Clipboard.GetDataObject();
                if (data == null || data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text))
                    return null;

                return TaskNoteImage.CanPaste(data) ? data : null;
            }
            catch (ExternalException)
            {
                return null;
            }
        }

        internal bool PasteCompletionImage(IDataObject data)
        {
            if (data == null)
                return false;

            TaskNoteImage image = TaskNoteImage.FromDataObject(data);
            if (image == null)
                return false;

            completionImages.Add(image);
            ShowCompletionImage(image);
            return true;
        }

        private void ShowCompletionImage(TaskNoteImage attachment)
        {
            var body = new Grid();
            var source = attachment == null ? null : attachment.GetPreview();
            if (source == null)
            {
                body.Children.Add(new TextBlock
                {
                    Text = "截图无法预览",
                    Foreground = Muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            else
            {
                var image = new Image { Source = source, Stretch = Stretch.Uniform, Margin = new Thickness(3) };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                AutomationProperties.SetName(image, "完成备注截图");
                body.Children.Add(image);
            }

            var frame = new Border
            {
                Width = 145,
                Height = 85,
                Margin = new Thickness(0, 0, 6, 6),
                Background = Surface,
                BorderBrush = Outline,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Child = body
            };
            var remove = CreateButton("×", Surface, Ink, Hover);
            remove.MinWidth = remove.Width = 25;
            remove.MinHeight = remove.Height = 25;
            remove.Margin = new Thickness(0, 2, 2, 0);
            remove.Padding = new Thickness(0);
            remove.HorizontalAlignment = HorizontalAlignment.Right;
            remove.VerticalAlignment = VerticalAlignment.Top;
            remove.ToolTip = "移除截图";
            AutomationProperties.SetName(remove, "移除截图");
            remove.Click += delegate
            {
                completionImages.Remove(attachment);
                completionImagePreviews.Children.Remove(frame);
                if (completionImages.Count == 0)
                    completionImagePreviews.Visibility = Visibility.Collapsed;
                completionNoteInput.Focus();
            };
            body.Children.Add(remove);

            completionImagePreviews.Children.Add(frame);
            completionImagePreviews.Visibility = Visibility.Visible;
        }
    }
}
