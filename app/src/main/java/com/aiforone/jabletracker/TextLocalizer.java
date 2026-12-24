package com.aiforone.jabletracker;

import android.content.Context;
import android.icu.text.Transliterator;
import android.os.Build;

import org.json.JSONArray;
import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.Iterator;
import java.util.List;
import java.util.Map;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

/**
 * Automatic Simplified Chinese localization for video titles and summaries:
 * - Converts Traditional Chinese (e.g. Jable TW/HK titles & snippets) to Simplified Chinese
 *   using Android ICU Transliterator (API 29+) with a built-in fallback mapping table (API 24-28).
 * - Translates Japanese text (detected via Hiragana/Katakana) to Simplified Chinese via
 *   multi-provider fallback endpoints, then normalizes to Simplified Chinese.
 * - Persists localized results locally in translation_cache.json to avoid redundant network calls.
 */
public class TextLocalizer {

    public interface ProgressCallback {
        void onProgress(int done, int total, String code);
    }

    private static final String CACHE_FILE = "translation_cache.json";
    private static final int MAX_CACHE_ENTRIES = 2500;

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .connectTimeout(8, TimeUnit.SECONDS)
            .readTimeout(10, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static final ConcurrentHashMap<String, String> CACHE = new ConcurrentHashMap<>();
    private static final AtomicBoolean CACHE_LOADED = new AtomicBoolean(false);
    private static final Object DISK_LOCK = new Object();
    private static volatile Object icuT2S = null;
    private static volatile boolean icuInitTried = false;

    // Fallback Traditional -> Simplified mapping table for API 24-28 (each entry is a 2-char "繁简" pair)
    private static final Map<Character, Character> TRAD_TO_SIMP = buildTradToSimpMap();

    private static Map<Character, Character> buildTradToSimpMap() {
        String[] pairs = {
                "萬万", "與与", "專专", "業业", "叢丛", "東东", "絲丝", "丟丢", "兩两", "嚴严",
                "喪丧", "個个", "豐丰", "臨临", "為为", "麗丽", "舉举", "麼么", "義义", "烏乌",
                "樂乐", "習习", "鄉乡", "書书", "買买", "亂乱", "爭争", "於于", "虧亏", "雲云",
                "亞亚", "產产", "親亲", "億亿", "僅仅", "從从", "儀仪", "們们", "價价", "眾众",
                "優优", "會会", "偉伟", "傳传", "傷伤", "倫伦", "偽伪", "體体", "餘余", "來来",
                "俠侠", "偵侦", "側侧", "僑侨", "侶侣", "備备", "傾倾", "償偿", "儲储", "兒儿",
                "黨党", "蘭兰", "關关", "興兴", "內内", "冊册", "寫写", "軍军", "農农", "決决",
                "況况", "準准", "涼凉", "減减", "幾几", "鳳凤", "憑凭", "凱凯", "擊击", "劃划",
                "劉刘", "則则", "剛刚", "創创", "刪删", "別别", "劑剂", "剝剥", "劇剧", "劍剑",
                "勵励", "勁劲", "勞劳", "勢势", "動动", "務务", "勝胜", "勸劝", "區区", "醫医",
                "匯汇", "華华", "協协", "單单", "賣卖", "衛卫", "卻却", "廠厂", "廳厅", "歷历",
                "厲厉", "壓压", "厭厌", "廁厕", "廂厢", "廈厦", "廚厨", "參参", "變变", "敘叙",
                "葉叶", "號号", "嘆叹", "員员", "響响", "啞哑", "嘩哗", "喚唤", "問问", "啟启",
                "噴喷", "嘗尝", "嘯啸", "撫抚", "嚇吓", "團团", "園园", "圍围", "國国", "圖图",
                "圓圆", "聖圣", "場场", "壞坏", "塊块", "堅坚", "壇坛", "墜坠", "墊垫", "牆墙",
                "壯壮", "聲声", "殼壳", "壽寿", "處处", "復复", "夠够", "夢梦", "頭头", "夾夹",
                "奪夺", "奮奋", "獎奖", "奧奥", "妝妆", "婦妇", "媽妈", "嬌娇", "娛娱", "嬰婴",
                "嬸婶", "嫻娴", "贏赢", "孫孙", "學学", "寶宝", "實实", "寵宠", "審审", "憲宪",
                "宮宫", "寬宽", "賓宾", "寢寝", "寧宁", "對对", "尋寻", "導导", "爾尔", "塵尘",
                "盡尽", "層层", "屜屉", "屆届", "屍尸", "屬属", "屢屡", "歲岁", "豈岂", "崗岗",
                "嵐岚", "島岛", "嶺岭", "峽峡", "幣币", "師师", "帳帐", "帶带", "幀帧", "幟帜",
                "幫帮", "幹干", "並并", "廣广", "莊庄", "慶庆", "廟庙", "龐庞", "廢废", "庫库",
                "開开", "異异", "棄弃", "張张", "彌弥", "彎弯", "彈弹", "強强", "歸归", "當当",
                "錄录", "徹彻", "徵征", "憶忆", "態态", "憐怜", "總总", "戀恋", "恆恒", "懇恳",
                "惡恶", "惱恼", "悅悦", "慘惨", "懲惩", "憊惫", "慚惭", "憚惮", "慣惯", "愛爱",
                "懼惧", "應应", "懶懒", "懷怀", "懸悬", "戲戏", "戰战", "戶户", "撲扑", "執执",
                "擴扩", "掃扫", "揚扬", "擾扰", "撫抚", "拋抛", "搶抢", "護护", "報报", "擔担",
                "擬拟", "攏拢", "揀拣", "擁拥", "攔拦", "擰拧", "撥拨", "擇择", "掛挂", "摯挚",
                "攣挛", "挾挟", "撈捞", "損损", "撿捡", "換换", "據据", "採采", "擲掷", "揮挥",
                "搖摇", "攜携", "攝摄", "擺摆", "摺折", "撥拨", "擋挡", "擠挤", "擱搁", "攤摊",
                "攪搅", "攬揽", "敗败", "斂敛", "數数", "敵敌", "斷断", "無无", "舊旧", "時时",
                "曬晒", "晝昼", "暫暂", "暈晕", "暢畅", "曆历", "曉晓", "曠旷", "會会", "機机",
                "殺杀", "雜杂", "權权", "條条", "楊杨", "傑杰", "極极", "構构", "槍枪", "楓枫",
                "櫃柜", "標标", "棧栈", "樣样", "檔档", "橋桥", "檢检", "棟栋", "樓楼", "橫横",
                "櫻樱", "樹树", "欄栏", "歡欢", "歐欧", "殘残", "殼壳", "毀毁", "氣气", "漢汉",
                "湯汤", "沒没", "沖冲", "溝沟", "澤泽", "潔洁", "灑洒", "洩泄", "淺浅", "澆浇",
                "濁浊", "測测", "濟济", "渾浑", "濃浓", "塗涂", "湧涌", "濤涛", "潤润", "漲涨",
                "淨净", "淪沦", "漸渐", "漁渔", "溫温", "滅灭", "滯滞", "滾滚", "滿满", "漬渍",
                "潑泼", "潛潜", "潰溃", "濕湿", "濫滥", "濾滤", "瀉泻", "瀑瀑", "瀨濑", "瀾澜",
                "灘滩", "灣湾", "燈灯", "靈灵", "災灾", "燦灿", "爐炉", "點点", "煉炼", "熾炽",
                "爛烂", "煩烦", "燒烧", "燙烫", "熱热", "煥焕", "營营", "燭烛", "爺爷", "牆墙",
                "牽牵", "犧牺", "狀状", "猶犹", "獨独", "狹狭", "獅狮", "獄狱", "獵猎", "貓猫",
                "獸兽", "獲获", "獻献", "環环", "現现", "覺觉", "瑤瑶", "瑪玛", "電电", "畫画",
                "畢毕", "異异", "疊叠", "療疗", "瘋疯", "癢痒", "癒愈", "癡痴", "發发", "髮发",
                "監监", "蓋盖", "盜盗", "盤盘", "睜睁", "瞞瞒", "瞭了", "矯矫", "礦矿", "碼码",
                "磚砖", "礎础", "碩硕", "確确", "礙碍", "禮礼", "禍祸", "禦御", "種种", "稱称",
                "穀谷", "蘇苏", "積积", "穩稳", "穫获", "窮穷", "竊窃", "竅窍", "窯窑", "窩窝",
                "窺窥", "競竞", "筆笔", "筍笋", "築筑", "篩筛", "籌筹", "簽签", "簡简", "範范",
                "簾帘", "籃篮", "籠笼", "蘿萝", "類类", "糧粮", "糾纠", "紀纪", "約约",
                "紅红", "納纳", "純纯", "紗纱", "紙纸", "級级", "紛纷", "紡纺", "緊紧", "細细",
                "紳绅", "紹绍", "終终", "組组", "結结", "絕绝", "絞绞", "絡络", "給给", "統统",
                "絲丝", "綁绑", "經经", "綜综", "綠绿", "維维", "綱纲", "網网", "綴缀", "線线",
                "緞缎", "締缔", "緣缘", "編编", "緩缓", "緯纬", "練练", "縛缚", "縣县", "縫缝",
                "縮缩", "縱纵", "總总", "績绩", "織织", "繞绕", "繪绘", "繳缴", "繼继",
                "續续", "纏缠", "纖纤", "纜缆", "羅罗", "罰罚", "罷罢", "罵骂", "義义", "聖圣",
                "聯联", "聰聪", "職职", "聽听", "聾聋", "肅肃", "腸肠", "膠胶", "膩腻", "膽胆",
                "臉脸", "臟脏", "腳脚", "腦脑", "脫脱", "腫肿", "脅胁", "腎肾", "脈脉", "臺台",
                "舊旧", "艙舱", "艦舰", "艷艳", "藝艺", "節节", "蘆芦", "蒼苍", "蘇苏", "蘋苹",
                "薦荐", "莊庄", "莖茎", "華华", "萬万", "葉叶", "蔥葱", "蓋盖", "蓮莲", "藍蓝",
                "藥药", "蘊蕴", "蘭兰", "虜虏", "慮虑", "虛虚", "雖虽", "蝦虾", "蝕蚀", "蟻蚁",
                "蠶蚕", "蠟蜡", "蟲虫", "衝冲", "裝装", "裡里", "裏里", "補补", "製制", "複复",
                "褲裤", "襪袜", "襲袭", "襯衬", "見见", "規规", "視视", "覽览", "觀观", "觸触",
                "計计", "訂订", "認认", "討讨", "讓让", "訓训", "議议", "訊讯", "記记", "講讲",
                "許许", "論论", "訟讼", "諷讽", "設设", "訪访", "證证", "評评", "識识", "詐诈",
                "訴诉", "診诊", "詞词", "譯译", "試试", "詩诗", "誠诚", "話话", "誕诞", "詢询",
                "該该", "詳详", "誇夸", "誌志", "誘诱", "語语", "誤误", "說说", "誰谁", "課课",
                "調调", "談谈", "請请", "諒谅", "諧谐", "諮咨", "諸诸", "諾诺", "謀谋", "謂谓",
                "謊谎", "謎谜", "謙谦", "謝谢", "謹谨", "譜谱", "護护", "譽誉", "讀读",
                "讚赞", "豎竖", "豬猪", "貝贝", "貞贞", "負负", "財财", "貢贡", "貧贫", "貨货",
                "販贩", "貪贪", "貫贯", "責责", "貴贵", "買买", "貸贷", "費费", "貼贴", "賀贺",
                "貿贸", "賃赁", "資资", "賊贼", "賓宾", "賜赐", "賞赏", "賠赔", "賢贤", "賣卖",
                "賤贱", "賦赋", "質质", "賬账", "賭赌", "賴赖", "賺赚", "購购", "賽赛", "贈赠",
                "趙赵", "趕赶", "趨趋", "跡迹", "踐践", "躍跃", "軀躯", "車车", "軌轨", "軟软",
                "轉转", "輪轮", "轟轰", "輕轻", "載载", "轎轿", "較较", "輔辅", "輛辆", "輩辈",
                "輝辉", "輯辑", "輸输", "轄辖", "辭辞", "辦办", "辨辨", "辯辩", "邊边", "達达",
                "遷迁", "過过", "邁迈", "運运", "還还", "這这", "進进", "遠远", "違违", "連连",
                "遲迟", "適适", "選选", "遜逊", "遞递", "週周", "遙遥", "遺遗", "邏逻",
                "郵邮", "鄰邻", "鄭郑", "醜丑", "醬酱", "釀酿", "釋释", "針针", "釣钓", "鈔钞",
                "鈕钮", "鈴铃", "鐵铁", "鉛铅", "鉤钩", "銀银", "銅铜", "鋁铝", "銘铭", "鎖锁",
                "銳锐", "銷销", "鋒锋", "鋪铺", "鏈链", "鍋锅", "鍵键", "鍾钟", "鍛锻", "鍍镀",
                "鎮镇", "鏡镜", "鐘钟", "鑑鉴", "鑄铸", "鑽钻", "長长", "門门", "閃闪", "閉闭",
                "問问", "闖闯", "閒闲", "間间", "悶闷", "鬧闹", "閨闺", "閣阁", "閥阀", "閱阅",
                "闊阔", "關关", "闢辟", "隊队", "階阶", "陽阳", "陰阴", "陳陈", "陸陆",
                "際际", "隨随", "險险", "隱隐", "隻只", "雖虽", "雙双", "雜杂", "雞鸡",
                "離离", "難难", "霧雾", "靈灵", "靜静", "韓韩", "韻韵", "頁页", "頂顶", "項项",
                "順顺", "須须", "頌颂", "預预", "頑顽", "頒颁", "頓顿", "頗颇", "領领", "頸颈",
                "頻频", "顆颗", "題题", "額额", "顏颜", "願愿", "顛颠", "類类", "顧顾", "顫颤",
                "顯显", "風风", "飄飘", "飛飞", "飢饥", "飯饭", "飲饮", "飽饱", "飾饰", "餃饺",
                "餅饼", "養养", "餘余", "餓饿", "館馆", "餡馅", "馬马", "馳驰", "駐驻",
                "駕驾", "駛驶", "駿骏", "騎骑", "騙骗", "騷骚", "驅驱", "驟骤", "驗验", "驚惊",
                "驟骤", "鬆松", "鬍胡", "鬚须", "鬥斗", "鬱郁", "魚鱼", "魯鲁", "鮮鲜", "鯨鲸",
                "鳥鸟", "鳴鸣", "鴨鸭", "鴻鸿", "鵝鹅", "鷹鹰", "鹽盐", "麥麦", "麵面", "黃黄",
                "點点", "黨党", "齊齐", "齒齿", "齡龄", "龍龙", "龜龟"
        };
        Map<Character, Character> map = new HashMap<>(pairs.length * 2);
        for (String p : pairs) {
            if (p.length() == 2) {
                char tc = p.charAt(0);
                char sc = p.charAt(1);
                if (tc != sc && !map.containsKey(tc)) {
                    map.put(tc, sc);
                }
            }
        }
        return map;
    }

    private static void ensureCacheLoaded(Context ctx) {
        if (ctx == null || CACHE_LOADED.get()) return;
        synchronized (DISK_LOCK) {
            if (CACHE_LOADED.get()) return;
            try {
                File f = new File(ctx.getFilesDir(), CACHE_FILE);
                if (f.exists()) {
                    String json = readFileText(f);
                    JSONObject root = new JSONObject(json);
                    Iterator<String> keys = root.keys();
                    while (keys.hasNext()) {
                        String k = keys.next();
                        String v = root.optString(k, "");
                        if (!v.isEmpty()) CACHE.put(k, v);
                    }
                }
            } catch (Exception ignored) {
            } finally {
                CACHE_LOADED.set(true);
            }
        }
    }

    private static void persistCache(Context ctx) {
        if (ctx == null) return;
        synchronized (DISK_LOCK) {
            try {
                JSONObject root = new JSONObject();
                int count = 0;
                for (Map.Entry<String, String> e : CACHE.entrySet()) {
                    root.put(e.getKey(), e.getValue());
                    if (++count >= MAX_CACHE_ENTRIES) break;
                }
                File f = new File(ctx.getFilesDir(), CACHE_FILE);
                try (FileOutputStream fos = new FileOutputStream(f)) {
                    fos.write(root.toString().getBytes(StandardCharsets.UTF_8));
                }
            } catch (Exception ignored) {
            }
        }
    }

    public static String toSimplifiedChinese(String text) {
        if (text == null || text.isEmpty()) return "";
        String out = text;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            try {
                if (!icuInitTried) {
                    icuInitTried = true;
                    icuT2S = Transliterator.getInstance("Traditional-Simplified");
                }
                if (icuT2S instanceof Transliterator) {
                    out = ((Transliterator) icuT2S).transliterate(out);
                }
            } catch (Throwable ignored) {
            }
        }
        StringBuilder sb = new StringBuilder(out.length());
        for (int i = 0; i < out.length(); i++) {
            char c = out.charAt(i);
            Character mapped = TRAD_TO_SIMP.get(c);
            sb.append(mapped != null ? mapped : c);
        }
        return sb.toString();
    }

