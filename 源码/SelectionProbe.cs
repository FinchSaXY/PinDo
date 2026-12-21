using System;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using Drawing = System.Drawing;

namespace DeskCard
{
    internal sealed partial class TaskCardWindow
    {
        private sealed class RightPress
        {
            internal SelectionCopy Source;
            internal Drawing.Point Point;
            internal int At;
            internal bool Drag, Released;
            internal Task<AutomationElement> Probe;
        }

        private volatile RightPress rightPress;
        private Task lastProbe;

        // No keyboard hook. A non-empty range under the pointer is also valid for
        // Ctrl+A, Shift+arrow, the application's Select All or an older selection.
        // Never ask for the range's text, the clipboard or Value during this check.
        private static bool RangeContains(AutomationElement control, Drawing.Point point)
        {
            object pattern;
            if (control == null || control.Current.IsPassword ||
                !control.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) return false;
            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges == null || ranges.Length != 1 ||
                ranges[0].CompareEndpoints(TextPatternRangeEndpoint.Start, ranges[0], TextPatternRangeEndpoint.End) >= 0)
                return false;
            foreach (var rect in ranges[0].GetBoundingRectangles())
            {
                if (rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0) continue;
                var area = rect;
                area.Inflate(3,3);
                if (area.Contains(point.X,point.Y)) return true;
            }
            return false;
        }

        private static AutomationElement SelectedControlAt(SelectionCopy source, Drawing.Point point, Func<bool> valid)
        {
            try
            {
                if (!valid() || !source.Active) return null;
                var hit = InspectControl(source, () => source.ElementAt(point));
                if (source.Blocked || !valid()) return null;
                var focus = InspectControl(source, () => source.FocusedControl);
                if (source.Blocked || !valid()) return null;
                // A browser may hit a Text child whose Document owns the selection.
                for (int n=0; hit != null && n<6 && valid() && source.Active; ++n)
                {
                    if (hit.Current.ProcessId != source.ProcessId || hit.Current.IsPassword) return null;
                    if (RangeContains(hit,point)) return hit;
                    if (hit.Current.ControlType == ControlType.Window) break;
                    hit = TreeWalker.ControlViewWalker.GetParent(hit);
                }
                if (focus != null && valid() && source.Active && RangeContains(focus,point)) return focus;
            }
            catch (Exception) { } // A menu can replace the provider while it is being queried.
            return null;
        }

        private void BeginSelectionCheck(IntPtr window, Drawing.Point point, int tick, bool drag)
        {
            var request = new RightPress { Source = new SelectionCopy(window), Point = point, At = tick, Drag = drag };
            rightPress = request;
            if (drag || (gesture.PendingDoubleClick && request.Source.IsChat) ||
                (lastProbe != null && !lastProbe.IsCompleted)) return;
            // Start at button DOWN so the context menu cannot easily obscure the text.
            // One worker at most, even if an external provider becomes unresponsive.
            var watch = System.Diagnostics.Stopwatch.StartNew();
            request.Probe = Task.Run(() => SelectedControlAt(request.Source,point,
                () => rightPress == request && watch.ElapsedMilliseconds < 900));
            lastProbe = request.Probe;
        }

        private bool CurrentPress(RightPress request)
        {
            return rightPress == request && mousePacket != IntPtr.Zero && captureSource != null &&
                !capturing && IsEnabled && offer == null && request.Source.Active;
        }

        private void FinishSelectionCheck(RightPress request, IntPtr active, Drawing.Point point, int tick, bool recognized)
        {
            if (request.Released) return;
            request.Released = true;
            if (request.Source.Window != active || unchecked((uint)(tick-request.At)) >= 2000 ||
                Math.Abs(point.X-request.Point.X)>8 || Math.Abs(point.Y-request.Point.Y)>8)
            {
                rightPress=null;
                return;
            }
            // Preserve the successful Weixin menu-copy path when its controls
            // do not implement TextPattern. No button on ordinary single clicks.
            bool immediate = recognized && (request.Drag || request.Source.IsChat);
            Dispatcher.BeginInvoke(new Action(() => CompleteSelectionCheck(request,immediate)));
        }

        private async Task<bool> HasChatSelectionMenu(RightPress request)
        {
            if (!request.Source.IsChat || request.Source.Blocked || !CurrentPress(request)) return false;
            double scale = captureSource.CompositionTarget.TransformToDevice.M11;
            for (int attempt=0; attempt<5 && CurrentPress(request); ++attempt)
            {
                var menu = SelectionPlacement.FindMenu(request.Source.Window,request.Point,scale,true);
                if (!menu.IsEmpty)
                {
                    var check = Task.Run(() => SelectionMenuCopy.IsSelectionMenu(request.Source,menu,scale,
                        () => rightPress == request));
                    lastProbe = check;
                    if (await Task.WhenAny(check,Task.Delay(430))!=check) return false;
                    return await check && CurrentPress(request) && request.Source.SameMenu(request.Point,menu,scale);
                }
                await Task.Delay(40);
            }
            return false;
        }

        private async void CompleteSelectionCheck(RightPress request, bool immediate)
        {
            try
            {
                if (!CurrentPress(request)) return;
                // Give the source app a frame to open its menu before exposing the button.
                if (immediate) await Task.Delay(40);
                else
                {
                    if (request.Probe == null) return;
                    for (int i=0; i<18 && !request.Probe.IsCompleted; ++i)
                    {
                        await Task.WhenAny(request.Probe,Task.Delay(40));
                        if (!CurrentPress(request)) return;
                    }
                    if (!request.Probe.IsCompleted || request.Probe.IsFaulted || request.Probe.IsCanceled) return;
                    request.Source.SelectionControl = await request.Probe;
                    if (request.Source.SelectionControl == null && !await HasChatSelectionMenu(request)) return;
                }
                if (!CurrentPress(request) || request.Source.Blocked) return;
                captureButton.IsOpen=false;
                ShowOffer(request.Source.Window,request.Point,request.Source);
            }
            finally
            {
                if (rightPress == request) rightPress=null;
                if (lastProbe != null && lastProbe.IsCompleted) lastProbe=null;
            }
        }
    }
}
