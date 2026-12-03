package app.minkyu.loader;

import android.app.Activity;
import android.util.Log;
import java.io.*;
import java.security.MessageDigest;
import java.util.ArrayList;

/** Install loader files atomically before the native host reads their sizes. */
final class RuntimeCache {
    private static final class Entry {
        String path, sha;
        long length;
        Entry(String path, long length, String sha) { this.path = path; this.length = length; this.sha = sha; }
    }

    static void prepare(Activity activity) throws Exception {
        ArrayList<Entry> entries = new ArrayList<Entry>();
        MessageDigest manifestHash = MessageDigest.getInstance("SHA-256");
        try (InputStream raw = activity.getAssets().open("minkyu/runtime-files.tsv");
             java.security.DigestInputStream hashing = new java.security.DigestInputStream(raw, manifestHash);
             BufferedReader reader = new BufferedReader(new InputStreamReader(hashing, "UTF-8"))) {
            String line;
            long total = 0;
            while ((line = reader.readLine()) != null) {
                String[] fields = line.split("\t");
                if (fields.length != 3 || !fields[0].startsWith("MelonLoader/") || fields[0].contains("..") || fields[0].contains("\\") || !fields[2].matches("[a-f0-9]{64}")) throw new IOException("Invalid loader manifest");
                long length = Long.parseLong(fields[1]);
                total += length;
                if (length <= 0 || length > 128L * 1024 * 1024 || total > 512L * 1024 * 1024 || entries.size() >= 1024) throw new IOException("Loader manifest exceeds limits");
                entries.add(new Entry(fields[0], length, fields[2]));
            }
        }
        if (entries.isEmpty()) throw new IOException("Empty loader manifest");
        try (InputStream patchDate = activity.getAssets().open("lemon_patch_date.txt")) {
            byte[] buffer = new byte[256];
            int count;
            while ((count = patchDate.read(buffer)) != -1) manifestHash.update(buffer, 0, count);
        }
        String identity = hex(manifestHash.digest());
        File root = new File(android.os.Environment.getExternalStorageDirectory(), "MelonLoader/" + activity.getPackageName());
        File stamp = new File(activity.getFilesDir(), "minkyu-runtime.stamp");
        boolean current = false;
        if (stamp.isFile()) {
            try (BufferedReader reader = new BufferedReader(new FileReader(stamp))) { current = identity.equals(reader.readLine()); }
            catch (IOException ignored) { }
        }
        int repaired = 0;
        byte[] buffer = new byte[64 * 1024];
        for (int index = 0; index < entries.size(); index++) {
            Entry entry = entries.get(index);
            File destination = new File(root, entry.path);
            if (current && destination.isFile() && destination.length() == entry.length) continue;
            LoadingOverlay.update(activity, "Preparing game files", index * 100 / entries.size());
            File directory = destination.getParentFile();
            if (!directory.isDirectory() && !directory.mkdirs()) throw new IOException("Loader folder unavailable");
            File pending = new File(directory, destination.getName() + ".minkyu-new");
            try {
                MessageDigest digest = MessageDigest.getInstance("SHA-256");
                long copied = 0;
                try (InputStream source = activity.getAssets().open(entry.path);
                     FileOutputStream output = new FileOutputStream(pending)) {
                    int count;
                    while ((count = source.read(buffer)) != -1) {
                        copied += count;
                        if (copied > entry.length) throw new IOException("Oversized loader file");
                        output.write(buffer, 0, count);
                        digest.update(buffer, 0, count);
                    }
                    if (copied != entry.length || !hex(digest.digest()).equals(entry.sha)) throw new IOException("Loader file verification failed");
                    output.getFD().sync();
                }
                // Never truncate an existing cache file: Android's shared-storage size cache
                // can retain the intermediate zero and make the runtime reject a valid DLL.
                android.system.Os.rename(pending.getPath(), destination.getPath());
                if (!destination.setLastModified(System.currentTimeMillis() + 2000)) throw new IOException("Loader timestamp unavailable");
                if (destination.length() != entry.length) throw new IOException("Loader file size was not committed");
                repaired++;
            } finally { if (pending.exists()) pending.delete(); }
        }
        if (!current) {
            File pendingStamp = new File(stamp.getPath() + ".pending");
            try {
                try (Writer writer = new FileWriter(pendingStamp)) { writer.write(identity); }
                android.system.Os.rename(pendingStamp.getPath(), stamp.getPath());
            } finally {
                if (pendingStamp.exists()) pendingStamp.delete();
            }
        }
        Log.i("MinkyuBootstrap", "MK_RUNTIME_CACHE_READY repaired=" + repaired + " files=" + entries.size());
    }

    private static String hex(byte[] bytes) {
        char[] alphabet = "0123456789abcdef".toCharArray(), result = new char[bytes.length * 2];
        for (int i = 0; i < bytes.length; i++) { result[i * 2] = alphabet[(bytes[i] & 255) >>> 4]; result[i * 2 + 1] = alphabet[bytes[i] & 15]; }
        return new String(result);
    }
}
