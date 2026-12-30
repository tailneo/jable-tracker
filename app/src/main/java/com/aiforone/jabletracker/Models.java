package com.aiforone.jabletracker;

import java.util.Locale;

public class Models {

    public static class ActressInfo {
        public int rank;
        public String name;
        public String jpName;
        public String modelUrl;

        public ActressInfo(int rank, String name, String jpName, String modelUrl) {
            this.rank = rank;
            this.name = name != null ? name : "";
            this.jpName = (jpName != null && !jpName.trim().isEmpty()) ? jpName.trim() : this.name;
            this.modelUrl = (modelUrl != null && !modelUrl.trim().isEmpty()) ? modelUrl.trim() : "-";
        }

        public ActressInfo copy() {
            return new ActressInfo(rank, name, jpName, modelUrl);
        }
    }

    public static class VideoItem {
        public int actressRank;
        public String actressName;
        public String actressJpName;
        public String code;
        public String title;
        public String summary;
        public String statusTag; // "新作", "预约", "近期", "实力新人", "新人预约"
        public String releaseDate;
        public String source;
        public String detailUrl;
        public String coverUrl;
        public boolean isNew;
        public boolean isFavorite;
        public boolean isRookie;

        // Jable public search index verification fields
        public boolean jableVerified;
        public String jableUrl;
        public String jableTitle;
        public String jableSnippet;
        public boolean jableHasChineseSub;
        public String jablePublishedText;
        public int jableAgeDays = -1;

        // Localized Simplified Chinese fields
        public String translatedTitle;
        public String translatedSummary;

        // Full DMM detail fields (loaded on demand)
        public String studio;
        public String duration;
        public boolean detailLoaded;
        public String dmmIntroJp;
        public String dmmIntroZh;

        public String getSafeCode() {
            return code != null ? code.trim().toUpperCase(Locale.US) : "";
        }

        public String getJableUrl() {
            if (jableUrl != null && !jableUrl.trim().isEmpty()) {
                return jableUrl.trim();
            }
            return "https://jable.tv/videos/" + getSafeCode().toLowerCase(Locale.US) + "/";
        }

        public String getDisplayTitle() {
            if (translatedTitle != null && !translatedTitle.trim().isEmpty()) {
                return translatedTitle.trim();
            }
            if (jableTitle != null && !jableTitle.trim().isEmpty()) {
                return jableTitle.trim();
            }
            return title != null ? title.trim() : "";
        }

        public String getOriginalTitle() {
            if (title != null && !title.trim().isEmpty()) {
                return title.trim();
            }
            if (jableTitle != null && !jableTitle.trim().isEmpty()) {
                return jableTitle.trim();
            }
            return "";
        }

        public String getDisplaySummary() {
            if (translatedSummary != null && !translatedSummary.trim().isEmpty()) {
                return translatedSummary.trim();
            }
            if (summary != null && !summary.trim().isEmpty()) {
                return summary.trim();
            }
            return jableSnippet != null ? jableSnippet.trim() : "";
        }

        public String getOriginalSynopsis() {
            if (dmmIntroJp != null && !dmmIntroJp.trim().isEmpty()) {
                return dmmIntroJp.trim();
            }
            if (summary != null && !summary.trim().isEmpty()) {
                return summary.trim();
            }
            return jableSnippet != null ? jableSnippet.trim() : "";
        }

        public String getLocalizedSynopsis() {
            if (dmmIntroZh != null && !dmmIntroZh.trim().isEmpty()) {
                return dmmIntroZh.trim();
            }
            return getDisplaySummary();
        }

        public String getDisplayJablePublished() {
            if (jablePublishedText != null && !jablePublishedText.trim().isEmpty()) {
                return jablePublishedText.trim();
            }
            if (jableVerified) return "已收录";
            return "-";
        }

        public VideoItem copy() {
            VideoItem c = new VideoItem();
            c.actressRank = this.actressRank;
            c.actressName = this.actressName;
            c.actressJpName = this.actressJpName;
            c.code = this.code;
            c.title = this.title;
            c.summary = this.summary;
            c.statusTag = this.statusTag;
            c.releaseDate = this.releaseDate;
            c.source = this.source;
            c.detailUrl = this.detailUrl;
            c.coverUrl = this.coverUrl;
            c.isNew = this.isNew;
            c.isFavorite = this.isFavorite;
            c.isRookie = this.isRookie;
            c.jableVerified = this.jableVerified;
            c.jableUrl = this.jableUrl;
            c.jableTitle = this.jableTitle;
            c.jableSnippet = this.jableSnippet;
            c.jableHasChineseSub = this.jableHasChineseSub;
            c.jablePublishedText = this.jablePublishedText;
            c.jableAgeDays = this.jableAgeDays;
            c.translatedTitle = this.translatedTitle;
            c.translatedSummary = this.translatedSummary;
            c.studio = this.studio;
            c.duration = this.duration;
            c.detailLoaded = this.detailLoaded;
            c.dmmIntroJp = this.dmmIntroJp;
            c.dmmIntroZh = this.dmmIntroZh;
            return c;
        }
    }

    public static class PushConfig {
        public String channel = "none"; // "none", "pushplus", "serverchan", "wecom"
        public String tokenOrUrl = "";
        public boolean includeUpcoming = true;
        public boolean onlyJableIndexed = true;
        public boolean onlyChineseSub = false;
        public boolean onlyFavorites = false;
        public String sortMode = "default"; // "default", "date_desc", "rank", "sub_first"
        public int maxAgeDays = 360; // 0 = all, 90 = 3m, 185 = 6m, 360 = <1y (default)
        public boolean autoTranslateChinese = true;
        public boolean dailyScheduleEnabled = false;
        public int maxPerActress = 8;
        public String preferredBrowserPkg = "";
        public String preferredBrowserActivity = "";
        public String githubRepo = ""; // e.g. "username/jable-tracker"
        public String githubToken = ""; // Optional: only needed for Private repos
        public boolean autoCheckUpdate = true;
        public long lastUpdateCheckMs = 0L;
        public String searchApiProvider = "auto"; // "auto", "serper", "brave"
        public String searchApiKey = "";
        public String themeMode = "system"; // "system", "light", "dark"
    }
}
