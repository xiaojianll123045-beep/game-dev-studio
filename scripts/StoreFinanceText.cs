internal static class StoreFinanceText
{
    internal static string Operations => Loc.CurrentLangCode switch
    {
        "ko" => "재무 관리",
        "ru" => "Финансовые операции",
        "it" => "Operazioni finanziarie",
        "el" => "Οικονομικές πράξεις",
        "es_ES" or "es_419" => "Gestión financiera",
        "fr" => "Gestion financière",
        _ => Loc.Tr("fin.finance_ops")
    };

    internal static string Restructuring => Loc.CurrentLangCode switch
    {
        "en" => "Debt restructuring",
        "zh" => "债务重组",
        "zh_TW" => "債務重組",
        "ja" => "債務再編",
        "ko" => "채무 조정",
        "ru" => "Реструктуризация долга",
        "fr" => "Restructuration de la dette",
        "de" => "Umschuldung",
        "es_ES" => "Reestructuración de deuda",
        "es_419" => "Reestructuración de deuda",
        "pt_BR" => "Reestruturação da dívida",
        "pt_PT" => "Reestruturação da dívida",
        "it" => "Ristrutturazione del debito",
        "nl" => "Schuldherstructurering",
        "pl" => "Restrukturyzacja zadłużenia",
        "uk" => "Реструктуризація боргу",
        "cs" => "Restrukturalizace dluhu",
        "bg" => "Преструктуриране на дълга",
        "ro" => "Restructurarea datoriei",
        "hu" => "Adósságátütemezés",
        "sv" => "Skuldomstrukturering",
        "nb" => "Gjeldsrestrukturering",
        "da" => "Gældsomlægning",
        "fi" => "Velkajärjestely",
        "ar" => "إعادة هيكلة الديون",
        "el" => "Αναδιάρθρωση χρέους",
        "tr" => "Borç yapılandırması",
        "id" => "Restrukturisasi utang",
        "ms" => "Penstrukturan semula hutang",
        "th" => "ปรับโครงสร้างหนี้",
        "vi" => "Cơ cấu lại nợ",
        "lzh" => "更定債約",
        "meow" => "Meow meow",
        "meow_zh" => "喵喵",
        "meow_ja" => "にゃにゃ",
        _ => Loc.Tr("industry.competition.restructuring")
    };

    internal static string CashTotals => Loc.CurrentLangCode switch
    {
        "ja" => "該当取引 {0:N0} · 入金 ¥{1:N0} · 出金 ¥{2:N0} · 現金純増減 ¥{3:N0}",
        "ko" => "거래 건수 {0:N0} · 입금 ¥{1:N0} · 출금 ¥{2:N0} · 현금 순증감 ¥{3:N0}",
        "ru" => "Операций {0:N0} · Приход ¥{1:N0} · Расход ¥{2:N0} · Итого ¥{3:N0}",
        "fr" => "Opérations {0:N0} · Entrées ¥{1:N0} · Sorties ¥{2:N0} · Variation nette ¥{3:N0}",
        "de" => "Buchungen {0:N0} · Zuflüsse ¥{1:N0} · Abflüsse ¥{2:N0} · Netto ¥{3:N0}",
        "es_ES" or "es_419" => "Operaciones {0:N0} · Entradas ¥{1:N0} · Salidas ¥{2:N0} · Flujo neto ¥{3:N0}",
        "pt_PT" or "pt_BR" => "Transações {0:N0} · Entradas ¥{1:N0} · Saídas ¥{2:N0} · Fluxo líquido ¥{3:N0}",
        "it" => "Movimenti {0:N0} · Entrate ¥{1:N0} · Uscite ¥{2:N0} · Flusso netto ¥{3:N0}",
        "nl" => "Transacties {0:N0} · Ontvangsten ¥{1:N0} · Uitgaven ¥{2:N0} · Nettomutatie ¥{3:N0}",
        "uk" => "Операцій {0:N0} · Надходження ¥{1:N0} · Витрати ¥{2:N0} · Чиста зміна ¥{3:N0}",
        "cs" => "Transakce {0:N0} · Příjmy ¥{1:N0} · Výdaje ¥{2:N0} · Čistá změna ¥{3:N0}",
        "ro" => "Tranzacții {0:N0} · Încasări ¥{1:N0} · Plăți ¥{2:N0} · Flux net ¥{3:N0}",
        "hu" => "Tételek {0:N0} · Bevétel ¥{1:N0} · Kiadás ¥{2:N0} · Nettó változás ¥{3:N0}",
        "ar" => "عدد المعاملات {0:N0} · المقبوضات ¥{1:N0} · المدفوعات ¥{2:N0} · صافي التغير ¥{3:N0}",
        "el" => "Συναλλαγές {0:N0} · Εισπράξεις ¥{1:N0} · Πληρωμές ¥{2:N0} · Καθαρή μεταβολή ¥{3:N0}",
        _ => Loc.Tr("cashbook.filtered_totals")
    };

    internal static string Production => Loc.CurrentLangCode switch
    {
        "ru" => "Процесс разработки",
        _ => Loc.Tr("legacy.branch.production")
    };

    internal static string ProductionBonus => Loc.CurrentLangCode switch
    {
        "ru" => "Производительность разработки +{0}%",
        "ja" => "開発効率 +{0}%",
        "ko" => "개발 생산성 +{0}%",
        "es_ES" or "es_419" => "Productividad del desarrollo +{0} %",
        "cs" => "Produktivita vývoje +{0} %",
        "el" => "Παραγωγικότητα ανάπτυξης +{0}%",
        "nl" => "Ontwikkelproductiviteit +{0}%",
        _ => Loc.Tr("legacy.branch.production.bonus")
    };

    internal static string RecordShop => Loc.CurrentLangCode switch
    {
        "de" => "Plattenladen",
        "tr" => "Plak dükkânı",
        "pt_BR" => "Loja de discos",
        "uk" => "Крамниця платівок",
        "ro" => "Magazin de discuri",
        "ar" => "متجر الأسطوانات",
        _ => Loc.UiText("唱片店", "Record shop")
    };

    internal static string Collection => Loc.CurrentLangCode switch
    {
        "ru" => "Коллекция пластинок",
        "fr" => "Collection de disques",
        "de" => "Plattensammlung",
        "pt_PT" => "Coleção de discos",
        "pt_BR" => "Coleção de discos",
        "uk" => "Колекція платівок",
        "cs" => "Sbírka desek",
        "hu" => "Lemezgyűjtemény",
        "ar" => "مجموعة الأسطوانات",
        "tr" => "Plak koleksiyonu",
        _ => Loc.UiText("唱片收藏", "The record collection")
    };

    internal static string DrawRecord => Loc.CurrentLangCode switch
    {
        "ja" => "レコードを引く · ¥10,000,000",
        "ko" => "음반 뽑기 · ¥10,000,000",
        "fr" => "Tirer un disque · ¥10,000,000",
        "de" => "Platte ziehen · ¥10,000,000",
        "it" => "Pesca un disco · ¥10,000,000",
        "nl" => "Trek een plaat · ¥10,000,000",
        "pl" => "Wylosuj płytę · ¥10,000,000",
        "uk" => "Витягнути платівку · ¥10,000,000",
        "cs" => "Vylosovat desku · ¥10,000,000",
        "ro" => "Trage un disc · ¥10,000,000",
        "hu" => "Lemez húzása · ¥10,000,000",
        "ar" => "اسحب أسطوانة · ¥10,000,000",
        "el" => "Κλήρωση δίσκου · ¥10,000,000",
        "tr" => "Plak çek · ¥10,000,000",
        _ => Loc.UiText("抽唱片 · ¥10,000,000", "Draw a record · ¥10,000,000")
    };

    internal static string Ready => Loc.CurrentLangCode switch
    {
        "ja" => "レコードを引けます",
        "ko" => "음반을 뽑을 수 있습니다",
        "ru" => "Можно вытянуть пластинку",
        "fr" => "Vous pouvez tirer un disque",
        "es_ES" or "es_419" => "Ya puedes sacar un disco",
        "it" => "Puoi pescare un disco",
        "hu" => "Húzhatsz egy lemezt",
        "ar" => "يمكنك الآن سحب أسطوانة",
        _ => Loc.UiText("等待你抽取唱片", "Ready for your pick")
    };

    internal static string Waiting => Loc.CurrentLangCode switch
    {
        "ja" => "AIの対戦相手が待機中です",
        "ko" => "AI 상대가 기다리고 있습니다",
        "fr" => "L’adversaire contrôlé par l’IA attend",
        "de" => "Der KI-Gegner wartet",
        "es_ES" or "es_419" => "El rival controlado por la IA está esperando",
        "pt_BR" or "pt_PT" => "O adversário controlado pela IA está à espera",
        "it" => "L’avversario controllato dall’IA è in attesa",
        "uk" => "Суперник під керуванням ШІ чекає",
        "hu" => "A gépi ellenfél várakozik",
        "ar" => "الخصم الذي يتحكم فيه الذكاء الاصطناعي ينتظر",
        "tr" => "Yapay zekâ rakibin bekliyor",
        _ => Loc.UiText("AI 对手等待中", "AI rival on standby")
    };

    internal static string RecordRules => Loc.CurrentLangCode switch
    {
        "ja" => "1回 ¥10,000,000。あなた、AIの順にレコードを1枚ずつ引きます。全2曲の出現率は各50%で、同じ曲が出ることもあります。新しい曲はメインメニューで選べます。",
        "ko" => "한 판에 ¥10,000,000입니다. 먼저 내가, 그다음 AI 상대가 음반을 한 장씩 뽑습니다. 두 곡의 확률은 각각 50%이며 중복될 수 있습니다. 새로 얻은 곡은 메인 메뉴에서 선택할 수 있습니다.",
        "ru" => "Раунд стоит ¥10,000,000. Сначала вы тянете пластинку, затем соперник под управлением ИИ. Шанс получить каждую из двух пластинок — 50%. Возможны повторы. Новые композиции можно выбрать в главном меню.",
        "de" => "Eine Runde kostet ¥10.000.000. Erst ziehst du eine Platte, dann dein KI-Gegner. Beide Platten haben je 50 % Chance. Du kannst dieselbe Platte mehrfach ziehen. Neue Titel kannst du im Hauptmenü auswählen.",
        "es_ES" or "es_419" => "Cada ronda cuesta ¥10.000.000. Primero sacas un disco y luego lo hace tu rival controlado por la IA. Cada disco tiene un 50 % de probabilidad de salir. Pueden repetirse. Cada canción nueva se puede elegir en el menú principal.",
        "it" => "Ogni turno costa ¥10.000.000. Prima peschi un disco tu, poi il tuo avversario controllato dall’IA. I due dischi hanno il 50% di probabilità ciascuno. Sono possibili doppioni. Puoi scegliere i nuovi brani nel menu principale.",
        "nl" => "Een ronde kost ¥10.000.000. Eerst trek jij een plaat, daarna je computergestuurde tegenstander. Beide platen hebben elk 50% kans. Je kunt dezelfde plaat vaker trekken. Nieuwe nummers kun je kiezen in het hoofdmenu.",
        "pl" => "Runda kosztuje ¥10 000 000. Najpierw losujesz płytę ty, potem rywal sterowany przez SI. Każda z dwóch płyt ma 50% szans. Płyty mogą się powtarzać. Nowe utwory możesz wybrać w menu głównym.",
        "uk" => "Раунд коштує ¥10 000 000. Спершу ви тягнете платівку, потім суперник під керуванням ШІ. Шанс отримати кожну з двох платівок — 50%. Можливі повтори. Нові композиції можна вибрати в головному меню.",
        "cs" => "Kolo stojí ¥10 000 000. Nejdřív si desku vylosujete vy, potom počítačový soupeř. Obě desky mají šanci 50 %. Můžete získat i stejnou desku vícekrát. Novou skladbu si můžete zvolit v hlavní nabídce.",
        "ro" => "O rundă costă ¥10.000.000. Întâi tragi tu un disc, apoi adversarul controlat de IA. Fiecare dintre cele două discuri are o șansă de 50%. Sunt posibile dubluri. Poți selecta noile piese în meniul principal.",
        "hu" => "Egy kör ára ¥10 000 000. Először te húzol egy lemezt, aztán a gépi ellenfél. Mindkét lemez esélye 50%. Ugyanazt többször is kihúzhatod. Az új zenéket a főmenüben választhatod ki.",
        "ar" => "تكلفة الجولة ¥10,000,000. تسحب أسطوانة أولًا، ثم يسحب خصمك الذي يتحكم فيه الذكاء الاصطناعي أسطوانة. احتمال سحب كل من الأسطوانتين 50%، وقد تتكرر الأسطوانة. يمكنك اختيار المقطوعات الجديدة في القائمة الرئيسية.",
        "fr" => "Chaque tour coûte ¥10 000 000. Vous tirez un disque, puis l’IA en tire un. Chaque disque a 50 % de chances de sortir. Les doublons sont possibles. Chaque nouveau morceau devient disponible dans le menu principal.",
        _ => Loc.UiText("每轮 ¥10,000,000。你先抽一张，AI 对手随后抽一张。两首各有 50% 概率，可重复。抽到新曲就能在主菜单换歌。", "¥10,000,000 per round. Pick a record, then your AI rival picks one. Each of the two records has a 50% chance. Duplicates are possible. Every new record unlocks its menu theme.")
    };

    internal static string RecordAccount => Loc.CurrentLangCode switch
    {
        "ja" => "会社資金 ¥{0:N0} · コレクション {1}/{2} · 対戦相手 {3}/{4}",
        "ko" => "회사 자금 ¥{0:N0} · 수집한 음반 {1}/{2} · 상대 {3}/{4}",
        "fr" => "Fonds ¥{0:N0} · Collection {1}/{2} · Adversaire {3}/{4}",
        "es_ES" or "es_419" => "Fondos ¥{0:N0} · Colección {1}/{2} · Rival {3}/{4}",
        "it" => "Fondi ¥{0:N0} · Collezione {1}/{2} · Avversario {3}/{4}",
        "nl" => "Saldo ¥{0:N0} · Collectie {1}/{2} · Tegenstander {3}/{4}",
        "pl" => "Środki firmy ¥{0:N0} · Kolekcja {1}/{2} · Rywal {3}/{4}",
        "hu" => "Céges pénz ¥{0:N0} · Gyűjtemény {1}/{2} · Ellenfél {3}/{4}",
        "tr" => "Şirket bütçesi ¥{0:N0} · Koleksiyon {1}/{2} · Rakip {3}/{4}",
        "ar" => "أموال الشركة ¥{0:N0} · المجموعة {1}/{2} · الخصم {3}/{4}",
        "el" => "Ταμείο ¥{0:N0} · Συλλογή {1}/{2} · Αντίπαλος {3}/{4}",
        _ => null
    };

}
