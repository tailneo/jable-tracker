package com.aiforone.jabletracker;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.os.Handler;
import android.os.Looper;
import android.util.LruCache;
import android.widget.ImageView;

import java.io.File;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

/**
 * HD Cover Loader with DMM ps/pt -> pl.jpg upgrade + fallback, Referer header,
 * memory LruCache, 50MB disk cache under cacheDir/covers/, and inSampleSize downsampling.
 */
public class CoverLoader {

    public interface Callback {
        void onLoaded(boolean success, Bitmap bitmap);
    }

    private static final String DISK_DIR = "covers";
    private static final long MAX_DISK_BYTES = 50L * 1024L * 1024L; // 50 MB
    private static final int THUMB_MAX_W = 480;
    private static final int THUMB_MAX_H = 340;
    private static final int HD_MAX_DIM = 1920;

    private static final int MEM_CACHE_KB = (int) Math.min(24 * 1024L,
            Math.max(8 * 1024L, Runtime.getRuntime().maxMemory() / 1024L / 8L));

    private static final LruCache<String, Bitmap> MEM_CACHE = new LruCache<String, Bitmap>(MEM_CACHE_KB) {
        @Override
        protected int sizeOf(String key, Bitmap value) {
            return Math.max(1, value.getByteCount() / 1024);
        }
    };

