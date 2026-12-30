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
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicInteger;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

/**
 * HD Cover Loader with:
 * - awsimgsrc.dmm.co.jp/pics_dig/ -> pics.dmm.co.jp/ rewrite & query stripping (fixes ?f=webp & blocked host)
 * - DMM ps/pt -> HD pl.jpg upgrade with multi-candidate fallback (DetailUrl CID, CoverUrl CID, Code CID)
 * - IPv4-first DNS (fixes Clash/TUN Fake-IP IPv6 leaks) + Referer header + transient retry
 * - Memory LruCache + 50MB disk cache under cacheDir/covers/ + inSampleSize downsampling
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

    private static final Pattern RX_DMM_SMALL_END = Pattern.compile("(p[st])(\\.jpg)$", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AWS_PICS_DIG = Pattern.compile("^https?://awsimgsrc\\.dmm\\.co\\.jp/pics_dig/", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_AWS_PICS_MONO = Pattern.compile("^https?://awsimgsrc\\.dmm\\.co\\.jp/pics_mono/", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_DETAIL_CID = Pattern.compile("cid=([a-z0-9_]+)", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_COVER_PATH_CID = Pattern.compile("/(?:digital/video|mono/movie/adult|digital/amateur)/([a-z0-9_]+)/", Pattern.CASE_INSENSITIVE);
    private static final Pattern RX_CODE_PARTS = Pattern.compile("^([A-Z]{2,6})-(\\d{2,5})$", Pattern.CASE_INSENSITIVE);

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
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(10, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    public static boolean isPlaceholderCoverUrl(String url) {
        if (url == null) return true;
        String low = url.trim().toLowerCase(Locale.US);
        if (low.isEmpty()) return true;
        return low.contains("no-img")
                || low.contains("no_img")
                || low.contains("now_printing")
                || low.contains("avwiki_logo");
    }

    /**
     * Normalizes scraped cover URLs (especially AV-Wiki awsimgsrc.dmm.co.jp?f=webp)
     * into reliable pics.dmm.co.jp HD JPEG URLs.
     */
    public static String normalizeCoverUrl(String raw) {
        if (raw == null) return "";
        String u = raw.trim();
        if (u.isEmpty()) return "";
        if (u.startsWith("//")) u = "https:" + u;
        else if (u.startsWith("http://")) u = "https://" + u.substring(7);
        if (isPlaceholderCoverUrl(u)) return "";

        int qIdx = u.indexOf('?');
        String noQuery = qIdx >= 0 ? u.substring(0, qIdx) : u;

        Matcher mDig = RX_AWS_PICS_DIG.matcher(noQuery);
        if (mDig.find()) {
            String rewritten = mDig.replaceFirst("https://pics.dmm.co.jp/");
            return RX_DMM_SMALL_END.matcher(rewritten).replaceFirst("pl$2");
        }
        Matcher mMono = RX_AWS_PICS_MONO.matcher(noQuery);
        if (mMono.find()) {
            String rewritten = mMono.replaceFirst("https://pics.dmm.co.jp/mono/");
            return RX_DMM_SMALL_END.matcher(rewritten).replaceFirst("pl$2");
        }
        if (noQuery.toLowerCase(Locale.US).contains("dmm.co.jp")) {
            return noQuery;
        }
        return u;
    }

    /**
     * Upgrades DMM thumbnail ps.jpg / pt.jpg (including awsimgsrc?w=90&f=webp) to reliable pics.dmm.co.jp pl.jpg.
     */
    public static String toHdUrl(String url) {
        String norm = normalizeCoverUrl(url);
        if (norm.isEmpty()) return "";
        if (norm.toLowerCase(Locale.US).contains("dmm.co.jp")) {
            return RX_DMM_SMALL_END.matcher(norm).replaceFirst("pl$2");
        }
        return norm;
    }

    public static List<String> buildCandidateUrls(Models.VideoItem item) {
        if (item == null) return new ArrayList<>();
        return buildCandidateUrls(item.coverUrl, item.detailUrl, item.code);
    }

    public static List<String> buildCandidateUrls(String origUrl, String detailUrl, String code) {
        List<String> list = new ArrayList<>();
        String raw = origUrl != null ? origUrl.trim() : "";
        if (raw.startsWith("//")) raw = "https:" + raw;
        else if (raw.startsWith("http://")) raw = "https://" + raw.substring(7);

        String rawFallback = "";
        if (!raw.isEmpty() && !isPlaceholderCoverUrl(raw)
                && (raw.startsWith("https://") || raw.startsWith("http://"))) {
            int qIdx = raw.indexOf('?');
            String noQuery = qIdx >= 0 ? raw.substring(0, qIdx) : raw;
            String lowNoQuery = noQuery.toLowerCase(Locale.US);
            boolean isAws = lowNoQuery.contains("awsimgsrc.dmm.co.jp");

            Matcher mDig = RX_AWS_PICS_DIG.matcher(noQuery);
            Matcher mMono = RX_AWS_PICS_MONO.matcher(noQuery);
            if (mDig.find()) {
                addDmmVariants(list, mDig.replaceFirst("https://pics.dmm.co.jp/"));
            } else if (mMono.find()) {
                addDmmVariants(list, mMono.replaceFirst("https://pics.dmm.co.jp/mono/"));
            } else if (lowNoQuery.contains("dmm.co.jp")) {
                addDmmVariants(list, noQuery);
            } else {
                addUnique(list, raw);
            }

            if (!isAws && !list.contains(raw)) {
                rawFallback = raw;
            }
        }

        // Extract CID from detailUrl
        String detailCid = null;
        boolean detailIsDigital = false;
        if (detailUrl != null && !detailUrl.trim().isEmpty()) {
            Matcher dm = RX_DETAIL_CID.matcher(detailUrl);
            if (dm.find()) {
                detailCid = dm.group(1).trim().toLowerCase(Locale.US);
                detailIsDigital = detailUrl.toLowerCase(Locale.US).contains("/digital/videoa/");
            }
        }

        // Extract CID from coverUrl path
        String coverCid = null;
        boolean coverIsDigital = false;
        if (!raw.isEmpty()) {
            Matcher cm = RX_COVER_PATH_CID.matcher(raw);
            if (cm.find()) {
                coverCid = cm.group(1).trim().toLowerCase(Locale.US);
                coverIsDigital = raw.toLowerCase(Locale.US).contains("/digital/");
            }
        }

        if (detailCid != null && !detailCid.isEmpty()) {
            addCidCandidates(list, detailCid, detailIsDigital);
        }
        if (coverCid != null && !coverCid.isEmpty() && !coverCid.equalsIgnoreCase(detailCid)) {
            addCidCandidates(list, coverCid, coverIsDigital);
        }

        // Last-resort CID derivation from video code (e.g. SNOS-525 -> snos00525 / snos525)
        if (code != null && !code.trim().isEmpty()) {
            Matcher mc = RX_CODE_PARTS.matcher(code.trim().toUpperCase(Locale.US));
            if (mc.matches()) {
                String pfx = mc.group(1).toLowerCase(Locale.US);
                try {
                    int numVal = Integer.parseInt(mc.group(2));
                    String pad5 = String.format(Locale.US, "%s%05d", pfx, numVal);
                    String pad3 = String.format(Locale.US, "%s%03d", pfx, numVal);
                    addCidCandidates(list, pad5, true);
                    if (!pad3.equals(pad5)) {
                        addCidCandidates(list, pad3, false);
                    }
                } catch (NumberFormatException ignored) {
                }
            }
        }

        if (!rawFallback.isEmpty()) {
            addUnique(list, rawFallback);
        }
        return list;
    }

    private static void addDmmVariants(List<String> list, String cleanDmmUrl) {
        if (cleanDmmUrl == null || cleanDmmUrl.isEmpty()) return;
        if (RX_DMM_SMALL_END.matcher(cleanDmmUrl).find()) {
            addUnique(list, RX_DMM_SMALL_END.matcher(cleanDmmUrl).replaceFirst("pl$2"));
            addUnique(list, RX_DMM_SMALL_END.matcher(cleanDmmUrl).replaceFirst("ps$2"));
            addUnique(list, cleanDmmUrl);
        } else {
            addUnique(list, cleanDmmUrl);
        }
    }

    private static void addCidCandidates(List<String> list, String cid, boolean preferDigital) {
        if (cid == null || cid.isEmpty()) return;
        String digPl = "https://pics.dmm.co.jp/digital/video/" + cid + "/" + cid + "pl.jpg";
        String digPs = "https://pics.dmm.co.jp/digital/video/" + cid + "/" + cid + "ps.jpg";
        String dvdPl = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "pl.jpg";
        String dvdPs = "https://pics.dmm.co.jp/mono/movie/adult/" + cid + "/" + cid + "ps.jpg";
        if (preferDigital) {
            addUnique(list, digPl);
            addUnique(list, dvdPl);
            addUnique(list, digPs);
            addUnique(list, dvdPs);
        } else {
            addUnique(list, dvdPl);
            addUnique(list, digPl);
            addUnique(list, dvdPs);
            addUnique(list, digPs);
        }
    }

    private static void addUnique(List<String> list, String url) {
        if (url != null && !url.isEmpty() && !list.contains(url)) {
            list.add(url);
        }
    }

    private static String cacheTagFor(Models.VideoItem item) {
        if (item == null) return "";
        String code = item.getSafeCode();
        if (!code.isEmpty()) return "code:" + code;
        return item.coverUrl != null ? item.coverUrl.trim() : "";
    }

    /**
     * Loads downsampled HD cover for RecyclerView list thumbnails (OOM-safe) with full item fallback.
     */
    public static void load(ImageView iv, Models.VideoItem item) {
        if (iv == null) return;
        final String tag = cacheTagFor(item);
        final List<String> candidates = buildCandidateUrls(item);
        loadInternal(iv, tag, candidates);
    }

    public static void load(ImageView iv, String url) {
        if (iv == null) return;
        final String cleanUrl = url != null ? url.trim() : "";
        final List<String> candidates = buildCandidateUrls(cleanUrl, null, null);
        loadInternal(iv, cleanUrl, candidates);
    }

    private static void loadInternal(ImageView iv, String tag, List<String> candidates) {
        iv.setTag(tag);
        if (tag.isEmpty() || candidates.isEmpty()) {
            iv.setImageDrawable(null);
            return;
        }
        final String memKey = "thumb:" + tag;
        Bitmap cached = MEM_CACHE.get(memKey);
        if (cached != null && !cached.isRecycled()) {
            iv.setImageBitmap(cached);
            return;
        }
        iv.setImageDrawable(null);
        final Context appCtx = iv.getContext().getApplicationContext();

        EXEC.execute(() -> {
            Bitmap bmp = fetchAndDecodeCandidates(appCtx, candidates, THUMB_MAX_W, THUMB_MAX_H);
            if (bmp != null) {
                MEM_CACHE.put(memKey, bmp);
                MAIN.post(() -> {
                    if (tag.equals(iv.getTag())) {
                        iv.setImageBitmap(bmp);
                    }
                });
            }
        });
    }

    /**
     * Loads full-resolution HD cover for Detail sheet & Fullscreen viewer using full VideoItem candidates.
     */
    public static void loadFullHd(Context ctx, ImageView iv, Models.VideoItem item, Callback cb) {
        final String tag = cacheTagFor(item);
        final List<String> candidates = buildCandidateUrls(item);
        loadFullHdInternal(ctx, iv, tag, candidates, cb);
    }

    public static void loadFullHd(Context ctx, ImageView iv, String url, Callback cb) {
        final String cleanUrl = url != null ? url.trim() : "";
        final List<String> candidates = buildCandidateUrls(cleanUrl, null, null);
        loadFullHdInternal(ctx, iv, cleanUrl, candidates, cb);
    }

    private static void loadFullHdInternal(Context ctx, ImageView iv, String tag, List<String> candidates, Callback cb) {
        if (iv != null) iv.setTag(tag);
        if (tag.isEmpty() || candidates.isEmpty()) {
            if (iv != null) iv.setImageDrawable(null);
            if (cb != null) MAIN.post(() -> cb.onLoaded(false, null));
            return;
        }
        final String memKey = "hd:" + tag;
        Bitmap cached = MEM_CACHE.get(memKey);
        if (cached != null && !cached.isRecycled()) {
            if (iv != null) iv.setImageBitmap(cached);
            if (cb != null) MAIN.post(() -> cb.onLoaded(true, cached));
            return;
        }
        final Context appCtx = ctx.getApplicationContext();

        EXEC.execute(() -> {
            Bitmap bmp = fetchAndDecodeCandidates(appCtx, candidates, HD_MAX_DIM, HD_MAX_DIM);
            if (bmp != null) {
                MEM_CACHE.put(memKey, bmp);
            }
            MAIN.post(() -> {
                if (iv != null && tag.equals(iv.getTag()) && bmp != null) {
                    iv.setImageBitmap(bmp);
                }
                if (cb != null) {
                    cb.onLoaded(bmp != null, bmp);
                }
            });
        });
    }

    private static Bitmap fetchAndDecodeCandidates(Context appCtx, List<String> candidates, int maxW, int maxH) {
        // 1. Check disk cache across candidates first (zero network latency)
        for (String url : candidates) {
            File f = getDiskFile(appCtx, url);
            if (f != null && f.exists() && f.length() > 100) {
                f.setLastModified(System.currentTimeMillis());
                Bitmap b = decodeSampledFile(f, maxW, maxH);
                if (b != null) return b;
                f.delete();
            }
        }

        // 2. Download from ordered candidates (pics.dmm.co.jp HD first)
        for (String url : candidates) {
            byte[] bytes = downloadBytes(url);
            if (bytes == null || bytes.length < 100) continue;
            Bitmap bmp = decodeSampledBytes(bytes, maxW, maxH);
            if (bmp != null && bmp.getWidth() > 16 && bmp.getHeight() > 16) {
                File target = getDiskFile(appCtx, url);
                if (target != null) {
                    writeDiskFile(appCtx, target, bytes);
                }
                return bmp;
            }
        }
        return null;
    }

    private static byte[] downloadBytes(String url) {
        if (url == null || url.isEmpty()) return null;
        String safeUrl = url.startsWith("http://") ? ("https://" + url.substring(7)) : url;
        String lower = safeUrl.toLowerCase(Locale.US);
        boolean isAws = lower.contains("awsimgsrc.dmm.co.jp");
        int maxAttempts = isAws ? 1 : 2;

        for (int attempt = 0; attempt < maxAttempts; attempt++) {
            try {
                Request.Builder rb = new Request.Builder()
                        .url(safeUrl)
                        .header("User-Agent", UA)
                        .header("Accept", "image/jpeg,image/png,image/webp,image/*,*/*;q=0.8");
                if (lower.contains("dmm.co.jp")) {
                    rb.header("Referer", "https://www.dmm.co.jp/");
                } else if (lower.contains("av-wiki.net")) {
                    rb.header("Referer", "https://av-wiki.net/");
                }
                try (Response resp = HTTP.newCall(rb.build()).execute()) {
                    int sc = resp.code();
                    if (sc == 404 || sc == 403 || sc == 410) return null;
                    if (!resp.isSuccessful() || resp.body() == null) {
                        if (attempt + 1 < maxAttempts && (sc >= 500 || sc == 429 || sc == 408)) {
                            sleepQuiet(250);
                            continue;
                        }
                        return null;
                    }
                    return resp.body().bytes();
                }
            } catch (Exception ignored) {
                if (attempt + 1 < maxAttempts) {
                    sleepQuiet(250);
                    continue;
                }
                return null;
            }
        }
        return null;
    }

    private static void sleepQuiet(long ms) {
        try {
            Thread.sleep(ms);
        } catch (InterruptedException ignored) {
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