    public static boolean containsJapanese(String text) {
        if (text == null || text.isEmpty()) return false;
        for (int i = 0; i < text.length(); i++) {
            char c = text.charAt(i);
            // Hiragana (3040-309F), Katakana (30A0-30FF), Halfwidth Katakana (FF66-FF9F)
            if ((c >= '\u3040' && c <= '\u309F')
                    || (c >= '\u30A0' && c <= '\u30FF')
                    || (c >= '\uFF66' && c <= '\uFF9F')) {
                return true;
            }
        }
        return false;
    }

    public static void localizeBatch(
            Context ctx,
            List<Models.VideoItem> items,
            ProgressCallback progressCb
    ) {
        if (items == null || items.isEmpty()) return;
        ensureCacheLoaded(ctx);

        final int total = items.size();
        final AtomicInteger done = new AtomicInteger(0);
        final AtomicBoolean dirty = new AtomicBoolean(false);
        final CountDownLatch latch = new CountDownLatch(total);
        ExecutorService pool = Executors.newFixedThreadPool(4);

        for (final Models.VideoItem item : items) {
            pool.execute(() -> {
                try {
                    if (item != null) {
                        localizeSingleItem(item, dirty);
                    }
                } finally {
                    int d = done.incrementAndGet();
                    if (progressCb != null) {
                        progressCb.onProgress(d, total, item != null ? item.code : "");
                    }
                    latch.countDown();
                }
            });
        }

        try {
            latch.await(90, TimeUnit.SECONDS);
        } catch (InterruptedException ignored) {
        } finally {
            pool.shutdownNow();
        }

        if (dirty.get()) {
            persistCache(ctx);
        }
    }

