// Deletes the example code of the template. See docs/examples.md.
//
//   dotnet run scripts/remove-examples.cs
//
// A second run changes nothing.

// Nothing publishes this script, so it needs no native AOT packages.
#:property PublishAot=false

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

if (args.Length > 0)
{
    Console.Error.WriteLine("Usage: dotnet run scripts/remove-examples.cs");
    return 1;
}

var changing = false;
try
{
    var root = Path.GetFullPath(Path.Combine((string)AppContext.GetData("EntryPointFileDirectoryPath")!, ".."));
    var app = new AppRepo(root);

    app.FailIfTreeHasChanges();
    var removal = app.FindExamples();
    app.FailIfModelHasNoMigration();

    changing = true;
    app.Remove(removal);
    app.WriteModelSnapshot();
    app.WriteGeneratedFiles();
    app.RecordRemoval();

    Console.WriteLine(removal.IsDue
        ? $"Deleted {removal.Folders.Count} example folders and the example sections of {removal.Sections.Count} files."
        : "The app has no example code.");
    if (removal.IsDue)
        Console.WriteLine(AppRepo.DatabaseNote);
    Console.WriteLine($"Next: dotnet build {app.Name}.slnx");
    return 0;
}
catch (RemovalException exception)
{
    Console.Error.WriteLine(exception.Message);
    if (changing)
        Console.Error.WriteLine("To undo the changes, run: git reset --hard && git clean -fd");
    return 1;
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(changing
        ? $"""
            The script stopped before the end: {exception.Message}
            To undo the changes, run: git reset --hard && git clean -fd
            """
        : $"The script changed no files: {exception.Message}");
    return 1;
}

internal sealed record Removal(IReadOnlyList<string> Folders, IReadOnlyDictionary<string, string> Sections)
{
    public bool IsDue => Folders.Count > 0 || Sections.Count > 0;
}

internal sealed partial class AppRepo(string root)
{
    private const string ThisScript = "scripts/remove-examples.cs";
    private const string SnapshotMigration = "RemoveExamplesSnapshot";

    public const string DatabaseNote =
        "The script deleted the migrations of the example tables. A database that ran them still has the venues, " +
        "workshops, and workshop_attachments tables and the manage_workshops permission. If the database of your app " +
        "ran those migrations, add a migration that drops the three tables and calls " +
        """migrationBuilder.DeletePermission("manage_workshops"). A row of a permission that Permission does not know """ +
        "stops each load of its user. The object storage of the app still has the files of the workshops under " +
        "tenants/<tenant>/workshops/. The sweep of the bucket deletes them, but it does not run while the database has a " +
        "migration that the Server does not know. So also delete the rows of the example migrations from " +
        "__EFMigrationsHistory.";

    private const string RecordFile = "scripts/examples-removed.txt";

    private const string RecordText = """
        scripts/remove-examples.cs deleted the example code of the template from this app. scripts/template-merge.cs
        of the template reads this file, and deletes the example code from each template update. See docs/template-updates.md.

        """;

    private static readonly HashSet<string> ExampleFolderNames =
    [
        with(StringComparer.Ordinal),
        "Examples", "examples", "(examples)",
    ];

    public string Name => Path.GetFileNameWithoutExtension(
        Directory.GetFiles(root, "*.slnx") is [var solution]
            ? solution
            : throw new RemovalException($"The folder {root} must hold exactly one .slnx file."));

    private string Frontend => Path.Combine(root, "frontend");

    public Removal FindExamples()
    {
        var files = GitFiles().Where(file => file != ThisScript && File.Exists(Path.Combine(root, file))).ToList();

        var folders = files
            .Select(ExampleFolderOf)
            .OfType<string>()
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        var sections = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in files.Where(file => ExampleFolderOf(file) is null))
        {
            if (ReadText(Path.Combine(root, file)) is not { } text || !text.Contains("example:", StringComparison.Ordinal))
                continue;

            var removed = ExampleSectionPattern().Replace(text, "");
            if (MarkerLinePattern().Match(removed) is { Success: true } marker)
            {
                var line = removed[..marker.Index].Count(c => c == '\n') + 1;
                throw new RemovalException($"{file} has an example marker with no partner near line {line}: {marker.Value.Trim()}");
            }
            if (removed != text)
                sections[file] = removed;
        }

