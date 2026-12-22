package com.deskcard.mobile;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.charset.StandardCharsets;
import java.util.Base64;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Locale;
import java.util.Map;

import static com.deskcard.mobile.TaskCategoryWeights.LABELS;

/** Same distinct character n-grams, label order and quantized weights as TaskCategoryModel.cs. */
final class TaskCategoryModel {
    private static final Map<String, short[]> WEIGHTS = load();

    private static Map<String, short[]> load() {
        ByteBuffer input = ByteBuffer.wrap(Base64.getDecoder().decode(TaskCategoryWeights.encoded()))
                .order(ByteOrder.LITTLE_ENDIAN);
        Map<String, short[]> model = new HashMap<>();
        // Each gram takes at most nine UTF-8 bytes, so its .NET length prefix is one byte.
        while (input.hasRemaining()) {
            byte[] key = new byte[input.get() & 0xff];
            input.get(key);
            short[] row = new short[LABELS.length];
            for (int k = 0; k < row.length; k++) row[k] = input.getShort();
            model.put(new String(key, StandardCharsets.UTF_8), row);
        }
        return model;
    }

    /** null leaves the choice to the board. An isolated character never decides a category. */
    static String predict(String text) {
        if (text == null || text.isEmpty() || text.length() > 4096) return null;
        String lower = text.toLowerCase(Locale.ROOT);
        int[] scores = new int[LABELS.length];
        HashSet<String> seen = new HashSet<>();
        boolean phrase = false;
        int run = 0;
        for (int i = 0; i < lower.length(); i++) {
            char c = lower.charAt(i);
            if (!(c >= '\u4e00' && c <= '\u9fff' || c >= 'a' && c <= 'z')) {
                run = 0;
                continue;
            }
            run = Math.min(3, run + 1);
            for (int n = 1; n <= run; n++) {
                String gram = lower.substring(i + 1 - n, i + 1);
                short[] row = WEIGHTS.get(gram);
                if (row == null || !seen.add(gram)) continue;
                if (n >= 2) phrase = true;
                for (int k = 0; k < row.length; k++) scores[k] += row[k];
            }
        }
        if (!phrase) return null;
        int best = 0;
        for (int k = 1; k < scores.length; k++)
            if (scores[k] > scores[best]) best = k;
        double sum = 0;
        for (int score : scores) sum += Math.exp((score - scores[best]) / TaskCategoryWeights.SCALE);
        return 1.0 / sum >= TaskCategoryWeights.CUTOFF ? LABELS[best] : null;
    }
}
