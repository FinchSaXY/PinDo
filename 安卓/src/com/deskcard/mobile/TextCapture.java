package com.deskcard.mobile;

import android.content.ClipData;
import android.content.ClipDescription;
import android.content.Intent;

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

    private static String plain(CharSequence text) {
        if (text == null || text.length() > LIMIT) return null;
        String value = text.toString();
        return value.trim().isEmpty() || value.indexOf('\0') >= 0 ? null : value;
    }
}
