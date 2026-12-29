package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonNull;
import com.google.gson.JsonObject;
import com.google.gson.JsonPrimitive;

import org.xml.sax.Attributes;
import org.xml.sax.InputSource;
import org.xml.sax.SAXException;
import org.xml.sax.XMLReader;
import org.xml.sax.ext.DefaultHandler2;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.FilterInputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.net.URI;
import java.net.URISyntaxException;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;
import java.time.format.DateTimeParseException;
import java.time.format.ResolverStyle;
import java.util.ArrayList;
import java.util.Base64;
import java.util.HashMap;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.TreeMap;
import java.util.TreeSet;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;
import java.util.function.LongSupplier;
import java.util.regex.Pattern;

import javax.net.ssl.SSLParameters;
import javax.net.ssl.SSLSocket;
import javax.net.ssl.SSLSocketFactory;
import javax.xml.parsers.ParserConfigurationException;
import javax.xml.parsers.SAXParserFactory;

final class DriveSync {
    private static final String HOME = "https://dav.jianguoyun.com/dav/";
    private static final String FOLDER = "DeskCardSync-v1/";
    private static final String TASK = "task:";
    private static final String ORDER = "order:";
    private static final String ROOT = "root";
    private static final String COLORS = "colors";
    private static final String STATUSES = "statuses";
    private static final Pattern UUID = Pattern.compile(
            "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}");
    private static final long METADATA_TTL = TimeUnit.HOURS.toMillis(6);
    private static final DateTimeFormatter HTTP_DATE = DateTimeFormatter
            .ofPattern("EEE, d MMM uuuu HH:mm:ss 'GMT'", Locale.US).withResolverStyle(ResolverStyle.STRICT);
    // Nutstore includes opaque version tags only for allprop, not an explicit property list.
    private static final byte[] LIST = ("<?xml version=\"1.0\" encoding=\"utf-8\"?>"
            + "<d:propfind xmlns:d=\"DAV:\"><d:allprop/></d:propfind>")
            .getBytes(StandardCharsets.UTF_8);
    private static final ScheduledThreadPoolExecutor DEADLINES = new ScheduledThreadPoolExecutor(1, task -> {
        Thread timer = new Thread(task, "DeskCard-WebDAV-timeout");
        timer.setDaemon(true);
        return timer;
    });

    static {
        DEADLINES.setRemoveOnCancelPolicy(true);
    }

    private final URI directory;
    private final String authorization;
    private final LongSupplier now;
    private final Map<String, Cached> cache = new HashMap<>();
    private boolean recreatedFolder;

    DriveSync(String email, String password) {
        this(URI.create(HOME), email, password, System::currentTimeMillis);
    }

    DriveSync(URL base, String email, String password) {
        this(URI.create(base.toExternalForm()), email, password, System::currentTimeMillis);
    }

    DriveSync(URI base, String email, String password, LongSupplier now) {
        this.now = now;
        String host = base.getHost();
        boolean secure = "https".equals(base.getScheme());
        boolean loopback = "http".equals(base.getScheme())
                && ("127.0.0.1".equals(host) || "localhost".equals(host) || "[::1]".equals(host));
        if ((!secure && !loopback) || host == null || base.getUserInfo() != null
                || base.getRawQuery() != null || base.getRawFragment() != null) {
            throw new IllegalArgumentException("WebDAV 地址无效。");
        }
        if (email == null || email.isEmpty() || email.indexOf(':') >= 0) {
            throw new IllegalArgumentException("坚果云账号无效。");
        }
        if (password == null || password.isEmpty()) {
            throw new IllegalArgumentException("坚果云应用密码不能为空。");
        }
        String basePath = base.toASCIIString();
        directory = URI.create(basePath + (basePath.endsWith("/") ? "" : "/") + FOLDER);
        authorization = "Basic " + Base64.getEncoder().encodeToString(
                (email + ":" + password).getBytes(StandardCharsets.UTF_8));
    }

    static final class Result {
        final JsonObject snapshot;
        final JsonObject document;
        final int conflicts;
        final boolean needsPublish;
        final JsonObject verifiedFiles = new JsonObject();

        Result(JsonObject snapshot, JsonObject document, int conflicts, boolean needsPublish) {
            this.snapshot = snapshot;
            this.document = document;
            this.conflicts = conflicts;
            this.needsPublish = needsPublish;
        }
    }

    Result pull(JsonObject local, JsonObject baseline, JsonObject document, String device) throws IOException {
        return pull(local, baseline, document, device, true);
    }

    Result pull(JsonObject local, JsonObject baseline, JsonObject document, String device, boolean sameAccount)
            throws IOException {
        return pull(local, baseline, document, device, sameAccount, null);
    }

