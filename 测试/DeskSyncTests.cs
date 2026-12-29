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
        internal volatile string Remote;
        internal volatile string ListedTag = "\"old\"";
        internal volatile string ListedModified;
        internal volatile string ListedLength;
        internal volatile string GetTag = "\"old\"";
        internal volatile string GetModified;
        internal volatile bool Hidden;
        internal volatile bool MissingOnGet;
        internal volatile bool ConfirmUpload;
        internal volatile int PutStatus = 201;
        private volatile bool exists;
        internal volatile int Gets;
        internal volatile int Puts;
        internal volatile int CheckRedirect;
        internal volatile int Mkcols;
        internal volatile bool Redirect;

        internal Dav(string document)
        {
            Remote = document;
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

        internal void SetMetadata(string document, string modified)
        {
            Remote = document;
            ListedTag = GetTag = null;
            ListedModified = GetModified = modified;
            ListedLength = Encoding.UTF8.GetByteCount(document).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string Href(string path, string tag, string modified = null, string length = null)
        {
            return "<d:response><d:href>" + path + "</d:href><d:propstat><d:prop>" +
                (tag == null ? "" : "<d:getetag>" + tag + "</d:getetag>") +
                (modified == null ? "" : "<d:getlastmodified>" + modified + "</d:getlastmodified>") +
                (length == null ? "" : "<d:getcontentlength>" + length + "</d:getcontentlength>") +
                "</d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat>" +
                "<d:propstat><d:prop><d:getetag>ignored</d:getetag></d:prop>" +
                "<d:status>HTTP/1.1 404 Not Found</d:status></d:propstat></d:response>";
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
                        using (var reader = new StreamReader(request.InputStream))
                        {
                            string query = reader.ReadToEnd();
                            Check(query.Contains("<d:allprop/>"), "Request all properties for Nutstore version tags");
                        }
                        if (!exists)
                            Reply(response, 404);
                        else
                            Reply(response, 207, "<d:multistatus xmlns:d=\"DAV:\">" + Href(Folder, "\"folder\"") +
                                (Hidden ? "" : Href(Folder + DeviceB + ".json", Redirect ? "\"new\"" : ListedTag,
                                    ListedModified, ListedLength)) +
                                Href(Folder + "nested/" + Task + ".json", "\"nested\"") +
                                Href("https://example.invalid" + Folder + Orphan + ".json", "\"foreign\"") +
                                (own == null ? "" : Href(Folder + DeviceA + ".json", "\"mine\"", null,
                                    Encoding.UTF8.GetByteCount(own).ToString(System.Globalization.CultureInfo.InvariantCulture))) +
                                "</d:multistatus>");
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
                        else if (path == Folder + DeviceB + ".json" && !MissingOnGet)
                        {
                            if (GetTag != null) response.Headers["ETag"] = GetTag;
                            if (GetModified != null) response.Headers["Last-Modified"] = GetModified;
                            Reply(response, 200, Remote);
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
                        if (ConfirmUpload) response.Headers["ETag"] = "\"mine\"";
                        Reply(response, PutStatus);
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
            DateTime now = DateTime.UtcNow;
            var sync = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password", () => now);
            dav.ListedTag = "old";
            var pulled = sync.Pull(Snapshot(), null, null, DeviceA);
            Check(pulled.NeedsPublish && dav.Mkcols == 1 && dav.Gets == 1 && dav.Puts == 0,
                "Pull creates WebDAV folder, validates hrefs, and does not PUT");
            Check(sync.Publish(DeviceA, pulled.Document) == null, "PUT without validator cannot confirm a version");
            var repeated = sync.Pull(pulled.Snapshot, pulled.Snapshot, pulled.Document, DeviceA);
            Check(!repeated.NeedsPublish && dav.Puts == 1 && dav.Gets == 2, "Repeated pull reuses peer ETag");
            now = now.AddDays(1);
            sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA);
            Check(dav.Gets == 2, "Strong ETags tolerate quoting differences and do not expire");
            dav.Redirect = true;
            bool failed = false;
            try { sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA); }
            catch (IOException) { failed = true; }
            Check(failed && dav.CheckRedirect == 0 && dav.Gets == 3 && dav.Puts == 1, "ETag changes bypass cache and redirects are refused");
            dav.Redirect = false;
            sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA);
            Check(dav.Gets == 4, "An unsuccessful GET is retried");
            sync.Publish(DeviceA, pulled.Document);
            sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA);
            Check(dav.Gets == 5 && dav.Puts == 2, "Successful PUT invalidates the local device entry");
            dav.ConfirmUpload = true;
            var receipt = sync.Publish(DeviceA, pulled.Document);
            Check(receipt != null, "Strong PUT validator must be available for the checkpoint");
            pulled.VerifiedFiles.Add(receipt.Key, receipt.ConfirmedAt);
            var reopened = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password", () => now.AddDays(1));
            var afterPut = reopened.Pull(pulled.Snapshot, pulled.Snapshot, pulled.Document, DeviceA, true, pulled.VerifiedFiles);
            Check(dav.Gets == 5 && !afterPut.NeedsPublish, "Restart just after a confirmed upload must not re-download it");
            var confirmed = sync.Pull(repeated.Snapshot, repeated.Snapshot, repeated.Document, DeviceA);
            Check(dav.Gets == 5 && dav.Puts == 3 && !confirmed.NeedsPublish, "Confirmed PUT skips the self-download");
            var fresh = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password", () => now.AddDays(7));
            var later = fresh.Pull(confirmed.Snapshot, confirmed.Snapshot, confirmed.Document, DeviceA, true, confirmed.VerifiedFiles);
            Check(dav.Gets == 5 && !later.NeedsPublish, "Unchanged versions survive a week and a restart");
            dav.PutStatus = 202;
            bool unconfirmed = false;
            try { sync.Publish(DeviceA, pulled.Document); }
            catch (IOException) { unconfirmed = true; }
            Check(unconfirmed, "An accepted but incomplete PUT must not confirm the upload");
        }
    }

    private const string Earlier = "Wed, 21 Oct 2015 07:28:00 GMT";
    private const string Later = "Wed, 21 Oct 2015 07:28:01 GMT";

    private static void MetadataCacheTest()
    {
        string first = Merge(Snapshot(Item(Task, "甲")), device: DeviceB).Document;
        string second = Merge(Snapshot(Item(Task, "乙")), device: DeviceB).Document;
        string longer = Merge(Snapshot(Item(Task, "丙丙")), device: DeviceB).Document;
        using (var dav = new Dav(first))
        {
            DateTime now = DateTime.UtcNow;
            var sync = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password", () => now);
            Func<string> read = () => sync.Pull(Snapshot(), null, null, DeviceA).Snapshot;
            dav.SetMetadata(first, Earlier);
            dav.GetTag = "\"only-on-get\"";
            for (int i = 0; i < 6; i++) Check(read().Contains("甲"), "Return the cached document");
            Check(dav.Gets == 1, "Repeated DAV polls without a listed ETag only download once");
            dav.SetMetadata(second, Earlier);
            now = now.AddMinutes(359);
            Check(read().Contains("甲") && dav.Gets == 1, "Same-size edit in one second can look unchanged");
            now = now.AddMinutes(1);
            Check(read().Contains("乙") && dav.Gets == 2, "Six hours since GET forces a refresh despite intervening hits");
            dav.SetMetadata(first, Later);
            Check(read().Contains("甲") && dav.Gets == 3, "Timestamp change invalidates a same-size file");
            dav.SetMetadata(longer, Later);
            Check(read().Contains("丙丙") && dav.Gets == 4, "Size change invalidates a file within the same second");
            dav.Hidden = true;
            Check(!read().Contains("丙丙"), "Omit a deleted file");
            dav.Hidden = false;
            Check(read().Contains("丙丙") && dav.Gets == 5, "Reappearing file is downloaded again");
            dav.SetMetadata(second, Later);
            dav.MissingOnGet = true;
            Check(!read().Contains("乙") && dav.Gets == 6, "File may disappear between listing and GET");
            dav.MissingOnGet = false;
            Check(read().Contains("乙") && dav.Gets == 7, "Retry after GET 404");
            now = now.AddMinutes(-1);
            Check(read().Contains("乙") && dav.Gets == 8, "Clock rollback invalidates metadata");
            var saved = sync.Pull(Snapshot(), null, null, DeviceA);
            Func<DeskSync> restart = () => new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password", () => now);
            var restored = restart().Pull(saved.Snapshot, saved.Snapshot, saved.Document, DeviceA, true, saved.VerifiedFiles);
            Check(restored.Snapshot == saved.Snapshot && dav.Gets == 8, "Restart reuses already merged peer data");
            restart().Pull(saved.Snapshot, saved.Snapshot, saved.Document, DeviceA, false, saved.VerifiedFiles);
            Check(dav.Gets == 9, "Account switch does not trust old metadata");
            now = now.AddHours(6);
            restart().Pull(saved.Snapshot, saved.Snapshot, saved.Document, DeviceA, true, saved.VerifiedFiles);
            Check(dav.Gets == 10, "Restart does not extend metadata lifetime");
        }
    }

    private static void UnreliableMetadataTest()
    {
        string document = Merge(Snapshot(Item(Task, "测试")), device: DeviceB).Document;
        using (var dav = new Dav(document))
        {
            var sync = new DeskSync(dav.Base, "sync@example.invalid", "fake-app-password");
            Action<string> expectMiss = reason =>
            {
                int start = dav.Gets;
                sync.Pull(Snapshot(), null, null, DeviceA);
                sync.Pull(Snapshot(), null, null, DeviceA);
                Check(dav.Gets == start + 2, reason);
            };
            dav.GetTag = "\"raced\"";
            expectMiss("A GET racing the listed ETag cannot be reused under the old tag");
            dav.ListedTag = dav.GetTag = "W/\"weak\"";
            expectMiss("A weak ETag alone cannot identify a document");
            dav.SetMetadata(document, Earlier);
            dav.ListedLength = null;
            expectMiss("Missing length");
            dav.ListedLength = "-1";
            expectMiss("Negative length");
            dav.ListedLength = "1";
            expectMiss("GET length disagrees with PROPFIND");
            dav.SetMetadata(document, Earlier);
            dav.ListedModified = "invalid";
            expectMiss("Malformed modification time");
            dav.ListedModified = null;
            expectMiss("Missing modification time");
            dav.ListedModified = Later;
            expectMiss("GET Last-Modified disagrees with PROPFIND");
            dav.SetMetadata(document, Earlier);
            dav.GetModified = null;
            dav.ListedTag = dav.GetTag = "W/\"weak\"";
            int before = dav.Gets;
            sync.Pull(Snapshot(), null, null, DeviceA);
            sync.Pull(Snapshot(), null, null, DeviceA);
            Check(dav.Gets == before + 1, "A weak ETag does not prevent valid metadata reuse");
            dav.SetMetadata(new string(' ', Encoding.UTF8.GetByteCount(document) - 2) + "{}", Later);
            bool rejected = false;
            try { sync.Pull(Snapshot(), null, null, DeviceA); }
            catch (InvalidDataException) { rejected = true; }
            dav.Remote = document;
            Check(rejected && sync.Pull(Snapshot(), null, null, DeviceA).Snapshot.Contains("测试") &&
                dav.Gets == before + 3, "A malformed document cannot poison retries with identical metadata");
            dav.SetMetadata(document, "Sun, 06 Dec 2026 10:00:00 GMT");
            dav.ListedTag = dav.GetTag = "\"strong\"";
            sync.Pull(Snapshot(), null, null, DeviceA);
            dav.ListedTag = dav.GetTag = null;
            dav.ListedModified = "Sun, 6 Dec 2026 10:00:00 GMT";
            sync.Pull(Snapshot(), null, null, DeviceA);
            Check(dav.Gets == before + 5, "Recheck once when a strong validator disappears");
            sync.Pull(Snapshot(), null, null, DeviceA);
            Check(dav.Gets == before + 5, "Accept equivalent one-digit and two-digit days");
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
        MetadataCacheTest();
        UnreliableMetadataTest();
        Console.WriteLine("PASS merge, conflicts, rebuild, WebDAV transport and metadata cache");
    }
}
