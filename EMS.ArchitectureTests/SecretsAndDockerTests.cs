using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using EMS.API.Bootstrap;
using YamlDotNet.RepresentationModel;

namespace EMS.ArchitectureTests;

/// <summary>
/// B14 static checks (A1 to A7 in the requirements): no secrets in tracked settings files, compose uses only
/// variables documented in the example file, every port is local-only, the Docker environment is never Development,
/// Mongo Express is opt-in with a password, and the API Dockerfile copies every project the API needs.
/// </summary>
public sealed class SecretsAndDockerTests
{
    private static readonly string RepoRoot =
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    private static readonly string[] SecretKeyNames = ["Password", "Secret", "SigningKey", "SigningKeyPem"];

    private static readonly Regex ConnectionStringPassword = new(@"(?:^|;)\s*(?:Password|Pwd)\s*=", RegexOptions.IgnoreCase);
    private static readonly Regex MongoUserPassword = new(@"mongodb(?:\+srv)?://[^/@\s]+:[^/@\s]*@", RegexOptions.IgnoreCase);
    private static readonly Regex ComposeVariable = new(@"(?<!\$)\$\{(?<name>[A-Za-z_][A-Za-z0-9_]*)");
    private static readonly Regex ExampleKey = new(@"^(?<name>[A-Z][A-Z0-9_]*)=(?<value>.*)$", RegexOptions.Multiline);
    private static readonly Regex OnlyVariable = new(@"^\$\{[A-Za-z_][A-Za-z0-9_]*(?::?[-?][^}]*)?\}$");

    public static IEnumerable<string> TrackedSettingsFiles()
    {
        foreach (var folder in new[] { "EMS.API", Path.Combine("Pukar.Usermanagement", "Pukar.Usermanagement.Host") })
        {
            foreach (var file in Directory.GetFiles(Path.Combine(RepoRoot, folder), "appsettings*.json").OrderBy(f => f, StringComparer.Ordinal))
                yield return Path.GetRelativePath(RepoRoot, file);
        }
    }

    [Test]
    public void SettingsFiles_AreFound()
    {
        var files = TrackedSettingsFiles().Select(f => f.Replace('\\', '/')).ToList();
        Assert.That(files, Does.Contain("EMS.API/appsettings.json"));
        Assert.That(files, Does.Contain("EMS.API/appsettings.Development.json"));
        Assert.That(files, Does.Contain("EMS.API/appsettings.Docker.json"));
        Assert.That(files, Does.Contain("Pukar.Usermanagement/Pukar.Usermanagement.Host/appsettings.Development.json"));
    }

