using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

// One request per process. No shell, networking, clipboard access or logging.
internal static class SelectionHost
{
    private const string Origin = "chrome-extension://kehnghaoaapglhfndnkfbiggoekialkm/";
    private const int MaxMessage = 32 * 1024;
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    internal static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] != Origin) return 2;
        using (var identity = WindowsIdentity.GetCurrent())
            return ProcessOne(Console.OpenStandardInput(), Console.OpenStandardOutput(),
                "PinDo.0.5.0.Selection." + identity.User.Value);
    }

    internal static int ProcessOne(Stream input, Stream output, string pipeName)
    {
        string status = "selection";
        try
        {
            var reader = new BinaryReader(input, Utf8, true);
            int length = reader.ReadInt32();
            if (length < 2 || length > MaxMessage) return 3;
            byte[] body = reader.ReadBytes(length);
            if (body.Length != length) return 3;
            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxMessage, RecursionLimit = 3 };
            var parsed = serializer.DeserializeObject(Utf8.GetString(body)) as Dictionary<string, object>;
            object field;
            if (parsed != null && parsed.Count == 1 && parsed.TryGetValue("text", out field))
            {
                string text = field as string;
                if (!String.IsNullOrWhiteSpace(text) && text.Length <= 4096 && !text.Contains("\0"))
                    status = Send(Utf8.GetBytes(text), pipeName);
            }
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        catch (EndOfStreamException) { return 3; }

        // Status codes are constants. Never echo the selected text.
        byte[] reply = Utf8.GetBytes("{\"status\":\"" + status + "\"}");
        var writer = new BinaryWriter(output, Utf8, true);
        writer.Write(reply.Length);
        writer.Write(reply);
        writer.Flush();
        return 0;
    }

    private static string Send(byte[] selection, string name)
    {
        try
        {
            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
            {
                pipe.Connect(1000);
                // Refuse a same-name pipe owned by another account.
                var owner = (SecurityIdentifier)pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
                using (var identity = WindowsIdentity.GetCurrent())
                    if (owner != identity.User) return "offline";

                byte[] frame = new byte[4 + selection.Length];
                Buffer.BlockCopy(BitConverter.GetBytes(selection.Length), 0, frame, 0, 4);
                Buffer.BlockCopy(selection, 0, frame, 4, selection.Length);
                if (!pipe.WriteAsync(frame, 0, frame.Length).Wait(1500)) return "offline";

                byte[] ack = new byte[1];
                var read = pipe.ReadAsync(ack, 0, 1);
                if (!read.Wait(2400) || read.Result != 1) return "offline";
                return ack[0] == 1 ? "accepted" : "busy";
            }
        }
        catch (TimeoutException) { }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        catch (InvalidOperationException) { }
        catch (AggregateException) { }
        return "offline";
    }
}
