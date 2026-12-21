package com.deskcard.mobile;

import com.google.gson.JsonElement;
import com.google.gson.JsonObject;
import com.google.gson.JsonPrimitive;
import java.io.BufferedWriter;
import java.io.IOException;
import java.io.OutputStream;
import java.io.OutputStreamWriter;
import java.io.Writer;
import java.nio.charset.StandardCharsets;
import java.security.DigestOutputStream;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Base64;
import java.util.Map;
import java.util.TreeMap;

/** Matches the bytes hashed by DailyReview.Digest on Windows. Gson's normal
 * JSON escaping and member order differ from DataContractJsonSerializer. */
final class ReviewSignature {
    private static final String HEX = "0123456789abcdef";

    private ReviewSignature() { }

    static boolean matches(JsonObject task, String expected) {
        if (expected == null || expected.length() != 44) return false;
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            // Completion images may be large. Hash incrementally without building
            // another string containing the entire task and its children.
            OutputStream discard = new OutputStream() {
                @Override public void write(int b) { }
                @Override public void write(byte[] bytes, int start, int length) { }
            };
            try (Writer out = new BufferedWriter(new OutputStreamWriter(
                    new DigestOutputStream(discard, digest), StandardCharsets.UTF_8))) {
                write(out, task, true);
            }
            return expected.equals(Base64.getEncoder().encodeToString(digest.digest()));
        } catch (IOException | NoSuchAlgorithmException error) {
            return false;
        }
    }

    private static void write(Writer out, JsonElement element, boolean root) throws IOException {
        if (element.isJsonObject()) {
            Map<String, JsonElement> members = new TreeMap<>();
            for (Map.Entry<String, JsonElement> field : element.getAsJsonObject().entrySet())
                members.put(field.getKey(), field.getValue());
            if (root) {
                members.remove("Reviews");
                members.put("Expanded", new JsonPrimitive(true));
            }
            out.write('{');
            boolean comma = false;
            for (Map.Entry<String, JsonElement> field : members.entrySet()) {
                if (comma) out.write(',');
                quote(out, field.getKey());
                out.write(':');
                write(out, field.getValue(), false);
                comma = true;
            }
            out.write('}');
        } else if (element.isJsonArray()) {
            out.write('[');
            boolean comma = false;
            for (JsonElement value : element.getAsJsonArray()) {
                if (comma) out.write(',');
                write(out, value, false);
                comma = true;
            }
            out.write(']');
        } else if (element.isJsonNull()) {
            out.write("null");
        } else if (element.getAsJsonPrimitive().isString()) {
            quote(out, element.getAsString());
        } else {
            out.write(element.getAsString());
        }
    }

    private static void quote(Writer out, String text) throws IOException {
        out.write('"');
        int start = 0;
        for (int i = 0; i < text.length(); i++) {
            char ch = text.charAt(i);
            boolean escape = ch == '/' || ch == '"' || ch == '\\';
            if (!escape && ch >= 0x20 && ch != 0x85 && ch != 0x2028 && ch != 0x2029
                    && !Character.isSurrogate(ch) && ch < 0xfffe) continue;
            out.write(text, start, i - start);
            out.write('\\');
            if (escape) out.write(ch);
            else {
                out.write('u');
                for (int shift = 12; shift >= 0; shift -= 4) out.write(HEX.charAt((ch >> shift) & 15));
            }
            start = i + 1;
        }
        out.write(text, start, text.length() - start);
        out.write('"');
    }
}
