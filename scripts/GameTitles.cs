using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

internal static class GameTitles
{
    internal const int MaxProjectNameLength = 60;

    // Godot LineEdit counts Unicode code points. Also keep combined characters intact when shortening generated titles.
    internal static string LimitName(string name, int limit = MaxProjectNameLength)
    {
        if (string.IsNullOrEmpty(name) || name.Length <= limit) return name;
        int end = 0;
        while (end < name.Length && limit > 0)
        {
            var element = name.AsSpan(end, StringInfo.GetNextTextElementLength(name.AsSpan(end)));
            foreach (var rune in element.EnumerateRunes())
                if (--limit < 0) return name[..end];
            end += element.Length;
        }
        return name[..end];
    }

    internal static string EditionName(string source, string suffix)
    {
        string frame = Loc.TrF("development.post.project_name", "", suffix);
        int room = MaxProjectNameLength - frame.EnumerateRunes().Count();
        string stem = LimitName(source, Math.Max(0, room));
        if (stem != source && room > 0) stem = LimitName(source, room - 1) + "…";
        return LimitName(Loc.TrF("development.post.project_name", stem, suffix));
    }

    internal static string DisplayName(GameProject project)
    {
        string title = project.Name ?? "";
        if (project.PostRelease == PostReleaseType.GameOfTheYear && project.BaseProject is {} original)
            return EditionName(LegacyDisplayName(original), Loc.Tr("industry.catalogue.goty"));
        var stem = project;
        // Only unwrap complete generated names. A custom edition can itself be the stem of later editions.
        while (stem.PostRelease is PostReleaseType.Remaster or PostReleaseType.Port &&
            stem.BaseProject is { } parent && MatchesEditionName(stem, parent.Name))
            stem = parent;

        string baseTitle = LegacyDisplayName(stem);
        if (stem == project) return baseTitle;
        if (baseTitle == stem.Name && stem == project.BaseProject && LimitName(title) == title) return title;
        return EditionName(baseTitle, EditionSuffix(project, Loc.CurrentLang));
    }

    // Older builds filled a blank name with the genre and the first four hex digits of a GUID.
    // Keep the stored title intact because older saves use it to link releases and events.
    private static string LegacyDisplayName(GameProject project)
    {
        string title = project.Name ?? "";
        if (title.Length < 5 || project.ReleaseEvidence is { FromPlanning: true, RandomTitle: false }) return title;
        var suffix = title.AsSpan(title.Length - 4);
        if (suffix.IndexOfAnyExcept("0123456789abcdef".AsSpan()) >= 0) return title;
        for (int language = 0; language < Loc.LangNames.Length; language++)
        {
            string genre = Loc.TrForLanguage(language, $"genre.{project.Genre}");
            if (title != Loc.FormatForLanguage(language, "devpop.proj_name", genre, suffix.ToString())) continue;
            int seed = Convert.ToInt32(suffix.ToString(), 16) + ((int)project.Genre << 16);
            return LimitName(Generate(project.Theme, new Random(seed), language));
        }
        return title;
    }

    private static bool MatchesEditionName(GameProject edition, string parentName)
    {
        if (string.IsNullOrEmpty(parentName) || edition.Name == null || edition.Name.Length <= parentName.Length) return false;
        for (int lang = 0; lang < Loc.LangNames.Length; lang++)
            if (edition.Name == Loc.FormatForLanguage(lang, "development.post.project_name", parentName, EditionSuffix(edition, lang)))
                return true;
        return false;
    }

    private static string EditionSuffix(GameProject edition, int lang) => edition.PostRelease == PostReleaseType.Port
        ? Loc.FormatForLanguage(lang, "dev.port_suffix", edition.PlatformTarget?.Name ?? Loc.TrForLanguage(lang, $"plat.{edition.Platform}"))
        : Loc.TrForLanguage(lang, "development.post.remaster");

    private readonly record struct Phrase(string Chinese, string English);

    private static Phrase[] Phrases(string chinese, string english)
    {
        var zh = chinese.Split('|');
        var en = english.Split('|');
        if (zh.Length != en.Length) throw new ArgumentException("The title vocabulary must have both translations.");
        var result = new Phrase[zh.Length];
        for (int i = 0; i < zh.Length; i++) result[i] = new(zh[i], en[i]);
        return result;
    }

