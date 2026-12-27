internal readonly record struct StorebizText(string RevenueGoal, string Pack, string ViewPack,
    string ListingPath, string CashIn, string CashOut)
{
    internal static StorebizText Current => Loc.CurrentLangCode switch
    {
        "zh" => new("营收门槛", "礼包", "查看礼包", "上市治理：更多 → 公司 → 上市与股东事务", "本月现金流入", "本月现金流出"),
        "zh_TW" => new("營收門檻", "禮包", "檢視禮包", "上市治理：更多 → 公司 → 上市與股東事務", "本月現金流入", "本月現金流出"),
        "en" => new("Revenue goal", "Pack", "View pack", "Listing: More → Studios → Listing & shareholders", "Cash in this month", "Cash out this month"),
        "ja" => new("売上目標", "パック", "パックを見る", "上場管理：その他 → 会社 → 上場と株主対応", "今月の入金額", "今月の出金額"),
        "ko" => new("매출 목표", "팩", "팩 보기", "상장 관리: 더 보기 → 회사 → 상장 및 주주 업무", "이번 달 현금 유입", "이번 달 현금 유출"),
        "ru" => new("Цель по выручке", "Набор", "Посмотреть набор", "Выход на биржу: Ещё → Компании → Листинг и акционеры", "Поступления за месяц", "Выплаты за месяц"),
        "fr" => new("CA cible", "Lot", "Voir le lot", "Cotation : Plus → Sociétés → Cotation et actionnaires", "Encaissements du mois", "Décaissements du mois"),
        "de" => new("Umsatzziel", "Paket", "Paket ansehen", "Börsengang: Mehr → Unternehmen → Börsengang und Aktionäre", "Einzahlungen diesen Monat", "Auszahlungen diesen Monat"),
        "es_ES" => new("Meta de ingresos", "Paquete", "Ver el paquete", "Bolsa: Más → Empresas → Cotización y accionistas", "Cobros del mes", "Pagos del mes"),
        "es_419" => new("Meta de ingresos", "Paquete", "Ver el paquete", "Bolsa: Más → Empresas → Cotización y accionistas", "Entradas de efectivo del mes", "Salidas de efectivo del mes"),
        "pt_BR" => new("Meta de receita", "Pacote", "Ver pacote", "Bolsa: Mais → Empresas → Listagem e acionistas", "Entradas de caixa no mês", "Saídas de caixa no mês"),
        "pt_PT" => new("Meta de receita", "Pacote", "Ver pacote", "Bolsa: Mais → Empresas → Cotação e acionistas", "Recebimentos do mês", "Pagamentos do mês"),
        "it" => new("Ricavi richiesti", "Pacchetto", "Vedi pacchetto", "Borsa: Altro → Società → Quotazione e azionisti", "Incassi del mese", "Pagamenti del mese"),
        "nl" => new("Omzetdoel", "Pakket", "Pakket bekijken", "Beursgang: Meer → Bedrijven → Notering en aandeelhouders", "Ontvangsten deze maand", "Uitgaven deze maand"),
        "pl" => new("Cel przychodów", "Pakiet", "Zobacz pakiet", "Giełda: Więcej → Spółki → Notowania i akcjonariusze", "Wpływy w tym miesiącu", "Wydatki w tym miesiącu"),
        "uk" => new("Ціль виторгу", "Набір", "Переглянути набір", "Вихід на біржу: Більше → Компанії → Лістинг та акціонери", "Надходження за місяць", "Виплати за місяць"),
        "cs" => new("Cíl tržeb", "Balíček", "Zobrazit balíček", "Burza: Více → Firmy → Vstup na burzu a akcionáři", "Příjmy za tento měsíc", "Výdaje za tento měsíc"),
        "bg" => new("Цел за приходи", "Пакет", "Разгледай пакета", "Борса: Още → Компании → Листване и акционери", "Постъпления за месеца", "Плащания за месеца"),
        "ro" => new("Venit necesar", "Pachet", "Vezi pachetul", "Listare: Mai multe → Companii → Listare și acționari", "Încasări luna aceasta", "Plăți luna aceasta"),
        "hu" => new("Bevételi cél", "Csomag", "A csomag megtekintése", "Tőzsde: Továbbiak → Cégek → Tőzsdei bevezetés és részvényesek", "Havi pénzbeáramlás", "Havi pénzkiáramlás"),
        "sv" => new("Intäktsmål", "Paket", "Visa paket", "Börsen: Mer → Företag → Notering och aktieägare", "Månadens inbetalningar", "Månadens utbetalningar"),
        "nb" => new("Inntektsmål", "Pakke", "Vis pakke", "Børs: Mer → Selskaper → Notering og aksjonærer", "Innbetalinger denne måneden", "Utbetalinger denne måneden"),
        "da" => new("Omsætningsmål", "Pakke", "Vis pakke", "Børs: Mere → Selskaber → Notering og aktionærer", "Månedens indbetalinger", "Månedens udbetalinger"),
        "fi" => new("Myyntitavoite", "Paketti", "Näytä paketti", "Pörssi: Lisää → Yritykset → Listautuminen ja osakkaat", "Kuukauden kassaanmaksut", "Kuukauden kassastamaksut"),
        "ar" => new("هدف الإيرادات", "الحزمة", "عرض الحزمة", "الإدراج: المزيد ← الشركات ← الإدراج والمساهمون", "التدفقات النقدية الواردة هذا الشهر", "التدفقات النقدية الصادرة هذا الشهر"),
        "el" => new("Στόχος εσόδων", "Πακέτο", "Προβολή πακέτου", "Εισαγωγή: Περισσότερα → Εταιρείες → Εισαγωγή και μέτοχοι", "Εισπράξεις μήνα", "Πληρωμές μήνα"),
        "tr" => new("Gelir hedefi", "Paket", "Paketi görüntüle", "Halka arz: Diğer → Şirketler → Halka arz ve hissedarlar", "Bu ayki nakit girişi", "Bu ayki nakit çıkışı"),
        "id" => new("Target omzet", "Paket", "Lihat paket", "Bursa: Lainnya → Perusahaan → Pencatatan dan pemegang saham", "Kas masuk bulan ini", "Kas keluar bulan ini"),
        "ms" => new("Sasaran hasil", "Pek", "Lihat pek", "Bursa: Lagi → Syarikat → Penyenaraian dan pemegang saham", "Tunai masuk bulan ini", "Tunai keluar bulan ini"),
        "th" => new("เป้ารายได้", "ชุดธุรกิจ", "ดูชุดธุรกิจ", "เข้าตลาดหุ้น: เพิ่มเติม → บริษัท → การจดทะเบียนและผู้ถือหุ้น", "เงินสดรับเดือนนี้", "เงินสดจ่ายเดือนนี้"),
        "vi" => new("Mục tiêu doanh thu", "Gói", "Xem gói", "Niêm yết: Thêm → Công ty → Niêm yết và cổ đông", "Tiền vào tháng này", "Tiền ra tháng này"),
        "lzh" => new("營收之限", "禮包", "察看禮包", "上市之政：更多 → 商號 → 上市與股東諸事", "是月所入", "是月所出"),
        "meow" => new("Meow meow", "Meow", "Meow meow", "Meow: Meow → Meow → Meow meow", "Meow +", "Meow −"),
        "meow_zh" => new("喵喵", "喵", "喵喵", "喵：喵 → 喵 → 喵喵", "喵 +", "喵 −"),
        "meow_ja" => new("にゃにゃ", "にゃ", "にゃにゃ", "にゃ：にゃ → にゃ → にゃにゃ", "にゃ +", "にゃ −"),
        _ => throw new System.NotSupportedException(Loc.CurrentLangCode)
    };

    internal static string HubTitle => Loc.CurrentLangCode switch
    {
        "de" => "Unternehmenszentrale",
        "es_ES" or "es_419" => "Centro de gestión",
        "pt_BR" or "pt_PT" => "Centro de negócios",
        _ => Loc.UiText("经营中心", "Business desk")
    };
}
