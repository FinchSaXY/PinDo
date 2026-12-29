package com.deskcard.mobile;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.net.URI;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicLong;

// Simulate timer ticks with either a warm cache or just the previous checkpoint.
public final class DeskSyncPolling {
    public static void main(String[] args) throws Exception {
        DriveSync client = null;
        AtomicLong now = new AtomicLong(System.currentTimeMillis());
        JsonObject empty = JsonParser.parseString("{\"tasks\":[],\"colors\":{},\"statuses\":{}}").getAsJsonObject();
        JsonObject snapshot = null, document = null;
        JsonObject verified = null;
        boolean restart = "restart".equals(args[3]);
        long pause = TimeUnit.HOURS.toMillis(Long.parseLong(args[4]));
        int rounds = Integer.parseInt(args[2]);
        for (int i = 0; i < rounds; i++) {
            if (client == null || restart)
                client = new DriveSync(URI.create(args[0]), "sync@example.invalid", "fake-app-password", now::get);
            DriveSync.Result result = client.pull(snapshot == null ? empty : snapshot, snapshot, document, args[1],
                    true, verified);
            if (i < 5 && result.needsPublish) throw new AssertionError("Spurious upload after restart");
            if (i >= 5 && !result.needsPublish) throw new AssertionError("Lost pending upload");
            if (restart) verified = JsonParser.parseString(result.verifiedFiles.toString()).getAsJsonObject();
            snapshot = result.snapshot;
            document = result.document;
            System.out.println(snapshot);
            if (i == 0) now.addAndGet(pause);
        }
    }
}