    Result pull(JsonObject local, JsonObject baseline, JsonObject document, String device, boolean sameAccount,
                JsonObject previous) throws IOException {
        requireId(device);
        Records records = new Records();
        if (document != null) records.read(document);
        capture(records, local, baseline, device, sameAccount);

        recreatedFolder = false;
        Map<String, Metadata> files = list();
        if (recreatedFolder || !sameAccount || document == null) previous = null;
        Map<String, Long> verified = new TreeMap<>();
        cache.keySet().retainAll(files.keySet());
        JsonObject own = null;
        for (Map.Entry<String, Metadata> file : files.entrySet()) {
            String name = file.getKey();
            String key = file.getValue().metadataKey(name);
            // JobScheduler can start a fresh process. The saved document has already
            // merged these peer revisions. No need to persist copies of their bodies.
            if (key != null && previous != null && !cache.containsKey(name)) {
                long fetched = verifiedAt(previous.get(key));
                long current = now.getAsLong();
                if (fetched > 0 && (file.getValue().etag != null ||
                        (current >= fetched && current - fetched < METADATA_TTL))) {
                    verified.put(key, fetched);
                    if (device.equals(name)) own = document;
                    continue;
                }
            }
            JsonObject downloaded = download(name, file.getValue());
            if (downloaded == null) continue;
            try {
                records.read(downloaded);
            } catch (IOException | RuntimeException error) {
                cache.remove(name);
                throw error;
            }
            if (device.equals(name)) own = downloaded;
            Cached cached = cache.get(name);
            if (key != null && cached != null) verified.put(key, cached.downloadedAt);
        }
        TreeMap<String, List<Version>> heads = records.heads();
        JsonObject merged = encode(heads);
        JsonObject mergedRecords = merged.getAsJsonObject("records");
        TreeMap<String, JsonElement> view = new TreeMap<>();
        int conflicts = 0;
        for (Map.Entry<String, List<Version>> row : heads.entrySet()) {
            Version first = row.getValue().get(0);
            for (Version candidate : row.getValue()) {
                if (!candidate.value.isJsonNull()) {
                    first = candidate;
                    break;
                }
            }
            view.put(row.getKey(), first.value);
            if (hasConflict(row.getKey(), mergedRecords.get(row.getKey()))) conflicts++;
        }
        boolean pending = own == null ? !heads.isEmpty() : !equivalent(merged, own);
        Result result = new Result(materialize(view), merged, conflicts, pending);
        for (Map.Entry<String, Long> check : verified.entrySet()) {
            // Until a pending PUT succeeds the merged document cannot stand in for our cloud file.
            if (!pending || !check.getKey().startsWith(device + "/")) {
                result.verifiedFiles.addProperty(check.getKey(), check.getValue());
            }
        }
        return result;
    }

    private static long verifiedAt(JsonElement value) {
        if (value == null || !value.isJsonPrimitive() || !value.getAsJsonPrimitive().isNumber()) return 0;
        try {
            return Long.parseLong(value.getAsString());
        } catch (NumberFormatException invalid) {
            return 0;
        }
    }

    static final class UploadReceipt {
        private final String key;
        private final long confirmedAt;

        private UploadReceipt(String key, long confirmedAt) {
            this.key = key;
            this.confirmedAt = confirmedAt;
        }

        void record(JsonObject verifiedFiles) {
            verifiedFiles.addProperty(key, confirmedAt);
        }
    }

    UploadReceipt publish(String device, JsonObject document) throws IOException {
        requireId(device);
        new Records().read(document);
        byte[] payload = document.toString().getBytes(StandardCharsets.UTF_8);
        String tag;
        try (Response response = request("PUT", directory.resolve(device + ".json"), null,
                "application/json; charset=utf-8", payload)) {
            response.require(200, 201, 204);
            tag = strongEtag(response.headers.get("etag"));
        }
        cache.remove(device);
        if (tag == null) return null;
        Metadata uploaded = new Metadata(tag, payload.length);
        long confirmedAt = now.getAsLong();
        cache.put(device, new Cached(uploaded, document.deepCopy(), confirmedAt));
        return new UploadReceipt(uploaded.metadataKey(device), confirmedAt);
    }

    private static void capture(Records records, JsonObject local, JsonObject baseline, String device, boolean sameAccount)
            throws IOException {
        Map<String, JsonElement> before = baseline == null ? new TreeMap<>() : flatten(baseline);
        Map<String, JsonElement> after = flatten(local);
        for (Map.Entry<String, JsonElement> item : after.entrySet()) {
            String key = item.getKey();
            JsonElement value = item.getValue();
            JsonElement previous = before.get(key);
            if (equivalent(value, previous)) continue;
            if ((previous == null || !sameAccount) && key.startsWith(ORDER) && value.getAsJsonArray().size() == 0) continue;
            if ((COLORS.equals(key) || STATUSES.equals(key))
                    && (emptyProfile(previous) || !sameAccount) && emptyProfile(value)) continue;
            records.edit(key, device, value);
        }
        if (!sameAccount) return;
        for (String key : before.keySet()) {
            if (key.startsWith(TASK) && !after.containsKey(key)) {
                records.edit(key, device, JsonNull.INSTANCE);
            }
        }
    }

    private static boolean emptyProfile(JsonElement value) {
        if (value == null) return true;
        for (Map.Entry<String, JsonElement> field : value.getAsJsonObject().entrySet()) {
            JsonElement entry = field.getValue();
            if (!entry.isJsonNull() && !(entry.isJsonArray() && entry.getAsJsonArray().size() == 0)
                    && !(entry.isJsonObject() && entry.getAsJsonObject().size() == 0)) return false;
        }
        return true;
    }

    private static Map<String, JsonElement> flatten(JsonObject snapshot) throws IOException {
        Map<String, JsonElement> result = new TreeMap<>();
        result.put(COLORS, object(snapshot.get(COLORS)));
        result.put(STATUSES, object(snapshot.get(STATUSES)));
        flatten(array(snapshot.get("tasks")), ROOT, result, 0);
        return result;
    }

