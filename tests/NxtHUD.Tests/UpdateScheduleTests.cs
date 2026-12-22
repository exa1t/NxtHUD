using NxtHUD.Core.Updates;

namespace NxtHUD.Tests;

public class UpdateScheduleTests
{
    private readonly UpdateSchedule _schedule = new();

    [Theory]
    [InlineData(UpdateStatus.UpToDate)]
    [InlineData(UpdateStatus.Available)]
    public void After_an_answer_the_next_check_is_a_day_later(UpdateStatus status)
    {
        Assert.Equal(TimeSpan.FromHours(24), _schedule.NextAfter(status));
    }

    [Fact]
    public void Failed_checks_are_retried_with_growing_waits_up_to_an_hour()
    {
        var waits = Enumerable.Range(0, 6).Select(_ => _schedule.NextAfter(UpdateStatus.Failed).TotalMinutes);

        Assert.Equal(new double[] { 5, 10, 20, 40, 60, 60 }, waits);
    }

    [Fact]
    public void A_successful_check_starts_the_waits_over()
    {
        _schedule.NextAfter(UpdateStatus.Failed);
        _schedule.NextAfter(UpdateStatus.Failed);
        _schedule.NextAfter(UpdateStatus.UpToDate);

        Assert.Equal(TimeSpan.FromMinutes(5), _schedule.NextAfter(UpdateStatus.Failed));
    }
}
