using PostgresOutbox.Internal;

namespace PostgresOutbox.Tests;

public class OptionsTests
{
    [Fact]
    public void Defaults_AreValid() =>
        new OutboxOptionsValidator().Validate(null, new OutboxOptions()).Succeeded.ShouldBeTrue();

    [Fact]
    public void Validate_ReportsEveryBrokenSettingAtOnce()
    {
        var result = new OutboxOptionsValidator().Validate(null, new OutboxOptions
        {
            PollInterval = TimeSpan.Zero,
            BatchSize = 0,
            MaxAttempts = 0,
            MaxRetryDelay = TimeSpan.Zero,
            Retention = TimeSpan.FromDays(-1),
        });

        result.Failures!.Count().ShouldBe(5);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(5, 32)]
    [InlineData(12, 3600)]
    [InlineData(int.MaxValue, 3600)]
    public void RetryDelay_GrowsExponentially_UpToTheCeiling(int attempt, int seconds) =>
        RetryDelay.After(attempt, TimeSpan.FromHours(1)).ShouldBe(TimeSpan.FromSeconds(seconds));
}
