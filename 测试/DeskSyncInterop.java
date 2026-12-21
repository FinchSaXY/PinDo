package com.deskcard.mobile;

import com.google.gson.Gson;
import com.google.gson.GsonBuilder;
import com.google.gson.JsonObject;
import com.google.gson.JsonParser;

import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;

public final class DeskSyncInterop {
    private static JsonObject optionalObject(JsonObject json, String key) {
        return json.get(key).isJsonNull() ? null : json.getAsJsonObject(key);
    }

    public static void main(String[] args) throws Exception {
        String device = args[2];
        String input = new String(Files.readAllBytes(Paths.get(args[3])), StandardCharsets.UTF_8);
        JsonObject request = JsonParser.parseString(input).getAsJsonObject();
        DriveSync client = new DriveSync(new URL(args[1]), "sync@example.invalid", "fake-app-password");
        DriveSync.Result result = client.pull(request.getAsJsonObject("local"),
                optionalObject(request, "baseline"), optionalObject(request, "document"), device);
        TaskData mobileData = TaskData.fromSnapshot(result.snapshot);
        if (!DriveSync.equivalent(result.snapshot, mobileData.snapshot()))
            throw new AssertionError("Android task model changed the Windows snapshot");
        if (result.needsPublish) client.publish(device, result.document);
        JsonObject response = new JsonObject();
        response.add("snapshot", result.snapshot);
        response.add("document", result.document);
        response.addProperty("conflicts", result.conflicts);
        response.addProperty("needsPublish", result.needsPublish);
        Gson json = new GsonBuilder().serializeNulls().create();
        Files.write(Paths.get(args[4]), json.toJson(response).getBytes(StandardCharsets.UTF_8));
    }
}