    private static void localizeSingleItem(Models.VideoItem item, AtomicBoolean cacheDirty) {
        String bestTitle = pickBestTitleSource(item);
        if (!bestTitle.isEmpty()) {
            item.translatedTitle = localizeText(bestTitle, cacheDirty);
        }

        String bestSummary = pickBestSummarySource(item, bestTitle);
        if (!bestSummary.isEmpty()) {
            String locSum = localizeText(bestSummary, cacheDirty);
            if (!locSum.equals(item.translatedTitle)) {
                item.translatedSummary = locSum;
            }
        }
    }

    private static String pickBestTitleSource(Models.VideoItem item) {
        String jt = item.jableTitle != null ? item.jableTitle.trim() : "";
        String dt = item.title != null ? item.title.trim() : "";
        if (!jt.isEmpty()) {
            boolean jtTruncated = jt.endsWith("...") || jt.endsWith("…");
            if (dt.isEmpty() || (!jtTruncated && jt.length() >= 6)) {
                return jt;
            }
            // If Jable title has no Japanese kana (pure Chinese title) and is reasonably complete, prefer it
            if (!containsJapanese(jt) && jt.length() >= 10) {
                return jt;
            }
        }
        return !dt.isEmpty() ? dt : jt;
    }

    private static String pickBestSummarySource(Models.VideoItem item, String chosenTitle) {
        String js = item.jableSnippet != null ? item.jableSnippet.trim() : "";
        String ds = item.summary != null ? item.summary.trim() : "";

        String combined;
        if (!js.isEmpty() && !ds.isEmpty() && !js.equals(ds) && !js.contains(ds)) {
            combined = js + " · " + ds;
        } else if (!js.isEmpty()) {
            combined = js;
        } else {
            combined = ds;
        }
        combined = combined.trim();
        if (combined.isEmpty()) return "";
        if (chosenTitle != null && !chosenTitle.isEmpty() && combined.equals(chosenTitle.trim())) {
            return "";
        }
        return combined;
    }

