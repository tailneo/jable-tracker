package com.aiforone.jabletracker;

import org.json.JSONArray;
import org.json.JSONObject;

import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashSet;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.TimeUnit;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;

public class ActressSuggester {

    public static class Suggestion {
        public final String cnName;
        public final String jpName;
        public final String note;
        public final boolean isOnline;

        public Suggestion(String cnName, String jpName, String note, boolean isOnline) {
            this.cnName = cnName;
            this.jpName = jpName;
            this.note = note != null ? note : "";
            this.isOnline = isOnline;
        }
    }

    private static final OkHttpClient HTTP = new OkHttpClient.Builder()
            .dns(IPv4FirstDns.INSTANCE)
            .connectTimeout(5, TimeUnit.SECONDS)
            .readTimeout(6, TimeUnit.SECONDS)
            .followRedirects(true)
            .build();

    private static final String UA = "Mozilla/5.0 (Linux; Android 14; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36";
    private static final Pattern DMM_SUBLINK_RE = Pattern.compile(
            "<p\\s+class=\"sublink\"[^>]*>\\s*<a[^>]*>([^<]+)</a>",
            Pattern.CASE_INSENSITIVE
    );

    // Format: { "中文全名", "日文全名", "繁体/曾用名/别名/拼音首字母" }
    private static final String[][] LOCAL_DB = new String[][]{
            // === 用户默认 Top 20 及高频关注 ===
            {"竹内有纪", "竹内有紀", "竹內有紀|竹内有纪|znyj|takeuchi yuki"},
            {"濑户环奈", "瀬戸環奈", "瀨戶環奈|濑户环奈|shhn|seto kanna"},
            {"枫可怜", "楓カレン", "楓可憐|枫可怜|田中柠檬|田中レモン|fkl|kaede karen"},
            {"彩月七绪", "彩月七緒", "彩月七緒|彩月七绪|cyqx|satsuki nao"},
            {"小泽菜穗", "小沢菜穂", "小澤菜穗|小澤菜穂|小泽菜穗|xzch|ozawa naho"},
            {"三叶千春", "三葉ちはる", "三葉千春|三叶千春|syqc|mitsuha chiharu"},
            {"翼舞", "つばさ舞", "翼舞|翼蓝|yw|tsubasa mai"},
            {"八木奈奈", "八木奈々", "八木奈奈|bmnn|yagi nana"},
            {"美园和花", "美園和花", "美園和花|美园和花|myhh|misono waka"},
            {"五日市芽依", "五日市芽依", "五日市芽依|wrcyy|itsukaichi mei"},
            {"三澄宁宁", "三澄寧々", "三澄寧寧|三澄宁宁|scnn|misumi nene"},
            {"葵百合香", "葵百合香", "葵百合香|kbhx|aoi yurika"},
            {"三好佑香", "三好佑香", "三好佑香|shyx|miyoshi yuka"},
            {"凤美优", "鳳みゆ", "鳳美優|凤美优|fmy|otori miyu"},
            {"新有菜", "新ありな", "桥本有菜|橋本有菜|橋本ありな|新有菜|xyc|qbyc|arata arina|hashimoto arina"},
            {"桥本有菜", "橋本ありな", "橋本有菜|新有菜|新ありな|qbyc|hashimoto arina"},
            {"青空光", "青空ひかり", "青空光|qkg|aozora hikari"},
            {"白峰美羽", "白峰ミウ", "白峰美羽|bfmy|shiromine miu"},
            {"七濑爱丽丝", "七瀬アリス", "七瀨愛麗絲|七濑爱丽丝|qlals|nanase alice"},
            {"橘玛丽", "橘メアリー", "橘瑪麗|橘玛丽|jml|tachibana mary"},
            {"美乃雀", "美乃すずめ", "美乃雀|mnq|mino suzume"},

            // === 超人气现役 / 顶流 ===
            {"凪光", "凪ひかる", "有栖花绯|有栖花緋|有栖花あか|汐世|zg|nagi hikaru|shiose"},
            {"樱空桃", "桜空もも", "櫻空桃|樱空桃|ykt|sakura momo"},
            {"河北彩伽", "河北彩伽", "河北彩花|hbcj|hbch|kawakita saika"},
            {"河北彩花", "河北彩花", "河北彩伽|hbch|kawakita saika"},
            {"三上悠亚", "三上悠亜", "三上悠亞|三上悠亚|msyy|mikami yua"},
            {"石川澪", "石川澪", "石川澪|scl|ishikawa mio"},
            {"桃乃木香奈", "桃乃木かな", "桃乃木香奈|tnmxn|momonogi kana"},
            {"伊藤舞雪", "伊藤舞雪", "伊藤舞雪|ytwx|ito mayuki"},
            {"明里䌷", "明里つむぎ", "明里紬|明里䌷|mlc|akari tsumugi"},
            {"相泽南", "相沢みなみ", "相澤南|相泽南|xzn|aizawa minami"},
            {"深田咏美", "深田えいみ", "深田詠美|深田咏美|stym|fukada eimi"},
            {"枫富爱", "楓ふうあ", "楓富愛|枫富爱|ffa|kaede fua"},
            {"山手梨爱", "山手梨愛", "山手梨愛|山手梨爱|ssla|yamate ria"},
            {"小宵虎南", "小宵こなん", "小宵虎南|xyhn|koyoi konan"},
            {"七森莉莉", "七ツ森りり", "七森莉莉|七ツ森莉莉|qsll|nanatsumori riri"},
            {"凉森玲梦", "涼森れむ", "涼森玲夢|凉森玲梦|lslm|suzumori remu"},
            {"八挂海", "八掛うみ", "八掛海|八挂海|bgh|yatsugake umi"},
            {"野野浦暖", "野々浦暖", "野野浦暖|yypn|nonoura non"},
            {"铃村爱里", "鈴村あいり", "鈴村愛里|铃村爱里|lcal|suzumura airi"},
            {"葵司", "葵つかさ", "葵司|ks|aoi tsukasa"},
            {"梦乃爱华", "夢乃あいか", "夢乃愛華|梦乃爱华|mnah|yumeno aika"},
            {"鹫尾芽衣", "鷲尾めい", "鷲尾芽衣|笕纯|筧ジュン|jwyy|washio mei"},
            {"奥田咲", "奥田咲", "奧田咲|奥田咲|adx|okuda saki"},
            {"小岛南", "小島みなみ", "小島南|小岛南|xdn|kojima minami"},
            {"架乃由罗", "架乃ゆら", "架乃由羅|架乃由罗|jnyl|kano yura"},
            {"七泽美亚", "七沢みあ", "七澤美亞|七泽美亚|qzmy|nanasawa mia"},
            {"未步奈奈", "未歩なな", "未步奈奈|wbnn|miho nana"},
            {"宫下玲奈", "宮下玲奈", "宮下玲奈|宫下玲奈|gxln|miyashita rena"},
            {"石原希望", "石原希望", "石原希望|syxw|ishihara nozomi"},
            {"葵伊吹", "葵いぶき", "葵伊吹|kyc|aoi ibuki"},
            {"小野六花", "小野六花", "小野六花|xylh|ono rikka"},
            {"松本一香", "松本いちか", "松本一香|sbyx|matsumoto ichika"},
            {"白桃华", "白桃はな", "白桃華|白桃花|白桃华|bth|shirato hana"},
            {"仓本堇", "倉本すみれ", "倉本菫|仓本堇|cbj|kuramoto sumire"},
            {"沙月芽衣", "沙月芽衣", "沙月芽衣|syyy|satsuki mei"},
            {"木下日葵", "木下ひまり", "木下日葵|mxrk|kinoshita himari"},
            {"森日向子", "森日向子", "森日向子|srxz|mori hinako"},
            {"弥生美月", "弥生みづき", "彌生美月|弥生美月|ysmy|yayoi mizuki"},
            {"乙爱丽丝", "乙アリス", "乙愛麗絲|乙爱丽丝|yals|otsu alice"},
            {"田中宁宁", "田中ねね", "田中寧寧|田中宁宁|tznn|tanaka nene"},
            {"吉根柚莉爱", "吉根ゆりあ", "吉根柚莉愛|吉根柚莉爱|jgyla|yoshine yuria"},
            {"水卜樱", "水卜さくら", "水卜櫻|水卜樱|sby|miura sakura"},
            {"安斋拉拉", "安齋らら", "安齋拉拉|宇都宫紫苑|宇都宮しをん|RION|azll|anzai rara"},
            {"神木丽", "神木麗", "神木麗|神木丽|sml|kamiki rei"},
            {"恋渕桃奈", "恋渕ももな", "戀渕桃奈|恋渕桃奈|lytn|koibuchi momona"},
            {"本庄铃", "本庄鈴", "本庄鈴|本庄铃|bzl|honjo suzu"},
            {"小仓由菜", "小倉由菜", "小倉由菜|小仓由菜|xcyc|ogura yuna"},
            {"夏目响", "夏目響", "夏目響|夏目响|xmx|natsume hibiki"},
            {"唯井真寻", "唯井まひろ", "唯井真尋|唯井真寻|wjzx|tadai mahiro"},
            {"纱仓真菜", "紗倉まな", "紗倉真菜|纱仓真菜|sczc|sakura mana"},
            {"天海翼", "天海つばさ", "天海翼|thy|amami tsubasa"},
            {"希岛爱理", "希島あいり", "希島愛理|希岛爱理|xdal|kijima airi"},
            {"山岸绮花", "山岸あや花", "山岸逢花|山岸綺花|sgqh|sgfh|yamagishi ayaka"},
            {"山岸逢花", "山岸逢花", "山岸绮花|山岸あや花|sgfh|yamagishi aika"},
            {"天使萌", "天使もえ", "天使萌|tsm|amatsuka moe"},
            {"羽咲美晴", "羽咲みはる", "羽咲美晴|羽咲みはる|yxmq|usa miharu"},
            {"神宫寺奈绪", "神宮寺ナオ", "神宮寺奈緒|神宫寺奈绪|sgsnx|jinguji nao"},
            {"波多野结衣", "波多野結衣", "波多野結衣|波多野结衣|bdyjy|hatano yui"},
            {"大槻响", "大槻ひびき", "大槻響|大槻响|dgx|otsuki hibiki"},
            {"森泽佳奈", "森沢かな", "森澤佳奈|森泽佳奈|szjn|morisawa kana"},
            {"美谷朱音", "美谷朱音", "美谷朱里|mgzy|mgzl|mitani akane"},
            {"篠田优", "篠田ゆう", "篠田優|篠田优|xty|shinoda yu"},
            {"北野未奈", "北野未奈", "北野未奈|bywn|kitano mina"},
            {"藤森里穗", "藤森里穂", "藤森里穗|fsls|fujimori riho"},
            {"本乡爱", "本郷愛", "本鄉愛|二阶堂梦|二階堂夢|bxa|ejtm|hongo ai"},
            {"坂道美琉", "miru", "坂道美琉|坂道みる|miru|bdml"},
            {"河合明日菜", "河合あすな", "河合明日菜|hhmrc|kawai asuna"},
            {"星宫一花", "星宮一花", "星宮一花|星宫一花|xgyh|hoshimiya ichika"},
            {"高桥圣子", "高橋しょう子", "高橋聖子|高桥圣子|gqsz|takahashi shoko"},

            // === 新生代 / 2024–2026 热门新人 ===
            {"田野忧", "田野憂", "田野憂|田野忧|tyy|tano yu"},
            {"金松季步", "金松季歩", "金松季步|jsjb|kanematsu kiho"},
            {"村上悠华", "村上悠華", "村上悠華|村上悠华|csyh|murakami yuka"},
            {"塔乃花铃", "塔乃花鈴", "塔乃花鈴|塔乃花铃|tnhl|tono karin"},
            {"三田真铃", "三田真鈴", "三田真鈴|三田真铃|stzl|mita marin"},
            {"逢泽美优", "逢沢みゆ", "逢澤美優|逢泽美优|fzmy|aizawa miyu"},
            {"榊原萌", "榊原萌", "榊原萌|sym|sakakibara moe"},
            {"小日向美优", "小日向みゆう", "小日向美優|清原美优|清原みゆう|xrxmy|kohinata miyu"},
            {"浅野心", "浅野こころ", "淺野心|浅野心|qyx|asano kokoro"},
            {"儿玉七海", "兒玉七海", "兒玉七海|儿玉七海|eyqh|kodama nanami"},
            {"五条恋", "五条恋", "五條戀|五条恋|wtl|gojo ren"},
            {"百田光希", "百田光稀", "百田光稀|百田光希|btgx|momota mitsuki"},
            {"仓木华", "倉木華", "倉木華|仓木华|cmh|kuraki hana"},
            {"白上咲花", "白上咲花", "白上咲花|bsxh|shirakami emika"},
            {"早坂雏", "早坂ひめ", "早坂雛|早坂雏|zbc|hayasaka hime"},
            {"善场麻美", "善場まみ", "善場麻美|善场麻美|scmm|zenba mami"},
            {"黑岛玲衣", "黒島玲衣", "黑島玲衣|黑岛玲衣|hdly|kuroshima rei"},
            {"新名爱明", "新名あみん", "新名愛明|新名爱明|xmam|niina amin"},
            {"长浜蜜璃", "長浜みつり", "長濱蜜璃|长浜蜜璃|cbml|nagahama mitsuri"},
            {"小凑四叶", "小湊よつ葉", "小湊四葉|小凑四叶|xcsy|kominato yotsuha"},
            {"星乃莉子", "星乃莉子", "星乃莉子|xnlz|hoshino riko"},
            {"矢埜爱茉", "矢埜愛茉", "矢埜愛茉|矢埜爱茉|syam|yano ema"},
            {"北冈果林", "北岡果林", "北岡果林|北冈果林|bggl|kitaoka karin"},
            {"川越仁子", "川越にこ", "川越仁子|川越妮可|cyrz|kawagoe niko"},
            {"樱乃莉乃", "桜乃りの", "櫻乃莉乃|樱乃莉乃|ynln|sakurano rino"},
            {"松井日奈子", "松井日奈子", "松井日奈子|sjrn|matsui hinako"},
            {"胡桃樱", "胡桃さくら", "胡桃櫻|胡桃樱|hty|kurumi sakura"},
            {"末广纯", "末広純", "末廣純|末广纯|mgc|suehiro jun"},
            {"前田美波", "前田美波", "前田美波|qtmb|maeda minami"},
            {"都月琉衣纱", "都月るいさ", "都月琉衣紗|都月琉衣纱|dylys|miyatsuki ruisa"},
            {"小坂七香", "小坂七香", "小坂七香|xbqx|kosaka nanaka"},
            {"仁藤纱耶香", "仁藤さや香", "仁藤紗耶香|仁藤纱耶香|rtsyx|nito sayaka"},
            {"广濑百合", "広瀬ゆり", "廣瀨百合|广濑百合|glbh|hirose yuri"},
            {"月云夜", "月雲よる", "月雲夜|月云夜|yyy|tsukikumo yoru"},
            {"小野坂唯香", "小野坂ゆいか", "小野坂唯香|xybwx|onosaka yuika"},
            {"九野雏乃", "九野ひなの", "九野雛乃|九野雏乃|jycn|kuno hinano"},
            {"逢月日葵", "逢月ひまり", "逢月日葵|fyrk|aizuki himari"},
            {"白石桃", "白石もも", "白石桃|bst|shiraishi momo"},
            {"十束琉羽", "十束るう", "十束琉羽|ssly|totsuka ruu"},
            {"真白风羽", "真白ふわり", "真白風羽|真白风羽|zbfy|mashiro fuwari"},
            {"早濑堇", "早瀬すみれ", "早瀨菫|早濑堇|zlj|hayase sumire"},
            {"海老咲蓝", "海老咲あお", "海老咲藍|海老咲蓝|hlxl|ebisaki ao"},
            {"福田由爱", "福田ゆあ", "福田由愛|福田由爱|ftya|fukuda yua"},
            {"一宫琉衣", "一宮るい", "一宮琉衣|一宫琉衣|ygly|ichimiya rui"},
            {"紫堂留衣", "紫堂るい", "紫堂留衣|zdly|shido rui"},
            {"纯白彩永", "純白彩永", "純白彩永|纯白彩永|cbcy|mashiro sae"},
            {"桃木结爱", "桃木結愛", "桃木結愛|桃木结爱|tmja|momoki yua"},
            {"役野满里奈", "役野満里奈", "役野滿里奈|役野满里奈|yymln|yakuno marina"},
            {"美晴野乃", "美晴のん", "美晴野乃|mqyn|miharu non"},
            {"南泽海香", "南沢海香", "南澤海香|南泽海香|nzhx|minamisawa umika"},
            {"中森心心奈", "中森ななみ", "中森心心奈|zsxxn|nakamori nanami"},
            {"水乃渚月", "水乃なのは", "水乃渚月|snzy|mizuno nanoha"},
            {"释爱丽丝", "釋アリス", "釋愛麗絲|释爱丽丝|sals|shaku alice"},
            {"流川夕", "流川夕", "流川夕|lcx|rukawa yu"},
            {"蜜美杏", "蜜美杏", "蜜美杏|mmx|mitsumi an"},
            {"绘丽奈", "絵麗奈", "繪麗奈|素海霖|絵麗奈|eln|erena"},

            // === 熟女 / 人妻 / 实力派 ===
            {"水户香奈", "水戸かな", "水戶香奈|水户香奈|shxn|mito kana"},
            {"一乃葵", "一乃あおい", "一乃葵|ynk|ichino aoi"},
            {"白石茉莉奈", "白石茉莉奈", "白石茉莉奈|bsmln|shiraishi marina"},
            {"风间由美", "風間ゆみ", "風間由美|风间由美|fjym|kazama yumi"},
            {"友田真希", "友田真希", "友田真希|ytzx|tomoda maki"},
            {"爱弓凉", "愛弓りょう", "愛弓涼|爱弓凉|agl|ayumi ryo"},
            {"木下凛凛子", "木下凛々子", "木下凜凜子|木下凛凛子|mxllz|kinoshita ririko"},
            {"多田有花", "多田有花", "多田有花|dtyh|tada yuka"},
            {"武藤彩香", "武藤あやか", "武藤彩香|wtcx|muto ayaka"},
            {"松下纱荣子", "松下紗栄子", "松下紗榮子|松下纱荣子|sxsrz|matsushita saeko"},
            {"黑川堇", "黒川すみれ", "黑川菫|黑川堇|hcj|kurokawa sumire"},
            {"大岛优香", "大島優香", "大島優香|大岛优香|ddyx|oshima yuka"},
            {"藤环奈", "藤かんな", "藤環奈|藤环奈|fhn|fuji kanna"},
            {"叶山小百合", "葉山さゆり", "葉山小百合|叶山小百合|ysxbh|hayama sayuri"},
            {"北条麻妃", "北条麻妃", "北條麻妃|北条麻妃|btmf|hojo maki"},
            {"小早川怜子", "小早川怜子", "小早川怜子|xzclz|kobayakawa reiko"},
            {"佐佐木明希", "佐々木あき", "佐佐木明希|zzmmx|sasaki aki"},
            {"川上优", "川上ゆう", "川上優|川上优|csy|kawakami yu"},
            {"翔田千里", "翔田千里", "翔田千里|xtql|shoda chisato"},
            {"JULIA", "JULIA", "京香JULIA|julia|朱莉娅"},
            {"凛音桃花", "凛音とうか", "凜音桃花|凛音桃花|lyth|rinne toka"},
            {"水川堇", "水川スミレ", "水川菫|水川堇|scj|mizukawa sumire"},
            {"水川润", "水川潤", "水川潤|水川润|scr|mizukawa jun"},
            {"东凛", "東凛", "東凜|东凛|dl|azuma rin"},
            {"美咲佳奈", "美咲かんな", "美咲佳奈|mxjn|misaki kanna"},
            {"长濑麻美", "長瀬麻美", "長瀨麻美|长濑麻美|clmm|nagase mami"},

            // === 经典与人气企划 ===
            {"天马唯", "天馬ゆい", "天馬唯|天马唯|tmw|tenma yui"},
            {"东条夏", "東條なつ", "東條夏|东条夏|djx|tojo natsu"},
            {"枢木葵", "枢木あおい", "樞木葵|枢木葵|smk|kururugi aoi"},
            {"永濑唯", "永瀬ゆい", "永瀨唯|永濑唯|ylw|nagase yui"},
            {"根尾朱里", "根尾あかり", "根尾朱里|gwzl|neo akari"},
            {"工藤拉拉", "工藤ララ", "工藤拉拉|gtll|kudo rara"},
            {"冬爱琴音", "冬愛ことね", "冬愛琴音|冬爱琴音|daqy|toai kotone"},
            {"花音丽", "花音うらら", "花音麗|花音丽|hyl|kanon urara"},
            {"柏木小夏", "柏木こなつ", "柏木小夏|bmxx|kashiwagi konatsu"},
            {"花狩舞", "花狩まい", "花狩舞|hsw|hanakari mai"},
            {"小花暖", "小花のん", "小花暖|xhn|obana non"},
            {"蓝芽水月", "藍芽みずき", "藍芽水月|蓝芽水月|lmsy|aime mizuki"},
            {"月乃露娜", "月乃ルナ", "月乃露娜|ynln|tsukino luna"},
            {"月野江翠", "月野江すい", "月野江翠|yyjc|tsukinoe sui"},
            {"百永纱里奈", "百永さりな", "百永紗里奈|百永纱里奈|bysln|momonaga sarina"},
            {"南条彩", "南條彩", "南條彩|南条彩|ntc|nanjo aya"},
            {"黑木玲奈", "黒木れいな", "黑木玲奈|hmln|kuroki reina"},
            {"樱萌子", "桜もこ", "櫻萌子|樱萌子|ymz|sakura moko"},
            {"小仓七海", "小倉七海", "小倉七海|小仓七海|xcqh|ogura nanami"},
            {"安位薰", "安位薫", "安位薫|安位薰|awx|yasui kaoru"},
            {"新村晶", "新村あかり", "新村晶|xcj|niimura akari"},
            {"通野未帆", "通野未帆", "通野未帆|tywf|tono miho"},
            {"莲实克蕾儿", "蓮実クレア", "蓮實克蕾兒|莲实克蕾儿|lskle|hasumi kurea"},
            {"水野朝阳", "水野朝陽", "水野朝陽|水野朝阳|sycy|mizuno asahi"},
            {"佐山爱", "佐山愛", "佐山愛|佐山爱|zsa|sayama ai"},
            {"君岛美绪", "君島みお", "君島美緒|君岛美绪|jdmx|kimijima mio"},
            {"初川南", "初川みなみ", "初川南|ccn|hatsukawa minami"},
            {"园田美樱", "園田みおん", "園田美櫻|园田美樱|ytmy|sonoda mion"},
            {"松本菜奈实", "松本菜奈実", "松本菜奈實|松本菜奈实|sbccs|matsumoto nanami"},
            {"稻场流花", "稲場るか", "稻場流花|稻场流花|dclh|inaba ruka"},
            {"夕美紫苑", "夕美しおん", "夕美紫苑|xmzy|yumi shion"},
            {"春菜华", "春菜はな", "春菜華|春菜华|cch|haruna hana"},
            {"Hitomi", "Hitomi", "田中瞳|hitomi|tzt"},
            {"宝田萌奈美", "宝田もなみ", "寶田萌奈美|宝田萌奈美|btmnm|takarada monami"},
            {"水原美园", "水原みその", "水原美園|水原美园|symy|mizuhara misono"},
            {"有冈美羽", "有岡みう", "有岡美羽|有冈美羽|ygmy|arioka miu"},
            {"铃木心春", "鈴木心春", "鈴木心春|铃木心春|lmxc|suzuki koharu"},
            {"彩美旬果", "彩美旬果", "彩美旬果|cmxg|ayami shunka"},
            {"古川伊织", "古川いおり", "古川伊織|古川伊织|gcyz|kogawa iori"},
            {"户田真琴", "戸田真琴", "戶田真琴|户田真琴|htzq|toda makoto"},
            {"上原亚衣", "上原亜衣", "上原亞衣|上原亚衣|syyi|uehara ai"},
            {"明日花绮罗", "明日花キララ", "明日花綺羅|明日花绮罗|mrhql|asuka kirara"},
            {"吉泽明步", "吉沢明歩", "吉澤明步|吉泽明步|jzmb|yoshizawa akiho"},
            {"苍井空", "蒼井そら", "蒼井空|苍井空|cjk|aoi sora"},
            {"桃谷绘里香", "桃谷エリカ", "桃谷繪里香|桃谷绘里香|tghlx|momotani erika"},
            {"蕾", "つぼみ", "蕾|tsubomi"},
            {"成濑心美", "成瀬心美", "成瀨心美|成濑心美|clxm|naruse kokomi"}
    };

