extends SceneTree

# Runs against the existing managed assembly. The fixture arguments are untouched career saves.
var game: Node
var failed := false
var panel: Node

func _initialize():
	call_deferred("run")

func check(ok: bool, label: String) -> bool:
	if not ok:
		failed = true
		push_error("FRONTIER FAIL " + label)
	return ok

func frames(count: int = 3):
	for i in range(count):
		await process_frame

func state() -> Dictionary:
	return JSON.parse_string(game.call("BuildSaveJson"))

func restore(path: String) -> bool:
	game.call("CloseAll")
	if not check(game.call("ApplySaveSlot", path, false), "open save " + path):
		return false
	await frames(5)
	game.call("SetStudioClockPaused", true)
	game.call("CloseAll")
	await frames()
	return true

func open_tab(tab: String) -> bool:
	game.call("CloseAll")
	await frames()
	game.call("OpenFile", "app:industry")
	await frames()
	panel = game.find_child("IndustryChronicle", true, false)
	if not check(panel != null, "desktop app:industry"): return false
	var picker = panel.find_child("IndustrySectionPicker", true, false)
	var button = panel.find_child("IndustrySection_" + tab, true, false)
	if not check(button != null and not button.disabled, "tab " + tab): return false
	if button.is_visible_in_tree():
		button.emit_signal("pressed")
	else:
		if not check(picker != null and picker.is_visible_in_tree(), "compact navigation"): return false
		for i in range(picker.item_count):
			if picker.get_item_metadata(i) == tab:
				picker.select(i)
				picker.emit_signal("item_selected", i)
				break
	await frames()
	return true

func find_button(zh: String, en: String) -> Button:
	var scroll = panel.find_child("IndustryPageScroll", true, false)
	for b in scroll.find_children("*", "Button", true, false):
		if b.is_visible_in_tree() and not b.disabled and (zh in b.text or en in b.text): return b
	return null

func press(zh: String, en: String) -> bool:
	var b := find_button(zh, en)
	if not check(b != null, "visible enabled button " + en): return false
	print("FRONTIER PRESS ", b.text)
	b.emit_signal("pressed")
	await frames()
	return true

func save_slot(slot: String) -> bool:
	return check(game.call("ApplySaveSlot", slot, true), "save " + slot)

func technology(path: String):
	if not await restore(path) or not await open_tab("technology"): return
	var before := state()
	if not await press("存储体切换卡带", "Bank-switched"): return
	var started := state()
	var tech: Dictionary = started.industryCampaign.Technology
	if not check(tech.ActiveRouteId == "bank" and before.meta.Money - started.meta.Money == 14000, "bank route and quoted cash debit"): return
	var slot := "user://technology.json"
	if not save_slot(slot) or not await restore(slot): return
	if not check(state().industryCampaign.Technology.ActiveRouteId == "bank", "technology persisted"): return
	for i in range(3): game.call("OnMonthEnd")
	var after := state()
	var record = after.industryCampaign.Technology.Decisions.back()
	if not check(record != null and record.RouteId == "bank" and record.CompletedMonth == tech.RouteStartedMonth + 3 and after.industryCampaign.Technology.ActiveRouteId == "", "three monthly closes delivered bank route"): return
	print("FRONTIER PASS technology debit=14000 start=", tech.RouteStartedMonth, " finish=", record.CompletedMonth, " reload=true")

func crisis(path: String):
	if not await restore(path) or not await open_tab("crisis"): return
	var before := state()
	if not await press("指派工程人员", "Assign engineers"): return
	var after := state()
	var c: Dictionary = after.industryCampaign.Crisis
	var repaired: Array = c.Assets.filter(func(a): return a.Repaired == after.meta.Month)
	if not check(repaired.size() == 1 and c.AuditBusyUntil == after.meta.Month + 3 and before.meta.Money - after.meta.Money == 18000, "one repair, quote and audit booking"): return
	var slot := "user://audit.json"
	if not save_slot(slot) or not await restore(slot) or not await open_tab("crisis"): return
	if not check(state().industryCampaign.Crisis.Assets == c.Assets and find_button("指派工程人员", "Assign engineers") == null, "reloaded repair and busy control"): return
	print("FRONTIER PASS crisis debit=18000 repaired=", repaired[0].Name, " booked_until=", c.AuditBusyUntil, " reload=true")

func school_rows() -> Array:
	var rows := []
	var names := [["精品独立艺术派", "Independent studio"], ["硅谷硬核制造派", "Semiconductor manufacturer"], ["工具链标准制定派", "Toolchain standard setter"], ["蓝海性价比派", "Value hardware and first-party games"], ["开放数字渠道派", "Open digital distributor"], ["垂直整合派", "Vertically integrated studio"]]
	for pair in names:
		for label in panel.find_child("IndustryPageScroll", true, false).find_children("*", "Label", true, false):
			if label.is_visible_in_tree() and (label.text.begins_with(pair[0] + " · ") or label.text.begins_with(pair[1] + " · ")):
				rows.append(label.text)
	return rows

func schools(early: String, mature: String):
	if not await restore(early) or not await open_tab("endgame"): return
	var first := school_rows()
	if not check(first.size() == 6, "six early school scores"): return
	if not await restore(mature) or not await open_tab("endgame"): return
	var second := school_rows()
	if not check(second.size() == 6 and first != second, "six distinct schools respond to actual operations"): return
	print("FRONTIER PASS schools early=", first, " mature=", second)

