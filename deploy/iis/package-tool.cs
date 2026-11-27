#:property RestorePackagesWithLockFile=false
#:property PublishAot=false
// The IIS package's zip and check steps (F-064), run by package.sh with `dotnet run` (a .NET 10 single-file program),
// because the dev container has no zip tools and needs no new ones.
//   dotnet run deploy/iis/package-tool.cs -- zip <folder> <zip>
//   dotnet run deploy/iis/package-tool.cs -- check <zip>
// The check fails when a file the site needs is missing, or when something that must never ship is present:
// Development settings, debug symbols, a database, Data Protection keys, or a private key or certificate.
using System.IO.Compression;

if (args is ["zip", var folder, var zip])
{
    File.Delete(zip);
    ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: false);
    Console.WriteLine($"wrote {zip} ({new FileInfo(zip).Length / 1024 / 1024} MB)");
    return 0;
}

if (args is ["check", var package])
{
    using var archive = ZipFile.OpenRead(package);
    var names = archive.Entries.Select(entry => entry.FullName.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
    var problems = new List<string>();
    string[] required =
    [
        "AdoPulse.Api.exe", "AdoPulse.Api.dll", "web.config", "appsettings.json", "appsettings.Production.json",
        "wwwroot/index.html", "INSTALL-IIS.md",
    ];
    problems.AddRange(required.Where(name => !names.Contains(name)).Select(name => $"missing: {name}"));
    if (!names.Any(name => name.StartsWith("wwwroot/assets/", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
    {
        problems.Add("missing: the web app's scripts under wwwroot/assets/");
    }
    string[] forbiddenEndings = [".pdb", ".db", ".db-shm", ".db-wal", ".pfx", ".p12", ".key", ".pem"];
    foreach (var name in names)
    {
        var file = Path.GetFileName(name);
        if (file.Equals("appsettings.Development.json", StringComparison.OrdinalIgnoreCase)
            || forbiddenEndings.Any(ending => file.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
            || name.StartsWith("data/keys/", StringComparison.OrdinalIgnoreCase) && file.Length > 0)
        {
            problems.Add($"must not ship: {name}");
        }
    }
    var webConfig = archive.GetEntry("web.config");
    if (webConfig is not null)
    {
        using var reader = new StreamReader(webConfig.Open());
        var text = reader.ReadToEnd();
        if (!text.Contains("hostingModel=\"inprocess\"", StringComparison.Ordinal) || !text.Contains("AdoPulse.Api.exe", StringComparison.Ordinal))
        {
            problems.Add("web.config is not the in-process configuration from deploy/iis");
        }
    }
    foreach (var problem in problems)
    {
        Console.Error.WriteLine(problem);
    }
    Console.WriteLine(problems.Count == 0 ? $"package ok: {names.Count} files" : $"package has {problems.Count} problem(s)");
    return problems.Count == 0 ? 0 : 1;
}

Console.Error.WriteLine("usage: package-tool.cs zip <folder> <zip> | check <zip>");
return 2;
