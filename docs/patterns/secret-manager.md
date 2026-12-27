# Secret Manager

Many components of this template rely on an implementation of the `ISecretManagerService` interface to function. Use of
a secret manager is highly encouraged for values that could have sensitive information such as credentials to external
services.

Currently, the template provides 5 possible implementations:

* [AWS SSM Parameter Store](https://docs.aws.amazon.com/systems-manager/latest/userguide/systems-manager-parameter-store.html)
* [Azure Key Vault](https://azure.microsoft.com/en-us/products/key-vault)
* [Docker Secrets](https://docs.docker.com/reference/compose-file/secrets/)
  ([Secondary Link](https://docs.docker.com/engine/swarm/secrets/))
* [HashiCorp Vault](https://developer.hashicorp.com/vault) (KV version 2 secrets engine)
    * Also works with [OpenBao](https://openbao.org/). See [OpenBao](#openbao) below.
* [Infisical](https://infisical.com/docs)

Pick one in `src/RedShirt.Example.Api/Extensions/ServiceCollectionExtensions.cs` by swapping the active
`AddSecretManager*` call for one of the commented-out alternatives, and add that project's `Extensions` using.

The Vault and Infisical secret managers validate their settings when the host starts, and so does the build: NSwag
starts the host to generate `swagger.json`. The API's `.csproj` gives NSwag placeholder Vault and Infisical settings
for this, next to its placeholder authentication settings. Nothing is contacted with them.

| Secret manager  | Registration                    | Configuration section          | Example key                     |
|-----------------|---------------------------------|--------------------------------|---------------------------------|
| AWS SSM         | `AddSecretManagerSsm`           | (AWS SDK defaults)             | `/redis/connection-string`      |
| Azure Key Vault | `AddSecretManagerAzureKeyVault` | `Common:Secrets:AzureKeyVault` | `redis-connection-string`       |
| Docker Secrets  | `AddSecretManagerDocker`        | `Common:Secrets:Docker`        | `redis-connection-string`       |
| HashiCorp Vault | `AddSecretManagerVault`         | `Common:Secrets:Vault`         | `redis/connection-string#value` |
| Infisical       | `AddSecretManagerInfisical`     | `Common:Secrets:Infisical`     | `/redis/connection-string`      |

Both Vault and Infisical accept SSM-style keys such as `/redis/connection-string` as-is, so the template's default
secret paths keep working when switching to either one.

## Docker Secrets

While the other secret managers are more straightforward with their plans, Docker Secrets has some caveats and
assumptions that should be documented.

In general, I would encourage the use of a secret manager other than Docker Secrets. Compared to other options it lacks
flexibility. However, it may be exactly what is needed for a small-scale environment.

Other notes:

* Unlike other secret managers, a container instance's secrets cannot be rotated without restarting the
* Secrets are assumed to be files in `/run/secrets`
    * This directory can be overridden by setting a new path in `COMMON__SECRETS__DOCKER__DIRECTORY`
* Secret keys are assumed to be roughly equal to the underlying file specified in the Docker stack configuration. If the
  file does not meet these guidelines and because the compose file specifies another target path within the container,
  then the secret manager has nothing with which to resolve a key to a file containing a value. After checking the exact
  name of the key under the secret directory, the secret manager will attempt the path with a few file extensions
  (though realistically, only the flat key match will probably be useful).
    * For example, with no overriding directory the key `foo-password` will be searched for under the following absolute
      paths:
        * `/run/secrets/foo-password`
        * `/run/secrets/foo-password.txt`
        * `/run/secrets/foo-password.json`
    * In general, it's advised not to meddle with secret targets within the container at all if you plan to use them
      with this template's Docker secret manager.
* The implementation has not been tested under Docker Swarm, and as such hasn't been tested with external secrets.

## Azure Key Vault Local Testing Mode

For local testing against a Key Vault emulator, set `COMMON__SECRETS__AZURE_KEY_VAULT__GENERATE_LOCAL_TESTING_TOKEN` to
`true`. In this mode the API:

* Sends a syntactically valid but bogus access token that only an emulator accepts.
* Trusts only the emulator's own certificate, read from
  `COMMON__SECRETS__AZURE_KEY_VAULT__LOCAL_TESTING_CA_CERTIFICATE_PATH`, for its Key Vault connection. The system
  trust store is not changed, and hostname checks stay on.
* Fails at startup if that path is not set or the file does not exist.
* Logs a warning when the Key Vault client is created.

Never enable this mode outside of local testing. Pinning the certificate means an API that was misconfigured with it
still refuses servers that cannot present a certificate issued by the pinned CA. But the bogus token cannot
authenticate against a real Key Vault, so secret lookups would fail.

This template's local stack does not include a Key Vault emulator (it uses SSM through MiniStack).
`test/local/scripts/azure/generate-azure-key-vault-cert.sh` creates an emulator certificate and copies its public part
to `test/local/config/azure-key-vault-ca/`. "Pivoting to Azure Key Vault" in `test/local/README.md` lists the steps for
wiring an emulator into the local stack.

## HashiCorp Vault

`RedShirt.Example.Api.Common.HashiCorp.VaultSecretManager` reads from a
[KV version 2](https://developer.hashicorp.com/vault/docs/secrets/kv/kv-v2) secrets engine through
[VaultSharp](https://github.com/rajanadar/VaultSharp). There is no official HashiCorp SDK for .NET, and VaultSharp is
the community library that most .NET projects use.

### Vault keys

A key names a secret path and one field of that secret: `path/to/secret#field`.

* Leading slashes are ignored, so `/redis/connection-string` and `redis/connection-string` are the same secret.
* Without `#field`, the field named by `DefaultField` is read (`value` unless configured).
* Path segments and field names may use letters, digits, `.`, `_` and `-`. Empty, `.` and `..` segments are rejected.
* Values that are not JSON strings (numbers, booleans, nested objects) are returned as their JSON text.
* `GetSecretsAsync` reads each distinct path once, however many of its fields are requested.

To store the template's Redis connection string so the default key works:

```bash
vault kv put -mount=secret redis/connection-string value="redis:6379"
```

### Vault configuration

| Environment variable                            | Default    | Notes                                         |
|-------------------------------------------------|------------|-----------------------------------------------|
| `COMMON__SECRETS__VAULT__ADDRESS`               | (required) | For example `https://vault.example.com:8200`. |
| `COMMON__SECRETS__VAULT__NAMESPACE`             | (none)     | Vault Enterprise or HCP Vault namespace.      |
| `COMMON__SECRETS__VAULT__AUTH_METHOD`           | `Token`    | `Token` or `AppRole`.                         |
| `COMMON__SECRETS__VAULT__TOKEN`                 | (none)     | Required for `Token`.                         |
| `COMMON__SECRETS__VAULT__APP_ROLE_ROLE_ID`      | (none)     | Required for `AppRole`.                       |
| `COMMON__SECRETS__VAULT__APP_ROLE_SECRET_ID`    | (none)     | Omit only for roles with `bind_secret_id`.    |
| `COMMON__SECRETS__VAULT__APP_ROLE_MOUNT_POINT`  | `approle`  |                                               |
| `COMMON__SECRETS__VAULT__KEY_VALUE_MOUNT_POINT` | `secret`   | Mount point of the KV version 2 engine.       |
| `COMMON__SECRETS__VAULT__DEFAULT_FIELD`         | `value`    | Field read when a key has no `#field`.        |
| `COMMON__SECRETS__VAULT__TIMEOUT_SECONDS`       | (none)     | Per-request timeout. VaultSharp default.      |

Settings are validated when the API starts. A missing address, or missing credentials for the chosen auth method,
stops startup with an error that names the setting.

### Vault authentication notes

* **Token**: The token is used as-is and never renewed. Give it a long enough TTL, make it periodic, or prefer AppRole.
  Vault answers an expired token with 403, which is reported as a permanent failure.
* **AppRole**: VaultSharp logs in on the first request and keeps the token. When Vault answers 403, the API drops that
  token, logs in again, and retries the request once. A real permission problem fails the second attempt as well,
  so a missing policy costs one extra login per request.

### Vault failure handling

Like the SSM secret manager, requests go through a retry wrapper (3 retries with exponential backoff) and failures are
classified into `ApiSecretManagerException`:

| Vault response                     | Retried | Externally solvable |
|------------------------------------|---------|---------------------|
| 400                                | No      | No                  |
| 401, 403, 404                      | No      | Yes                 |
| 412, 429, 473, 5xx                 | Yes     | Yes                 |
| No response (network, timeout)     | Yes     | Yes                 |
| Secret exists but field is missing | No      | Yes                 |

VaultSharp has no cancellation support. A cancelled request stops being awaited at once, but the HTTP call carries on
in the background until it finishes or reaches `TIMEOUT_SECONDS`.

A warning is logged when `ADDRESS` uses plain HTTP. That is fine for `vault server -dev`, but nowhere else.

### Trying Vault locally

The local stack does not include Vault. To try it, run a development server, store the secrets the API expects, and
point the API at it with the `COMMON__SECRETS__VAULT__*` settings that are commented out in
`test/local/docker-compose.yaml`:

```bash
docker run --rm -d --name vault -p 8200:8200 -e VAULT_DEV_ROOT_TOKEN_ID=dev-root hashicorp/vault
```

A dev server mounts a KV version 2 engine at `secret/` and keeps everything in memory.

The secret manager has been run this way against Vault 2.2.2 with both AppRole and token auth: the CRUD integration
test (`test/local/scripts/test/test-crud-controllers.py`), calls through the Foo and Bar connectors, and a secret
rotation after the AppRole token had expired. Some things worth knowing when you set up AppRole for a test like that:

* A short role `token_ttl` (for example `90s`) shows the re-login: an expired token gets 403 `permission denied`, the
  wrapper logs `Vault rejected the current token. Logging in again before retrying.`, and the read succeeds.
* Fixed IDs keep the API's settings stable: `auth/approle/role/<role>/role-id` takes a chosen `role_id`, and
  `auth/approle/role/<role>/custom-secret-id` takes a chosen `secret_id`. Registering the same secret ID twice fails
  with `SecretID is already registered`. Do not test for it with `secret-id/lookup`, which succeeds with no data for
  an unknown ID.
* `vault audit enable file file_path=stdout` shows every path the API reads in the container's output.

### Extending Vault: Kubernetes auth

The Vault secret manager supports Token and AppRole only. Supporting the
[Kubernetes auth method](https://developer.hashicorp.com/vault/docs/auth/kubernetes) would take these changes:

1. Add `Kubernetes` to `VaultAuthMethod`.
2. Add settings to `VaultConfigurationModel`:
    * `KubernetesRole`: the Vault role bound to the pod's service account (required).
    * `KubernetesMountPoint`: defaults to `kubernetes`.
    * `KubernetesServiceAccountTokenPath`: defaults to `/var/run/secrets/kubernetes.io/serviceaccount/token`.
3. Extend `HasCredentialsForAuthMethod` so `Kubernetes` requires `KubernetesRole`, and consider failing validation
   when the token file does not exist.
4. Add a `VaultAuthMethod.Kubernetes` arm to `VaultClientFactory.CreateAuthMethodInfo` that reads the token file and
   returns `new KubernetesAuthMethodInfo(mountPoint, role, jwt)`.
5. Handle token rotation. This is the part that needs real care. Kubernetes projected service account tokens are
   rotated by the kubelet (typically hourly), but `KubernetesAuthMethodInfo` keeps the JWT string it was given. The
   current re-login path (`ResetVaultToken` on 403 in `VaultClientWrapper`) would log in again with the old, expired
   JWT and fail. Instead, for Kubernetes, have `VaultClientWrapper` depend on `IVaultClientFactory` and build a new
   client (rereading the token file) when Vault answers 403, rather than resetting the token on the existing one.
   Swap the client under a lock, so concurrent requests do not each rebuild it.
6. Add tests next to the existing AppRole ones: settings validation, the factory arm, and the rebuild-on-403 path.
7. On the Vault side: `vault auth enable kubernetes`, configure `kubernetes_host`, and create a role bound to the
   API's service account name and namespace with a policy that can read the secrets.

Other login-based methods that VaultSharp supports (JWT/OIDC, AWS, Azure, GCP, TLS certificates) follow the same
shape. Methods with a credential that rotates outside the process need the same care as step 5.

### Extending Vault: KV version 1

Only KV version 2 is supported. Supporting a [KV version 1](https://developer.hashicorp.com/vault/docs/secrets/kv/kv-v1)
mount would take these changes:

1. Add a `KeyValueVersion` setting to `VaultConfigurationModel` (`1` or `2`, default `2`) and validate it.
2. Rename `IVaultClientWrapper.ReadKeyValueV2SecretAsync` to something version-neutral, such as
   `ReadKeyValueSecretAsync`, and branch inside `VaultClientWrapper.ReadAsync`:
    * Version 2 (current): `client.V1.Secrets.KeyValue.V2.ReadSecretAsync(path, null, mountPoint, null)`, then
      `secret.Data.Data`.
    * Version 1: `client.V1.Secrets.KeyValue.V1.ReadSecretAsync(path, mountPoint, null)`, then `secret.Data`. Version 1
      has no `data`/`metadata` envelope, so the fields are one level up.
3. Nothing else should need to change. Key parsing, field extraction, retry and classification are the same for both
   versions. A missing secret is still a 404.
4. Mention the default mount point in the docs. Older Vault releases and some installations mount version 1 at `kv/`
   or `secret/`, so `KEY_VALUE_MOUNT_POINT` usually needs setting explicitly.
5. Add wrapper tests for the version 1 branch, and an options test for the new setting.

This keeps one KV version per API. Reading from version 1 and version 2 mounts at the same time would need the mount
and version in the key itself (for example `kv1:path#field`), which is a larger change to `VaultSecretReference`.

### OpenBao

[OpenBao](https://openbao.org/) is the Linux Foundation fork of Vault, made after HashiCorp moved Vault to the Business
Source License. It is MPL 2.0 licensed, which may matter if Vault's license is a concern for you.

The Vault secret manager works against OpenBao without code changes. It has been run against an OpenBao 2.7.4 dev
server with the same checks as Vault (see [Trying Vault locally](#trying-vault-locally)): AppRole and token auth, the
CRUD integration test, the Foo and Bar connectors, and a rotation after the AppRole token had expired. OpenBao answered
the expired token the same way, and the wrapper logged in again. That covers the releases tested, not the future (see
the caveats). Why it works:

* OpenBao forked from Vault 1.14 and keeps the same `/v1/...` HTTP API. VaultSharp only speaks that HTTP API, so it
  does not know or care which server answers.
* Everything this secret manager uses exists in OpenBao: the `X-Vault-Token` header (or a bearer token), the KV
  version 2 engine (`/v1/<mount>/data/<path>`), token auth and AppRole auth.
* Namespaces arrived in OpenBao 2.3, routed with the same `X-Vault-Namespace` header that VaultSharp sends for
  `COMMON__SECRETS__VAULT__NAMESPACE`. Leave `NAMESPACE` unset on older OpenBao releases.
* The status codes the failure classification relies on (400, 403, 404, 429, 5xx) mean the same thing. 473 is a Vault
  Enterprise performance standby code. OpenBao may never send it, which is harmless.

The caveats:

* OpenBao's API documentation says it does not yet promise backwards compatibility, even for the `/v1` prefix. The two
  projects can drift apart, and VaultSharp is developed and tested against Vault, not OpenBao.
* The Kubernetes auth and KV version 1 notes above apply unchanged, since OpenBao has both.
* Unlike Vault, OpenBao refuses to enable audit devices through its API (`cannot enable audit device via API`). Declare
  them in the server configuration instead.

If you adopt OpenBao:

1. Configure it exactly as for Vault. Every setting keeps its `COMMON__SECRETS__VAULT__*` name.
2. Smoke test your own OpenBao release with a real key, for example the Redis connection string. Running the
   container with no arguments starts a dev server.

   ```bash
   docker run --rm -d --name openbao -p 8200:8200 -e BAO_DEV_ROOT_TOKEN_ID=dev-root openbao/openbao
   ```

   The 2.7.4 dev server mounts KV version 2 at `secret/`, as Vault's does. On other releases, check with
   `bao secrets list -detailed` (look for `version:2`), and create one with
   `bao secrets enable -version=2 -path=secret kv` if it is not there.
3. Recheck after upgrading OpenBao or VaultSharp. If the two do drift apart, the fix most likely belongs in
   `VaultClientWrapper`, which is the only class that calls VaultSharp's secrets API.
4. Keep the `HashiCorp` project name and `AddSecretManagerVault` while the APIs match. Renaming would only add a second
   name for the same code. If OpenBao-only differences ever need code, copy the project into an `OpenBao` one at that
   point rather than branching inside the Vault one.

## Infisical

`RedShirt.Example.Api.Common.Infisical.SecretManager` reads secrets with a
[Universal Auth](https://infisical.com/docs/documentation/platform/identities/universal-auth) machine identity.

It calls the Infisical REST API directly through `IHttpClientFactory` rather than using the official `Infisical.Sdk`
package. As of version 3.0.4, the SDK:

* Retries every non-success response, 404 and 403 included, three times with 2, 4 and 8 seconds of backoff. A
  missing secret takes about 14 seconds to fail, before this template's own retries.
* Throws `HttpRequestException` without `StatusCode` set, so failures could only be classified by parsing messages.
* Takes no `CancellationToken` and creates its own `HttpClient`.

The secret manager only needs two endpoints (login and read a secret), so a small client is the simpler choice. If a
later SDK release fixes these, switching would only touch `InfisicalApiClient`.

### Infisical keys

A key is a secret name, optionally preceded by folders.

| Key                        | `SECRET_PATH` | Folder read     | Secret name         |
|----------------------------|---------------|-----------------|---------------------|
| `DB_PASSWORD`              | `/api`        | `/api`          | `DB_PASSWORD`       |
| `database/DB_PASSWORD`     | `/api`        | `/api/database` | `DB_PASSWORD`       |
| `/redis/connection-string` | `/api`        | `/redis`        | `connection-string` |

* A leading slash makes the folder absolute and ignores `SECRET_PATH`.
* Folders and names may use letters, digits, `.`, `_` and `-`. Empty, `.` and `..` segments are rejected.
* Secret references (`${...}`) are expanded, and imported secrets are found, unless turned off in configuration.

### Infisical configuration

| Environment variable                                   | Default                     | Notes                         |
|--------------------------------------------------------|-----------------------------|-------------------------------|
| `COMMON__SECRETS__INFISICAL__SITE_URL`                 | `https://app.infisical.com` | EU, or a self-hosted address. |
| `COMMON__SECRETS__INFISICAL__PROJECT_ID`               | (required)                  | From the project settings.    |
| `COMMON__SECRETS__INFISICAL__ENVIRONMENT`              | (required)                  | Slug: `dev`, `prod`, etc      |
| `COMMON__SECRETS__INFISICAL__SECRET_PATH`              | `/`                         | Folder for relative keys      |
| `COMMON__SECRETS__INFISICAL__CLIENT_ID`                | (required)                  | Machine identity client ID.   |
| `COMMON__SECRETS__INFISICAL__CLIENT_SECRET`            | (required)                  | Machine identity secret.      |
| `COMMON__SECRETS__INFISICAL__EXPAND_SECRET_REFERENCES` | `true`                      |                               |
| `COMMON__SECRETS__INFISICAL__INCLUDE_IMPORTS`          | `true`                      |                               |
| `COMMON__SECRETS__INFISICAL__TIMEOUT_SECONDS`          | (none)                      | Per-request timeout           |

The EU region is `https://eu.infisical.com`. Settings are validated when the API starts.

The client secret is a bootstrap credential, so it has to come from outside Infisical: an orchestrator secret,
a Kubernetes secret, a Docker secret mounted as an environment variable, etc. Give the identity read-only access
to only the environments and folders the API needs.

### Infisical authentication notes

* The access token is cached and refreshed shortly before it expires: 60 seconds early, or at 90% of the lifetime
  for tokens shorter than 10 minutes. Concurrent requests share a single login.
* When Infisical answers 401 (a token revoked or expired early), the API drops the token, logs in again, and retries
  once.
* Error messages carry the HTTP status and Infisical's own error message (trimmed to 256 characters). They never
  include the client secret or the access token.

### Infisical failure handling

| Infisical response             | Retried | Externally solvable          |
|--------------------------------|---------|------------------------------|
| 400 and other 4xx              | No      | No                           |
| 401 (after re-login), 403, 404 | No      | Yes                          |
| 408, 429, 5xx                  | Yes     | Yes                          |
| No response (network, timeout) | Yes     | Yes                          |
| Unreadable response body       | No      | Not classified, surfaces raw |

A warning is logged when `SITE_URL` uses plain HTTP.

### Trying Infisical locally

The local stack does not include Infisical, because a self-hosted instance needs PostgreSQL and Redis alongside it. The
quickest way to try it is a free Infisical Cloud project with a Universal Auth machine identity, using the
`COMMON__SECRETS__INFISICAL__*` settings that are commented out in `test/local/docker-compose.yaml`. To self-host,
follow [Infisical's Docker Compose guide](https://infisical.com/docs/self-hosting/deployment-options/docker-compose).

The secret manager has been run against a self-hosted Infisical v0.167.29 with the CRUD integration test
(`test/local/scripts/test/test-crud-controllers.py`), calls through the Foo and Bar connectors, a secret rotation after
the access token had expired (the token source logged in again before using it), and a 401 from a token that ran out
of uses (the service logged in again and retried once). Some things worth knowing when you set one up:

* A new instance can be set up without the web UI: `POST /api/v1/admin/bootstrap` with an email, password and
  organization name returns an instance admin token, which can then create the project, folders, secrets and machine
  identity through the API.
* The machine identity needs Universal Auth attached, a client secret, and a membership in the project. The `viewer`
  project role is enough to read secrets. The organization role can stay `no-access`.
* Infisical generates the client ID and client secret, so a local stack has to pass them to the API after setup (for
  example through an `env_file` written by the setup step) rather than as fixed values.
* SSM-style keys need one folder per path segment (`/bar/oauth/client-secret` is secret `client-secret` in folder
  `/bar/oauth`). Folders have to exist before a secret can be created in them.
* A short Universal Auth `accessTokenTTL` (for example 120 seconds) shows the early refresh. A low
  `accessTokenNumUsesLimit` (for example 3) shows the 401 path.