func standard(path: String, fund_all: bool, receipt_fixture := false):
	if not await restore(path): return
	game.call("OnMonthEnd")
	if not await open_tab("crisis"): return
	var before := state()
	var wars: Array = before.industryCampaign.Crisis.Standards
	if not check(wars.size() > 0 and wars[0].Medium == "disc" and wars[0].Result == "", "disc adoption starts a contested vote"): return
	if not await press("让渡 20% 版税", "Concede 20%"): return
	var war: Dictionary = state().industryCampaign.Crisis.Standards[0]
	if not check(war.Deals.size() == 1 and is_equal_approx(war.RoyaltyShare, 0.8) and war.Read, "vote changes royalty contract"): return
	if fund_all:
		for i in range(war.Partners.size() - 1):
			if not await open_tab("crisis") or not await press("内容补贴", "Content grant"): return
		war = state().industryCampaign.Crisis.Standards[0]
		if not check(war.Deals.size() == war.Partners.size() and state().meta.Money < before.meta.Money, "funded remaining partners"): return
	var slot := "user://standard.json"
	if not save_slot(slot) or not await restore(slot): return
	for i in range(int(war.Deadline - state().meta.Month)):
		game.call("OnMonthEnd")
		if fund_all and int(state().meta.Month) == int(war.Opened) + 6:
			if not await open_tab("crisis"): return
			if find_button("内容补贴", "Content grant") != null:
				if not await press("内容补贴", "Content grant"): return
			war = state().industryCampaign.Crisis.Standards[0]
	var settled: Dictionary = state().industryCampaign.Crisis.Standards[0]
	if not check(settled.Result in ["won", "lost"] and settled.Deals == war.Deals, "contested vote settled after reload"): return
	if fund_all:
		if not check(settled.Result == "won", "majority won the standard"): return
		if not await royalty_quarters(receipt_fixture): return
		settled = state().industryCampaign.Crisis.Standards[0]
	else:
		if not check(settled.Result == "lost", "minority lost the standard"): return
	print("FRONTIER PASS standard paid=", settled.Royalties, " sponsor=", war.Sponsor, " partner=", war.Deals.keys(), " royalties=", war.RoyaltyShare, " deadline=", war.Deadline, " rival_counter=", settled.Counterparty, " result=", settled.Result, " impairment=", settled.Impairment)

func replay_patent_collection(before: Dictionary, after: Dictionary, billed: float) -> bool:
	var total := float(after.industryCampaign.Crisis.Standards[0].Royalties)
	if not save_slot("user://patent-paid-replay.json"): return false
	if not await restore("user://patent-pending.json"): return false
	game.call("OnMonthEnd")
	var replay := state()
	var first: Dictionary = after.industryCampaign.Kernel.Finance.Statements.back()
	var second: Dictionary = replay.industryCampaign.Kernel.Finance.Statements.back()
	if not check(replay.industryCampaign.Crisis.Standards[0].Royalties == total and first.Receipts == second.Receipts and first.Closing == second.Closing and billed == total - before.industryCampaign.Crisis.Standards[0].Royalties, "replay from pending yields identical charge, receipts and closing cash"): return false
	return await restore("user://patent-paid-replay.json")

# Exercise the collector independently while the shared retail callback is being wired.
# The only injected field is the invoice for an independently observed completed sale of the current SKU.
func inject_patent_receipt(before: Dictionary, after: Dictionary) -> bool:
	var war = after.industryCampaign.Crisis.Standards[0]
	var quarter := int(after.meta.Month / 3)
	var all_rows: Array = war.PatentInvoices.duplicate(true)
	for firm in after.industryCampaign.Rivals.Firms:
		if not war.Deals.has(firm.Name) or all_rows.any(func(i): return i.Quarter == quarter and i.Buyer == firm.Name): continue
		var bid = war.get("PlayerTerms", {}).get(firm.Name, 0) + {"grant":2.0,"share":1.3,"cross":2.2}[war.Deals[firm.Name]]
		if bid <= war.get("SponsorTerms", {}).get(firm.Name, 0) + (1.65 if firm.Name == war.Counterparty else 1.0): continue
		var old: Dictionary = before.industryCampaign.Rivals.Firms.filter(func(f): return f.Name == firm.Name)[0]
		var key := str(int(old.ModelQuarter))
		if old.ModelQuarter != firm.ModelQuarter or not firm.ShippedModels.has(key) or firm.ShippedModels[key].Medium != 1: continue
		var units := int(firm.ShippedModels[key].Players - old.ShippedModels.get(key, {}).get("Players", 0))
		if units <= 0: continue
		var items := [{"ModelQuarter": int(old.ModelQuarter), "Units": units, "UnitPrice": old.Price}]
		var previous_rows: Array = all_rows.filter(func(i): return i.Buyer == firm.Name)
		var carry: float = previous_rows.back().Outstanding if not previous_rows.is_empty() else 0.0
		all_rows.append({"BroughtForward": carry, "Quarter": quarter, "DeliveredMonth": int(after.meta.Month), "Buyer": firm.Name, "Share": war.RoyaltyShare, "Lines": items})
	if all_rows.size() == war.PatentInvoices.size(): return true
	var raw: String = game.call("BuildSaveJson")
	var start = raw.find('"PatentInvoices"')
	if not check(start >= 0, "invoice fixture has a serialized ledger"): return false
	start = raw.find("[", start)
	var depth := 1
	var finish = start + 1
	while depth > 0 and finish < raw.length():
		if raw[finish] == "[": depth += 1
		if raw[finish] == "]": depth -= 1
		finish += 1
	if not check(depth == 0, "bounded invoice array"): return false
	var file := FileAccess.open("user://observed-invoice.json", FileAccess.WRITE)
	var additions: Array = all_rows.slice(war.PatentInvoices.size())
	var serialized := JSON.stringify(additions)
	var delimiter := "" if war.PatentInvoices.is_empty() else ","
	file.store_string(raw.substr(0,finish - 1) + delimiter + serialized.substr(1) + raw.substr(finish))
	file.close()
	print("FRONTIER RESULT injected observed sale invoice quarter=", quarter, " count=", all_rows.size() - war.PatentInvoices.size())
	return await restore("user://observed-invoice.json")

