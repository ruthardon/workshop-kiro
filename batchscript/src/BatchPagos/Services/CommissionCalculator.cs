namespace BatchPagos.Services;

/// <summary>Calcula la comisión de una transacción (Calculador_Comision).</summary>
public interface ICommissionCalculator
{
    decimal Calculate(decimal amount, string customerStatus);
}

public sealed class CommissionCalculator : ICommissionCalculator
{
    private const decimal RateLow = 0.03m;
    private const decimal RateMid = 0.025m;
    private const decimal RateHigh = 0.02m;

    public decimal Calculate(decimal amount, string customerStatus)
    {
        decimal rate = amount < 100m ? RateLow
            : amount < 1000m ? RateMid
            : RateHigh;

        if (string.Equals(customerStatus, "VIP", StringComparison.OrdinalIgnoreCase))
        {
            rate /= 2m;
        }

        return Math.Round(amount * rate, 2);
    }
}
