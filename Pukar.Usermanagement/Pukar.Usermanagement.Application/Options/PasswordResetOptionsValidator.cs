using Microsoft.Extensions.Options;

namespace Pukar.Usermanagement.Application.Options;

/// <summary>Checks <see cref="PasswordResetOptions.QueueCapacity"/> at start-up.</summary>
public sealed class PasswordResetOptionsValidator : IValidateOptions<PasswordResetOptions>
{
    public ValidateOptionsResult Validate(string? name, PasswordResetOptions options)
        => options.QueueCapacity < 1
            ? ValidateOptionsResult.Fail(
                $"{PasswordResetOptions.SectionName}:QueueCapacity must be at least 1 (was {options.QueueCapacity}).")
            : ValidateOptionsResult.Success;
}