func royalty_quarters(receipt_fixture: bool) -> bool:
	var quarters := {}
	var receipts := {}
	var unpaid := {}
	var reload_pending := false
	for n in range(12):
		var before := state()
		game.call("OnMonthEnd")
		var after := state()
		var month := int(after.meta.Month)
		if receipt_fixture and month % 3 == 0:
			if not await inject_patent_receipt(before, after): return false
			after = state()
		var war: Dictionary = after.industryCampaign.Crisis.Standards[0]
		var billed := 0.0
		if month % 3 == 0:
			for firm in after.industryCampaign.Rivals.Firms:
				if not war.Deals.has(firm.Name): continue
				var old = before.industryCampaign.Rivals.Firms.filter(func(f): return f.Name == firm.Name)
				var matching: Array = war.PatentInvoices.filter(func(row): return row.Quarter == int(month / 3) and row.Buyer == firm.Name)
				var shipped_disc := 0
				for model in firm.ShippedModels:
					if firm.ShippedModels[model].Medium == 1:
						shipped_disc += int(firm.ShippedModels[model].Players - old[0].ShippedModels.get(model, {}).get("Players", 0))
				var player_bid = war.get("PlayerTerms", {}).get(firm.Name, 0) + {"grant":2.0,"share":1.3,"cross":2.2}[war.Deals[firm.Name]]
				var rival_bid = war.get("SponsorTerms", {}).get(firm.Name, 0) + (1.65 if firm.Name == war.Counterparty else 1.0)
				var supports = player_bid > rival_bid
				if shipped_disc > 0 and supports: print("FRONTIER DELIVERY eligible month=", month, " buyer=", firm.Name, " actual_units=", shipped_disc, " invoices=", matching.size())
				if not check(matching.size() == (1 if shipped_disc > 0 and supports else 0), "all eligible deliveries invoiced, cartridge deliveries excluded"): return false
		for invoice in war.get("PatentInvoices", []):
			var key := "%d/%s" % [invoice.Quarter, invoice.Buyer]
			var previous = before.industryCampaign.Rivals.Firms.filter(func(f): return f.Name == invoice.Buyer)
			var current = after.industryCampaign.Rivals.Firms.filter(func(f): return f.Name == invoice.Buyer)
			if invoice.DeliveredMonth == month:
				if not check(not receipts.has(key) and previous.size() == 1 and current.size() == 1, "one invoice per buyer and quarter"): return false
				var shipped := 0
				var gross := 0.0
				for row in invoice.Lines:
					var model := str(int(row.ModelQuarter))
					var delivered = current[0].ShippedModels[model].Players - previous[0].ShippedModels.get(model, {}).get("Players", 0)
					if not check(delivered == row.Units and current[0].ShippedModels[model].Medium == 1 and row.UnitPrice > 0, "only actual disc deliveries at the SKU price"): return false
					if row.ModelQuarter == previous[0].ModelQuarter and not check(is_equal_approx(row.UnitPrice, previous[0].Price), "current generation sale price"): return false
					shipped += int(delivered)
					gross += delivered * row.UnitPrice
				if not check(shipped == invoice.Units and is_equal_approx(invoice.Due, gross * 0.008) and is_equal_approx(invoice.BroughtForward, unpaid.get(invoice.Buyer, 0.0)), "one manufacturer invoice at its retained share"): return false
				receipts[key] = invoice.Units
				print("FRONTIER DELIVERY invoice ", JSON.stringify(invoice))
				if not reload_pending:
					if not save_slot("user://patent-pending.json") or not await restore("user://patent-pending.json"): return false
					reload_pending = true
			if invoice.CollectedMonth == month:
				var ledger: Array = after.studioFinance.Cashbook.filter(func(e): return e.ReasonKey == "industry.tech.tx.royalty" and e.Detail == invoice.Buyer and e.Amount == invoice.Paid and not before.studioFinance.Cashbook.has(e))
				if not check(receipts.has(key) and invoice.CollectedMonth == invoice.DeliveredMonth + 1 and invoice.Paid > 0 and invoice.Paid <= invoice.Due + invoice.BroughtForward and is_equal_approx(invoice.Outstanding, invoice.Due + invoice.BroughtForward - invoice.Paid) and absf(invoice.PayerOpening - invoice.PayerClosing - invoice.Paid) < 0.1 and ledger.size() == 1, "unique collection from delivered invoice in the cashbook"): return false
				unpaid[invoice.Buyer] = invoice.Outstanding
				billed += invoice.Paid
				quarters[int(invoice.Quarter)] = true
				print("FRONTIER RESULT collected ", key, " paid=", invoice.Paid, " due=", invoice.Due, " carry=", invoice.BroughtForward, " outstanding=", invoice.Outstanding, " payer=", [invoice.PayerOpening, invoice.PayerClosing], " cash_entry=", ledger[0].Amount, " month=", month)
		if billed > 0 or war.Royalties != before.industryCampaign.Crisis.Standards[0].Royalties:
			print("FRONTIER RESULT royalties month=", month, " royalty_delta=", war.Royalties - before.industryCampaign.Crisis.Standards[0].Royalties, " invoiced_cash=", billed)
		if not check(is_equal_approx(war.Royalties - before.industryCampaign.Crisis.Standards[0].Royalties, billed), "cumulative royalties match only current deposits"): return false
		if billed > 0:
			var statement: Dictionary = after.industryCampaign.Kernel.Finance.Statements.back()
			if not check(statement.Month == month and statement.Receipts >= billed and absf(statement.Closing - statement.Opening - statement.Receipts + statement.Payments) < 0.01, "monthly receipts and wallet reconcile"): return false
			if quarters.size() == 1 and not await replay_patent_collection(before, after, billed): return false
			if not save_slot("user://patent-collected.json") or not await restore("user://patent-collected.json"): return false
		elif quarters.size() >= 2:
			var keys: Array = quarters.keys()
			return check(keys[-1] == keys[-2] + 1 and reload_pending, "two consecutive delivered quarters, reloaded before and after payment")
	return check(false, "two paid disc quarters")