    private static void flatten(JsonArray tasks, String parent, Map<String, JsonElement> result, int depth)
            throws IOException {
        if (depth > 63) throw new IOException("同步任务的嵌套层数过多。");
        JsonArray order = new JsonArray();
        result.put(ORDER + parent, order);
        for (JsonElement entry : tasks) {
            JsonObject original = object(entry);
            String id = string(original.get("Id"));
            requireId(id);
            JsonArray children = array(original.get("Steps"));
            JsonObject task = new JsonObject();
            for (Map.Entry<String, JsonElement> field : original.entrySet()) {
                if (!"Steps".equals(field.getKey())) task.add(field.getKey(), field.getValue());
            }
            JsonObject value = new JsonObject();
            value.add("parent", ROOT.equals(parent) ? JsonNull.INSTANCE : new JsonPrimitive(parent));
            value.add("task", task);
            if (result.put(TASK + id, value) != null) throw formatError();
            order.add(id);
            flatten(children, id, result, depth + 1);
        }
    }

    private static JsonObject materialize(Map<String, JsonElement> view) throws IOException {
        TreeMap<String, TaskNode> nodes = new TreeMap<>();
        for (Map.Entry<String, JsonElement> item : view.entrySet()) {
            if (!item.getKey().startsWith(TASK) || item.getValue().isJsonNull()) continue;
            JsonObject value = item.getValue().getAsJsonObject();
            JsonElement parent = value.get("parent");
            nodes.put(item.getKey().substring(TASK.length()), new TaskNode(
                    parent.isJsonNull() ? ROOT : parent.getAsString(), value.getAsJsonObject("task")));
        }

        Set<String> checked = new HashSet<>();
        for (String id : nodes.keySet()) {
            Set<String> path = new HashSet<>();
            String next = id;
            while (nodes.containsKey(next) && !checked.contains(next) && path.add(next)) {
                next = nodes.get(next).parent;
            }
            if (path.contains(next)) {
                String first = next;
                do {
                    TaskNode cycle = nodes.get(next);
                    next = cycle.parent;
                    cycle.parent = ROOT;
                } while (!first.equals(next));
            }
            checked.addAll(path);
        }

        Map<String, List<String>> groups = new HashMap<>();
        for (Map.Entry<String, TaskNode> entry : nodes.entrySet()) {
            String parent = entry.getValue().parent;
            if (!nodes.containsKey(parent)) parent = ROOT;
            List<String> group = groups.get(parent);
            if (group == null) {
                group = new ArrayList<>();
                groups.put(parent, group);
            }
            group.add(entry.getKey());
        }
        JsonObject snapshot = new JsonObject();
        snapshot.add("tasks", build(ROOT, nodes, groups, view, 0));
        snapshot.add(COLORS, profile(view.get(COLORS)));
        snapshot.add(STATUSES, profile(view.get(STATUSES)));
        return snapshot;
    }

    private static JsonArray build(String parent, Map<String, TaskNode> nodes, Map<String, List<String>> groups,
                                   Map<String, JsonElement> view, int depth) throws IOException {
        List<String> group = groups.get(parent);
        JsonArray result = new JsonArray();
        if (group == null) return result;
        if (depth >= 63) throw new IOException("同步任务的嵌套层数过多。");
        Set<String> remaining = new HashSet<>(group);
        JsonElement preference = view.get(ORDER + parent);
        List<String> ordered = new ArrayList<>();
        if (preference != null && !preference.isJsonNull()) {
            for (JsonElement item : preference.getAsJsonArray()) {
                if (remaining.remove(item.getAsString())) ordered.add(item.getAsString());
            }
        }
        for (String id : group) if (remaining.contains(id)) ordered.add(id);
        for (String id : ordered) {
            JsonObject task = nodes.get(id).task.deepCopy();
            task.add("Steps", build(id, nodes, groups, view, depth + 1));
            result.add(task);
        }
        return result;
    }

    private static JsonObject profile(JsonElement value) {
        return value == null || value.isJsonNull() ? new JsonObject() : value.getAsJsonObject().deepCopy();
    }

    private static final class TaskNode {
        String parent;
        final JsonObject task;

        TaskNode(String parent, JsonObject task) {
            this.parent = parent;
            this.task = task;
        }
    }

    private static final class Records {
        private final TreeMap<String, Map<Map<String, Long>, Version>> records = new TreeMap<>();

        void read(JsonObject document) throws IOException {
            if (positiveInteger(document.get("version")) != 1) throw formatError();
            for (Map.Entry<String, JsonElement> row : object(document.get("records")).entrySet()) {
                String key = row.getKey();
                if (key.startsWith(TASK)) requireId(key.substring(TASK.length()));
                else if (key.startsWith(ORDER) && !(ORDER + ROOT).equals(key)) {
                    requireId(key.substring(ORDER.length()));
                } else if (!(ORDER + ROOT).equals(key) && !COLORS.equals(key) && !STATUSES.equals(key)) {
                    throw formatError();
                }
                JsonArray versions = array(row.getValue());
                if (versions.size() == 0) throw formatError();
                for (JsonElement version : versions) {
                    JsonObject entry = object(version);
                    String writer = string(entry.get("writer"));
                    requireId(writer);
                    TreeMap<String, Long> clock = new TreeMap<>();
                    for (Map.Entry<String, JsonElement> count : object(entry.get("clock")).entrySet()) {
                        requireId(count.getKey());
                        clock.put(count.getKey(), positiveInteger(count.getValue()));
                    }
                    if (!clock.containsKey(writer)) throw formatError();
                    JsonElement value = entry.get("value");
                    checkValue(key, value);
                    add(key, new Version(writer, clock, value));
                }
            }
        }

