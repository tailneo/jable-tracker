using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace JableTop20Tracker
{
    class ActressSuggestion
    {
        public string CnName { get; set; }
        public string JpName { get; set; }
        public string Note { get; set; }
        public bool IsOnline { get; set; }
        public override string ToString()
        {
            string extra = string.IsNullOrEmpty(Note) ? "" : (" [" + Note + "]");
            string tag = IsOnline ? " (联网)" : "";
            return string.Format("{0}   →   日文：{1}{2}{3}", CnName, JpName, extra, tag);
        }
    }

    static class ActressSuggester
    {
        static readonly string[][] LocalDb = new string[][]
        {
            new[] { "竹内有纪", "竹内有紀", "竹內有紀|znyj|takeuchi yuki" },
            new[] { "濑户环奈", "瀬戸環奈", "瀨戶環奈|shhn|seto kanna" },
            new[] { "枫可怜", "楓カレン", "楓可憐|田中柠檬|田中レモン|fkl|kaede karen" },
            new[] { "彩月七绪", "彩月七緒", "cyqx|satsuki nao" },
            new[] { "小泽菜穗", "小沢菜穂", "小澤菜穗|小澤菜穂|xzch|ozawa naho" },
            new[] { "三叶千春", "三葉ちはる", "三葉千春|syqc|mitsuha chiharu" },
            new[] { "翼舞", "つばさ舞", "翼蓝|yw|tsubasa mai" },
            new[] { "八木奈奈", "八木奈々", "bmnn|yagi nana" },
            new[] { "美园和花", "美園和花", "myhh|misono waka" },
            new[] { "五日市芽依", "五日市芽依", "wrcyy|itsukaichi mei" },
            new[] { "三澄宁宁", "三澄寧々", "三澄寧寧|scnn|misumi nene" },
            new[] { "葵百合香", "葵百合香", "kbhx|aoi yurika" },
            new[] { "三好佑香", "三好佑香", "shyx|miyoshi yuka" },
            new[] { "凤美优", "鳳みゆ", "鳳美優|fmy|otori miyu" },
            new[] { "新有菜", "新ありな", "桥本有菜|橋本有菜|橋本ありな|xyc|qbyc|arata arina|hashimoto arina" },
            new[] { "桥本有菜", "橋本ありな", "橋本有菜|新有菜|新ありな|qbyc|hashimoto arina" },
            new[] { "青空光", "青空ひかり", "qkg|aozora hikari" },
            new[] { "白峰美羽", "白峰ミウ", "bfmy|shiromine miu" },
            new[] { "七濑爱丽丝", "七瀬アリス", "七瀨愛麗絲|qlals|nanase alice" },
            new[] { "橘玛丽", "橘メアリー", "橘瑪麗|jml|tachibana mary" },
            new[] { "美乃雀", "美乃すずめ", "mnq|mino suzume" },
            new[] { "凪光", "凪ひかる", "有栖花绯|有栖花緋|有栖花あか|汐世|zg|nagi hikaru|shiose" },
            new[] { "樱空桃", "桜空もも", "櫻空桃|ykt|sakura momo" },
            new[] { "河北彩伽", "河北彩伽", "河北彩花|hbcj|hbch|kawakita saika" },
            new[] { "河北彩花", "河北彩花", "河北彩伽|hbch|kawakita saika" },
            new[] { "三上悠亚", "三上悠亜", "三上悠亞|msyy|mikami yua" },
            new[] { "石川澪", "石川澪", "scl|ishikawa mio" },
            new[] { "桃乃木香奈", "桃乃木かな", "tnmxn|momonogi kana" },
            new[] { "伊藤舞雪", "伊藤舞雪", "ytwx|ito mayuki" },
            new[] { "明里䌷", "明里つむぎ", "明里紬|mlc|akari tsumugi" },
            new[] { "相泽南", "相沢みなみ", "相澤南|xzn|aizawa minami" },
            new[] { "深田咏美", "深田えいみ", "深田詠美|stym|fukada eimi" },
            new[] { "枫富爱", "楓ふうあ", "楓富愛|ffa|kaede fua" },
            new[] { "山手梨爱", "山手梨愛", "ssla|yamate ria" },
            new[] { "小宵虎南", "小宵こなん", "xyhn|koyoi konan" },
            new[] { "七森莉莉", "七ツ森りり", "qsll|nanatsumori riri" },
            new[] { "凉森玲梦", "涼森れむ", "涼森玲夢|lslm|suzumori remu" },
            new[] { "八挂海", "八掛うみ", "八掛海|bgh|yatsugake umi" },
            new[] { "野野浦暖", "野々浦暖", "yypn|nonoura non" },
            new[] { "铃村爱里", "鈴村あいり", "鈴村愛里|lcal|suzumura airi" },
            new[] { "葵司", "葵つかさ", "ks|aoi tsukasa" },
            new[] { "梦乃爱华", "夢乃あいか", "夢乃愛華|mnah|yumeno aika" },
            new[] { "鹫尾芽衣", "鷲尾めい", "鷲尾芽衣|笕纯|筧ジュン|jwyy|washio mei" },
            new[] { "奥田咲", "奥田咲", "奧田咲|adx|okuda saki" },
            new[] { "小岛南", "小島みなみ", "小島南|xdn|kojima minami" },
            new[] { "架乃由罗", "架乃ゆら", "架乃由羅|jnyl|kano yura" },
            new[] { "七泽美亚", "七沢みあ", "七澤美亞|qzmy|nanasawa mia" },
            new[] { "未步奈奈", "未歩なな", "wbnn|miho nana" },
            new[] { "宫下玲奈", "宮下玲奈", "gxln|miyashita rena" },
            new[] { "石原希望", "石原希望", "syxw|ishihara nozomi" },
            new[] { "葵伊吹", "葵いぶき", "kyc|aoi ibuki" },
            new[] { "小野六花", "小野六花", "xylh|ono rikka" },
            new[] { "松本一香", "松本いちか", "sbyx|matsumoto ichika" },
            new[] { "白桃华", "白桃はな", "白桃華|白桃花|bth|shirato hana" },
            new[] { "仓本堇", "倉本すみれ", "倉本菫|cbj|kuramoto sumire" },
            new[] { "沙月芽衣", "沙月芽衣", "syyy|satsuki mei" },
            new[] { "木下日葵", "木下ひまり", "mxrk|kinoshita himari" },
            new[] { "森日向子", "森日向子", "srxz|mori hinako" },
            new[] { "弥生美月", "弥生みづき", "彌生美月|ysmy|yayoi mizuki" },
            new[] { "乙爱丽丝", "乙アリス", "乙愛麗絲|yals|otsu alice" },
            new[] { "田中宁宁", "田中ねね", "田中寧寧|tznn|tanaka nene" },
            new[] { "吉根柚莉爱", "吉根ゆりあ", "吉根柚莉愛|jgyla|yoshine yuria" },
            new[] { "水卜樱", "水卜さくら", "水卜櫻|sby|miura sakura" },
            new[] { "安斋拉拉", "安齋らら", "安齋拉拉|宇都宫紫苑|宇都宮しをん|RION|azll|anzai rara" },
            new[] { "神木丽", "神木麗", "sml|kamiki rei" },
            new[] { "恋渕桃奈", "恋渕ももな", "戀渕桃奈|lytn|koibuchi momona" },
            new[] { "本庄铃", "本庄鈴", "bzl|honjo suzu" },
            new[] { "小仓由菜", "小倉由菜", "xcyc|ogura yuna" },
            new[] { "夏目响", "夏目響", "xmx|natsume hibiki" },
            new[] { "唯井真寻", "唯井まひろ", "唯井真尋|wjzx|tadai mahiro" },
            new[] { "纱仓真菜", "紗倉まな", "sczc|sakura mana" },
            new[] { "天海翼", "天海つばさ", "thy|amami tsubasa" },
            new[] { "希岛爱理", "希島あいり", "希島愛理|xdal|kijima airi" },
            new[] { "山岸绮花", "山岸あや花", "山岸逢花|山岸綺花|sgqh|sgfh|yamagishi ayaka" },
            new[] { "山岸逢花", "山岸逢花", "山岸绮花|山岸あや花|sgfh|yamagishi aika" },
            new[] { "天使萌", "天使もえ", "tsm|amatsuka moe" },
            new[] { "羽咲美晴", "羽咲みはる", "yxmq|usa miharu" },
            new[] { "神宫寺奈绪", "神宮寺ナオ", "神宮寺奈緒|sgsnx|jinguji nao" },
            new[] { "波多野结衣", "波多野結衣", "bdyjy|hatano yui" },
            new[] { "大槻响", "大槻ひびき", "大槻響|dgx|otsuki hibiki" },
            new[] { "森泽佳奈", "森沢かな", "森澤佳奈|szjn|morisawa kana" },
            new[] { "美谷朱音", "美谷朱音", "美谷朱里|mgzy|mgzl|mitani akane" },
            new[] { "篠田优", "篠田ゆう", "篠田優|xty|shinoda yu" },
            new[] { "北野未奈", "北野未奈", "bywn|kitano mina" },
            new[] { "藤森里穗", "藤森里穂", "fsls|fujimori riho" },
            new[] { "本乡爱", "本郷愛", "本鄉愛|二阶堂梦|二階堂夢|bxa|ejtm|hongo ai" },
            new[] { "坂道美琉", "miru", "坂道みる|miru|bdml" },
            new[] { "河合明日菜", "河合あすな", "hhmrc|kawai asuna" },
            new[] { "星宫一花", "星宮一花", "xgyh|hoshimiya ichika" },
            new[] { "高桥圣子", "高橋しょう子", "高橋聖子|gqsz|takahashi shoko" },
            new[] { "田野忧", "田野憂", "tyy|tano yu" },
            new[] { "金松季步", "金松季歩", "jsjb|kanematsu kiho" },
            new[] { "村上悠华", "村上悠華", "csyh|murakami yuka" },
            new[] { "塔乃花铃", "塔乃花鈴", "tnhl|tono karin" },
            new[] { "三田真铃", "三田真鈴", "stzl|mita marin" },
            new[] { "逢泽美优", "逢沢みゆ", "逢澤美優|fzmy|aizawa miyu" },
            new[] { "榊原萌", "榊原萌", "sym|sakakibara moe" },
            new[] { "小日向美优", "小日向みゆう", "小日向美優|清原美优|清原みゆう|xrxmy|kohinata miyu" },
            new[] { "浅野心", "浅野こころ", "淺野心|qyx|asano kokoro" },
            new[] { "儿玉七海", "兒玉七海", "eyqh|kodama nanami" },
            new[] { "五条恋", "五条恋", "五條戀|wtl|gojo ren" },
            new[] { "百田光希", "百田光稀", "btgx|momota mitsuki" },
            new[] { "仓木华", "倉木華", "cmh|kuraki hana" },
            new[] { "白上咲花", "白上咲花", "bsxh|shirakami emika" },
            new[] { "早坂雏", "早坂ひめ", "早坂雛|zbc|hayasaka hime" },
            new[] { "善场麻美", "善場まみ", "善場麻美|scmm|zenba mami" },
            new[] { "黑岛玲衣", "黒島玲衣", "黑島玲衣|hdly|kuroshima rei" },
            new[] { "新名爱明", "新名あみん", "新名愛明|xmam|niina amin" },
            new[] { "长浜蜜璃", "長浜みつり", "長濱蜜璃|cbml|nagahama mitsuri" },
            new[] { "小凑四叶", "小湊よつ葉", "小湊四葉|xcsy|kominato yotsuha" },
            new[] { "星乃莉子", "星乃莉子", "xnlz|hoshino riko" },
            new[] { "矢埜爱茉", "矢埜愛茉", "syam|yano ema" },
            new[] { "北冈果林", "北岡果林", "bggl|kitaoka karin" },
            new[] { "川越仁子", "川越にこ", "川越妮可|cyrz|kawagoe niko" },
            new[] { "樱乃莉乃", "桜乃りの", "櫻乃莉乃|ynln|sakurano rino" },
            new[] { "松井日奈子", "松井日奈子", "sjrn|matsui hinako" },
            new[] { "胡桃樱", "胡桃さくら", "胡桃櫻|hty|kurumi sakura" },
            new[] { "末广纯", "末広純", "末廣純|mgc|suehiro jun" },
            new[] { "前田美波", "前田美波", "qtmb|maeda minami" },
            new[] { "都月琉衣纱", "都月るいさ", "都月琉衣紗|dylys|miyatsuki ruisa" },
            new[] { "小坂七香", "小坂七香", "xbqx|kosaka nanaka" },
            new[] { "仁藤纱耶香", "仁藤さや香", "仁藤紗耶香|rtsyx|nito sayaka" },
            new[] { "广濑百合", "広瀬ゆり", "廣瀨百合|glbh|hirose yuri" },
            new[] { "月云夜", "月雲よる", "yyy|tsukikumo yoru" },
            new[] { "小野坂唯香", "小野坂ゆいか", "xybwx|onosaka yuika" },
            new[] { "九野雏乃", "九野ひなの", "九野雛乃|jycn|kuno hinano" },
            new[] { "逢月日葵", "逢月ひまり", "fyrk|aizuki himari" },
            new[] { "白石桃", "白石もも", "bst|shiraishi momo" },
            new[] { "十束琉羽", "十束るう", "ssly|totsuka ruu" },
            new[] { "真白风羽", "真白ふわり", "真白風羽|zbfy|mashiro fuwari" },
            new[] { "早濑堇", "早瀬すみれ", "早瀨菫|zlj|hayase sumire" },
            new[] { "海老咲蓝", "海老咲あお", "海老咲藍|hlxl|ebisaki ao" },
            new[] { "福田由爱", "福田ゆあ", "福田由愛|ftya|fukuda yua" },
            new[] { "一宫琉衣", "一宮るい", "一宮留衣|一宫留衣|ygly|ichimiya rui" },
            new[] { "桐谷エマ", "桐谷エマ", "桐谷爱玛|tgam|kiritani ema" },
            new[] { "紫堂留衣", "紫堂るい", "zdly|shido rui" },
            new[] { "纯白彩永", "純白彩永", "cbcy|mashiro sae" },
            new[] { "桃木结爱", "桃木結愛", "tmja|momoki yua" },
            new[] { "役野满里奈", "役野満里奈", "yymln|yakuno marina" },
            new[] { "美晴野乃", "美晴のん", "mqyn|miharu non" },
            new[] { "南泽海香", "南沢海香", "南澤海香|nzhx|minamisawa umika" },
            new[] { "中森心心奈", "中森ななみ", "zsxxn|nakamori nanami" },
            new[] { "水乃渚月", "水乃なのは", "snzy|mizuno nanoha" },
            new[] { "释爱丽丝", "釋アリス", "釋愛麗絲|sals|shaku alice" },
            new[] { "流川夕", "流川夕", "lcx|rukawa yu" },
            new[] { "蜜美杏", "蜜美杏", "mmx|mitsumi an" },
            new[] { "绘丽奈", "絵麗奈", "繪麗奈|素海霖|eln|erena" },
            new[] { "水户香奈", "水戸かな", "水戶香奈|shxn|mito kana" },
            new[] { "一乃葵", "一乃あおい", "ynk|ichino aoi" },
            new[] { "白石茉莉奈", "白石茉莉奈", "bsmln|shiraishi marina" },
            new[] { "风间由美", "風間ゆみ", "fjym|kazama yumi" },
            new[] { "友田真希", "友田真希", "ytzx|tomoda maki" },
            new[] { "爱弓凉", "愛弓りょう", "愛弓涼|agl|ayumi ryo" },
            new[] { "木下凛凛子", "木下凛々子", "木下凜凜子|mxllz|kinoshita ririko" },
            new[] { "多田有花", "多田有花", "dtyh|tada yuka" },
            new[] { "武藤彩香", "武藤あやか", "wtcx|muto ayaka" },
            new[] { "松下纱荣子", "松下紗栄子", "松下紗榮子|sxsrz|matsushita saeko" },
            new[] { "黑川堇", "黒川すみれ", "黑川菫|hcj|kurokawa sumire" },
            new[] { "大岛优香", "大島優香", "ddyx|oshima yuka" },
            new[] { "藤环奈", "藤かんな", "藤環奈|fhn|fuji kanna" },
            new[] { "叶山小百合", "葉山さゆり", "ysxbh|hayama sayuri" },
            new[] { "北条麻妃", "北条麻妃", "北條麻妃|btmf|hojo maki" },
            new[] { "小早川怜子", "小早川怜子", "xzclz|kobayakawa reiko" },
            new[] { "佐佐木明希", "佐々木あき", "zzmmx|sasaki aki" },
            new[] { "川上优", "川上ゆう", "川上優|csy|kawakami yu" },
            new[] { "翔田千里", "翔田千里", "xtql|shoda chisato" },
            new[] { "JULIA", "JULIA", "京香JULIA|julia|朱莉娅" },
            new[] { "凛音桃花", "凛音とうか", "凜音桃花|lyth|rinne toka" },
            new[] { "水川堇", "水川スミレ", "水川菫|scj|mizukawa sumire" },
            new[] { "水川润", "水川潤", "scr|mizukawa jun" },
            new[] { "东凛", "東凛", "東凜|dl|azuma rin" },
            new[] { "美咲佳奈", "美咲かんな", "mxjn|misaki kanna" },
            new[] { "长濑麻美", "長瀬麻美", "長瀨麻美|clmm|nagase mami" },
            new[] { "天马唯", "天馬ゆい", "tmw|tenma yui" },
            new[] { "东条夏", "東條なつ", "djx|tojo natsu" },
            new[] { "枢木葵", "枢木あおい", "樞木葵|smk|kururugi aoi" },
            new[] { "永濑唯", "永瀬ゆい", "ylw|nagase yui" },
            new[] { "根尾朱里", "根尾あかり", "gwzl|neo akari" },
            new[] { "工藤拉拉", "工藤ララ", "gtll|kudo rara" },
            new[] { "冬爱琴音", "冬愛ことね", "daqy|toai kotone" },
            new[] { "花音丽", "花音うらら", "花音麗|hyl|kanon urara" },
            new[] { "柏木小夏", "柏木こなつ", "bmxx|kashiwagi konatsu" },
            new[] { "花狩舞", "花狩まい", "hsw|hanakari mai" },
            new[] { "小花暖", "小花のん", "xhn|obana non" },
            new[] { "蓝芽水月", "藍芽みずき", "lmsy|aime mizuki" },
            new[] { "月乃露娜", "月乃ルナ", "ynln|tsukino luna" },
            new[] { "月野江翠", "月野江すい", "yyjc|tsukinoe sui" },
            new[] { "百永纱里奈", "百永さりな", "百永紗里奈|bysln|momonaga sarina" },
            new[] { "南条彩", "南條彩", "ntc|nanjo aya" },
            new[] { "黑木玲奈", "黒木れいな", "hmln|kuroki reina" },
            new[] { "樱萌子", "桜もこ", "櫻萌子|ymz|sakura moko" },
            new[] { "小仓七海", "小倉七海", "xcqh|ogura nanami" },
            new[] { "安位薰", "安位薫", "awx|yasui kaoru" },
            new[] { "新村晶", "新村あかり", "xcj|niimura akari" },
            new[] { "通野未帆", "通野未帆", "tywf|tono miho" },
            new[] { "莲实克蕾儿", "蓮実クレア", "蓮實克蕾兒|lskle|hasumi kurea" },
            new[] { "水野朝阳", "水野朝陽", "sycy|mizuno asahi" },
            new[] { "佐山爱", "佐山愛", "zsa|sayama ai" },
            new[] { "君岛美绪", "君島みお", "君島美緒|jdmx|kimijima mio" },
            new[] { "初川南", "初川みなみ", "ccn|hatsukawa minami" },
            new[] { "园田美樱", "園田みおん", "園田美櫻|ytmy|sonoda mion" },
            new[] { "松本菜奈实", "松本菜奈実", "松本菜奈實|sbccs|matsumoto nanami" },
            new[] { "稻场流花", "稲場るか", "稻場流花|dclh|inaba ruka" },
            new[] { "夕美紫苑", "夕美しおん", "xmzy|yumi shion" },
            new[] { "春菜华", "春菜はな", "春菜華|cch|haruna hana" },
            new[] { "Hitomi", "Hitomi", "田中瞳|hitomi|tzt" },
            new[] { "宝田萌奈美", "宝田もなみ", "寶田萌奈美|btmnm|takarada monami" },
            new[] { "水原美园", "水原みその", "水原美園|symy|mizuhara misono" },
            new[] { "有冈美羽", "有岡みう", "ygmy|arioka miu" },
            new[] { "铃木心春", "鈴木心春", "lmxc|suzuki koharu" },
            new[] { "彩美旬果", "彩美旬果", "cmxg|ayami shunka" },
            new[] { "古川伊织", "古川いおり", "古川伊織|gcyz|kogawa iori" },
            new[] { "户田真琴", "戸田真琴", "戶田真琴|htzq|toda makoto" },
            new[] { "上原亚衣", "上原亜衣", "上原亞衣|syyi|uehara ai" },
            new[] { "明日花绮罗", "明日花キララ", "明日花綺羅|mrhql|asuka kirara" },
            new[] { "吉泽明步", "吉沢明歩", "吉澤明步|jzmb|yoshizawa akiho" },
            new[] { "苍井空", "蒼井そら", "cjk|aoi sora" },
            new[] { "桃谷绘里香", "桃谷エリカ", "桃谷繪里香|tghlx|momotani erika" },
            new[] { "蕾", "つぼみ", "tsubomi" },
            new[] { "成濑心美", "成瀬心美", "成瀨心美|clxm|naruse kokomi" }
        };

        public static List<ActressSuggestion> SearchLocal(string query, int limit)
        {
            var outList = new List<ActressSuggestion>();
            if (string.IsNullOrWhiteSpace(query)) return outList;
            string q = query.Trim().ToLowerInvariant();
            var scored = new List<Tuple<int, ActressSuggestion>>();

            foreach (var row in LocalDb)
            {
                string cn = row[0], jp = row[1], aliases = row[2];
                int score = MatchScore(q, cn, jp, aliases);
                if (score > 0)
                {
                    string note = BuildAliasHint(cn, jp, aliases, q);
                    scored.Add(Tuple.Create(score, new ActressSuggestion { CnName = cn, JpName = jp, Note = note, IsOnline = false }));
                }
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in scored.OrderByDescending(x => x.Item1))
            {
                if (seen.Add(item.Item2.JpName))
                {
                    outList.Add(item.Item2);
                    if (outList.Count >= limit) break;
                }
            }
            return outList;
        }

        public static List<ActressSuggestion> SearchOnline(string query, HashSet<string> excludeJp, int limit)
        {
            var found = new Dictionary<string, ActressSuggestion>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(query)) return new List<ActressSuggestion>();
            string q = query.Trim();
            string qLower = q.ToLowerInvariant();

            try
            {
                string url = "https://zh.wikipedia.org/w/api.php?action=query&generator=search&gsrsearch="
                    + Uri.EscapeDataString(q + " AV女优")
                    + "&gsrlimit=6&prop=langlinks&lllang=ja&format=json&variant=zh-cn";
                string host;
                int sc;
                string json = HttpHelper.GetWithMeta(url, "", 5000, CancellationToken.None, out host, out sc, null, null, 0);
                if (!string.IsNullOrEmpty(json))
                {
                    var js = new JavaScriptSerializer();
                    var root = js.DeserializeObject(json) as Dictionary<string, object>;
                    if (root != null && root.ContainsKey("query"))
                    {
                        var qObj = root["query"] as Dictionary<string, object>;
                        var pages = qObj != null && qObj.ContainsKey("pages") ? qObj["pages"] as Dictionary<string, object> : null;
                        if (pages != null)
                        {
                            foreach (var kv in pages)
                            {
                                var page = kv.Value as Dictionary<string, object>;
                                if (page == null || !page.ContainsKey("title") || !page.ContainsKey("langlinks")) continue;
                                string cnTitle = CleanTitle(Convert.ToString(page["title"]));
                                var lls = page["langlinks"] as object[];
                                if (lls == null || lls.Length == 0) continue;
                                var ll0 = lls[0] as Dictionary<string, object>;
                                if (ll0 == null || !ll0.ContainsKey("*")) continue;
                                string jpTitle = CleanTitle(Convert.ToString(ll0["*"]));
                                if (string.IsNullOrEmpty(cnTitle) || string.IsNullOrEmpty(jpTitle)) continue;
                                if (excludeJp != null && excludeJp.Contains(jpTitle)) continue;
                                if (cnTitle.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0
                                    && jpTitle.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0
                                    && !ContainsAnyChar(cnTitle, q) && !ContainsAnyChar(jpTitle, q))
                                    continue;
                                if (!found.ContainsKey(jpTitle))
                                    found[jpTitle] = new ActressSuggestion { CnName = cnTitle, JpName = jpTitle, Note = "维基匹配", IsOnline = true };
                            }
                        }
                    }
                }
            }
            catch (WebException wex)
            {
                using (var r = wex.Response as HttpWebResponse) { }
            }
            catch { }

            if (found.Count < limit)
            {
                try
                {
                    string url = "https://www.dmm.co.jp/mono/dvd/-/search/=/searchstr=" + Uri.EscapeDataString(q) + "/";
                    string host;
                    int sc;
                    string html = HttpHelper.GetWithMeta(url, "age_check_done=1", 5000, CancellationToken.None, out host, out sc, null, null, 0);
                    if (!string.IsNullOrEmpty(html))
                    {
                        var matches = Regex.Matches(html, @"<p\s+class=""sublink""[^>]*>\s*<a[^>]*>([^<]+)</a>", RegexOptions.IgnoreCase);
                        foreach (Match m in matches)
                        {
                            if (found.Count >= limit) break;
                            string raw = Regex.Replace(m.Groups[1].Value, "<[^>]+>", "").Trim();
                            if (string.IsNullOrEmpty(raw) || raw.Length > 24 || raw.Contains("他") || raw.Contains("一覧")) continue;
                            if (excludeJp != null && excludeJp.Contains(raw)) continue;
                            if (raw.ToLowerInvariant().IndexOf(qLower, StringComparison.Ordinal) < 0 && !ContainsAnyChar(raw, q)) continue;
                            if (!found.ContainsKey(raw))
                                found[raw] = new ActressSuggestion { CnName = raw, JpName = raw, Note = "DMM官方名", IsOnline = true };
                        }
                    }
                }
                catch (WebException wex)
                {
                    using (var r = wex.Response as HttpWebResponse) { }
                }
                catch { }
            }

            return found.Values.Take(limit).ToList();
        }

        static string CleanTitle(string s)
        {
            return Regex.Replace(s ?? "", @"\s*[（(][^）)]*[）)]\s*$", "").Trim();
        }

        static bool ContainsAnyChar(string text, string query)
        {
            foreach (char c in query)
                if (!char.IsWhiteSpace(c) && text.IndexOf(c) >= 0) return true;
            return false;
        }

        static int MatchScore(string q, string cn, string jp, string aliases)
        {
            string cnL = cn.ToLowerInvariant(), jpL = jp.ToLowerInvariant();
            if (cnL == q || jpL == q) return 100;
            if (cnL.StartsWith(q) || jpL.StartsWith(q)) return 85;
            if (cnL.Contains(q) || jpL.Contains(q)) return 65;
            if (!string.IsNullOrEmpty(aliases))
            {
                foreach (var p in aliases.ToLowerInvariant().Split('|'))
                {
                    if (string.IsNullOrEmpty(p)) continue;
                    if (p == q) return 90;
                    if (p.StartsWith(q)) return 75;
                    if (p.Contains(q)) return 50;
                }
            }
            return 0;
        }

        static string BuildAliasHint(string cn, string jp, string aliases, string q)
        {
            if (string.IsNullOrEmpty(aliases)) return "";
            foreach (var p in aliases.Split('|'))
            {
                if (string.IsNullOrEmpty(p) || p == cn || p == jp) continue;
                if (!Regex.IsMatch(p, @"^[a-zA-Z0-9\s]+$") && p.ToLowerInvariant().Contains(q))
                    return "别名:" + p;
            }
            return "";
        }
    }
}