func standard_stock():
	if not await restore("res://stock.json"): return
	game.call("OnMonthEnd")
	var war = state().industryCampaign.Crisis.Standards[0]
	for i in range(int(war.Deadline - state().meta.Month - 1)): game.call("OnMonthEnd")
	var before := state()
	game.call("OnMonthEnd")
	var lost := state()
	var stock: Dictionary = lost.industryCampaign.Hardware.Products[0]
	var receivable: Dictionary = lost.industryCampaign.Crisis.Standards[0]
	print("FRONTIER RESULT stock month=", lost.meta.Month, " on_hand=", stock.Inventory, " book=", stock.InventoryValue, " unit=", stock.InventoryUnitBom, " loss=", receivable.Impairment)
	if not check(before.industryCampaign.Hardware.Products[0].Inventory == 4 and stock.Inventory == 10 and stock.InventoryValue == 650 and stock.InventoryUnitBom == 65 and receivable.get("StockImpairment", -1) == 350, "same-month delivered lot impaired with on-hand stock; future delivery excluded"): return
	if not save_slot("user://stock-loss.json") or not await restore("user://stock-loss.json"): return
	game.call("OnMonthEnd")
	var after := state()
	stock = after.industryCampaign.Hardware.Products[0]
	if not check(stock.Inventory == 15 and stock.InventoryValue == 1150 and is_equal_approx(stock.InventoryUnitBom, 1150.0/15) and after.industryCampaign.Crisis.Standards[0].StockImpairment == 350, "later receipt at actual cost retains the written-down opening basis"): return
	print("FRONTIER PASS stock delivered=6+5 stock=4->10->15 loss=350 carried=650 mixed=", stock.InventoryValue, " unit=", stock.InventoryUnitBom)

func refit_last_line(line_count: int, optical: bool) -> bool:
	if not await open_tab("hardware"): return false
	if not await press("生产线", "Production lines"): return false
	var page = panel.find_child("IndustryPageScroll", true, false)
	var pickers: Array = page.find_children("*", "OptionButton", true, false).filter(func(p): return p.get_item_text(p.item_count - 1) in ["光盘压制", "Optical disc pressing"])
	if not check(pickers.size() == line_count, "optical picker on each line"): return false
	var picker = pickers.back()
	var index = picker.item_count - 1 if optical else 0
	picker.select(index)
	picker.emit_signal("item_selected", index)
	var buttons: Array = page.find_children("*", "Button", true, false).filter(func(button): return "改装封装工位" in button.text or "Refit packaging station" in button.text)
	buttons.back().emit_signal("pressed")
	await frames()
	return true

func impairment(path: String, separate_months := false, retire_early := false):
	if not await restore(path) or not await open_tab("hardware"): return
	if not await press("生产线", "Production lines"): return
	var initial := state()
	if not await press("按标准布局建造", "with standard layout"): return
	var built := state()
	var owner = built.industryCampaign.Hardware.Lines.back().CapitalId
	var base_price: float = initial.meta.Money - built.meta.Money
	if separate_months: game.call("OnMonthEnd")
	var refit_opening: float = state().meta.Money
	if not await refit_last_line(built.industryCampaign.Hardware.Lines.size(), true): return
	var fitted := state()
	var price: float = refit_opening - fitted.meta.Money
	var lots: Array = fitted.industryCampaign.Kernel.Finance.Assets.filter(func(a): return a.Owner == owner)
	print("FRONTIER RESULT capital owner=", owner, " base_paid=", base_price, " refit_paid=", price, " lots=", JSON.stringify(lots))
	var tools: Array = lots.filter(func(a): return a.Cost == price and (a.get("OpticalTooling",false) or separate_months and a.Start == fitted.meta.Month + 1))
	if not check(lots.size() == 2 and tools.size() == 1 and lots.any(func(a): return not a.get("OpticalTooling",false) and a.Cost == base_price), "base and tooling separately trace to actual payments"): return
	if retire_early:
		for i in range(2): game.call("OnMonthEnd")
		var before_refit := state()
		if not await refit_last_line(built.industryCampaign.Hardware.Lines.size(), false): return
		var switched := state()
		var finance: Dictionary = switched.industryCampaign.Kernel.Finance
		var receipts: Array = finance.BasisVouchers.filter(func(v): return v.Owner == owner and v.Disposed)
		var lives: Array = JSON.parse_string(FileAccess.get_file_as_string("res://scripts/IndustryKernel/balance_config.json")).AssetLifeYears
		var life: float = tools[0].RemainingLifeMonths if tools[0].get("RemainingLifeMonths") != null else 12.0 * lives[int(tools[0].Kind)]
		var expected: float = price * clampf(1 - (switched.meta.Month + 1 - tools[0].Start) / life, 0, 1)
		if not check(switched.industryCampaign.Hardware.Lines.back().Tooling == 0 and absf(before_refit.meta.Money - switched.meta.Money - price) < 0.1 and receipts.size() == 1 and is_equal_approx(finance.Pending.DisposedBasis, expected) and not finance.Assets.any(func(asset): return asset.Owner == owner and asset.get("OpticalTooling", false)), "manual refit pays only new tooling and retires old optical component"): return
		game.call("OnMonthEnd")
		if not check(is_equal_approx(state().industryCampaign.Kernel.Finance.Statements.back().DisposalGain, -expected), "monthly noncash disposal at manual refit"): return
		if not save_slot("user://early-refit.json") or not await restore("user://early-refit.json"): return
		var deadline: int = state().industryCampaign.Crisis.Standards[0].Deadline
		for i in range(deadline - int(state().meta.Month)): game.call("OnMonthEnd")
		var closed := state()
		var loss: Dictionary = closed.industryCampaign.Crisis.Standards[0]
		var ledger: Dictionary = closed.industryCampaign.Kernel.Finance
		if not check(loss.Result == "lost" and loss.ToolingImpairment == 0 and ledger.Statements.back().DisposalGain == 0 and ledger.BasisVouchers.filter(func(v): return v.Owner == owner and v.Disposed) == receipts and ledger.Assets.any(func(asset): return asset.Owner == owner and asset.Cost == base_price), "vote preserves refitted plant and records no second disposal"): return
		print("FRONTIER PASS early refit owner=", owner, " original_basis=", base_price, " retired=", expected, " vote_month=", deadline, " vote_disposal=", ledger.Statements.back().DisposalGain)
		return
	game.call("OnMonthEnd")
	var war: Dictionary = state().industryCampaign.Crisis.Standards[0]
	for i in range(int(war.Deadline - state().meta.Month)): game.call("OnMonthEnd")
	var after := state()
	var settled: Dictionary = after.industryCampaign.Crisis.Standards[0]
	var line: Dictionary = after.industryCampaign.Hardware.Lines.back()
	var fin: Dictionary = after.industryCampaign.Kernel.Finance
	var statement: Dictionary = fin.Statements.back()
	var vouchers: Array = fin.BasisVouchers.filter(func(v): return v.Owner == owner and v.Disposed)
	var life_years: Array = JSON.parse_string(FileAccess.get_file_as_string("res://scripts/IndustryKernel/balance_config.json")).AssetLifeYears
	var life: float = tools[0].RemainingLifeMonths if tools[0].get("RemainingLifeMonths") != null else 12.0 * life_years[int(tools[0].Kind)]
	var book: float = price * clampf(1 - (war.Deadline - tools[0].Start) / life, 0, 1)
	var remaining: Array = fin.Assets.filter(func(a): return a.Owner == owner)
	if not check(settled.Result == "lost" and is_equal_approx(settled.ToolingImpairment,book) and is_equal_approx(settled.Impairment, book + settled.StockImpairment) and line.Tooling == 0 and line.RetoolUntil == war.Deadline + 3, "write off remaining tooling basis; base becomes usable"): return
	if not check(vouchers.size() == 1 and vouchers[0].RecordedMonth == war.Deadline and is_equal_approx(vouchers[0].CarryingValue,book) and remaining.size() == 1 and remaining[0].Cost == base_price, "only the dedicated asset retired"): return
	if not check(is_equal_approx(statement.DisposalGain, -book) and absf(statement.Closing - statement.Opening - statement.Receipts + statement.Payments) < 0.01 and is_equal_approx(statement.Profit, statement.Income - statement.OperatingExpense - statement.Interest - statement.Depreciation - book), "noncash loss reconciles profit and cash"): return
	var slot := "user://impairment.json"
	if not save_slot(slot) or not await restore(slot): return
	game.call("OnMonthEnd")
	var next := state()
	if not check(next.industryCampaign.Crisis.Standards[0].Impairment == settled.Impairment and next.industryCampaign.Kernel.Finance.BasisVouchers == fin.BasisVouchers and next.industryCampaign.Kernel.Finance.Statements.back().DisposalGain == 0, "no repeated retirement after reload"): return
	print("FRONTIER PASS impairment owner=", owner, " base_cost=", base_price, " tooling_cost=", price, " book=", book, " disposal=", statement.DisposalGain, " payments=", statement.Payments, " restart=", line.RetoolUntil)

