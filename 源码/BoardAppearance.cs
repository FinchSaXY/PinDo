using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private Brush BoardBackground()
        {
            Color end;
            if (!TaskAppearance.TryParseNameColor(categoryColors.BoardColor, out end) ||
                String.Equals(categoryColors.BoardColor, CategoryColorProfile.DefaultBoardColor, StringComparison.OrdinalIgnoreCase))
                return IsBackgroundMode ? BackgroundFrame(backgroundTransparency) : RegularFrame;
            byte top = IsBackgroundMode ? BackgroundTransparency.Alpha(102, backgroundTransparency) : (byte)236;
            byte bottom = IsBackgroundMode ? BackgroundTransparency.Alpha(113, backgroundTransparency) : (byte)238;
            var brush = new LinearGradientBrush(
                Color.FromArgb(top, (byte)((510 + end.R) / 3), (byte)((510 + end.G) / 3), (byte)((510 + end.B) / 3)),
                Color.FromArgb(bottom, end.R, end.G, end.B), 66);
            brush.Freeze();
            return brush;
        }

        private bool SaveBoardAppearance(CategoryColorProfile update)
        {
            try
            {
                store.SaveCategoryColors(update);
                categoryColors = update;
                RequestSync();
                RenderSaveState();
                return true;
            }
            catch (Exception error)
            {
                AppDialog.Notice(this, "看板外观", "未能保存看板设置。", error.Message);
                return false;
            }
        }

        private void AddBoardColorMenu(ContextMenu menu)
        {
            var parent = new MenuItem { Header = "背景颜色" };
            menu.Items.Add(parent);
            var names = new[] { "薄荷青（默认）", "鼠尾草绿", "晴空蓝", "淡藤紫", "杏仁橙", "樱花粉", "雾灰" };
            var values = new[] { CategoryColorProfile.DefaultBoardColor, "#DDEADB", "#E0E8FB", "#EBDFF6", "#FBE6D6", "#FAE1E5", "#E5E9EE" };
            for (int n = 0; n < names.Length; n++)
            {
                string color = values[n];
                var option = new MenuItem { Header = names[n], Tag = color,
                    Icon = new Border { Background = Paint(color), Width = 15, Height = 15,
                        BorderBrush = colors.Outline, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) } };
                option.Click += delegate
                {
                    var update = categoryColors.Copy();
                    update.BoardColor = color;
                    if (SaveBoardAppearance(update)) frame.Background = BoardBackground();
                };
                parent.Items.Add(option);
            }
            parent.SubmenuOpened += delegate
            {
                foreach (MenuItem item in parent.Items)
                    item.IsChecked = ((string)item.Tag == (categoryColors.BoardColor ?? values[0]));
            };
        }

        private void ApplySharedAppearance()
        {
            boardTitle = categoryColors.BoardTitle ?? DefaultBoardTitle;
            backgroundTransparency = categoryColors.SharedTransparency ?? BackgroundTransparency.Default;
            boardTitleLabel.Text = boardTitle;
            boardTitleButton.ToolTip = "单击修改标题 · " + boardTitle;
            AutomationProperties.SetName(boardTitleButton, boardTitle);
            UpdateLauncherTitle();
            frame.Background = BoardBackground();
            ScheduleWindowLayoutSave();
        }
    }
}
