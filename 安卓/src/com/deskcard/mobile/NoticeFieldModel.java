package com.deskcard.mobile;

import java.io.BufferedInputStream;
import java.io.ByteArrayInputStream;
import java.io.DataInputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.text.Normalizer;
import java.util.Base64;
import java.util.HashMap;
import java.util.zip.GZIPInputStream;

/** Embedded CRF. Feature keys, Viterbi tie order and scoring match NoticeFieldModel.cs. */
final class NoticeFieldModel {
    private static final int TAGS = 9;
    private static final int SCALE = 2048;
    private static final short[][] edges = new short[TAGS][TAGS];
    private static final HashMap<String,short[]> weights = load();

    static final class Result {
        final String[] values = {"", "", "", ""};
        final double[] margins = new double[4];
        final int[] spans = new int[4];

        String single(int field, double min) {
            return spans[field] == 1 && margins[field] >= min ? values[field].trim() : "";
        }
    }

    private static short[] readRow(DataInputStream input) throws IOException {
        short[] row = new short[TAGS];
        for (int i = 0; i < TAGS; i++) row[i] = Short.reverseBytes(input.readShort());
        return row;
    }

    private static HashMap<String,short[]> load() {
        byte[] bytes = Base64.getDecoder().decode(NoticeWeights.encoded());
        try (DataInputStream input = new DataInputStream(new BufferedInputStream(
                new GZIPInputStream(new ByteArrayInputStream(bytes))))) {
            int count = Integer.reverseBytes(input.readInt());
            if (count < 1 || count > 500000) throw new IOException("invalid feature count");
            HashMap<String,short[]> model = new HashMap<>(count * 4 / 3 + 1);
            for (int k = 0; k < TAGS; k++) edges[k] = readRow(input);
            for (int k = 0; k < count; k++) {
                byte[] key = new byte[input.readUnsignedByte()];
                input.readFully(key);
                model.put(new String(key, StandardCharsets.UTF_8), readRow(input));
            }
            if (input.read() != -1 || model.size() != count) throw new IOException("invalid notice model");
            return model;
        } catch (IOException e) {
            throw new IllegalStateException("不能读取内置通知模型", e);
        }
    }

    private static char token(char c) {
        if (c >= '0' && c <= '9') return '0';
        if (c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z') return 'a';
        if (c == ' ') return '_';
        return c == ':' ? '：' : c;
    }

    private static char shape(char c) {
        if (c == '0') return 'D';
        if (c == 'a') return 'L';
        if ("零〇一二三四五六七八九十两".indexOf(c) >= 0) return 'N';
        if ("年月日号时点分周上下早晚午半天".indexOf(c) >= 0) return c;
        return c >= '\u4e00' && c <= '\u9fff' ? 'H' : c;
    }

    private static void add(int[] row, short[] vector) {
        if (vector != null) for (int j = 0; j < TAGS; j++) row[j] += vector[j];
    }

    private static int[][] emissions(String text) {
        char[] tokens = ("^^^" + text + "$$$").toCharArray();
        char[] shapes = new char[tokens.length];
        for (int i = 0; i < tokens.length; i++) {
            tokens[i] = token(tokens[i]);
            shapes[i] = shape(tokens[i]);
        }
        int[][] scores = new int[text.length()][TAGS];
        short[] bias = weights.get("bias");
        char[] key = new char[6];
        for (int i = 0; i < scores.length; i++) {
            add(scores[i], bias);
            for (int kind = 0; kind < 2; kind++) {
                char[] data = kind == 0 ? tokens : shapes;
                key[0] = kind == 0 ? 'w' : 's';
                for (int width = 1; width <= 3; width++) {
                    key[1] = (char)('0' + width);
                    for (int start = width == 3 ? 0 : 1; start <= 6 - width; start++) {
                        key[2] = (char)('0' + start);
                        System.arraycopy(data, i + start, key, 3, width);
                        add(scores[i], weights.get(new String(key, 0, width + 3)));
                    }
                }
            }
        }
        return scores;
    }

    static String normalize(String text) {
        return Normalizer.normalize(text, Normalizer.Form.NFKC).replaceAll("[\\s\\p{Z}\\u0085]+", " ").trim();
    }

    static Result predict(String text) {
        Result result = new Result();
        if (text == null || text.isEmpty() || text.length() > 4096) return result;
        text = normalize(text);
        int n = text.length();
        if (n == 0 || n > 4096) return result;
        int[][] scores = emissions(text);
        long[][] best = new long[n][TAGS];
        byte[][] prev = new byte[n][TAGS];
        for (int y = 0; y < TAGS; y++) best[0][y] = scores[0][y];
        for (int i = 1; i < n; i++) {
            for (int y = 0; y < TAGS; y++) {
                long maximum = Long.MIN_VALUE;
                for (int a = 0; a < TAGS; a++) {
                    long value = best[i-1][a] + edges[a][y];
                    if (value > maximum) {
                        maximum = value;
                        prev[i][y] = (byte)a;
                    }
                }
                best[i][y] = maximum + scores[i][y];
            }
        }
        int[] tags = new int[n];
        for (int y = 1; y < TAGS; y++) {
            if (best[n-1][y] > best[n-1][tags[n-1]]) tags[n-1] = y;
        }
        for (int i = n-1; i > 0; i--) tags[i-1] = prev[i][tags[i]];

        // Minimum score gap to a competing tag along each extracted span.
        double[] gaps = new double[n];
        long[] tail = new long[TAGS], temp = new long[TAGS];
        long optimum = best[n-1][tags[n-1]];
        for (int i = n-1; i >= 0; i--) {
            long alternative = Long.MIN_VALUE;
            for (int y = 0; y < TAGS; y++) {
                if (y != tags[i]) alternative = Math.max(alternative, best[i][y] + tail[y]);
                long maximum = Long.MIN_VALUE;
                for (int b = 0; b < TAGS; b++)
                    maximum = Math.max(maximum, tail[b] + edges[y][b] + scores[i][b]);
                temp[y] = maximum;
            }
            gaps[i] = (optimum - alternative) / (double)SCALE;
            long[] swap = temp;
            temp = tail;
            tail = swap;
        }

        StringBuilder[] values = new StringBuilder[4];
        for (int i = 0; i < n;) {
            if (tags[i] == 0) { i++; continue; }
            int start = i, field = (tags[i] - 1) / 2;
            double margin = gaps[i++];
            while (i < n && tags[i] == field*2+2) margin = Math.min(margin, gaps[i++]);
            if (result.spans[field]++ == 0) values[field] = new StringBuilder();
            else values[field].append('|');
            values[field].append(text, start, i);
            result.margins[field] = margin;
        }
        for (int field = 0; field < 4; field++) {
            if (values[field] != null) result.values[field] = values[field].toString();
        }
        return result;
    }
}
