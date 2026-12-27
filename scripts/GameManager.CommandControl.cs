using System;

internal sealed record CommandCompanyControl(int CompanyId, string Name, AIStrategy Strategy, decimal Cash, int Staff);

public partial class GameManager
{
    // The lease is session-only. The selected strategy belongs to the target studio.
    private sealed record CompanyControlLease(IndustryCampaignData Career, int CompanyId, AIStudio Studio);
    private CompanyControlLease _commandControl;

    internal int? CommandControlledCompanyId => ReadCommandControl()?.CompanyId;
    internal int CommandControlGeneration { get; private set; }

    internal CommandCompanyControl CommandControlInfo
    {
        get
        {
            if (ReadCommandControl() is not { } control) return null;
            var studio = control.Studio;
            double balance = studio.Wallet.Balance;
            decimal cash = balance >= (double)decimal.MaxValue ? decimal.MaxValue :
                balance <= (double)decimal.MinValue ? decimal.MinValue : (decimal)balance + studio.Wallet.Remainder;
            return new(control.CompanyId, studio.Name, studio.Strategy, cash, studio.EmployeeCount);
        }
    }

    private CompanyControlLease ReadCommandControl()
    {
        if (_commandControl is not { } control) return null;
        if (!ReferenceEquals(control.Career, Industry) ||
            !TryGetCommandOperatingStudio(control.CompanyId, out var studio) || !ReferenceEquals(studio, control.Studio))
            return null;
        return control;
    }

    internal int? CloseInvalidCommandControl()
    {
        var control = ReadCommandControl();
        if (control == null) ResetCommandControl();
        return control?.CompanyId;
    }

    private bool TryGetCommandOperatingStudio(int companyId, out AIStudio studio)
    {
        studio = null;
        return HasIndustryCampaign && HasStudioClock && !_careerQuitting && IsInsideTree() && companyId > 0 &&
            TryGetCheatTarget(companyId, out studio) && studio != null && CanApplyIndustryStudioAction(studio, companyId);
    }

    internal bool CanCommandControl(int companyId) => TryGetCommandOperatingStudio(companyId, out _);

    internal bool TryCommandControl(int companyId, out string companyName)
    {
        companyName = null;
        if (!TryGetCommandOperatingStudio(companyId, out var studio)) return false;
        if (ReadCommandControl()?.CompanyId != companyId)
        {
            _commandControl = new(Industry, companyId, studio);
            CommandControlGeneration = unchecked(CommandControlGeneration + 1);
        }
        companyName = studio.Name;
        return true;
    }

    internal void ResetCommandControl()
    {
        if (_commandControl == null) return;
        _commandControl = null;
        CommandControlGeneration = unchecked(CommandControlGeneration + 1);
    }

    internal bool TryReturnCommandControl()
    {
        if (ReadCommandControl() == null) return false;
        ResetCommandControl();
        return true;
    }

    internal bool TryCommandStudioStrategy(int companyId, AIStrategy strategy)
    {
        if (!Enum.IsDefined(strategy) || !TryGetCommandOperatingStudio(companyId, out var studio)) return false;
        studio.Strategy = strategy;
        // Replace the stale strategy in any unexecuted AI order. Preserve its title and research commitments.
        var actions = PendingIndustryStudioActions;
        int index = actions.FindIndex(action => action.CompanyId == companyId && action.Company == studio.Name);
        if (index >= 0) actions[index] = actions[index] with { Strategy = strategy };
        return true;
    }
}