    private static String localizeText(String raw, AtomicBoolean cacheDirty) {
        if (raw == null) return "";
        String norm = raw.replaceAll("\\s+", " ").trim();
        if (norm.isEmpty()) return "";

        String key = sha256Short(norm);
        String cached = CACHE.get(key);
        if (cached != null && !cached.isEmpty()) {
            return cached;
        }

        if (!containsJapanese(norm)) {
            String simp = toSimplifiedChinese(norm);
            CACHE.put(key, simp);
            cacheDirty.set(true);
            return simp;
        }

        String translated = translateJaToZhCn(norm);
        if (translated != null && !translated.trim().isEmpty()) {
            String simp = toSimplifiedChinese(translated.trim());
            CACHE.put(key, simp);
            cacheDirty.set(true);
            return simp;
        }

        // Network failed: return best-effort Simplified conversion without caching untranslated Japanese
        return toSimplifiedChinese(norm);
    }

    private static String translateJaToZhCn(String text) {
        String clipped = text.length() > 450 ? text.substring(0, 450) : text;
        String encoded = urlEncode(clipped);

        // Provider 1: Google clients5 (dict-chrome-ex)
        try {
            String body = httpGet("https://clients5.google.com/translate_a/t?client=dict-chrome-ex&sl=auto&tl=zh-CN&q=" + encoded);
            String parsed = parseGoogleClients5(body);
            if (!parsed.isEmpty()) return parsed;
        } catch (Exception ignored) {
        }

        // Provider 2: Google gtx translate_a/single
        try {
            String body = httpGet("https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=zh-CN&dt=t&q=" + encoded);
            String parsed = parseGoogleSingle(body);
            if (!parsed.isEmpty()) return parsed;
        } catch (Exception ignored) {
        }

        // Provider 3: MyMemory free translation API
        try {
            String body = httpGet("https://api.mymemory.translated.net/get?q=" + encoded + "&langpair=ja|zh-CN");
            String parsed = parseMyMemory(body);
            if (!parsed.isEmpty()) return parsed;
        } catch (Exception ignored) {
        }

        return null;
    }

