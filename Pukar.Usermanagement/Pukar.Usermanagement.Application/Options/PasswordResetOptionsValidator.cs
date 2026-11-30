using Microsoft.Extensions.Options;

namespace Pukar.Usermanagement.Application.Options;

/// <summary>Checks <see cref="PasswordResetOptions.QueueCapacity"/> and <see cref="PasswordResetOptions.MaxEmailsPerHour"/> at start-up.</summary>
public sealed class PasswordResetOptionsValidator : IValidateOptions<PasswordResetOptions>
{
    public ValidateOptionsResult Validate(string? name, PasswordResetOptions options)
    {
        var failures = new List<string>();
        if (options.QueueCapacity < 1)
            failures.Add($"{PasswordResetOptions.SectionName}:QueueCapacity must be at least 1 (was {options.QueueCapacity}).");
        if (options.MaxEmailsPerHour < 1)
            failures.Add($"{PasswordResetOptions.SectionName}:MaxEmailsPerHour must be at least 1 (was {options.MaxEmailsPerHour}).");

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }
}
