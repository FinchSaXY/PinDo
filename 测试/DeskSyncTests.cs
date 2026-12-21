using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using DeskCard;

internal static class Test
{
    private const string DeviceA = "10000000-0000-0000-0000-000000000000";
    private const string DeviceB = "20000000-0000-0000-0000-000000000000";
    private const string Task = "30000000-0000-0000-0000-000000000000";
    private const string Child = "40000000-0000-0000-0000-000000000000";
    private const string Orphan = "50000000-0000-0000-0000-000000000000";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private const string Folder = "/dav/DeskCardSync-v1/";

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static Dictionary<string, object> Object(string json)
    {
        return (Dictionary<string, object>)Json.DeserializeObject(json);
    }

    private static string Item(string id, string title, string steps = "", string extra = "")
    {
        return "{\"Id\":\"" + id + "\",\"Title\":\"" + title + "\",\"Steps\":[" + steps + "]" + extra + "}";
    }

    private static string Snapshot(string tasks = "", string colors = "{}", string statuses = "{}")
    {
        return "{\"tasks\":[" + tasks + "],\"colors\":" + colors + ",\"statuses\":" + statuses + "}";
    }

    private static DeskSyncResult Merge(string local, string baseline = null, string document = null,
        string device = DeviceA, string head = null, string from = DeviceB)
    {
        var heads = new Dictionary<string, string>();
        if (head != null)
            heads.Add(from, head);
        return DeskSync.Merge(local, baseline, document, device, heads);
    }

    private static Dictionary<string, object> Records(string document)
    {
        return (Dictionary<string, object>)Object(document)["records"];
    }

    private static void MergeTest()
    {
        string local = Snapshot(Item(Task, "A", "", ",\"future\":{\"text\":\"未知字段\",\"list\":[true,null,1]}")
            , "{\"Categories\":[]}");
        string remote = Snapshot(Item(Task, "B"), "{\"PersonalName\":\"事项\"}");
        var remoteFirst = Merge(remote, device: DeviceB);
        var first = Merge(local, head: remoteFirst.Document);
        Check(first.Conflicts == 1, "Same-ID concurrent edits must be retained");
        Check(first.Snapshot.Contains("\"Title\":\"A\"") && first.Snapshot.Contains("\"future\""), "Winner and extension fields");
        Check(first.Snapshot.Contains("事项"), "Empty color defaults must not compete");
        Check(DeskSync.ConflictKeys(first.Document).SequenceEqual(new [] { "task:" + Task }), "Actionable conflict keys");
        var accepted = (object[])Records(first.Document)["task:" + Task];
        Check(accepted.Length == 2, "Two incomparable task heads");
        Check(first.NeedsPublish, "Own head missing");
        var repeated = Merge(first.Snapshot, first.Snapshot, first.Document, head: first.Document, from: DeviceA);
        Check(!repeated.NeedsPublish && repeated.Document == first.Document, "Re-reading the same head is idempotent");

        var resolved = DeskSync.Resolve(first.Document, DeviceA, "task:" + Task, DeviceB);
        Check(resolved.Conflicts == 0 && resolved.Snapshot.Contains("\"Title\":\"B\""), "Selecting the other side resolves conflict");
        var resolvedTask = (Dictionary<string, object>)((object[])Records(resolved.Document)["task:" + Task])[0];
        var resolvedClock = (Dictionary<string, object>)resolvedTask["clock"];
        Check(Convert.ToInt32(resolvedClock[DeviceA]) == 2 && Convert.ToInt32(resolvedClock[DeviceB]) == 1,
            "Resolution dominates both accepted versions");

        var deletion = Merge(Snapshot(), remoteFirst.Snapshot, remoteFirst.Document, DeviceB);
        var update = Merge(Snapshot(Item(Task, "C"), "{\"PersonalName\":\"事项\"}"), remoteFirst.Snapshot,
            remoteFirst.Document, DeviceA, deletion.Document);
        Check(update.Snapshot.Contains("\"Title\":\"C\"") && update.Conflicts == 1, "Concurrent edit wins display over deletion");
        Check(((object[])Records(update.Document)["task:" + Task]).Length == 2, "Deletion remains an accepted version");
        var chosenDeletion = DeskSync.Resolve(update.Document, DeviceA, "task:" + Task, DeviceB);
        Check(((object[])Object(chosenDeletion.Snapshot)["tasks"]).Length == 0, "User can pick the deletion");
        Check(chosenDeletion.Conflicts == 0, "Deletion resolution clears task conflict");

        var verifiedDefault = Merge(Snapshot(), baseline: Snapshot(), document: null);
        Check(Records(verifiedDefault.Document).Count == 0, "No synthetic empty order or profile records");
        Check(Records(Merge(Snapshot(), baseline: remoteFirst.Snapshot, document: remoteFirst.Document).Document)
            .ContainsKey("colors"), "An intentional profile clear is retained");
        var legacyEquivalent = Merge(Snapshot(Item(Task, "B"), "{\"PersonalName\":\"事项\"}"), device: DeviceA, head: remoteFirst.Document);
        Check(legacyEquivalent.Conflicts == 0 &&
            ((object[])Records(legacyEquivalent.Document)["task:" + Task]).Length == 2,
            "Different writers with identical content produce no actionable conflict");
    }

