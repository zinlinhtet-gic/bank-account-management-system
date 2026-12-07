using bams.server.Data;
using bams.server.DTO.Common;
using bams.server.DTO.Configuration;
using bams.server.Exceptions;
using bams.server.Mapping;
using bams.server.Messages;
using bams.server.Models.Products;
using bams.server.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace bams.server.Services;

public sealed class InterestRateService : IInterestRateService
{
    private const int PageSize = 10;
    private const string ActiveStatus = "Active";
    // Approximation used only for overlap matching; real month lengths vary from 28 to 31 days.
    private const int DaysPerMonth = 30;

    private readonly ApplicationDbContext _dbContext;

    public InterestRateService(ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// Gets one page of interest rate rules, 10 per page.
    public async Task<PagedResponse<InterestRateResponse>> GetInterestRatesAsync(
        int page,
        CancellationToken cancellationToken)
    {
        page = Math.Max(1, page);

        var query = _dbContext.InterestRateRules
            .AsNoTracking()
            .Include(rule => rule.AccountType)
            .OrderBy(rule => rule.AccountTypeId)
            .ThenBy(rule => rule.EffectiveFrom);

        var totalCount = await query.CountAsync(cancellationToken);
        var TotalPages = (int)Math.Ceiling(totalCount / (double)PageSize);
        var rules = await query
            .Skip((page - 1) * PageSize)
            .Take(PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResponse<InterestRateResponse>(
            rules.Select(rule => rule.ToResponse()).ToList(),
            page,
            PageSize,
            totalCount,
            TotalPages);
    }

    /// <summary>
    /// Gets the account types selectable in the interest rate form.
    /// </summary>
    public async Task<IReadOnlyList<AccountTypeOptionResponse>> GetAccountTypeOptionsAsync(
        CancellationToken cancellationToken)
    {
        return await _dbContext.AccountTypes
            .AsNoTracking()
            .OrderBy(type => type.Code)
            .Select(type => new AccountTypeOptionResponse(type.Id, type.Code, type.Name))
            .ToListAsync(cancellationToken);
    }

    /// Validates the request and creates a new interest rate rule.
    public async Task<InterestRateResponse> CreateInterestRateAsync(
        CreateInterestRateRequest request,
        CancellationToken cancellationToken)
    {
        await ValidateAsync(request.AccountTypeId, request.TermDays, request.TermMonths,
            request.BalanceMin, request.BalanceMax,
            request.AnnualRate, request.EarlyWithdrawalRate, request.EffectiveFrom, request.EffectiveTo,
            request.Status, cancellationToken);

        await ValidateNoOverlappingActiveRuleAsync(null, request.AccountTypeId, request.TermDays,
            request.TermMonths, request.BalanceMin, request.BalanceMax, request.EffectiveFrom,
            request.EffectiveTo, request.Status, cancellationToken);

        var rule = new InterestRateRule
        {
            AccountTypeId = request.AccountTypeId,
            TermDays = request.TermDays,
            TermMonths = request.TermMonths,
            BalanceMin = request.BalanceMin,
            BalanceMax = request.BalanceMax,
            AnnualRate = request.AnnualRate,
            EarlyWithdrawalRate = request.EarlyWithdrawalRate,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            Status = request.Status.Trim()
        };

        await _dbContext.InterestRateRules.AddAsync(rule, cancellationToken);
        await _dbContext.SaveChangesAsync(cancellationToken);

        rule.AccountType = await _dbContext.AccountTypes
            .AsNoTracking()
            .FirstAsync(type => type.Id == rule.AccountTypeId, cancellationToken);

        return rule.ToResponse();
    }

    /// Validates the request and updates an existing interest rate rule.
    public async Task<InterestRateResponse> UpdateInterestRateAsync(
        long id,
        UpdateInterestRateRequest request,
        CancellationToken cancellationToken)
    {
        var rule = await _dbContext.InterestRateRules
            .FirstOrDefaultAsync(rule => rule.Id == id, cancellationToken);

        if (rule is null)
        {
            throw new NotFoundException(MessageCode.InterestRateRuleNotFound);
        }

        await ValidateAsync(request.AccountTypeId, request.TermDays, request.TermMonths,
            request.BalanceMin, request.BalanceMax,
            request.AnnualRate, request.EarlyWithdrawalRate, request.EffectiveFrom, request.EffectiveTo,
            request.Status, cancellationToken);

        await ValidateNoOverlappingActiveRuleAsync(rule.Id, request.AccountTypeId, request.TermDays,
            request.TermMonths, request.BalanceMin, request.BalanceMax, request.EffectiveFrom,
            request.EffectiveTo, request.Status, cancellationToken);

        rule.AccountTypeId = request.AccountTypeId;
        rule.TermDays = request.TermDays;
        rule.TermMonths = request.TermMonths;
        rule.BalanceMin = request.BalanceMin;
        rule.BalanceMax = request.BalanceMax;
        rule.AnnualRate = request.AnnualRate;
        rule.EarlyWithdrawalRate = request.EarlyWithdrawalRate;
        rule.EffectiveFrom = request.EffectiveFrom;
        rule.EffectiveTo = request.EffectiveTo;
        rule.Status = request.Status.Trim();

        await _dbContext.SaveChangesAsync(cancellationToken);

        rule.AccountType = await _dbContext.AccountTypes
            .AsNoTracking()
            .FirstAsync(type => type.Id == rule.AccountTypeId, cancellationToken);

        return rule.ToResponse();
    }

    // Shared validation for create and update.
    private async Task ValidateAsync(
        long accountTypeId,
        int? termDays,
        int? termMonths,
        decimal? balanceMin,
        decimal? balanceMax,
        decimal annualRate,
        decimal? earlyWithdrawalRate,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        string status,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            throw new ValidationException(MessageCode.RequiredFieldMissing);
        }

        // A rule has exactly one term unit: days or months, never both and never neither.
        if ((termDays is null) == (termMonths is null))
        {
            throw new ValidationException(MessageCode.InvalidRequest);
        }

        if (annualRate < 0 || earlyWithdrawalRate < 0)
        {
            throw new ValidationException(MessageCode.InvalidAmount);
        }

        if (balanceMin is not null && balanceMax is not null && balanceMin > balanceMax)
        {
            throw new ValidationException(MessageCode.InterestRateBalanceRangeInvalid);
        }

        if (effectiveTo is not null && effectiveTo < effectiveFrom)
        {
            throw new ValidationException(MessageCode.InvalidDateRange);
        }

        var accountTypeExists = await _dbContext.AccountTypes
            .AsNoTracking()
            .AnyAsync(type => type.Id == accountTypeId, cancellationToken);

        if (!accountTypeExists)
        {
            throw new NotFoundException(MessageCode.AccountTypeNotFound);
        }
    }

    // Rejects an active rule that would collide with another active rule of the same account type
    // and term. Two rules collide when both their balance ranges and effective periods overlap,
    // because an account opened in that overlap would match more than one rate. A null bound means
    // "unbounded". excludedRuleId lets an update skip the rule being edited.
    private async Task ValidateNoOverlappingActiveRuleAsync(
        long? excludedRuleId,
        long accountTypeId,
        int? termDays,
        int? termMonths,
        decimal? balanceMin,
        decimal? balanceMax,
        DateOnly effectiveFrom,
        DateOnly? effectiveTo,
        string status,
        CancellationToken cancellationToken)
    {
        // Inactive rules are never applied, so they cannot collide with anything.
        if (status.Trim() != ActiveStatus)
        {
            return;
        }

        // Term is compared in days. One month counts as 30 days, so "1 month" and "30 days" collide.
        var termInDays = termDays ?? termMonths!.Value * DaysPerMonth;

        var hasOverlap = await _dbContext.InterestRateRules
            .AsNoTracking()
            .Where(existing =>
                existing.Status == ActiveStatus &&
                existing.AccountTypeId == accountTypeId &&
                (excludedRuleId == null || existing.Id != excludedRuleId) &&
                // Balance ranges overlap.
                (existing.BalanceMin == null || balanceMax == null || existing.BalanceMin <= balanceMax) &&
                (balanceMin == null || existing.BalanceMax == null || balanceMin <= existing.BalanceMax) &&
                // Effective periods overlap.
                (existing.EffectiveTo == null || existing.EffectiveTo >= effectiveFrom) &&
                (existing.TermDays ?? existing.TermMonths * DaysPerMonth) == termInDays &&
                (effectiveTo == null || existing.EffectiveFrom <= effectiveTo))
            .AnyAsync(cancellationToken);

        if (hasOverlap)
        {
            throw new ConflictException(MessageCode.InterestRateRuleOverlaps);
        }
    }

}