# Inject only an overdue rent balance and a second missed payment. The next real close runs the third default.
func recovery(path: String):
	if not await restore(path): return
	var fixture := state()
	fixture.meta.Money = 0
	fixture.studioSolvency.Defaults = 2
	fixture.studioSolvency.Rent = 50000000
	var file := FileAccess.open("user://distressed.json", FileAccess.WRITE)
	var raw: String = game.call("BuildSaveJson")
	var numeric := RegEx.new()
	for pair in [["Money", "0"], ["Defaults", "2"], ["Rent", "50000000"]]:
		numeric.compile('("' + pair[0] + '"\\s*:\\s*)[0-9.eE+-]+')
		raw = numeric.sub(raw, '"' + pair[0] + '":' + pair[1])
	file.store_string(raw)
	file.close()
	if not await restore("user://distressed.json"): return
	game.call("OnMonthEnd")
	var after := state()
	var f: Dictionary = after.industryCampaign.Frontiers
	if not check(f.RecoveryMonth == after.meta.Month and f.Restructurings == 1 and f.PledgedReceipts > 0 and after.industryCampaign.Hardware.Lines.is_empty() and after.studioSolvency.Defaults == 0, "overdue balance converted after liquidation"): return
	if not check(after.employees.size() > 0 and after.employees.size() < fixture.employees.size() and after.industryCampaign.Technology.Decisions == fixture.industryCampaign.Technology.Decisions, "retain core workers and technical history"): return
	var slot := "user://restructured.json"
	if not save_slot(slot) or not await restore(slot) or not await open_tab("endgame"): return
	if not check(state().industryCampaign.Frontiers.Restructurings == 1, "reorganization persisted"): return
	print("FRONTIER PASS recovery stress_fixture=true month=", f.RecoveryMonth, " claims=", f.PledgedReceipts, " staff=", fixture.employees.size(), "->", after.employees.size(), " sold_lines=", fixture.industryCampaign.Hardware.Lines.size())

func endless(path: String):
	if not await restore(path) or not await open_tab("endgame"): return
	var signed_record: Dictionary = state().industryCampaign.Frontiers
	if not check(signed_record.CeremonyMonth >= 0, "signed career chronicle"): return
	if not await press("创作者", "Creator"): return
	var creator: Dictionary = state().industryCampaign.Frontiers
	if not check(creator.DisabledRules.size() == 5, "creator disables all five rules"): return
	if not await open_tab("endgame"): return
	var rule := find_button("晶圆厂成本", "fabrication plant costs") as CheckButton
	if not check(rule != null and not rule.button_pressed, "individual fab cost toggle"): return
	rule.button_pressed = true
	await frames()
	var slot := "user://endless.json"
	if not save_slot(slot) or not await restore(slot) or not await open_tab("endgame"): return
	var custom: Dictionary = state().industryCampaign.Frontiers
	if not check(custom.DisabledRules.size() == 4 and not "fab_cost" in custom.DisabledRules and custom.SignedHighlights == signed_record.SignedHighlights, "four disabled rules and signed history persisted"): return
	if not await press("帝国", "Empire"): return
	if not check(state().industryCampaign.Frontiers.DisabledRules.is_empty(), "empire enables all five"): return
	print("FRONTIER PASS endless first=", custom.FirstWall, " signature=", custom.CeremonyMonth, " disabled=5/4/0 reload=true")