        private void add(String key, Version version) throws IOException {
            Map<Map<String, Long>, Version> versions = records.get(key);
            if (versions == null) {
                versions = new LinkedHashMap<>();
                records.put(key, versions);
            }
            Version old = versions.get(version.clock);
            if (old == null) versions.put(version.clock, version);
            else if (!old.writer.equals(version.writer) || !equivalent(old.value, version.value)) {
                throw new IOException("同步数据含有相同版本号但内容不同的记录。");
            }
        }

        void edit(String key, String writer, JsonElement value) throws IOException {
            TreeMap<String, Long> clock = new TreeMap<>();
            Map<Map<String, Long>, Version> versions = records.get(key);
            if (versions != null) {
                for (Version version : versions.values()) {
                    for (Map.Entry<String, Long> count : version.clock.entrySet()) {
                        clock.merge(count.getKey(), count.getValue(), Math::max);
                    }
                }
            }
            long own = clock.getOrDefault(writer, 0L);
            if (own == Long.MAX_VALUE) throw formatError();
            clock.put(writer, own + 1);
            add(key, new Version(writer, clock, value));
        }

        TreeMap<String, List<Version>> heads() {
            TreeMap<String, List<Version>> result = new TreeMap<>();
            for (Map.Entry<String, Map<Map<String, Long>, Version>> row : records.entrySet()) {
                List<Version> kept = new ArrayList<>();
                for (Version candidate : row.getValue().values()) {
                    boolean obsolete = false;
                    for (Version other : row.getValue().values()) {
                        if (candidate != other && dominates(other.clock, candidate.clock)) {
                            obsolete = true;
                            break;
                        }
                    }
                    if (!obsolete) kept.add(candidate);
                }
                kept.sort(DriveSync::compareVersions);
                result.put(row.getKey(), kept);
            }
            return result;
        }
    }

    private static final class Version {
        final String writer;
        final Map<String, Long> clock;
        final JsonElement value;

        Version(String writer, Map<String, Long> clock, JsonElement value) {
            this.writer = writer;
            this.clock = clock;
            this.value = value;
        }
    }

    private static boolean dominates(Map<String, Long> newer, Map<String, Long> older) {
        for (Map.Entry<String, Long> count : older.entrySet()) {
            if (newer.getOrDefault(count.getKey(), 0L) < count.getValue()) return false;
        }
        return !newer.equals(older);
    }

    private static int compareVersions(Version left, Version right) {
        int byWriter = left.writer.compareTo(right.writer);
        if (byWriter != 0) return byWriter;
        Set<String> devices = new TreeSet<>(left.clock.keySet());
        devices.addAll(right.clock.keySet());
        for (String device : devices) {
            int byCounter = Long.compare(right.clock.getOrDefault(device, 0L), left.clock.getOrDefault(device, 0L));
            if (byCounter != 0) return byCounter;
        }
        return 0;
    }

    static boolean hasConflict(String key, JsonElement versions) {
        if (!versions.isJsonArray() || versions.getAsJsonArray().size() < 2) return false;
        JsonArray heads = versions.getAsJsonArray();
        if (!heads.get(0).isJsonObject()) return false;
        if (!key.startsWith(ORDER)) {
            JsonElement first = heads.get(0).getAsJsonObject().get("value");
            for (JsonElement head : heads) {
                if (head.isJsonObject() && !equivalent(first, head.getAsJsonObject().get("value"))) return true;
            }
            return false;
        }
        for (int i = 0; i < heads.size() - 1; i++) {
            if (!heads.get(i).isJsonObject()) continue;
            JsonElement left = heads.get(i).getAsJsonObject().get("value");
            for (int j = i + 1; j < heads.size(); j++) {
                if (heads.get(j).isJsonObject()
                        && orderDisagrees(left, heads.get(j).getAsJsonObject().get("value"))) return true;
            }
        }
        return false;
    }

    private static boolean orderDisagrees(JsonElement left, JsonElement right) {
        if (left == null || right == null || !left.isJsonArray() || !right.isJsonArray()) {
            return !equivalent(left, right);
        }
        Map<JsonElement, Integer> position = new HashMap<>();
        JsonArray order = left.getAsJsonArray();
        for (int i = 0; i < order.size(); i++) position.put(order.get(i), i);
        int last = -1;
        for (JsonElement id : right.getAsJsonArray()) {
            Integer next = position.get(id);
            if (next == null) continue;
            if (next < last) return true;
            last = next;
        }
        return false;
    }

    static boolean equivalent(JsonElement left, JsonElement right) {
        if (left == right) return true;
        if (left == null || right == null) return false;
        if (left.isJsonObject() && right.isJsonObject()) {
            JsonObject other = right.getAsJsonObject();
            if (left.getAsJsonObject().size() != other.size()) return false;
            for (Map.Entry<String, JsonElement> field : left.getAsJsonObject().entrySet()) {
                if (!equivalent(field.getValue(), other.get(field.getKey()))) return false;
            }
            return true;
        }
        if (left.isJsonArray() && right.isJsonArray()) {
            JsonArray a = left.getAsJsonArray();
            JsonArray b = right.getAsJsonArray();
            if (a.size() != b.size()) return false;
            for (int i = 0; i < a.size(); i++) if (!equivalent(a.get(i), b.get(i))) return false;
            return true;
        }
        if (left.isJsonPrimitive() && right.isJsonPrimitive()
                && left.getAsJsonPrimitive().isNumber() && right.getAsJsonPrimitive().isNumber()) {
            try {
                return left.getAsBigDecimal().compareTo(right.getAsBigDecimal()) == 0;
            } catch (NumberFormatException error) {
                return left.getAsString().equals(right.getAsString());
            }
        }
        return left.equals(right);
    }

