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
        h.tvTitle.setText(it.title != null && !it.title.isEmpty() ? it.title : "(暂无标题)");
        h.tvStatusTag.setText(it.statusTag);
        h.tvMeta.setText("发售：" + it.releaseDate + " · " + it.source);

        h.tvBadgeNew.setText(it.isNew ? "新片" : "已看");
        int pillColor = ContextCompat.getColor(h.itemView.getContext(),
                it.isNew ? R.color.badge_new_bg : R.color.badge_seen_bg);
        if (h.tvBadgeNew.getBackground() instanceof GradientDrawable) {
            ((GradientDrawable) h.tvBadgeNew.getBackground().mutate()).setColor(pillColor);
        } else {
            h.tvBadgeNew.setBackgroundColor(pillColor);
        }

        h.btnMarkSeen.setVisibility(it.isNew ? View.VISIBLE : View.GONE);
        CoverLoader.load(h.ivCover, it.coverUrl);

        h.itemView.setOnClickListener(v -> listener.onWatchJable(it));
        h.btnWatchJable.setOnClickListener(v -> listener.onWatchJable(it));
        h.btnDetail.setOnClickListener(v -> listener.onOpenDetail(it));
        h.btnCopyCode.setOnClickListener(v -> listener.onCopyCode(it));
        h.btnMarkSeen.setOnClickListener(v -> listener.onMarkSeen(it));
    }

    @Override
    public int getItemCount() {
        return items.size();
    }

    static class VH extends RecyclerView.ViewHolder {
        ImageView ivCover;
        TextView tvBadgeNew, tvCode, tvStatusTag, tvActress, tvTitle, tvMeta;
        MaterialButton btnCopyCode, btnMarkSeen, btnDetail, btnWatchJable;

        VH(@NonNull View v) {
            super(v);
            ivCover = v.findViewById(R.id.ivCover);
            tvBadgeNew = v.findViewById(R.id.tvBadgeNew);
            tvCode = v.findViewById(R.id.tvCode);
            tvStatusTag = v.findViewById(R.id.tvStatusTag);
            tvActress = v.findViewById(R.id.tvActress);
            tvTitle = v.findViewById(R.id.tvTitle);
            tvMeta = v.findViewById(R.id.tvMeta);
            btnCopyCode = v.findViewById(R.id.btnCopyCode);
            btnMarkSeen = v.findViewById(R.id.btnMarkSeen);
            btnDetail = v.findViewById(R.id.btnDetail);
            btnWatchJable = v.findViewById(R.id.btnWatchJable);
        }
    }
}