    private static final ExecutorService EXEC = Executors.newFixedThreadPool(4);
    private static final Handler MAIN = new Handler(Looper.getMainLooper());
    private static final AtomicInteger WRITE_COUNT = new AtomicInteger(0);
    private static final Object DISK_TRIM_LOCK = new Object();

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .connectTimeout(10, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    /**
     * Upgrades DMM thumbnail ps.jpg / pt.jpg to HD pl.jpg.
     */
    public static String toHdUrl(String url) {
        if (url == null) return "";
        String u = url.trim();
        if (u.isEmpty()) return "";
        if (u.startsWith("//")) u = "https:" + u;
        else if (u.startsWith("http://")) u = "https://" + u.substring(7);
        String lower = u.toLowerCase(Locale.US);
        if (lower.contains("dmm.co.jp")) {
            if (lower.endsWith("ps.jpg")) {
                return u.substring(0, u.length() - 6) + "pl.jpg";
            }
            if (lower.endsWith("pt.jpg")) {
                return u.substring(0, u.length() - 6) + "pl.jpg";
            }
        }
        return u;
    }

    /**
     * Loads downsampled HD cover for RecyclerView list thumbnails (OOM-safe).
     */
    public static void load(ImageView iv, String url) {
        if (iv == null) return;
        final String cleanUrl = url != null ? url.trim() : "";
        iv.setTag(cleanUrl);
        if (cleanUrl.isEmpty()) {
            iv.setImageDrawable(null);
            return;
        }
        final String memKey = "thumb:" + cleanUrl;
        Bitmap cached = MEM_CACHE.get(memKey);
        if (cached != null && !cached.isRecycled()) {
            iv.setImageBitmap(cached);
            return;
        }
        iv.setImageDrawable(null);
        final Context appCtx = iv.getContext().getApplicationContext();

        EXEC.execute(() -> {
            Bitmap bmp = fetchAndDecode(appCtx, cleanUrl, THUMB_MAX_W, THUMB_MAX_H);
            if (bmp != null) {
                MEM_CACHE.put(memKey, bmp);
                MAIN.post(() -> {
                    if (cleanUrl.equals(iv.getTag())) {
                        iv.setImageBitmap(bmp);
                    }
                });
            }
        });
    }

    /**
     * Loads full-resolution HD cover (upgraded to pl.jpg with fallback) for Detail sheet & Fullscreen viewer.
     */
    public static void loadFullHd(Context ctx, ImageView iv, String url, Callback cb) {
        final String cleanUrl = url != null ? url.trim() : "";
        if (iv != null) iv.setTag(cleanUrl);
        if (cleanUrl.isEmpty()) {
            if (iv != null) iv.setImageDrawable(null);
            if (cb != null) MAIN.post(() -> cb.onLoaded(false, null));
            return;
        }
        final String memKey = "hd:" + cleanUrl;
        Bitmap cached = MEM_CACHE.get(memKey);
        if (cached != null && !cached.isRecycled()) {
            if (iv != null) iv.setImageBitmap(cached);
            if (cb != null) MAIN.post(() -> cb.onLoaded(true, cached));
            return;
        }
        final Context appCtx = ctx.getApplicationContext();

        EXEC.execute(() -> {
            Bitmap bmp = fetchAndDecode(appCtx, cleanUrl, HD_MAX_DIM, HD_MAX_DIM);
            if (bmp != null) {
                MEM_CACHE.put(memKey, bmp);
            }
            MAIN.post(() -> {
                if (iv != null && cleanUrl.equals(iv.getTag()) && bmp != null) {
                    iv.setImageBitmap(bmp);
                }
                if (cb != null) {
                    cb.onLoaded(bmp != null, bmp);
                }
            });
        });
    }

    private static Bitmap fetchAndDecode(Context appCtx, String origUrl, int maxW, int maxH) {
        String hdUrl = toHdUrl(origUrl);
        boolean hasSeparateHd = !hdUrl.equals(origUrl);

        // 1. Check disk cache for HD url first, then original url
        File hdFile = getDiskFile(appCtx, hdUrl);
        if (hdFile != null && hdFile.exists() && hdFile.length() > 100) {
            hdFile.setLastModified(System.currentTimeMillis());
            Bitmap b = decodeSampledFile(hdFile, maxW, maxH);
            if (b != null) return b;
            hdFile.delete();
        }
        if (hasSeparateHd) {
            File origFile = getDiskFile(appCtx, origUrl);
            if (origFile != null && origFile.exists() && origFile.length() > 100) {
                origFile.setLastModified(System.currentTimeMillis());
                Bitmap b = decodeSampledFile(origFile, maxW, maxH);
                if (b != null) return b;
                origFile.delete();
            }
        }

        // 2. Download HD url first; fallback to original url on 404 or error
        byte[] bytes = downloadBytes(hdUrl);
        File targetFile = hdFile;
        if ((bytes == null || bytes.length < 100) && hasSeparateHd) {
            bytes = downloadBytes(origUrl);
            targetFile = getDiskFile(appCtx, origUrl);
        }
        if (bytes == null || bytes.length < 100) return null;

        // 3. Persist to disk cache atomically
        if (targetFile != null) {
            writeDiskFile(appCtx, targetFile, bytes);
        }

        return decodeSampledBytes(bytes, maxW, maxH);
    }

    private static byte[] downloadBytes(String url) {
        if (url == null || url.isEmpty()) return null;
        String safeUrl = url.startsWith("http://") ? ("https://" + url.substring(7)) : url;
        try {
            Request.Builder rb = new Request.Builder()
                    .url(safeUrl)
                    .header("User-Agent", UA)
                    .header("Accept", "image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
            if (safeUrl.toLowerCase(Locale.US).contains("dmm.co.jp")) {
                rb.header("Referer", "https://www.dmm.co.jp/");
            }
            try (Response resp = HTTP.newCall(rb.build()).execute()) {
                if (!resp.isSuccessful() || resp.body() == null) return null;
                return resp.body().bytes();
            }
        } catch (Exception ignored) {
            return null;
        }
    }

    private static Bitmap decodeSampledFile(File f, int reqW, int reqH) {
        try {
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inJustDecodeBounds = true;
            BitmapFactory.decodeFile(f.getAbsolutePath(), opts);
            if (opts.outWidth <= 0 || opts.outHeight <= 0) return null;
            opts.inSampleSize = calcInSampleSize(opts.outWidth, opts.outHeight, reqW, reqH);
            opts.inJustDecodeBounds = false;
            opts.inPreferredConfig = Bitmap.Config.RGB_565;
            return BitmapFactory.decodeFile(f.getAbsolutePath(), opts);
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static Bitmap decodeSampledBytes(byte[] bytes, int reqW, int reqH) {
        try {
            BitmapFactory.Options opts = new BitmapFactory.Options();
            opts.inJustDecodeBounds = true;
            BitmapFactory.decodeByteArray(bytes, 0, bytes.length, opts);
            if (opts.outWidth <= 0 || opts.outHeight <= 0) return null;
            opts.inSampleSize = calcInSampleSize(opts.outWidth, opts.outHeight, reqW, reqH);
            opts.inJustDecodeBounds = false;
            opts.inPreferredConfig = Bitmap.Config.RGB_565;
            return BitmapFactory.decodeByteArray(bytes, 0, bytes.length, opts);
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static int calcInSampleSize(int width, int height, int reqW, int reqH) {
        int inSampleSize = 1;
        while ((width / (inSampleSize * 2)) >= reqW && (height / (inSampleSize * 2)) >= reqH) {
            inSampleSize *= 2;
        }
        // Also ensure single dimension doesn't blow past reqW*2 / reqH*2
        while ((width / inSampleSize) > reqW * 2 || (height / inSampleSize) > reqH * 2) {
            inSampleSize *= 2;
        }
        return Math.max(1, inSampleSize);
    }

    private static File getCacheDir(Context ctx) {
        File dir = new File(ctx.getCacheDir(), DISK_DIR);
        if (!dir.exists()) dir.mkdirs();
        return dir;
    }

    private static File getDiskFile(Context ctx, String url) {
        if (ctx == null || url == null || url.isEmpty()) return null;
        return new File(getCacheDir(ctx), sha256(url) + ".img");
    }

    private static void writeDiskFile(Context ctx, File target, byte[] bytes) {
        try {
            File tmp = new File(target.getParentFile(), target.getName() + ".tmp");
            try (FileOutputStream fos = new FileOutputStream(tmp)) {
                fos.write(bytes);
                fos.flush();
            }
            if (!tmp.renameTo(target) && tmp.exists()) {
                tmp.delete();
            }
            if (WRITE_COUNT.incrementAndGet() % 20 == 0) {
                trimDiskCacheIfNeeded(ctx);
            }
        } catch (Exception ignored) {
        }
    }

    private static void trimDiskCacheIfNeeded(Context ctx) {
        synchronized (DISK_TRIM_LOCK) {
            try {
                File dir = getCacheDir(ctx);
                File[] files = dir.listFiles();
                if (files == null || files.length == 0) return;
                long total = 0L;
                for (File f : files) {
                    if (f.isFile()) total += f.length();
                }
                if (total <= MAX_DISK_BYTES) return;
                Arrays.sort(files, (a, b) -> Long.compare(a.lastModified(), b.lastModified()));
                long targetSize = (long) (MAX_DISK_BYTES * 0.8);
                for (File f : files) {
                    if (total <= targetSize) break;
                    if (f.isFile()) {
                        long len = f.length();
                        if (f.delete()) total -= len;
                    }
                }
            } catch (Exception ignored) {
            }
        }
    }

    public static void clearCache(Context ctx) {
        MEM_CACHE.evictAll();
        if (ctx == null) return;
        synchronized (DISK_TRIM_LOCK) {
            File dir = new File(ctx.getApplicationContext().getCacheDir(), DISK_DIR);
            File[] files = dir.listFiles();
            if (files != null) {
                for (File f : files) {
                    if (f.isFile()) f.delete();
                }
            }
        }
    }

    public static long getDiskCacheSizeBytes(Context ctx) {
        if (ctx == null) return 0L;
        File dir = new File(ctx.getApplicationContext().getCacheDir(), DISK_DIR);
        File[] files = dir.listFiles();
        if (files == null) return 0L;
        long total = 0L;
        for (File f : files) {
            if (f.isFile()) total += f.length();
        }
        return total;
    }

    private static String sha256(String s) {
        try {
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            byte[] dig = md.digest(s.getBytes(StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder(32);
            for (int i = 0; i < 16 && i < dig.length; i++) {
                sb.append(String.format("%02x", dig[i] & 0xff));
            }
            return sb.toString();
        } catch (Exception e) {
            return Integer.toHexString(s.hashCode());
        }
    }
}
