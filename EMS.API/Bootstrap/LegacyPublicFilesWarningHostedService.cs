using EMS.API.Options;
using EMS.API.Services;
using Microsoft.Extensions.Options;

namespace EMS.API.Bootstrap;

/// <summary>
/// W1 (B14): outside Development and Testing, when <c>Storage:MovePublicFilesOnStartup</c> is false but old document
/// or leave files are still under <c>wwwroot/attachments</c>, logs one warning at start-up. Those files are not served
/// any more, so without the warning they would sit there unnoticed. It never stops the API.
/// </summary>
public sealed class LegacyPublicFilesWarningHostedService : IHostedService
{
    private readonly IWebHostEnvironment _environment;
    private readonly IOptions<StorageOptions> _options;
    private readonly ILogger<LegacyPublicFilesWarningHostedService> _logger;

    public LegacyPublicFilesWarningHostedService(
        IWebHostEnvironment environment,
        IOptions<StorageOptions> options,
        ILogger<LegacyPublicFilesWarningHostedService> logger)
    {
        _environment = environment;
        _options = options;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_environment.IsDevelopment() || _environment.IsEnvironment("Testing") || _options.Value.MovePublicFilesOnStartup)
            return Task.CompletedTask;

        try
        {
            var webRootPath = _environment.WebRootPath ?? Path.Combine(_environment.ContentRootPath, "wwwroot");
            var (employeeFiles, leaveFiles) = CountLegacyFiles(webRootPath);
            if (employeeFiles + leaveFiles > 0)
            {
                _logger.LogWarning(
                    "Old public files found under wwwroot/attachments (Employee: {EmployeeFiles}, Leave: {LeaveFiles}) but "
                    + "Storage:MovePublicFilesOnStartup is false. They are not served; set it to true and restart to move "
                    + "them into the private root.",
                    employeeFiles,
                    leaveFiles);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not check wwwroot/attachments for old public files.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Counts the files (in every sub-folder) under <c>{webRoot}/attachments/Employee</c> and <c>.../Leave</c>.
    /// Organisation logos are public and are not counted. A missing folder counts as zero.
    /// </summary>
    public static (int EmployeeFiles, int LeaveFiles) CountLegacyFiles(string webRootPath)
    {
        var attachments = Path.Combine(webRootPath, "attachments");
        return (CountFiles(Path.Combine(attachments, PrivateFileStore.EmployeeFolder)),
            CountFiles(Path.Combine(attachments, PrivateFileStore.LeaveFolder)));
    }

    private static int CountFiles(string folder)
        => Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Count()
            : 0;
}
