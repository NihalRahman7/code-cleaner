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


// 1. Detect the project type
bool isUnity = Directory.Exists(Path.Combine(root, "Assets"))
            && Directory.Exists(Path.Combine(root, "ProjectSettings"));

// In Unity, only the scripts live in Assets/; everything else is generated
var target = isUnity ? Path.Combine(root, "Assets") : root;
Console.WriteLine($"Project: {root}");
Console.WriteLine($"Type: {(isUnity ? "Unity" : ".NET / plain C#")}");

// 2. Make sure generated folders are never touched
EnsureIgnoreFile(root);
EnsureConfigFile(root); // Creates a .yaml file on rules on how to format

// 3. Check if there's something to format
if (!Directory.EnumerateFiles(target, "*.cs", SearchOption.AllDirectories).Any())
{
    Console.WriteLine("No .cs files found, nothing to do.");
    return 0;
}

// 4. Run the formatter
var verb = mode == "fix" ? "format" : "check";
Console.WriteLine($"\n▶ csharpier {verb}\n");
int exit = Run("csharpier", $"{verb} \"{target}\"", root);

// 5. Report
Console.WriteLine(exit == 0
    ? (mode == "fix" ? "\n✔ Formatted" : "\n✔ All clean")
    : (mode == "fix" ? "\n✖ Formatter failed" : "\n✖ Some files need formatting, run: codeclean fix"));
return exit;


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
        Console.Error.WriteLine($"✖ '{exe}' not found. Install it: dotnet tool install -g csharpier");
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