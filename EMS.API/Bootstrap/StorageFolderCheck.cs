namespace EMS.API.Bootstrap;

/// <summary>
/// R11 (B14): every storage folder the API writes to (the private root, its Employee and Leave folders, and the
/// public logo folder) must exist and be writable by the API's user. The check creates the folder, then writes and
/// deletes a probe file, so a volume owned by another user stops the API at start-up instead of failing every upload.
/// </summary>
public static class StorageFolderCheck
{
    public static void EnsureWritable(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".ems-write-check-{Guid.NewGuid():N}");
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new StartupSettingsException(
                $"Storage folder '{folder}' is not writable by the API user. "
                + "In Docker, check the volume's owner (see README \"Docker volumes\").",
                ex);
        }
    }
}