    private static readonly Phrase[] Settings = Phrases(
        "荒原|旧城|长街|远山|群岛|灰港|边界|大桥|回廊|地平线|长夜|石门|钟楼|雾海|旅店|车站|码头|灯塔|雪线|城墙|废墟|花园|矿井|深井|观测站|高塔|北境|驿站|航线|墓园|营地|岬角|天台|舞台|原野|山谷|广场|窄巷|河口|壁炉|雨棚|天幕|哨所|峡湾|剧院|檐下|主街|密室",
        "Badlands|Old Town|Long Avenue|Distant Hills|Isles|Grey Harbor|Border|Great Bridge|Gallery|Horizon|Long Night|Stone Gate|Clocktower|Fogbank|Inn|Railway Station|Docks|Lighthouse|Snowline|City Walls|Ruins|Gardens|Mine|Deep Well|Observatory|High Tower|Northlands|Waystation|Sea Route|Graveyard|Camp|Headland|Rooftop|Stage|Open Fields|Valley|Town Square|Narrow Lane|Estuary|Hearth|Shelter|Canopy|Outpost|Fjord|Theater|Eaves|Main Street|Locked Room");

    private static readonly Phrase[] Adjectives = Phrases(
        "迷途|沉默|褪色|最后的|未眠的|流浪|陌生|遗忘|破碎|潮湿|遥远|逆流|复写|未寄出的|无名|秘密|赤色|蓝色|夜行|倒转|第七|半透明|缓慢|燃烧|隐秘|迟来的|百年|微光|冬日|雨中|晚来的|终点的|地下|潮汐|空白|备用|深夜|失落|冰封|上锁的|过期的|无人认领的|被淹没的|悄然消失的|偏离轨道的|无人知晓的|灰色|镀金",
        "Wayward|Silent|Faded|Final|Sleepless|Wandering|Unfamiliar|Forgotten|Broken|Rain-Soaked|Distant|Upstream|Copied|Unsent|Nameless|Secret|Crimson|Blue|Nightbound|Inverted|Seventh|Translucent|Slow|Burning|Hidden|Belated|Century-Old|Dim|Wintry|Drenched|Late|Terminal|Underground|Tidal|Blank|Spare|Midnight|Lost|Frozen|Locked|Expired|Unclaimed|Sunken|Vanishing|Off-Course|Unknown|Grey|Gilded");

    private static readonly Phrase[] Events = Phrases(
        "黎明|晚潮|远行|重逢|告别|来信|回声|誓约|停电|长眠|孤旅|重启|预兆|失序|归来|失踪|复苏|低语|迷航|启航|密谈|初雪|倒计时|复刻|断章|交错|微雨|隔岸|余烬|天明|回望|未完|返航|封存|逆转|暮色|回顾|留声|梦醒|雨季|换班|失约|出走|消磁|夜航|断讯|苏醒|开幕",
        "Dawn|Evening Tide|Departure|Reunion|Farewell|Letters|Echoes|Oath|Blackout|Long Sleep|Solitude|Restart|Omen|Disorder|Homecoming|Disappearance|Revival|Whispers|Lost Course|Setting Sail|Private Talks|First Snow|Countdown|Reprise|Fragments|Crossings|Drizzle|Far Shore|Embers|Daybreak|Retrospect|Unfinished Business|Return Voyage|Sealed Record|Reversal|Dusk|Remembrance|Recordings|Waking Dream|Rainy Season|Shift Change|Broken Promise|Walkout|Memory Wipe|Night Flight|Signal Loss|Awakening|Opening Night");

