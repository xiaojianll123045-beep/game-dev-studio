using System.Collections.Generic;

internal static class StoreprodText
{
    internal sealed record Labels(
        string GarageTerminal, string Permit, string SelfManage, string Quality, string Bugs, string ExtraCap,
        string AllowOutsource, string InHouse, string Forecast, string Shortfall, string Schedule, string Waiting, string Spent);

    private static readonly Dictionary<string, Labels> Rows = new()
    {
        ["en"] = new("Garage development terminal", "Producer delegation", "Manage development and release yourself", "Quality", "Bugs", "Extra budget cap", "Allow outsourced planning", "In-house planning only", "Projected minimum balance after signing", "Funding gap", "Release in months (0 = when ready)", "The producer will assign the next available team.", "Spent {0} excluding pay · 0 = release when ready"),
        ["zh"] = new("车库开发终端", "制作人授权", "自行管理开发和发行", "质量", "缺陷", "追加总上限", "允许外包策划", "不外包策划", "签约后预计最低余额", "存在资金缺口", "档期（月后，0 即发）", "等待空闲团队，制作人将自动派队。", "已用 {0} · 不含工资 · 档期 0 为成熟即发"),
        ["zh_TW"] = new("車庫開發終端", "製作人授權", "自行管理開發與發行", "品質", "錯誤", "追加總上限", "允許外包企劃", "不外包企劃", "簽約後預估最低餘額", "資金不足", "檔期（月後，0 即發）", "等待空閒團隊，製作人將自動指派。", "已用 {0} · 不含薪資 · 檔期 0 為完成即發行"),
        ["ja"] = new("ガレージの開発端末", "プロデューサーへの委任", "開発と発売を自分で管理", "品質", "バグ", "追加予算の上限", "企画の外注を許可", "企画は社内のみ", "契約後の予想最低残高", "資金不足", "発売までの月数（0で完成次第）", "チームが空き次第、プロデューサーが自動で割り当てます。", "使用額 {0}（給与を除く）· 0なら完成次第発売"),
        ["ko"] = new("차고 개발 단말기", "프로듀서 권한 위임", "개발 및 출시 직접 관리", "품질", "버그", "추가 예산 한도", "기획 외주 허용", "내부 기획만", "계약 후 예상 최저 잔액", "자금 부족", "출시까지 개월 수(0은 완성 즉시)", "여유 팀이 생기면 프로듀서가 자동으로 배정합니다.", "사용액 {0} · 급여 제외 · 0은 완성 즉시 출시"),
        ["ru"] = new("Терминал разработки в гараже", "Полномочия продюсера", "Самостоятельное управление разработкой и выпуском", "Качество", "Ошибки", "Лимит доплат", "Разрешить заказ планирования", "Свой план", "Мин. остаток после подписания по прогнозу", "Нехватка средств", "До выпуска, мес. (0 — по готовности)", "Продюсер назначит первую освободившуюся команду.", "Потрачено {0} без зарплат · 0 — выпуск по готовности"),
        ["fr"] = new("Terminal de développement du garage", "Délégation au producteur", "Gérer le développement et la sortie soi-même", "Qualité", "Bogues", "Plafond des suppléments", "Autoriser la planification externe", "Planification interne", "Solde minimal prévu après signature", "Fonds insuffisants", "Mois avant sortie (0 si prêt)", "Le producteur affectera la première équipe disponible.", "Dépenses hors salaires : {0} · 0 = sortie dès que possible"),
        ["de"] = new("Entwicklungsterminal in der Garage", "Vollmacht für die Produktion", "Entwicklung und Veröffentlichung selbst verwalten", "Qualität", "Fehler", "Zusatzbudget", "Externe Planung erlauben", "Nur interne Planung", "Erwarteter Mindestkontostand nach Abschluss", "Finanzierungslücke", "Monate bis Start (0 = bei Fertigstellung)", "Der Produzent weist das nächste freie Team zu.", "Ausgaben ohne Löhne: {0} · 0 = bei Fertigstellung veröffentlichen"),
        ["es_ES"] = new("Terminal de desarrollo del garaje", "Permisos del productor", "Gestionar el desarrollo y el lanzamiento personalmente", "Calidad", "Errores", "Tope de extras", "Permitir planificación externa", "Planificación interna", "Saldo mínimo previsto tras firmar", "Faltan fondos", "Meses hasta el estreno (0 = al terminar)", "El productor asignará al primer equipo disponible.", "Gasto sin salarios: {0} · 0 = lanzar al terminar"),
        ["es_419"] = new("Terminal de desarrollo del garaje", "Permisos del productor", "Gestionar el desarrollo y el lanzamiento personalmente", "Calidad", "Errores", "Límite de extras", "Permitir planificación externa", "Planificación interna", "Saldo mínimo previsto tras firmar", "Faltan fondos", "Meses para lanzar (0 = al terminar)", "El productor asignará al primer equipo disponible.", "Gasto sin sueldos: {0} · 0 = lanzar al terminar"),
        ["pt_BR"] = new("Terminal de desenvolvimento da garagem", "Permissões do produtor", "Gerenciar desenvolvimento e lançamento pessoalmente", "Qualidade", "Erros", "Limite adicional", "Permitir planejamento externo", "Planejamento interno", "Saldo mínimo previsto após assinatura", "Falta de recursos", "Meses até lançar (0 = ao concluir)", "O produtor atribuirá a primeira equipe disponível.", "Gasto sem salários: {0} · 0 = lançar ao concluir"),
        ["pt_PT"] = new("Terminal de desenvolvimento da garagem", "Permissões do produtor", "Gerir o desenvolvimento e o lançamento pessoalmente", "Qualidade", "Erros", "Limite adicional", "Permitir planeamento externo", "Planeamento interno", "Saldo mínimo previsto após assinatura", "Falta de fundos", "Meses até lançar (0 = ao concluir)", "O produtor atribuirá a primeira equipa disponível.", "Gasto sem salários: {0} · 0 = lançar ao concluir"),
        ["it"] = new("Terminale di sviluppo in garage", "Delega al produttore", "Gestisci sviluppo e uscita personalmente", "Qualità", "Errori", "Limite extra", "Consenti pianificazione esterna", "Pianificazione interna", "Saldo minimo previsto dopo la firma", "Fondi insufficienti", "Mesi all’uscita (0 = appena pronto)", "Il produttore assegnerà la prima squadra disponibile.", "Spesa senza stipendi: {0} · 0 = pubblica appena pronto"),
        ["nl"] = new("Ontwikkelterminal in de garage", "Bevoegdheden producent", "Ontwikkeling en uitgave zelf regelen", "Kwaliteit", "Fouten", "Extra budgetlimiet", "Externe planning toestaan", "Interne planning", "Verwacht minimumsaldo na ondertekening", "Geldtekort", "Maanden tot uitgave (0 = zodra klaar)", "De producent wijst het eerst beschikbare team toe.", "Besteed zonder lonen: {0} · 0 = uitgeven zodra klaar"),
        ["pl"] = new("Terminal deweloperski w garażu", "Uprawnienia producenta", "Samodzielne zarządzanie produkcją i premierą", "Jakość", "Błędy", "Limit dopłat", "Zezwól na zlecanie planowania", "Planowanie własne", "Szacowane saldo minimalne po podpisaniu", "Brak środków", "Miesiące do premiery (0 = po ukończeniu)", "Producent przydzieli pierwszy wolny zespół.", "Wydano {0} bez płac · 0 = premiera po ukończeniu"),
        ["uk"] = new("Термінал розробки в гаражі", "Повноваження продюсера", "Самостійне керування розробкою та випуском", "Якість", "Помилки", "Ліміт доплат", "Дозволити зовнішнє планування", "Власне планування", "Прогноз мінімального залишку після підписання", "Брак коштів", "До випуску, міс. (0 — після завершення)", "Продюсер призначить першу вільну команду.", "Витрати без зарплат: {0} · 0 — випуск після завершення"),
        ["cs"] = new("Vývojový terminál v garáži", "Pravomoci producenta", "Řídit vývoj i vydání osobně", "Kvalita", "Chyby", "Limit příplatků", "Povolit externí plánování", "Vlastní plánování", "Odhad nejnižšího zůstatku po podpisu", "Nedostatek peněz", "Měsíce do vydání (0 = po dokončení)", "Producent přiřadí první volný tým.", "Výdaje bez mezd: {0} · 0 = vydat po dokončení"),
        ["bg"] = new("Терминал за разработка в гаража", "Права на продуцента", "Лично управление на разработката и издаването", "Качество", "Грешки", "Лимит за доплащане", "Разреши външно планиране", "Вътрешно планиране", "Очакван минимален баланс след подписване", "Недостиг на средства", "Месеци до издаване (0 = при готовност)", "Продуцентът ще назначи първия свободен екип.", "Разходи без заплати: {0} · 0 = издаване при готовност"),
        ["ro"] = new("Terminal de dezvoltare din garaj", "Drepturile producătorului", "Gestionează personal dezvoltarea și lansarea", "Calitate", "Erori", "Plafon suplimentar", "Permite planificarea externă", "Planificare internă", "Sold minim estimat după semnare", "Fonduri insuficiente", "Luni până la lansare (0 = la finalizare)", "Producătorul va aloca prima echipă disponibilă.", "Cheltuieli fără salarii: {0} · 0 = lansare la finalizare"),
        ["hu"] = new("Garázsbeli fejlesztői terminál", "Produceri jogkör", "A fejlesztés és a kiadás önálló irányítása", "Minőség", "Hibák", "Többletkeret", "Tervezés kiszervezhető", "Belső tervezés", "Aláírás után várható legkisebb egyenleg", "Forráshiány", "Hónapok a kiadásig (0 = ha kész)", "A producer kijelöli az első szabad csapatot.", "Kiadás bérek nélkül: {0} · 0 = megjelenés elkészüléskor"),
        ["sv"] = new("Utvecklingsterminal i garaget", "Producentens befogenheter", "Hantera utveckling och lansering själv", "Kvalitet", "Fel", "Extra budgettak", "Tillåt extern planering", "Intern planering", "Beräknat lägsta saldo efter avtal", "Underskott", "Månader till släpp (0 = när klart)", "Producenten tilldelar nästa lediga grupp.", "Spenderat utan löner: {0} · 0 = släpp när klart"),
        ["nb"] = new("Utviklingsterminal i garasjen", "Produsentens fullmakter", "Styr utvikling og utgivelse selv", "Kvalitet", "Feil", "Ekstra budsjettgrense", "Tillat ekstern planlegging", "Intern planlegging", "Anslått minstesaldo etter signering", "Underskudd", "Måneder til utgivelse (0 = når klar)", "Produsenten tildeler neste ledige lag.", "Brukt uten lønn: {0} · 0 = gi ut når klar"),
        ["da"] = new("Udviklingsterminal i garagen", "Producentens beføjelser", "Styr selv udvikling og udgivelse", "Kvalitet", "Fejl", "Ekstra budgetloft", "Tillad ekstern planlægning", "Intern planlægning", "Anslået mindstesaldo efter underskrift", "Underskud", "Måneder til udgivelse (0 = når klar)", "Producenten vælger det næste ledige hold.", "Brugt uden løn: {0} · 0 = udgiv, når klar"),
        ["fi"] = new("Autotallin kehityspääte", "Tuottajan valtuudet", "Hallitse kehitystä ja julkaisua itse", "Laatu", "Virheet", "Lisäbudjetti", "Salli suunnittelun ulkoistus", "Oma suunnittelu", "Arvioitu vähimmäissaldo sopimuksen jälkeen", "Rahavaje", "Kuukausia julkaisuun (0 = valmiina)", "Tuottaja valitsee seuraavan vapaan tiimin.", "Käytetty ilman palkkoja: {0} · 0 = julkaise valmiina"),
        ["ar"] = new("طرفية التطوير في المرآب", "صلاحيات المنتج", "إدارة التطوير والإصدار بنفسك", "الجودة", "الأخطاء", "سقف الزيادة", "السماح بالتخطيط الخارجي", "تخطيط داخلي فقط", "أدنى رصيد متوقع بعد التوقيع", "عجز مالي", "أشهر حتى الإصدار (0 عند الجاهزية)", "سيعيّن المنتج أول فريق متاح.", "المصروف دون الرواتب {0} · 0 للإصدار عند الجاهزية"),
        ["el"] = new("Τερματικό ανάπτυξης στο γκαράζ", "Αρμοδιότητες παραγωγού", "Διαχειρίσου την ανάπτυξη και την κυκλοφορία", "Ποιότητα", "Σφάλματα", "Όριο πρόσθετων δαπανών", "Εξωτερικός σχεδιασμός", "Εσωτερικός σχεδιασμός", "Εκτίμηση ελάχιστου υπολοίπου μετά την υπογραφή", "Έλλειμμα", "Μήνες έως κυκλοφορία (0 = όταν ετοιμαστεί)", "Ο παραγωγός θα ορίσει την πρώτη διαθέσιμη ομάδα.", "Δαπάνες χωρίς μισθούς: {0} · 0 = κυκλοφορία μόλις ολοκληρωθεί"),
        ["tr"] = new("Garaj geliştirme terminali", "Yapımcı yetkileri", "Geliştirmeyi ve yayını kendin yönet", "Kalite", "Hata", "Ek bütçe sınırı", "Harici planlamaya izin ver", "Dahili planlama", "İmza sonrası tahmini en düşük bakiye", "Finansman açığı", "Çıkışa kalan ay (0 = hazır olunca)", "Yapımcı ilk müsait ekibi atayacak.", "Maaşlar hariç harcama: {0} · 0 = hazır olunca yayımla"),
        ["id"] = new("Terminal pengembangan di garasi", "Wewenang produser", "Kelola pengembangan dan rilis sendiri", "Kualitas", "Galat", "Batas tambahan", "Izinkan alih daya perencanaan", "Perencanaan internal", "Perkiraan saldo minimum setelah kontrak", "Kekurangan dana", "Bulan hingga rilis (0 = saat siap)", "Produser akan menugaskan tim pertama yang tersedia.", "Biaya di luar gaji: {0} · 0 = rilis saat siap"),
        ["ms"] = new("Terminal pembangunan di garaj", "Kuasa penerbit", "Urus pembangunan dan pelancaran sendiri", "Kualiti", "Ralat", "Had tambahan", "Benarkan perancangan luar", "Perancangan dalaman", "Anggaran baki minimum selepas kontrak", "Kekurangan dana", "Bulan hingga pelancaran (0 = apabila siap)", "Penerbit akan memilih pasukan pertama yang lapang.", "Belanja tanpa gaji: {0} · 0 = lancarkan apabila siap"),
        ["th"] = new("เครื่องพัฒนาในโรงรถ", "สิทธิ์ของโปรดิวเซอร์", "ดูแลการพัฒนาและวางจำหน่ายเอง", "คุณภาพ", "บั๊ก", "เพดานงบเพิ่ม", "อนุญาตให้จ้างวางแผน", "วางแผนเอง", "ยอดคงเหลือต่ำสุดที่คาดหลังเซ็นสัญญา", "ขาดเงินทุน", "เดือนก่อนขาย (0 = เมื่อพร้อม)", "โปรดิวเซอร์จะเลือกทีมแรกที่ว่างให้เอง", "ใช้ไป {0} ไม่รวมเงินเดือน · 0 = วางขายเมื่อพร้อม"),
        ["vi"] = new("Máy trạm phát triển trong gara", "Quyền của nhà sản xuất", "Tự quản lý phát triển và phát hành", "Chất lượng", "Lỗi", "Trần chi thêm", "Cho thuê ngoài lập kế hoạch", "Tự lập kế hoạch", "Số dư thấp nhất dự kiến sau khi ký", "Thiếu vốn", "Số tháng tới phát hành (0 = khi sẵn sàng)", "Nhà sản xuất sẽ tự chọn nhóm rảnh đầu tiên.", "Đã chi {0} ngoài lương · 0 = phát hành khi sẵn sàng"),
        ["lzh"] = new("車庫製作機", "授監製以權", "自掌製作發行", "品第", "疵", "增資之限", "許外委籌策", "自行籌策", "約成後預計所餘至少", "資有未足", "幾月後發（零則成即發）", "俟有餘暇，監製自遣其隊。", "已用 {0}，俸給不計。期為零則成即發。"),
        ["meow"] = new("Meow meow meow", "Meow meow", "Meow meow meow", "Meow", "Mew", "Meow meow", "Mew meow", "Mrrp meow", "Meow meow meow", "Mew!", "Meow (0 = mew)", "Meow meow meow.", "Meow {0} · 0 = mew"),
    };