    // A1
    [TestCaseSource(nameof(TrackedSettingsFiles))]
    public void A1_SettingsFile_HoldsNoSecret(string relativePath)
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(RepoRoot, relativePath)),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        var problems = new List<string>();
        Walk(document.RootElement, "", problems);

        Assert.That(problems, Is.Empty, $"{relativePath} must not hold secrets:\n{string.Join("\n", problems)}");
    }

    // A2
    [Test]
    public void A2_Compose_PutsEverySecretInAVariable()
    {
        var problems = new List<string>();
        foreach (var (service, key, value) in ComposeEnvironment())
        {
            var name = key.Split("__").Last();
            var isSecretName = SecretKeyNames.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase))
                               || Regex.IsMatch(key, "PASSWORD|SECRET|SIGNING", RegexOptions.IgnoreCase);
            if (isSecretName && !OnlyVariable.IsMatch(value))
                problems.Add($"{service}: {key} must be a ${{VAR}} reference");

            if (Regex.IsMatch(value, @"(?:Password|Pwd)\s*=(?!\$\{)", RegexOptions.IgnoreCase))
                problems.Add($"{service}: {key} has a literal password in a connection string");

            if (Regex.IsMatch(value, @"mongodb(?:\+srv)?://[^/@\s:]+:(?!\$\{)[^@]*@", RegexOptions.IgnoreCase))
                problems.Add($"{service}: {key} has a literal password in a Mongo URL");
        }

        Assert.That(problems, Is.Empty, string.Join("\n", problems));
    }

    // A3
    [Test]
    public void A3_Compose_PublishesEveryPortOnLoopbackOnly()
    {
        var ports = Services()
            .SelectMany(s => Sequence(s.Value, "ports").Select(p => (Service: s.Key, Port: p)))
            .ToList();

        Assert.That(ports, Is.Not.Empty);
        foreach (var (service, port) in ports)
            Assert.That(port, Does.StartWith("127.0.0.1:"), $"{service} publishes {port} on every interface.");
    }

    // A4 and AC8
    [Test]
    public void A4_ComposeApi_RunsTheDockerEnvironment_AndSeedsOnlyFromDotEnv()
    {
        var environment = ServiceEnvironment("ems-api");

        Assert.That(environment["ASPNETCORE_ENVIRONMENT"], Is.EqualTo("Docker"));
        Assert.That(environment["SeedAdmin__Password"], Does.StartWith("${SEED_ADMIN_PASSWORD:?"));
        Assert.That(environment["SeedAdmin__Email"], Is.EqualTo("${SEED_ADMIN_EMAIL:-admin@localhost}"));
        Assert.That(environment["Jwt__SigningKey"], Does.StartWith("${JWT_SIGNING_KEY:?"));
    }

    // A5
    [Test]
    public void A5_ComposeVariables_MatchTheExampleFile()
    {
        var compose = File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.yml"));
        var used = ComposeVariable.Matches(compose).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
        var documented = ExampleEntries().Select(e => e.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(used.Except(documented).Order(), Is.Empty, "Used by docker-compose.yml but not in docker-compose.env.example.");
            Assert.That(documented.Except(used).Order(), Is.Empty, "In docker-compose.env.example but not used by docker-compose.yml.");
        });
    }

    [Test]
    public void A5_ExampleFile_LeavesEveryRequiredSecretEmpty_AndDescribesEverySecret()
    {
        // B14 round 2 (L6): a required secret has no usable value in the example, so compose's ${VAR:?message}
        // stops a plain `docker compose up` with an unedited copy and names the variable.
        var compose = File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.yml"));
        var example = File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.env.example"));
        var lines = example.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var required = new[] { "SQL_SA_PASSWORD", "MONGO_ROOT_PASSWORD", "JWT_SIGNING_KEY", "SEED_ADMIN_PASSWORD", "MONGO_EXPRESS_PASSWORD" };

        Assert.Multiple(() =>
        {
            foreach (var name in required)
                Assert.That(compose, Does.Contain("${" + name + ":?"), $"{name} must be a required (:?) variable in docker-compose.yml.");

            foreach (var (name, value) in ExampleEntries())
            {
                if (!Regex.IsMatch(name, "PASSWORD|SECRET|KEY"))
                    continue;

                if (required.Contains(name))
                    Assert.That(value, Is.Empty, $"{name} must be empty in the example (no usable default).");
                else if (value.Length > 0)
                    Assert.That(value, Does.Contain(StartupSettingsCheck.ExampleMarker), $"{name} must be empty or a change-me placeholder.");

                var index = lines.FindIndex(l => l.StartsWith(name + "=", StringComparison.Ordinal));
                Assert.That(index, Is.GreaterThan(0));
                Assert.That(lines[index - 1], Does.StartWith("#"), $"{name} needs a one-line description above it.");
            }

            foreach (var name in required)
                Assert.That(ExampleEntries().Select(e => e.Name), Does.Contain(name));
        });
    }

    // A6
    [Test]
    public void A6_ApiDockerfile_CopiesEveryProjectTheApiNeeds()
    {
        var dockerfile = File.ReadAllText(Path.Combine(RepoRoot, "EMS.API", "Dockerfile"));
        var projects = ProjectClosure(Path.Combine(RepoRoot, "EMS.API", "EMS.API.csproj"));

        Assert.That(projects, Has.Count.GreaterThanOrEqualTo(12), "EMS.API's project references could not be read.");
        Assert.Multiple(() =>
        {
            foreach (var project in projects)
            {
                var folder = Path.GetDirectoryName(project)!.Replace('\\', '/');
                Assert.That(dockerfile, Does.Contain($"COPY [\"{project}\", \"{folder}/\"]"), $"Dockerfile must copy {project} before restore.");
                Assert.That(dockerfile, Does.Contain($"COPY [\"{folder}/\", \"{folder}/\"]"), $"Dockerfile must copy the {folder} folder.");
            }

            Assert.That(dockerfile, Does.Contain("COPY [\"Pukar.Usermanagement/Directory.Build.props\", \"Pukar.Usermanagement/\"]"));
            Assert.That(dockerfile, Does.Not.Contain("nanoserver"));
            Assert.That(dockerfile, Does.Match(@"(?m)^USER \$APP_UID$"), "The API must run as the image's non-root user.");
        });

        Assert.That(File.Exists(Path.Combine(RepoRoot, "EMS.API", "Dockerfile.compose")), Is.False, "Only one API Dockerfile.");
        var compose = File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.yml"));
        Assert.That(compose, Does.Contain("dockerfile: EMS.API/Dockerfile\n").Or.Contain("dockerfile: EMS.API/Dockerfile\r\n"));
    }

    // A7
    [Test]
    public void A7_MongoExpress_IsInTheToolsProfile_WithBasicAuthentication()
    {
        var service = Services().Single(s => s.Key == "mongo-express").Value;
        var environment = ServiceEnvironment("mongo-express");

        Assert.That(Sequence(service, "profiles"), Is.EqualTo(new[] { "tools" }));
        Assert.That(environment["ME_CONFIG_BASICAUTH"], Is.EqualTo("true"));
        Assert.That(environment["ME_CONFIG_BASICAUTH_PASSWORD"], Does.StartWith("${MONGO_EXPRESS_PASSWORD:?"));
    }

    [Test]
    public void ComposeVolumes_HaveFixedNames_AndTheLogoFolderHasAVolume()
    {
        var root = LoadCompose();
        var volumes = (YamlMappingNode)root.Children[new YamlScalarNode("volumes")];
        foreach (var (key, value) in volumes.Children)
        {
            var name = ((YamlMappingNode)value).Children[new YamlScalarNode("name")].ToString();
            Assert.That(name, Is.EqualTo(key.ToString()), $"Volume {key} needs name: {key}.");
        }

        var apiVolumes = Sequence(Services().Single(s => s.Key == "ems-api").Value, "volumes");
        Assert.That(apiVolumes, Does.Contain("ems-private-files:/app/App_Data/private"));
        Assert.That(apiVolumes, Does.Contain("ems-logo-files:/app/wwwroot/attachments/Organization"));
    }

    // B14 round 2 (M2): with no committed connection string, R5 refuses to start until one is set.
    [TestCase("appsettings.json")]
    [TestCase("appsettings.Development.json")]
    [TestCase("appsettings.Docker.json")]
    public void ApiSettingsFile_HoldsNoSqlConnectionString(string file)
    {
        Assert.Multiple(() =>
        {
            Assert.That(ReadSetting(file, "ConnectionStrings", "DefaultConnection"), Is.Null);
            Assert.That(ReadSetting(file, "ConnectionStrings", "UserManagementDb"), Is.Null);
        });
    }

    // B14 round 3: the design-time factories read EMS.API's user secrets, so their id must match the project's.
    [Test]
    public void DesignTimeFactories_UseTheApiUserSecretsId()
    {
        var csproj = XDocument.Load(Path.Combine(RepoRoot, "EMS.API", "EMS.API.csproj"));
        var id = csproj.Descendants("UserSecretsId").Single().Value.Trim();

        Assert.That(EMS.Domain.Database.AppDbContextFactory.ApiUserSecretsId, Is.EqualTo(id));
    }

    [Test]
    public void SecretsExample_PlaceholdersAreRefusedByTheStartupCheck()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "EMS.API", "secrets.example.json")));
        var root = document.RootElement;

        Assert.That(root.GetProperty("Jwt").GetProperty("SigningKey").GetString(), Is.EqualTo(SecretsExamplePlaceholders.SigningKey));
        Assert.That(root.GetProperty("SeedAdmin").GetProperty("Password").GetString(), Is.EqualTo(SecretsExamplePlaceholders.SeedAdminPassword));
        Assert.That(root.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString(), Does.Contain("change-me"));
        Assert.That(root.GetProperty("ConnectionStrings").GetProperty("UserManagementDb").GetString(), Does.Contain("change-me"));
    }

    [Test]
    public void SecretsExample_IsNeitherInTheBuildOutputNorTheDockerContext()
    {
        Assert.That(File.Exists(Path.Combine(AppContext.BaseDirectory, "secrets.example.json")), Is.False,
            "secrets.example.json must not be copied to the build output.");

        var csproj = File.ReadAllText(Path.Combine(RepoRoot, "EMS.API", "EMS.API.csproj"));
        Assert.That(csproj, Does.Contain("<Content Remove=\"secrets.example.json\" />"));

        var dockerIgnore = File.ReadAllLines(Path.Combine(RepoRoot, ".dockerignore")).Select(l => l.Trim()).ToList();
        Assert.That(dockerIgnore, Does.Contain("**/secrets.example.json"));
        Assert.That(dockerIgnore, Does.Contain("**/.env"));
    }

    [Test]
    public void MigrationsAtStartUp_AreOffByDefault_AndOnForDevelopmentAndDocker()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ReadSetting("appsettings.json", "Database", "ApplyMigrationsOnStartup"), Is.EqualTo("False"));
            Assert.That(ReadSetting("appsettings.Development.json", "Database", "ApplyMigrationsOnStartup"), Is.EqualTo("True"));
            Assert.That(ReadSetting("appsettings.Docker.json", "Database", "ApplyMigrationsOnStartup"), Is.EqualTo("True"));
            Assert.That(ReadSetting("appsettings.json", "SeedAdmin", "Enabled"), Is.EqualTo("False"));
            Assert.That(ReadSetting("appsettings.Docker.json", "SeedAdmin", "Enabled"), Is.EqualTo("True"));
            Assert.That(ReadSetting("appsettings.Docker.json", "SeedAdmin", "ResetExistingPassword"), Is.EqualTo("False"));
            Assert.That(ReadSetting("appsettings.Docker.json", "Storage", "MovePublicFilesOnStartup"), Is.EqualTo("True"));
        });
    }

    private static string? ReadSetting(string file, string section, string key)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot, "EMS.API", file)));
        return document.RootElement.TryGetProperty(section, out var s) && s.TryGetProperty(key, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.True => "True",
                JsonValueKind.False => "False",
                _ => v.ToString(),
            }
            : null;
    }

    private static void Walk(JsonElement element, string path, List<string> problems)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var childPath = path.Length == 0 ? property.Name : $"{path}:{property.Name}";
                    if (SecretKeyNames.Contains(property.Name, StringComparer.OrdinalIgnoreCase)
                        && !(property.Value.ValueKind == JsonValueKind.String && property.Value.GetString()!.Length == 0))
                    {
                        problems.Add($"{childPath} must be empty");
                    }

                    Walk(property.Value, childPath, problems);
                }

                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                    Walk(item, $"{path}:{index++}", problems);
                break;
            case JsonValueKind.String:
                var value = element.GetString()!;
                if (ConnectionStringPassword.IsMatch(value))
                    problems.Add($"{path} has a password in a connection string");
                if (MongoUserPassword.IsMatch(value))
                    problems.Add($"{path} has user:password@ in a Mongo URL");
                break;
        }
    }

    private static YamlMappingNode LoadCompose()
    {
        var yaml = new YamlStream();
        using var reader = new StringReader(File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.yml")));
        yaml.Load(reader);
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    private static IEnumerable<KeyValuePair<string, YamlMappingNode>> Services()
    {
        var services = (YamlMappingNode)LoadCompose().Children[new YamlScalarNode("services")];
        return services.Children.Select(c => new KeyValuePair<string, YamlMappingNode>(c.Key.ToString(), (YamlMappingNode)c.Value));
    }

    private static IReadOnlyList<string> Sequence(YamlMappingNode service, string key)
        => service.Children.TryGetValue(new YamlScalarNode(key), out var node) && node is YamlSequenceNode sequence
            ? sequence.Children.Select(c => c.ToString()).ToList()
            : [];

    private static Dictionary<string, string> ServiceEnvironment(string serviceName)
    {
        var service = Services().Single(s => s.Key == serviceName).Value;
        var environment = (YamlMappingNode)service.Children[new YamlScalarNode("environment")];
        return environment.Children.ToDictionary(c => c.Key.ToString(), c => c.Value.ToString(), StringComparer.Ordinal);
    }

    private static IEnumerable<(string Service, string Key, string Value)> ComposeEnvironment()
    {
        foreach (var (service, node) in Services())
        {
            if (!node.Children.TryGetValue(new YamlScalarNode("environment"), out var environment))
                continue;
            foreach (var (key, value) in ((YamlMappingNode)environment).Children)
                yield return (service, key.ToString(), value.ToString());
        }
    }

    private static IEnumerable<(string Name, string Value)> ExampleEntries()
        => ExampleKey.Matches(File.ReadAllText(Path.Combine(RepoRoot, "docker-compose.env.example")).Replace("\r", ""))
            .Select(m => (m.Groups["name"].Value, m.Groups["value"].Value.Trim()));

    /// <summary>Every project EMS.API references, directly or indirectly, as repository-relative paths with forward slashes.</summary>
    private static IReadOnlyList<string> ProjectClosure(string startProject)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([Path.GetFullPath(startProject)]);
        while (queue.Count > 0)
        {
            var project = queue.Dequeue();
            var relative = Path.GetRelativePath(RepoRoot, project).Replace('\\', '/');
            if (!found.Add(relative))
                continue;

            var directory = Path.GetDirectoryName(project)!;
            foreach (var reference in XDocument.Load(project).Descendants("ProjectReference"))
            {
                var include = reference.Attribute("Include")?.Value;
                if (!string.IsNullOrWhiteSpace(include))
                    queue.Enqueue(Path.GetFullPath(Path.Combine(directory, include.Replace('\\', Path.DirectorySeparatorChar))));
            }
        }

        return found.ToList();
    }
}
