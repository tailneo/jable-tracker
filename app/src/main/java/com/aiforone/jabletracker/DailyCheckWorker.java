package com.aiforone.jabletracker;

import android.Manifest;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Build;

import androidx.annotation.NonNull;
import androidx.core.app.NotificationCompat;
import androidx.core.app.NotificationManagerCompat;
import androidx.core.content.ContextCompat;
import androidx.work.Constraints;
import androidx.work.ExistingPeriodicWorkPolicy;
import androidx.work.NetworkType;
import androidx.work.PeriodicWorkRequest;
import androidx.work.WorkManager;
import androidx.work.Worker;
import androidx.work.WorkerParameters;

import java.util.ArrayList;
import java.util.Calendar;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.TimeUnit;

public class DailyCheckWorker extends Worker {

    public static final String WORK_NAME = "jable_top20_daily_check";
    public static final String CHANNEL_ID = "jable_new_releases";

    public DailyCheckWorker(@NonNull Context context, @NonNull WorkerParameters params) {
        super(context, params);
    }

    @NonNull
    @Override
    public Result doWork() {
        Context ctx = getApplicationContext();
        try {
            WatchlistStore.WatchlistState wl = WatchlistStore.load(ctx);
            Models.PushConfig cfg = WatchlistStore.loadConfig(ctx);
            List<Models.VideoItem> all = VideoFetcher.fetchAndEnrich(ctx, wl, cfg, null, null);
            List<Models.VideoItem> fresh = new ArrayList<>();
            for (Models.VideoItem it : all) {
                if (cfg.onlyJableIndexed && !it.jableVerified) continue;
                if (!JableIndexVerifier.isWithinMaxAge(it, cfg.maxAgeDays)) continue;
                if (it.isNew) fresh.add(it);
            }
            if (!fresh.isEmpty()) {
                // Deliver notifications FIRST before marking items seen!
                boolean notifSent = sendNotification(ctx, fresh);
                boolean wechatSent = false;

                if (cfg.channel != null && !"none".equals(cfg.channel)
                        && cfg.tokenOrUrl != null && !cfg.tokenOrUrl.trim().isEmpty()) {
                    try {
                        WeChatPusher.push(cfg, fresh, "顶级施法材料");
                        wechatSent = true;
                    } catch (Exception ignored) {
                    }
                }

                // Only mark items seen if at least one delivery channel succeeded (never silently lose items!)
                if (notifSent || wechatSent) {
                    for (Models.VideoItem it : fresh) {
                        String code = it.getSafeCode();
                        if (!code.isEmpty()) wl.seenCodes.add(code.toUpperCase(Locale.US));
                    }
                    WatchlistStore.save(ctx, wl);
                }
            }
            return Result.success();
        } catch (Exception e) {
            return Result.retry();
        }
    }

    private static boolean sendNotification(Context ctx, List<Models.VideoItem> fresh) {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            if (ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS)
                    != PackageManager.PERMISSION_GRANTED) {
                return false;
            }
        }
        if (!NotificationManagerCompat.from(ctx).areNotificationsEnabled()) {
            return false;
        }

        NotificationManager nm = (NotificationManager) ctx.getSystemService(Context.NOTIFICATION_SERVICE);
        if (nm == null) return false;

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel ch = new NotificationChannel(
                    CHANNEL_ID,
                    "新片发布提醒",
                    NotificationManager.IMPORTANCE_DEFAULT
            );
            ch.setDescription("关注女优有新影片发布时的提醒通知");
            nm.createNotificationChannel(ch);
        }

        StringBuilder summary = new StringBuilder();
        int lim = Math.min(fresh.size(), 4);
        for (int i = 0; i < lim; i++) {
            if (i > 0) summary.append("、");
            summary.append(fresh.get(i).actressName).append(" ").append(fresh.get(i).getSafeCode());
        }
        if (fresh.size() > lim) summary.append(" 等");

        Intent intent = new Intent(ctx, MainActivity.class);
        intent.setFlags(Intent.FLAG_ACTIVITY_NEW_TASK | Intent.FLAG_ACTIVITY_CLEAR_TOP);
        int flags = PendingIntent.FLAG_UPDATE_CURRENT;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            flags |= PendingIntent.FLAG_IMMUTABLE;
        }
        PendingIntent pi = PendingIntent.getActivity(ctx, 0, intent, flags);

        NotificationCompat.Builder nb = new NotificationCompat.Builder(ctx, CHANNEL_ID)
                .setSmallIcon(android.R.drawable.ic_media_play)
                .setContentTitle("发现 " + fresh.size() + " 部关注女优新片")
                .setContentText(summary.toString())
                .setStyle(new NotificationCompat.BigTextStyle().bigText(summary.toString()))
                .setContentIntent(pi)
                .setAutoCancel(true);

        try {
            nm.notify(2026, nb.build());
            return true;
        } catch (SecurityException se) {
            return false;
        }
    }

    public static void updateSchedule(Context ctx, boolean enabled) {
        WorkManager wm = WorkManager.getInstance(ctx);
        if (!enabled) {
            wm.cancelUniqueWork(WORK_NAME);
            return;
        }

        Calendar now = Calendar.getInstance();
        Calendar next = Calendar.getInstance();
        next.set(Calendar.HOUR_OF_DAY, 20);
        next.set(Calendar.MINUTE, 0);
        next.set(Calendar.SECOND, 0);
        if (next.before(now)) {
            next.add(Calendar.DAY_OF_YEAR, 1);
        }
        long initialDelayMs = Math.max(60_000L, next.getTimeInMillis() - now.getTimeInMillis());

        Constraints constraints = new Constraints.Builder()
                .setRequiredNetworkType(NetworkType.CONNECTED)
                .build();

        PeriodicWorkRequest req = new PeriodicWorkRequest.Builder(DailyCheckWorker.class, 24, TimeUnit.HOURS)
                .setInitialDelay(initialDelayMs, TimeUnit.MILLISECONDS)
                .setConstraints(constraints)
                .build();

        wm.enqueueUniquePeriodicWork(WORK_NAME, ExistingPeriodicWorkPolicy.UPDATE, req);
    }
}
