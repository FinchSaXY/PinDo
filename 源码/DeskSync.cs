using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;

namespace DeskCard
{
    internal sealed class DeskSyncResult
    {
        internal string Snapshot;
        internal string Document;
        internal int Conflicts;
        internal bool NeedsPublish;
        internal Dictionary<string, long> VerifiedFiles;
    }

    internal sealed class DeskSync
    {
        private const string Root = "root";
        private const string TaskPrefix = "task:";
        private const string OrderPrefix = "order:";
        private const string Colors = "colors";
        private const string Statuses = "statuses";
        private static readonly string[] Profiles = { Colors, Statuses };
        private static readonly object[] EmptyArray = new object[0];
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        // Nutstore returns getetag for allprop, but omits it for an explicit getetag request.
        private static readonly byte[] ListingRequest = Utf8.GetBytes(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
            "<d:propfind xmlns:d=\"DAV:\"><d:allprop/></d:propfind>");
        private static readonly TimeSpan MetadataLifetime = TimeSpan.FromHours(6);

        private sealed class Revision
        {
            internal string Writer;
            internal SortedDictionary<string, long> Clock;
            internal object Value;
        }

        private sealed class FileProperties
        {
            internal string Etag;
            internal DateTime? Modified;
            internal long? Length;

            internal bool HasMetadata { get { return Modified.HasValue && Length.HasValue; } }

            internal string MetadataKey(string device)
            {
                if (Etag != null)
                    return string.Format(CultureInfo.InvariantCulture, "{0}/etag/{1}/{2}", device, Length ?? -1, Etag);
                if (!HasMetadata) return null;
                return string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", device, Modified.Value.Ticks, Length.Value);
            }
        }

        private sealed class RemoteFile
        {
            internal FileProperties Properties;
            internal string Document;
            internal DateTime DownloadedUtc;

            internal bool Matches(FileProperties listed, DateTime now)
            {
                if (listed.Etag != null || Properties.Etag != null)
                    return listed.Etag != null && listed.Etag == Properties.Etag &&
                        (!listed.Length.HasValue || !Properties.Length.HasValue || listed.Length == Properties.Length);
                // DAV timestamps can have one-second precision. Bound missed same-size edits,
                // measuring from the GET itself, never from a later cache hit.
                return listed.HasMetadata && listed.Modified == Properties.Modified && listed.Length == Properties.Length &&
                    now >= DownloadedUtc && now - DownloadedUtc < MetadataLifetime;
            }
        }

        private readonly Uri folder;
        private readonly string authorization;
        private readonly Func<DateTime> utcNow;
        private readonly Dictionary<string, RemoteFile> cache = new Dictionary<string, RemoteFile>(StringComparer.Ordinal);

        internal DeskSync(Uri baseUri, string email, string appPassword, Func<DateTime> utcNow = null)
        {
            if (baseUri == null || !baseUri.IsAbsoluteUri || baseUri.UserInfo.Length != 0 ||
                baseUri.Query.Length != 0 || baseUri.Fragment.Length != 0 ||
                (baseUri.Scheme != Uri.UriSchemeHttps && !(baseUri.Scheme == Uri.UriSchemeHttp && baseUri.IsLoopback)))
                throw new ArgumentException("同步服务地址无效。", "baseUri");
            if (String.IsNullOrEmpty(email) || email.Contains(":"))
                throw new ArgumentException("坚果云账号无效。", "email");
            if (String.IsNullOrEmpty(appPassword))
                throw new ArgumentException("坚果云应用密码不能为空。", "appPassword");

            folder = new Uri(baseUri.AbsoluteUri.TrimEnd('/') + "/DeskCardSync-v1/");
            this.utcNow = utcNow ?? (() => DateTime.UtcNow);
            authorization = "Basic " + Convert.ToBase64String(Utf8.GetBytes(email + ":" + appPassword));
            if (folder.Scheme == Uri.UriSchemeHttps)
            {
                // Preserve OS-selected protocols on current .NET, and support TLS 1.2 on older defaults.
                const SecurityProtocolType tls12 = (SecurityProtocolType)3072;
                const SecurityProtocolType tls13 = (SecurityProtocolType)12288;
                SecurityProtocolType protocols = ServicePointManager.SecurityProtocol;
                if (protocols != 0 && (protocols & (tls12 | tls13)) == 0)
                    ServicePointManager.SecurityProtocol = tls12;
            }
        }

