using System.Collections.Generic;

internal sealed record StoreexecText(
    string Desk, string Active, string Managed, string Issues,
    string Portfolio, string CashFlow, string Market, string Empire, string Skip, string ProjectedLow,
    string Producer, string Manual, string Cautious, string Standard, string Flagship)
{
    private static readonly Dictionary<string, StoreexecText> Rows = new()
    {
        ["en"] = new("Executive desk", "Active", "Managed", "Issues", "Portfolio", "Cash flow", "Market", "Empire", "Skip to next decision", "Projected low", "Producer", "Manual", "Cautious", "Standard", "Flagship"),
        ["zh"] = new("经营总览", "在研", "托管", "待处理", "项目组合", "现金流", "市场", "商业帝国", "快进至经营决策", "预计最低余额", "制作人", "手动", "稳健", "常规", "旗舰"),
        ["zh_TW"] = new("經營總覽", "開發中", "託管", "待處理", "專案組合", "現金流", "市場", "商業帝國", "快轉至下個決策", "預估最低餘額", "製作人", "手動", "穩健", "一般", "旗艦"),
        ["ja"] = new("経営概況", "開発中", "委任中", "要対応", "プロジェクト一覧", "資金繰り", "市場", "企業帝国", "次の経営判断まで進む", "予想最低残高", "プロデューサー", "手動", "堅実", "標準", "最上級"),
        ["ko"] = new("경영 현황", "개발 중", "위임", "처리 필요", "프로젝트 목록", "현금 흐름", "시장", "기업 제국", "다음 경영 결정까지 진행", "예상 최저 잔액", "프로듀서", "수동", "안정형", "표준형", "최고급"),
        ["ru"] = new("Обзор", "В работе", "Делегировано", "Проблемы", "Проекты", "Денежный поток", "Рынок", "Империя", "До следующего решения", "Прогноз минимума средств", "Продюсер", "Вручную", "Осторожный", "Обычный", "Флагманский"),
        ["fr"] = new("Vue d’ensemble", "En cours", "Délégués", "Alertes", "Projets", "Trésorerie", "Marché", "Empire", "Décision suivante", "Solde minimal prévu", "Producteur", "Manuel", "Prudent", "Classique", "Prestige"),
        ["de"] = new("Übersicht", "Aktiv", "Delegiert", "Probleme", "Projekte", "Geldfluss", "Markt", "Imperium", "Zur nächsten Entscheidung", "Erwarteter Tiefststand", "Produzent", "Manuell", "Vorsichtig", "Normal", "Spitzenklasse"),
        ["es_ES"] = new("Resumen", "En curso", "Delegados", "Avisos", "Proyectos", "Flujo de caja", "Mercado", "Imperio", "Siguiente decisión", "Saldo mínimo previsto", "Productor", "Manual", "Prudente", "Estándar", "Insignia"),
        ["es_419"] = new("Resumen", "En curso", "Delegados", "Alertas", "Proyectos", "Flujo de efectivo", "Mercado", "Imperio", "Siguiente decisión", "Saldo mínimo estimado", "Productor", "Manual", "Prudente", "Estándar", "Insignia"),
        ["pt_BR"] = new("Visão geral", "Ativos", "Delegados", "Alertas", "Projetos", "Fluxo de caixa", "Mercado", "Império", "Próxima decisão", "Saldo mínimo previsto", "Produtor", "Manual", "Cauteloso", "Padrão", "Carro-chefe"),
        ["pt_PT"] = new("Visão geral", "Ativos", "Delegados", "Alertas", "Projetos", "Fluxo de caixa", "Mercado", "Império", "Próxima decisão", "Saldo mínimo previsto", "Produtor", "Manual", "Prudente", "Normal", "De topo"),
        ["it"] = new("Riepilogo", "In corso", "Delegati", "Avvisi", "Progetti", "Flusso di cassa", "Mercato", "Impero", "Prossima decisione", "Saldo minimo previsto", "Produttore", "Manuale", "Prudente", "Normale", "Di punta"),
        ["nl"] = new("Overzicht", "Actief", "Gedelegeerd", "Problemen", "Projecten", "Kasstroom", "Markt", "Imperium", "Volgend besluit", "Verwacht minimumsaldo", "Producent", "Handmatig", "Voorzichtig", "Standaard", "Vlaggenschip"),
        ["pl"] = new("Przegląd", "W toku", "Zlecone", "Problemy", "Projekty", "Przepływy pieniężne", "Rynek", "Imperium", "Do następnej decyzji", "Prognozowane saldo minimalne", "Producent", "Ręcznie", "Ostrożny", "Zwykły", "Flagowy"),
        ["uk"] = new("Огляд", "У роботі", "Доручено", "Проблеми", "Проєкти", "Рух коштів", "Ринок", "Імперія", "До наступного рішення", "Очікуваний мінімум коштів", "Продюсер", "Вручну", "Обережний", "Звичайний", "Флагманський"),
        ["cs"] = new("Přehled", "Ve vývoji", "Svěřeno", "Problémy", "Projekty", "Peněžní tok", "Trh", "Impérium", "K dalšímu rozhodnutí", "Odhad minimálního zůstatku", "Producent", "Ručně", "Opatrný", "Běžný", "Vlajkový"),
        ["bg"] = new("Преглед", "Активни", "Възложени", "Проблеми", "Проекти", "Паричен поток", "Пазар", "Империя", "До следващото решение", "Очакван минимален баланс", "Продуцент", "Ръчно", "Предпазлив", "Обичаен", "Водещ"),
        ["ro"] = new("Sinteză", "În curs", "Delegate", "Probleme", "Proiecte", "Flux de numerar", "Piață", "Imperiu", "Următoarea decizie", "Sold minim estimat", "Producător", "Manual", "Prudent", "Normal", "De vârf"),
        ["hu"] = new("Áttekintés", "Aktív", "Átadva", "Gondok", "Projektek", "Pénzáramlás", "Piac", "Birodalom", "A következő döntésig", "Várható legalacsonyabb egyenleg", "Producer", "Kézi", "Óvatos", "Szokásos", "Kiemelt"),
        ["sv"] = new("Översikt", "Aktiva", "Delegerade", "Problem", "Projekt", "Kassaflöde", "Marknad", "Imperium", "Till nästa beslut", "Beräknat lägsta saldo", "Producent", "Manuellt", "Försiktig", "Normal", "Flaggskepp"),
        ["nb"] = new("Oversikt", "Aktive", "Delegert", "Problemer", "Prosjekter", "Kontantstrøm", "Marked", "Imperium", "Til neste beslutning", "Laveste forventede saldo", "Produsent", "Manuell", "Forsiktig", "Vanlig", "Flaggskip"),
        ["da"] = new("Overblik", "Aktive", "Uddelegeret", "Problemer", "Projekter", "Pengestrøm", "Marked", "Imperium", "Til næste beslutning", "Forventet laveste saldo", "Producent", "Manuel", "Forsigtig", "Normal", "Flagskib"),
        ["fi"] = new("Yleiskuva", "Käynnissä", "Delegoitu", "Ongelmia", "Projektit", "Kassavirta", "Markkinat", "Imperiumi", "Seuraavaan päätökseen", "Arvioitu vähimmäissaldo", "Tuottaja", "Manuaalinen", "Varovainen", "Tavallinen", "Lippulaiva"),
        ["ar"] = new("نظرة عامة", "قيد التطوير", "مفوّضة", "مشكلات", "المشاريع", "التدفق النقدي", "السوق", "الإمبراطورية", "تخطّ إلى القرار التالي", "أدنى رصيد متوقع", "المنتج", "يدوي", "حذر", "عادي", "رائد"),
        ["el"] = new("Επισκόπηση", "Ενεργά", "Αναθέσεις", "Ζητήματα", "Έργα", "Ταμειακές ροές", "Αγορά", "Αυτοκρατορία", "Επόμενη απόφαση", "Ελάχιστο προβλεπόμενο υπόλοιπο", "Παραγωγός", "Χειροκίνητα", "Συντηρητικό", "Κανονικό", "Κορυφαίο"),
        ["tr"] = new("Genel bakış", "Etkin", "Devredilen", "Sorun", "Projeler", "Nakit akışı", "Pazar", "İmparatorluk", "Sonraki karara geç", "Beklenen en düşük bakiye", "Yapımcı", "Elle", "Temkinli", "Standart", "Amiral gemisi"),
        ["id"] = new("Ringkasan", "Aktif", "Dialihkan", "Masalah", "Proyek", "Arus kas", "Pasar", "Imperium", "Ke keputusan berikutnya", "Perkiraan saldo terendah", "Produser", "Manual", "Hati-hati", "Standar", "Unggulan"),
        ["ms"] = new("Ringkasan", "Aktif", "Diwakilkan", "Isu", "Projek", "Aliran tunai", "Pasaran", "Empayar", "Ke keputusan seterusnya", "Anggaran baki terendah", "Penerbit", "Manual", "Berhati-hati", "Biasa", "Utama"),
        ["th"] = new("ภาพรวม", "กำลังพัฒนา", "มอบหมาย", "ปัญหา", "โครงการ", "กระแสเงินสด", "ตลาด", "อาณาจักรธุรกิจ", "ข้ามไปยังการตัดสินใจถัดไป", "ยอดคงเหลือต่ำสุดที่คาดไว้", "โปรดิวเซอร์", "จัดการเอง", "รอบคอบ", "ปกติ", "เรือธง"),
        ["vi"] = new("Tổng quan", "Đang làm", "Đã giao", "Vấn đề", "Dự án", "Dòng tiền", "Thị trường", "Đế chế", "Đến quyết định tiếp theo", "Số dư thấp nhất dự kiến", "Nhà sản xuất", "Thủ công", "Thận trọng", "Thông thường", "Chủ lực"),
        ["lzh"] = new("營務總覽", "在製", "託管", "待決", "諸案", "錢帛出入", "市肆", "商業霸圖", "速至下次決策", "預計餘資之下限", "監製", "自理", "持重", "常制", "上乘"),
        ["meow"] = new("喵喵喵", "喵", "喵喵", "喵？", "喵喵", "喵嗷", "喵嗚", "喵喵喵", "喵嗷！", "喵嗚喵", "喵喵", "喵", "喵嗚", "喵喵", "喵嗷！"),
        ["meow_zh"] = new("喵喵喵", "喵", "喵喵", "喵？", "喵喵", "喵嗷", "喵嗚", "喵喵喵", "喵嗷！", "喵嗚喵", "喵喵", "喵", "喵嗚", "喵喵", "喵嗷！"),
        ["meow_ja"] = new("にゃにゃにゃ", "にゃ", "にゃにゃ", "にゃ？", "にゃにゃ", "にゃん", "にゃん", "にゃにゃにゃ", "にゃん！", "にゃんにゃ", "にゃにゃ", "にゃ", "にゃん", "にゃにゃ", "にゃん！"),
    };

    internal static StoreexecText Current => Rows.TryGetValue(Loc.CurrentLangCode, out var row) ? row : Rows["zh"];
}
