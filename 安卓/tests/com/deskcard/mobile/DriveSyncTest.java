package com.deskcard.mobile;

import com.google.gson.JsonArray;
import com.google.gson.JsonElement;
import com.google.gson.JsonNull;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;
import com.sun.net.httpserver.HttpsConfigurator;
import com.sun.net.httpserver.HttpsServer;

import java.io.IOException;
import java.io.InputStream;
import java.net.InetSocketAddress;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.KeyStore;
import java.util.Map;
import java.util.concurrent.ConcurrentSkipListMap;

import javax.net.ssl.KeyManagerFactory;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLHandshakeException;

public final class DriveSyncTest {
    private static final String A = "10000000-0000-0000-0000-000000000001";
    private static final String B = "20000000-0000-0000-0000-000000000002";
    private static final String P = "30000000-0000-0000-0000-000000000003";
    private static final String Q = "40000000-0000-0000-0000-000000000004";
    private static final String R = "50000000-0000-0000-0000-000000000005";
    private static final String FOLDER = "/dav/DeskCardSync-v1/";

    public static void main(String[] args) throws Exception {
        bothDirections();
        orderConflictsRequireSharedReordering();
        offlineEditsAndDeletion();
        reconstructTreeAndRejectCorruption();
        rejectUnsafeResponses();
        if (args.length == 1) verifyHostname(Path.of(args[0]));
        System.out.println("DriveSyncTest passed");
    }

    private static void bothDirections() throws Exception {
        try (FakeDav dav = new FakeDav()) {
            DriveSync first = dav.client();
            DriveSync second = dav.client();
            dav.omitGetTag = true;
            JsonObject initial = snapshot(task(P, "现有任务", task(Q, "子任务")));
            initial.getAsJsonObject("colors").addProperty("WorkName", "我的工作");
            initial.getAsJsonObject("statuses").addProperty("test", true);
            DriveSync.Result a = first.pull(initial, null, null, A);
            require(a.needsPublish && a.conflicts == 0 && a.snapshot.equals(initial));
            require(dav.mkcols == 1 && dav.writes == 0);
            first.publish(A, a.document);

            DriveSync.Result b = second.pull(snapshot(), null, null, B);
            require(b.snapshot.equals(initial) && b.conflicts == 0 && b.needsPublish);
            JsonObject phoneEdit = b.snapshot.deepCopy();
            phoneEdit.getAsJsonArray("tasks").get(0).getAsJsonObject().addProperty("Title", "安卓修改");
            int reads = dav.reads;
            b = second.pull(phoneEdit, b.snapshot, b.document, B);
            require(dav.reads == reads);
            second.publish(B, b.document);

            a = first.pull(a.snapshot, a.snapshot, a.document, A);
            require(a.snapshot.equals(phoneEdit));
            require(a.conflicts == 0 && a.needsPublish);
            first.publish(A, a.document);
            a = first.pull(a.snapshot, a.snapshot, a.document, A);
            require(!a.needsPublish);
            require(dav.files.size() == 2);
        }
    }

    private static void offlineEditsAndDeletion() throws Exception {
        try (FakeDav dav = new FakeDav()) {
            DriveSync first = dav.client();
            DriveSync second = dav.client();
            JsonObject initial = snapshot(task(P, "初始任务"), task(Q, "第二项"));
            DriveSync.Result a = first.pull(initial, null, null, A);
            first.publish(A, a.document);
            DriveSync.Result b = second.pull(snapshot(), null, null, B);
            second.publish(B, b.document);

            JsonObject mobileEdit = snapshot(task(P, "手机改动"), task(Q, "第二项"));
            a = first.pull(snapshot(task(Q, "第二项")), a.snapshot, a.document, A);
            first.publish(A, a.document);
            b = second.pull(mobileEdit, b.snapshot, b.document, B);
            require(b.conflicts == 1 && b.snapshot.equals(snapshot(task(Q, "第二项"), task(P, "手机改动"))));
            JsonArray taskHeads = versions(b.document, P);
            require(taskHeads.size() == 2 && taskHeads.get(0).getAsJsonObject().get("value").isJsonNull());
            second.publish(B, b.document);

            a = first.pull(a.snapshot, a.snapshot, a.document, A);
            require(a.snapshot.equals(b.snapshot) && a.conflicts == 1);
            JsonObject resolved = snapshot(task(Q, "第二项"), task(P, "解决编辑"));
            a = first.pull(resolved, a.snapshot, a.document, A);
            require(a.snapshot.equals(resolved) && a.conflicts == 0);
            require(versions(a.document, P).size() == 1);
            first.publish(A, a.document);
            b = second.pull(b.snapshot, b.snapshot, b.document, B);
            require(b.snapshot.equals(resolved) && b.conflicts == 0);

            b = second.pull(snapshot(task(Q, "第二项")), b.snapshot, b.document, B);
            second.publish(B, b.document);
            a = first.pull(a.snapshot, a.snapshot, a.document, A);
            require(a.snapshot.equals(snapshot(task(Q, "第二项"))) && a.conflicts == 0);
            require(versions(a.document, P).get(0).getAsJsonObject().get("value").isJsonNull());
        }
    }

