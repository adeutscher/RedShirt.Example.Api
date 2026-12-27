# Local Testing Instructions

The local stack includes MariaDB (MySQL-compatible). The API expects tables that are
maintained by the separate [RedShirt.Example.Schema](https://github.com/adeutscher/RedShirt.Example.Schema) project.
Apply that schema against the local database before starting the API.

## Prerequisites

Set `LOCAL_SQL_PASSWORD` in your environment (for example in `~/.bashrc`). Docker
Compose uses it as the MariaDB root password, and the Schema project's
`local-update.sh` uses the same value to connect as `root`.

```bash
export LOCAL_SQL_PASSWORD="ExamplePassword@123"
```

If you added it to `~/.bashrc`, reload:

```bash
. ~/.bashrc
```

## Host ports

Every published port in `docker-compose.yaml` is bound to `127.0.0.1`, so the stack (Redis without auth, MariaDB,
Keycloak with `admin`/`admin`, WireMock admin UIs, MiniStack, and the API) is reachable only from this machine. To
reach a service from another machine, change its mapping to `"0.0.0.0:<host>:<container>"` locally and do not commit
it. Containers still reach each other by service name on the Compose network.

## Steps

1. Bring up supporting containers (everything except the `api` service):

    ```bash
    ./scripts/start-supporting-services.sh
    ```

    Equivalent to listing `ministack`, `ministack-init`, `redis`, `mariadb`, `wiremock-foo`, `wiremock-bar`, and `keycloak` explicitly.

    See **Foo WireMock stubs**, **Bar WireMock stubs**, and **Authentication and authorization (Keycloak)** below.
    Admin UIs:
    http://localhost:9100/__admin/ (Foo),
    http://localhost:9101/__admin/ (Bar),
    http://localhost:9080/ (Keycloak; admin/`admin`).

2. `ministack-init` waits for `ministack` to be healthy, then runs `scripts/make-local-aws-resources.sh`
   inside a container to create ministack resources (DynamoDB table, S3 buckets, and
   SSM parameters, including `/mysql/connection-string`, `/foo/api-key`,
   `/bar/oauth/client-id`, and `/bar/oauth/client-secret`). It exits once done. The `api`
   service waits for it to complete successfully. Check its output with:

    ```bash
    docker compose logs ministack-init
    ```

    The script is safe to re-run. To run it again (for example after changing it):

    ```bash
    docker compose up ministack-init
    ```

3. Apply the MySQL/MariaDB schema using
   [RedShirt.Example.Schema](https://github.com/adeutscher/RedShirt.Example.Schema).

    Clone the repo (if you do not already have it), then from that checkout run
    `local-update.sh`. That script targets `127.0.0.1` / database `example` as
    `root`, using the same `LOCAL_SQL_PASSWORD` environment variable as this Compose file's MariaDB service.

    ```bash
    git clone https://github.com/adeutscher/RedShirt.Example.Schema.git
    cd RedShirt.Example.Schema
    ./local-update.sh
    ```

    Re-run `./local-update.sh` whenever new schema scripts are added to an applied project. The DbUp library journals applied scripts so only pending updates run.

    If you are running this project specifically in its capacity as an example template and not as an applied project, then you will need to delete the `data/mariadb-data/` directory to apply schema changes. The schema example project was not made to incrementally track the history of its template form, so the example tables in support of this template are all maintained by one SQL file.

    See the Schema project's
    [README](https://github.com/adeutscher/RedShirt.Example.Schema/blob/develop/README.md)
    for environment variables, script layout, and non-local apply (`update.sh`).

4. Bring up the `api` container:

    ```bash
    docker compose up api
    ```

5. Visit the Swagger page at http://localhost:9000/swagger/

6. Obtain a bearer token (see **Authentication and authorization (Keycloak)**) and authorize Swagger or `curl`.

## Authentication and authorization (Keycloak)

Local Compose runs Keycloak on http://localhost:9080 with realm `example` imported from
`keycloak/realm-example.json`. The API container validates JWTs using:

| Variable                                 | Local default                                                                                         |
|------------------------------------------|-------------------------------------------------------------------------------------------------------|
| `AUTHENTICATION__DISABLE_AUTHENTICATION` | `false`                                                                                               |
| `AUTHENTICATION__AUTHORITY`              | `http://localhost:9080/realms/test` (token `iss`)                                                  |
| `AUTHENTICATION__METADATA_ADDRESS`       | `http://keycloak:8080/realms/test/.well-known/openid-configuration` (JWKS discovery inside Docker) |
| `AUTHENTICATION__AUDIENCE`               | `example-api`                                                                                         |
| `AUTHENTICATION__REQUIRE_HTTPS_METADATA` | `false`                                                                                               |

When authentication is enabled:

* Realm roles (`admin`, `developer`, `analyst`, `billing`) are mapped to permission claims.
  Endpoints authorize on those permissions, not on role names.
* A fallback policy requires `api:write` (granted to `admin` and `developer`).
* GET endpoints marked with `[ApproveReadOnly]` require `api:read` and HTTP GET
  (Foo, Bar, ExampleItem).
* Product GET requires `product:read` (`[ApproveProductReadOnly]`); Product writes require
  `product:write`. `analyst` has Product read only.
* Order GET requires `order:read` (`[ApproveOrderReadOnly]`); Order writes require
  `order:write`. `billing` has Order read-write.
* **Orders** also use resource-based authorization: callers without `api:unrestricted`
  (`admin`) may only see orders whose `CustomerId` matches the JWT `customer_id` claim.
  Failed checks return **404** (same as a missing id) so existence is not leaked.

Realm roles are emitted as multivalued JWT `role` claims via a client protocol mapper in
`keycloak/realm-example.json`. Locally, `admin` is a composite role that includes
`developer`; the API map also grants the full permission set to `admin` so authorization
does not depend on the IdP sending both role claims.

Keycloak imports `keycloak/realm-example.json` on each container start (`kc.sh import --override true`,
then `start-dev`), so seeded users and roles stay in sync with that file. That override **replaces the
entire `test` realm**: users, clients, roles, and mappers created in the Keycloak admin console (or
otherwise missing from the JSON) are removed. Put durable local identities in `realm-example.json`
instead of creating them only in the UI. Restart Keycloak after editing the realm JSON:

```bash
docker compose up -d --force-recreate keycloak
```

### Seeded clients / users / roles

| Kind                | Id / username     | Secret / password        | Notes                                                                   |
|---------------------|-------------------|--------------------------|-------------------------------------------------------------------------|
| Public client       | `example-api`     | _(none)_                 | Password grant for interactive testing                                  |
| Confidential client | `example-service` | `example-service-secret` | Client-credentials grant; realm role `admin`                            |
| User                | `test-admin`      | `test-admin-pass`        | Realm role `admin` (full access, unrestricted)                          |
| User                | `developeruser`   | `developerpass`          | `developer`; JWT `customer_id` = `11111111-1111-1111-1111-111111111111` |
| User                | `analystuser`     | `analystpass`            | `analyst` (Product GET only)                                            |
| User                | `billinguser`     | `billingpass`            | `billing`; JWT `customer_id` = `11111111-1111-1111-1111-111111111111`   |

| Realm role  | Permissions (API map)                                               | Access                                                                           |
|-------------|---------------------------------------------------------------------|----------------------------------------------------------------------------------|
| `admin`     | `api:read`, `api:write`, `api:unrestricted`, `product:*`, `order:*` | All endpoints; bypasses customer scope (Keycloak composite includes `developer`) |
| `developer` | `api:read`, `api:write`, `product:*`, `order:*`                     | All endpoints; still limited by customer scope on orders                         |
| `analyst`   | `product:read`                                                      | GET `/products` only                                                             |
| `billing`   | `order:read`, `order:write`                                         | Read-write `/orders`; still limited by customer scope                            |

### Get a bearer token

Use the stdlib Python helper (no pip packages required):

```bash
chmod +x ./scripts/get-bearer-token.py   # once
./scripts/get-bearer-token.py            # password grant as test-admin (admin, default) -> prints access_token
./scripts/get-bearer-token.py --print-header
./scripts/get-bearer-token.py --grant client_credentials
./scripts/get-bearer-token.py --developer
./scripts/get-bearer-token.py --analyst
./scripts/get-bearer-token.py --billing
./scripts/get-bearer-token.py --upload-validator
# or:
./scripts/get-bearer-token.py --username analystuser --password analystpass
```

Or call Keycloak directly:

```bash
curl -s -X POST 'http://localhost:9080/realms/test/protocol/openid-connect/token' \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  -d 'grant_type=password' \
  -d 'client_id=example-api' \
  -d 'username=test-admin' \
  -d 'password=test-admin-pass' | jq -r .access_token
```

### Call the API

Full-access admin (`admin`):

```bash
TOKEN="$(./scripts/get-bearer-token.py)"
curl -s -H "Authorization: Bearer ${TOKEN}" 'http://localhost:9000/foo/1'
curl -s -X POST -H "Authorization: Bearer ${TOKEN}" -H 'Content-Type: application/json' \
  -d '{"name":"demo"}' 'http://localhost:9000/foo'
```

Analyst (`analyst`) — Product GET succeeds; Product writes and other resources return 403:

```bash
ANALYST_TOKEN="$(./scripts/get-bearer-token.py --analyst)"
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${ANALYST_TOKEN}" \
  'http://localhost:9000/products'
curl -s -o /dev/null -w '%{http_code}\n' -X POST -H "Authorization: Bearer ${ANALYST_TOKEN}" \
  -H 'Content-Type: application/json' -d '{"sku":"X","name":"demo","price":"1.00"}' \
  'http://localhost:9000/products'
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${ANALYST_TOKEN}" \
  'http://localhost:9000/foo/1'
```

Billing (`billing`) — Order read-write succeeds (within customer scope); Product and Foo return 403:

```bash
BILLING_TOKEN="$(./scripts/get-bearer-token.py --billing)"
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${BILLING_TOKEN}" \
  'http://localhost:9000/orders'
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${BILLING_TOKEN}" \
  'http://localhost:9000/products'
```

### Orders: customer-scoped access

`developeruser` and `billinguser` have user attribute `customer_id` =
`11111111-1111-1111-1111-111111111111` (mapped into the access token). `test-admin` has
`api:unrestricted` and is not scoped. `developer` has full Order permissions but is still
scoped.

Create an order as the admin user, then fetch it as billing / developer / admin:

```bash
TOKEN="$(./scripts/get-bearer-token.py)"
ORDER_JSON="$(curl -s -X POST -H "Authorization: Bearer ${TOKEN}" -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: local-order-1' \
  -d '{"customerId":"11111111-1111-1111-1111-111111111111","status":"open","totalAmount":10.00}' \
  'http://localhost:9000/orders')"
ORDER_ID="$(echo "${ORDER_JSON}" | jq -r .id)"

BILLING_TOKEN="$(./scripts/get-bearer-token.py --billing)"
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${BILLING_TOKEN}" \
  "http://localhost:9000/orders/${ORDER_ID}"   # 200

OTHER_JSON="$(curl -s -X POST -H "Authorization: Bearer ${TOKEN}" -H 'Content-Type: application/json' \
  -H 'Idempotency-Key: local-order-2' \
  -d '{"customerId":"22222222-2222-2222-2222-222222222222","status":"open","totalAmount":10.00}' \
  'http://localhost:9000/orders')"
OTHER_ID="$(echo "${OTHER_JSON}" | jq -r .id)"
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${BILLING_TOKEN}" \
  "http://localhost:9000/orders/${OTHER_ID}"   # 404

DEV_TOKEN="$(./scripts/get-bearer-token.py --developer)"
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${DEV_TOKEN}" \
  "http://localhost:9000/orders/${OTHER_ID}"   # 404 (developer is still scoped)
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer ${TOKEN}" \
  "http://localhost:9000/orders/${OTHER_ID}"   # 200 (admin is unrestricted)
```

Search as `billinguser` or `developeruser` is forced to that customer id (other `customerId` query values do not leak rows).

In Swagger UI, use **Authorize**, choose **Bearer**, and paste the access token only (no `Bearer ` prefix).

To run the API without JWT checks locally, set `AUTHENTICATION__DISABLE_AUTHENTICATION=true`. This only works with `ASPNETCORE_ENVIRONMENT=Development` (the compose default): in any other environment the API refuses to start, and when it does start it logs a warning. OpenAPI generation does not use this switch. The API project's post-build `Exec` runs NSwag with authentication enabled and a placeholder authority, which is never contacted.

## Upstream error details

When a connector (Foo, Bar) or the MQTT broker fails, the API answers 502 with a generic detail and logs the real
exception. To see the exception message in the response while debugging locally, set
`EXCEPTION_HANDLING__EXPOSE_UPSTREAM_EXCEPTION_MESSAGES=true` before starting the API. It only takes effect with
`ASPNETCORE_ENVIRONMENT=Development` (the compose default). In any other environment it is ignored, and the API logs a
warning at startup either way.

## Uploads

Mock Python scripts under `scripts/upload/` are used to test the upload system locally.
See [docs/patterns/uploads.md](../../docs/patterns/uploads.md) for descriptions on design decisions.

For the purposes of this template, a valid uploaded document is a text file containing the plaintext word 'potato'.

### Upload a file

Requires `upload:write` (admin or developer token by default). Both scripts start the upload, `PUT` each part straight
to MiniStack through its presigned URL (asking for a fresh URL when a part fails), and then complete it.

Get a token:

```bash
export API_JWT_TOKEN="$(./scripts/get-bearer-token.py)"
```

Create some test files:

```bash
echo "one potato" > /tmp/good.txt
echo "one tomato" > /tmp/bad.txt
```

The Python upload script only needs Python 3, and runs using standard library features:

```bash
./scripts/upload/upload-file.py /tmp/good.txt
```

The Bash version needs `curl`, `jq`, `sha256sum`, and GNU `dd`:

```bash
./scripts/upload/upload-file.sh /tmp/bad.txt
```

Pass `--no-complete` to either script to send the parts but leave the upload `Uploading`, for trying
POST `/uploads/{id}/completions` (or POST `/uploads/{id}/upload-links`) by hand.

Files above `UPLOADS__MULTIPART_THRESHOLD_BYTES` (100 MB by default) go in parts. To try a multipart upload with a small
file, start the API with a lower threshold and the smallest part size storage allows:

```bash
UPLOADS__MULTIPART_THRESHOLD_BYTES=5242880 UPLOADS__MULTIPART_PART_SIZE_BYTES=5242880 docker compose up -d api
```

To create and upload the large file:

```bash
head -c 12000000 /dev/urandom > /tmp/large.bin && echo potato >> /tmp/large.bin
./scripts/upload/upload-file.sh /tmp/large.bin
```

Presigned URLs are signed for `AWS_S3_PUBLIC_URL` (`http://localhost:4566` in the Compose file), so they work from the
host while the API runs inside the Compose network.

The Compose file points every AWS client, S3 included, at MiniStack through `AWS_SERVICE_URL`. To try another S3 store
(for example SeaweedFS) for S3 alone, set `AWS_S3_SERVICE_URL` on the API to that store's address. It takes
precedence over `AWS_SERVICE_URL` for S3 only.

Uploads that are never completed stay `Uploading` unless cleanup is on. To try it, start the API with cleanup enabled
and the shortest expiry, then leave an upload uncompleted:

```bash
UPLOADS__CLEANUP_ENABLED=true UPLOADS__ABANDONED_UPLOAD_EXPIRY_HOURS=1 docker compose up -d api
./scripts/upload/upload-file.sh --no-complete path/to/document.txt
```

The cleanup runs at startup and then hourly, so the upload becomes `Expired` on the first run more than an hour after
it started. Restarting the API runs it again.

MiniStack keeps its state, including uploaded files, in `data/ministack-data` beside the MariaDB data. Delete that
folder for a fresh start.

### List in-flight uploads

Lists uploads in `Uploading`, `NotValidated`, or `Verified` state:

```bash
./scripts/upload/list-upload-jobs.py
```

To list all uploads regardless of state, use the `-a` switch:

```bash
./scripts/upload/list-upload-jobs.py -a
```

### Run mock workers

Run against a specific upload id from that list:

```bash
./scripts/upload/upload-validate-worker.py <upload-id>
./scripts/upload/upload-move-worker.py <upload-id>
./scripts/upload/upload-cleanup-rejected-files-worker.py <upload-id>
```

Notes:

* To confirm, in a real implementation these would be ideally be handled by messaging workers.
* For the purposes of this template, a valid uploaded document is a text file containing the plaintext word 'potato'.

### Tokens and permissions

Scripts read `API_JWT_TOKEN` (set explicitly or via `scripts/get-bearer-token.py`). By default
they use an admin token.

For least-privilege worker paths, use the upload-validator token:

```bash
export API_JWT_TOKEN="$(./scripts/get-bearer-token.py --upload-validator)"
```

The **`upload-validator`** realm role can POST `/uploads/{id}/verdicts` and
`/uploads/{id}/move-reports`. Poll/search, download-link, delete, and end-user upload
POST require broader permissions (`upload:read`, `upload:write`) and owner scoping.

## Foo WireMock stubs

`wiremock-foo` mocks the external Foo HTTP API used by
`RedShirt.Example.Api.Connectors.Foo.Implementation` (`FooApiClient`). Mapping files live
under `wiremock/foo/mappings/`. Successful calls require header
`x-api-key: local-foo-api-key` (set in SSM path `/foo/api-key` from
`scripts/make-local-aws-resources.sh`). The API container reaches WireMock at
`http://wiremock-foo:8080`; from the host use `http://localhost:9100`.

| Method | Path                       | Auth                | Result                                                                      |
|--------|----------------------------|---------------------|-----------------------------------------------------------------------------|
| POST   | `/api/foo`                 | valid `x-api-key`   | 200 with `{ "Id": <random int>, "Name": <request Name> }` (PascalCase JSON) |
| GET    | `/api/foo/{id}`            | valid `x-api-key`   | 200 with `{ "Id": {id}, "Name": "Foo-{id}" }`                               |
| GET    | `/api/foo/404`             | valid `x-api-key`   | 404 (exercises not-found handling)                                          |
| any    | `/api/foo` or `/api/foo/…` | missing/invalid key | 401                                                                         |

### Testing Unauthorized Behaviour

To conveniently set an invalid API key value in SSM, you can use the `foo-set-ssm-api-key.sh` script:

```bash
./scripts/connectors/foo-set-ssm-api-key.sh 'bogus-key-value-here'
```

Silly reminder: The API caches a successful key for its entire lifetime or until such a time as it becomes an unsuccessful key. This means that if the API instance is told to make a request to the Foo service and *then* a bad value is stored in SSM the API will have no reason to pull that bad key. This paragraph was made because of a local testing mix-up when the Foo example was first being developed (the hazards of developing code in one sitting and then local testing in the next). In order to force the pull of a bad key, you would need to use the below rotation script to update the key in WireMock and then manually.

### Testing Key Rotations

To conveniently set a new API key value in SSM *and* update WireMock's mappings (in-memory), use the `foo-rotate-api-key.sh` script.

```bash
./scripts/connectors/foo-rotate-api-key.sh
```

Confirming that this script will only update the in-memory versions that WireMock has loaded from disk. It will not adjust the mapping files mapped from the `wiremock/foo/` directory.

## Bar WireMock stubs

`wiremock-bar` mocks the Bar OAuth token endpoint and Bar HTTP API used by
`RedShirt.Example.Api.Connectors.Bar.Implementation` (`BarApiClient` +
`OAuthTokenSource`). Mapping files live under `wiremock/bar/mappings/`.

Default credentials (from `scripts/make-local-aws-resources.sh`):

* SSM `/bar/oauth/client-id` → `local-bar-client-id`
* SSM `/bar/oauth/client-secret` → `local-bar-client-secret`
* Access token returned by the token stub → `local-bar-access-token`

Compose points the API at `http://wiremock-bar:8080` for both `BaseUrl` and
`TokenUrl` (`…/oauth/token`), with scope form field `audience=https://bar.local/api`.
From the host use `http://localhost:9101`.

| Method | Path                       | Auth / body                                                             | Result                                                    |
|--------|----------------------------|-------------------------------------------------------------------------|-----------------------------------------------------------|
| POST   | `/oauth/token`             | form: `grant_type=client_credentials`, valid client id/secret, audience | 200 with `access_token` + `expires_in`                    |
| POST   | `/oauth/token`             | anything else                                                           | 401 `invalid_client`                                      |
| POST   | `/api/bar`                 | `Authorization: Bearer local-bar-access-token`                          | 200 with `{ "Id": <random int>, "Name": <request Name> }` |
| GET    | `/api/bar/{id}`            | valid Bearer                                                            | 200 with `{ "Id": {id}, "Name": "Bar-{id}" }`             |
| GET    | `/api/bar/404`             | valid Bearer                                                            | 404 (exercises not-found handling)                        |
| any    | `/api/bar` or `/api/bar/…` | missing/invalid Bearer                                                  | 401                                                       |
### Testing Unauthorized Behaviour

To put an invalid client secret in SSM (token endpoint will 401 once credentials are refreshed):

```bash
./scripts/connectors/bar-set-ssm-oauth-secret.sh 'bogus-secret-value-here'
```

Same caching caveat as Foo: a successfully obtained bearer token stays cached until it fails or expires. Setting a bad secret in SSM alone does not invalidate an already-cached token. To force WireMock to reject the current token (and exercise refresh), use the rotation script below so the API's cached token no longer matches WireMock's Authorization matcher—or restart the API after changing secrets.

Local Compose defaults `COMMON__SECRETS__CACHE__FORCE_COOLDOWN_SECONDS` and
`CONNECTORS__BAR__TOKEN_REFRESH_COOLDOWN_SECONDS` to `1` so credential rotation can
recover on the next request. The rotate script waits briefly for those windows to
elapse before returning.

### Testing Credential / Token Rotations

To update the client secret in SSM *and* WireMock's in-memory stubs (token bodyPatterns, returned `access_token`, and API `Authorization` matchers):

```bash
./scripts/connectors/bar-rotate-oauth-credentials.sh
# or:
./scripts/connectors/bar-rotate-oauth-credentials.sh 'my-new-secret' 'my-new-access-token'
```

This only updates in-memory WireMock stubs. Restarting `wiremock-bar` restores the mapping files under `wiremock/bar/`. After the script finishes, call `GET /bar/{id}` or `POST /bar` again — the connector should 401 once with the old bearer, refresh client credentials + token, then succeed with the rotated bearer.

## Messages (Server-Sent Events)

The API publishes example message events to MiniStack's embedded IoT MQTT broker and streams them to clients over Server-Sent Events at `GET /messages/event-stream`. Each authenticated user receives events on the MQTT topic `example-message/user/{userId}` derived from the JWT subject.

Local Compose resolves the MQTT broker address from IoT `DescribeEndpoint` (the same hostname AWS SDK clients use). MiniStack routes WebSocket upgrades by that IoT endpoint hostname, not by the bare gateway host `ministack:4566`; connecting without it returns HTTP `403` instead of `101 Switching Protocols`. The API connects to `ministack:4566` and sends the DescribeEndpoint value as the HTTP `Host` header. Username and password secret paths are intentionally `null` so the MQTT client connects without credentials.

| Variable                                                 | Local default                            |
| -------------------------------------------------------- | ---------------------------------------- |
| `CLIENT_EVENTS__MQTT__RESOLVE_BROKER_ADDRESS_EXTERNALLY` | `true`                                   |
| `CLIENT_EVENTS__MQTT__AWS__BROKER_CONNECT_HOST`          | unset (connect to DescribeEndpoint host) |
| `CLIENT_EVENTS__MQTT__BROKER_URL`                        | unset (use DescribeEndpoint)             |
| `CLIENT_EVENTS__MQTT__CLIENT_ID_PREFIX`                  | `RedShirt.Example.Api`                   |
| `CLIENT_EVENTS__MQTT__USERNAME_SECRET_PATH`              | `null`                                   |
| `CLIENT_EVENTS__MQTT__PASSWORD_SECRET_PATH`              | `null`                                   |
| `CLIENT_EVENTS__MQTT__MAX_PAYLOAD_BYTES`                 | `131072`                                 |
| `CLIENT_EVENTS__MQTT__MAX_QUEUED_EVENTS_PER_STREAM`      | `256`                                    |
| `CLIENT_EVENTS__MQTT__RETRY_COUNT`                       | `3`                                      |
| `SERVER_SENT_EVENTS__MAX_CONNECTIONS_PER_USER`           | `3`                                      |

MiniStack advertises IoT endpoint hostnames under `MINISTACK_HOST` (set to `ministack` in compose). Docker maps that hostname to the MiniStack container via a network alias in `docker-compose.yaml`; if you reset MiniStack state, run `aws iot describe-endpoint` and update the alias to match. MiniStack also exposes native MQTT over TLS on port `8883` when needed; the compose file maps that port for host-side tooling.

### Scripts

Mock Python scripts under `scripts/messages/` exercise the event flow locally. Run them from the `test/local` directory:

```bash
chmod +x ./scripts/messages/*.py   # once
export API_JWT_TOKEN="$(./scripts/get-bearer-token.py)"
```

In one terminal, listen for events:

```bash
./scripts/messages/listen-messages.py
```

In another terminal, publish a message (connected clients for the same user should receive it immediately):

```bash
./scripts/messages/send-message.py "Hello over SSE"
```

Notes:

* Both endpoints require a bearer token with `api:write` for `POST /messages` and `api:read` for `GET /messages/event-stream`.
* Events are scoped to the authenticated user's id (`sub` / name identifier claim).
* If MQTT connectivity fails, the API returns **502 Bad Gateway** with a problem-details body.

## Pivoting to Azure Key Vault

The local stack uses SSM (through MiniStack) as its secret manager. If the template is pivoted to Azure Key Vault, local
testing needs a Key Vault emulator, and the API's local testing mode only trusts that emulator's own certificate (see
`docs/patterns/secret-manager.md`). The API fails at startup until the certificate is in place. Steps to be aware of:

1. Swap the secret manager in `src/RedShirt.Example.Api/Extensions/ServiceCollectionExtensions.cs`: use
   `.AddSecretManagerAzureKeyVault(configuration)` instead of `.AddSecretManagerSsm(configuration)`.

2. Generate the emulator certificate:

    ```bash
    ./scripts/azure/generate-azure-key-vault-cert.sh
    ```

    This writes the emulator's key material to `config/azure-key-vault/` and copies only the public certificate to
    `config/azure-key-vault-ca/`. Both are git-ignored. The certificate covers
    `azure-key-vault-emulator.vault.azure.net`, `localhost` and `127.0.0.1`, and expires after 365 days, so re-run the
    script when it expires or when the emulator's host name changes.

3. Add an emulator service to `docker-compose.yaml`, reachable as `azure-key-vault-emulator.vault.azure.net` so the
   host name matches the certificate. The JobWorker template uses this one:

    ```yaml
    azure-key-vault-emulator:
      image: jamesgoulddev/azure-keyvault-emulator:latest
      container_name: azure-key-vault-emulator.vault.azure.net
      ports:
        - "127.0.0.1:4997:4997"
      volumes:
        - ./config/azure-key-vault:/https:ro
      environment:
        - ASPNETCORE_URLS=https://+:4997
        - ASPNETCORE_Kestrel__Certificates__Default__Path=/https/emulator.local.pfx
        - ASPNETCORE_Kestrel__Certificates__Default__Password=YourSecurePassword
        - AZURE_TENANT_ID=00000000-0000-0000-0000-000000000000
    ```

4. Give the `api` service the public certificate only (never `config/azure-key-vault/`), and point it at the emulator:

    ```yaml
    volumes:
      - ./config/azure-key-vault-ca:/run/azure-key-vault-ca:ro
    environment:
      COMMON__SECRETS__AZURE_KEY_VAULT__KEY_VAULT_URL: https://azure-key-vault-emulator.vault.azure.net:4997
      COMMON__SECRETS__AZURE_KEY_VAULT__LOCAL_TESTING_CA_CERTIFICATE_PATH: /run/azure-key-vault-ca/emulator.local.crt
    ```

5. Load the secrets into the emulator, and point every secret path setting at a Key Vault name. SSM paths such as
   `/mysql/connection-string` are not valid Key Vault secret names (only letters, digits and dashes are allowed).

## CRUD integration test

`scripts/test/test-crud-controllers.py` exercises the basic RESTful CRUD controllers of the running `api`
container. It reads every `swagger.json` under the repository's `swagger/` directory and decides what each
controller is from its HTTP verbs and model shapes, not from path text or model names. Records it creates are
deleted afterwards unless `--keep` is given (with `--keep`, one extra record per DELETE endpoint is still
deleted to confirm DELETE works).

It needs PyYAML, a running supporting stack, and the `api` service:

```bash
./scripts/start-supporting-services.sh
docker compose up -d --build api
./scripts/test/test-crud-controllers.py
```

Useful options:

* `--classify-only`: print each controller's detected shape without calling the API.
* `--only <Controller>`: limit the run to one controller (repeatable).
* `--keep`: keep created records.
* `-v`: print every request and response.
* `--no-color`: disable coloured output. Colour is also off when `NO_COLOR` is set to any non-empty value or
  when output is not a terminal.
* `--config-dir`, `--config`, `--compose-file`, `--swagger-dir`: point one copy of the script at another
  repository. Environment variables `CRUD_TEST_CONFIG_DIR`, `CRUD_TEST_CONFIG`, `CRUD_TEST_COMPOSE_FILE`, and
  `CRUD_TEST_SWAGGER_DIR` do the same.

`crud-test.yaml` in this directory configures ignored controllers, parent links that cannot be detected from
field names, sample values for fields with content rules the OpenAPI document cannot express, and Keycloak
overrides. The script signs in as `test-admin` and reads the realm, client, and password from the realm import
file mounted into the `keycloak` service.

Exit codes: `0` passed (or no basic CRUD controllers found, with a warning), `1` a controller test failed,
`2` setup problem or no controllers to consider, `3` the API or Keycloak port is not open.