        internal DeskSyncResult Pull(string local, string baseline, string document, string device, bool sameAccount = true,
            Dictionary<string, long> verifiedFiles = null)
        {
            var state = PrepareLocal(local, baseline, document, device, sameAccount);
            var verified = new Dictionary<string, long>(StringComparer.Ordinal);
            var heads = DownloadHeads(device, document, sameAccount && document != null ? verifiedFiles : null, verified);
            var result = MergeHeads(state, device, heads);
            // A pending PUT means the local document does not yet describe our remote file.
            if (result.NeedsPublish)
                foreach (string key in verified.Keys.Where(k => k.StartsWith(device + "/", StringComparison.Ordinal)).ToArray())
                    verified.Remove(key);
            result.VerifiedFiles = verified;
            return result;
        }

        internal sealed class UploadReceipt
        {
            internal readonly string Key;
            internal readonly long ConfirmedAt;

            internal UploadReceipt(string key, long confirmedAt)
            {
                Key = key;
                ConfirmedAt = confirmedAt;
            }
        }

        internal UploadReceipt Publish(string device, string document)
        {
            RequireId(device);
            ReadDocument(document);
            var body = Utf8.GetBytes(document);
            using (var response = OpenResponse("PUT", DeviceUri(device), body, "application/json; charset=utf-8"))
            {
                RequireSuccess(response);
                cache.Remove(device);
                if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.Created &&
                    response.StatusCode != HttpStatusCode.NoContent)
                    throw new IOException("坚果云未确认保存，请稍后重新同步。");
                // Only trust the bytes we sent when the server confirms the stored version.
                string tag = StrongEtag(response.Headers[HttpResponseHeader.ETag]);
                if (tag == null) return null;
                var receipt = new FileProperties { Etag = tag, Length = body.Length };
                var now = utcNow();
                cache[device] = new RemoteFile { Properties = receipt, Document = document, DownloadedUtc = now };
                return new UploadReceipt(receipt.MetadataKey(device), now.Ticks);
            }
        }

        internal static DeskSyncResult Merge(string local, string baseline, string document, string device,
            IDictionary<string, string> heads, bool sameAccount = true)
        {
            return MergeHeads(PrepareLocal(local, baseline, document, device, sameAccount), device, heads);
        }

        internal static string[] ConflictKeys(string document)
        {
            return ReadDocument(document).Where(record => HasConflict(record.Key, record.Value)).Select(record => record.Key).ToArray();
        }

        internal static DeskSyncResult Resolve(string document, string device, string recordKey, string writer)
        {
            RequireId(device);
            RequireId(writer);
            var state = ReadDocument(document);
            List<Revision> revisions;
            if (!state.TryGetValue(recordKey, out revisions) || !HasConflict(recordKey, revisions))
                throw new InvalidDataException("此同步记录已没有待处理的冲突。");
            revisions.Sort(CompareRevisions);
            var selected = revisions.FirstOrDefault(revision => revision.Writer == writer);
            if (selected == null)
                throw new InvalidDataException("找不到选中的同步版本。");
            RecordChange(state, recordKey, device, selected.Value);
            return BuildResult(state, null);
        }

        private static SortedDictionary<string, List<Revision>> PrepareLocal(string local, string baseline, string document,
            string device, bool sameAccount)
        {
            RequireId(device);
            var state = document == null ? NewDocument() : ReadDocument(document);
            var current = ReadSnapshot(local);
            var previous = baseline == null ? new Dictionary<string, object>(StringComparer.Ordinal) : ReadSnapshot(baseline);
            foreach (string key in current.Keys.Union(previous.Keys, StringComparer.Ordinal))
            {
                object before;
                object after;
                bool hadValue = previous.TryGetValue(key, out before);
                bool hasValue = current.TryGetValue(key, out after);
                // The current list came from a different account. Missing entries are
                // not deliberate deletions from the account we are returning to.
                if (!sameAccount && !hasValue) continue;
                if (!hasValue && key.StartsWith(OrderPrefix, StringComparison.Ordinal))
                {
                    string parent = key.Substring(OrderPrefix.Length);
                    if (parent != Root && !current.ContainsKey(TaskPrefix + parent))
                        continue;
                    after = EmptyArray;
                }

                if (key == Colors || key == Statuses)
                {
                    if ((!sameAccount || !hadValue || IsEmptyProfile(before)) && IsEmptyProfile(after))
                        continue;
                }
                if (hadValue && Equivalent(before, after))
                    continue;

                RecordChange(state, key, device, after);
            }
            return state;
        }

