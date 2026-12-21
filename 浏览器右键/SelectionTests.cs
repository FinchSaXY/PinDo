using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class SelectionTests
{
    private static void Require(bool ok, string title)
    {
        if (!ok) throw new InvalidOperationException(title);
    }

    private static byte[] Frame(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write(bytes.Length);
        writer.Write(bytes);
        return stream.ToArray();
    }

    private static void Exchange(string testText, int ack, string expected)
    {
        string name = "PinDo.Test." + Guid.NewGuid().ToString("N");
        var sid = WindowsIdentity.GetCurrent().User;
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.SetOwner(sid);
        security.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
        using (var receiver = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
              PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1024, 1024, security))
        {
            var task = Task.Run(delegate
            {
                receiver.WaitForConnection();
                var reader = new BinaryReader(receiver);
                int size = reader.ReadInt32();
                Require(size == Encoding.UTF8.GetByteCount(testText), "pipe byte size");
                Require(Encoding.UTF8.GetString(reader.ReadBytes(size)) == testText, "exact text");
                if (ack >= 0) receiver.WriteByte((byte)ack);
            });
            string json = new JavaScriptSerializer().Serialize(new { text = testText });
            var result = Drive(Frame(json), name, 0);
            Require(task.Wait(4500), "pipe timed out");
            Require(result == expected, "expected " + expected + ", received " + result);
        }
    }

    private static string Drive(byte[] input, string name, int expectedExit)
    {
        using (var output = new MemoryStream())
        {
            int result = SelectionHost.ProcessOne(new MemoryStream(input), output, name);
            Require(result == expectedExit, "exit code");
            if (result != 0) return "";
            output.Position = 0;
            var reader = new BinaryReader(output);
            int size = reader.ReadInt32();
            Require(size == output.Length - 4, "reply byte size");
            var json = Encoding.UTF8.GetString(reader.ReadBytes(size));
            var status = new JavaScriptSerializer().Deserialize<Response>(json).status;
            Require(json == "{\"status\":\"" + status + "\"}", "status only");
            return status;
        }
    }

    private class Response { public string status {get;set;} }

    public static void Main()
    {
        Require(SelectionHost.Main(new string[0]) == 2, "missing origin");
        Require(SelectionHost.Main(new[] { "chrome-extension://bad/" }) == 2, "unexpected origin");
        Require(SelectionHost.Main(new[] { "chrome-extension://kehnghaoaapglhfndnkfbiggoekialkm/extra" }) == 2, "origin prefix");
        string absent = "PinDo.Test." + Guid.NewGuid().ToString("N");
        Drive(new byte[]{1,0,0}, absent, 3);
        Drive(new byte[]{2,0,0,0,1}, absent, 3);
        Drive(BitConverter.GetBytes(33000), absent, 3);
        foreach (string body in new[] { "{}", "{\"text\":1}", "{\"text\":\"  \"}",
            "{\"text\":\"\\u0000\"}", "{\"text\":\"x\",\"url\":\"http\"}",
            "{\"text\":\"" + new string('a',4097) + "\"}" })
            Require(Drive(Frame(body), absent, 0) == "selection", "reject unexpected payload");
        Require(Drive(Frame("{\"text\":\"a\"}"), absent, 0) == "offline", "missing server");
        Exchange("明天下午三点前把项目申报书发给张老师，比较紧急。\n🍀 \"虚构测试\" \\ /", 1, "accepted");
        Exchange("拒绝", 0, "busy");
        Exchange(new string('字',4096), 1, "accepted");
        Exchange("未确认", -1, "offline");
        Console.WriteLine("PASS browser protocol, SID pipe round trips, boundaries, busy, offline and ACK timeout");
    }
}