    /**
     * Instant local search (0ms) matching Simplified/Traditional Chinese, Japanese, aliases, and pinyin/romaji.
     */
    public static List<Suggestion> searchLocal(String query, int limit) {
        List<Suggestion> results = new ArrayList<>();
        if (query == null) return results;
        String q = query.trim().toLowerCase(Locale.US);
        if (q.isEmpty()) return results;

        List<Scored> scored = new ArrayList<>();
        for (String[] row : LOCAL_DB) {
            String cn = row[0];
            String jp = row[1];
            String aliases = row[2];
            int score = matchScore(q, cn, jp, aliases);
            if (score > 0) {
                String note = buildAliasHint(cn, jp, aliases, q);
                scored.add(new Scored(score, new Suggestion(cn, jp, note, false)));
            }
        }

        Collections.sort(scored, (a, b) -> Integer.compare(b.score, a.score));
        Set<String> seenJp = new HashSet<>();
        for (Scored sc : scored) {
            if (seenJp.add(sc.item.jpName)) {
                results.add(sc.item);
                if (results.size() >= limit) break;
            }
        }
        return results;
    }

    /**
     * Live online lookup for actresses not in the offline dictionary.
     * Combines zh.wikipedia.org (Chinese <-> Japanese langlinks) and DMM official actress catalog.
     */
    public static List<Suggestion> searchOnline(String query, Set<String> excludeJpNames, int limit) {
        List<Suggestion> out = new ArrayList<>();
        if (query == null) return out;
        String q = query.trim();
        if (q.isEmpty()) return out;

        Map<String, Suggestion> found = new LinkedHashMap<>();

        // 1) zh.wikipedia.org search with zh-cn variant + ja langlinks (gives BOTH CN and JP full names!)
        try {
            String enc = URLEncoder.encode(q + " AV女优", StandardCharsets.UTF_8.name());
            String url = "https://zh.wikipedia.org/w/api.php?action=query&generator=search&gsrsearch="
                    + enc + "&gsrlimit=6&prop=langlinks&lllang=ja&format=json&variant=zh-cn";
            String body = fetchText(url, false);
            if (body != null && !body.isEmpty()) {
                parseWikiResults(body, q, excludeJpNames, found);
            }
        } catch (Exception ignored) {
        }

        // 2) DMM official DVD catalog actress names (catches brand-new 2025/2026 rookies!)
        if (found.size() < limit) {
            try {
                String enc = URLEncoder.encode(q, StandardCharsets.UTF_8.name());
                String url = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + enc + "/";
                String html = fetchText(url, true);
                if (html != null && !html.isEmpty()) {
                    Matcher m = DMM_SUBLINK_RE.matcher(html);
                    String qLower = q.toLowerCase(Locale.US);
                    while (m.find() && found.size() < limit) {
                        String raw = m.group(1).replaceAll("<[^>]+>", "").trim();
                        if (raw.isEmpty() || raw.length() > 24 || raw.contains("他") || raw.contains("一覧")) continue;
                        if (excludeJpNames != null && excludeJpNames.contains(raw)) continue;
                        if (!raw.toLowerCase(Locale.US).contains(qLower) && !containsAnyChar(raw, q)) continue;
                        if (!found.containsKey(raw)) {
                            found.put(raw, new Suggestion(raw, raw, "DMM 官方女优名", true));
                        }
                    }
                }
            } catch (Exception ignored) {
            }
        }

        for (Suggestion s : found.values()) {
            out.add(s);
            if (out.size() >= limit) break;
        }
        return out;
    }

