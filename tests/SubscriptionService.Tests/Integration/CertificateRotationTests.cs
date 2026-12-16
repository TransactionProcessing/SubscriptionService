using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SubscriptionService.Worker;

namespace SubscriptionService.Tests.Integration;

public sealed class CertificateRotationTests
{
    [Fact]
    public async Task Worker_rotates_for_new_connections_and_keeps_valid_certificate_on_failure()
    {
        string directory = Directory.CreateTempSubdirectory("subscription-tls-").FullName;
        try
        {
            using RSA rootKey = RSA.Create(2048);
            var rootRequest = new CertificateRequest("CN=Test CA", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            rootRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            using X509Certificate2 root = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10));
            using X509Certificate2 original = CreateLeaf(root, DateTimeOffset.UtcNow.AddMinutes(30));
            using X509Certificate2 renewed = CreateLeaf(root, DateTimeOffset.UtcNow.AddDays(2));
            const string password = "test-password";
            string path = Path.Combine(directory, "server.pfx");
            WritePfx(path, original, root, password);

            var failures = new ReloadFailureLogger();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ServiceOptions:KestrelOptions:Path"] = path,
                ["ServiceOptions:KestrelOptions:Password"] = password
            });
            builder.Logging.AddProvider(failures);
            builder.ConfigureSubscriptionServiceHttps();
            await using WebApplication app = builder.Build();
            app.Urls.Add("https://127.0.0.1:0");
            app.MapGet("/", () => "ready");
            await app.StartAsync();
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using HttpClient existing = CreateClient(root, out Func<string?> existingThumbprint, out Func<int> handshakes);
            Assert.Equal("ready", await existing.GetStringAsync(address));
            Assert.Equal(original.Thumbprint, existingThumbprint());

            File.WriteAllText(path, "incomplete");
            await failures.Failed.Task.WaitAsync(TimeSpan.FromSeconds(20));
            using (HttpClient probe = CreateClient(root, out Func<string?> thumbprint, out _))
            {
                Assert.Equal("ready", await probe.GetStringAsync(address));
                Assert.Equal(original.Thumbprint, thumbprint());
            }

            string temporary = path + ".new";
            WritePfx(temporary, renewed, root, password);
            File.Move(temporary, path, overwrite: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            while (true)
            {
                timeout.Token.ThrowIfCancellationRequested();
                using HttpClient probe = CreateClient(root, out Func<string?> thumbprint, out _);
                Assert.Equal("ready", await probe.GetStringAsync(address, timeout.Token));
                if (thumbprint() == renewed.Thumbprint) break;
                await Task.Delay(250, timeout.Token);
            }

            Assert.Equal("ready", await existing.GetStringAsync(address));
            Assert.Equal(1, handshakes());
            await app.StopAsync();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static X509Certificate2 CreateLeaf(X509Certificate2 root, DateTimeOffset expiry)
    {
        using RSA key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, true));
        using X509Certificate2 signed = request.Create(root, DateTimeOffset.UtcNow.AddMinutes(-5), expiry, RandomNumberGenerator.GetBytes(16));
        return signed.CopyWithPrivateKey(key);
    }

    private static void WritePfx(string path, X509Certificate2 leaf, X509Certificate2 root, string password)
    {
        using X509Certificate2 publicRoot = X509CertificateLoader.LoadCertificate(root.RawData);
        var certificates = new X509Certificate2Collection { leaf, publicRoot };
        File.WriteAllBytes(path, certificates.Export(X509ContentType.Pkcs12, password)!);
    }

    private static HttpClient CreateClient(X509Certificate2 root, out Func<string?> thumbprint, out Func<int> handshakes)
    {
        string? captured = null;
        int count = 0;
        var policy = new X509ChainPolicy
        {
            TrustMode = X509ChainTrustMode.CustomRootTrust,
            RevocationMode = X509RevocationMode.NoCheck,
            DisableCertificateDownloads = true
        };
        policy.CustomTrustStore.Add(root);
        var handler = new SocketsHttpHandler { UseProxy = false };
        handler.SslOptions.CertificateChainPolicy = policy;
        handler.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, errors) =>
        {
            captured = certificate?.GetCertHashString();
            Interlocked.Increment(ref count);
            return errors == SslPolicyErrors.None;
        };
        thumbprint = () => captured;
        handshakes = () => count;
        return new HttpClient(handler);
    }

    private sealed class ReloadFailureLogger : ILoggerProvider, ILogger
    {
        public TaskCompletionSource Failed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning && formatter(state, exception).StartsWith("TLS certificate reload failed", StringComparison.Ordinal))
                Failed.TrySetResult();
        }
        public void Dispose() { }
    }
}
