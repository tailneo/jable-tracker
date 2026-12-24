package com.aiforone.jabletracker;

import android.graphics.drawable.GradientDrawable;
import android.view.LayoutInflater;
import android.view.View;
import android.view.ViewGroup;
import android.widget.ImageView;
import android.widget.TextView;

import androidx.annotation.NonNull;
import androidx.core.content.ContextCompat;
import androidx.recyclerview.widget.RecyclerView;

import com.google.android.material.button.MaterialButton;

import java.util.ArrayList;
import java.util.List;

public class VideoAdapter extends RecyclerView.Adapter<VideoAdapter.VH> {

    public interface Listener {
        void onWatchJable(Models.VideoItem item);
        void onOpenDetail(Models.VideoItem item);
        void onCopyCode(Models.VideoItem item);
        void onMarkSeen(Models.VideoItem item);
    }

    private final List<Models.VideoItem> items = new ArrayList<>();
    private final Listener listener;

    public VideoAdapter(Listener listener) {
        this.listener = listener;
    }

    public void setItems(List<Models.VideoItem> list) {
        items.clear();
        if (list != null) items.addAll(list);
        notifyDataSetChanged();
    }

    @NonNull
    @Override
    public VH onCreateViewHolder(@NonNull ViewGroup parent, int viewType) {
        View v = LayoutInflater.from(parent.getContext()).inflate(R.layout.item_video, parent, false);
        return new VH(v);
    }

    @Override
    public void onBindViewHolder(@NonNull VH h, int position) {
        Models.VideoItem it = items.get(position);
        h.tvCode.setText(it.code);
        h.tvActress.setText("#" + it.actressRank + " " + it.actressName);

        String displayTitle = it.getDisplayTitle();
        h.tvTitle.setText(!displayTitle.isEmpty() ? displayTitle : "(暂无标题)");

        String displaySummary = it.getDisplaySummary();
        if (!displaySummary.isEmpty()) {
            h.tvSummary.setText(displaySummary);
            h.tvSummary.setVisibility(View.VISIBLE);
        } else {
            h.tvSummary.setVisibility(View.GONE);
        }

        h.tvStatusTag.setText(it.statusTag);

        StringBuilder meta = new StringBuilder();
        meta.append("发售：").append(it.releaseDate).append(" · ").append(it.source);
        if (it.jableVerified && it.jableUrl != null) {
            String slug = extractSlug(it.jableUrl);
            if (!slug.isEmpty() && !slug.equalsIgnoreCase(it.code)) {
                meta.append(" · ").append(slug);
            }
        }
        h.tvMeta.setText(meta.toString());

        h.tvBadgeNew.setText(it.isNew ? "新片" : "已看");
        int pillColor = ContextCompat.getColor(h.itemView.getContext(),
                it.isNew ? R.color.badge_new_bg : R.color.badge_seen_bg);
        applyPillColor(h.tvBadgeNew, pillColor);

        if (it.jableVerified) {
            h.tvJableBadge.setText(it.jableHasChineseSub ? "Jable中字" : "Jable已收录");
            int jColor = ContextCompat.getColor(h.itemView.getContext(),
                    it.jableHasChineseSub ? R.color.brand_primary : R.color.badge_new_bg);
            applyPillColor(h.tvJableBadge, jColor);
            h.btnWatchJable.setText("播放");
        } else {
            h.tvJableBadge.setText("Jable未收录");
            applyPillColor(h.tvJableBadge, ContextCompat.getColor(h.itemView.getContext(), R.color.badge_seen_bg));
            h.btnWatchJable.setText("尝试播放");
        }

        h.btnMarkSeen.setVisibility(it.isNew ? View.VISIBLE : View.GONE);
        CoverLoader.load(h.ivCover, it.coverUrl);

        h.itemView.setOnClickListener(v -> listener.onWatchJable(it));
        h.btnWatchJable.setOnClickListener(v -> listener.onWatchJable(it));
        h.btnDetail.setOnClickListener(v -> listener.onOpenDetail(it));
        h.btnCopyCode.setOnClickListener(v -> listener.onCopyCode(it));
        h.btnMarkSeen.setOnClickListener(v -> listener.onMarkSeen(it));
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

    @Override
    public int getItemCount() {
        return items.size();
    }

    static class VH extends RecyclerView.ViewHolder {
        ImageView ivCover;
        TextView tvBadgeNew, tvCode, tvStatusTag, tvJableBadge, tvActress, tvTitle, tvSummary, tvMeta;
        MaterialButton btnCopyCode, btnMarkSeen, btnDetail, btnWatchJable;

        VH(@NonNull View v) {
            super(v);
            ivCover = v.findViewById(R.id.ivCover);
            tvBadgeNew = v.findViewById(R.id.tvBadgeNew);
            tvCode = v.findViewById(R.id.tvCode);
            tvStatusTag = v.findViewById(R.id.tvStatusTag);
            tvJableBadge = v.findViewById(R.id.tvJableBadge);
            tvActress = v.findViewById(R.id.tvActress);
            tvTitle = v.findViewById(R.id.tvTitle);
            tvSummary = v.findViewById(R.id.tvSummary);
            tvMeta = v.findViewById(R.id.tvMeta);
            btnCopyCode = v.findViewById(R.id.btnCopyCode);
            btnMarkSeen = v.findViewById(R.id.btnMarkSeen);
            btnDetail = v.findViewById(R.id.btnDetail);
            btnWatchJable = v.findViewById(R.id.btnWatchJable);
        }
    }
}
