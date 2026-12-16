# TLS certificate rotation

The worker uses TransactionProcessing.CertificateDefaults 2026.12.5 for Kestrel HTTPS. Startup enables its expiry-based rotation by default in code. An explicit `ServiceOptions:KestrelOptions:ReloadEnabled` deployment setting takes precedence. The package defaults `ReloadBeforeExpiry` to one hour.

Within the expiry window, the package checks the configured certificate files every five seconds. It accepts a valid replacement with a matching private key, a verified supplied chain and a later expiry. Invalid, incomplete or unavailable files leave the active certificate in place and are retried. New TLS handshakes use the replacement after acceptance. Existing connections continue using their established TLS session. Session resumption can retain earlier authentication state.

## Operations

* Renew and atomically replace the PFX at the configured `Path`. For PEM, switch a directory symlink containing both the full chain and matching `KeyPath`. Keep private keys restricted to the service identity.
* Keep the PFX password consistent with `ServiceOptions:KestrelOptions:Password`. If it changes, the configuration provider must refresh the value in the running process. Environment variables generally require a restart to change.
* Monitor certificate expiry and reload warnings. If renewal occurs outside the expiry window, it is picked up when the window begins. If no valid replacement is available before expiry, new handshakes may fail client validation.
* Rotation applies to shared HTTPS defaults over HTTP/1.1 and HTTP/2. Explicit endpoint certificates and HTTP/3 are outside the package's rotation mechanism. Use the shared defaults and HTTP/1.1 or HTTP/2 for rotation.
* If rotation is disabled or a deployment cannot refresh its secrets, perform a controlled service restart after installing the renewed certificate and credentials.
