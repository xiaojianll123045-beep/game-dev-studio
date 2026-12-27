using Kind = LotteryStation.Kind;

internal static class PlayPageGuides
{
    // Keep the existing localized guide for languages without expanded copy.
    internal static bool HasExpandedText => Loc.CurrentLangCode is "zh" or "en";

    private static string Text(string zh, string en) => Loc.UiText(zh, en);

    internal static string Arcade(string id)
    {
        if (!HasExpandedText) return Loc.Tr($"arcade.{id}.help");

        string steps = id switch
        {
            "battlecity" => Text(
                "1. 开局先认准地图下方的基地。用方向键或 W/A/S/D 移动并调整炮口方向，轻按空格开火，按住空格连续射击。可以打穿砖墙，但也会打开敌人通向基地的路线。\n\n" +
                "2. 拦住敌方坦克，留意「得分」「波次」和心形血量。消灭本波全部敌人后，短暂等待就会进入下一波，地图重建、坦克最多恢复 1 点血（上限 3 点）。\n\n" +
                "3. 基地被敌方炮弹击中，或自己的坦克血量归零，本局就结束。点「重新开始」或按 Enter、R 开新局。",
                "1. Locate your base at the bottom of the map. Use the arrow keys or W/A/S/D to move and aim. Tap Space to fire or hold it for continuous fire. Breaking brick walls can open a route to your base for enemies too.\n\n" +
                "2. Stop enemy tanks and watch your score, wave and hearts. Destroy every tank in the wave to advance after a short delay. The map resets and your tank recovers up to one heart, capped at three.\n\n" +
                "3. The run ends if an enemy shell hits the base or your tank loses its last heart. Click Restart or press Enter or R for a new run."),
            "minesweeper" => Text(
                "1. 第一次玩可选「初级 9×9」。先在「挖掘」模式左键点一格，首次翻开的格子和周围一圈不会有雷。空白格会自动展开附近安全格。触屏可轻点翻开、长按插旗。\n\n" +
                "2. 数字表示周围八格（含斜角）里有几颗雷。确定某格有雷时，右键点一下插旗，再点一次取消。也可切换到「标记」模式后用左键插旗。滚轮缩放，按住右键拖动可平移棋盘。\n\n" +
                "3. 插旗只是标记，旗子插错会挡住安全格。翻开所有安全格才会显示「清雷成功」和用时。翻到雷则失败。两种结果都可再点一个难度重开。",
                "1. Start with Easy 9×9. In Reveal mode, left-click a tile. Your first tile and its immediate neighbors are safe. Blank tiles automatically reveal neighboring safe tiles. On a touchscreen, tap to reveal or hold to flag.\n\n" +
                "2. A number counts mines in the eight neighboring tiles, including diagonals. Right-click to place or remove a flag. You can also switch to Flag mode and use left-click. Scroll to zoom and drag with the right button to pan.\n\n" +
                "3. Flags only mark suspects and can block safe tiles. Reveal every safe tile to clear the board and see your time. Hitting a mine ends the round. Select a difficulty to start again after either result."),
            "snake" => Text(
                "1. 蛇开局朝右且停在原地。按 →、↑、↓，或 D、W、S 开始；蛇会持续前进。之后用方向键或 W/A/S/D 转向，不能直接掉头。\n\n" +
                "2. 把蛇头转向苹果，吃到后长度和得分都会增加，蛇也会越来越快。按住空格可以加速，松开即恢复当前正常速度。先练会转弯，再尝试加速。\n\n" +
                "3. 撞墙或撞到自己会结束，填满棋盘会显示「满屏通关！」。点「重新开始」或按 Enter、R 开新局。",
                "1. The snake starts still and faces right. Press Right, Up, Down, D, W or S to start moving. Steer with the arrows or W/A/S/D. The snake keeps moving and cannot reverse directly.\n\n" +
                "2. Steer the head toward the apple. Eating it increases your length and score, and the snake moves faster as you score. Hold Space to boost and release it to return to normal speed. Practice turning before boosting.\n\n" +
                "3. Hitting a wall or your own body ends the run. Filling the board wins. Click Restart or press Enter or R for a new run."),
            "tetris" => Text(
                "1. 方块开局就会下落。用 A/D 或 ←/→ 左右移动，W 或 ↑ 旋转。先看方块的落点影子和「下一个」预览，再决定摆在哪。\n\n" +
                "2. S、↓ 或空格会直接把方块落到底并锁定。横向填满一整行就会消行，得分和行数随之更新，级别越高落得越快。鼠标在游戏窗口内时，滚轮向上旋转、向下速降。按 P 暂停或继续。\n\n" +
                "3. 新方块一出现就与已有方块重叠，或方块锁定时仍有部分超出顶部，都会显示「游戏结束」。点「重新开始」或按 Enter、R 开新局。",
                "1. Blocks start falling immediately. Move with A/D or Left/Right and rotate with W or Up. Check the landing shadow and the Next preview before deciding where to place a block.\n\n" +
                "2. S, Down or Space drops and locks the block immediately. Fill a whole horizontal row to clear it and update your score and line count. Blocks fall faster at higher levels. Inside the game window, scroll up to rotate or down to hard drop. Press P to pause or resume.\n\n" +
                "3. The game ends if a new block overlaps the stack or a block locks partly above the board. Click Restart or press Enter or R for a new run."),
            _ => null
        };
        return steps == null ? Loc.Tr($"arcade.{id}.help") : steps + "\n\n" + Text(
        "按 Esc 或点游戏窗口右上角的 × 退出。想稍后接着玩，用标题栏最小化，回来恢复窗口即可。",
        "Press Esc or click × in the game window to exit. Minimize the window if you want to pause the session and restore it later."
        );
    }

