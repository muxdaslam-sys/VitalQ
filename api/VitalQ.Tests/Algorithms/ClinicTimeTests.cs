using VitalQ.BusinessLogic.Common;

namespace VitalQ.Tests.Algorithms;

public class ClinicTimeTests
{
    [Fact]
    public void GetTodayUtcRange_NightShiftBeforeUtcMidnight_UsesIndiaCalendarDay()
    {
        // 2026-12-25 19:30 UTC == 2026-12-26 01:00 AM IST
        var oneAmIst = new DateTime(2026, 12, 25, 19, 30, 0, DateTimeKind.Utc);
        var (startUtc, endUtc) = ClinicTime.GetTodayUtcRange(oneAmIst);

        startUtc.Should().Be(new DateTime(2026, 12, 25, 18, 30, 0, DateTimeKind.Utc));
        endUtc.Should().Be(new DateTime(2026, 12, 26, 18, 30, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void GetTodayUtcRange_EarlyMorningIst_DoesNotRollOverAt530AmIst()
    {
        // 2026-12-26 00:15 UTC == 2026-12-26 05:45 AM IST (same IST day as 01:00 AM IST)
        var earlyMorningIst = new DateTime(2026, 12, 26, 0, 15, 0, DateTimeKind.Utc);
        var (startUtc, endUtc) = ClinicTime.GetTodayUtcRange(earlyMorningIst);

        startUtc.Should().Be(new DateTime(2026, 12, 25, 18, 30, 0, DateTimeKind.Utc));
        endUtc.Should().Be(new DateTime(2026, 12, 26, 18, 30, 0, DateTimeKind.Utc));
    }
}
