using HrmApi.Application.Common.Helpers;

namespace HrmApi.Tests;

public class PitTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10_000_000, 500_000)]
    [InlineData(30_000_000, 2_500_000)]
    [InlineData(60_000_000, 8_500_000)]
    [InlineData(100_000_000, 20_500_000)]
    [InlineData(120_000_000, 27_500_000)]
    public void Từ_2026_tính_theo_5_bậc(decimal income, decimal tax)
        => Assert.Equal(tax, VietnamPitCalculator.ComputeMonthlyTax(income, 2026));

    [Theory]
    [InlineData(6_770_000, 427_000)]
    [InlineData(100_000_000, 25_150_000)]
    public void Kỳ_2025_vẫn_theo_7_bậc(decimal income, decimal tax)
        => Assert.Equal(tax, VietnamPitCalculator.ComputeMonthlyTax(income, 2025));

    [Fact]
    public void Giảm_trừ_gia_cảnh_2026_cho_một_người_phụ_thuộc()
        => Assert.Equal(6_200_000m, VietnamPitCalculator.ComputeTaxableIncome(
            30_000_000m, 2_100_000m, 1,
            VietnamPitCalculator.DefaultPersonalDeduction(2026),
            VietnamPitCalculator.DefaultDependentDeduction(2026)));

    [Theory]
    [InlineData(2026, 6, 46_800_000)]
    [InlineData(2026, 7, 50_600_000)]
    public void Trần_BHXH_theo_lương_cơ_sở_của_tháng(int year, int month, decimal cap)
        => Assert.Equal(cap, VietnamInsuranceCap.SocialAndHealth(year, month));

    [Theory]
    [InlineData(2026, 12, null, 106_200_000)]
    [InlineData(2027, 1, null, 114_000_000)]
    [InlineData(2027, 1, 1, 114_000_000)]
    [InlineData(2027, 1, 2, 101_600_000)]
    [InlineData(2027, 1, 3, 89_000_000)]
    [InlineData(2027, 12, 4, 80_800_000)]
    [InlineData(2026, 12, 4, 74_000_000)]
    public void Trần_BHTN_theo_lương_tối_thiểu_vùng_của_tháng(int year, int month, int? region, decimal cap)
        => Assert.Equal(cap, VietnamInsuranceCap.Unemployment(year, month, region));
}
