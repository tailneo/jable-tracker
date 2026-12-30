package com.aiforone.jabletracker;

import android.annotation.SuppressLint;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.LayoutInflater;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import androidx.activity.EdgeToEdge;
import androidx.activity.OnBackPressedCallback;
import androidx.annotation.NonNull;
import androidx.appcompat.app.AlertDialog;
import androidx.appcompat.app.AppCompatActivity;
import androidx.core.content.ContextCompat;
import androidx.core.graphics.Insets;
import androidx.core.view.ViewCompat;
import androidx.core.view.WindowInsetsCompat;
import androidx.recyclerview.widget.ItemTouchHelper;
import androidx.recyclerview.widget.LinearLayoutManager;
import androidx.recyclerview.widget.RecyclerView;

import com.google.android.material.appbar.MaterialToolbar;
import com.google.android.material.button.MaterialButton;
import com.google.android.material.dialog.MaterialAlertDialogBuilder;
import com.google.android.material.textfield.TextInputEditText;

import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicInteger;

public class ManageActressesActivity extends AppCompatActivity {

    private static final String STATE_MODIFIED = "state_modified";

    private WatchlistStore.WatchlistState state;
    private List<Models.ActressInfo> working = new ArrayList<>();
    private ActressAdapter adapter;
    private TextView tvCount;
    private ItemTouchHelper touchHelper;
    private boolean modified = false;
    private boolean dragMoved = false;
    private final ExecutorService suggestExec = Executors.newSingleThreadExecutor();
    private final Handler mainHandler = new Handler(Looper.getMainLooper());

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        EdgeToEdge.enable(this);
        super.onCreate(savedInstanceState);
        setContentView(R.layout.activity_manage_actresses);

        if (savedInstanceState != null) {
            modified = savedInstanceState.getBoolean(STATE_MODIFIED, false);
        }

        View root = findViewById(R.id.manageRoot);
        View header = findViewById(R.id.manageHeaderContainer);
        RecyclerView rv = findViewById(R.id.recyclerActresses);
        final int baseRvBottom = rv.getPaddingBottom();

        ViewCompat.setOnApplyWindowInsetsListener(root, (v, windowInsets) -> {
            Insets bars = windowInsets.getInsets(WindowInsetsCompat.Type.systemBars() | WindowInsetsCompat.Type.displayCutout());
            v.setPadding(bars.left, 0, bars.right, 0);
            header.setPadding(header.getPaddingLeft(), bars.top, header.getPaddingRight(), header.getPaddingBottom());
            rv.setPadding(rv.getPaddingLeft(), rv.getPaddingTop(), rv.getPaddingRight(), baseRvBottom + bars.bottom);
            return WindowInsetsCompat.CONSUMED;
        });

        getOnBackPressedDispatcher().addCallback(this, new OnBackPressedCallback(true) {
            @Override
            public void handleOnBackPressed() {
                finishWithStatus();
            }
        });

        MaterialToolbar toolbar = findViewById(R.id.manageToolbar);
        toolbar.setNavigationOnClickListener(v -> finishWithStatus());

        tvCount = findViewById(R.id.tvActressCount);
        MaterialButton btnAdd = findViewById(R.id.btnAddActress);
        MaterialButton btnReset = findViewById(R.id.btnResetDefault);

        state = WatchlistStore.load(this);
        working = new ArrayList<>(state.actresses);

        rv.setLayoutManager(new LinearLayoutManager(this));
        adapter = new ActressAdapter();
        rv.setAdapter(adapter);

        ItemTouchHelper.SimpleCallback dragCallback = new ItemTouchHelper.SimpleCallback(
                ItemTouchHelper.UP | ItemTouchHelper.DOWN, 0) {
            @Override
            public boolean onMove(@NonNull RecyclerView recyclerView,
                                  @NonNull RecyclerView.ViewHolder viewHolder,
                                  @NonNull RecyclerView.ViewHolder target) {
                int from = viewHolder.getBindingAdapterPosition();
                int to = target.getBindingAdapterPosition();
                if (from == RecyclerView.NO_POSITION || to == RecyclerView.NO_POSITION || from == to) {
                    return false;
                }
                Collections.swap(working, from, to);
                adapter.notifyItemMoved(from, to);
                dragMoved = true;
                return true;
            }

            @Override
            public void onSwiped(@NonNull RecyclerView.ViewHolder viewHolder, int direction) {
                // Swipe disabled
            }

            @Override
            public void clearView(@NonNull RecyclerView recyclerView, @NonNull RecyclerView.ViewHolder viewHolder) {
                super.clearView(recyclerView, viewHolder);
                if (dragMoved) {
                    dragMoved = false;
                    persistAndRefresh();
                }
            }
        };
        touchHelper = new ItemTouchHelper(dragCallback);
        touchHelper.attachToRecyclerView(rv);

