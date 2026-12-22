package com.deskcard.mobile;

import android.content.ClipData;
import android.content.ClipDescription;
import android.content.Intent;
import android.util.Patterns;

/** Receive just a text value. Never resolve URIs, launch embedded intents or keep spans. */
final class TextCapture {
    static final int LIMIT = 4096;
    static boolean accepts(String action) {
        return Intent.ACTION_PROCESS_TEXT.equals(action) || Intent.ACTION_SEND.equals(action);
    }

    static String read(Intent intent) {
        try {
            if (intent == null || !accepts(intent.getAction()) || !"text/plain".equalsIgnoreCase(intent.getType())
                    || intent.getData() != null || intent.hasExtra(Intent.EXTRA_STREAM)) return null;
            boolean selected = Intent.ACTION_PROCESS_TEXT.equals(intent.getAction());
            CharSequence text = intent.getCharSequenceExtra(selected ? Intent.EXTRA_PROCESS_TEXT : Intent.EXTRA_TEXT);
            if (text == null && !selected) return clip(intent.getClipData());
            return plain(text);
        } catch (RuntimeException malformed) {
            return null;
        }
    }

    static boolean accepts(ClipDescription description) {
        if (description == null) return false;
        try {
            for (int i = 0; i < description.getMimeTypeCount(); i++) {
                String type = description.getMimeType(i);
                if (type == null) continue;
                int suffix = type.indexOf(';');
                String mime = (suffix < 0 ? type : type.substring(0, suffix)).trim();
                // Some apps advertise only HTML. clip() still requires the inline text fallback.
                if (ClipDescription.MIMETYPE_TEXT_PLAIN.equalsIgnoreCase(mime)
                        || ClipDescription.MIMETYPE_TEXT_HTML.equalsIgnoreCase(mime)) return true;
            }
        } catch (RuntimeException malformed) {
            return false;
        }
        return false;
    }

    static String clip(ClipData clip) {
        try {
            if (clip == null || clip.getItemCount() != 1 || !accepts(clip.getDescription())) return null;
            ClipData.Item item = clip.getItemAt(0);
            if (item.getUri() != null || item.getIntent() != null) return null;
            return plain(item.getText());
        } catch (RuntimeException malformed) {
            return null;
        }
    }

    // When no title is found the parser can return the original text as a
    // display fallback. A time alone must never become a one-tap task.
    static boolean hasTask(NoticeParser.Result result) {
        if (!result.hasTitle) return false;
        String title = NoticeParser.DATE.matcher(result.title).replaceAll("");
        title = NoticeParser.TIME.matcher(title).replaceAll("")
                .replaceAll("(?:半|[0-9零〇一二两三四五六七八九十]+)个?(?:小时|分钟)后|提醒我|记得", "")
                .replaceAll("凌晨|早上?|上午|中午|下午(?!茶)|傍晚|晚上?", "");
        return title.codePoints().anyMatch(Character::isLetter);
    }

    // Only apply clipboard heuristics to the paste button. A share, a drop
    // or an explicitly typed task is already a deliberate choice of text.
    static boolean canPreview(NoticeParser.Result result) {
        String text = result.source.trim();
        if (!hasTask(result) || Patterns.WEB_URL.matcher(text).matches()
                || Patterns.EMAIL_ADDRESS.matcher(text).matches()
                || text.matches("(?i)(?:[a-z]+://|www\\.)\\S+")) return false;
        return !result.date.isEmpty() || !result.location.isEmpty() || !result.evidence.isEmpty()
                || NoticeParser.TIME.matcher(result.title).find()
                || result.title.codePoints().filter(Character::isLetter).limit(2).count() == 2;
    }

    private static String plain(CharSequence text) {
        if (text == null || text.length() > LIMIT) return null;
        String value = text.toString();
        return value.trim().isEmpty() || value.indexOf('\0') >= 0 ? null : value;
    }
}
