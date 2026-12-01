namespace EMS.API.Bootstrap;

/// <summary>
/// A setting the API must not start with (B14). The message names the setting and how to fix it, and never contains
/// a secret value. <c>Program.cs</c> logs it as the single "EMS.API refused to start" line.
/// </summary>
public sealed class StartupSettingsException : InvalidOperationException
{
    public StartupSettingsException(string message)
        : base(message)
    {
    }

    public StartupSettingsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