    private static JsonObject encode(Map<String, List<Version>> heads) {
        JsonObject document = new JsonObject();
        document.addProperty("version", 1);
        JsonObject records = new JsonObject();
        document.add("records", records);
        for (Map.Entry<String, List<Version>> row : heads.entrySet()) {
            JsonArray versions = new JsonArray();
            records.add(row.getKey(), versions);
            for (Version version : row.getValue()) {
                JsonObject entry = new JsonObject();
                entry.addProperty("writer", version.writer);
                JsonObject clock = new JsonObject();
                for (Map.Entry<String, Long> count : version.clock.entrySet()) {
                    clock.addProperty(count.getKey(), count.getValue());
                }
                entry.add("clock", clock);
                entry.add("value", version.value.deepCopy());
                versions.add(entry);
            }
        }
        return document;
    }

    private static void checkValue(String key, JsonElement value) throws IOException {
        if (value == null) throw formatError();
        if (value.isJsonNull()) return;
        if (key.startsWith(TASK)) {
            JsonObject entry = object(value);
            JsonElement parent = entry.get("parent");
            if (parent == null) throw formatError();
            if (!parent.isJsonNull()) requireId(string(parent));
            JsonObject task = object(entry.get("task"));
            if (!key.substring(TASK.length()).equals(string(task.get("Id"))) || task.has("Steps")) {
                throw formatError();
            }
        } else if (key.startsWith(ORDER)) {
            Set<String> seen = new HashSet<>();
            for (JsonElement element : array(value)) {
                String id = string(element);
                requireId(id);
                if (!seen.add(id)) throw formatError();
            }
        } else {
            object(value);
        }
    }

    private static void requireId(String id) throws IOException {
        if (id == null || "00000000-0000-0000-0000-000000000000".equals(id)
                || !UUID.matcher(id).matches()) throw formatError();
    }

    private static long positiveInteger(JsonElement element) throws IOException {
        if (element == null || !element.isJsonPrimitive() || !element.getAsJsonPrimitive().isNumber()) {
            throw formatError();
        }
        try {
            long value = element.getAsBigDecimal().longValueExact();
            if (value > 0) return value;
        } catch (ArithmeticException | NumberFormatException error) {
            throw formatError();
        }
        throw formatError();
    }

    private static JsonObject object(JsonElement element) throws IOException {
        if (element == null || !element.isJsonObject()) throw formatError();
        return element.getAsJsonObject();
    }

    private static JsonArray array(JsonElement element) throws IOException {
        if (element == null || !element.isJsonArray()) throw formatError();
        return element.getAsJsonArray();
    }

    private static String string(JsonElement element) throws IOException {
        if (element == null || !element.isJsonPrimitive() || !element.getAsJsonPrimitive().isString()) {
            throw formatError();
        }
        return element.getAsString();
    }

    private static IOException formatError() {
        return new IOException("同步文件格式无效。");
    }

    private Map<String, Metadata> list() throws IOException {
        try (Response response = listRequest()) {
            if (response.status != 404) return readList(response);
        }
        cache.clear();
        recreatedFolder = true;
        String path = directory.toString();
        URI create = URI.create(path.substring(0, path.length() - 1));
        try (Response response = request("MKCOL", create, null, null, null)) {
            // Another device can create the folder between PROPFIND and MKCOL.
            response.require(200, 201, 204, 405);
        }
        try (Response response = listRequest()) {
            return readList(response);
        }
    }

    private Response listRequest() throws IOException {
        return request("PROPFIND", directory, "1", "application/xml; charset=utf-8", LIST);
    }

    private Map<String, Metadata> readList(Response response) throws IOException {
        response.require(207);
        try {
            SAXParserFactory factory = SAXParserFactory.newInstance();
            factory.setNamespaceAware(true);
            XMLReader reader = factory.newSAXParser().getXMLReader();
            reader.setFeature("http://xml.org/sax/features/external-general-entities", false);
            reader.setFeature("http://xml.org/sax/features/external-parameter-entities", false);
            DavList list = new DavList();
            reader.setContentHandler(list);
            reader.setEntityResolver(list);
            reader.setErrorHandler(list);
            reader.setProperty("http://xml.org/sax/properties/lexical-handler", list);
            reader.parse(new InputSource(response.body));
            return list.files;
        } catch (ParserConfigurationException | SAXException error) {
            throw new IOException("无法读取坚果云同步目录。", error);
        }
    }

    private final class DavList extends DefaultHandler2 {
        private final Map<String, Metadata> files = new TreeMap<>();
        private final Map<String, String> properties = new HashMap<>();
        private final Map<String, String> candidate = new HashMap<>();
        private final StringBuilder characters = new StringBuilder();
        private int depth;
        private boolean inResponse;
        private boolean inProps;
        private boolean inProp;
        private int entries;
        private int textDepth;
        private String href;
        private int propStatus;
        private int responseStatus;

