using Microsoft.Extensions.Options;

namespace PostgresOutbox.Internal;

internal sealed class OutboxOptionsValidator : IValidateOptions<OutboxOptions>
{
    public ValidateOptionsResult Validate(string? name, OutboxOptions options)
    {
        var failures = new List<string>();

        if (options.PollInterval <= TimeSpan.Zero)
        {
            failures.Add($"{nameof(OutboxOptions.PollInterval)} must be positive.");
        }

        if (options.BatchSize < 1)
        {
            failures.Add($"{nameof(OutboxOptions.BatchSize)} must be at least 1.");
        }

        if (options.MaxAttempts < 1)
        {
            failures.Add($"{nameof(OutboxOptions.MaxAttempts)} must be at least 1.");
        }

        if (options.MaxRetryDelay <= TimeSpan.Zero)
        {
            failures.Add($"{nameof(OutboxOptions.MaxRetryDelay)} must be positive.");
        }

        if (options.Retention < TimeSpan.Zero)
        {
            failures.Add($"{nameof(OutboxOptions.Retention)} must not be negative; zero keeps messages forever.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