    private static void orderConflictsRequireSharedReordering() throws Exception {
        try (FakeDav dav = new FakeDav()) {
            DriveSync first = dav.client();
            DriveSync second = dav.client();
            JsonObject shared = task(P, "共同任务");
            JsonObject desktop = task(Q, "电脑新增");
            JsonObject phone = task(R, "手机新增");
            DriveSync.Result a = first.pull(snapshot(shared, desktop), null, null, A);
            first.publish(A, a.document);
            DriveSync.Result b = second.pull(snapshot(shared, phone), null, null, B);
            JsonArray heads = b.document.getAsJsonObject("records").getAsJsonArray("order:root");
            require(b.conflicts == 0 && heads.size() == 2);
            require(b.snapshot.equals(snapshot(shared, desktop, phone)));
            require(!DriveSync.hasConflict("order:root", heads));

            // The first array shares only one ID with the third. The second and third invert P and R.
            JsonObject reordered = new JsonObject();
            JsonArray order = new JsonArray();
            order.add(R);
            order.add(P);
            reordered.add("value", order);
            JsonArray all = heads.deepCopy();
            all.add(reordered);
            require(DriveSync.hasConflict("order:root", all));
            reordered.add("value", JsonNull.INSTANCE);
            require(DriveSync.hasConflict("order:root", all));
        }
    }

    private static void reconstructTreeAndRejectCorruption() throws Exception {
        try (FakeDav dav = new FakeDav()) {
            DriveSync client = dav.client();
            JsonObject local = snapshot(task(P, "父项", task(Q, "子项")), task(R, "独立项"));
            DriveSync.Result first = client.pull(local, null, null, A);
            JsonObject document = first.document.deepCopy();
            versions(document, P).get(0).getAsJsonObject().getAsJsonObject("value").addProperty("parent", Q);
            versions(document, R).get(0).getAsJsonObject().getAsJsonObject("value").addProperty("parent", P);
            dav.files.put(A, document.toString());
            DriveSync.Result actual = client.pull(snapshot(), null, null, B);
            require(actual.snapshot.equals(snapshot(task(P, "父项", task(R, "独立项")), task(Q, "子项"))));

            dav.files.put(B, first.document.toString());
            try {
                client.pull(snapshot(), snapshot(), null, B);
                throw new AssertionError("同一时钟的不同内容应停止同步");
            } catch (IOException expected) {
                require(expected.getMessage().contains("相同版本号"));
            }
        }
    }

    private static void rejectUnsafeResponses() throws Exception {
        try (FakeDav dav = new FakeDav()) {
            DriveSync client = dav.client();
            dav.listOverride = "<!DOCTYPE d:multistatus [<!ENTITY ext SYSTEM \"http://127.0.0.1:"
                    + dav.server.getAddress().getPort() + "/external\">]>"
                    + "<d:multistatus xmlns:d=\"DAV:\">&ext;</d:multistatus>";
            try {
                client.pull(snapshot(), null, null, A);
                throw new AssertionError("含 DTD 的目录响应应停止同步");
            } catch (IOException expected) {
                require(dav.external == 0 && dav.reads == 0 && dav.writes == 0);
            }
            dav.listOverride = "<d:multistatus xmlns:d=\"DAV:\"><d:response><d:href>"
                    + "http://localhost:" + dav.server.getAddress().getPort() + FOLDER + A
                    + ".json</d:href></d:response></d:multistatus>";
            require(!client.pull(snapshot(), null, null, A).needsPublish && dav.reads == 0);

            dav.redirect = true;
            try {
                client.pull(snapshot(), null, null, A);
                throw new AssertionError("服务器重定向应停止同步");
            } catch (DriveSync.ServerException expected) {
                require(expected.status == 302 && dav.external == 0);
            }
        }
    }

