package com.aiforone.jabletracker;

import org.json.JSONObject;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.TimeUnit;

import okhttp3.FormBody;
import okhttp3.MediaType;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.RequestBody;
import okhttp3.Response;

public class WeChatPusher {

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .connectTimeout(12, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .build();
    private static final MediaType JSON_TYPE = MediaType.get("application/json; charset=utf-8");

    public static String push(Models.PushConfig cfg, List<Models.VideoItem> items) throws Exception {
        if (cfg == null || "none".equals(cfg.channel) || cfg.tokenOrUrl == null || cfg.tokenOrUrl.trim().isEmpty()) {
            return "未配置微信推送通道";
        }

        String dateStr = new SimpleDateFormat("MM-dd", Locale.CHINA).format(new Date());
        String title = "Jable 追踪发现 " + items.size() + " 部新片 (" + dateStr + ")";
        StringBuilder md = new StringBuilder();
        md.append("### 发现 ").append(items.size()).append(" 部关注女优新片\n\n");

        int limit = Math.min(items.size(), 25);
        for (int i = 0; i < limit; i++) {
            Models.VideoItem it = items.get(i);
            md.append("- **#").append(it.actressRank).append(" ").append(it.actressName)
                    .append("** | `").append(it.code).append("` (").append(it.statusTag)
                    .append(" ").append(it.releaseDate).append(")\n");
            md.append("  ").append(it.getDisplayTitle()).append("\n");
            String summary = it.getDisplaySummary();
            if (!summary.isEmpty()) {
                md.append("  简介：").append(summary).append("\n");
            }
            md.append("  Jable: ").append(it.getJableUrl()).append("\n");
        }
        if (items.size() > limit) {
            md.append("\n> 其余 ").append(items.size() - limit).append(" 部请在手机 App 内查看");
        }

        String key = cfg.tokenOrUrl.trim();
        Request req;

        if ("pushplus".equals(cfg.channel)) {
            JSONObject body = new JSONObject();
            body.put("token", key);
            body.put("title", title);
            body.put("content", md.toString());
            body.put("template", "markdown");
            req = new Request.Builder()
                    .url("https://www.pushplus.plus/send")
                    .post(RequestBody.create(body.toString(), JSON_TYPE))
                    .build();
        } else if ("serverchan".equals(cfg.channel)) {
            RequestBody form = new FormBody.Builder()
                    .add("title", title)
                    .add("desp", md.toString())
                    .build();
            req = new Request.Builder()
                    .url("https://sctapi.ftqq.com/" + key + ".send")
                    .post(form)
                    .build();
        } else if ("wecom".equals(cfg.channel)) {
            JSONObject inner = new JSONObject();
            inner.put("content", md.toString());
            JSONObject body = new JSONObject();
            body.put("msgtype", "markdown");
            body.put("markdown", inner);
            req = new Request.Builder()
                    .url(key)
                    .post(RequestBody.create(body.toString(), JSON_TYPE))
                    .build();
        } else {
            return "未知推送通道: " + cfg.channel;
        }

        try (Response resp = HTTP.newCall(req).execute()) {
            return resp.body() != null ? resp.body().string() : ("HTTP " + resp.code());
        }
    }
}
