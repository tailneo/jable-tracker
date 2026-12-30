package com.aiforone.jabletracker;

import org.json.JSONObject;

import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.TimeUnit;

import okhttp3.FormBody;
import okhttp3.HttpUrl;
import okhttp3.MediaType;
import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.RequestBody;
import okhttp3.Response;

public class WeChatPusher {

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(12, TimeUnit.SECONDS)
            .readTimeout(12, TimeUnit.SECONDS)
            .build();
    private static final MediaType JSON_TYPE = MediaType.get("application/json; charset=utf-8");
    private static final int WECOM_MAX_UTF8_BYTES = 4096;
    private static final int MAX_SUMMARY_CHARS = 110;

    public static String push(Models.PushConfig cfg, List<Models.VideoItem> items) throws Exception {
        String module = "顶级施法材料";
        if (items != null && !items.isEmpty() && items.get(0) != null && items.get(0).isRookie) {
            module = "强力新晋法师";
        }
        return push(cfg, items, module);
    }

    public static String push(Models.PushConfig cfg, List<Models.VideoItem> items, String moduleName) throws Exception {
        if (cfg == null || "none".equals(cfg.channel) || cfg.tokenOrUrl == null || cfg.tokenOrUrl.trim().isEmpty()) {
            throw new Exception("未配置微信推送通道或密钥");
        }
        if (items == null || items.isEmpty()) {
            throw new Exception("没有可推送的影片");
        }

        String mod = (moduleName != null && !moduleName.trim().isEmpty()) ? moduleName.trim() : "顶级施法材料";
        String dateStr = new SimpleDateFormat("MM-dd", Locale.CHINA).format(new Date());
        String title = "J助手·" + mod + " 发现 " + items.size() + " 部新片 (" + dateStr + ")";

        boolean isWeCom = "wecom".equals(cfg.channel);
        StringBuilder md = new StringBuilder();
        md.append("### ").append(mod).append(" · 发现 ").append(items.size()).append(" 部新片\n\n");

        int limit = Math.min(items.size(), 25);
        int included = 0;
        int footerReserve = 120;

        for (int i = 0; i < limit; i++) {
            Models.VideoItem it = items.get(i);
            if (it == null) continue;
            StringBuilder entry = new StringBuilder();
            String actressLabel = it.isRookie
                    ? ("新人 " + safe(it.actressName))
                    : ("#" + it.actressRank + " " + safe(it.actressName));
            String subTag = it.jableHasChineseSub ? " [中字]" : "";

            entry.append("- **").append(actressLabel).append("** | `")
                    .append(it.getSafeCode()).append("`").append(subTag)
                    .append(" (").append(safe(it.statusTag))
                    .append(" ").append(safe(it.releaseDate)).append(")\n");
            entry.append("  ").append(it.getDisplayTitle()).append("\n");
            String summary = it.getDisplaySummary();
            if (!summary.isEmpty()) {
                if (summary.length() > MAX_SUMMARY_CHARS) {
                    summary = summary.substring(0, MAX_SUMMARY_CHARS) + "...";
                }
                entry.append("  简介：").append(summary).append("\n");
            }
            entry.append("  Jable: ").append(it.getJableUrl()).append("\n");

            if (isWeCom) {
                int curBytes = md.toString().getBytes(StandardCharsets.UTF_8).length;
                int addBytes = entry.toString().getBytes(StandardCharsets.UTF_8).length;
                if (curBytes + addBytes + footerReserve > WECOM_MAX_UTF8_BYTES) {
                    break;
                }
            }
            md.append(entry);
            included++;
        }

        if (items.size() > included) {
            md.append("\n> 其余 ").append(items.size() - included).append(" 部请在手机 App 内查看");
        }

        String content = md.toString();
        if (isWeCom) {
            content = trimToUtf8Bytes(content, WECOM_MAX_UTF8_BYTES - 16);
        }

        return sendRaw(cfg, title, content);
    }