        private static void RecordChange(SortedDictionary<string, List<Revision>> state, string key, string device, object value)
        {
            var clock = new SortedDictionary<string, long>(StringComparer.Ordinal);
            List<Revision> revisions;
            if (state.TryGetValue(key, out revisions))
            {
                foreach (var revision in revisions)
                    foreach (var count in revision.Clock)
                        if (count.Value > Counter(clock, count.Key))
                            clock[count.Key] = count.Value;
            }
            clock[device] = checked(Counter(clock, device) + 1);
            state[key] = new List<Revision> { new Revision { Writer = device, Clock = clock, Value = value } };
        }

        private static DeskSyncResult MergeHeads(SortedDictionary<string, List<Revision>> state, string device,
            IDictionary<string, string> heads)
        {
            SortedDictionary<string, List<Revision>> advertised = null;
            foreach (var head in heads)
            {
                RequireId(head.Key);
                var incoming = ReadDocument(head.Value);
                if (head.Key == device)
                    advertised = incoming;
                foreach (var record in incoming)
                    foreach (var revision in record.Value)
                        AddRevision(state, record.Key, revision);
            }
            return BuildResult(state, advertised);
        }

        private static DeskSyncResult BuildResult(SortedDictionary<string, List<Revision>> state,
            SortedDictionary<string, List<Revision>> advertised)
        {
            var displayed = new Dictionary<string, object>(StringComparer.Ordinal);
            int conflicts = 0;
            foreach (var record in state)
            {
                record.Value.Sort(CompareRevisions);
                var selected = record.Value.FirstOrDefault(revision => revision.Value != null) ?? record.Value[0];
                displayed.Add(record.Key, selected.Value);
                if (HasConflict(record.Key, record.Value))
                    conflicts++;
            }

            return new DeskSyncResult
            {
                Snapshot = RebuildSnapshot(displayed),
                Document = WriteDocument(state),
                Conflicts = conflicts,
                NeedsPublish = advertised == null || !SameDocument(state, advertised)
            };
        }

        private static bool HasConflict(string key, List<Revision> versions)
        {
            if (versions.Count < 2) return false;
            if (!key.StartsWith(OrderPrefix, StringComparison.Ordinal) || versions.Any(version => version.Value == null))
                return versions.Skip(1).Any(revision => !Equivalent(revision.Value, versions[0].Value));

            // Independent additions and removals change list membership. Only an
            // inversion of two shared IDs needs the user's choice of order.
            for (int i = 0; i < versions.Count - 1; i++)
            {
                var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (string id in (object[])versions[i].Value)
                    if (!ranks.ContainsKey(id)) ranks[id] = ranks.Count;
                for (int j = i + 1; j < versions.Count; j++)
                {
                    int previous = -1;
                    foreach (string id in (object[])versions[j].Value)
                    {
                        int rank;
                        if (!ranks.TryGetValue(id, out rank)) continue;
                        if (rank < previous) return true;
                        previous = rank;
                    }
                }
            }
            return false;
        }

        private static SortedDictionary<string, List<Revision>> NewDocument()
        {
            return new SortedDictionary<string, List<Revision>>(StringComparer.Ordinal);
        }