    internal static Labels Current => Rows[Loc.CurrentLangCode switch
    {
        "meow_zh" or "meow_ja" => "meow",
        var code => code
    }];

    internal static string ThemeName(GameTheme theme) => (Loc.CurrentLangCode, theme) switch
    {
        ("hu", GameTheme.PostApoc) => "Posztapokaliptikus",
        ("pt_BR" or "pt_PT", GameTheme.PostApoc) => "Pós-apocalíptico",
        ("ru", GameTheme.PostApoc) => "Постапокалипсис",
        ("ru", GameTheme.Comedy) => "Комедия",
        ("ru", GameTheme.Fantasy) => "Фэнтези",
        _ => theme.Name()
    };

    internal static string GenreName(GameGenre genre) => (Loc.CurrentLangCode, genre) switch
    {
        ("ru", GameGenre.ACT) => "Экшен",
        ("ru", GameGenre.FPS) => "Шутер",
        ("ru", GameGenre.SIM) => "Симулятор",
        _ => genre.Name()
    };

    internal static string Text(string key, params object[] args)
    {
        string format = (Loc.CurrentLangCode, key) switch
        {
            ("ja", "dev.fps_label") => "予測 {0:F0} FPS / 目標 {1:F0} FPS",
            ("ko", "dev.fps_label") => "예상 FPS {0:F0} / 목표 {1:F0}",
            ("de", "dev.fps_label") => "Geschätzte FPS: {0:F0} / Ziel: {1:F0}",
            ("fr", "dev.fps_label") => "FPS estimés : {0:F0} / Objectif : {1:F0}",
            ("ro", "dev.fps_label") => "FPS estimate: {0:F0} / Țintă: {1:F0}",
            ("hu", "dev.fps_label") => "Becsült FPS: {0:F0} / Cél: {1:F0}",
            ("uk", "dev.fps_label") => "Прогноз: {0:F0} FPS / ціль: {1:F0} FPS",
            ("ar", "dev.fps_label") => "معدل الإطارات المتوقع {0:F0} / المستهدف {1:F0}",
            ("nl", "dev.crash_label") => "Vastlopers: {0:F1}%",
            ("hu", "dev.crash_label") => "Összeomlási arány: {0:F1}%",
            ("ru", "dev.crash_label") => "Частота сбоев: {0:F1}%",
            ("fr", "dev.crash_label") => "Taux de plantage : {0:F1} %",
            ("ru", "dev.log_title") => "Дневник разработки",
            ("fr", "dev.log_title") => "Journal de développement",
            ("nl", "dev.log_title") => "Ontwikkellogboek",
            ("pl", "dev.log_title") => "Dziennik prac",
            ("ro", "dev.log_title") => "Jurnal de dezvoltare",
            ("el", "dev.log_title") => "Ημερολόγιο ανάπτυξης",
            ("ar", "dev.log_title") => "سجل التطوير",
            ("hu", "workui.project.kickoff_hint") => "Válasszon műfajt és témát, majd állítsa be a platformot, az ütemtervet és a költségvetést.",
            ("ru", "workui.project.kickoff_hint") => "Выберите жанр и тему, чтобы перейти к выбору платформы, сроков и бюджета.",
            ("hu", "stage_plan.fun_awarded") => "Koncepció elfogadva. A terv +{0:0.#} ponttal növeli a játékélményt.",
            ("cs", "stage_plan.fun_awarded") => "Koncept schválen. Plán přidává +{0:0.#} bodů zábavnosti.",
            ("de", "stage_plan.fun_awarded") => "Konzept genehmigt. Der Plan bringt +{0:0.#} Spielspaß.",
            ("fr", "stage_plan.fun_awarded") => "Concept approuvé. Le plan apporte +{0:0.#} en plaisir de jeu.",
            ("es_ES" or "es_419", "stage_plan.fun_awarded") => "Concepto aprobado. El plan aporta +{0:0.#} de diversión.",
            ("nl", "stage_plan.fun_awarded") => "Concept goedgekeurd. Het plan levert +{0:0.#} spelplezier op.",
            ("ro", "stage_plan.fun_awarded") => "Concept aprobat. Planul adaugă +{0:0.#} puncte de distracție.",
            ("pt_BR", "stage_plan.fun_awarded") => "Conceito aprovado. O plano acrescenta +{0:0.#} de diversão.",
            _ => null
        };
        return format == null ? Loc.TrF(key, args) : string.Format(format, args);
    }
}