    private static string Version(string value)
    {
        return "[{\"writer\":\"" + DeviceB + "\",\"clock\":{\"" + DeviceB + "\":1},\"value\":" + value + "}]";
    }

    private static void PreferencesTest()
    {
        string firstTask = Item(Task, "first");
        string secondTask = Item(Child, "second");
        var independent = Merge(Snapshot(firstTask), head: Merge(Snapshot(secondTask), device: DeviceB).Document);
        Check(independent.Conflicts == 0 && DeskSync.ConflictKeys(independent.Document).Length == 0,
            "Independent additions should not require order confirmation");
        string local = Snapshot(firstTask + "," + secondTask, "{\"WorkName\":\"A\"}", "{\"Statuses\":[{\"Name\":\"A\"}]}");
        string remote = Snapshot(secondTask + "," + firstTask, "{\"WorkName\":\"B\"}", "{\"Statuses\":[{\"Name\":\"B\"}]}");
        var first = Merge(local, head: Merge(remote, device: DeviceB).Document);
        Check(first.Conflicts == 3 && DeskSync.ConflictKeys(first.Document).SequenceEqual(new[] { "colors", "order:root", "statuses" }),
            "One conflict per profile or sibling order with distinct accepted content");
        var resolved = DeskSync.Resolve(first.Document, DeviceA, "order:root", DeviceB);
        var tasks = ((object[])Object(resolved.Snapshot)["tasks"]).Cast<Dictionary<string, object>>().ToArray();
        Check(resolved.Conflicts == 2 && (string)tasks[0]["Id"] == Child && (string)tasks[1]["Id"] == Task,
            "The selected sibling order is applied without resolving other records");
    }

    private static string Record(string key, string value)
    {
        return "\"" + key + "\":" + Version(value);
    }

    private static string TaskRecord(string id, string parent)
    {
        return Record("task:" + id, "{\"parent\":\"" + parent + "\",\"task\":{\"Id\":\"" + id + "\",\"Title\":\"task\"}}");
    }

    private static void CycleTest()
    {
        string cycle = "{\"version\":1,\"records\":{" + TaskRecord(Task, Child) + "," +
            TaskRecord(Child, Task) + "," + TaskRecord(Orphan, DeviceA) + "," +
            Record("order:root", "[\"" + Child + "\"]") + "}}";
        var result = Merge(Snapshot(), head: cycle);
        var tasks = ((object[])Object(result.Snapshot)["tasks"]).Cast<Dictionary<string, object>>().ToArray();
        Check(tasks.Select(task => (string)task["Id"]).SequenceEqual(new[] { Child, Task, Orphan }),
            "Cycle members and missing-parent task appear at root in preferred order");
        Check(tasks.All(task => ((object[])task["Steps"]).Length == 0), "Cycle links are removed before rebuilding");
    }

    private sealed class Dav : IDisposable
    {
        private readonly HttpListener listener = new HttpListener();
        private readonly Thread worker;
        private readonly string requiredAuth = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("sync@example.invalid:fake-app-password"));
        internal readonly Uri Base;
        private string own;
        private readonly string remote;
        private volatile bool exists;
        internal volatile int Gets;
        internal volatile int Puts;
        internal volatile int CheckRedirect;
        internal volatile int Mkcols;
        internal volatile bool Redirect;

        internal Dav(string document)
        {
            remote = document;
            var portListener = new TcpListener(IPAddress.Loopback, 0);
            portListener.Start();
            int port = ((IPEndPoint)portListener.LocalEndpoint).Port;
            portListener.Stop();
            var origin = "http://127.0.0.1:" + port + "/";
            Base = new Uri(origin + "dav/");
            listener.Prefixes.Add(origin);
            listener.Start();
            worker = new Thread(Serve);
            worker.IsBackground = true;
            worker.Start();
        }

