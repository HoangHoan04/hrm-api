using HrmApi.Domain.Enums;

namespace HrmApi.Application.Common.Helpers
{

    /// <summary>
    /// Thuế TNCN từ tiền lương theo kỳ tính thuế.
    /// Từ 2026: Luật 109/2025/QH15 (5 bậc) và Nghị quyết 110/2025/UBTVQH15 (giảm trừ gia cảnh). Trước đó: biểu 7 bậc.
    /// </summary>
    public static class VietnamPitCalculator
    {
        private const int NewLawYear = 2026;

        private static readonly (decimal Ceiling, decimal Rate)[] BracketsBefore2026 =
        [
            (5_000_000m, 0.05m),
            (10_000_000m, 0.10m),
            (18_000_000m, 0.15m),
            (32_000_000m, 0.20m),
            (52_000_000m, 0.25m),
            (80_000_000m, 0.30m),
            (decimal.MaxValue, 0.35m),
        ];

        private static readonly (decimal Ceiling, decimal Rate)[] BracketsFrom2026 =
        [
            (10_000_000m, 0.05m),
            (30_000_000m, 0.10m),
            (60_000_000m, 0.20m),
            (100_000_000m, 0.30m),
            (decimal.MaxValue, 0.35m),
        ];

        public static decimal DefaultPersonalDeduction(int year)
        {
            return year >= NewLawYear ? 15_500_000m : 11_000_000m;
        }

        public static decimal DefaultDependentDeduction(int year)
        {
            return year >= NewLawYear ? 6_200_000m : 4_400_000m;
        }

        /// <summary>Từ 2026 toàn bộ tiền làm thêm giờ được miễn thuế.</summary>
        public static bool IsOvertimeExempt(int year)
        {
            return year >= NewLawYear;
        }

        public static decimal ComputeMonthlyTax(decimal taxableIncome, int year)
        {
            decimal tax = 0;
            decimal floor = 0;
            foreach ((decimal ceiling, decimal rate) in year >= NewLawYear ? BracketsFrom2026 : BracketsBefore2026)
            {
                if (taxableIncome <= floor)
                {
                    break;
                }

                tax += (Math.Min(taxableIncome, ceiling) - floor) * rate;
                floor = ceiling;
            }

            return Math.Round(tax, 0, MidpointRounding.AwayFromZero);
        }

        public static decimal ComputeTaxableIncome(
            decimal assessableIncome,
            decimal insuranceEmployeeAmount,
            int dependentCount,
            decimal personalDeduction,
            decimal dependentDeduction)
        {
            decimal dependents = Math.Max(0, dependentCount) * dependentDeduction;
            return Math.Max(0, assessableIncome - insuranceEmployeeAmount - personalDeduction - dependents);
        }
    }

    /// <summary>Mức lương tối đa làm căn cứ đóng bảo hiểm bắt buộc.</summary>
    public static class VietnamInsuranceCap
    {
        /// <summary>BHXH, BHYT: 20 lần mức lương cơ sở của tháng.</summary>
        public static decimal SocialAndHealth(int year, int month)
        {
            decimal baseSalary = ((year * 100) + month) switch
            {
                >= 202607 => 2_530_000m,
                >= 202407 => 2_340_000m,
                >= 202307 => 1_800_000m,
                _ => 1_490_000m,
            };
            return baseSalary * 20;
        }

        /// <summary>BHTN: 20 lần lương tối thiểu tháng của vùng.</summary>
        public static decimal Unemployment(int year, int month, int? region = null)
        {
            return VietnamMinimumWage.Monthly(year, month, region) * 20;
        }
    }

    /// <summary>
    /// Lương tối thiểu tháng theo vùng I đến IV.
    /// Nghị định 399/2026 (từ 01/2027), 293/2025 (từ 01/2026), 74/2024 (từ 07/2024), 38/2022 (từ 07/2022).
    /// </summary>
    public static class VietnamMinimumWage
    {
        /// <summary>Vùng dùng khi chi nhánh chưa khai vùng lương.</summary>
        public const int DefaultRegion = 1;

        public static bool IsValidRegion(int region)
        {
            return region is >= 1 and <= 4;
        }

        public static decimal Monthly(int year, int month, int? region = null)
        {
            decimal[] byRegion = ((year * 100) + month) switch
            {
                >= 202701 => [5_700_000m, 5_080_000m, 4_450_000m, 4_040_000m],
                >= 202601 => [5_310_000m, 4_730_000m, 4_140_000m, 3_700_000m],
                >= 202407 => [4_960_000m, 4_410_000m, 3_860_000m, 3_450_000m],
                _ => [4_680_000m, 4_160_000m, 3_640_000m, 3_250_000m],
            };
            return byRegion[(region ?? DefaultRegion) - 1];
        }
    }

    public static class PayrollLineFactory
    {
        public static Domain.Entities.Payroll.SalaryLineItemEntity Income(
            string code, string name, decimal amount, int order, string? note = null)
        {
            return Line(SalaryItemType.Income, code, name, amount, order, note);
        }

        public static Domain.Entities.Payroll.SalaryLineItemEntity Deduction(
            string code, string name, decimal amount, int order, string? note = null)
        {
            return Line(SalaryItemType.Deduction, code, name, amount, order, note);
        }

        private static Domain.Entities.Payroll.SalaryLineItemEntity Line(
            string type, string code, string name, decimal amount, int order, string? note)
        {
            return new Domain.Entities.Payroll.SalaryLineItemEntity
            {
                ItemType = type,
                ItemCode = code,
                ItemName = name,
                Amount = Math.Round(Math.Abs(amount), 0, MidpointRounding.AwayFromZero),
                DisplayOrder = order,
                Note = note,
                IsDeleted = false,
                CreatedAt = DateTime.UtcNow,
            };
        }
    }
}
