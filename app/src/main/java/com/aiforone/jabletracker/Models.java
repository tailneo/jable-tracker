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
    }

    public static class VideoItem {
        public int actressRank;
        public String actressName;
        public String actressJpName;
        public String code;
        public String title;
        public String summary;
        public String statusTag; // "新作", "预约", "近期"
        public String releaseDate;
        public String source;
        public String detailUrl;
        public String coverUrl;
        public boolean isNew;

        // Jable public search index verification fields
        public boolean jableVerified;
        public String jableUrl;
        public String jableTitle;
        public String jableSnippet;
        public boolean jableHasChineseSub;

        // Localized Simplified Chinese fields
        public String translatedTitle;
        public String translatedSummary;

        public String getJableUrl() {
            if (jableUrl != null && !jableUrl.trim().isEmpty()) {
                return jableUrl.trim();
            }
            return "https://jable.tv/videos/" + (code != null ? code.toLowerCase(Locale.US) : "") + "/";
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

        public String getDisplaySummary() {
            if (translatedSummary != null && !translatedSummary.trim().isEmpty()) {
                return translatedSummary.trim();
            }
            if (summary != null && !summary.trim().isEmpty()) {
                return summary.trim();
            }
            return jableSnippet != null ? jableSnippet.trim() : "";
        }
    }

    public static class PushConfig {
        public String channel = "none"; // "none", "pushplus", "serverchan", "wecom"
        public String tokenOrUrl = "";
        public boolean includeUpcoming = true;
        public boolean onlyJableIndexed = true;
        public boolean autoTranslateChinese = true;
        public boolean dailyScheduleEnabled = false;
        public int maxPerActress = 8;
        public String preferredBrowserPkg = "";
        public String preferredBrowserActivity = "";
        public String githubRepo = ""; // e.g. "username/jable-tracker"
        public String githubToken = ""; // Optional: only needed for Private repos
        public boolean autoCheckUpdate = true;
        public long lastUpdateCheckMs = 0L;
    }
}
