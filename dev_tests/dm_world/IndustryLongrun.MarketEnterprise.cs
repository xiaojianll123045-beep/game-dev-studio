#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;

public partial class IndustryLongrun
{
    private void EmitEnterpriseMarketActivity(int month)
    {
        var world = World;
        var studios = Rivals.Studios.ToDictionary(s => s.Name, StringComparer.Ordinal);
        foreach (var company in world.Population.Active)
        {
            if (company.Id == 0) continue;
            studios.TryGetValue(company.Name, out var studio);
            var finance = studio?.FinanceBook?.Months.LastOrDefault(period => period.Month == month);
            var book = company.CashBook;
            var vouchers = book?.Vouchers;
            int start = vouchers?.Count ?? 0;
            while (start > 0 && vouchers[start - 1].Month >= month) start--;
            var postings = vouchers?.Skip(start).Where(v => v.Month == month).Select(v => new {
                kind = v.Kind.ToString(), v.Source, v.Amount, v.ExactAmount
            }).ToArray();
            Emit(new { kind = "profile_enterprise_company", month, companyId = company.Id, company.Name,
                firmKey = IndustryReplay.StudioKey(company.Name), company.Founded, company.ParentId,
                operating = studio?.IsOperating, employees = studio?.EmployeeCount, cash = studio?.Money,
                walletAvailable = studio?.Wallet.Available, staffPayable = studio?.StaffPayable,
                phase = world.CompanyFinance.GetValueOrDefault(company.Id)?.Phase.ToString(), company.InRestructuring,
                finance = finance == null ? null : new { finance.Income, finance.Cost, finance.FactoryPaid,
                    finance.WarehousePaid, finance.FacilityCashPaid, finance.IncomeTaxPaid },
                cashBookOrigin = book?.Origin, postings });
        }
        foreach (var closure in world.Population.Archive.Where(row => row.Closed == month))
            Emit(new { kind = "profile_enterprise_closure", month, companyId = closure.Id, closure.Name,
                firmKey = IndustryReplay.StudioKey(closure.Name),
                closure.Closed, closure.Staff, closure.UnpaidDebt, closure.ParentId });

        foreach (var row in Rivals.UpcomingReleases)
            Emit(new { kind = "profile_enterprise_title", month,
                companyId = ReadEnterpriseCompanyId(row.studio.Name), company = row.studio.Name,
                workSerial = row.game.WorkSerial > 0 ? (long?)row.game.WorkSerial : null,
                row.game.Name, state = "queued", row.monthsUntil, row.game.ReleaseMonth, row.game.ProductionCost,
                requiredWork = row.game.Production?.RequiredWork, finishedWork = row.game.Production?.FinishedWork });
        foreach (var studio in studios.Values)
        foreach (var release in studio.Releases.Where(row => row.ReleaseMonth == month))
            Emit(new { kind = "profile_enterprise_title", month,
                companyId = ReadEnterpriseCompanyId(studio.Name), company = studio.Name,
                workSerial = release.WorkSerial > 0 ? (long?)release.WorkSerial : null,
                release.Name, state = "released", release.ReleaseMonth, release.ProductionCost });

        foreach (var plan in world.FactoryPlans.Where(row => row.SignedMonth == month))
            Emit(new { kind = "profile_enterprise_factory_plan", month, companyId = plan.CompanyId,
                firmKey = IndustryReplay.StudioKey(plan.Company), sku = plan.Order?.Model,
                plan.SignedMonth, plan.ObservedSales, plan.Order });
        foreach (var firm in world.Rivals.Firms)
        {
            if (firm.Manufacturing is not { } factory) continue;
            int? companyId = ReadEnterpriseCompanyId(firm.Name);
            string firmKey = IndustryReplay.StudioKey(firm.Name);
            foreach (var sku in factory.Models)
            {
                var components = sku.F13Components;
                var contract = factory.Contract is { } active && active.Model == sku.Id ? active : null;
                var mask = factory.Mask is { } current && current.Product.Id == sku.Id ? current : null;
                Emit(new { kind = "profile_enterprise_factory_close", month,
                    companyId, firmKey, sku = sku.Id, factory.ProductionMonth,
                    orderAtClose = factory.Order?.Model == sku.Id ? factory.Order : null,
                    contract = contract == null ? null : new { contract.Foundry, contract.Start, contract.End,
                        contract.Monthly, contract.Unit, contract.DepositRate, factory.BilledThrough },
                    mask = mask == null ? null : new { mask.Funded, mask.Nre },
                    components = components == null ? null : new { components.LastMonth, components.ContractDeliveryMonth,
                        components.Memory, components.Media, components.MemoryOrdered, components.MediaOrdered, components.Due,
                        memoryArrived = components.LastMonth == month ? (int?)components.MemoryArrived : null,
                        mediaArrived = components.LastMonth == month ? (int?)components.MediaArrived : null,
                        memoryContractArrived = components.ContractDeliveryMonth == month ? (int?)components.MemoryContractArrived : null,
                        mediaContractArrived = components.ContractDeliveryMonth == month ? (int?)components.MediaContractArrived : null } });
            }
        }
        Emit(new { kind = "profile_enterprise_end", month });
    }

    private int? ReadEnterpriseCompanyId(string name)
    {
        int id = game.ReadRivalGameRosterId(name);
        return id > 0 ? id : null;
    }
}
#endif