    private static void parseWikiResults(String jsonStr, String query, Set<String> excludeJpNames, Map<String, Suggestion> found) {
        try {
            JSONObject root = new JSONObject(jsonStr);
            JSONObject queryObj = root.optJSONObject("query");
            if (queryObj == null) return;
            JSONObject pages = queryObj.optJSONObject("pages");
            if (pages == null) return;

            Iterator<String> keys = pages.keys();
            while (keys.hasNext()) {
                JSONObject page = pages.optJSONObject(keys.next());
                if (page == null) continue;
                String cnTitle = cleanWikiTitle(page.optString("title", ""));
                if (cnTitle.isEmpty()) continue;

                JSONArray lls = page.optJSONArray("langlinks");
                if (lls == null || lls.length() == 0) continue;
                String jpTitle = cleanWikiTitle(lls.optJSONObject(0).optString("*", ""));
                if (jpTitle.isEmpty()) continue;

                // Ensure result actually relates to the typed query
                String qLower = query.toLowerCase(Locale.US);
                if (!cnTitle.toLowerCase(Locale.US).contains(qLower)
                        && !jpTitle.toLowerCase(Locale.US).contains(qLower)
                        && !containsAnyChar(cnTitle, query)
                        && !containsAnyChar(jpTitle, query)) {
                    continue;
                }
                if (excludeJpNames != null && excludeJpNames.contains(jpTitle)) continue;
                if (!found.containsKey(jpTitle)) {
                    found.put(jpTitle, new Suggestion(cnTitle, jpTitle, "联网匹配", true));
                }
            }
        } catch (Exception ignored) {
        }
    }