    internal static string LotteryShop(Kind kind, (string Zh, string En) shortRules)
    {
        if (!HasExpandedText) return Text(shortRules.Zh, shortRules.En);

        string steps = kind switch
        {
            Kind.SCRATCH => Text(
                "1. 第一次可以点「购买一张」，每张 ¥5，无需选号。扣款成功会打开票券页。点未刮开的格子，或点「全部刮开」。六格全部揭晓后才判奖。\n\n" +
                "2. 六格中任意三格出现同一种星星、月亮、太阳或钻石即可中奖，铃铛和樱桃不计。中奖后点「领取奖金」。购票后第 90 个游戏日仍可刮开和兑奖，过期后无法操作。",
                "1. Click Buy one to try a ¥5 ticket. There are no numbers to choose. After payment, the ticket opens. Click covered cells or Reveal all cells. The prize is determined only after all six cells are revealed.\n\n" +
                "2. Three of the same stars, moons, suns or diamonds win. Bells and cherries do not count. Click Claim prize if you win. You can reveal and claim through the 90th in-game day after purchase."),
            Kind.DRAW => Text(
                "1. 从 1–15 选 3 个不同号码，顺序随意。可在输入框填「1 2 3」，或展开「点选 3 个号码」逐个选择。已点选的号码再点一次可取消。「机选号码」只填号码。\n\n" +
                "2. 确认后点「购买一张 · ¥2」。扣款成功会打开票券，核对期号、开奖日和自己的号码。开奖按游戏日每 7 天进行一次，票上日期一到就自动对奖。\n\n" +
                "3. 与开奖号码相同的号码达到 3 个得 ¥500，达到 2 个得 ¥5，其余不中奖。开奖后到「我的票」查看命中数。中奖要领取，截止为开奖后第 90 个游戏日（含）。",
                "1. Pick three distinct numbers from 1–15, in any order. Type 1 2 3 or open Pick 3 numbers and select them. Click a selected number to clear it. Quick pick only fills the field.\n\n" +
                "2. Click Buy one · ¥2. After payment, the ticket opens. Check the issue, draw date and your picks. Draws recur every seven in-game days, and your ticket is checked automatically on its draw date.\n\n" +
                "3. Match three numbers for ¥500 or two for ¥5. Other results pay nothing. Check My tickets after the draw to see the match count. Claim any prize through the 90th in-game day after the draw."),
            Kind.DIGIT => Text(
                "1. 输入连续三位数字，例如「007」，允许重复，开头的 0 也要输入。「机选号码」可以代填，确认后再点「购买一张 · ¥3」。扣款成功后会打开票券，核对期号和开奖日。\n\n" +
                "2. 每 7 个游戏日开奖一次，票上开奖日一到就自动对奖。从最右边一位开始连续比对。末位不同就没有奖金。仅末位相同得 ¥6，仅末两位相同得 ¥50，三位全中得 ¥1,200。\n\n" +
                "3. 回「我的票」打开票券看开奖号码和命中位数。中奖要手动领取，截止为开奖后第 90 个游戏日（含）。",
                "1. Enter exactly three digits together, such as 007. Repeats are allowed. Include leading zeros. Quick pick fills the field for you. Click Buy one · ¥3 to pay, then check the issue and draw date on the ticket.\n\n" +
                "2. Draws recur every seven in-game days, and your ticket is checked on its draw date. Match consecutive digits from the right. A different last digit pays nothing. The last digit alone pays ¥6, the final two pay ¥50, and all three pay ¥1,200.\n\n" +
                "3. Open the ticket in My tickets to see the drawn number and match count. Claim any prize through the 90th in-game day after the draw."),
            Kind.LOTTO => Text(
                "1. 前区从 1–35 选 5 个不同号码，后区从 1–12 选 2 个不同号码。可用空格分隔手填，也可展开两组「点选」按钮。同一个数可以在两区各出现一次。「机选号码」会一起填好两区。\n\n" +
                "2. 点「购买一张 · ¥2」。扣款成功会打开票券。核对「前区 + 后区」、期号和开奖日期。每 7 个游戏日开奖，到了票上的日期自动按两区分别对奖。\n\n" +
                "3. 对照本页「固定奖金与概率」，例如 5+2 表示前区全中、后区全中。开奖后打开票券看命中和奖等。奖金固定，开奖后第 90 个游戏日仍可兑奖，过期后无法领取。",
                "1. Pick five distinct front numbers from 1–35 and two distinct back numbers from 1–12. Separate entries with spaces or open the two number pads. The same number may appear once in each zone. Quick pick fills both zones.\n\n" +
                "2. Click Buy one · ¥2. After payment, check Front + back, the issue and draw date on the ticket. Draws recur every seven in-game days. On the date shown, the game matches each zone separately.\n\n" +
                "3. See Fixed prizes and odds. For example, 5+2 means all front and back numbers matched. Open the ticket after the draw for both match counts and the prize tier. Prizes are fixed. Claim through the 90th in-game day after the draw."),
            _ => Text(shortRules.Zh, shortRules.En)
        };
        return steps + "\n\n" + Text(
        "批量购买时填 1–100 张，确认按钮会显示总价。每张独立生成，不会复用手选号码。成功后一次扣除工作室现金并打开批次。出票要在本局解锁针式、喷墨或激光打印技术之一。按钮灰色时，检查上方的打印技术要求、工作室现金和批量张数。若提示票夹已满，先到「我的票」处理已有票券。",
        "For a bulk purchase, enter 1–100 tickets and check the total on the purchase button. Each ticket is generated independently of your manual picks. After the studio pays the total, the order opens. Ticket sales require unlocked dot-matrix, inkjet or laser printing technology. If the purchase button is disabled, check the printer requirement, studio cash and quantity. If the binder is full, handle existing tickets in My tickets."
        );
    }