        private static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue, RecursionLimit = 160 };
        }

        private static Dictionary<string, object> ReadObject(string json)
        {
            if (String.IsNullOrWhiteSpace(json))
                throw InvalidData();
            Dictionary<string, object> result;
            try
            {
                result = Json().DeserializeObject(json.TrimStart('\ufeff')) as Dictionary<string, object>;
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException("同步数据不是有效的 JSON。", ex);
            }
            if (result == null)
                throw InvalidData();
            return result;
        }

        private static InvalidDataException InvalidData()
        {
            return new InvalidDataException("同步数据格式无效。");
        }

        private static object Required(Dictionary<string, object> fields, string key)
        {
            object value;
            if (!fields.TryGetValue(key, out value))
                throw InvalidData();
            return value;
        }

        private static bool IsId(string id)
        {
            Guid parsed;
            return Guid.TryParseExact(id, "D", out parsed) && parsed != Guid.Empty && id == parsed.ToString("D");
        }

        private static string RequireId(string id)
        {
            if (!IsId(id))
                throw InvalidData();
            return id;
        }

        private static Dictionary<string, object> ReadSnapshot(string json)
        {
            var snapshot = ReadObject(json);
            var tasks = Required(snapshot, "tasks") as object[];
            if (tasks == null)
                throw InvalidData();
            var records = new Dictionary<string, object>(StringComparer.Ordinal);
            ReadTasks(tasks, null, records);
            foreach (string key in Profiles)
            {
                var profile = Required(snapshot, key) as Dictionary<string, object>;
                if (profile == null)
                    throw InvalidData();
                records.Add(key, profile);
            }
            return records;
        }

        private static void ReadTasks(object[] tasks, string parent, Dictionary<string, object> records)
        {
            var order = new List<object>();
            foreach (object task in tasks)
            {
                var properties = task as Dictionary<string, object>;
                if (properties == null)
                    throw InvalidData();
                string id = RequireId(Required(properties, "Id") as string);
                if (records.ContainsKey(TaskPrefix + id))
                    throw InvalidData();

                object steps;
                properties.TryGetValue("Steps", out steps);
                if (steps != null && !(steps is object[]))
                    throw InvalidData();
                properties.Remove("Steps");
                records.Add(TaskPrefix + id, new Dictionary<string, object> { { "parent", parent }, { "task", properties } });
                order.Add(id);
                if (steps != null)
                    ReadTasks((object[])steps, id, records);
            }
            if (order.Count != 0)
                records.Add(OrderPrefix + (parent ?? Root), order.ToArray());
        }

        private static bool IsEmptyProfile(object value)
        {
            var profile = value as Dictionary<string, object>;
            return profile == null || profile.Values.All(entry => entry == null ||
                (entry is object[] && ((object[])entry).Length == 0) ||
                (entry is Dictionary<string, object> && ((Dictionary<string, object>)entry).Count == 0));
        }

        private static SortedDictionary<string, List<Revision>> ReadDocument(string json)
        {
            var document = ReadObject(json);
            var records = Required(document, "records") as Dictionary<string, object>;
            if (!Equivalent(Required(document, "version"), 1) || records == null)
                throw InvalidData();

            var result = NewDocument();
            foreach (var record in records)
            {
                string key = record.Key;
                if (key.StartsWith(TaskPrefix, StringComparison.Ordinal))
                    RequireId(key.Substring(TaskPrefix.Length));
                else if (key.StartsWith(OrderPrefix, StringComparison.Ordinal) && key != OrderPrefix + Root)
                    RequireId(key.Substring(OrderPrefix.Length));
                else if (key != Colors && key != Statuses && key != OrderPrefix + Root)
                    throw InvalidData();

                var versions = record.Value as object[];
                if (versions == null || versions.Length == 0)
                    throw InvalidData();
                foreach (object version in versions)
                    AddRevision(result, key, ReadRevision(key, version));
            }
            return result;
        }

        private static Revision ReadRevision(string key, object value)
        {
            var fields = value as Dictionary<string, object>;
            if (fields == null)
                throw InvalidData();
            string writer = RequireId(Required(fields, "writer") as string);
            var counters = Required(fields, "clock") as Dictionary<string, object>;
            if (counters == null || !counters.ContainsKey(writer))
                throw InvalidData();
            var clock = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var count in counters)
            {
                long positive;
                if (!IsNumber(count.Value) || !Int64.TryParse(Convert.ToString(count.Value, CultureInfo.InvariantCulture),
                    NumberStyles.None, CultureInfo.InvariantCulture, out positive) || positive <= 0)
                    throw InvalidData();
                clock.Add(RequireId(count.Key), positive);
            }
            object payload = Required(fields, "value");
            ValidatePayload(key, payload);
            return new Revision { Writer = writer, Clock = clock, Value = payload };
        }

        private static void ValidatePayload(string key, object value)
        {
            if (value == null)
                return;
            if (key.StartsWith(OrderPrefix, StringComparison.Ordinal))
            {
                var order = value as object[];
                if (order == null || order.Any(id => !IsId(id as string)))
                    throw InvalidData();
                return;
            }
            var fields = value as Dictionary<string, object>;
            if (fields == null)
                throw InvalidData();
            if (key.StartsWith(TaskPrefix, StringComparison.Ordinal))
            {
                object parent = Required(fields, "parent");
                var task = Required(fields, "task") as Dictionary<string, object>;
                if ((parent != null && !IsId(parent as string)) || task == null ||
                    !Equals(Required(task, "Id"), key.Substring(TaskPrefix.Length)) || task.ContainsKey("Steps"))
                    throw InvalidData();
            }
        }

        private static void AddRevision(SortedDictionary<string, List<Revision>> state, string key, Revision candidate)
        {
            List<Revision> versions;
            if (!state.TryGetValue(key, out versions))
            {
                state.Add(key, new List<Revision> { candidate });
                return;
            }
            foreach (var existing in versions)
            {
                if (SameClock(existing.Clock, candidate.Clock))
                {
                    if (existing.Writer != candidate.Writer || !Equivalent(existing.Value, candidate.Value))
                        throw new InvalidDataException("同步记录包含相同时钟的不同版本。");
                    return;
                }
            }
            if (versions.Any(existing => Dominates(existing, candidate)))
                return;
            versions.RemoveAll(existing => Dominates(candidate, existing));
            versions.Add(candidate);
        }

        private static bool Dominates(Revision candidate, Revision other)
        {
            return candidate.Clock.Count >= other.Clock.Count &&
                other.Clock.All(count => Counter(candidate.Clock, count.Key) >= count.Value) &&
                !SameClock(candidate.Clock, other.Clock);
        }

        private static bool SameClock(SortedDictionary<string, long> left, SortedDictionary<string, long> right)
        {
            return left.Count == right.Count && left.SequenceEqual(right);
        }

        private static long Counter(SortedDictionary<string, long> clock, string device)
        {
            long count;
            return clock.TryGetValue(device, out count) ? count : 0;
        }

        private static int CompareRevisions(Revision left, Revision right)
        {
            int writer = StringComparer.Ordinal.Compare(left.Writer, right.Writer);
            if (writer != 0)
                return writer;
            foreach (string device in left.Clock.Keys.Union(right.Clock.Keys, StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal))
            {
                int count = Counter(right.Clock, device).CompareTo(Counter(left.Clock, device));
                if (count != 0)
                    return count;
            }
            return 0;
        }

        private static bool Equivalent(object left, object right)
        {
            if (Object.ReferenceEquals(left, right))
                return true;
            if (left == null || right == null)
                return false;
            var leftFields = left as Dictionary<string, object>;
            var rightFields = right as Dictionary<string, object>;
            if (leftFields != null || rightFields != null)
                return leftFields != null && rightFields != null && leftFields.Count == rightFields.Count &&
                    leftFields.All(field => rightFields.ContainsKey(field.Key) && Equivalent(field.Value, rightFields[field.Key]));
            var leftList = left as object[];
            var rightList = right as object[];
            if (leftList != null || rightList != null)
                return leftList != null && rightList != null && leftList.Length == rightList.Length &&
                    !leftList.Where((value, index) => !Equivalent(value, rightList[index])).Any();
            if (IsNumber(left) && IsNumber(right))
            {
                decimal leftDecimal;
                decimal rightDecimal;
                string leftNumber = Convert.ToString(left, CultureInfo.InvariantCulture);
                string rightNumber = Convert.ToString(right, CultureInfo.InvariantCulture);
                if (Decimal.TryParse(leftNumber, NumberStyles.Float, CultureInfo.InvariantCulture, out leftDecimal) &&
                    Decimal.TryParse(rightNumber, NumberStyles.Float, CultureInfo.InvariantCulture, out rightDecimal))
                    return leftDecimal == rightDecimal && (leftDecimal != 0 || leftNumber == rightNumber ||
                        (Convert.ToDouble(left, CultureInfo.InvariantCulture) == 0 && Convert.ToDouble(right, CultureInfo.InvariantCulture) == 0));
            }
            return Object.Equals(left, right);
        }

        private static bool IsNumber(object value)
        {
            return value is int || value is long || value is decimal || value is double;
        }

        private static bool SameDocument(SortedDictionary<string, List<Revision>> left,
            SortedDictionary<string, List<Revision>> right)
        {
            if (left.Count != right.Count)
                return false;
            foreach (var record in left)
            {
                List<Revision> other;
                if (!right.TryGetValue(record.Key, out other) || record.Value.Count != other.Count)
                    return false;
                if (record.Value.Any(revision => !other.Any(candidate => candidate.Writer == revision.Writer &&
                    SameClock(candidate.Clock, revision.Clock) && Equivalent(candidate.Value, revision.Value))))
                    return false;
            }
            return true;
        }

        private static string WriteDocument(SortedDictionary<string, List<Revision>> document)
        {
            var records = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var record in document)
                records.Add(record.Key, record.Value.Select(revision => new Dictionary<string, object>
                {
                    { "writer", revision.Writer }, { "clock", revision.Clock }, { "value", revision.Value }
                }).ToArray());
            return Json().Serialize(new Dictionary<string, object> { { "version", 1 }, { "records", records } });
        }

        private static string RebuildSnapshot(Dictionary<string, object> records)
        {
            var parents = new Dictionary<string, string>(StringComparer.Ordinal);
            var tasks = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal);
            foreach (var record in records)
            {
                if (record.Value == null || !record.Key.StartsWith(TaskPrefix, StringComparison.Ordinal))
                    continue;
                string id = record.Key.Substring(TaskPrefix.Length);
                var value = (Dictionary<string, object>)record.Value;
                parents.Add(id, value["parent"] as string);
                tasks.Add(id, new Dictionary<string, object>((Dictionary<string, object>)value["task"], StringComparer.Ordinal));
            }
            NormalizeParents(parents);

            var groups = new Dictionary<string, List<object>>(StringComparer.Ordinal);
            foreach (var group in parents.GroupBy(entry => entry.Value ?? Root, entry => entry.Key, StringComparer.Ordinal))
            {
                var remaining = new SortedSet<string>(group, StringComparer.Ordinal);
                object preferred;
                records.TryGetValue(OrderPrefix + group.Key, out preferred);
                var ordered = new List<object>();
                foreach (string id in (preferred as object[]) ?? EmptyArray)
                    if (remaining.Remove(id))
                        ordered.Add(tasks[id]);
                foreach (string id in remaining)
                    ordered.Add(tasks[id]);
                groups.Add(group.Key, ordered);
            }
            foreach (var task in tasks)
                task.Value["Steps"] = GroupOrEmpty(groups, task.Key);

            var snapshot = new Dictionary<string, object> { { "tasks", GroupOrEmpty(groups, Root) } };
            foreach (string profile in Profiles)
            {
                object value;
                records.TryGetValue(profile, out value);
                snapshot.Add(profile, value ?? new Dictionary<string, object>());
            }
            return Json().Serialize(snapshot);
        }

        private static IList<object> GroupOrEmpty(Dictionary<string, List<object>> groups, string parent)
        {
            List<object> children;
            return groups.TryGetValue(parent, out children) ? (IList<object>)children : EmptyArray;
        }

        private static void NormalizeParents(Dictionary<string, string> parents)
        {
            var resolved = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in parents.Keys.ToArray())
            {
                if (resolved.Contains(id))
                    continue;
                var path = new List<string>();
                var visited = new Dictionary<string, int>(StringComparer.Ordinal);
                string current = id;
                while (current != null && !resolved.Contains(current))
                {
                    int first;
                    if (visited.TryGetValue(current, out first))
                    {
                        for (int index = first; index < path.Count; index++)
                            parents[path[index]] = null;
                        break;
                    }

                    visited.Add(current, path.Count);
                    path.Add(current);
                    string parent = parents[current];
                    if (parent != null && !parents.ContainsKey(parent))
                        parents[current] = parent = null;
                    current = parent;
                }
                resolved.UnionWith(path);
            }
        }

        private IDictionary<string, string> DownloadHeads(string device, string document,
            Dictionary<string, long> previous, Dictionary<string, long> verified)
        {
            var files = ListFiles();
            if (files == null)
            {
                cache.Clear();
                previous = null;
                using (var response = OpenResponse("MKCOL", new Uri(folder.AbsoluteUri.TrimEnd('/')), null, null))
                    if (response.StatusCode != HttpStatusCode.MethodNotAllowed)
                        RequireSuccess(response);
                files = ListFiles();
                if (files == null)
                    throw new IOException("无法创建坚果云同步目录。");
            }

            foreach (string removed in cache.Keys.Except(files.Keys, StringComparer.Ordinal).ToArray())
                cache.Remove(removed);
            var documents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in files)
            {
                RemoteFile cached;
                DateTime started = utcNow();
                string key = file.Value.MetadataKey(file.Key);
                if (cache.TryGetValue(file.Key, out cached) && cached.Matches(file.Value, started))
                {
                    documents.Add(file.Key, cached.Document);
                    if (key != null) verified[key] = cached.DownloadedUtc.Ticks;
                    continue;
                }
                // After a restart the checkpoint already includes all merged peer revisions.
                // Reuse only its metadata, never store a second copy of the remote notes.
                long fetched;
                if (cached == null && previous != null && key != null && previous.TryGetValue(key, out fetched) &&
                    fetched > 0 && (file.Value.Etag != null ||
                        (started.Ticks >= fetched && started.Ticks - fetched < MetadataLifetime.Ticks)))
                {
                    verified[key] = fetched;
                    if (file.Key == device) documents.Add(device, document);
                    continue;
                }
                cache.Remove(file.Key);
                using (var response = OpenResponse("GET", DeviceUri(file.Key), null, null))
                {
                    if (response.StatusCode == HttpStatusCode.NotFound)
                        continue;
                    RequireSuccess(response);
                    using (var reader = new StreamReader(response.GetResponseStream(), Utf8, false))
                    {
                        string received = reader.ReadToEnd();
                        documents.Add(file.Key, received);
                        int length = Utf8.GetByteCount(received);
                        if (response.ContentLength >= 0 && response.ContentLength != length)
                            throw new IOException("坚果云同步文件下载不完整。");
                        if (CanCache(file.Value, response, length))
                        {
                            // A corrupt document must not poison subsequent retries.
                            ReadDocument(received);
                            cache[file.Key] = new RemoteFile { Properties = file.Value, Document = received, DownloadedUtc = started };
                            if (key != null) verified[key] = started.Ticks;
                        }
                    }
                }
            }
            return documents;
        }

        private static bool CanCache(FileProperties listed, HttpWebResponse response, int length)
        {
            // The GET may race the listing. Never associate its bytes with stale properties.
            if (listed.Length.HasValue && listed.Length != length)
                return false;
            string modified = response.Headers[HttpResponseHeader.LastModified];
            if (listed.Modified.HasValue && modified != null && ParseModified(modified) != listed.Modified)
                return false;
            string etag = response.Headers[HttpResponseHeader.ETag];
            if (listed.Etag != null && etag != null && listed.Etag != StrongEtag(etag))
                return false;
            return listed.Etag != null || listed.HasMetadata;
        }

        private static string StrongEtag(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string tag = value.Trim();
            if (Regex.IsMatch(tag, "^[A-Za-z0-9._+~:=-]+$")) return tag;
            if (tag.Length < 3 || tag[0] != '"' || tag[tag.Length - 1] != '"') return null;
            tag = tag.Substring(1, tag.Length - 2);
            return tag.Any(c => c <= ' ' || c == '"' || c == 127 || c > 255) ? null : tag;
        }

        private static DateTime? ParseModified(string value)
        {
            DateTime modified;
            return DateTime.TryParseExact(value.Trim(), "ddd, d MMM yyyy HH:mm:ss 'GMT'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out modified) ? modified : (DateTime?)null;
        }

        private Dictionary<string, FileProperties> ListFiles()
        {
            using (var response = OpenResponse("PROPFIND", folder, ListingRequest, "application/xml; charset=utf-8"))
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return null;
                RequireSuccess(response);
                if ((int)response.StatusCode != 207)
                    throw new IOException("坚果云未返回 WebDAV 目录列表。");

                var xml = new XmlDocument { XmlResolver = null };
                using (var reader = XmlReader.Create(response.GetResponseStream(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    xml.Load(reader);
                var namespaces = new XmlNamespaceManager(xml.NameTable);
                namespaces.AddNamespace("d", "DAV:");
                if (xml.SelectSingleNode("/d:multistatus", namespaces) == null)
                    throw new IOException("坚果云返回的目录列表格式无效。");

                var files = new Dictionary<string, FileProperties>(StringComparer.Ordinal);
                foreach (XmlNode item in xml.SelectNodes("/d:multistatus/d:response", namespaces))
                {
                    XmlNode href = item.SelectSingleNode("d:href", namespaces);
                    string id = href == null ? null : DeviceFromHref(href.InnerText.Trim());
                    if (id == null)
                        continue;
                    if (files.ContainsKey(id)) throw new IOException("坚果云同步目录中有重复的文件记录。");
                    var file = new FileProperties();
                    var values = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (XmlNode properties in item.SelectNodes("d:propstat", namespaces))
                    {
                        XmlNode status = properties.SelectSingleNode("d:status", namespaces);
                        if (status == null || !IsSuccessfulStatusLine(status.InnerText)) continue;
                        foreach (XmlNode p in properties.SelectNodes(
                            "d:prop/d:getetag | d:prop/d:getlastmodified | d:prop/d:getcontentlength", namespaces))
                            values[p.LocalName] = values.ContainsKey(p.LocalName) ? "" : p.InnerText.Trim();
                    }
                    string value;
                    long bytes;
                    if (values.TryGetValue("getetag", out value)) file.Etag = StrongEtag(value);
                    if (values.TryGetValue("getlastmodified", out value)) file.Modified = ParseModified(value);
                    if (values.TryGetValue("getcontentlength", out value) &&
                        Int64.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out bytes)) file.Length = bytes;
                    files[id] = file;
                }
                return files;
            }
        }

        private static bool IsSuccessfulStatusLine(string line)
        {
            string[] tokens = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int status;
            return tokens.Length >= 2 && int.TryParse(tokens[1], out status) && status >= 200 && status < 300;
        }

        private string DeviceFromHref(string href)
        {
            Uri target;
            if (!Uri.TryCreate(folder, href, out target) || target.Scheme != folder.Scheme || target.Host != folder.Host ||
                target.Port != folder.Port || target.UserInfo.Length != 0 || target.Query.Length != 0 || target.Fragment.Length != 0 ||
                !target.AbsolutePath.StartsWith(folder.AbsolutePath, StringComparison.Ordinal))
                return null;
            string name = Uri.UnescapeDataString(target.AbsolutePath.Substring(folder.AbsolutePath.Length));
            if (!name.EndsWith(".json", StringComparison.Ordinal))
                return null;
            string id = name.Substring(0, name.Length - ".json".Length);
            return IsId(id) ? id : null;
        }

        private Uri DeviceUri(string device)
        {
            return new Uri(folder, device + ".json");
        }

        private HttpWebResponse OpenResponse(string method, Uri uri, byte[] body, string contentType)
        {
            var request = (HttpWebRequest)WebRequest.Create(uri);
            request.Method = method;
            request.AllowAutoRedirect = false;
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            request.Headers[HttpRequestHeader.Authorization] = authorization;
            request.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
            if (method == "PROPFIND")
                request.Headers["Depth"] = "1";

            try
            {
                if (body != null)
                {
                    request.ContentType = contentType;
                    request.ContentLength = body.Length;
                    using (var stream = request.GetRequestStream())
                        stream.Write(body, 0, body.Length);
                }
                if (method == "MKCOL")
                    request.ContentLength = 0;
                return (HttpWebResponse)request.GetResponse();
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response == null)
                {
                    var error = new IOException("无法连接坚果云同步服务，请检查网络后重试。", ex);
                    error.Data["Retryable"] = true;
                    throw error;
                }
                return response;
            }
        }

        private static void RequireSuccess(HttpWebResponse response)
        {
            int status = (int)response.StatusCode;
            if (status == 401 || status == 403)
                throw new IOException("坚果云拒绝访问，请检查账号和应用密码。");
            if (status == 507)
                throw new IOException("坚果云存储空间或流量额度不足，请查看账户信息。");
            if (status < 200 || status >= 300)
            {
                var error = new IOException("坚果云请求失败（HTTP " + status.ToString(CultureInfo.InvariantCulture) + "）。");
                if (status == 408 || status == 429 || (status >= 500 && status < 600))
                    error.Data["Retryable"] = true;
                throw error;
            }
        }
    }
}