func os_link(path: String):
	if not await restore(path) or not await open_tab("technology"): return
	var page = panel.find_child("IndustryPageScroll", true, false)
	var selected := false
	for picker in page.find_children("*", "OptionButton", true, false):
		for i in range(picker.item_count):
			if "图形 API 碎片化" in picker.get_item_text(i) or "Graphics API fragmentation" in picker.get_item_text(i):
				picker.select(i)
				picker.emit_signal("item_selected", i)
				selected = true
	if not check(selected, "graphics API wall in CTO proposals"): return
	await frames()
	if not await press("前往操作系统实验室", "operating system lab"): return
	var os_picker = game.find_child("OsReferenceHardware", true, false)
	if not check(os_picker != null and os_picker.is_visible_in_tree(), "OS laboratory visible with a hardware target"): return
	print("FRONTIER PASS os technology proposal opened the OS research laboratory")

func workforce_status() -> Dictionary:
	return JSON.parse_string(game.call("IndustryFrontierWorkforceStatus"))

func workforce_desks(available: bool) -> bool:
	var status := workforce_status()
	if not check(is_equal_approx(status.total, status.named + status.statistical) and status.statistical == maxi(0, int(status.raw - status.locked)), "one named pool plus net statistical software lab staff"): return false
	if not await open_tab("technology"): return false
	var lab = panel.find_child("FrontierResearchStaff", true, false)
	if not check(lab != null and lab.is_visible_in_tree(), "technology workspace headcount"): return false
	var text: String = lab.text
	var marker := "%s / 4" % String.num(status.total, 2).trim_suffix(".00").trim_suffix(".0")
	if not check(marker in text, "workspace shows computed full-time equivalents"): return false
	panel.find_child("TechnologyMicro", true, false).emit_signal("pressed")
	await frames()
	var branch = panel.find_child("TechBranch_walls", true, false)
	if not check(branch != null, "technology frontier topology"): return false
	branch.emit_signal("pressed")
	await frames()
	var visible_row := false
	for label in panel.find_children("*", "Label", true, false):
		if label.is_visible_in_tree() and (label.text.begins_with("研究团队") or label.text.begins_with("Research staff")) and marker in label.text:
			visible_row = true
	if not check(visible_row, "technology topology agrees with workspace"): return false
	if not await open_tab("endgame"): return false
	var endgame = panel.find_child("FrontierResearchStaff", true, false)
	if not check(endgame != null and endgame.text == text, "endgame and workspace show identical named and net division staffing"): return false
	return check((find_button("资助或恢复经验证", "Fund or resume Verified") != null) == available and status.gate == available, "actual endgame pilot button matches research gate")

func workforce(path: String):
	if not await restore(path): return
	var observed := false
	for turn in range(490):
		game.call("IndustryFrontierWorkforceStep")
		var snap := workforce_status()
		if snap.qualified and snap.readiness >= 100 and snap.locked > 0 and snap.raw >= 12 and snap.cash > 2000000:
			if snap.statistical >= 4 and snap.statistical <= 5 and snap.gate and snap.named > 0:
				observed = true
				break
			if snap.statistical < 4: game.call("IndustryFrontierWorkforceOrder", "hire")
		game.call("OnMonthEnd")
		if turn % 6 == 0: await frames(1)
	if not observed: print("FRONTIER WORKFORCE STOP ", workforce_status())
	if not check(observed, "career produced a qualified statistical software lab"): return
	var before := workforce_status()
	if not check(before.namedCount == 1 and before.named < 4, "single named employee cannot open the pilot alone") or not await workforce_desks(true): return
	if not check(game.call("IndustryFrontierWorkforceOrder", "support"), "launch an additional commercial software product"): return
	var busy := workforce_status()
	if not check(busy.raw == before.raw and busy.named == before.named and busy.locked > before.locked and busy.total < 4 and busy.knowledge == before.knowledge, "new maintenance commitments reduce only statistical staffing"): return
	if not await workforce_desks(false): return
	var slot := "user://division-workforce.json"
	if not save_slot(slot) or not await restore(slot) or not await workforce_desks(false): return
	for turn in range(12):
		game.call("IndustryFrontierWorkforceOrder", "hire")
		game.call("OnMonthEnd")
		if workforce_status().gate: break
	var restored := workforce_status()
	if not await workforce_desks(true) or not await press("资助或恢复经验证", "Fund or resume Verified"): return
	game.call("OnMonthEnd")
	var project: Dictionary = state().industryCampaign.Frontiers.Projects.get("compiler", {})
	if not check(project.get("Proof", 0) > 0 and project.get("Spent", 0) > 0, "statistical researchers delivered a paid pilot month"): return
	print("FRONTIER PASS workforce before=", JSON.stringify(before), " busy=", JSON.stringify(busy), " recovered=",JSON.stringify(restored), " proof=",project.Proof," spent=",project.Spent," reload=true")

