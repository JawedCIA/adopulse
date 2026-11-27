using System.Text.Json;
using System.Xml.Linq;

namespace AdoPulse.Architecture.Tests;

/// <summary>
/// F-064: the files the IIS package ships from deploy/iis. web.config runs the app in process with WebSockets on,
/// WebDAV removed, and stdout logging off; it leaves authentication to the site (those sections are locked at the
/// server level and would stop the site with 500.19). The sample settings carry no secrets.
/// </summary>
public sealed class IisPackageTests
{
    private static XElement WebServer()
    {
        var document = XDocument.Load(Repository.PathOf("deploy/iis/web.config"));
        return document.Root!.Element("location")!.Element("system.webServer")!;
    }

    [Fact]
    public void Web_config_runs_the_self_contained_app_in_process_with_stdout_logging_off()
    {
        var module = WebServer().Element("aspNetCore")!;

        Assert.Equal(@".\AdoPulse.Api.exe", (string?)module.Attribute("processPath"));
        Assert.Equal("inprocess", (string?)module.Attribute("hostingModel"));
        Assert.Equal("false", (string?)module.Attribute("stdoutLogEnabled"));
        Assert.Equal(@".\logs\stdout", (string?)module.Attribute("stdoutLogFile"));
        var environment = module.Element("environmentVariables")!.Elements("environmentVariable")
            .Single(variable => (string?)variable.Attribute("name") == "ASPNETCORE_ENVIRONMENT");
        Assert.Equal("Production", (string?)environment.Attribute("value"));
        var handler = WebServer().Element("handlers")!.Elements("add").Single();
        Assert.Equal("AspNetCoreModuleV2", (string?)handler.Attribute("modules"));
    }

    [Fact]
    public void Web_config_turns_websockets_on_and_removes_webdav()
    {
        var webServer = WebServer();

        Assert.Equal("true", (string?)webServer.Element("webSocket")?.Attribute("enabled"));
        Assert.Contains(webServer.Element("modules")!.Elements("remove"), remove => (string?)remove.Attribute("name") == "WebDAVModule");
        Assert.Contains(webServer.Element("handlers")!.Elements("remove"), remove => (string?)remove.Attribute("name") == "WebDAV");
    }

    [Fact]
    public void Web_config_leaves_authentication_to_the_site()
    {
        Assert.Null(WebServer().Element("security")?.Element("authentication"));
    }

    [Fact]
    public void Sample_production_settings_use_windows_sign_in_and_hold_no_secrets()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText(Repository.PathOf("deploy/iis/appsettings.Production.json")));

        Assert.Equal("Negotiate", settings.RootElement.GetProperty("Auth").GetProperty("Mode").GetString());
        var names = new List<string>();
        Collect(settings.RootElement, names);
        Assert.DoesNotContain(names, name =>
            name.Contains("secret", StringComparison.OrdinalIgnoreCase)
            || name.Contains("password", StringComparison.OrdinalIgnoreCase)
            || name.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_package_script_builds_with_the_shipped_files_and_checks_the_result()
    {
        var script = File.ReadAllText(Repository.PathOf("deploy/iis/package.sh"));

        Assert.Contains("-r win-x64 --self-contained true", script, StringComparison.Ordinal);
        Assert.Contains("cp deploy/iis/web.config", script, StringComparison.Ordinal);
        Assert.Contains("rm -f \"$staging/appsettings.Development.json\"", script, StringComparison.Ordinal);
        Assert.Contains("package-tool.cs -- check", script, StringComparison.Ordinal);
    }

    private static void Collect(JsonElement element, List<string> names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                names.Add(property.Name);
                Collect(property.Value, names);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                Collect(item, names);
            }
        }
    }
}
