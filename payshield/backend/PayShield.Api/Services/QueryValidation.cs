using System.Text.RegularExpressions;
using PayShield.Api.Infrastructure;

namespace PayShield.Api.Services;

internal static partial class QueryValidation
{
    public const int MaxPageSize = 100;

    public static readonly string[] BatchStatuses = ["Pending", "Completed", "Approved", "Failed"];

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex PanHashRegex();

    [GeneratedRegex(@"^[0-9]{6}\*{4,9}[0-9]{4}$")]
    private static partial Regex MaskedPanRegex();

    public static void ValidatePaging(int page, int pageSize, ValidationErrors errors)
    {
        if (page < 1)
        {
            errors.Add("page", "Debe ser mayor o igual a 1.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add("pageSize", $"Debe estar entre 1 y {MaxPageSize}.");
        }
    }

    public static int Offset(int page, int pageSize) => (page - 1) * pageSize;

    public static bool IsPanHash(string value) => PanHashRegex().IsMatch(value);

    public static bool IsMaskedPan(string value) => MaskedPanRegex().IsMatch(value);
}
