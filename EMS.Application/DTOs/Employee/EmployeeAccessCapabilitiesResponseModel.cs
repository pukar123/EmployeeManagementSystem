namespace EMS.Application.DTOs.Employee;

public sealed class EmployeeAccessCapabilitiesResponseModel
{
    public bool View { get; set; }

    public bool Manage { get; set; }

    public bool Access { get; set; }

    public bool Export { get; set; }

    /// <summary>
    /// B30: true when the caller is a full admin by the one shared rule (ADMIN or ADMINISTRATOR, any case). The web app
    /// uses it instead of guessing admin from the four capabilities; a leave, attendance or document admin is not an admin.
    /// </summary>
    public bool IsAdmin { get; set; }
}
