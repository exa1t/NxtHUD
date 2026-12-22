using NxtHUD.Core.Diagnostics;

namespace NxtHUD.Tests;

public class RepeatedErrorGuardTests
{
    private static readonly TimeSpan LongAfterStart = TimeSpan.FromHours(1);

    private readonly RepeatedErrorGuard _guard = new();

    private (bool Log, bool Restart) Fail(int times, TimeSpan from, TimeSpan apart)
    {
        var last = (false, false);
        for (var i = 0; i < times; i++)
        {
            last = _guard.Record(from + (apart * i));
        }

        return last;
    }

    [Fact]
    public void A_single_error_is_logged_and_survived()
    {
        Assert.Equal((true, false), _guard.Record(LongAfterStart));
    }

    [Fact]
    public void A_stream_of_errors_asks_for_a_restart()
    {
        // About as fast as they came when WPF ran out of graphics memory.
        var apart = TimeSpan.FromMilliseconds(300);

        Assert.False(Fail(RepeatedErrorGuard.Limit - 1, LongAfterStart, apart).Restart);
        Assert.True(_guard.Record(LongAfterStart + (apart * RepeatedErrorGuard.Limit)).Restart);
    }

    [Fact]
    public void Occasional_errors_never_ask_for_a_restart()
    {
        var last = Fail(500, LongAfterStart, TimeSpan.FromSeconds(10));

        Assert.Equal((true, false), last);
    }

    [Fact]
    public void There_is_no_restart_right_after_starting()
    {
        Assert.False(Fail(200, TimeSpan.Zero, TimeSpan.FromMilliseconds(100)).Restart);
    }

    [Fact]
    public void A_stream_of_errors_does_not_fill_the_log_and_logging_resumes_after_it()
    {
        Assert.False(Fail(100, LongAfterStart, TimeSpan.FromMilliseconds(100)).Log);

        Assert.True(_guard.Record(LongAfterStart + TimeSpan.FromMinutes(5)).Log);
    }
}