    internal static string LotteryBinder => Text(
        "1. 先选「散票」或「批次」，再用「全部票种」下拉框筛选。点票号打开单票，点带张数的批次行可查整批。如果看不到刚买的票，检查页签、票种和「只看待兑奖」，也可翻页或输入页码点「跳转」。\n\n" +
        "2. 顶部「购票」「已兑」「净损益」「待兑」统计所有票种。净损益是已兑奖金减购票支出。展开「奖金分布」可看已揭晓结果；待刮、待开奖的票要等结果。\n\n" +
        "3. 想腾出票夹空间，可点「清理已结算票券（保留累计统计）」再确认。它会移除未中奖和已兑奖的散票，以及整批已结算的批次；累计统计仍保留。散票最多保留 200 张。买新散票时若已满，系统会先找可归档的票，找不到就无法购买。",
        "1. Choose Singles or Orders, then use the All games dropdown. Click a ticket ID to open one ticket or an order row to see its tickets. If a recent purchase is missing, check the tab, game filter and Claimable only, or use the page controls.\n\n" +
        "2. The totals cover all games. Net is prizes collected minus purchase costs. Open Prize distribution to see revealed outcomes. Covered or pending tickets still need to be revealed or drawn.\n\n" +
        "3. To free room, click Clear settled tickets (keep lifetime totals) and confirm. This removes lost and claimed singles and fully settled orders. Singles have a 200-ticket limit. When the binder is full, a new single can only be bought if an eligible older ticket can be archived."
    );