    private static readonly Phrase[] Anchors = Phrases(
        "月冠|魔像|龙碑|秘林|星核|跃迁门|仿生人|零号舱|旧磁带|便签|通勤车|收音机|古道|王印|商队|铜简|避难所|净水站|尘暴|空罐头|霓虹|黑芯片|义体|数据巷|黄铜|阀轮|蒸汽钟|飞空艇|鬼灯|空屋|脚步声|黑窗|笑场|误会|替身|罐头笑声|红线|手写信|旧照片|两封信|前线|岗哨|军号|和约|密钥|暗室|线索|不在场证明|黑板|校铃|走廊|放学路|群星图|神谕|石守卫|天火|边城|马鞍|列车|决斗场|脉冲星|轨道|月背|救生舱|手里剑|纸门|影步|忍书|藏宝图|海怪|断桅|无旗舰|怀表|长手套|煤烟|花窗|潮沟|潜水钟|磷光|海床|地穴|翻板|宝匣|守门人|茶水间|工牌|会议室|打卡机",
        "Moon Crown|Golem|Dragonstone|Enchanted Wood|Star Core|Jump Gate|Synthetic|Chamber Zero|Cassette|Note|Commuter Train|Radio|Ancient Road|Royal Seal|Caravan|Bronze Tablet|Shelter|Water Station|Dust Storm|Empty Tin|Neon|Black Chip|Prosthetic|Data Alley|Brass|Valve Wheel|Steam Clock|Airship|Ghost Lamp|Empty House|Footsteps|Dark Window|Bloopers|Misunderstanding|Stand-In|Laugh Track|Red Thread|Handwritten Letter|Old Photograph|Two Letters|Frontline|Sentry Post|Bugle|Truce|Cipher|Darkroom|Clue|Alibi|Blackboard|School Bell|Corridor|Road Home|Star Chart|Oracle|Stone Guardian|Heavenfire|Frontier Town|Saddle|Train|Dueling Ground|Pulsar|Orbit|Far Side|Lifeboat|Shuriken|Paper Door|Shadow Step|Secret Scroll|Treasure Map|Sea Monster|Broken Mast|Flagless Ship|Pocket Watch|Long Gloves|Coal Smoke|Stained Glass|Tidal Trench|Diving Bell|Phosphorescence|Seabed|Catacomb|Trapdoor|Treasure Chest|Gatekeeper|Break Room|Name Badge|Meeting Room|Time Clock");

    // Four anchors per theme, in the same order as the bilingual vocabulary above.
    private static readonly string[] RussianAnchors = ("Лунная корона|Голем|Камень дракона|Зачарованный лес|Звёздное ядро|Врата перехода|Андроид|Нулевой отсек|Кассета|Записка|Электричка|Радио|Древняя дорога|Королевская печать|Караван|Бронзовая табличка|Убежище|Водокачка|Пыльная буря|Пустая банка|Неон|Чёрный чип|Протез|Переулок данных|Латунь|Вентиль|Паровые часы|Дирижабль|Призрачный фонарь|Пустой дом|Шаги|Тёмное окно|Неудачный дубль|Недоразумение|Дублёр|Закадровый смех|Красная нить|Письмо от руки|Старый снимок|Два письма|Передовая|Часовой|Горн|Перемирие|Шифр|Тёмная комната|Улика|Алиби|Школьная доска|Звонок|Коридор|Дорога домой|Звёздная карта|Оракул|Каменный страж|Небесный огонь|Пограничный город|Седло|Поезд|Место дуэли|Пульсар|Орбита|Обратная сторона Луны|Спасательная шлюпка|Сюрикен|Бумажная дверь|Шаг тени|Тайный свиток|Карта сокровищ|Морское чудовище|Сломанная мачта|Корабль без флага|Карманные часы|Длинные перчатки|Угольный дым|Витраж|Подводный жёлоб|Водолазный колокол|Холодное свечение|Морское дно|Катакомбы|Потайной люк|Сундук с сокровищами|Привратник|Комната отдыха|Пропуск|Переговорная|Табельные часы").Split('|');
    private static readonly string[] RussianEvents = "Рассвет|Возвращение|Последнее письмо|Сигнал|Тихий разговор|Первая встреча|Обратный отсчёт|Первый снег|Потерянный след|Пересменка|Клятва|Пробуждение|Ночной рейс|Отключение связи|Прощание|Тревога".Split('|');
    private static readonly string[] RussianPlaces = "у маяка|за горизонтом|на краю света|в старом порту|у каменных ворот|на севере|среди руин|в тумане|на переправе|в саду|под мостом|за стеной|на станции|за перевалом|на рассвете|в долине".Split('|');