        return new Removal(folders, sections);
    }

    public void FailIfTreeHasChanges()
    {
        if (Git("status", "--porcelain").Length > 0)
            throw new RemovalException("The git tree has changes. Commit or stash them, then run the script again.");
    }

    public void Remove(Removal removal)
    {
        foreach (var folder in removal.Folders)
            Directory.Delete(Path.Combine(root, folder), recursive: true);
        foreach (var (file, text) in removal.Sections)
            WriteText(Path.Combine(root, file), text);
    }

    public void FailIfModelHasNoMigration()
    {
        var server = $"{Name}.Server";
        // dotnet-ef reads the project metadata before it builds, and that read needs the restored assets
        Run(root, "dotnet", "restore", Path.Combine(server, $"{server}.csproj"));
        try
        {
            RunEf("migrations", "has-pending-model-changes", "--context", "AppDbContext", "--project", server,
                "--startup-project", server);
        }
        catch (RemovalException)
        {
            throw new RemovalException(
                "The model of the Server has changes that no migration has, or dotnet-ef could not check it. See the output " +
                "above. Add and commit the migration, then run the script again.");
        }
    }

    public void WriteModelSnapshot()
    {
        var server = $"{Name}.Server";
        var migrations = Path.Combine(root, server, "Databases", "Migrations");
        var snapshot = Path.Combine(migrations, "AppDbContextModelSnapshot.cs");

        RunEf("migrations", "add", SnapshotMigration, "--context", "AppDbContext",
            "--project", server, "--startup-project", server, "--output-dir", "Databases/Migrations");

        var temporary = Directory.GetFiles(migrations, $"*_{SnapshotMigration}.cs")
            .Concat(Directory.GetFiles(migrations, $"*_{SnapshotMigration}.Designer.cs"))
            .ToList();
        foreach (var file in temporary)
            File.Delete(file);

        // EF Core 11 records the migration ID in the snapshot. The temporary migration never ships, so the snapshot names
        // the newest migration that is left after the examples go.
        var temporaryId = Path.GetFileNameWithoutExtension(temporary.Single(file => !file.EndsWith(".Designer.cs", StringComparison.Ordinal)));
        var lastId = Directory.GetFiles(migrations, "*.cs", SearchOption.AllDirectories)
            .Select(file => Path.GetFileNameWithoutExtension(file))
            .Where(name => MigrationIdPattern().IsMatch(name))
            .Max(StringComparer.Ordinal) ?? throw new RemovalException($"The script found no migration in {migrations}.");
        File.WriteAllText(snapshot, File.ReadAllText(snapshot).Replace(temporaryId, lastId, StringComparison.Ordinal));
    }

    public void WriteGeneratedFiles()
    {
        foreach (var document in Directory.GetFiles(Path.Combine(root, $"{Name}.Server", "openapi"), "*.json"))
            File.Delete(document);
        foreach (var generated in Directory.GetDirectories(Path.Combine(Frontend, "src", "api"), "generated*"))
            Directory.Delete(generated, recursive: true);

        Run(root, "dotnet", "build", Path.Combine($"{Name}.Server", $"{Name}.Server.csproj"), "--no-incremental", "--configuration", "Debug");
        Run(Frontend, "pnpm", "install", "--frozen-lockfile");
        Run(Frontend, "pnpm", "generate:api");
        Run(Frontend, "pnpm", "build");
    }

    public void RecordRemoval() => File.WriteAllText(Path.Combine(root, RecordFile), RecordText);

    private static string? ExampleFolderOf(string file)
    {
        var parts = file.Split('/');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (ExampleFolderNames.Contains(parts[i]))
                return string.Join('/', parts[..(i + 1)]);
        }
        return null;
    }

    private static string? ReadText(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
            return null;

        var bytes = File.ReadAllBytes(path);
        if (bytes.Contains((byte)0))
            return null;

        var preamble = Encoding.UTF8.Preamble;
        return Encoding.UTF8.GetString(bytes.AsSpan().StartsWith(preamble) ? bytes[preamble.Length..] : bytes);
    }

    private static void WriteText(string path, string text)
    {
        var hasBom = File.ReadAllBytes(path).AsSpan().StartsWith(Encoding.UTF8.Preamble);
        File.WriteAllBytes(path, [.. hasBom ? Encoding.UTF8.Preamble : [], .. Encoding.UTF8.GetBytes(text)]);
    }

    // git ls-files prints paths with forward slashes on every platform.
    private List<string> GitFiles() => Git("ls-files", "-z", "--cached", "--others", "--exclude-standard")
        .Split('\0', StringSplitOptions.RemoveEmptyEntries)
        .Distinct()
        .ToList();

    private string Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
        };
        using var git = Process.Start(startInfo) ?? throw new RemovalException("The script could not start git.");
        var output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        if (git.ExitCode != 0)
            throw new RemovalException($"git {arguments[0]} failed in {root}. Run the script in a git clone of the app.");

        return output;
    }

    // Not a local tool: on Linux, a manifest with dotnet-ef and another tool fails dotnet tool restore (SDK 10.0.403)
    private void RunEf(params string[] arguments)
    {
        var efVersion = XDocument.Load(Path.Combine(root, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .Single(p => (string?)p.Attribute("Include") == "Microsoft.EntityFrameworkCore.Design")
            .Attribute("Version")!.Value;
        Run(root, "dotnet", ["tool", "exec", $"dotnet-ef@{efVersion}", "--yes", "--", .. arguments]);
    }

    private static void Run(string folder, string command, params string[] arguments)
    {
        var line = $"{command} {string.Join(' ', arguments)}";
        Console.WriteLine($"> {line}");
        // On Windows, pnpm is a .cmd file, and Process.Start finds only an .exe
        var startInfo = OperatingSystem.IsWindows() && command == "pnpm"
            ? new ProcessStartInfo("cmd.exe", ["/c", command, .. arguments])
            : new ProcessStartInfo(command, arguments);
        startInfo.WorkingDirectory = folder;
        try
        {
            using var process = Process.Start(startInfo) ?? throw new RemovalException($"The script could not start {command}.");
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new RemovalException($"'{line}' failed in {folder}.");
        }
        catch (Win32Exception exception)
        {
            throw new RemovalException($"The script could not start {command}: {exception.Message}");
        }
    }

    private const string MarkerStart = @"^[ \t]*(?:<!--|//|#|\{/\*)[ \t]*example:";

    [GeneratedRegex(@"(?:^[ \t]*\r?\n)?" + MarkerStart + @"start\b.*?" + MarkerStart + @"end\b[^\n]*(?:\n|\z)", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex ExampleSectionPattern();

    [GeneratedRegex(MarkerStart + @"(?:start|end)\b[^\n]*", RegexOptions.Multiline)]
    private static partial Regex MarkerLinePattern();

    [GeneratedRegex(@"^\d{14}_\w+$")]
    private static partial Regex MigrationIdPattern();
}

internal sealed class RemovalException(string message) : Exception(message);