func career_delivery(save: Dictionary, school: String) -> Dictionary:
	var industry: Dictionary = save.industryCampaign
	var record: Dictionary = industry.Frontiers
	var project_wall: String = record.FirstWall if not record.FirstWall.is_empty() else record.Active
	var project: Dictionary = record.Projects.get(project_wall, {})
	var handheld := 0
	var asic := 0
	var devices := {}
	var handheld_ids := []
	for device in industry.Hardware.Products:
		if device.Blueprint.Form == 5 and device.Blueprint.Price == 119:
			handheld += int(device.PlayerUnits)
			handheld_ids.append(device.Id)
		if device.Blueprint.Asic: asic += int(device.ShippedUnits)
		var first = device.get("FirstSale")
		devices[device.Name] = {"shipped": device.ShippedUnits, "first_sale": first.Month if first is Dictionary else -1, "launch": device.LaunchMonth, "steppings": device.PaidMaskRepairs, "bid": device.Blueprint.Bid}
	var games := 0
	var handheld_titles := 0
	var reviewed_handheld := 0
	var first_handheld := {}
	for game_project in save.projects:
		if not game_project.get("released", false): continue
		var reviewed: bool = game_project.get("reviewScore", 0) >= 75
		if reviewed: games += 1
		var design = game_project.get("blueprint")
		var machine = design.get("Target") if design is Dictionary else null
		if machine is Dictionary and machine.ProductId in handheld_ids and machine.Specification.Form == 5 and game_project.get("sales", 0) > 0:
			handheld_titles += 1
			if reviewed: reviewed_handheld += 1
			if first_handheld.is_empty() or game_project.originMonth < first_handheld.month:
				first_handheld = {"title": game_project.name, "month": game_project.originMonth, "device": machine.Name, "units": game_project.sales, "revenue": game_project.revenue, "review": game_project.reviewScore}
	var sdk: String = project.get("Flagship", "")
	var qualifies := false
	match school:
		"indie": qualifies = games > 0 and industry.Hardware.Products.is_empty() and sdk.length() > 0 and not sdk.begins_with("@")
		"value": qualifies = reviewed_handheld > 0 and handheld > 0
		"foundry": qualifies = games == 0 and save.projects.is_empty() and industry.Hardware.Products.is_empty() and record.FoundryReceipts > 0
		"tools": qualifies = save.projects.is_empty() and industry.Hardware.Products.is_empty() and industry.OperatingSystem.Release != null and industry.Empire.Products.size() > 0 and sdk == "@software"
		"store": qualifies = industry.Commerce.Platform == "open" and industry.Commerce.Trials.get("store", {}).get("Proven", -1) >= 0 and sdk == "@store"
		"integrated": qualifies = games > 0 and not first_handheld.is_empty() and first_handheld.revenue > 0 and asic > 0 and industry.Technology.ToolchainFlagships > 0
	var hardware := school in ["value", "foundry", "integrated"]
	var floor_value := 60 if hardware else 100
	var commercial: bool = project.get("Stage", -1) == 3 and project.get("Validation", 0) >= floor_value and project.get("Lots", 0) > 0 and (not hardware or project.get("Accepted", 0) > 0)
	return {
		"qualifies": qualifies, "commercial": commercial, "wall": record.FirstWall,
		"project_wall": project_wall, "route": project.get("Route", ""), "stage": project.get("Stage", -1),
		"yield_or_progress": project.get("Validation", 0), "lots": project.get("Lots", 0),
		"accepted": project.get("Accepted", 0), "spent": project.get("Spent", 0),
		"validation_month": project.get("ValidationMonth", -1), "shipment_month": project.get("ShippedMonth", -1),
		"sdk_or_game": sdk, "handheld_units": handheld, "devices": devices, "first_handheld_game": first_handheld,
		"operating_flow": save.studioSolvency.OperatingFlow, "defaults": save.studioSolvency.Defaults,
		"loan": save.loan.principal, "empire_arrears": industry.Empire.Arrears,
		"sold_first_party_handheld_titles": handheld_titles, "reviewed_handheld_titles": reviewed_handheld,
		"asic_units": asic, "toolchain_flagships": industry.Technology.ToolchainFlagships,
		"reviewed_games": games, "rent_receipts": record.FoundryReceipts, "restructurings": record.Restructurings
	}

# Resume the frozen QA failure and change just the component's tender on its sales desk.
func resume_integrated(path: String):
	if not await restore(path): return
	var source := state()
	var chips: Array = source.industryCampaign.Hardware.Products.filter(func(p): return p.Blueprint.Asic)
	if not check(chips.size() == 1 and chips[0].ShippedUnits == 0 and chips[0].RespinDue == 0 and chips[0].PaidMaskRepairs == 2 and chips[0].InTransit.is_empty() and chips[0].LastSale.Orders > 0, "frozen QA chip cleared, ordered but never produced"): return
	if not await open_tab("hardware") or not await press("出货与回款", "Shipments and receipts"): return
	var page = panel.find_child("IndustryPageScroll", true, false)
	var selected := false
	for picker in page.find_children("*", "OptionButton", true, false):
		if picker.get_item_text(picker.selected) == chips[0].Name: selected = true
	if not check(selected, "QA component selected on the product sales desk"): return
	var priority := false
	for picker in page.find_children("*", "OptionButton", true, false):
		if picker.item_count == 2 and ("优先报价" in picker.get_item_text(1) or "Priority bid" in picker.get_item_text(1)):
			print("FRONTIER RESULT tender ", picker.get_item_text(0), " -> ", picker.get_item_text(1))
			picker.select(1)
			picker.emit_signal("item_selected", 1)
			priority = true
	if not check(priority and state().industryCampaign.Hardware.Products.back().Blueprint.Bid == 1, "priority quote accepted"): return
	game.call("OnMonthEnd")
	var booked := state()
	var chip: Dictionary = booked.industryCampaign.Hardware.Products.back()
	if not check(chip.LastSale.External > 0 and chip.LastSale.ProductionCost > 0 and chip.ShippedUnits == 0 and not chip.InTransit.is_empty(), "first prepaid order with zero sales"): return
	var lot: Dictionary = chip.InTransit[0]
	var lag: int = lot.DueMonth - booked.meta.Month
	if not check(lag == 3 + booked.industryCampaign.Hardware.Engineering.PdkDelay, "priority lead and actual delay"): return
	if not save_slot("user://chip-intransit.json") or not await restore("user://chip-intransit.json"): return
	if not check(state().industryCampaign.Hardware.Products.back().InTransit[0] == lot, "original payment and due month survive reload"): return
	for i in range(lag):
		game.call("OnMonthEnd")
		var after := state()
		chip = after.industryCampaign.Hardware.Products.back()
		if after.meta.Month < lot.DueMonth and not check(chip.ShippedUnits == 0 and chip.InTransit.has(lot), "no early delivery"): return
	if not check(chip.FirstSale.Month == lot.DueMonth and chip.FirstSale.Units > 0 and chip.FirstSale.HardwareGross > 0 and not chip.InTransit.has(lot), "first shipment settled on due month"): return
	print("FRONTIER PASS QA resume chip=", chip.Name, " prepaid_month=", booked.meta.Month, " lot=", JSON.stringify(lot), " paid=", chip.FirstSale.HardwareGross, " first_month=", chip.FirstSale.Month, " units=", chip.FirstSale.Units)