        @Override public void startDTD(String name, String publicId, String systemId) throws SAXException {
            throw new SAXException("DAV XML must not contain a document type declaration.");
        }

        @Override public void startElement(String ns, String name, String qualified, Attributes attributes)
                throws SAXException {
            depth++;
            if (depth > 32) throw new SAXException();
            if (depth == 1 && (!"DAV:".equals(ns) || !"multistatus".equals(name))) throw new SAXException();
            if (!"DAV:".equals(ns)) return;
            if (depth == 2 && "response".equals(name)) {
                inResponse = true;
                href = null;
                properties.clear();
                responseStatus = 0;
            }
            if (!inResponse) return;
            if (depth == 3 && "propstat".equals(name)) {
                inProps = true;
                candidate.clear();
                propStatus = 0;
            }
            if (depth == 4 && inProps && "prop".equals(name)) inProp = true;
            if ((depth == 3 && ("href".equals(name) || "status".equals(name)))
                    || (depth == 4 && inProps && "status".equals(name))
                    || (depth == 5 && inProp && ("getetag".equals(name)
                            || "getlastmodified".equals(name) || "getcontentlength".equals(name)))) {
                textDepth = depth;
                characters.setLength(0);
            }
        }

        @Override public void characters(char[] chars, int offset, int count) throws SAXException {
            if (textDepth == 0) return;
            if (characters.length() + count > 16384) throw new SAXException();
            characters.append(chars, offset, count);
        }

        @Override public void endElement(String ns, String name, String qualified) throws SAXException {
            if ("DAV:".equals(ns) && inResponse) {
                if (textDepth == depth) {
                    String value = characters.toString().trim();
                    if (depth == 3 && "href".equals(name)) href = value;
                    else if (depth == 3 && "status".equals(name)) responseStatus = statusCode(value);
                    else if (depth == 4 && "status".equals(name)) propStatus = statusCode(value);
                    else if (depth == 5) candidate.merge(name, value, (a, b) -> "");
                    textDepth = 0;
                }
                if (depth == 4 && "prop".equals(name)) inProp = false;
                if (depth == 3 && "propstat".equals(name)) {
                    if (propStatus >= 200 && propStatus < 300) {
                        candidate.forEach((key, value) -> properties.merge(key, value, (a, b) -> ""));
                    }
                    inProps = false;
                }
                if (depth == 2 && "response".equals(name)) {
                    if (responseStatus == 0 || (responseStatus >= 200 && responseStatus < 300)) acceptHref();
                    inResponse = false;
                }
            }
            depth--;
        }

        private void acceptHref() throws SAXException {
            if (href == null || href.isEmpty()) return;
            URI file;
            try {
                file = directory.resolve(new URI(href));
            } catch (IllegalArgumentException | URISyntaxException error) {
                return;
            }
            if (!directory.getScheme().equalsIgnoreCase(file.getScheme())
                    || !directory.getHost().equalsIgnoreCase(file.getHost())
                    || effectivePort(directory) != effectivePort(file)
                    || file.getRawUserInfo() != null || file.getRawQuery() != null
                    || file.getRawFragment() != null) return;
            String folder = directory.getRawPath();
            String path = file.getRawPath();
            if (!path.startsWith(folder) || path.equals(folder)) return;
            if (++entries >= 750) throw new SAXException("DAV directory may be truncated.");
            String name = path.substring(folder.length());
            if (name.length() != 41 || !name.endsWith(".json")) return;
            String device = name.substring(0, 36);
            if (!UUID.matcher(device).matches()) return;
            if (files.containsKey(device)) throw new SAXException("Duplicate DAV response.");
            files.put(device, new Metadata(properties));
        }
    }

    private JsonObject download(String device, Metadata listed) throws IOException {
        Cached old = cache.get(device);
        long started = now.getAsLong();
        if (old != null && listed.matches(old, started)) return old.document;
        cache.remove(device);
        try (Response response = request("GET", directory.resolve(device + ".json"), null, null, null)) {
            if (response.status == 404) return null;
            response.require(200);
            CountedBody body = new CountedBody(response.body);
            JsonObject document = object(TaskData.readJson(body));
            if (listed.consistentWith(response.headers, body.bytes)) {
                cache.put(device, new Cached(listed, document, started));
            }
            return document;
        }
    }

    private static final class Metadata {
        final String etag;
        final LocalDateTime modified;
        final long length;

        Metadata(Map<String, String> properties) {
            etag = strongEtag(properties.get("getetag"));
            modified = parseDate(properties.get("getlastmodified"));
            length = byteLength(properties.get("getcontentlength"));
        }

        Metadata(String etag, long length) {
            this.etag = etag;
            this.length = length;
            this.modified = null;
        }

        String metadataKey(String device) {
            if (etag != null) return device + "/etag/" + length + "/" + etag;
            if (modified == null || length < 0) return null;
            return device + "/" + modified + "/" + length;
        }

        boolean matches(Cached old, long now) {
            Metadata previous = old.metadata;
            if (etag != null || previous.etag != null) {
                return etag != null && etag.equals(previous.etag)
                        && (length < 0 || previous.length < 0 || length == previous.length);
            }
            // Nutstore may omit ETags. Same-size edits in the same second need a bounded recheck.
            long age = now - old.downloadedAt;
            return age >= 0 && age < METADATA_TTL && modified != null && modified.equals(previous.modified)
                    && length >= 0 && length == previous.length;
        }

