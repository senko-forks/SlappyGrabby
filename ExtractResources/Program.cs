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
    ("GrabbySlappy.Ui.", "HeartUi"),
};

// (loose package files in latest.zip itself - not embedded resources: entry name -> folder + file name.
// The .csproj copies these to the output directory next to the DLL.)
var looseEntries = new (string Entry, string Folder, string FileName)[]
{
    ("GrabbySlappy.RpProps.zip", "RpProps", "RpProps.zip"),
};

var counts = new Dictionary<string, int>(StringComparer.Ordinal);
var extracted = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
var unhandled = new List<string>();
foreach (var name in assembly.GetManifestResourceNames())
{
    var handled = false;
    foreach (var (prefix, folder) in prefixes)
    {
        if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;

        var fileName = name[prefix.Length..];
        // (two .csproj globs share the Ui prefix: PropUi\*.png is tracked upstream, HeartUi\*.png is the
        // extracted rest - a Ui file already tracked under PropUi goes back there, or it would embed twice)
        var targetFolder = folder == "HeartUi" && File.Exists(Path.Combine(outputRoot, "PropUi", fileName)) ? "PropUi" : folder;
        var directory = Path.Combine(outputRoot, targetFolder);
        Directory.CreateDirectory(directory);

        using var stream = assembly.GetManifestResourceStream(name)!;
        using var output = File.Create(Path.Combine(directory, fileName));
        stream.CopyTo(output);
        counts[targetFolder] = counts.GetValueOrDefault(targetFolder) + 1;
        if (!extracted.TryGetValue(targetFolder, out var names))
            extracted[targetFolder] = names = new HashSet<string>(StringComparer.Ordinal);
        names.Add(fileName);
        handled = true;
        break;
    }
    if (!handled) unhandled.Add(name);
}

var missingLoose = new List<string>();
foreach (var (entryName, folder, fileName) in looseEntries)
{
    var loose = archive.Entries.FirstOrDefault(e => Path.GetFileName(e.FullName) == entryName);
    if (loose == null) { missingLoose.Add(entryName); continue; }
    var directory = Path.Combine(outputRoot, folder);
    Directory.CreateDirectory(directory);
    using var looseStream = loose.Open();
    using var looseOutput = File.Create(Path.Combine(directory, fileName));
    looseStream.CopyTo(looseOutput);
    counts[folder] = counts.GetValueOrDefault(folder) + 1;
    if (!extracted.TryGetValue(folder, out var looseNames))
        extracted[folder] = looseNames = new HashSet<string>(StringComparer.Ordinal);
    looseNames.Add(fileName);
}

foreach (var (folder, count) in counts)
    Console.WriteLine($"{folder}: {count} file(s)");

// (verification: embedded resources with no prefix above are new asset kinds this
// extractor would silently miss - and files left on disk that the DLL no longer
// contains would be silently embedded again by the .csproj's globs)
var problems = 0;
if (unhandled.Count > 0)
{
    problems++;
    Console.Error.WriteLine($"WARNING: {unhandled.Count} embedded resource(s) not extracted - no matching prefix in ExtractResources/Program.cs:");
    foreach (var name in unhandled.Take(20)) Console.Error.WriteLine($"  {name}");
    if (unhandled.Count > 20) Console.Error.WriteLine($"  ... and {unhandled.Count - 20} more");
}
foreach (var entryName in missingLoose)
{
    problems++;
    Console.Error.WriteLine($"WARNING: {entryName} is not in latest.zip - the {looseEntries.First(e => e.Entry == entryName).Folder} asset would be missing from the build");
}
foreach (var folder in prefixes.Select(p => p.Folder).Concat(looseEntries.Select(e => e.Folder)).Concat(["PropUi"]).Distinct())
{
    var directory = Path.Combine(outputRoot, folder);
    if (!Directory.Exists(directory)) continue;
    extracted.TryGetValue(folder, out var names);
    foreach (var file in Directory.GetFiles(directory))
    {
        var fileName = Path.GetFileName(file);
        if (names == null || !names.Contains(fileName))
        {
            problems++;
            Console.Error.WriteLine($"WARNING: {folder}/{fileName} is not in latest.zip (stale?) - delete it if upstream removed it");
        }
    }
}
if (problems > 0)
{
    Console.Error.WriteLine("asset verification FAILED - resolve the warnings above before publishing");
    return 2;
}

return counts.Count == 0 ? 1 : 0;