    internal static string LotteryClaim => Text(
        "1. 兑奖点只列当前可兑的票。先看顶部「待兑」金额。有奖时可以点「全部兑奖」，把所有票种、所有散票和批次的可兑奖金一次领入工作室现金账户。切换页签或筛选只改变列表，全部兑奖的范围仍是整个票夹。\n\n" +
        "2. 想单独领，打开散票点「领取奖金」，或打开批次点「整批兑奖」。成功后会显示已兑张数和金额，对应票变为「已兑奖」。\n\n" +
        "3. 列表空或按钮灰色时，到「我的票」确认是否还要刮开、是否待开奖，或是否已经兑过、过期。票上「兑奖截止」当天仍能领。刮刮乐从购票日算 90 个游戏日，其他玩法从开奖日算。",
        "1. The Claim counter lists tickets that can be claimed now. Check the Unclaimed total. Claim all deposits all eligible prizes from every game, including singles and orders, into studio cash. Tabs and filters only change the list, not the Claim all scope.\n\n" +
        "2. To collect separately, open a single ticket and click Claim prize, or open an order and click Claim order. Success reports the number of tickets and the payout, and marks the tickets Claimed.\n\n" +
        "3. If the list is empty or the button disabled, check My tickets for covered, pending, claimed or expired tickets. The displayed Claim through date is inclusive. Scratch tickets have 90 in-game days from purchase. Draw tickets have 90 from the draw."
    );

    internal static string LotteryOrder => Text(
        "1. 先看顶部的购票日期、各状态张数和「兑奖截止」。刮刮乐可点「揭晓整批」刮完余下票，也可点下方票号逐张刮。其他票种等本批显示的日期开奖，「待开奖」会自动更新。\n\n" +
        "2. 看「待兑」张数和金额。点「整批兑奖」一次领取本批所有可兑奖金，即使列表只显示一页也会全部处理。成功后检查「已兑」张数和金额。想先检查中奖票，可用「只看待兑奖」和「排序 · 奖金优先」。\n\n" +
        "3. 批次列表最多保留 256 批。没有待刮、待开奖或待兑票时，可点「清理此批次」并确认。该批明细会移出列表，累计统计保留。点「返回」回原页面。",
        "1. Check the purchase date, status counts and claim deadline at the top. For a scratch order, Reveal order reveals all remaining tickets, or open individual tickets below. Other orders update automatically on the draw date shown.\n\n" +
        "2. Check the Unclaimed count and amount. Claim order collects every eligible prize in this order, across all pages. Check the Claimed count and Collected amount afterward. Use Claimable only and the Prize sort to find winning tickets.\n\n" +
        "3. The binder holds up to 256 orders. Once nothing is covered, pending or unclaimed, you can select Clear this order and confirm. The order leaves the list and lifetime totals remain. Use Back to return to where you opened it."
    );

    internal static string LotteryScratchTicket => Text(
        "1. 找到票上的六个格子，点写着「未刮开」的格子，或用「全部刮开」一次刮完。已揭晓的格子不能重刮。\n\n" +
        "2. 六格全开才显示是否中奖。变成「待兑奖」后点击「领取奖金」，到账后状态变为「已兑奖」。可在「兑奖截止」当天刮开和兑奖。\n\n" +
        "3. 点「返回」回原页面。从批次打开的单张票，领过之后同一张也会计入批次的已兑奖张数。",
        "1. Click a covered cell on the ticket, or use Reveal all cells to reveal all six. Each cell can only be revealed once.\n\n" +
        "2. The result appears once all six cells are revealed. If the status is Ready to claim, click Claim prize. When the prize is paid, the ticket becomes Claimed. The Claim through date is inclusive for both revealing and claiming.\n\n" +
        "3. Use Back to return to the previous page. If this ticket belongs to an order, claiming it here updates the order’s claimed count too."
    );

    internal static string LotteryDrawTicket => Text(
        "1. 先看「我的号码」或「前区 + 后区」，再核对本票期号和开奖日期。「待开奖」时等游戏日期推进，到了开奖日系统会自动对奖。\n\n" +
        "2. 开奖后本页显示「开奖号码」和命中数，适用时还显示奖等。状态为「待兑奖」时点「领取奖金」，到账后会显示「已兑奖」。如果没看到按钮，请先看当前状态和「兑奖截止」。\n\n" +
        "3. 想核对同一期的其他票，点「返回」回到打开此票的页面，再进对应票券。",
        "1. Check My numbers or Front + back, then check this ticket’s issue and draw date. If it is Awaiting draw, let the game calendar advance. The ticket is checked automatically on its draw date.\n\n" +
        "2. After the draw, check Winning numbers, matches and any prize tier. If the status is Ready to claim, click Claim prize. The ticket becomes Claimed once the prize is paid. If the button is missing, check the status and Claim through date.\n\n" +
        "3. To check another ticket for the same issue, use Back to return to the page you opened this ticket from."
    );
}
