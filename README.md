# SubscriptionService

## HTTPS deployment

The Worker serves HTTPS on port 8080. `TransactionProcessing.CertificateDefaults` reads the PFX settings from `ServiceOptions:KestrelOptions:Path` and `ServiceOptions:KestrelOptions:Password`; startup fails if either certificate file or its password is invalid.

For Windows service deployments, provision `C:\ProgramData\TransactionProcessing\Certificates\subscriptionservice.pfx` on each target host before deployment. The deploy workflow grants the LocalSystem service identity read access and reads the PFX password from the GitHub Environment secret `SUBSCRIPTION_SERVICE_CERTIFICATE_PASSWORD`.

For Docker, mount the PFX read-only at `/https/subscriptionservice.pfx` and provide `ServiceOptions__KestrelOptions__Password` through the runtime secret mechanism. The image listens on HTTPS port 8080. Do not bake the PFX or password into the image.

The GitHub build workflows restore from the private Feedz source and require the repository secrets `FEEDZ_USERNAME` and `FEEDZ_PASSWORD`. Docker builds pass the NuGet credentials using BuildKit secrets.
See [TLS certificate rotation](docs/tls-certificate-rotation.md) for deployment and operational guidance.
