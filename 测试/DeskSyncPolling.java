package com.deskcard.mobile;

import com.google.gson.JsonObject;
import com.google.gson.JsonParser;
import java.net.URL;

// Keep one download cache alive across the simulated timer ticks.
public final class DeskSyncPolling {
    public static void main(String[] args) throws Exception {
        DriveSync client = new DriveSync(new URL(args[0]), "sync@example.invalid", "fake-app-password");
        JsonObject empty = JsonParser.parseString("{\"tasks\":[],\"colors\":{},\"statuses\":{}}").getAsJsonObject();
        JsonObject snapshot = null, document = null;
        JsonObject verified = null;
        boolean restart = args.length > 3;
        int rounds = Integer.parseInt(args[2]);
        for (int i = 0; i < rounds; i++) {
            if (restart) client = new DriveSync(new URL(args[0]), "sync@example.invalid", "fake-app-password");
            DriveSync.Result result = client.pull(snapshot == null ? empty : snapshot, snapshot, document, args[1],
                    true, verified);
            if (i < 5 && result.needsPublish) throw new AssertionError("Spurious upload after restart");
            if (i >= 5 && !result.needsPublish) throw new AssertionError("Lost pending upload");
            if (restart) verified = JsonParser.parseString(result.verifiedFiles.toString()).getAsJsonObject();
            snapshot = result.snapshot;
            document = result.document;
            System.out.println(snapshot);
        }
    }
}
