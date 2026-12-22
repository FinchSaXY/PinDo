using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskCard
{
    public sealed partial class TaskEditor
    {
        private sealed class DueDateInput : StackPanel
        {
            private readonly TextBox[] fields = new TextBox[3];
            private readonly TextBlock error;
            private readonly CheckBox today;
            private bool settingDate;
            public event Action Cleared;
            internal event Action DateChanged;

            public DueDateInput(DateTime? initialDate)
            {
                var entry = new DockPanel();
                var clear = MakeShortcut("清除", Brushes.Transparent);
                AutomationProperties.SetName(clear, "清除到期日");
                DockPanel.SetDock(clear, Dock.Right);
                clear.Click += delegate
                {
                    SetDate(null);
                    FocusField(0, false);
                };
                entry.Children.Add(clear);

                var parts = new StackPanel { Orientation = Orientation.Horizontal };
                AddField(parts, 0, "年", "YYYY", 74);
                parts.Children.Add(Separator());
                AddField(parts, 1, "月", "MM", 49);
                parts.Children.Add(Separator());
                AddField(parts, 2, "日", "DD", 49);
                entry.Children.Add(parts);
                Children.Add(entry);

                error = new TextBlock
                {
                    Text = "请输入有效日期，格式为 YYYY-MM-DD。",
                    Foreground = Error,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 0),
                    Visibility = Visibility.Collapsed
                };
                Children.Add(error);

                var shortcuts = new WrapPanel { Margin = new Thickness(0, 5, 0, 0) };
                today = new CheckBox
                {
                    Content = "今天",
                    Foreground = Ink,
                    FontSize = 12,
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(0, 2, 7, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Template = CreateTodayTemplate()
                };
                AutomationProperties.SetName(today, "到期日 今天");
                today.Checked += delegate
                {
                    if (!settingDate)
                        SetDate(DateTime.Today);
                };
                today.Unchecked += delegate
                {
                    if (!settingDate)
                        SetDate(null);
                };
                shortcuts.Children.Add(today);
                AddShortcut(shortcuts, "明天", day => day.AddDays(1));
                AddShortcut(shortcuts, "2天后", day => day.AddDays(2));
                AddShortcut(shortcuts, "3天后", day => day.AddDays(3));
                AddShortcut(shortcuts, "5天后", day => day.AddDays(5));
                AddShortcut(shortcuts, "本月底", day => new DateTime(day.Year, day.Month,
                    DateTime.DaysInMonth(day.Year, day.Month)));
                Children.Add(shortcuts);

                SetDate(initialDate);
            }

            public bool TryGetDate(out DateTime? date)
            {
                if (ReadDate(out date))
                    return true;

                ShowError(true);
                int firstIncomplete = Array.FindIndex(fields, field => field.Text.Length != field.MaxLength);
                FocusField(firstIncomplete >= 0 ? firstIncomplete : 0, true);
                return false;
            }

            internal bool ReadDate(out DateTime? date)
            {
                date = null;
                string year = fields[0].Text;
                string month = fields[1].Text;
                string day = fields[2].Text;
                if (year.Length == 0 && month.Length == 0 && day.Length == 0)
                    return true;

                DateTime parsed;
                if (!DateTime.TryParseExact(year + "-" + month + "-" + day, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                    return false;

                date = parsed;
                return true;
            }

            private void AddField(StackPanel parts, int index, string label, string hint, double width)
            {
                var frame = new Grid { Width = width };
                var field = new TextBox
                {
                    MaxLength = hint.Length,
                    MinHeight = 32,
                    Background = Surface,
                    Foreground = Ink,
                    BorderBrush = Outline,
                    BorderThickness = new Thickness(1),
                    Template = CreateTextBoxTemplate(),
                    TextAlignment = TextAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 4, 4, 4),
                    FontSize = 14
                };
                AutomationProperties.SetName(field, "到期日 " + label);
                AutomationProperties.SetHelpText(field, "可连续输入年月日，或粘贴 YYYY-MM-DD");
                fields[index] = field;
                frame.Children.Add(field);
                var placeholder = new TextBlock
                {
                    Text = hint,
                    Foreground = Muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    IsHitTestVisible = false,
                    FontSize = 11
                };
                frame.Children.Add(placeholder);
                parts.Children.Add(frame);

                field.TextChanged += delegate
                {
                    placeholder.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (!settingDate)
                        UpdateToday();
                };
                field.GotKeyboardFocus += delegate { field.SelectAll(); };
                field.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs args)
                {
                    if (!field.IsKeyboardFocusWithin)
                    {
                        field.Focus();
                        field.SelectAll();
                        args.Handled = true;
                    }
                };
                field.PreviewTextInput += delegate(object sender, TextCompositionEventArgs args)
                {
                    string digits = NormalizeDigits(args.Text);
                    args.Handled = true;
                    if (digits != null)
                        InsertDigits(index, digits);
                };
                field.PreviewKeyDown += (sender, args) => HandleNavigation(index, args);
                DataObject.AddPastingHandler(field, (sender, args) => HandlePaste(index, args));
            }

            private static TextBlock Separator()
            {
                return new TextBlock
                {
                    Text = "–",
                    Margin = new Thickness(5, 0, 5, 0),
                    Foreground = Muted,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            private static Button MakeShortcut(string label, Brush fill)
            {
                var button = CreateButton(label, fill, Accent, Hover);
                button.FontSize = 12;
                button.MinWidth = 0;
                button.MinHeight = 26;
                button.Padding = new Thickness(6, 2, 6, 2);
                return button;
            }

            private void AddShortcut(WrapPanel shortcuts, string label, Func<DateTime, DateTime> date)
            {
                var button = MakeShortcut(label, Surface);
                button.Margin = new Thickness(0, 2, 4, 0);
                button.Click += delegate { SetDate(date(DateTime.Today)); };
                shortcuts.Children.Add(button);
            }

            internal void SetDate(DateTime? date)
            {
                DateTime value = date.GetValueOrDefault();
                SetParts(date.HasValue ? value.ToString("yyyyMMdd", CultureInfo.InvariantCulture) : "");
                if (!date.HasValue && Cleared != null) Cleared();
            }

            private void SetParts(string digits)
            {
                settingDate = true;
                fields[0].Text = digits.Length == 0 ? "" : digits.Substring(0, 4);
                fields[1].Text = digits.Length == 0 ? "" : digits.Substring(4, 2);
                fields[2].Text = digits.Length == 0 ? "" : digits.Substring(6, 2);
                settingDate = false;
                UpdateToday();
            }

            private void UpdateToday()
            {
                DateTime? value;
                settingDate = true;
                today.IsChecked = ReadDate(out value) && value == DateTime.Today;
                settingDate = false;
                ShowError(false);
                if (DateChanged != null) DateChanged();
            }

            private void ShowError(bool visible)
            {
                error.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                foreach (TextBox field in fields)
                    field.BorderBrush = visible ? Error : Outline;
            }

            private void FocusField(int index, bool selectAll)
            {
                TextBox field = fields[index];
                field.Focus();
                if (selectAll)
                    field.SelectAll();
                else
                    field.Select(0, 0);
            }

            private void InsertDigits(int index, string digits)
            {
                int consumed = 0;
                while (index < fields.Length && consumed < digits.Length)
                {
                    TextBox field = fields[index];
                    int free = field.MaxLength - field.Text.Length + field.SelectionLength;
                    int count = Math.Max(0, Math.Min(digits.Length - consumed, free));
                    int end = field.SelectionStart + count;
                    if (count > 0)
                    {
                        field.SelectedText = digits.Substring(consumed, count);
                        field.Select(end, 0);
                        consumed += count;
                    }

                    if (field.Text.Length != field.MaxLength || end != field.MaxLength || index == fields.Length - 1)
                        break;

                    FocusField(++index, true);
                }
            }

            private void HandleNavigation(int index, KeyEventArgs args)
            {
                TextBox field = fields[index];
                if (Keyboard.Modifiers != ModifierKeys.None || field.SelectionLength != 0)
                    return;

                if ((args.Key == Key.Left || args.Key == Key.Back) && field.CaretIndex == 0 && index > 0)
                {
                    TextBox previous = fields[index - 1];
                    previous.Focus();
                    if (args.Key == Key.Back && previous.Text.Length != 0)
                        previous.Text = previous.Text.Substring(0, previous.Text.Length - 1);
                    previous.Select(previous.Text.Length, 0);
                    args.Handled = true;
                }
                else if (args.Key == Key.Right && field.CaretIndex == field.Text.Length && index < fields.Length - 1)
                {
                    FocusField(index + 1, false);
                    args.Handled = true;
                }
            }

            private void HandlePaste(int index, DataObjectPastingEventArgs args)
            {
                string value = args.SourceDataObject.GetData(DataFormats.UnicodeText, true) as string;
                args.CancelCommand();
                if (value == null)
                    return;

                value = value.Trim();
                if (value.Length == 10 && value[4] == '-' && value[7] == '-')
                    value = value.Remove(7, 1).Remove(4, 1);

                string digits = NormalizeDigits(value);
                if (digits == null)
                    return;
                if (digits.Length == 8)
                {
                    SetParts(digits);
                    fields[index].Select(fields[index].Text.Length, 0);
                }
                else if (digits.Length <= fields[index].MaxLength)
                    InsertDigits(index, digits);
            }

            private static string NormalizeDigits(string input)
            {
                if (String.IsNullOrEmpty(input))
                    return null;

                var digits = input.ToCharArray();
                for (int index = 0; index < digits.Length; index++)
                {
                    char digit = digits[index];
                    if (digit >= '０' && digit <= '９')
                        digit = (char)('0' + digit - '０');
                    if (digit < '0' || digit > '9')
                        return null;
                    digits[index] = digit;
                }
                return new string(digits);
            }
        }
    }
}
