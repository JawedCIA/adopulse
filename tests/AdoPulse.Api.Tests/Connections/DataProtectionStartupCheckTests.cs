using AdoPulse.Api.Connections;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AdoPulse.Api.Tests.Connections;

/// <summary>
/// F-064 criterion 4: at startup the app round-trips a test value through Data Protection and stops with a clear
/// message when it fails, instead of failing later when an Admin saves a token. On IIS the usual cause is an app pool
/// that does not load its user profile, which DPAPI needs.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DataProtectionStartupCheckTests
{
    [Fact]
    public void Startup_stops_with_a_clear_message_when_the_keys_cannot_protect()
    {
        using var api = new TestApi(testServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IDataProtectionProvider>(new BrokenProvider())));

        var error = Assert.ThrowsAny<Exception>(() => api.Factory.CreateClient());

        var message = Flatten(error);
        Assert.Contains("Data Protection cannot encrypt", message, StringComparison.Ordinal);
        Assert.Contains("Load User Profile", message, StringComparison.Ordinal);
        Assert.Contains("docs/INSTALL-IIS.md", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Startup_stops_when_a_value_does_not_come_back_unchanged()
    {
        using var api = new TestApi(testServices: services =>
            services.Replace(ServiceDescriptor.Singleton<IDataProtectionProvider>(new GarblingProvider())));

        var error = Assert.ThrowsAny<Exception>(() => api.Factory.CreateClient());

        Assert.Contains("Data Protection cannot encrypt", Flatten(error), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Working_keys_pass_the_check()
    {
        using var api = new TestApi();
        var check = api.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<DataProtectionStartupCheck>().Single();

        await check.StartAsync(TestContext.Current.CancellationToken);
    }

    private static string Flatten(Exception error)
    {
        var messages = new List<string>();
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }
        return string.Join(" | ", messages);
    }

    private sealed class BrokenProvider : IDataProtectionProvider, IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;

        public byte[] Protect(byte[] plaintext) =>
            throw new System.Security.Cryptography.CryptographicException("The system cannot find the file specified.");

        public byte[] Unprotect(byte[] protectedData) => throw new System.Security.Cryptography.CryptographicException("no key");
    }

    private sealed class GarblingProvider : IDataProtectionProvider, IDataProtector
    {
        public IDataProtector CreateProtector(string purpose) => this;

        public byte[] Protect(byte[] plaintext) => plaintext;

        public byte[] Unprotect(byte[] protectedData) => [.. protectedData.Reverse()];
    }
}
