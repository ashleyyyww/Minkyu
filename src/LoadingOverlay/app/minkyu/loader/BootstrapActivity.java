package app.minkyu.loader;

import android.app.Activity;
import android.content.Intent;
import android.os.Bundle;
import android.util.Log;
import java.io.*;
import java.security.MessageDigest;

/** Finish the expansion transfer before constructing Unity's resource system. */
public final class BootstrapActivity extends Activity {
    private static final String EXPANSION = "main.637.com.prpr.musedash.obb";
    private static final long LIMIT = 4L * 1024 * 1024 * 1024;

    @Override protected void onCreate(Bundle state) {
        setTheme(android.R.style.Theme_Material_NoActionBar_Fullscreen);
        requestWindowFeature(android.view.Window.FEATURE_NO_TITLE);
        super.onCreate(state);
        getWindow().getDecorView().setSystemUiVisibility(
                android.view.View.SYSTEM_UI_FLAG_FULLSCREEN | android.view.View.SYSTEM_UI_FLAG_HIDE_NAVIGATION |
                android.view.View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | android.view.View.SYSTEM_UI_FLAG_LAYOUT_STABLE |
                android.view.View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | android.view.View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
        getWindow().addFlags(android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        LoadingOverlay.update(this, "Checking game files", 0);
        beginPreparation();
    }

    private static final int STORAGE_REQUEST = 637;
    private static final Object PREPARATION_LOCK = new Object();
    private boolean preparing;
    private volatile boolean destroyed;

    @Override protected void onDestroy() {
        destroyed = true;
        super.onDestroy();
    }

    private void storageDenied() {
        new android.app.AlertDialog.Builder(this)
                .setMessage("Allow file access to start Muse Dash.")
                .setPositiveButton("Try again", (dialog, which) -> beginPreparation())
                .setNegativeButton("Close", (dialog, which) -> finish())
                .setOnCancelListener(dialog -> finish())
                .show();
    }
    private void beginPreparation() {
        if (preparing) return;
        if (android.os.Build.VERSION.SDK_INT >= 30 && !android.os.Environment.isExternalStorageManager()) {
            startActivityForResult(new Intent(android.provider.Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION,
                    android.net.Uri.parse("package:" + getPackageName())), STORAGE_REQUEST);
            return;
        }
        if (android.os.Build.VERSION.SDK_INT < 30 && checkSelfPermission("android.permission.WRITE_EXTERNAL_STORAGE") != android.content.pm.PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[] { "android.permission.WRITE_EXTERNAL_STORAGE" }, STORAGE_REQUEST);
            return;
        }
        preparing = true;
        new Thread(new Runnable() {
            public void run() {
                try {
                    synchronized (PREPARATION_LOCK) {
                        if (destroyed) return;
                        prepareExpansion();
                        if (destroyed) return;
                        RuntimeCache.prepare(BootstrapActivity.this);
                    }
                    runOnUiThread(new Runnable() {
                        public void run() {
                            if (isFinishing() || isDestroyed()) return;
                            Intent game = new Intent(getIntent());
                            game.setClass(BootstrapActivity.this, LoadingActivity.class);
                            game.setFlags(game.getFlags() & ~(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TASK));
                            startActivity(game);
                            finish();
                        }
                    });
                } catch (Exception error) {
                    if (destroyed) return;
                    Log.e("MinkyuBootstrap", "MK_EARLY_DATA_FAILED", error);
                    LoadingOverlay.update(BootstrapActivity.this, "Open Muse Dash from Minkyu to finish setup", 0);
                }
            }
        }, "MinkyuGameData").start();
    }

    @Override protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != STORAGE_REQUEST || android.os.Build.VERSION.SDK_INT < 30) return;
        if (android.os.Environment.isExternalStorageManager()) beginPreparation();
        else storageDenied();
    }

    @Override public void onRequestPermissionsResult(int request, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(request, permissions, results);
        if (request != STORAGE_REQUEST) return;
        if (results.length > 0 && results[0] == android.content.pm.PackageManager.PERMISSION_GRANTED) beginPreparation();
        else storageDenied();
    }

    private void prepareExpansion() throws Exception {
        File directory = getObbDir();
        if (directory == null || (!directory.isDirectory() && !directory.mkdirs()))
            throw new IOException("Game data directory unavailable");
        File destination = new File(directory, EXPANSION);
        String uri = getIntent().getStringExtra("minkyu.expansion");
        String sha = getIntent().getStringExtra("minkyu.expansion.sha256");
        if (uri == null || sha == null) {
            if (!destination.isFile() || destination.length() <= 0) throw new IOException("Open from Minkyu");
        } else {
            if (!uri.equals("content://app.minkyu.manager.library/expansion") || !sha.matches("[a-fA-F0-9]{64}"))
                throw new IOException("Invalid game data source");
            sha = sha.toLowerCase(java.util.Locale.ROOT);
            if (!verified(destination, sha)) copyExpansion(destination, android.net.Uri.parse(uri), sha);
        }
        // The repack's extractor must see its completion flag before Unity loads its plug-in.
        getSharedPreferences(getPackageName() + "_dataprefs", MODE_PRIVATE).edit()
                .putBoolean("extracted", true).commit();
        Log.i("MinkyuBootstrap", "MK_EARLY_DATA_READY bytes=" + destination.length());
    }

    private boolean verified(File file, String sha) throws Exception {
        if (!file.isFile() || file.length() <= 0 || file.length() > LIMIT) return false;
        File receipt = new File(file.getPath() + ".minkyu-verified");
        String before = stamp(file, sha);
        if (receipt.isFile() && receipt.length() <= 160) {
            try (BufferedReader reader = new BufferedReader(new FileReader(receipt))) {
                if (before.equals(reader.readLine())) return true;
            } catch (IOException ignored) { }
        }
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        byte[] buffer = new byte[128 * 1024];
        try (InputStream input = new FileInputStream(file)) {
            int count;
            long total = 0;
            while ((count = input.read(buffer)) != -1) {
                if (destroyed) throw new IOException("Game launch closed");
                total += count;
                if (total > LIMIT) return false;
                digest.update(buffer, 0, count);
            }
        }
        if (!hex(digest.digest()).equals(sha) || !before.equals(stamp(file, sha))) return false;
        receipt(file, sha);
        return true;
    }

    private void copyExpansion(File destination, android.net.Uri uri, String sha) throws Exception {
        File pending = new File(destination.getPath() + ".minkyu-pending");
        MessageDigest digest = MessageDigest.getInstance("SHA-256");
        long total = 0;
        int lastProgress = -1;
        try {
            try (android.os.ParcelFileDescriptor descriptor = getContentResolver().openFileDescriptor(uri, "r")) {
                if (descriptor == null) throw new IOException("Game data unavailable");
                long length = descriptor.getStatSize();
                if (length <= 0 || length > LIMIT) throw new IOException("Invalid game data size");
                try (InputStream input = new android.os.ParcelFileDescriptor.AutoCloseInputStream(descriptor);
                     FileOutputStream output = new FileOutputStream(pending)) {
                    byte[] buffer = new byte[128 * 1024];
                    int count;
                    while ((count = input.read(buffer)) != -1) {
                        if (destroyed) throw new IOException("Game launch closed");
                        total += count;
                        if (total > length) throw new IOException("Game data exceeds expected size");
                        output.write(buffer, 0, count);
                        digest.update(buffer, 0, count);
                        int progress = (int)(total * 100 / length);
                        if (progress != lastProgress) {
                            lastProgress = progress;
                            LoadingOverlay.update(this, "Preparing game data " + progress + "%", progress);
                        }
                    }
                    if (total != length || !hex(digest.digest()).equals(sha)) throw new IOException("Game data verification failed");
                    output.getFD().sync();
                }
            }
            android.system.Os.rename(pending.getPath(), destination.getPath());
            receipt(destination, sha);
        } finally {
            if (pending.exists()) pending.delete();
        }
    }

    private static String stamp(File file, String sha) throws IOException {
        long ticks;
        try {
            if (android.os.Build.VERSION.SDK_INT >= 27) {
                android.system.StructTimespec modified = android.system.Os.stat(file.getPath()).st_mtim;
                ticks = 621355968000000000L + modified.tv_sec * 10000000L + modified.tv_nsec / 100L;
            } else ticks = 621355968000000000L + file.lastModified() * 10000L;
        } catch (android.system.ErrnoException error) { throw new IOException(error); }
        return sha + " " + file.length() + " " + ticks;
    }

    private static void receipt(File file, String sha) throws IOException {
        File pending = new File(file.getPath() + ".minkyu-verified.pending");
        try {
            try (Writer writer = new FileWriter(pending)) { writer.write(stamp(file, sha)); }
            android.system.Os.rename(pending.getPath(), file.getPath() + ".minkyu-verified");
        } catch (IOException | android.system.ErrnoException error) {
            Log.w("MinkyuBootstrap", "Could not save game data receipt", error);
        } finally {
            if (pending.exists()) pending.delete();
        }
    }

    private static String hex(byte[] bytes) {
        char[] alphabet = "0123456789abcdef".toCharArray();
        char[] result = new char[bytes.length * 2];
        for (int i = 0; i < bytes.length; i++) {
            result[i * 2] = alphabet[(bytes[i] & 255) >>> 4];
            result[i * 2 + 1] = alphabet[bytes[i] & 15];
        }
        return new String(result);
    }
}