        boolean consistentWith(Map<String, String> headers, long bytes) {
            if (etag == null && (modified == null || length < 0)) return false;
            // A replace between PROPFIND and GET must not bind the body to stale metadata.
            if (length >= 0 && length != bytes) return false;
            if (modified != null && headers.containsKey("last-modified")
                    && !modified.equals(parseDate(headers.get("last-modified")))) return false;
            return etag == null || !headers.containsKey("etag") || etag.equals(strongEtag(headers.get("etag")));
        }

        private static long byteLength(String value) {
            if (value == null || !value.matches("[0-9]+")) return -1;
            try {
                return Long.parseLong(value);
            } catch (NumberFormatException invalid) {
                return -1;
            }
        }

        private static LocalDateTime parseDate(String value) {
            if (value == null || (value.length() != 28 && value.length() != 29)) return null;
            try {
                return LocalDateTime.parse(value, HTTP_DATE);
            } catch (DateTimeParseException invalid) {
                return null;
            }
        }
    }

    // Count the decoded HTTP body, including when it uses chunked transfer without Content-Length.
    private static final class CountedBody extends FilterInputStream {
        long bytes;

        CountedBody(InputStream body) {
            super(body);
        }

        @Override public int read() throws IOException {
            int value = in.read();
            if (value >= 0) bytes++;
            return value;
        }

        @Override public int read(byte[] data, int offset, int count) throws IOException {
            int n = in.read(data, offset, count);
            if (n > 0) bytes += n;
            return n;
        }
    }

    private static String strongEtag(String value) {
        if (value == null) return null;
        // Some DAV listings omit the quotes around an opaque token. Never accept W/ validators.
        if (value.matches("[A-Za-z0-9._+~:=-]+")) return "\"" + value + "\"";
        if (value.length() < 3 || value.charAt(0) != '"'
                || value.charAt(value.length() - 1) != '"') return null;
        for (int i = 1; i < value.length() - 1; i++) {
            char character = value.charAt(i);
            if (character < 0x21 || character == '"' || character == 0x7f) return null;
        }
        return value;
    }

    private static final class Cached {
        final Metadata metadata;
        final JsonObject document;
        final long downloadedAt;

        Cached(Metadata metadata, JsonObject document, long downloadedAt) {
            this.metadata = metadata;
            this.document = document;
            this.downloadedAt = downloadedAt;
        }
    }

    static final class ServerException extends IOException {
        final int status;

        ServerException(int status) {
            super(status == 401 ? "坚果云账号或第三方应用密码不正确。"
                    : status == 403 ? "坚果云拒绝访问，请检查应用密码和目录权限。"
                    : status == 429 ? "坚果云请求过于频繁，请稍后重试。"
                    : status == 503 ? "坚果云暂时无法响应，请稍后重试。"
                    : status == 507 ? "坚果云存储空间或流量额度不足。"
                    : "坚果云返回错误（HTTP " + status + "）。");
            this.status = status;
        }

        boolean retryInBackground() {
            // Credentials, rate limits and exhausted quota should wait for the next normal check.
            return status == 408 || (status >= 500 && status < 600 && status != 501 && status != 505 && status != 507);
        }
    }

    // HttpURLConnection rejects the WebDAV methods. Use the system TLS provider and
    // one HTTP/1.1 exchange per socket. Connection close keeps redirects and reuse explicit.
    private Response request(String method, URI target, String depth, String contentType, byte[] payload)
            throws IOException {
        String host = target.getHost();
        int port = effectivePort(target);
        Socket raw = new Socket();
        Socket wire = raw;
        // SO_TIMEOUT only bounds reads. Closing the raw socket bounds a stalled upload.
        ScheduledFuture<?> deadline = DEADLINES.schedule(() -> {
            try { raw.close(); } catch (IOException ignored) { }
        }, 120, TimeUnit.SECONDS);
        try {
            wire.connect(new InetSocketAddress(host, port), 12000);
            wire.setSoTimeout(25000);
            boolean secure = "https".equals(target.getScheme());
            if (secure) {
                SSLSocketFactory factory = (SSLSocketFactory) SSLSocketFactory.getDefault();
                SSLSocket tls = (SSLSocket) factory.createSocket(wire, host, port, true);
                wire = tls;
                SSLParameters parameters = tls.getSSLParameters();
                parameters.setEndpointIdentificationAlgorithm("HTTPS");
                tls.setSSLParameters(parameters);
                tls.startHandshake();
            }
            String hostHeader = target.getPort() < 0 ? host : host + ":" + port;
            StringBuilder headers = new StringBuilder()
                    .append(method).append(' ').append(target.getRawPath()).append(" HTTP/1.1\r\n")
                    .append("Host: ").append(hostHeader).append("\r\n")
                    .append("Authorization: ").append(authorization).append("\r\n")
                    .append("User-Agent: DeskCard-Android/1\r\n")
                    .append("Accept-Encoding: identity\r\n")
                    .append("Cache-Control: no-cache\r\n")
                    .append("Connection: close\r\n");
            if (depth != null) headers.append("Depth: ").append(depth).append("\r\n");
            if (contentType != null) headers.append("Content-Type: ").append(contentType).append("\r\n");
            if (payload != null || "MKCOL".equals(method)) {
                headers.append("Content-Length: ").append(payload == null ? 0 : payload.length).append("\r\n");
            }
            headers.append("\r\n");
            OutputStream output = wire.getOutputStream();
            output.write(headers.toString().getBytes(StandardCharsets.US_ASCII));
            if (payload != null) output.write(payload);
            output.flush();
            return new Response(wire, deadline);
        } catch (IOException | RuntimeException error) {
            deadline.cancel(false);
            try { wire.close(); } catch (IOException suppressed) { error.addSuppressed(suppressed); }
            throw error;
        }
    }