        btnAdd.setOnClickListener(v -> showEditDialog(null));
        btnReset.setOnClickListener(v -> new MaterialAlertDialogBuilder(this)
                .setTitle("恢复默认 Top 20？")
                .setMessage("将恢复为默认热门 Top 20 名单，不会影响已看番号与收藏记录。")
                .setPositiveButton("确定恢复", (d, w) -> {
                    working = WatchlistStore.loadDefaultActresses(this);
                    persistAndRefresh();
                    Toast.makeText(this, "已恢复默认 Top 20 名单", Toast.LENGTH_SHORT).show();
                })
                .setNegativeButton("取消", null)
                .show());

        updateCountLabel();
    }

    @Override
    protected void onSaveInstanceState(@NonNull Bundle outState) {
        super.onSaveInstanceState(outState);
        outState.putBoolean(STATE_MODIFIED, modified);
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        mainHandler.removeCallbacksAndMessages(null);
        suggestExec.shutdownNow();
    }

    private void finishWithStatus() {
        setResult(modified ? RESULT_OK : RESULT_CANCELED);
        finish();
    }

    private void persistAndRefresh() {
        for (int i = 0; i < working.size(); i++) {
            working.get(i).rank = i + 1;
        }
        state.actresses = new ArrayList<>(working);
        WatchlistStore.saveAsync(this, state);
        modified = true;
        adapter.notifyDataSetChanged();
        updateCountLabel();
    }

    private void updateCountLabel() {
        tvCount.setText("共 " + working.size() + " 位女优（可拖动 ≡ 排序，即时保存）");
    }

    private boolean isDuplicateActress(String name, String jpName, Models.ActressInfo ignoreSelf) {
        String nLow = name != null ? name.trim().toLowerCase(Locale.US) : "";
        String jLow = jpName != null ? jpName.trim().toLowerCase(Locale.US) : "";
        for (Models.ActressInfo a : working) {
            if (a == ignoreSelf || a == null) continue;
            String an = a.name != null ? a.name.trim().toLowerCase(Locale.US) : "";
            String aj = a.jpName != null ? a.jpName.trim().toLowerCase(Locale.US) : "";
            if (!jLow.isEmpty() && (jLow.equals(aj) || jLow.equals(an))) return true;
            if (!nLow.isEmpty() && (nLow.equals(an) || nLow.equals(aj))) return true;
        }
        return false;
    }

    private void showEditDialog(Models.ActressInfo editingTarget) {
        View v = LayoutInflater.from(this).inflate(R.layout.dialog_edit_actress, null);
        TextInputEditText etName = v.findViewById(R.id.etDisplayName);
        TextInputEditText etJp = v.findViewById(R.id.etJpName);
        TextView tvSuggestHeader = v.findViewById(R.id.tvSuggestHeader);
        LinearLayout llSuggestions = v.findViewById(R.id.llSuggestions);

        boolean isNew = (editingTarget == null);
        if (!isNew) {
            etName.setText(editingTarget.name);
            etJp.setText(editingTarget.jpName);
        }

        final boolean[] suppressWatcher = {false};
        final AtomicInteger searchSeq = new AtomicInteger(0);
        final Runnable[] pendingOnline = {null};

        final java.util.function.Consumer<List<ActressSuggester.Suggestion>> renderList = list -> {
            llSuggestions.removeAllViews();
            if (list == null || list.isEmpty()) {
                tvSuggestHeader.setVisibility(View.GONE);
                llSuggestions.setVisibility(View.GONE);
                return;
            }
            tvSuggestHeader.setVisibility(View.VISIBLE);
            llSuggestions.setVisibility(View.VISIBLE);

            float density = getResources().getDisplayMetrics().density;
            int padH = Math.round(10 * density);
            int padV = Math.round(9 * density);

            for (int i = 0; i < list.size(); i++) {
                ActressSuggester.Suggestion s = list.get(i);
                LinearLayout row = new LinearLayout(this);
                row.setOrientation(LinearLayout.VERTICAL);
                row.setPadding(padH, padV, padH, padV);
                row.setBackgroundColor(ContextCompat.getColor(this, R.color.card_bg));

                TypedValue outVal = new TypedValue();
                if (getTheme().resolveAttribute(android.R.attr.selectableItemBackground, outVal, true)) {
                    row.setForeground(ContextCompat.getDrawable(this, outVal.resourceId));
                }

                LinearLayout topLine = new LinearLayout(this);
                topLine.setOrientation(LinearLayout.HORIZONTAL);
                topLine.setGravity(Gravity.CENTER_VERTICAL);

                TextView tvCn = new TextView(this);
                tvCn.setText(s.cnName);
                tvCn.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14.5f);
                tvCn.setTextColor(ContextCompat.getColor(this, R.color.text_primary));
                tvCn.setTypeface(null, android.graphics.Typeface.BOLD);
                topLine.addView(tvCn);

                if (s.note != null && !s.note.isEmpty()) {
                    TextView tvNote = new TextView(this);
                    tvNote.setText("  " + s.note);
                    tvNote.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11.5f);
                    tvNote.setTextColor(ContextCompat.getColor(this, R.color.text_secondary));
                    topLine.addView(tvNote);
                }

                TextView tvJp = new TextView(this);
                tvJp.setText("日文全名：" + s.jpName + (s.isOnline ? "  · 联网" : ""));
                tvJp.setTextSize(TypedValue.COMPLEX_UNIT_SP, 12.5f);
                tvJp.setTextColor(ContextCompat.getColor(this, R.color.actress_accent));

                row.addView(topLine);
                row.addView(tvJp);

                row.setOnClickListener(clicked -> {
                    suppressWatcher[0] = true;
                    searchSeq.incrementAndGet();
                    if (pendingOnline[0] != null) mainHandler.removeCallbacks(pendingOnline[0]);

                    etName.setText(s.cnName);
                    etName.setSelection(s.cnName.length());
                    etJp.setText(s.jpName);
                    etJp.setSelection(s.jpName.length());

                    tvSuggestHeader.setVisibility(View.GONE);
                    llSuggestions.setVisibility(View.GONE);
                    llSuggestions.removeAllViews();
                    suppressWatcher[0] = false;
                });

                llSuggestions.addView(row);

                if (i < list.size() - 1) {
                    View div = new View(this);
                    div.setLayoutParams(new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 1));
                    div.setBackgroundColor(ContextCompat.getColor(this, R.color.divider_color));
                    llSuggestions.addView(div);
                }
            }
        };

        final java.util.function.Consumer<String> triggerSuggest = rawQuery -> {
            if (suppressWatcher[0]) return;
            String q = rawQuery != null ? rawQuery.trim() : "";
            int seq = searchSeq.incrementAndGet();
            if (pendingOnline[0] != null) {
                mainHandler.removeCallbacks(pendingOnline[0]);
                pendingOnline[0] = null;
            }
            if (q.isEmpty()) {
                renderList.accept(Collections.emptyList());
                return;
            }

            List<ActressSuggester.Suggestion> local = ActressSuggester.searchLocal(q, 6);
            tvSuggestHeader.setText(local.isEmpty()
                    ? "正在联网联想「" + q + "」..."
                    : "联想建议（点击自动补充中文全名与日文全名）");
            if (local.isEmpty()) {
                tvSuggestHeader.setVisibility(View.VISIBLE);
                llSuggestions.setVisibility(View.GONE);
            } else {
                renderList.accept(local);
            }

            if (local.size() < 5 && q.length() >= 1) {
                Set<String> existingJp = new HashSet<>();
                for (ActressSuggester.Suggestion s : local) existingJp.add(s.jpName);

                Runnable task = () -> {
                    if (suggestExec.isShutdown()) return;
                    suggestExec.execute(() -> {
                        if (searchSeq.get() != seq) return;
                        List<ActressSuggester.Suggestion> online = ActressSuggester.searchOnline(q, existingJp, 5);
                        mainHandler.post(() -> {
                            if (searchSeq.get() != seq || isFinishing() || isDestroyed()) return;
                            List<ActressSuggester.Suggestion> merged = new ArrayList<>(local);
                            merged.addAll(online);
                            if (merged.isEmpty()) {
                                tvSuggestHeader.setVisibility(View.GONE);
                                llSuggestions.setVisibility(View.GONE);
                            } else {
                                tvSuggestHeader.setText("联想建议（点击自动补充中文全名与日文全名）");
                                renderList.accept(merged);
                            }
                        });
                    });
                };
                pendingOnline[0] = task;
                mainHandler.postDelayed(task, 350);
            }
        };

        TextWatcher watcher = new TextWatcher() {
            @Override public void beforeTextChanged(CharSequence s, int start, int count, int after) {}
            @Override public void onTextChanged(CharSequence s, int start, int before, int count) {
                triggerSuggest.accept(s != null ? s.toString() : "");
            }
            @Override public void afterTextChanged(Editable s) {}
        };
        etName.addTextChangedListener(watcher);
        etJp.addTextChangedListener(watcher);

        AlertDialog dialog = new MaterialAlertDialogBuilder(this)
                .setTitle(isNew ? "新增追踪女优" : "编辑女优信息")
                .setView(v)
                .setPositiveButton("保存", (d, w) -> {
                    String name = etName.getText() != null ? etName.getText().toString().trim() : "";
                    String jp = etJp.getText() != null ? etJp.getText().toString().trim() : "";
                    if (name.isEmpty() && jp.isEmpty()) {
                        Toast.makeText(this, "请至少填写显示名或日文检索名", Toast.LENGTH_SHORT).show();
                        return;
                    }
                    if (name.isEmpty()) name = jp;
                    if (jp.isEmpty()) jp = name;

                    if (isDuplicateActress(name, jp, editingTarget)) {
                        Toast.makeText(this, "名单中已存在「" + name + " / " + jp + "」，无需重复添加", Toast.LENGTH_LONG).show();
                        return;
                    }

                    if (isNew) {
                        working.add(new Models.ActressInfo(working.size() + 1, name, jp, "-"));
                    } else {
                        editingTarget.name = name;
                        editingTarget.jpName = jp;
                    }
                    persistAndRefresh();
                })
                .setNegativeButton("取消", null)
                .create();

        dialog.setOnDismissListener(d -> {
            searchSeq.incrementAndGet();
            if (pendingOnline[0] != null) {
                mainHandler.removeCallbacks(pendingOnline[0]);
                pendingOnline[0] = null;
            }
        });
        dialog.show();
    }

    private class ActressAdapter extends RecyclerView.Adapter<ActressAdapter.VH> {
        @NonNull
        @Override
        public VH onCreateViewHolder(@NonNull ViewGroup parent, int viewType) {
            View v = LayoutInflater.from(parent.getContext()).inflate(R.layout.item_actress, parent, false);
            return new VH(v);
        }

        @SuppressLint("ClickableViewAccessibility")
        @Override
        public void onBindViewHolder(@NonNull VH h, int position) {
            Models.ActressInfo a = working.get(position);
            h.tvRank.setText("#" + (position + 1));
            h.tvName.setText(a.name);
            h.tvJpName.setText("日文检索：" + a.jpName);

            h.btnUp.setEnabled(position > 0);
            h.btnDown.setEnabled(position < working.size() - 1);

            h.tvDragHandle.setOnTouchListener((v, event) -> {
                if (event.getActionMasked() == MotionEvent.ACTION_DOWN && touchHelper != null) {
                    touchHelper.startDrag(h);
                }
                return false;
            });

            h.btnUp.setOnClickListener(v -> {
                int p = h.getBindingAdapterPosition();
                if (p > 0 && p < working.size()) {
                    Collections.swap(working, p, p - 1);
                    persistAndRefresh();
                }
            });

            h.btnDown.setOnClickListener(v -> {
                int p = h.getBindingAdapterPosition();
                if (p >= 0 && p < working.size() - 1) {
                    Collections.swap(working, p, p + 1);
                    persistAndRefresh();
                }
            });

            h.btnEdit.setOnClickListener(v -> {
                int p = h.getBindingAdapterPosition();
                if (p >= 0 && p < working.size()) {
                    showEditDialog(working.get(p));
                }
            });

            h.btnDelete.setOnClickListener(v -> {
                int p = h.getBindingAdapterPosition();
                if (p < 0 || p >= working.size()) return;
                if (working.size() <= 1) {
                    Toast.makeText(ManageActressesActivity.this, "至少保留 1 位女优", Toast.LENGTH_SHORT).show();
                    return;
                }
                final Models.ActressInfo target = working.get(p);
                new MaterialAlertDialogBuilder(ManageActressesActivity.this)
                        .setTitle("移除女优")
                        .setMessage("确定移除「" + target.name + "」吗？")
                        .setPositiveButton("移除", (d, w) -> {
                            // Remove by object reference instead of stale index!
                            if (working.size() > 1 && working.remove(target)) {
                                persistAndRefresh();
                            }
                        })
                        .setNegativeButton("取消", null)
                        .show();
            });
        }

        @Override
        public int getItemCount() {
            return working.size();
        }

        class VH extends RecyclerView.ViewHolder {
            TextView tvDragHandle, tvRank, tvName, tvJpName;
            MaterialButton btnUp, btnDown, btnEdit, btnDelete;

            VH(@NonNull View v) {
                super(v);
                tvDragHandle = v.findViewById(R.id.tvDragHandle);
                tvRank = v.findViewById(R.id.tvRank);
                tvName = v.findViewById(R.id.tvName);
                tvJpName = v.findViewById(R.id.tvJpName);
                btnUp = v.findViewById(R.id.btnUp);
                btnDown = v.findViewById(R.id.btnDown);
                btnEdit = v.findViewById(R.id.btnEdit);
                btnDelete = v.findViewById(R.id.btnDelete);
            }
        }
    }
}
