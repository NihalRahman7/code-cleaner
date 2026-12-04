using System.ComponentModel;
using System.Diagnostics;

// Usage: codeClean [check|fix] [projectFolder]
var mode = args.Length > 0 && args[0] == "fix" ? "fix" : "check";
var root = Path.GetFullPath(args.Length > 1 ? args[1] : ".");

if (!Directory.Exists(root))
{
    Console.Error.WriteLine($"✖ Folder not found {root}");
    return 2;
}

// Safety: fix only on a separate branch with a clean working tree
// For Git projects where you collaborate with other workers
if (mode == "fix")
{
    var branch = Git("rev-parse --abbrev-ref HEAD", root);
    if (branch is null)
    {
        Console.WriteLine("(not a git repository: skipping branch safety checks)");
    }
    else if (branch is "main" or "master")
    {
        Console.Error.WriteLine($"✖ You're on '{branch}'. Create a branch first: git switch -c format-code");
        return 3;
    }
    else if (!string.IsNullOrWhiteSpace(Git("status --porcelain", root)))
    {
        Console.Error.WriteLine("✖ You have uncommitted changes. Commit or stash them first.");
        return 3;
    }
}

// 1. Detect the project type
bool isUnity = Directory.Exists(Path.Combine(root, "Assets"))
            && Directory.Exists(Path.Combine(root, "ProjectSettings"));

// In Unity, only the scripts live in Assets/; everything else is generated
var target = isUnity ? Path.Combine(root, "Assets") : root;
Console.WriteLine($"Project: {root}");
Console.WriteLine($"Type: {(isUnity ? "Unity" : ".NET / plain C#")}");

// 2. Make sure generated folders are never touched (fix only: check must never modify anything)
if (mode == "fix")
{
    EnsureIgnoreFile(root);
    EnsureConfigFile(root);
}
else if (!File.Exists(Path.Combine(root, ".csharpierrc.yaml")))
{
    Console.WriteLine("(no config yet: using CSharpier defaults, 'fix' will create it)");
}

// 3. Check if there's something to format
if (!Directory.EnumerateFiles(target, "*.cs", SearchOption.AllDirectories).Any())
{
    Console.WriteLine("No .cs files found, nothing to do.");
    return 0;
}

int failed = 0;

// 4. Remove unused usings (.NET only, needs a .sln/.slnx/.csproj)
//    Skipped for Unity: usings inside #if UNITY_EDITOR could look unused and get removed
if (!isUnity)
{
    var project = FindProjectOrSolution(root);
    if (project is null)
    {
        Console.WriteLine("\n(no .sln/.slnx/.csproj found, skipping unused usings)");
    }
    else
    {
        if (mode == "fix") EnsureEditorConfig(root);  // Turns on the "unused using" rule (IDE0005)
        var verify = mode == "fix" ? "" : " --verify-no-changes";
        Console.WriteLine($"\n▶ unused usings ({Path.GetFileName(project)})\n");
        if (Run("dotnet", $"format style \"{project}\" --diagnostics IDE0005 --severity info{verify}", root) != 0)
            failed++;
    }
}

// 5. Run the formatter (last, so the final layout is always CSharpier's)
var verb = mode == "fix" ? "format" : "check";
Console.WriteLine($"\n▶ csharpier {verb}\n");
if (Run("csharpier", $"{verb} \"{target}\"", root) != 0) failed++;

// 6. Report
Console.WriteLine(failed == 0
    ? (mode == "fix" ? "\n✔ Cleaned" : "\n✔ All clean")
    : (mode == "fix" ? "\n✖ A step failed, see above" : "\n✖ Needs cleaning, run: codeclean fix"));
return failed == 0 ? 0 : 1;

// ---------- helpers ----------
static int Run(string exe, string arguments, string workDir)
{
    var psi = new ProcessStartInfo(exe, arguments)
    {
        WorkingDirectory = workDir,
        UseShellExecute = false, // output goes straight to the terminal
    };
    try
    {
        using var process = Process.Start(psi)!;
        process.WaitForExit();
        return process.ExitCode;
    }
    catch (Win32Exception)
    {
        Console.Error.WriteLine($"✖ '{exe}' not found. Is it installed and on your PATH?");
        return 127;
    }
}

static void EnsureIgnoreFile(string root)
{
    var path = Path.Combine(root, ".csharpierignore");
    if (File.Exists(path)) return;
    File.WriteAllLines(path, new[]
    {
        "bin/", "obj/", // .NET build output
        "Migrations/", // EF Core generated
        "Library/", "Temp/", "Logs/", "Packages/", "UserSettings/", // Unity
    });
    Console.WriteLine("Created .csharpierignore with default exclusions");
}

static void EnsureConfigFile(string root)
{
    var path = Path.Combine(root, ".csharpierrc.yaml");
    if (File.Exists(path)) return; // never overwrite a project's own settings
    File.WriteAllLines(path, new[]
    {
        "printWidth: 120",
        "useTabs: false",
        "indentSize: 4",
    });
    Console.WriteLine("Created .csharpierrc.yaml with default settings");
}

static string? FindProjectOrSolution(string root)
{
    static bool NotBuildOutput(string f) =>
        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") &&
        !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}");

    static int Depth(string f) => f.Count(c => c == Path.DirectorySeparatorChar);

    // Prefer a solution (covers every project), closest to the root first
    var solution = Directory.EnumerateFiles(root, "*.sln*", SearchOption.AllDirectories)
        .Where(NotBuildOutput).OrderBy(Depth).FirstOrDefault();

    return solution ?? Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
        .Where(NotBuildOutput).OrderBy(Depth).FirstOrDefault();
}

static void EnsureEditorConfig(string root)
{
    // IDE0005 is hidden by default; it must be at least "warning" for dotnet format to fix it
    var path = Path.Combine(root, ".editorconfig");
    const string rule = "dotnet_diagnostic.IDE0005.severity = warning";

    if (!File.Exists(path))
    {
        File.WriteAllText(path, $"root = true\n\n[*.cs]\n{rule}\n");
        Console.WriteLine("Created .editorconfig (unused usings rule)");
    }
    else if (!File.ReadAllText(path).Contains("IDE0005"))
    {
        File.AppendAllText(path, $"\n[*.cs]\n{rule}\n"); // keep the project's existing rules
        Console.WriteLine("Added unused usings rule to .editorconfig");
    }
}


static string? Git(string arguments, string workDir)
{
    var psi = new ProcessStartInfo("git", arguments)
    {
        WorkingDirectory = workDir,
        UseShellExecute = false,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };
    try
    {
        using var process = Process.Start(psi)!;
        var output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();
        return process.ExitCode == 0 ? output : null; // null = not a git repo
    }
    catch (Win32Exception)
    {
        return null; // git not installed
    }
}