    public static String sendTestPush(Models.PushConfig cfg) throws Exception {
        if (cfg == null || "none".equals(cfg.channel) || cfg.tokenOrUrl == null || cfg.tokenOrUrl.trim().isEmpty()) {
            throw new Exception("请先选择推送通道并填写 Token / Webhook");
        }
        String now = new SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.CHINA).format(new Date());
        String title = "J助手 推送连通性测试";
        String body = "### J助手 v" + BuildConfig.VERSION_NAME + " 测试通知\n\n"
                + "- 状态：微信推送配置正常\n"
                + "- 时间：" + now + "\n"
                + "- 通道：" + cfg.channel;
        return sendRaw(cfg, title, body);
    }

    private static String sendRaw(Models.PushConfig cfg, String title, String markdown) throws Exception {
        String key = cfg.tokenOrUrl.trim();
        Request req;

        if ("pushplus".equals(cfg.channel)) {
            JSONObject body = new JSONObject();
            body.put("token", key);
            body.put("title", title);
            body.put("content", markdown);
            body.put("template", "markdown");
            req = new Request.Builder()
                    .url("https://www.pushplus.plus/send")
                    .post(RequestBody.create(body.toString(), JSON_TYPE))
                    .build();
        } else if ("serverchan".equals(cfg.channel)) {
            if (!key.matches("^[A-Za-z0-9_-]{8,128}$")) {
                throw new Exception("Server酱 SendKey 格式无效，请检查是否有多余空格或符号");
            }
            RequestBody form = new FormBody.Builder()
                    .add("title", title)
                    .add("desp", markdown)
                    .build();
            req = new Request.Builder()
                    .url("https://sctapi.ftqq.com/" + key + ".send")
                    .post(form)
                    .build();
        } else if ("wecom".equals(cfg.channel)) {
            HttpUrl parsedUrl = HttpUrl.parse(key);
            if (parsedUrl == null || !"https".equalsIgnoreCase(parsedUrl.scheme())) {
                throw new Exception("企业微信 Webhook URL 无效，必须为完整的 https://... 地址");
            }
            JSONObject inner = new JSONObject();
            inner.put("content", trimToUtf8Bytes(markdown, WECOM_MAX_UTF8_BYTES - 16));
            JSONObject body = new JSONObject();
            body.put("msgtype", "markdown");
            body.put("markdown", inner);
            req = new Request.Builder()
                    .url(parsedUrl)
                    .post(RequestBody.create(body.toString(), JSON_TYPE))
                    .build();
        } else {
            throw new Exception("未知推送通道：" + cfg.channel);
        }

        try (Response resp = HTTP.newCall(req).execute()) {
            String respBody = resp.body() != null ? resp.body().string() : "";
            if (!resp.isSuccessful()) {
                throw new Exception("推送请求失败（HTTP " + resp.code() + "）：" + snippet(respBody));
            }
            validateApiJson(cfg.channel, respBody);
            return "推送成功（" + cfg.channel + "）";
        }
    }

    private static void validateApiJson(String channel, String respBody) throws Exception {
        if (respBody == null || respBody.trim().isEmpty()) return;
        try {
            JSONObject obj = new JSONObject(respBody);
            if ("pushplus".equals(channel)) {
                int code = obj.optInt("code", 200);
                if (code != 200) {
                    throw new Exception("PushPlus 返回错误 (" + code + ")：" + obj.optString("msg", respBody));
                }
            } else if ("serverchan".equals(channel)) {
                int code = obj.optInt("code", 0);
                if (code != 0) {
                    throw new Exception("Server酱 返回错误 (" + code + ")：" + obj.optString("message", respBody));
                }
            } else if ("wecom".equals(channel)) {
                int errcode = obj.optInt("errcode", 0);
                if (errcode != 0) {
                    throw new Exception("企业微信返回错误 (" + errcode + ")：" + obj.optString("errmsg", respBody));
                }
            }
        } catch (org.json.JSONException ignored) {
            // Non-JSON 200 response; treat as accepted
        }
    }

    private static String trimToUtf8Bytes(String s, int maxBytes) {
        if (s == null) return "";
        byte[] bytes = s.getBytes(StandardCharsets.UTF_8);
        if (bytes.length <= maxBytes) return s;
        StringBuilder sb = new StringBuilder();
        int used = 0;
        int i = 0;
        while (i < s.length()) {
            int cp = s.codePointAt(i);
            int charCount = Character.charCount(cp);
            String unit = s.substring(i, i + charCount);
            int unitBytes = unit.getBytes(StandardCharsets.UTF_8).length;
            if (used + unitBytes > maxBytes) break;
            sb.append(unit);
            used += unitBytes;
            i += charCount;
        }
        return sb.toString();
    }

    private static String safe(String s) {
        return s != null ? s : "";
    }

    private static String snippet(String s) {
        if (s == null) return "";
        String t = s.trim();
        return t.length() > 160 ? t.substring(0, 160) + "..." : t;
    }
}