    private static String cleanWikiTitle(String s) {
        if (s == null) return "";
        // Strip disambiguation parentheses like "三上悠亚 (女优)" or "美咲かんな (AV女優)"
        return s.replaceAll("\\s*[（(][^）)]*[）)]\\s*$", "").trim();
    }

    private static boolean containsAnyChar(String text, String query) {
        for (int i = 0; i < query.length(); i++) {
            char c = query.charAt(i);
            if (!Character.isWhitespace(c) && text.indexOf(c) >= 0) return true;
        }
        return false;
    }

    private static String fetchText(String url, boolean dmmCookie) throws Exception {
        Request.Builder rb = new Request.Builder()
                .url(url)
                .header("User-Agent", UA)
                .header("Accept-Language", "zh-CN,zh;q=0.9,ja;q=0.8");
        if (dmmCookie) {
            rb.header("Cookie", "age_check_done=1");
        }
        try (Response resp = HTTP.newCall(rb.build()).execute()) {
            if (!resp.isSuccessful() || resp.body() == null) return "";
            return resp.body().string();
        }
    }

    private static int matchScore(String q, String cn, String jp, String aliases) {
        String cnL = cn.toLowerCase(Locale.US);
        String jpL = jp.toLowerCase(Locale.US);

        if (cnL.equals(q) || jpL.equals(q)) return 100;
        if (cnL.startsWith(q) || jpL.startsWith(q)) return 85;
        if (cnL.contains(q) || jpL.contains(q)) return 65;

        if (aliases != null && !aliases.isEmpty()) {
            String[] parts = aliases.toLowerCase(Locale.US).split("\\|");
            for (String p : parts) {
                if (p.isEmpty()) continue;
                if (p.equals(q)) return 90;
                if (p.startsWith(q)) return 75;
                if (p.contains(q)) return 50;
            }
        }
        return 0;
    }

    private static String buildAliasHint(String cn, String jp, String aliases, String q) {
        if (aliases == null || aliases.isEmpty()) return "";
        String[] parts = aliases.split("\\|");
        for (String p : parts) {
            if (p.isEmpty() || p.equals(cn) || p.equals(jp)) continue;
            // Show matched former/alternate name if it's a CJK alias (not pinyin)
            boolean isAscii = p.matches("^[a-zA-Z0-9\\s]+$");
            if (!isAscii && p.toLowerCase(Locale.US).contains(q)) {
                return "别名：" + p;
            }
        }
        return "";
    }

    private static class Scored {
        final int score;
        final Suggestion item;

        Scored(int score, Suggestion item) {
            this.score = score;
            this.item = item;
        }
    }
}
