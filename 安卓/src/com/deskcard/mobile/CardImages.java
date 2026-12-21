package com.deskcard.mobile;

import android.content.ContentResolver;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.net.Uri;
import android.os.Handler;
import android.os.Looper;
import android.util.Base64;
import android.util.Base64InputStream;

import java.io.ByteArrayInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.function.Consumer;

/** Decode only sampled bitmaps. Imported photos are normalized to desktop-compatible PNG. */
final class CardImages {
    private static final ExecutorService IO = Executors.newSingleThreadExecutor();
    private static final Handler MAIN = new Handler(Looper.getMainLooper());

    private interface Source { InputStream open() throws IOException; }

    static void read(ContentResolver resolver, Uri uri, Consumer<String> done) {
        IO.execute(() -> {
            String encoded = null;
            try {
                Source source = () -> resolver.openInputStream(uri);
                Bitmap bitmap = decode(source, 3200);
                if (bitmap != null) {
                    int orientation = ExifInterface.ORIENTATION_NORMAL;
                    try (InputStream stream = source.open()) {
                        if (stream != null) orientation = new ExifInterface(stream).getAttributeInt(
                                ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL);
                    } catch (IOException | RuntimeException ignored) { }
                    Matrix matrix = new Matrix();
                    switch (orientation) {
                        case ExifInterface.ORIENTATION_ROTATE_90: matrix.setRotate(90); break;
                        case ExifInterface.ORIENTATION_ROTATE_180: matrix.setRotate(180); break;
                        case ExifInterface.ORIENTATION_ROTATE_270: matrix.setRotate(270); break;
                        case ExifInterface.ORIENTATION_FLIP_HORIZONTAL: matrix.setScale(-1, 1); break;
                        case ExifInterface.ORIENTATION_FLIP_VERTICAL: matrix.setScale(1, -1); break;
                        case ExifInterface.ORIENTATION_TRANSPOSE: matrix.setRotate(90); matrix.postScale(-1, 1); break;
                        case ExifInterface.ORIENTATION_TRANSVERSE: matrix.setRotate(270); matrix.postScale(-1, 1); break;
                        default: break;
                    }
                    if (!matrix.isIdentity()) {
                        Bitmap old = bitmap;
                        bitmap = Bitmap.createBitmap(old, 0, 0, old.getWidth(), old.getHeight(), matrix, true);
                        if (bitmap != old) old.recycle();
                    }
                    ByteArrayOutputStream buffer = new ByteArrayOutputStream();
                    try {
                        if (bitmap.compress(Bitmap.CompressFormat.PNG, 100, buffer)) {
                            bitmap.recycle();
                            encoded = Base64.encodeToString(buffer.toByteArray(), Base64.NO_WRAP);
                        }
                    } finally { if (!bitmap.isRecycled()) bitmap.recycle(); }
                }
            } catch (IOException | RuntimeException | OutOfMemoryError unreadable) {
                // Keep the draft and all other attachments.
            }
            String result = encoded;
            MAIN.post(() -> done.accept(result));
        });
    }

    static void preview(String png, int edge, Consumer<Bitmap> done) {
        IO.execute(() -> {
            Bitmap decoded = null;
            try {
                byte[] source = png.getBytes(StandardCharsets.US_ASCII);
                decoded = decode(() -> new Base64InputStream(new ByteArrayInputStream(source), Base64.DEFAULT), edge);
            } catch (IOException | RuntimeException | OutOfMemoryError unreadable) {
                // Never discard the original data if a preview cannot be decoded.
            }
            Bitmap result = decoded;
            MAIN.post(() -> done.accept(result));
        });
    }

    private static Bitmap decode(Source source, int edge) throws IOException {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        try (InputStream stream = source.open()) {
            if (stream == null) return null;
            BitmapFactory.decodeStream(stream, null, options);
        }
        if (options.outWidth <= 0 || options.outHeight <= 0) return null;
        int longest = Math.max(options.outWidth, options.outHeight);
        options.inSampleSize = 1;
        while (longest / options.inSampleSize > edge ||
                (long) (options.outWidth / options.inSampleSize) * (options.outHeight / options.inSampleSize) > 4_500_000L) {
            options.inSampleSize *= 2;
        }
        options.inJustDecodeBounds = false;
        try (InputStream stream = source.open()) {
            return stream == null ? null : BitmapFactory.decodeStream(stream, null, options);
        }
    }
}
