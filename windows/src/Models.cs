using System;
using System.Collections.Generic;

namespace JableTop20Tracker
{
    public class ActressInfo
    {
        public int rank { get; set; }
        public string name { get; set; }
        public string jpName { get; set; }
        public string modelUrl { get; set; }
    }

    public class WatchlistData
    {
        public string generatedAt { get; set; }
        public List<ActressInfo> top20 { get; set; }
        public List<string> seenVideoCodes { get; set; }
        public List<string> favoriteCodes { get; set; }

        public WatchlistData()
        {
            top20 = new List<ActressInfo>();
            seenVideoCodes = new List<string>();
            favoriteCodes = new List<string>();
        }
    }

    public class PushConfig
    {
        public string channel { get; set; } // "none", "pushplus", "serverchan", "wecom"
        public string tokenOrUrl { get; set; }
        public bool autoMarkSeen { get; set; }
        public bool includeUpcoming { get; set; }
        public bool onlyJableMatched { get; set; }
        public bool onlyChineseSub { get; set; }
        public bool translateToZh { get; set; }
        public string searchApiProvider { get; set; } // "auto", "serper", "brave"
        public string searchApiKey { get; set; }
        public int maxPerActress { get; set; }

        // GitHub Releases OTA updater
        public string githubRepo { get; set; }
        public string githubToken { get; set; }
        public bool autoCheckUpdate { get; set; }
        public long lastUpdateCheckMs { get; set; }

        // Browser launch preference
        public string browserPath { get; set; }
        public bool browserIncognito { get; set; }

        // UI & Sort preferences
        public string sortMode { get; set; } // "default", "date", "rank", "sub"
        public string themeMode { get; set; } // "system", "light", "dark"
        public int maxAgeDays { get; set; }   // 0 = all, 90 = 3m, 185 = 6m, 360 = <1y (default)
        public int windowX { get; set; }
        public int windowY { get; set; }
        public int windowW { get; set; }
        public int windowH { get; set; }
        public bool windowMaximized { get; set; }
        public int splitterDistance { get; set; }

        public PushConfig()
        {
            channel = "none";
            tokenOrUrl = "";
            autoMarkSeen = true;
            includeUpcoming = true;
            onlyJableMatched = true;
            onlyChineseSub = false;
            translateToZh = true;
            searchApiProvider = "auto";
            searchApiKey = "";
            maxPerActress = 8;

            githubRepo = AppMeta.DefaultGitHubRepo;
            githubToken = "";
            autoCheckUpdate = true;
            lastUpdateCheckMs = 0L;

            browserPath = "";
            browserIncognito = false;

            sortMode = "default";
            themeMode = "system";
            maxAgeDays = 360;
            windowX = -1;
            windowY = -1;
            windowW = 0;
            windowH = 0;
            windowMaximized = true;
            splitterDistance = 0;
        }
    }

    public class VideoItem
    {
        public int ActressRank { get; set; }
        public string ActressName { get; set; }
        public string ActressJpName { get; set; }
        public string Code { get; set; }
        public string Title { get; set; }
        public string TitleZh { get; set; }
        public string JableTitle { get; set; }
        public string JableSnippet { get; set; }
        public string IntroJp { get; set; }
        public string IntroZh { get; set; }
        public string Studio { get; set; }
        public string Duration { get; set; }
        public string StatusTag { get; set; } // "新作", "预约", "近期", "实力新人", "新人预约"
        public string ReleaseDate { get; set; }
        public string Source { get; set; }
        public string DetailUrl { get; set; }
        public string CoverUrl { get; set; }
        public string MatchedJableUrl { get; set; }
        public bool JableMatched { get; set; }
        public string JableMatchState { get; set; } // "pending", "matched", "not_found", "error"
        public bool HasChineseSub { get; set; }
        public string JablePublishedText { get; set; } // e.g. "3天前", "2周前", "1个月前", "2026/11/14"
        public int JableAgeDays { get; set; }          // -1 = unknown
        public bool IsNew { get; set; }
        public bool IsFavorite { get; set; }

        public VideoItem()
        {
            JableAgeDays = -1;
        }

        public string DisplayJablePublished
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(JablePublishedText)) return JablePublishedText;
                if (JableMatched) return "已收录";
                if (JableMatchState == "pending") return "核验中";
                return "-";
            }
        }

        public string JableUrl
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(MatchedJableUrl))
                    return MatchedJableUrl;
                return "https://jable.tv/videos/" + (Code ?? "").ToLowerInvariant() + "/";
            }
        }

        public string DisplayTitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(TitleZh)) return TitleZh;
                if (!string.IsNullOrWhiteSpace(JableTitle)) return JableTitle;
                return Title ?? "";
            }
        }

        public string DisplayIntro
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(IntroZh)) return IntroZh;
                if (!string.IsNullOrWhiteSpace(JableSnippet)) return JableSnippet;
                return "";
            }
        }
    }

    public class VideoCacheEntry
    {
        public string code { get; set; }
        public string state { get; set; } // "matched", "not_found"
        public string jableUrl { get; set; }
        public bool hasChineseSub { get; set; }
        public string jableTitle { get; set; }
        public string jableSnippet { get; set; }
        public string jablePublishedText { get; set; }
        public string jablePublishedUtc { get; set; }
        public bool listingDateChecked { get; set; }
        public int listingDateVer { get; set; }
        public string introJp { get; set; }
        public string studio { get; set; }
        public string duration { get; set; }
        public string titleZh { get; set; }
        public string introZh { get; set; }
        public string checkedAtUtc { get; set; }
    }

    public class JableVerifyStats
    {
        public int MatchedCount { get; set; }
        public int NotFoundCount { get; set; }
        public int ErrorCount { get; set; }
        public int CachedCount { get; set; }
        public string ActiveEngine { get; set; }
        public bool ProbeFailedAll { get; set; }
        public bool BingRedirectedToCn { get; set; }
        public bool ApiFallbackUsed { get; set; }
        public string ApiErrorMessage { get; set; }
        public string DiagnosticSummary { get; set; }
    }

    public class PushResult
    {
        public bool Success { get; set; }
        public int StatusCode { get; set; }
        public string Message { get; set; }
        public string RawResponse { get; set; }
    }
}