# Keep the established console on the studio line. The handheld gets economy orders, the ASIC bids for priority.
func reserve_handheld_capacity(products: Array) -> bool:
	var homes: Array = products.filter(func(p): return p.Blueprint.Form == 4 and p.ShippedUnits > 0)
	if homes.is_empty() or not products.any(func(p): return p.Blueprint.Form == 5): return false
	var home: Dictionary = homes[0]
	if not home.Overflow: return true
	if not await open_tab("hardware") or not await press("出货与回款", "Shipments and receipts"): return false
	var page = panel.find_child("IndustryPageScroll", true, false)
	for picker in page.find_children("*", "OptionButton", true, false):
		for index in range(picker.item_count):
			if picker.get_item_text(index) == home.Name:
				picker.select(index)
				picker.emit_signal("item_selected", index)
				await frames()
				if not await open_tab("hardware") or not await press("出货与回款", "Shipments and receipts"): return false
				var toggle = find_button("将超过自有产能的订单", "Send orders beyond in-house capacity") as CheckButton
				if not check(toggle != null and toggle.button_pressed, "home console overflow currently enabled"): return false
				toggle.button_pressed = false
				var updated: Array = state().industryCampaign.Hardware.Products.filter(func(p): return p.Id == home.Id)
				game.call("CloseAll")
				if not check(updated.size() == 1 and not updated[0].Overflow, "home returns standard foundry capacity to handheld"): return false
				print("FRONTIER RESULT reserve standard foundry for handheld month=", state().meta.Month, " home=", home.Name)
				return true
	return check(false, "home console in product selector")

func career(path: String, school: String):
	if not await restore(path): return
	var origin := state()
	if not check(origin.meta.Month == 0 and origin.meta.CampaignStartYear == 1980 and origin.industryCampaign.Kernel.Month == 0, "1980 origin and month zero"): return
	origin.clear()
	if not check(game.has_method("IndustryFrontierCareerStep"), "central Debug build with career commands"): return
	var supply_configured := false
	for month in range(600):
		game.call("IndustryFrontierCareerStep", school)
		if school == "integrated" and not supply_configured and month >= 120 and month % 3 == 0:
			supply_configured = await reserve_handheld_capacity(state().industryCampaign.Hardware.Products)
			if failed: return
		game.call("OnMonthEnd")
		if month % 6 == 0: await frames(1)
		if month % 12 == 11 or month >= 537:
			var result: Dictionary = JSON.parse_string(game.call("IndustryFrontierCareerResult"))
			if result.closed != month + 1 or not result.clock:
				print("FRONTIER STOP ", school, " ", result)
				save_slot("user://stopped.json")
				check(false, "career ended before month 600")
				return
	var slot := "user://delivered.json"
	var before := career_delivery(state(), school)
	if not save_slot(slot) or not await restore(slot): return
	var delivery := career_delivery(state(), school)
	print("FRONTIER DELIVERY ", school, " ", JSON.stringify(delivery))
	if not check(before == delivery, "commercial evidence survives reload"): return
	var final: Dictionary = JSON.parse_string(game.call("IndustryFrontierCareerResult"))
	print("FRONTIER RESULT ", school, " ", final)
	if not check(delivery.qualifies and delivery.commercial and final.closed == 600 and final.clock and final.cash > 0 and delivery.operating_flow > 0 and delivery.defaults == 0 and delivery.loan == 0 and delivery.empire_arrears == 0 and final.due == 0 and final.signed == delivery.shipment_month and final.signed >= 0 and final.count > 0 and final.highlights > 0 and final.school == school, "verified career, wall and signed school"): return
	if not await open_tab("endgame"): return
	var read_btn := find_button("阅读已签署", "Read the signed")
	if not check(read_btn != null, "signed chronicle can be opened from endgame"): return
	read_btn.emit_signal("pressed")
	await frames()
	var ceremony = game.find_child("IndustryCompletionChronicle", true, false)
	if not check(ceremony != null and ceremony.is_visible_in_tree(), "signed ceremony visible after reload"): return
	print("FRONTIER PASS career ", school, " ", final)

func run():
	var args := OS.get_cmdline_user_args()
	if not check(args.size() == 3, "arguments: case, career save, mature save"):
		quit(1)
		return
	change_scene_to_file("res://scenes/main.tscn")
	await scene_changed
	game = current_scene
	await frames(8)
	if args[0].begins_with("career-"):
		await career(args[1], args[0].trim_prefix("career-"))
		panel = null
		game = null
		unload_current_scene()
		await frames(5)
		quit(1 if failed else 0)
		return
	match args[0]:
		"resume-integrated": await resume_integrated(args[1])
		"workforce": await workforce(args[1])
		"technology": await technology(args[1])
		"crisis": await crisis(args[1])
		"schools": await schools(args[1], args[2])
		"standard": await standard(args[2], false)
		"majority": await standard(args[2], true)
		"invoice-collection": await standard(args[2], true, true)
		"stock": await standard_stock()
		"endless": await endless(args[2])
		"impairment": await impairment(args[2])
		"prior-base": await impairment(args[2], true)
		"refit-exit": await impairment(args[2], false, true)
		"recovery": await recovery(args[2])
		"os": await os_link(args[2])
		_: check(false, "unknown case " + args[0])
	quit(1 if failed else 0)