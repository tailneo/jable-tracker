package com.aiforone.jabletracker;

import android.content.Context;
import android.graphics.drawable.GradientDrawable;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ImageView;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.core.content.ContextCompat;
import androidx.recyclerview.widget.DiffUtil;
import androidx.recyclerview.widget.ListAdapter;
import androidx.recyclerview.widget.RecyclerView;

import com.google.android.material.button.MaterialButton;

import java.util.ArrayList;
import java.util.List;
import java.util.Objects;

public class VideoAdapter extends ListAdapter<Models.VideoItem, VideoAdapter.VH> {

    public interface Listener {
        void onWatchJable(Models.VideoItem item);
        void onOpenDetailSheet(Models.VideoItem item);
        void onPreviewCover(Models.VideoItem item);
        void onCopyCode(Models.VideoItem item);
        void onMarkSeen(Models.VideoItem item);
        void onToggleFavorite(Models.VideoItem item);
        void onFollowRookie(Models.VideoItem item);
    }

    private static final DiffUtil.ItemCallback<Models.VideoItem> DIFF = new DiffUtil.ItemCallback<Models.VideoItem>() {
        @Override
        public boolean areItemsTheSame(@NonNull Models.VideoItem oldItem, @NonNull Models.VideoItem newItem) {
            String oc = oldItem.getSafeCode();
            String nc = newItem.getSafeCode();
            if (!oc.isEmpty() && !nc.isEmpty()) {
                return oc.equals(nc);
            }
            return Objects.equals(oldItem.detailUrl, newItem.detailUrl)
                    && Objects.equals(oldItem.title, newItem.title);
        }

        @Override
        public boolean areContentsTheSame(@NonNull Models.VideoItem o, @NonNull Models.VideoItem n) {
            return o.isNew == n.isNew
                    && o.isFavorite == n.isFavorite
                    && o.isRookie == n.isRookie
                    && o.jableVerified == n.jableVerified
                    && o.jableHasChineseSub == n.jableHasChineseSub
                    && o.actressRank == n.actressRank
                    && o.detailLoaded == n.detailLoaded
                    && Objects.equals(o.getSafeCode(), n.getSafeCode())
                    && Objects.equals(o.actressName, n.actressName)
                    && Objects.equals(o.getDisplayTitle(), n.getDisplayTitle())
                    && Objects.equals(o.getDisplaySummary(), n.getDisplaySummary())
                    && Objects.equals(o.statusTag, n.statusTag)
                    && Objects.equals(o.releaseDate, n.releaseDate)
                    && Objects.equals(o.jablePublishedText, n.jablePublishedText)
                    && o.jableAgeDays == n.jableAgeDays
                    && Objects.equals(o.source, n.source)
                    && Objects.equals(o.jableUrl, n.jableUrl)
                    && Objects.equals(o.coverUrl, n.coverUrl)
                    && Objects.equals(o.studio, n.studio)
                    && Objects.equals(o.duration, n.duration);
        }
    };

    private final Listener listener;

    public VideoAdapter(Listener listener) {
        super(DIFF);
        this.listener = listener;
    }

    /**
     * Submits immutable snapshots so DiffUtil always detects in-place mutations smoothly.
     */
    public void setItems(List<Models.VideoItem> list) {
        List<Models.VideoItem> snapshots = new ArrayList<>();
        if (list != null) {
            for (Models.VideoItem it : list) {
                if (it != null) snapshots.add(it.copy());
            }
        }
        submitList(snapshots);
    }

    @NonNull
    @Override
    public VH onCreateViewHolder(@NonNull ViewGroup parent, int viewType) {
        View v = LayoutInflater.from(parent.getContext()).inflate(R.layout.item_video, parent, false);
        return new VH(v);
    }

