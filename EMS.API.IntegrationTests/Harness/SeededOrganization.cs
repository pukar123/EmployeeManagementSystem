namespace EMS.API.IntegrationTests.Harness;

/// <summary>
/// An organisation created by <see cref="TestSeed"/> or <see cref="SqlServerSeed"/>. Refer to it by name, never by number.
/// </summary>
public sealed record SeededOrganization(string Label, int Id, string Name);