    private static void verifyHostname(Path certificate) throws Exception {
        char[] password = "fixture-cert".toCharArray();
        KeyStore key = KeyStore.getInstance("PKCS12");
        try (InputStream input = Files.newInputStream(certificate)) { key.load(input, password); }
        KeyManagerFactory managers = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm());
        managers.init(key, password);
        SSLContext tls = SSLContext.getInstance("TLS");
        tls.init(managers.getKeyManagers(), null, null);
        System.setProperty("javax.net.ssl.trustStore", certificate.toString());
        System.setProperty("javax.net.ssl.trustStorePassword", new String(password));
        try (FakeDav dav = new FakeDav(tls)) {
            DriveSync.Result verified = dav.client("https", "localhost").pull(snapshot(), null, null, A);
            require(!verified.needsPublish && dav.mkcols == 1);
            try {
                dav.client("https", "127.0.0.1").pull(snapshot(), null, null, A);
                throw new AssertionError("证书与主机名不匹配时应拒绝连接");
            } catch (SSLHandshakeException expected) {
                require(dav.listings == 2);
            }
        }
    }

    private static JsonArray versions(JsonObject doc, String task) {
        return doc.getAsJsonObject("records").getAsJsonArray("task:" + task);
    }

    private static JsonObject task(String id, String title, JsonObject... children) {
        JsonObject task = new JsonObject();
        task.addProperty("Id", id);
        task.addProperty("Title", title);
        JsonArray steps = new JsonArray();
        for (JsonObject child : children) steps.add(child);
        task.add("Steps", steps);
        return task;
    }

    private static JsonObject snapshot(JsonObject... items) {
        JsonObject result = new JsonObject();
        JsonArray tasks = new JsonArray();
        for (JsonObject task : items) tasks.add(task);
        result.add("tasks", tasks);
        result.add("colors", new JsonObject());
        result.add("statuses", new JsonObject());
        return result;
    }

    private static void require(boolean ok) {
        if (!ok) throw new AssertionError();
    }

    private static final class FakeDav implements AutoCloseable {
        final HttpServer server;
        final Map<String, String> files = new ConcurrentSkipListMap<>();
        volatile boolean exists;
        volatile boolean redirect;
        volatile boolean omitGetTag;
        volatile String listOverride;
        volatile int external;
        volatile int writes;
        volatile int reads;
        volatile int mkcols;
        volatile int listings;

        FakeDav() throws IOException {
            this(null);
        }

        FakeDav(SSLContext tls) throws IOException {
            InetSocketAddress address = new InetSocketAddress("127.0.0.1", 0);
            if (tls == null) {
                server = HttpServer.create(address, 0);
            } else {
                HttpsServer https = HttpsServer.create(address, 0);
                https.setHttpsConfigurator(new HttpsConfigurator(tls));
                server = https;
            }
            server.createContext("/", this::serve);
            server.start();
        }

        DriveSync client() throws IOException {
            return client("http", "127.0.0.1");
        }

        DriveSync client(String scheme, String host) throws IOException {
            return new DriveSync(new URL(scheme, host, server.getAddress().getPort(), "/dav/"),
                    "fixture@example.invalid", "fixture-password");
        }

        private void serve(HttpExchange exchange) throws IOException {
            try {
                String path = exchange.getRequestURI().getPath();
                String method = exchange.getRequestMethod();
                if (!path.startsWith(FOLDER) && !path.equals(FOLDER.substring(0, FOLDER.length() - 1))) {
                    external++;
                    exchange.sendResponseHeaders(404, -1);
                    return;
                }
                if (!"Basic Zml4dHVyZUBleGFtcGxlLmludmFsaWQ6Zml4dHVyZS1wYXNzd29yZA=="
                        .equals(exchange.getRequestHeaders().getFirst("Authorization"))) {
                    exchange.sendResponseHeaders(401, -1);
                    return;
                }
                byte[] request = exchange.getRequestBody().readAllBytes();
                if ("PROPFIND".equals(method)) {
                    listings++;
                    require("1".equals(exchange.getRequestHeaders().getFirst("Depth")));
                    if (redirect) {
                        exchange.getResponseHeaders().set("Location", "/external");
                        exchange.sendResponseHeaders(302, -1);
                    } else if (listOverride != null) {
                        respond(exchange, 207, listOverride, true);
                    } else if (!exists) {
                        exchange.sendResponseHeaders(404, -1);
                    } else {
                        StringBuilder xml = new StringBuilder("<d:multistatus xmlns:d=\"DAV:\">");
                        for (Map.Entry<String, String> file : files.entrySet()) {
                            xml.append("<d:response><d:href>").append(FOLDER).append(file.getKey())
                                    .append(".json</d:href><d:propstat><d:prop><d:getetag>")
                                    .append(etag(file.getValue())).append("</d:getetag></d:prop>")
                                    .append("<d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>");
                        }
                        respond(exchange, 207, xml.append("</d:multistatus>").toString(), true);
                    }
                } else if ("MKCOL".equals(method)) {
                    exists = true;
                    mkcols++;
                    exchange.sendResponseHeaders(201, -1);
                } else {
                    String device = path.substring(FOLDER.length(), path.length() - 5);
                    if ("GET".equals(method)) {
                        reads++;
                        String file = files.get(device);
                        if (file == null) exchange.sendResponseHeaders(404, -1);
                        else {
                            if (!omitGetTag) exchange.getResponseHeaders().set("ETag", etag(file));
                            respond(exchange, 200, file, false);
                        }
                    } else if ("PUT".equals(method)) {
                        writes++;
                        String document = new String(request, StandardCharsets.UTF_8);
                        JsonElement parsed = JsonParser.parseString(document);
                        require(parsed.isJsonObject());
                        files.put(device, document);
                        exchange.sendResponseHeaders(204, -1);
                    } else {
                        exchange.sendResponseHeaders(405, -1);
                    }
                }
            } finally {
                exchange.close();
            }
        }

        private static String etag(String content) {
            return "\"" + Integer.toHexString(content.hashCode()) + "\"";
        }

        private static void respond(HttpExchange exchange, int status, String data, boolean chunked)
                throws IOException {
            byte[] body = data.getBytes(StandardCharsets.UTF_8);
            exchange.sendResponseHeaders(status, chunked ? 0 : body.length);
            exchange.getResponseBody().write(body);
        }

        @Override public void close() {
            server.stop(0);
        }
    }
}
