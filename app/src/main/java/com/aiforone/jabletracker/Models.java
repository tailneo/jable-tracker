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
        public String statusTag; // "新作", "预约", "近期"
        public String releaseDate;
        public String source;
        public String detailUrl;
        public String coverUrl;
        public boolean isNew;

        public String getJableUrl() {
            return "https://jable.tv/videos/" + (code != null ? code.toLowerCase(Locale.US) : "") + "/";
        }
    }

    public static class PushConfig {
        public String channel = "none"; // "none", "pushplus", "serverchan", "wecom"
        public String tokenOrUrl = "";
        public boolean includeUpcoming = true;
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
