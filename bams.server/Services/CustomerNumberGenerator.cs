using bams.server.Constants;
using bams.server.Data;
using bams.server.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace bams.server.Services;

public sealed class CustomerNumberGenerator
{
    private readonly ApplicationDbContext _dbContext;

    public CustomerNumberGenerator(
        ApplicationDbContext dbContext)
    {
        _dbContext = dbContext;

    }

    public async Task<string> GenerateAsync(
        CancellationToken cancellationToken)
    {
        // Only consider customer numbers that match "<prefix><digits>" exactly, so a
        // malformed or legacy CustomerNo value cannot block number generation.
        var lastCustomerNo = await _dbContext.Customers
            .FromSqlInterpolated(
                $"""
                SELECT * FROM `Customers`
                WHERE `CustomerNo` REGEXP CONCAT('^', {CustomerConstants.CustomerNumberPrefix}, '[0-9]+$')
                ORDER BY `Id` DESC
                LIMIT 1
                """)
            .AsNoTracking()
            .Select(c => c.CustomerNo)
            .FirstOrDefaultAsync(cancellationToken);

        var nextNumber = 1;

        if (!string.IsNullOrWhiteSpace(lastCustomerNo))
        {
            var numberPart = lastCustomerNo[
                CustomerConstants.CustomerNumberPrefix.Length..];

            if (int.TryParse(numberPart, out var currentNumber))
            {
                nextNumber = currentNumber + 1;
            }
        }

        return $"{CustomerConstants.CustomerNumberPrefix}{nextNumber:D8}";
    }
}