        private static void Reply(HttpListenerResponse response, int status, string body = "")
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            response.StatusCode = status;
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.Close();
        }

        private static string Href(string path, string tag)
        {
            return "<d:response><d:href>" + path + "</d:href><d:propstat><d:prop><d:getetag>" + tag +
                "</d:getetag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>";
        }

        private void Serve()
        {
            while (listener.IsListening)
            {
                HttpListenerContext context;
                try { context = listener.GetContext(); }
                catch (HttpListenerException) { return; }
                catch (ObjectDisposedException) { return; }
                var request = context.Request;
                var response = context.Response;
                string path = request.Url.AbsolutePath;
                if (path == "/followed")
                    CheckRedirect++;
                if (request.Headers["Authorization"] != requiredAuth)
                {
                    Reply(response, 401);
                    continue;
                }
                switch (request.HttpMethod)
                {
                    case "PROPFIND":
                        Check(path == Folder && request.Headers["Depth"] == "1", "Depth and listing path");
                        if (!exists)
                            Reply(response, 404);
                        else
                            Reply(response, 207, "<d:multistatus xmlns:d=\"DAV:\">" + Href(Folder, "\"folder\"") +
                                Href(Folder + DeviceB + ".json", Redirect ? "\"new\"" : "\"old\"") +
                                Href(Folder + "nested/" + Task + ".json", "\"nested\"") +
                                Href("https://example.invalid" + Folder + Orphan + ".json", "\"foreign\"") +
                                (own == null ? "" : Href(Folder + DeviceA + ".json", "\"mine\"")) + "</d:multistatus>");
                        break;
                    case "MKCOL":
                        Check(path.TrimEnd('/') == Folder.TrimEnd('/'), "Collection creation path");
                        exists = true;
                        Mkcols++;
                        Reply(response, 201);
                        break;
                    case "GET":
                        Gets++;
                        if (path == Folder + DeviceB + ".json" && Redirect)
                        {
                            response.RedirectLocation = "/followed";
                            Reply(response, 302);
                        }
                        else if (path == Folder + DeviceB + ".json")
                        {
                            response.Headers["ETag"] = "\"old\"";
                            Reply(response, 200, remote);
                        }
                        else if (path == Folder + DeviceA + ".json" && own != null)
                        {
                            response.Headers["ETag"] = "\"mine\"";
                            Reply(response, 200, own);
                        }
                        else
                            Reply(response, 404);
                        break;
                    case "PUT":
                        Check(path == Folder + DeviceA + ".json" && request.Headers["If-Match"] == null, "Only own file written");
                        Puts++;
                        using (var reader = new StreamReader(request.InputStream))
                            own = reader.ReadToEnd();
                        Reply(response, 201);
                        break;
                    default:
                        Reply(response, 405);
                        break;
                }
            }
        }

        public void Dispose()
        {
            listener.Close();
            worker.Join(1000);
        }
    }

    private static void DavTest()
    {
        var remote = Merge(Snapshot(Item(Task, "remote")), device: DeviceB);
        using (var dav = new Dav(remote.Document))
        {
            var sync = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password");
            var pulled = sync.Pull(Snapshot(), null, null, DeviceA);
            Check(pulled.NeedsPublish && dav.Mkcols == 1 && dav.Gets == 1 && dav.Puts == 0,
                "Pull creates WebDAV folder, validates hrefs, and does not PUT");
            sync.Publish(DeviceA, pulled.Document);
            var repeated = sync.Pull(pulled.Snapshot, pulled.Snapshot, pulled.Document, DeviceA);
            Check(!repeated.NeedsPublish && dav.Puts == 1 && dav.Gets == 2, "Repeated pull reuses peer ETag");
            sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA);
            Check(dav.Gets == 2, "All known ETags suppress downloads");
            dav.Redirect = true;
            bool failed = false;
            try { sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA); }
            catch (IOException) { failed = true; }
            Check(failed && dav.CheckRedirect == 0 && dav.Gets == 3 && dav.Puts == 1, "ETag changes bypass cache and redirects are refused");
        }
    }

    private static void Exchange(string[] args)
    {
        var input = Object(File.ReadAllText(args[3], Encoding.UTF8));
        string local = Json.Serialize(input["local"]);
        string baseline = input["baseline"] == null ? null : Json.Serialize(input["baseline"]);
        string document = input["document"] == null ? null : Json.Serialize(input["document"]);
        string device = args[2];
        var sync = new DeskSync(new Uri(args[1]), "sync@example.invalid", "fake-app-password");
        DeskSyncResult result;
        if (input.ContainsKey("resolve"))
        {
            var resolve = (Dictionary<string, object>)input["resolve"];
            result = DeskSync.Resolve(document, device, (string)resolve["key"], (string)resolve["writer"]);
        }
        else
        {
            result = sync.Pull(local, baseline, document, device);
        }
        if (result.NeedsPublish)
            sync.Publish(device, result.Document);
        File.WriteAllText(args[4], Json.Serialize(new Dictionary<string, object>
        {
            { "snapshot", Object(result.Snapshot) }, { "document", Object(result.Document) },
            { "conflicts", result.Conflicts }, { "needsPublish", result.NeedsPublish }
        }), new UTF8Encoding(false));
    }

    private static void Main(string[] args)
    {
        if (args.Length != 0)
        {
            Exchange(args);
            return;
        }
        MergeTest();
        PreferencesTest();
        CycleTest();
        DavTest();
        Console.WriteLine("PASS merge, conflicts, rebuild, and WebDAV transport");
    }
}
