using System.IO.Compression;
using System.Reflection;

var home = Environment.GetEnvironmentVariable("EXTRACT_HOME")
           ?? Directory.GetCurrentDirectory();
var zipPath = Path.Combine(home, "latest.zip");
var outputRoot = Path.Combine(home, "source");

if (!File.Exists(zipPath))
{
    Console.Error.WriteLine($"input zip not found: {zipPath}");
    return 1;
}

using var archive = ZipFile.OpenRead(zipPath);
var entry = archive.Entries.FirstOrDefault(
    e => Path.GetFileName(e.FullName) == "GrabbySlappy.dll");
if (entry == null)
{
    Console.Error.WriteLine($"GrabbySlappy.dll was not found in {zipPath}");
    return 1;
}

using var memory = new MemoryStream();
using (var input = entry.Open()) input.CopyTo(memory);
var assembly = Assembly.Load(memory.ToArray());

var prefixes = new (string Prefix, string Folder)[]
{
    ("GrabbySlappy.Sounds.", "Sounds"),
    ("GrabbySlappy.Leash.", "LeashFiles"),
};

var counts = new Dictionary<string, int>(StringComparer.Ordinal);
foreach (var name in assembly.GetManifestResourceNames())
{
    foreach (var (prefix, folder) in prefixes)
    {
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;

        var fileName = name[prefix.Length..];
        var directory = Path.Combine(outputRoot, folder);
        Directory.CreateDirectory(directory);

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var output = File.Create(Path.Combine(directory, fileName));
        stream.CopyTo(output);
        counts[folder] = counts.GetValueOrDefault(folder) + 1;
        break;
    }
}

foreach (var (folder, count) in counts)
    Console.WriteLine($"{folder}: {count} file(s)");

return counts.Count == 0 ? 1 : 0;