    @Override
    public void onBindViewHolder(@NonNull VH h, int position) {
        Models.VideoItem it = getItem(position);
        Context ctx = h.itemView.getContext();
        String safeCode = it.getSafeCode();

        h.tvCode.setText(!safeCode.isEmpty() ? safeCode : "(无番号)");

        String actressDisplay = it.actressName != null ? it.actressName : "";
        if (it.isRookie) {
            String prefix = "重点新人".equals(it.source) ? "重点新秀 · " : "新人 · ";
            h.tvActress.setText(prefix + actressDisplay);
        } else {
            h.tvActress.setText("#" + it.actressRank + " " + actressDisplay);
        }

        String displayTitle = it.getDisplayTitle();
        h.tvTitle.setText(!displayTitle.isEmpty() ? displayTitle : "(暂无标题)");

        String displaySummary = it.getDisplaySummary();
        if (!displaySummary.isEmpty()) {
            h.tvSummary.setText(displaySummary);
            h.tvSummary.setVisibility(View.VISIBLE);
        } else {
            h.tvSummary.setVisibility(View.GONE);
        }

        h.tvStatusTag.setText(it.statusTag != null ? it.statusTag : "");

        StringBuilder meta = new StringBuilder();
        meta.append("Jable发布：").append(it.getDisplayJablePublished())
                .append(" · ").append(it.source != null ? it.source : "");
        if (it.studio != null && !it.studio.isEmpty()) {
            meta.append(" · ").append(it.studio);
        }
        if (it.duration != null && !it.duration.isEmpty()) {
            meta.append(" · ").append(it.duration);
        }
        if (it.jableVerified && it.jableUrl != null) {
            String slug = extractSlug(it.jableUrl);
            if (!slug.isEmpty() && !slug.equalsIgnoreCase(safeCode)) {
                meta.append(" · ").append(slug);
            }
        }
        h.tvMeta.setText(meta.toString());

        h.tvBadgeNew.setText(it.isNew ? "新片" : "已看");
        int pillColor = ContextCompat.getColor(ctx,
                it.isNew ? R.color.badge_new_bg : R.color.badge_seen_bg);
        applyPillColor(h.tvBadgeNew, pillColor);

        if (it.jableVerified) {
            h.tvJableBadge.setText(it.jableHasChineseSub ? "Jable中字" : "Jable已收录");
            int jColor = ContextCompat.getColor(ctx,
                    it.jableHasChineseSub ? R.color.jable_sub_badge_bg : R.color.jable_badge_bg);
            applyPillColor(h.tvJableBadge, jColor);
            h.btnWatchJable.setText("播放");
        } else {
            h.tvJableBadge.setText("Jable未收录");
            applyPillColor(h.tvJableBadge, ContextCompat.getColor(ctx, R.color.badge_seen_bg));
            h.btnWatchJable.setText("尝试播放");
        }

        h.btnFavorite.setText(it.isFavorite ? "★" : "☆");
        h.btnFavorite.setTextColor(ContextCompat.getColor(ctx,
                it.isFavorite ? R.color.favorite_gold : R.color.favorite_inactive));

        h.btnMarkSeen.setVisibility(it.isNew ? View.VISIBLE : View.GONE);
        boolean canFollow = it.isRookie && !actressDisplay.isEmpty() && !"潜力新人".equals(actressDisplay);
        h.btnFollowRookie.setVisibility(canFollow ? View.VISIBLE : View.GONE);

        CoverLoader.load(h.ivCover, it);

        h.cardCover.setOnClickListener(v -> listener.onPreviewCover(it));
        h.itemView.setOnClickListener(v -> listener.onOpenDetailSheet(it));
        h.btnDetail.setOnClickListener(v -> listener.onOpenDetailSheet(it));
        h.btnWatchJable.setOnClickListener(v -> listener.onWatchJable(it));
        h.btnCopyCode.setOnClickListener(v -> listener.onCopyCode(it));
        h.btnMarkSeen.setOnClickListener(v -> listener.onMarkSeen(it));
        h.btnFavorite.setOnClickListener(v -> listener.onToggleFavorite(it));
        h.btnFollowRookie.setOnClickListener(v -> listener.onFollowRookie(it));
    }

    private static void applyPillColor(TextView tv, int color) {
        if (tv.getBackground() instanceof GradientDrawable) {
            ((GradientDrawable) tv.getBackground().mutate()).setColor(color);
        } else {
            tv.setBackgroundColor(color);
        }
    }

    private static String extractSlug(String url) {
        if (url == null) return "";
        int idx = url.indexOf("/videos/");
        if (idx < 0) return "";
        String rest = url.substring(idx + 8);
        int slash = rest.indexOf('/');
        return slash >= 0 ? rest.substring(0, slash) : rest;
    }

    static class VH extends RecyclerView.ViewHolder {
        View cardCover;
        ImageView ivCover;
        TextView tvBadgeNew, tvCode, tvStatusTag, tvJableBadge, tvActress, tvTitle, tvSummary, tvMeta, btnFavorite;
        MaterialButton btnFollowRookie, btnCopyCode, btnMarkSeen, btnDetail, btnWatchJable;

        VH(@NonNull View v) {
            super(v);
            cardCover = v.findViewById(R.id.cardCover);
            ivCover = v.findViewById(R.id.ivCover);
            tvBadgeNew = v.findViewById(R.id.tvBadgeNew);
            tvCode = v.findViewById(R.id.tvCode);
            tvStatusTag = v.findViewById(R.id.tvStatusTag);
            tvJableBadge = v.findViewById(R.id.tvJableBadge);
            tvActress = v.findViewById(R.id.tvActress);
            tvTitle = v.findViewById(R.id.tvTitle);
            tvSummary = v.findViewById(R.id.tvSummary);
            tvMeta = v.findViewById(R.id.tvMeta);
            btnFavorite = v.findViewById(R.id.btnFavorite);
            btnFollowRookie = v.findViewById(R.id.btnFollowRookie);
            btnCopyCode = v.findViewById(R.id.btnCopyCode);
            btnMarkSeen = v.findViewById(R.id.btnMarkSeen);
            btnDetail = v.findViewById(R.id.btnDetail);
            btnWatchJable = v.findViewById(R.id.btnWatchJable);
        }
    }
}