    private static int effectivePort(URI target) {
        return target.getPort() >= 0 ? target.getPort() : ("https".equalsIgnoreCase(target.getScheme()) ? 443 : 80);
    }

    private static int statusCode(String status) {
        if (!status.matches("HTTP/1\\.[01] [0-9]{3}(?: .*)?")) return 0;
        return Integer.parseInt(status.substring(9, 12));
    }

    private static final class Response implements AutoCloseable {
        final Socket socket;
        final ScheduledFuture<?> deadline;
        final int status;
        final Map<String, String> headers = new HashMap<>();
        final InputStream body;

        Response(Socket socket, ScheduledFuture<?> deadline) throws IOException {
            this.socket = socket;
            this.deadline = deadline;
            InputStream stream = new BufferedInputStream(socket.getInputStream());
            int nextStatus = 0;
            for (int i = 0; i < 5; i++) {
                nextStatus = statusCode(line(stream));
                if (nextStatus < 100 || nextStatus > 599 || nextStatus == 101) throw invalidResponse();
                headers.clear();
                int limit = 65536;
                for (String row = line(stream); !row.isEmpty(); row = line(stream)) {
                    int delimiter = row.indexOf(':');
                    limit -= row.length();
                    if (delimiter <= 0 || limit <= 0) throw invalidResponse();
                    String name = row.substring(0, delimiter).toLowerCase(Locale.ROOT);
                    String value = row.substring(delimiter + 1).trim();
                    headers.merge(name, value, (old, duplicate) -> old + "," + duplicate);
                }
                if (nextStatus >= 200) break;
            }
            if (nextStatus < 200) throw invalidResponse();
            status = nextStatus;
            String transfer = headers.get("transfer-encoding");
            String length = headers.get("content-length");
            if (status == 204 || status == 304) {
                body = new FramedInput(stream, 0, false);
            } else if (transfer != null) {
                if (!"chunked".equalsIgnoreCase(transfer) || length != null) throw invalidResponse();
                body = new FramedInput(stream, 0, true);
            } else if (length != null) {
                body = new FramedInput(stream, parseLength(length, 10), false);
            } else {
                body = stream;
            }
        }

        void require(int... allowed) throws ServerException {
            for (int code : allowed) if (code == status) return;
            throw new ServerException(status);
        }

        @Override public void close() throws IOException {
            try { socket.close(); } finally { deadline.cancel(false); }
        }
    }

    private static final class FramedInput extends FilterInputStream {
        private long remaining;
        private final boolean chunked;
        private boolean consumeDelimiter;
        private boolean finished;

        FramedInput(InputStream source, long remaining, boolean chunked) {
            super(source);
            this.remaining = remaining;
            this.chunked = chunked;
        }

        private boolean hasBytes() throws IOException {
            if (finished) return false;
            if (remaining != 0) return true;
            if (!chunked) return false;
            if (consumeDelimiter && !line(in).isEmpty()) throw invalidResponse();
            String size = line(in);
            int semicolon = size.indexOf(';');
            remaining = parseLength(semicolon < 0 ? size : size.substring(0, semicolon), 16);
            consumeDelimiter = true;
            finished = remaining == 0;
            return !finished;
        }

        @Override public int read() throws IOException {
            if (!hasBytes()) return -1;
            int value = in.read();
            if (value < 0) throw invalidResponse();
            remaining--;
            return value;
        }

        @Override public int read(byte[] bytes, int offset, int length) throws IOException {
            if (length == 0) return 0;
            if (!hasBytes()) return -1;
            int count = in.read(bytes, offset, (int) Math.min(length, remaining));
            if (count < 0) throw invalidResponse();
            remaining -= count;
            return count;
        }

        @Override public long skip(long length) throws IOException {
            if (length <= 0 || !hasBytes()) return 0;
            long count = in.skip(Math.min(length, remaining));
            remaining -= count;
            return count;
        }

        @Override public int available() throws IOException {
            return (int) Math.min(remaining, in.available());
        }

        @Override public boolean markSupported() { return false; }

        @Override public void mark(int limit) { }

        @Override public void reset() throws IOException {
            throw new IOException("此连接不支持重读。");
        }
    }

    private static long parseLength(String value, int radix) throws IOException {
        if (!(radix == 10 ? value.matches("[0-9]+") : value.matches("[0-9a-fA-F]+"))) throw invalidResponse();
        try {
            return Long.parseLong(value, radix);
        } catch (NumberFormatException error) {
            throw invalidResponse();
        }
    }

    private static String line(InputStream stream) throws IOException {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        for (int character = stream.read(); character >= 0 && bytes.size() < 16384; character = stream.read()) {
            if (character == '\r') {
                if (stream.read() == '\n') return bytes.toString("ISO-8859-1");
                break;
            }
            if (character == '\n' || character == 0) break;
            bytes.write(character);
        }
        throw invalidResponse();
    }

    private static IOException invalidResponse() {
        return new IOException("坚果云响应格式无效。");
    }
}
