using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DeskCard
{
    // Only a draft can be requested. Messages do not include commands, filenames or settings.
    internal sealed class BrowserSelection : IDisposable
    {
        private const int Limit = QuickTaskParser.MaxLength * 4;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly NamedPipeServerStream pipe;
        private readonly Func<string, bool> offer;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly Task worker;
        internal static string PipeName
        {
            get { return "PinDo.0.5.0.Selection." + WindowsIdentity.GetCurrent().User.Value; }
        }

        internal BrowserSelection(string name, Func<string, bool> offer)
        {
            this.offer = offer;
            var sid = WindowsIdentity.GetCurrent().User;
            var security = new PipeSecurity();
            security.SetAccessRuleProtection(true, false);
            security.SetOwner(sid);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
                PipeAccessRights.FullControl, AccessControlType.Deny));
            security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
            pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous, Limit + 4, 16, security);
            worker = Task.Run((Func<Task>)Listen);
        }

        private static async Task<byte[]> Receive(Stream input, int count, CancellationToken token)
        {
            byte[] data = new byte[count];
            for (int i = 0; i < count;)
            {
                int got = await input.ReadAsync(data, i, count - i, token).ConfigureAwait(false);
                if (got == 0) throw new EndOfStreamException();
                i += got;
            }
            return data;
        }

        internal static async Task<string> Decode(Stream input, CancellationToken token)
        {
            int size = BitConverter.ToInt32(await Receive(input, 4, token).ConfigureAwait(false), 0);
            if (size < 1 || size > Limit) return null;
            var bytes = await Receive(input, size, token).ConfigureAwait(false);
            string text;
            try { text = StrictUtf8.GetString(bytes); }
            catch (DecoderFallbackException) { return null; }
            if (text.Length > QuickTaskParser.MaxLength || String.IsNullOrWhiteSpace(text)) return null;
            foreach (char c in text)
                if (Char.IsControl(c) && c != '\r' && c != '\n' && c != '\t') return null;
            return text;
        }

        private async Task Listen()
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                    {
                        timeout.CancelAfter(1800);
                        string text = await Decode(pipe, timeout.Token).ConfigureAwait(false);
                        bool accepted = text != null && !timeout.IsCancellationRequested && offer(text);
                        await pipe.WriteAsync(new byte[] { accepted ? (byte)1 : (byte)0 }, 0, 1, timeout.Token).ConfigureAwait(false);
                        // A disconnect can discard an unread ACK. Give the short-lived client
                        // time to consume it, without waiting indefinitely on a stalled reader.
                        await pipe.ReadAsync(new byte[1], 0, 1, timeout.Token).ConfigureAwait(false);
                    }
                }
                catch (IOException) { }
                catch (OperationCanceledException) { }
                catch (ObjectDisposedException) { break; }
                catch (InvalidOperationException) { break; }
                finally
                {
                    if (!stop.IsCancellationRequested)
                    {
                        try { pipe.Disconnect(); }
                        catch (IOException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            pipe.Dispose();
            worker.ContinueWith(delegate(Task _) { stop.Dispose(); }, TaskScheduler.Default);
        }
    }

    internal sealed partial class TaskCardWindow
    {
        private BrowserSelection browser;
        private int browserBusy;

        internal void EnableBrowser()
        {
            try { browser = new BrowserSelection(BrowserSelection.PipeName, OfferBrowserDraft); }
            catch (UnauthorizedAccessException) { return; }
            catch (IOException) { return; }
            catch (System.Security.SecurityException) { return; }
            Closed += delegate { browser.Dispose(); };
        }

        private bool OfferBrowserDraft(string text)
        {
            if (Dispatcher.HasShutdownStarted || Interlocked.CompareExchange(ref browserBusy, 1, 0) != 0) return false;
            try
            {
                bool queued = false;
                Dispatcher.Invoke(new Action(delegate
                {
                    if (IsLoaded && IsEnabled && !capturing && OwnedWindows.Count == 0)
                    {
                        queued = true;
                        Dispatcher.BeginInvoke(new Action(delegate
                        {
                            try { if (IsLoaded && !capturing && IsEnabled) RunTrayAction(() => OpenCapture(text, "")); }
                            finally { Interlocked.Exchange(ref browserBusy, 0); }
                        }));
                    }
                }), System.Windows.Threading.DispatcherPriority.Normal, CancellationToken.None, TimeSpan.FromMilliseconds(700));
                if (queued) return true;
            }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
            catch (InvalidOperationException) { }
            Interlocked.Exchange(ref browserBusy, 0);
            return false;
        }
    }
}
