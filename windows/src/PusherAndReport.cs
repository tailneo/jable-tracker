using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;

namespace JableTop20Tracker
{
    static class Pusher
    {
        const int WeComMaxUtf8Bytes = 3850; // Safe margin below WeCom's 4096-byte markdown limit

        static string BuildMarkdownBody(List<VideoItem> items, string moduleTitle, bool enforceWeComByteLimit)
        {
            string modName = string.IsNullOrWhiteSpace(moduleTitle) ? "顶级施法材料" : moduleTitle;
            var sb = new StringBuilder();
            sb.AppendLine(string.Format("### 【{0}】发现 {1} 部新片", modName, items.Count));
            sb.AppendLine();

            int included = 0;
            int maxItems = Math.Min(items.Count, 30);
            for (int i = 0; i < maxItems; i++)
            {
                var it = items[i];
                var entry = new StringBuilder();
                string subTag = it.HasChineseSub ? " [中字]" : "";
                string favTag = it.IsFavorite ? " ★" : "";
                entry.AppendLine(string.Format("- **#{0} {1}** | `{2}`{3}{4} (Jable发布: {5})",
                    it.ActressRank, it.ActressName, it.Code, subTag, favTag, it.DisplayJablePublished));

                string title = (it.DisplayTitle ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (title.Length > 110) title = title.Substring(0, 110) + "...";
                entry.AppendLine(string.Format("  {0}", title));

                string intro = (it.DisplayIntro ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
                if (intro.Length > 0 && !string.Equals(intro, it.DisplayTitle, StringComparison.Ordinal))
                {
                    if (intro.Length > 110) intro = intro.Substring(0, 110) + "...";
                    entry.AppendLine(string.Format("  简介：{0}", intro));
                }
                entry.AppendLine(string.Format("  Jable: {0}", it.JableUrl));

                string candidate = sb.ToString() + entry.ToString();
                if (enforceWeComByteLimit && Encoding.UTF8.GetByteCount(candidate) > WeComMaxUtf8Bytes)
                {
                    break;
                }
                sb.Append(entry.ToString());
                included++;
            }

            if (items.Count > included)
            {
                sb.AppendLine(string.Format("\n> 其余 {0} 部请查看本地 latest_report.html", items.Count - included));
            }
            return sb.ToString();
        }

        public static PushResult Push(PushConfig cfg, List<VideoItem> items, string moduleTitle)
        {
            if (cfg == null || cfg.channel == "none" || string.IsNullOrWhiteSpace(cfg.tokenOrUrl))
            {
                return new PushResult { Success = false, Message = "未配置微信推送通道" };
            }
            if (items == null || items.Count == 0)
            {
                return new PushResult { Success = false, Message = "没有可推送的影片" };
            }

            string modName = string.IsNullOrWhiteSpace(moduleTitle) ? "顶级施法材料" : moduleTitle;
            string title = string.Format("J助手·{0} 发现 {1} 部新片 ({2})", modName, items.Count, DateTime.Now.ToString("MM-dd"));
            string md = BuildMarkdownBody(items, modName, cfg.channel == "wecom");
            return SendRaw(cfg, title, md);
        }

        public static PushResult PushTest(PushConfig cfg)
        {
            if (cfg == null || cfg.channel == "none" || string.IsNullOrWhiteSpace(cfg.tokenOrUrl))
            {
                return new PushResult { Success = false, Message = "请先选择推送通道并填写 Token / Webhook URL。" };
            }

            string title = "J助手 v" + AppMeta.Version + " 推送测试 (" + DateTime.Now.ToString("MM-dd HH:mm") + ")";
            string md = "### J助手推送连通性测试\n\n- 状态：配置验证成功\n- 客户端：Windows Desktop v" + AppMeta.Version + "\n- 时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            return SendRaw(cfg, title, md);
        }

        static PushResult SendRaw(PushConfig cfg, string title, string markdownBody)
        {
            var js = new JavaScriptSerializer();
            string url;
            string payload;
            string contentType = "application/json; charset=utf-8";
            string channel = (cfg.channel ?? "none").Trim().ToLowerInvariant();
            string key = (cfg.tokenOrUrl ?? "").Trim();

            if (channel == "pushplus")
            {
                url = "https://www.pushplus.plus/send";
                payload = js.Serialize(new
                {
                    token = key,
                    title = title,
                    content = markdownBody,
                    template = "markdown"
                });
            }
            else if (channel == "serverchan")
            {
                url = "https://sctapi.ftqq.com/" + key + ".send";
                contentType = "application/x-www-form-urlencoded; charset=utf-8";
                payload = "title=" + Uri.EscapeDataString(title) + "&desp=" + Uri.EscapeDataString(markdownBody);
            }
            else if (channel == "wecom")
            {
                if (!Program.IsSafeHttpUrl(key))
                    return new PushResult { Success = false, Message = "企业微信 Webhook 地址必须为有效的 http/https URL。" };
                url = key;
                payload = js.Serialize(new
                {
                    msgtype = "markdown",
                    markdown = new { content = markdownBody }
                });
            }
            else
            {
                return new PushResult { Success = false, Message = "未知推送通道: " + channel };
            }

            int statusCode = 0;
            string rawResp = "";
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                HttpHelper.ApplyNetworkTuning(req);
                req.Method = "POST";
                req.Timeout = 12000;
                req.ReadWriteTimeout = 12000;
                req.ContentType = contentType;
                req.UserAgent = "JableTracker-Windows/" + AppMeta.Version;
                byte[] bytes = Encoding.UTF8.GetBytes(payload);
                req.ContentLength = bytes.Length;
                using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    statusCode = (int)resp.StatusCode;
                    rawResp = sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                using (var r = wex.Response as HttpWebResponse)
                {
                    if (r != null)
                    {
                        statusCode = (int)r.StatusCode;
                        try
                        {
                            using (var sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                                rawResp = sr.ReadToEnd();
                        }
                        catch { }
                    }
                }
                return new PushResult
                {
                    Success = false,
                    StatusCode = statusCode,
                    RawResponse = rawResp,
                    Message = statusCode > 0 ? ("HTTP " + statusCode + "：" + wex.Message) : wex.Message
                };
            }
            catch (Exception ex)
            {
                return new PushResult { Success = false, Message = ex.Message };
            }

            return ValidateChannelResponse(channel, statusCode, rawResp);
        }

        static PushResult ValidateChannelResponse(string channel, int statusCode, string rawResp)
        {
            var res = new PushResult
            {
                StatusCode = statusCode,
                RawResponse = rawResp
            };

            if (statusCode < 200 || statusCode >= 300)
            {
                res.Success = false;
                res.Message = "HTTP 异常状态码：" + statusCode;
                return res;
            }

            try
            {
                var js = new JavaScriptSerializer();
                var root = js.DeserializeObject(rawResp) as Dictionary<string, object>;
                if (root != null)
                {
                    if (channel == "pushplus")
                    {
                        int code = ReadInt(root, "code", -1);
                        string msg = ReadStr(root, "msg");
                        res.Success = (code == 200);
                        res.Message = res.Success ? "PushPlus 推送成功" : string.Format("PushPlus 返回错误 (code={0}): {1}", code, msg);
                        return res;
                    }
                    if (channel == "serverchan")
                    {
                        int code = root.ContainsKey("code") ? ReadInt(root, "code", -1) : ReadInt(root, "errno", -1);
                        string msg = ReadStr(root, "message");
                        if (string.IsNullOrEmpty(msg)) msg = ReadStr(root, "errmsg");
                        res.Success = (code == 0);
                        res.Message = res.Success ? "Server酱推送成功" : string.Format("Server酱返回错误 (code={0}): {1}", code, msg);
                        return res;
                    }
                    if (channel == "wecom")
                    {
                        int errcode = ReadInt(root, "errcode", -1);
                        string errmsg = ReadStr(root, "errmsg");
                        res.Success = (errcode == 0);
                        res.Message = res.Success ? "企业微信推送成功" : string.Format("企业微信返回错误 (errcode={0}): {1}", errcode, errmsg);
                        return res;
                    }
                }
            }
            catch { }

            res.Success = true;
            res.Message = "推送请求已送达（HTTP " + statusCode + "）";
            return res;
        }

        static int ReadInt(Dictionary<string, object> map, string key, int fallback)
        {
            if (map == null || !map.ContainsKey(key) || map[key] == null) return fallback;
            try { return Convert.ToInt32(map[key]); }
            catch { return fallback; }
        }

        static string ReadStr(Dictionary<string, object> map, string key)
        {
            if (map == null || !map.ContainsKey(key) || map[key] == null) return "";
            return Convert.ToString(map[key]);
        }
    }

    static class ReportGenerator
    {
        static string Esc(string s) { return WebUtility.HtmlEncode(s ?? ""); }
        static string SafeHref(string url) { return Program.IsSafeHttpUrl(url) ? Esc(url) : "#"; }

        public static void GenerateHtml(List<VideoItem> items, int totalScanned, string path, string moduleTitle)
        {
            bool dark = AppTheme.IsDark;
            string bgBody = dark ? "#0f172a" : "#f8fafc";
            string fgBody = dark ? "#e2e8f0" : "#1e293b";
            string fgHead = dark ? "#f8fafc" : "#0f172a";
            string fgMeta = dark ? "#94a3b8" : "#64748b";
            string bgCard = dark ? "#1e293b" : "#ffffff";
            string bdCard = dark ? "#334155" : "#cbd5e1";
            string bgIntro = dark ? "#0f172a" : "#f1f5f9";
            string fgIntro = dark ? "#cbd5e1" : "#334155";
            string hoverBg = dark ? "#334155" : "#e2e8f0";
            string modName = string.IsNullOrWhiteSpace(moduleTitle) ? "顶级施法材料" : moduleTitle;

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang='zh-CN'><head><meta charset='utf-8'>");
            sb.AppendLine("<title>J助手 v" + AppMeta.Version + " 新片报告</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei UI',system-ui,sans-serif;background:" + bgBody + ";color:" + fgBody + ";margin:0;padding:24px;}");
            sb.AppendLine(".wrap{max-width:1180px;margin:0 auto;}");
            sb.AppendLine("h1{margin:0 0 8px;font-size:24px;color:" + fgHead + ";}");
            sb.AppendLine(".meta{color:" + fgMeta + ";margin-bottom:20px;font-size:14px;}");
            sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(auto-fill,minmax(355px,1fr));gap:16px;}");
            sb.AppendLine(".card{background:" + bgCard + ";border:1px solid " + bdCard + ";border-radius:12px;overflow:hidden;display:flex;flex-direction:column;}");
            sb.AppendLine(".card-top{display:flex;gap:12px;padding:12px;}");
            sb.AppendLine(".cover{width:100px;height:136px;object-fit:cover;border-radius:6px;background:#0f172a;flex-shrink:0;}");
            sb.AppendLine(".info{flex:1;min-width:0;}");
            sb.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:999px;font-size:11px;font-weight:600;margin-right:5px;margin-bottom:4px;}");
            sb.AppendLine(".b-new{background:#16a34a;color:#fff;} .b-old{background:#475569;color:#e2e8f0;} .b-res{background:#d97706;color:#fff;} .b-sub{background:#0284c7;color:#fff;} .b-jb{background:#7c3aed;color:#fff;} .b-fav{background:#eab308;color:#0f172a;}");
            sb.AppendLine(".code{font-family:Consolas,monospace;font-size:15px;font-weight:700;color:#2563eb;}");
            if (dark) sb.AppendLine(".code{color:#38bdf8;}");
            sb.AppendLine(".actress{font-size:14px;color:#ec4899;font-weight:600;margin:4px 0;}");
            sb.AppendLine(".title{font-size:13.5px;color:" + fgHead + ";font-weight:600;line-height:1.45;margin-bottom:4px;}");
            sb.AppendLine(".orig{font-size:11.5px;color:" + fgMeta + ";line-height:1.35;margin-bottom:4px;}");
            sb.AppendLine(".intro{font-size:12.5px;color:" + fgIntro + ";line-height:1.5;background:" + bgIntro + ";border-radius:6px;padding:8px 10px;margin:0 12px 12px;white-space:pre-line;max-height:110px;overflow-y:auto;}");
            sb.AppendLine(".date{font-size:12px;color:" + fgMeta + ";margin-top:4px;}");
            sb.AppendLine(".actions{display:flex;border-top:1px solid " + bdCard + ";margin-top:auto;}");
            sb.AppendLine(".actions a{flex:1;text-align:center;padding:9px;text-decoration:none;font-size:13px;font-weight:600;color:#2563eb;}");
            if (dark) sb.AppendLine(".actions a{color:#38bdf8;}");
            sb.AppendLine(".actions a:hover{background:" + hoverBg + ";} .actions a+a{border-left:1px solid " + bdCard + ";color:" + fgMeta + ";}");
            sb.AppendLine("</style></head><body><div class='wrap'>");
            sb.AppendLine(string.Format("<h1>J助手 v{0} · {1} 新片报告</h1>", AppMeta.Version, Esc(modName)));
            sb.AppendLine(string.Format("<div class='meta'>生成时间：{0} ｜ 当前展示 {1} 条（本次共扫描 {2} 条近期作品）</div>",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), items.Count, totalScanned));
            sb.AppendLine("<div class='grid'>");
            foreach (var it in items)
            {
                string badgeCls = it.IsNew ? "b-new" : "b-old";
                string badgeTxt = it.IsNew ? "未看新片" : "已看过";
                sb.AppendLine("<div class='card'><div class='card-top'>");
                if (Program.IsSafeHttpUrl(it.CoverUrl))
                    sb.AppendLine(string.Format("<img class='cover' src='{0}' loading='lazy' alt='{1}'>", SafeHref(it.CoverUrl), Esc(it.Code)));
                sb.AppendLine("<div class='info'>");
                sb.Append("<div>");
                sb.AppendFormat("<span class='badge {0}'>{1}</span>", badgeCls, badgeTxt);
                if (it.IsFavorite) sb.Append("<span class='badge b-fav'>★ 收藏</span>");
                if (it.JableMatched) sb.Append("<span class='badge b-jb'>Jable已收录</span>");
                if (it.HasChineseSub) sb.Append("<span class='badge b-sub'>中文字幕</span>");
                sb.AppendFormat("<span class='badge b-res'>{0}</span>", Esc(it.StatusTag));
                sb.AppendFormat("<span class='code'>{0}</span></div>", Esc(it.Code));
                sb.AppendLine();
                sb.AppendLine(string.Format("<div class='actress'>#{0} {1}</div>", it.ActressRank, Esc(it.ActressName)));
                sb.AppendLine(string.Format("<div class='title'>{0}</div>", Esc(it.DisplayTitle)));
                if (!string.IsNullOrWhiteSpace(it.Title) && !string.Equals(it.Title, it.DisplayTitle, StringComparison.Ordinal))
                    sb.AppendLine(string.Format("<div class='orig'>原题：{0}</div>", Esc(it.Title)));
                sb.AppendLine(string.Format("<div class='date'>Jable发布：{0} ｜ 来源：{1}</div>", Esc(it.DisplayJablePublished), Esc(it.Source)));
                sb.AppendLine("</div></div>");
                if (!string.IsNullOrWhiteSpace(it.DisplayIntro) && !string.Equals(it.DisplayIntro, it.DisplayTitle, StringComparison.Ordinal))
                    sb.AppendLine(string.Format("<div class='intro'>{0}</div>", Esc(it.DisplayIntro)));
                sb.AppendLine(string.Format("<div class='actions'><a href='{0}' target='_blank' rel='noopener noreferrer'>▶ 打开 Jable 观看</a><a href='{1}' target='_blank' rel='noopener noreferrer'>查看来源详情</a></div>",
                    SafeHref(it.JableUrl), SafeHref(it.DetailUrl)));
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</div></div></body></html>");
            Storage.AtomicWriteAllText(path, sb.ToString());
        }
    }
}