    private static readonly Regex LegacyTail = new(
        @"^(?:大作|代表作|跟风作|蓝海作|狙击作| Blockbuster | Copycat | Niche | Sniper | #)[A-Za-z ]*[0-9a-f]{3,4}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static string Generate(GameTheme theme, Random random = null, int? language = null)
    {
        random ??= Random.Shared;
        int lang = language ?? Loc.CurrentLang;
        bool chinese = lang == 0;
        int themeIndex = Math.Clamp((int)theme, 0, Anchors.Length / 4 - 1);
        int anchorIndex = themeIndex * 4 + random.Next(4);
        if (lang == 2)
        {
            string subject = RussianAnchors[anchorIndex];
            string action = RussianEvents[random.Next(RussianEvents.Length)];
            string place = RussianPlaces[random.Next(RussianPlaces.Length)];
            return $"{subject}: {action} {place}";
        }
        var anchor = Anchors[anchorIndex];
        var setting = Settings[random.Next(Settings.Length)];
        var adjective = Adjectives[random.Next(Adjectives.Length)];
        var moment = Events[random.Next(Events.Length)];
        string Title(FormattableString template) => string.Format(Loc.Inline(lang, template.Format),
            template.GetArguments().Select(part => Loc.Inline(lang, (string)part)).ToArray());
        return (chinese, random.Next(6)) switch
        {
            (true, 0) => $"{adjective.Chinese}{anchor.Chinese}：{setting.Chinese}{moment.Chinese}",
            (true, 1) => $"{setting.Chinese}{moment.Chinese}录：{adjective.Chinese}{anchor.Chinese}",
            (true, 2) => $"{anchor.Chinese}{moment.Chinese}：{adjective.Chinese}{setting.Chinese}",
            (true, 3) => $"{setting.Chinese}{moment.Chinese}：{adjective.Chinese}{anchor.Chinese}",
            (true, 4) => $"{adjective.Chinese}{anchor.Chinese}{moment.Chinese}",
            (true, _) => $"{anchor.Chinese}与{setting.Chinese}{moment.Chinese}",
            (false, 0) => Title($"{adjective.English} {anchor.English}: {moment.English} at the {setting.English}"),
            (false, 1) => Title($"The {adjective.English} {anchor.English} of the {setting.English}: {moment.English}"),
            (false, 2) => Title($"{anchor.English}: {moment.English} beyond the {adjective.English} {setting.English}"),
            (false, 3) => Title($"{moment.English} at the {setting.English}: {adjective.English} {anchor.English}"),
            (false, 4) => Title($"{moment.English} of the {adjective.English} {anchor.English}"),
            _ => Title($"{moment.English} at the {setting.English} — {anchor.English}")
        };
    }

    internal static string Unique(GameTheme theme, HashSet<string> used, Random random = null, int? language = null)
    {
        const int randomAttempts = 128;
        string title = "";
        for (int attempt = 0; attempt < randomAttempts; attempt++)
        {
            title = LimitName(Generate(theme, random, language));
            if (used.Add(title)) return title;
        }

        // Distinct ASCII suffixes guarantee a free name within one more attempt than the number in use.
        long maxSerial = (long)used.Count + 1;
        for (long serial = 1; serial <= maxSerial; serial++)
        {
            string suffix = " (" + serial.ToString(CultureInfo.InvariantCulture) + ")";
            string candidate = LimitName(title, MaxProjectNameLength - suffix.Length) + suffix;
            if (used.Add(candidate)) return candidate;
        }

        throw new InvalidOperationException("Could not reserve a unique game title.");
    }

    internal static string RepairLegacy(string title, string studio, int? language = null)
    {
        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(studio) ||
            !title.StartsWith(studio, StringComparison.Ordinal) || !LegacyTail.IsMatch(title[studio.Length..]))
            return title;

        // A saved announcement and its release use the same replacement title.
        uint hash = 2166136261;
        foreach (char c in title) hash = unchecked((hash ^ c) * 16777619);
        int detectedLanguage = title[studio.Length] == ' ' ? 1 : 0;
        return Generate((GameTheme)(hash % (Anchors.Length / 4)), new Random((int)hash), language ?? detectedLanguage);
    }
}
