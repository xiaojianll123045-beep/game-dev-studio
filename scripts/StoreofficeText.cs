using System.Collections.Generic;

internal static class StoreofficeText
{
    internal sealed record Labels(string Desk, string DeskHint, string Options, string Points, string ActiveBonus, string SatisfactionRule);

    private static readonly Dictionary<string, Labels> Text = new()
    {
        ["en"] = new("Desk and chair", "One seat. Right-click to configure its computer.", "Right-click furniture for options", " pts", "Active bonus", "Each point restores {0} staff satisfaction per month, excluding the founder."),
        ["zh"] = new("员工桌椅", "一套桌椅提供一个座位。右键可配置电脑。", "滚轮缩放 · 中键旋转视角 · 右键拖动或查看家具", " 点", "当前加成", "每点加成每月恢复{0}点满意度。\n仅对普通员工生效。"),
        ["zh_TW"] = new("員工桌椅", "提供一個座位。按右鍵可設定電腦。", "右鍵點選傢俱查看操作", " 點", "當前加成", "每點加成每月恢復{0}點滿意度。\n僅對普通員工生效。"),
        ["ja"] = new("社員用の机と椅子", "1人用。右クリックでパソコンを設定できます。", "家具を右クリックして操作を選択", "点", "現在のボーナス", "ボーナス1点につき、創業者を除く社員の満足度が毎月{0}点回復します。"),
        ["ko"] = new("직원용 책상과 의자", "1인용입니다. 우클릭으로 컴퓨터를 설정하세요.", "가구를 우클릭하면 메뉴가 열립니다", "점", "현재 보너스", "보너스 1점당 창업자를 제외한 직원의 만족도가 매월 {0}점 회복됩니다."),
        ["ru"] = new("Стол и стул", "Одно место. Нажмите ПКМ для настройки компьютера.", "ПКМ по мебели — меню действий", " очк.", "Активный бонус:", "За каждое очко сотрудники, кроме основателя, ежемесячно восстанавливают {0} ед. удовлетворённости."),
        ["fr"] = new("Bureau et chaise", "Une place. Clic droit pour configurer le PC.", "Clic droit sur un meuble pour voir les options", " pts", "Bonus actif :", "Chaque point rend {0} point de satisfaction par mois au personnel, sauf au fondateur."),
        ["de"] = new("Schreibtisch und Stuhl", "Ein Sitzplatz. Rechtsklick zum Einrichten des PCs.", "Rechtsklick auf Möbel für Optionen", " Pkt.", "Aktiver Bonus:", "Pro Punkt steigt die Zufriedenheit aller außer dem Gründer monatlich um {0} Punkte."),
        ["es_ES"] = new("Escritorio y silla", "Un puesto. Haz clic derecho para configurar el ordenador.", "Clic derecho en un mueble para ver las opciones", " pts.", "Bonificación activa:", "Cada punto devuelve {0} puntos de satisfacción al mes al personal, salvo al fundador."),
        ["es_419"] = new("Escritorio y silla", "Un puesto. Haz clic derecho para configurar la computadora.", "Clic derecho en un mueble para ver las opciones", " pts.", "Bono activo:", "Cada punto restaura {0} puntos de satisfacción al mes para el personal, excepto el fundador."),
        ["pt_BR"] = new("Mesa e cadeira", "Um lugar. Clique com o botão direito para configurar o computador.", "Clique com o botão direito no móvel para ver opções", " pts.", "Bônus ativo:", "Cada ponto recupera {0} ponto de satisfação por mês para a equipe, exceto o fundador."),
        ["pt_PT"] = new("Secretária e cadeira", "Um lugar. Clica com o botão direito para configurar o computador.", "Clica com o botão direito no móvel para ver opções", " pts.", "Bónus ativo:", "Cada ponto repõe {0} pontos de satisfação por mês para a equipa, exceto o fundador."),
        ["it"] = new("Scrivania e sedia", "Un posto. Clic destro per configurare il computer.", "Clic destro su un mobile per le opzioni", " pt", "Bonus attivo:", "Ogni punto ripristina {0} punti di soddisfazione al mese per il personale, escluso il fondatore."),
        ["nl"] = new("Bureau en stoel", "Eén zitplaats. Rechtsklik om de computer in te stellen.", "Rechtsklik op een meubel voor opties", " pt", "Actieve bonus:", "Per punt krijgen alle medewerkers behalve de oprichter maandelijks {0} punt tevredenheid terug."),
        ["pl"] = new("Biurko i krzesło", "Jedno miejsce. Kliknij PPM, aby skonfigurować komputer.", "Kliknij mebel PPM, by wyświetlić opcje", " pkt", "Aktywna premia:", "Każdy punkt przywraca co miesiąc {0} pkt zadowolenia pracownikom poza założycielem."),
        ["uk"] = new("Стіл і стілець", "Одне місце. Натисніть ПКМ, щоб налаштувати комп’ютер.", "ПКМ на меблях — меню дій", " б.", "Чинний бонус:", "За кожен бал усі працівники, крім засновника, щомісяця відновлюють {0} б. задоволеності."),
        ["cs"] = new("Stůl a židle", "Jedno místo. Pravým tlačítkem nastavíte počítač.", "Kliknutím pravým tlačítkem na nábytek zobrazíte možnosti", " b.", "Aktivní bonus:", "Každý bod měsíčně obnoví {0} bodu spokojenosti všem zaměstnancům kromě zakladatele."),
        ["bg"] = new("Бюро и стол", "Едно място. Десен бутон за настройка на компютъра.", "Десен бутон върху мебел за опции", " т.", "Действащ бонус:", "Всяка точка възстановява месечно по {0} т. удовлетвореност на служителите с изключение на основателя."),
        ["ro"] = new("Birou și scaun", "Un loc. Clic dreapta pentru a configura calculatorul.", "Clic dreapta pe mobilă pentru opțiuni", " pct.", "Bonus activ:", "Fiecare punct reface lunar {0} puncte de satisfacție pentru angajați, cu excepția fondatorului."),
        ["hu"] = new("Íróasztal és szék", "Egy férőhely. Jobb kattintással beállíthatod a számítógépet.", "Jobb kattintás a bútorra a műveletekhez", " pont", "Aktív bónusz:", "Minden pont havonta {0} ponttal növeli a dolgozók elégedettségét, kivéve az alapítóét."),
        ["sv"] = new("Skrivbord och stol", "En plats. Högerklicka för att ställa in datorn.", "Högerklicka på en möbel för alternativ", " p", "Aktiv bonus:", "Varje poäng återställer {0} trivsel per månad för alla anställda utom grundaren."),
        ["nb"] = new("Skrivebord og stol", "Én plass. Høyreklikk for å sette opp datamaskinen.", "Høyreklikk på møbler for å se valg", " poeng", "Aktiv bonus:", "Hvert poeng gir de ansatte tilbake {0} i tilfredshet i måneden, unntatt grunnleggeren."),
        ["da"] = new("Skrivebord og stol", "Én plads. Højreklik for at indstille computeren.", "Højreklik på et møbel for at se muligheder", " point", "Aktiv bonus:", "Hvert point genopretter {0} tilfredshed om måneden for alle ansatte undtagen grundlæggeren."),
        ["fi"] = new("Työpöytä ja tuoli", "Yksi paikka. Avaa tietokoneen asetukset hiiren oikealla.", "Avaa kalusteen valikko hiiren oikealla", " p.", "Aktiivinen bonus:", "Jokainen piste palauttaa muiden työntekijöiden kuin perustajan tyytyväisyyttä {0} pistettä kuussa."),
        ["ar"] = new("مكتب وكرسي", "مقعد واحد. انقر بزر الفأرة الأيمن لإعداد الحاسوب.", "انقر بزر الفأرة الأيمن على الأثاث لعرض الخيارات", " نقطة", "المكافأة الحالية:", "كل نقطة تعيد شهريًا {0} نقطة من رضا الموظفين باستثناء المؤسس."),
        ["el"] = new("Γραφείο και καρέκλα", "Μία θέση. Δεξί κλικ για ρύθμιση υπολογιστή.", "Δεξί κλικ σε έπιπλο για επιλογές", " βαθμ.", "Ενεργό μπόνους:", "Κάθε βαθμός επαναφέρει {0} βαθμούς ικανοποίησης τον μήνα στο προσωπικό, εκτός του ιδρυτή."),
        ["tr"] = new("Masa ve sandalye", "Bir kişilik. Bilgisayarı ayarlamak için sağ tıkla.", "Seçenekler için mobilyaya sağ tıkla", " puan", "Etkin bonus:", "Her puan, kurucu hariç çalışanların memnuniyetini ayda {0} puan artırır."),
        ["id"] = new("Meja dan kursi", "Satu tempat duduk. Klik kanan untuk mengatur komputer.", "Klik kanan perabot untuk melihat opsi", " poin", "Bonus aktif:", "Tiap poin memulihkan {0} poin kepuasan staf per bulan, kecuali untuk pendiri."),
        ["ms"] = new("Meja dan kerusi", "Satu tempat duduk. Klik kanan untuk menyediakan komputer.", "Klik kanan pada perabot untuk melihat pilihan", " mata", "Bonus aktif:", "Setiap mata memulihkan {0} mata kepuasan kakitangan sebulan, kecuali pengasas."),
        ["th"] = new("โต๊ะและเก้าอี้", "มีหนึ่งที่นั่ง คลิกขวาเพื่อตั้งค่าคอมพิวเตอร์", "คลิกขวาที่เฟอร์นิเจอร์เพื่อดูตัวเลือก", " แต้ม", "โบนัสที่มีผล", "แต่ละแต้มฟื้นความพึงพอใจของพนักงานเดือนละ {0} แต้ม ยกเว้นผู้ก่อตั้ง"),
        ["vi"] = new("Bàn ghế làm việc", "Một chỗ ngồi. Nhấp chuột phải để cấu hình máy tính.", "Nhấp chuột phải vào đồ nội thất để xem tùy chọn", " điểm", "Thưởng đang áp dụng:", "Mỗi điểm khôi phục {0} điểm hài lòng mỗi tháng cho nhân viên, trừ nhà sáng lập."),
        ["lzh"] = new("几案與椅", "一具供一席，右鍵可置電腦。", "右鍵察看器用", " 點", "今所增益", "加成每點，每月可復滿意度{0}點。\n惟普通員工受其效。"),
        ["meow"] = new("Meow meow", "Meow. Meow-meow meow meow.", "Meow-meow meow meow meow", " meow", "Meow meow", "Meow meow meow {0} meow meow meow meow, meow meow meow."),
        ["meow_zh"] = new("喵喵", "喵。喵喵喵喵。", "喵喵喵喵", " 喵", "喵喵", "喵喵喵 {0} 喵喵喵喵，喵喵喵。"),
        ["meow_ja"] = new("にゃにゃ", "にゃ。にゃにゃにゃ。", "にゃにゃにゃにゃ", " にゃ", "にゃにゃ", "にゃにゃにゃ {0} にゃにゃにゃにゃ、にゃにゃにゃ。"),
    };

    internal static Labels Current => Text[Loc.CurrentLangCode];

    internal static string Rotate => Loc.CurrentLangCode == "ar" ? "تدوير R" : Loc.UiText("旋转 R", "Rotate R");

    internal static string Satisfaction => Loc.CurrentLangCode switch
    {
        "ru" => "Удовлетворённость",
        "ar" => "الرضا",
        _ => OfficeFurniture.EffectName(OfficeEffect.Satisfaction, Loc.CurrentLang != 0)
    };

    internal static string FurnitureName(OfficeItem item) => (Loc.CurrentLangCode, item.Id) switch
    {
        ("ru", "team_mailbox") => "Почтовый ящик команды",
        ("ru", "snack_cart") => "Тележка с закусками",
        ("ru", "jukebox") => "Музыкальный автомат",
        ("ru", "claw_machine") => "Хватайка",
        _ => Loc.UiText(item.Zh, item.En)
    };
}