    private static String parseGoogleClients5(String body) {
        if (body == null || body.isEmpty()) return "";
        try {
            JSONArray arr = new JSONArray(body);
            if (arr.length() == 0) return "";
            Object first = arr.get(0);
            if (first instanceof JSONArray) {
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < arr.length(); i++) {
                    JSONArray sub = arr.optJSONArray(i);
                    if (sub != null && sub.length() > 0) {
                        sb.append(sub.optString(0, ""));
                    }
                }
                return sb.toString().trim();
            } else if (first instanceof String) {
                return ((String) first).trim();
            }
        } catch (Exception ignored) {
        }
        return "";
    }

    private static String parseGoogleSingle(String body) {
        if (body == null || body.isEmpty()) return "";
        try {
            JSONArray outer = new JSONArray(body);
            JSONArray sentences = outer.optJSONArray(0);
            if (sentences == null) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < sentences.length(); i++) {
                JSONArray seg = sentences.optJSONArray(i);
                if (seg != null && seg.length() > 0) {
                    sb.append(seg.optString(0, ""));
                }
            }
            return sb.toString().trim();
        } catch (Exception ignored) {
        }
        return "";
    }

    private static String parseMyMemory(String body) {
        if (body == null || body.isEmpty()) return "";
        try {
            JSONObject root = new JSONObject(body);
            if (root.optBoolean("quotaFinished", false)) return "";
            JSONObject data = root.optJSONObject("responseData");
            if (data == null) return "";
            String txt = data.optString("translatedText", "").trim();
            if (txt.isEmpty() || txt.toUpperCase().startsWith("MYMEMORY WARNING")) return "";
            return txt;
        } catch (Exception ignored) {
        }
        return "";
    }

    private static String httpGet(String url) throws Exception {
        Request req = new Request.Builder()
                .url(url)
                .header("User-Agent", UA)
                .header("Accept", "application/json,text/plain,*/*")
                .build();
        try (Response resp = HTTP.newCall(req).execute()) {
            if (!resp.isSuccessful() || resp.body() == null) {
                throw new Exception("HTTP " + resp.code());
            }
            return resp.body().string();
        }
    }

    private static String urlEncode(String s) {
        try {
            return URLEncoder.encode(s, StandardCharsets.UTF_8.name());
        } catch (Exception e) {
            return s;
        }
    }

    private static String sha256Short(String text) {
        try {
            MessageDigest md = MessageDigest.getInstance("SHA-256");
            byte[] dig = md.digest(text.getBytes(StandardCharsets.UTF_8));
            StringBuilder sb = new StringBuilder(32);
            for (int i = 0; i < 16 && i < dig.length; i++) {
                sb.append(String.format("%02x", dig[i] & 0xff));
            }
            return sb.toString();
        } catch (Exception e) {
            return Integer.toHexString(text.hashCode()) + "_" + text.length();
        }
    }

    private static String readFileText(File f) throws Exception {
        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        try (FileInputStream fis = new FileInputStream(f)) {
            byte[] buf = new byte[4096];
            int n;
            while ((n = fis.read(buf)) != -1) baos.write(buf, 0, n);
        }
        return new String(baos.toByteArray(), StandardCharsets.UTF_8);
    }
}
