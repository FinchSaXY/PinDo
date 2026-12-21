package com.deskcard.mobile;

import android.content.Context;
import android.security.keystore.KeyGenParameterSpec;
import android.security.keystore.KeyProperties;
import android.util.AtomicFile;

import com.google.gson.JsonObject;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileNotFoundException;
import java.io.FileOutputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.KeyStore;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.Base64;
import java.util.Locale;
import java.util.UUID;

import javax.crypto.Cipher;
import javax.crypto.KeyGenerator;
import javax.crypto.SecretKey;
import javax.crypto.spec.GCMParameterSpec;

final class SyncAccount {
    private static final String KEY = "deskcard.sync.settings.v1";
    private static final int VERSION = 1;
    private static final int IV_LENGTH = 12;
    private static final int MAX_BYTES = 4096;

    final String email;
    final String password;
    final String device;
    final String accountId;
    final boolean enabled;

    SyncAccount(String email, String password, SyncAccount previous, boolean enabled) {
        this(email, password, previous == null ? UUID.randomUUID().toString() : previous.device, enabled);
    }

    private SyncAccount(String email, String password, String device, boolean enabled) {
        this.email = email;
        this.password = password;
        this.device = device;
        this.accountId = accountId(email);
        this.enabled = enabled;
    }

    String historyKey() {
        return device + "." + accountId;
    }

    private static String accountId(String email) {
        try {
            byte[] address = email.toLowerCase(Locale.ROOT).getBytes(StandardCharsets.UTF_8);
            return Base64.getUrlEncoder().withoutPadding().encodeToString(MessageDigest.getInstance("SHA-256").digest(address));
        } catch (NoSuchAlgorithmException error) {
            throw new IllegalStateException("SHA-256 unavailable", error);
        }
    }

    static SyncAccount load(Context context) throws IOException {
        AtomicFile file = file(context);
        try (FileInputStream input = file.openRead()) {
            int size = (int) Math.min(input.getChannel().size(), MAX_BYTES + 1L);
            if (size < 1 + IV_LENGTH + 16 || size > MAX_BYTES || input.read() != VERSION) {
                throw new IOException("Invalid sync settings file");
            }
            byte[] iv = new byte[IV_LENGTH];
            byte[] encrypted = new byte[size - 1 - IV_LENGTH];
            java.io.DataInputStream data = new java.io.DataInputStream(input);
            data.readFully(iv);
            data.readFully(encrypted);
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.DECRYPT_MODE, key(false), new GCMParameterSpec(128, iv));
            JsonObject settings = TaskData.readJson(new ByteArrayInputStream(cipher.doFinal(encrypted))).getAsJsonObject();
            String email = settings.get("email").getAsString();
            String password = settings.get("password").getAsString();
            String device = UUID.fromString(settings.get("device").getAsString()).toString();
            boolean enabled = settings.get("enabled").getAsBoolean();
            if (email.isEmpty() || password.isEmpty()) throw new IOException("Empty credentials");
            return new SyncAccount(email, password, device, enabled);
        } catch (FileNotFoundException failure) {
            File base = file.getBaseFile();
            if (base.exists() || new File(base.getPath() + ".bak").exists()) throw failure;
            return null;
        } catch (GeneralSecurityException | RuntimeException failure) {
            throw new IOException("Cannot read encrypted sync settings", failure);
        }
    }

    static void store(Context context, SyncAccount account) throws IOException {
        JsonObject settings = new JsonObject();
        settings.addProperty("email", account.email);
        settings.addProperty("password", account.password);
        settings.addProperty("device", account.device);
        settings.addProperty("enabled", account.enabled);
        byte[] encrypted;
        byte[] iv;
        try {
            Cipher cipher = Cipher.getInstance("AES/GCM/NoPadding");
            cipher.init(Cipher.ENCRYPT_MODE, key(true));
            iv = cipher.getIV();
            encrypted = cipher.doFinal(settings.toString().getBytes(StandardCharsets.UTF_8));
        } catch (GeneralSecurityException | RuntimeException failure) {
            throw new IOException("Cannot encrypt sync settings", failure);
        }
        if (iv.length != IV_LENGTH || encrypted.length + IV_LENGTH + 1 > MAX_BYTES) {
            throw new IOException("Invalid settings size");
        }
        AtomicFile file = file(context);
        FileOutputStream output = file.startWrite();
        try {
            output.write(VERSION);
            output.write(iv);
            output.write(encrypted);
            output.getFD().sync();
            file.finishWrite(output);
        } catch (IOException | RuntimeException failure) {
            file.failWrite(output);
            throw failure;
        }
        File base = file.getBaseFile();
        if (!base.isFile() || new File(base.getPath() + ".new").exists()) {
            throw new IOException("Sync settings were not committed");
        }
    }

    private static AtomicFile file(Context context) {
        return new AtomicFile(new File(context.getFilesDir(), "deskcard-sync-settings"));
    }

    private static SecretKey key(boolean create) throws GeneralSecurityException, IOException {
        KeyStore store = KeyStore.getInstance("AndroidKeyStore");
        store.load(null);
        if (store.containsAlias(KEY)) return (SecretKey) store.getKey(KEY, null);
        if (!create) throw new GeneralSecurityException("Sync settings key is missing");
        KeyGenerator generator = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore");
        generator.init(new KeyGenParameterSpec.Builder(KEY, KeyProperties.PURPOSE_ENCRYPT | KeyProperties.PURPOSE_DECRYPT)
            .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
            .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
            .build());
        return generator.generateKey();
    }
}
