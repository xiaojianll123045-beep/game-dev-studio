using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

// One brand or creator per line. Localizations, historical names and credited handles are explicit aliases.
internal static class AchievementNames
{
    private static readonly Regex HanSeparators = new(@"(?<=[\u3400-\u9fff])[\s·・‧]+(?=[\u3400-\u9fff])");
    private static readonly Regex Whitespace = new(@"\s+");

    internal static string NormalizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        try
        {
            name = name.Normalize(NormalizationForm.FormKC);
        }
        catch (ArgumentException) { return string.Empty; } // Malformed UTF-16 from an external save.
        name = name.Trim().Replace('’', '\'').Replace('‘', '\'').Replace('‐', '-').Replace('‑', '-');
        return Whitespace.Replace(HanSeparators.Replace(name, ""), " ");
    }

    private static HashSet<string> Index(string rows)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            foreach (var alias in row.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                names.Add(NormalizeName(alias));
        return names;
    }

    internal static bool IsStudio(string name) => Studios.Contains(NormalizeName(name));
    internal static bool IsCreator(string name) => Creators.Contains(NormalizeName(name));

    private static readonly HashSet<string> Studios = Index(StudioRows);
    private static readonly HashSet<string> Creators = Index(CreatorRows);

    internal const string StudioRows = """
        miHoYo|HoYoverse|米哈游|米哈遊
        Tencent Games|Tencent|腾讯游戏|騰訊遊戲|腾讯|騰訊
        NetEase Games|NetEase|网易游戏|網易遊戲|网易|網易
        Game Science|GameScience|游戏科学|遊戲科學
        Hypergryph|鹰角网络|鷹角網絡|鹰角|鷹角
        Kuro Games|Kuro Game|库洛游戏|庫洛遊戲|库洛|庫洛
        Papergames|Paper Games|叠纸游戏|疊紙遊戲|叠纸|疊紙
        Lilith Games|莉莉丝游戏|莉莉絲遊戲|莉莉丝|莉莉絲
        Sunborn Network|上海散爆网络|散爆网络|散爆網絡
        Manjuu|上海蛮啾|蛮啾网络|蠻啾網絡|蛮啾|蠻啾
        Ultizero Games|上海零犀|零犀游戏|零犀遊戲
        Heluo Studio|河洛工作室
        Beijing Softstar|北京软星|北京軟星|软星科技（北京）|軟星科技（北京）
        Xiameng Studio|侠萌游戏|俠萌遊戲
        Seasun Games|Kingsoft Seasun|西山居|西山居游戏|西山居遊戲
        TiMi Studio Group|TiMi Studios|天美工作室群|天美工作室|天美
        LightSpeed Studios|Lightspeed & Quantum Studios|光子工作室群|光子工作室
        MoreFun Studios|魔方工作室群|腾讯魔方工作室
        24 Entertainment|24工作室
        S-GAME|灵游坊|靈遊坊
        Pathea Games|Pathea|帕斯亚科技|帕斯亞科技|帕斯亚|帕斯亞
        Cotton Game|CottonGame|胖布丁游戏|胖布丁遊戲|胖布丁
        Youthcat Studio|柚子猫游戏|柚子貓遊戲
        Gamera Games|Gamera Game|游力卡游戏|遊力卡遊戲
        Leenzee|Leenzee Games|灵泽科技|靈澤科技
        Aurogon Shanghai|上海烛龙|上海燭龍|上海烛龙工作室|上海烛龙信息科技有限公司
        Softstar Entertainment|Softstar|大宇资讯|大宇資訊
        DOMO Studio|DOMO小组|DOMO小組|DOMO工作室
        UserJoy Technology|UserJoy|宇峻奥汀|宇峻奧汀
        Red Candle Games|赤烛游戏|赤燭遊戲|赤烛|赤燭
        Rayark|Rayark Games|雷亚游戏|雷亞遊戲|雷亚|雷亞
        XD Inc.|XD Network|心动网络|心動網絡|心动公司|心動公司
        Perfect World Games|完美世界游戏|完美世界遊戲
        Giant Network|巨人网络|巨人網絡
        Nintendo|Nintendo Co., Ltd.|任天堂|任天堂株式会社|ニンテンドー
        HAL Laboratory|HAL研究所|株式会社ハル研究所
        Game Freak|GameFreak|ゲームフリーク
        Monolith Soft|MonolithSoft|莫诺利斯软件|モノリスソフト
        Intelligent Systems|Intelligent Systems Co., Ltd.|インテリジェントシステムズ
        Sora Ltd.|有限会社ソラ
        Sony Interactive Entertainment|Sony Computer Entertainment|PlayStation Studios|PlayStation|Sony|索尼互动娱乐|索尼互動娛樂|索尼电脑娱乐|索尼電腦娛樂|索尼
        Naughty Dog|顽皮狗|頑皮狗|顽皮狗工作室|頑皮狗工作室
        Santa Monica Studio|Sony Santa Monica|圣莫尼卡工作室|聖莫尼卡工作室
        Insomniac Games|失眠组|失眠組|失眠游戏|失眠遊戲
        Sucker Punch Productions|Sucker Punch|吸盘拳工作室|吸盤拳工作室
        Guerrilla Games|游骑兵工作室|遊騎兵工作室|游骑兵游戏|遊騎兵遊戲
        Polyphony Digital|ポリフォニー・デジタル
        Team Asobi|Asobi Team|Team Asobi工作室|チームアソビ
        Housemarque|豪斯马克|豪斯馬克
        Sega|世嘉|セガ
        Ryu Ga Gotoku Studio|RGG Studio|如龙工作室|如龍工作室|龍が如くスタジオ
        Sonic Team|索尼克小组|索尼克小組|ソニックチーム
        Atlus|阿特拉斯|アトラス
        Capcom|卡普空|卡普空公司|卡普空游戏|卡普空遊戲|カプコン
        Konami|Konami Digital Entertainment|科乐美|科樂美|コナミ
        Bandai Namco|Bandai Namco Entertainment|Namco Bandai Games|Bandai|万代南梦宫|萬代南夢宮|万代|萬代
        Bandai Namco Studios|万代南梦宫工作室|萬代南夢宮工作室
        Square Enix|SquareEnix|SquareSoft|Square Soft|史克威尔艾尼克斯|史克威爾艾尼克斯|史克威尔|史克威爾|スクウェア・エニックス
        Koei Tecmo|Koei Tecmo Games|Koei|光荣特库摩|光榮特庫摩|コーエーテクモゲームス
        Team Ninja|忍者组|忍者組|忍者小组|忍者小組
        Omega Force|ω-Force|欧米伽力量|オメガフォース
        Gust Co., Ltd.|Gust Corporation|Gust Studios|Gust工作室|ガスト
        FromSoftware|From Software|弗洛姆软件|弗洛姆軟體|フロム・ソフトウェア
        Kojima Productions|小岛制作|小島製作|小岛工作室|小島工作室|コジマプロダクション
        PlatinumGames|Platinum Games|白金工作室|白金游戏|白金遊戲|プラチナゲームズ
        Arc System Works|亚克系统|亞克系統|アークシステムワークス
        Nihon Falcom|Falcom|日本法尔康|日本法爾康|法尔康|法爾康|法老控|日本ファルコム
        Nippon Ichi Software|Nippon Ichi|日本一软件|日本一軟體|日本一|日本一ソフトウェア
        Pocketpair|Pocket Pair|ポケットペア
        Level-5|Level 5|Level Five|レベルファイブ
        SNK|SNK Playmore|新日本企划|新日本企劃|エス・エヌ・ケイ
        Chunsoft|チュンソフト|春软|春軟
        Spike Chunsoft|斯派克春软|斯派克春軟|スパイク・チュンソフト
        Grasshopper Manufacture|草蜢工作室|草蜢制造|草蜢製造|グラスホッパー・マニファクチュア
        Studio Pixel|スタジオピクセル
        Team Shanghai Alice|上海爱丽丝幻乐团|上海愛麗絲幻樂團|上海アリス幻樂団
        CyberConnect2|CyberConnect 2|サイバーコネクトツー
        Cygames|赛游戏|サイゲームス
        Vanillaware|香草社|香草工作室|ヴァニラウェア
        Microsoft|Microsoft Game Studios|Microsoft Studios|Xbox Game Studios|Xbox|微软游戏工作室|微軟遊戲工作室|微软|微軟
        Rare Ltd.|Rareware|Rare工作室
        Mojang Studios|Mojang|Mojang工作室
        Obsidian Entertainment|黑曜石娱乐|黑曜石娛樂|黑曜石工作室
        Bethesda Game Studios|Bethesda|B社|贝塞斯达游戏工作室|貝塞斯達遊戲工作室|贝塞斯达|貝塞斯達
        id Software|idSoftware|id软件|id軟體
        Arkane Studios|Arkane|阿肯工作室|阿卡恩工作室
        Double Fine Productions|Double Fine
        inXile Entertainment|inXile|inXile娱乐|inXile娛樂
        Playground Games|游乐场游戏|遊樂場遊戲|游乐场工作室|遊樂場工作室
        Valve|Valve Corporation|Valve Software|Valve社|维尔福|維爾福|V社
        Electronic Arts|EA|艺电|藝電|美国艺电|美商藝電
        BioWare|BioWare Corp.|生软|生軟
        Maxis Software|Maxis|Maxis工作室
        Respawn Entertainment|Respawn|重生娱乐|重生娛樂|重生工作室
        EA DICE|Digital Illusions CE|EA Digital Illusions CE|DICE工作室
        Blizzard Entertainment|Blizzard|暴雪娱乐|暴雪娛樂|暴雪
        Activision|Activision Publishing|动视|動視
        Infinity Ward|Infinity Ward工作室
        Treyarch|Treyarch Studios|Treyarch工作室
        Raven Software|乌鸦软件|烏鴉軟體|乌鸦工作室|烏鴉工作室
        Epic Games|Epic MegaGames|Epic游戏|Epic遊戲
        Riot Games|拳头游戏|拳頭遊戲|拳头|拳頭
        Rockstar Games|Rockstar|R星|R星游戏|R星遊戲
        Rockstar North|北方摇滚之星|北方搖滾之星|DMA Design
        Take-Two Interactive|Take-Two|Take Two Interactive|Take-Two互动|Take-Two互動
        2K Games|2K游戏|2K遊戲
        Firaxis Games|Firaxis|Firaxis工作室
        Irrational Games|非理性游戏|非理性遊戲
        Bungie|Bungie Studios|棒鸡|棒雞|邦吉工作室
        Gearbox Software|Gearbox工作室|齿轮箱软件|齒輪箱軟體
        Telltale Games|Telltale工作室
        thatgamecompany|That Game Company|陈星汉工作室|陳星漢工作室
        Supergiant Games|超巨人游戏|超巨人遊戲|超级巨人游戏|超級巨人遊戲
        Mossmouth|Mossmouth, LLC
        Team Cherry|樱桃组|櫻桃組|樱桃工作室|櫻桃工作室
        Re-Logic|ReLogic|Re-Logic工作室
        Motion Twin|Motion Twin工作室
        Klei Entertainment|Klei|科雷娱乐|科雷娛樂|科雷
        InnerSloth|InnerSloth工作室
        Yacht Club Games|游艇俱乐部游戏|遊艇俱樂部遊戲
        The Behemoth|巨兽工作室|巨獸工作室
        Subset Games|Subset工作室
        Mega Crit|MegaCrit|Mega Crit Games
        Heart Machine|心动机器|心動機器
        Ubisoft|Ubi Soft|育碧|育碧软件|育碧軟體
        CD Projekt Red|CD Projekt|CDPR|CD Projekt RED工作室|波兰蠢驴|波蘭蠢驢
        Larian Studios|Larian|拉瑞安工作室|拉瑞安|拉里安工作室|拉里安
        Remedy Entertainment|Remedy工作室|绿美迪|綠美迪
        IO Interactive|IO Interactive A/S|IOI工作室|IO互动|IO互動
        Paradox Interactive|Paradox Development Studio|P社|悖论互动|悖論互動
        Creative Assembly|The Creative Assembly|创意组装|創意組裝
        Hello Games|Hello Games工作室
        Media Molecule|媒体分子|媒體分子
        Westwood Studios|西木工作室|西木头工作室|西木頭工作室
        Bullfrog Productions|牛蛙工作室|牛蛙制作|牛蛙製作
        Looking Glass Studios|Looking Glass Technologies|望远镜工作室|望遠鏡工作室
        Ensemble Studios|全效工作室
        LucasArts|Lucasfilm Games|卢卡斯艺术|盧卡斯藝術|卢卡斯影业游戏|盧卡斯影業遊戲
        Sierra On-Line|Sierra Entertainment|On-Line Systems|雪乐山|雪樂山
        Origin Systems|Origin Systems, Inc.|起源系统|起源系統
        MicroProse|MicroProse Software|微散文|微散文软件
        Codemasters|代码大师|代碼大師
        Team17|Team 17
        Frontier Developments|Frontier开发|Frontier開發
        Ninja Theory|忍者理论|忍者理論
        Warhorse Studios|Warhorse|战马工作室|戰馬工作室
        11 bit studios|11bit studios|11位工作室|十一位工作室
        Sandfall Interactive|Sandfall工作室
        Asobo Studio|Asobo工作室
        Quantic Dream|量子梦|量子夢|量子梦境|量子夢境
        Dontnod Entertainment|Don't Nod|Dontnod
        Crytek|Crytek工作室|克雷泰克
        Bohemia Interactive|波希米亚互动|波希米亞互動
        Amanita Design|阿曼尼塔设计|阿曼尼塔設計|蘑菇社
        Supercell|Supercell Oy|超级细胞|超級細胞
        Rovio Entertainment|Rovio|罗维奥|羅維奧
        Nexon|Nexon Games|奈克森|乐线|樂線|넥슨
        NCSoft|NCsoft Corporation|엔씨소프트
        Shift Up|ShiftUp|Shift Up工作室|시프트업
        Krafton|Krafton Inc.|魁匠团|魁匠團|크래프톤
        Neowiz|Neowiz Games|新游威兹|네오위즈
        Pearl Abyss|珍艾碧丝|珍艾碧絲|펄어비스
        """;

    internal const string CreatorRows = """
        Feng Ji|冯骥|馮驥
        Yang Qi|杨奇|楊奇
        Liang Qiwei|Soulframe Liang|梁其伟|梁其偉
        Yang Bing|Bing Yang|杨冰|楊冰
        Jenova Chen|Chen Xinghan|陈星汉|陳星漢
        Yao Zhuangxian|Yao Zhuang-Xian|姚壮宪|姚壯憲|姚仙
        Cai Minghong|Tsai Ming-Hung|蔡明宏
        Zhang Yijun|Chang Yi-Chun|张毅君|張毅君|工长君|工長君
        Xu Changlong|徐昌隆
        Guo Weiwei|郭炜炜|郭煒煒
        Hideo Kojima|Kojima Hideo|小岛秀夫|小島秀夫
        Hidetaka Miyazaki|Miyazaki Hidetaka|宫崎英高|宮崎英高
        Shigeru Miyamoto|Miyamoto Shigeru|宫本茂|宮本茂
        Satoru Iwata|Iwata Satoru|岩田聪|岩田聰|岩田聡
        Masahiro Sakurai|Sakurai Masahiro|樱井政博|櫻井政博|桜井政博
        Gunpei Yokoi|Gumpei Yokoi|Yokoi Gunpei|横井军平|橫井軍平|横井軍平
        Eiji Aonuma|Aonuma Eiji|青沼英二
        Hidemaro Fujibayashi|Fujibayashi Hidemaro|藤林秀麿
        Takashi Tezuka|Tezuka Takashi|手冢卓志|手塚卓志
        Yoshiaki Koizumi|Koizumi Yoshiaki|小泉欢晃|小泉歡晃|小泉歓晃
        Yoshio Sakamoto|Sakamoto Yoshio|坂本贺勇|坂本賀勇
        Satoshi Tajiri|Tajiri Satoshi|田尻智
        Junichi Masuda|Masuda Junichi|增田顺一|增田順一|増田順一
        Ken Sugimori|Sugimori Ken|杉森建
        Hironobu Sakaguchi|Sakaguchi Hironobu|坂口博信
        Yuji Horii|Yūji Horii|Horii Yuji|堀井雄二
        Tetsuya Nomura|Nomura Tetsuya|野村哲也
        Yoshinori Kitase|Kitase Yoshinori|北濑佳范|北瀨佳範|北瀬佳範
        Naoki Yoshida|Yoshida Naoki|吉田直树|吉田直樹|Yoshi-P|Yoshi P
        Yasumi Matsuno|Matsuno Yasumi|松野泰己
        Akitoshi Kawazu|Kawazu Akitoshi|河津秋敏
        Tetsuya Takahashi|Takahashi Tetsuya|高桥哲哉|高橋哲哉
        Yoko Taro|Taro Yoko|Yokoo Taro|横尾太郎|橫尾太郎|ヨコオタロウ
        Shinji Mikami|Mikami Shinji|三上真司
        Hideki Kamiya|Kamiya Hideki|神谷英树|神谷英樹
        Hideaki Itsuno|Itsuno Hideaki|伊津野英昭
        Toru Iwatani|Tōru Iwatani|Iwatani Toru|岩谷彻|岩谷徹
        Yoichi Erikawa|Erikawa Yoichi|Kou Shibusawa|Ko Shibusawa|襟川阳一|襟川陽一|涩泽光|澀澤光|シブサワ・コウ
        Ryozo Tsujimoto|Ryōzō Tsujimoto|Tsujimoto Ryozo|辻本良三
        Shu Takumi|Takumi Shu|巧舟
        Yoshinori Ono|Ono Yoshinori|小野义德|小野義德|小野義徳
        Keiji Inafune|Inafune Keiji|稻船敬二|稲船敬二
        Koji Igarashi|Kōji Igarashi|Igarashi Koji|五十岚孝司|五十嵐孝司|IGA
        Akira Yamaoka|Yamaoka Akira|山冈晃|山岡晃
        Keiichiro Toyama|Toyama Keiichiro|外山圭一郎
        Fumito Ueda|Ueda Fumito|上田文人
        Kazunori Yamauchi|Yamauchi Kazunori|山内一典|山內一典
        Yu Suzuki|Yū Suzuki|Suzuki Yu|铃木裕|鈴木裕
        Yuji Naka|Yūji Naka|Naka Yuji|中裕司
        Rieko Kodama|Kodama Rieko|小玉理惠子|小玉理恵子
        Toshihiro Nagoshi|Nagoshi Toshihiro|名越稔洋
        Masayoshi Yokoyama|Yokoyama Masayoshi|横山昌义|橫山昌義|横山昌義
        Kazutaka Kodaka|Kodaka Kazutaka|小高和刚|小高和剛
        Kotaro Uchikoshi|Kōtarō Uchikoshi|Uchikoshi Kotaro|打越钢太郎|打越鋼太郎
        Goichi Suda|Suda Goichi|须田刚一|須田剛一|Suda51|Suda 51
        Hidetaka Suehiro|Suehiro Hidetaka|末弘秀孝|SWERY65|SWERY
        Daisuke Ishiwatari|Ishiwatari Daisuke|石渡太辅|石渡太輔
        Katsuhiro Harada|Harada Katsuhiro|原田胜弘|原田勝弘
        Daisuke Amaya|Amaya Daisuke|天谷大辅|天谷大輔
        Jun'ya Ota|Junya Ota|Jun'ya Ōta|太田顺也|太田順也|ZUN
        Keita Takahashi|Takahashi Keita|高桥庆太|高橋慶太
        Hyung-Tae Kim|Kim Hyung-tae|Kim Hyung Tae|金亨泰|김형태
        Sid Meier|席德梅尔|席德梅爾|西德梅尔
        Will Wright|威尔赖特|威爾萊特|威尔莱特
        Peter Molyneux|彼得莫利纽克斯|彼得莫利紐克斯
        Todd Howard|托德霍华德|托德霍華德|陶德霍华德|陶德霍華德
        John Carmack|约翰卡马克|約翰卡馬克
        John Romero|约翰罗梅罗|約翰羅梅羅
        Brenda Romero|Brenda Brathwaite|布兰达罗梅罗|布蘭達羅梅羅
        Gabe Newell|GabeN|加布纽维尔|加布紐維爾|盖布纽维尔|蓋布紐維爾|G胖
        Amy Hennig|艾米亨尼格|艾米亨妮格|艾美亨尼格
        Ken Levine|肯莱文|肯萊文
        Tim Schafer|蒂姆谢弗|蒂姆謝弗|提姆谢弗|提姆謝弗
        Ron Gilbert|罗恩吉尔伯特|羅恩吉爾伯特
        Jordan Mechner|乔丹梅赫纳|喬丹梅赫納
        Roberta Williams|罗伯塔威廉姆斯|羅伯塔威廉姆斯
        Ken Williams|肯威廉姆斯|肯威廉斯
        Richard Garriott|Lord British|理查德加里奥特|理查德加里奧特
        Warren Spector|沃伦斯佩克特|沃倫斯佩克特|华伦斯佩克特
        Chris Roberts|克里斯罗伯茨|克里斯羅伯茨
        David Jaffe|大卫贾菲|大衛賈菲
        Cory Barlog|科里巴洛格|科里巴洛克|科里巴羅格
        Neil Druckmann|尼尔德鲁克曼|尼爾德魯克曼|尼尔德拉克曼
        Bruce Straley|布鲁斯斯特雷利|布魯斯斯特雷利
        Sam Lake|Sami Järvi|Sami Jarvi|山姆莱克|山姆萊克
        Swen Vincke|斯温文克|斯文文克|斯温温克|斯溫文克
        Raphaël Colantonio|Raphael Colantonio|拉斐尔科兰托尼奥|拉斐爾科蘭托尼奧
        Harvey Smith|哈维史密斯|哈維史密斯
        Josh Sawyer|J. E. Sawyer|乔什索耶|喬什索耶
        Chris Avellone|克里斯阿瓦隆|克里斯艾维隆|克里斯艾維隆
        Tim Cain|蒂姆凯恩|提姆凱恩
        Mike Morhaime|迈克莫汉|迈克莫海姆|麥克莫漢
        Chris Metzen|克里斯梅森|克里斯梅岑
        David Brevik|大卫布雷维克|大衛布雷維克
        Jeff Kaplan|杰夫卡普兰|傑夫卡普蘭
        Ed Boon|爱德布恩|艾德布恩
        John Tobias|约翰托比亚斯|約翰托比亞斯
        Alexey Pajitnov|Alexei Pajitnov|阿列克谢帕基特诺夫|阿列克謝帕基特諾夫|阿列克谢帕吉特诺夫|Алексей Пажитнов
        David Braben|大卫布拉本|大衛布拉本
        Ian Bell|伊恩贝尔|伊恩貝爾
        David Jones|戴维琼斯|大卫琼斯|大衛瓊斯
        David Cage|大卫凯奇|大衛凱奇
        Guillaume Broche|纪尧姆布罗什|紀堯姆布羅什
        Michel Ancel|米歇尔安塞尔|米歇爾安塞爾
        Patrice Désilets|Patrice Desilets|帕特里斯德西莱|帕特里斯德西萊
        Dan Houser|丹豪瑟|丹豪泽|丹豪澤
        Sam Houser|山姆豪瑟|萨姆豪泽|薩姆豪澤
        Julian Gollop|朱利安戈洛普|朱利安高洛普
        Toby Fox|托比福克斯
        Eric Barone|ConcernedApe|埃里克巴隆|埃里克巴罗内|埃里克巴羅內
        Markus Persson|Markus Alexej Persson|Notch|马库斯佩尔松|馬庫斯佩爾松
        Edmund McMillen|埃德蒙麦克米伦|埃德蒙麥克米倫
        Jonathan Blow|乔纳森布洛|喬納森布洛
        Jason Rohrer|杰森罗勒|傑森羅勒|杰森罗雷尔
        Lucas Pope|卢卡斯波普|盧卡斯波普
        Derek Yu|德里克余
        Terry Cavanagh|特里卡瓦纳|特里卡瓦納
        Maddy Thorson|玛迪索尔森|瑪迪索爾森
        Tom Happ|Thomas Happ|托马斯哈普|托馬斯哈普
        Rami Ismail|拉米伊斯梅尔|拉米伊斯梅爾
        Brendan Greene|PlayerUnknown|布伦丹格林|布倫丹格林
        Greg Kasavin|格雷格卡萨文|格雷格卡薩文
        Sean Murray|肖恩默里|肖恩穆雷
        Kim Swift|金斯威夫特
        Kellee Santiago|凯莉圣地亚哥|凱莉聖地亞哥
        """;
}
