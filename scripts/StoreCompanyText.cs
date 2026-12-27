internal static class StoreCompanyText
{
    internal static (string Holdings, string Listing, string Empty, string FloatPercent, string Million) Current => Loc.CurrentLangCode switch
    {
        "en" => ("My holdings", "Listing & shareholders", "No holdings", "Public %", "M"),
        "zh" => ("我的持仓", "上市与股东事务", "暂无持仓", "流通股占比", "百万"),
        "zh_TW" => ("我的持股", "上市與股東事務", "尚無持股", "流通股占比", "百萬"),
        "ja" => ("保有株式", "上場と株主", "保有株式なし", "流通株比率", "百万"),
        "ko" => ("보유 주식", "상장 및 주주", "보유 주식 없음", "유통 주식 비율", "백만"),
        "ru" => ("Мои акции", "Листинг и акционеры", "Нет акций", "В обращении, %", " млн"),
        "fr" => ("Mes actions", "Cotation et actionnaires", "Aucune action", "Flottant (%)", " M"),
        "de" => ("Meine Aktien", "Börsennotierung und Aktionäre", "Keine Aktien", "Streubesitz (%)", " Mio."),
        "es_ES" => ("Mis acciones", "Cotización y accionistas", "Sin acciones", "Capital flotante (%)", " M"),
        "es_419" => ("Mis acciones", "Cotización y accionistas", "Sin acciones", "Capital flotante (%)", " M"),
        "pt_BR" => ("Minhas ações", "Listagem em bolsa e acionistas", "Sem ações", "Em circulação (%)", " mi"),
        "pt_PT" => ("As minhas ações", "Admissão à bolsa e acionistas", "Sem ações", "Em circulação (%)", " M"),
        "it" => ("Le mie azioni", "Quotazione e azionisti", "Nessuna azione", "Flottante (%)", " mln"),
        "nl" => ("Mijn aandelen", "Beursnotering en aandeelhouders", "Geen aandelen", "Verhandelbaar (%)", " mln."),
        "pl" => ("Moje akcje", "Notowania i akcjonariusze", "Brak akcji", "W obrocie (%)", " mln"),
        "uk" => ("Мої акції", "Лістинг та акціонери", "Немає акцій", "В обігу, %", " млн"),
        "cs" => ("Moje akcie", "Vstup na burzu a akcionáři", "Žádné akcie", "Volné akcie (%)", " mil."),
        "bg" => ("Моите акции", "Листване на борсата и акционери", "Няма акции", "В обращение (%)", " млн."),
        "ro" => ("Acțiunile mele", "Listare și acționari", "Fără acțiuni", "În circulație (%)", " mil."),
        "hu" => ("Részvényeim", "Tőzsdei bevezetés és részvényesek", "Nincs részvény", "Közkézhányad (%)", " millió"),
        "sv" => ("Mina aktier", "Börsnotering och aktieägare", "Inga aktier", "I omlopp (%)", " milj."),
        "nb" => ("Mine aksjer", "Børsnotering og aksjonærer", "Ingen aksjer", "I omløp (%)", " mill."),
        "da" => ("Mine aktier", "Børsnotering og aktionærer", "Ingen aktier", "I omløb (%)", " mio."),
        "fi" => ("Osakkeeni", "Listautuminen ja osakkeenomistajat", "Ei osakkeita", "Vapaana (%)", " milj."),
        "ar" => ("أسهمي", "الإدراج والمساهمون", "لا توجد أسهم", "الأسهم الحرة ٪", " مليون"),
        "el" => ("Οι μετοχές μου", "Εισαγωγή στο χρηματιστήριο και μέτοχοι", "Χωρίς μετοχές", "Διασπορά (%)", " εκατ."),
        "tr" => ("Hisselerim", "Borsaya giriş ve hissedarlar", "Hisse yok", "Halka açık pay (%)", " mn"),
        "id" => ("Saham saya", "Pencatatan saham dan pemegang saham", "Belum ada saham", "Saham publik (%)", " juta"),
        "ms" => ("Saham saya", "Penyenaraian dan pemegang saham", "Tiada saham", "Saham awam (%)", " juta"),
        "th" => ("หุ้นของฉัน", "การเข้าตลาดและผู้ถือหุ้น", "ไม่มีหุ้น", "หุ้นหมุนเวียน (%)", " ล้าน"),
        "vi" => ("Cổ phiếu của tôi", "Niêm yết và cổ đông", "Chưa có cổ phiếu", "Lưu hành (%)", " triệu"),
        "lzh" => ("所持之股", "上市與股東", "尚無持股", "流通股比", "百萬"),
        "meow" => ("Meow meow", "Meow & meow", "Meow…", "Meow %", " Meow"),
        "meow_zh" => ("喵喵", "喵喵与喵喵", "喵…", "喵%", "喵"),
        "meow_ja" => ("にゃにゃ", "にゃとにゃ", "にゃ…", "にゃ%", "にゃ"),
        _ => ("我的持仓", "上市与股东事务", "暂无持仓", "流通股占比", "百万")
    };

    internal static string Unlisted => Loc.CurrentLangCode switch
    {
        "it" => "La tua azienda (non quotata)",
        "nl" => "Uw bedrijf (niet beursgenoteerd)",
        "ru" => "Ваша компания (не на бирже)",
        "uk" => "Ваша компанія (поза біржею)",
        "cs" => "Vaše společnost (mimo burzu)",
        "hu" => "Saját cég (nincs a tőzsdén)",
        _ => Loc.Tr("ui.your_company_unlisted")
    };

    internal static string Games => Loc.CurrentLangCode switch
    {
        "nl" => "Spellen",
        "vi" => "Trò chơi",
        "id" => "Gim",
        _ => Loc.Tr("ui.games")
    };

    internal static string Index(double value) => Loc.CurrentLangCode switch
    {
        "ar" => $"مؤشر السوق: {value:F0}",
        "ko" => $"시장 지수: {value:F0}",
        _ => Loc.TrF("ui.market_index", value)
    };

    internal static string Millions(double amount) => $"¥{amount / 1_000_000:F1}{Current.Million}";
}
