using TransactionProcessing.CertificateDefaults;

namespace SubscriptionService.Worker;

public static class SubscriptionServiceHttpsExtensions
{
    public static void ConfigureSubscriptionServiceHttps(this WebApplicationBuilder builder)
    {
        const string reloadEnabled = "ServiceOptions:KestrelOptions:ReloadEnabled";
        if (builder.Configuration[reloadEnabled] is null)
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [reloadEnabled] = "true"
            });
        }

        builder.WebHost.ConfigureTransactionProcessingHttps();
    }
}
