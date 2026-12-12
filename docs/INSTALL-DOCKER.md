# Running AdoPulse with Docker

This guide runs AdoPulse with Docker Compose on any machine with Docker: Linux, or Docker Desktop on Windows or macOS (F-075). There are two ways in:

- **The demo** runs AdoPulse against a simulated Azure DevOps Server, so you can try every page without a real server and without preparing anything.
- **A real install** runs AdoPulse against your Azure DevOps Server or Services, with your own key-protection certificate and, for other machines to reach it, HTTPS.

AdoPulse runs in the container as a non-root user on Microsoft's chiseled .NET runtime (no shell, no package manager), with a read-only filesystem, all Linux capabilities dropped, and no privilege escalation. It writes only to its `/data` volume (the database and the keys that encrypt saved tokens) and `/tmp`. Users sign in with local accounts: Windows sign-in is for IIS (docs/INSTALL-IIS.md).

You need Docker Engine 24 or later with the Compose plugin, or a current Docker Desktop, and `git` or a browser to get the compose files from the repository.

## The images

| Image | What it is |
|---|---|
| `ghcr.io/jawedcia/adopulse` | AdoPulse: the app, its API, and the collector |
| `ghcr.io/jawedcia/adopulse-demo-mock` | The demo's simulated Azure DevOps Server. Only the demo uses it |

Both are built for amd64 and arm64 (Apple silicon and ARM servers run them natively), and published with each release from the first one after v0.4.0, tagged with the version (`:0.5.0`), and `:latest` for a release without a suffix such as `-rc.1`. Pin a version in `.env` (copy `.env.example`), for example `ADOPULSE_IMAGE=ghcr.io/jawedcia/adopulse:0.5.0`, so an upgrade happens only when you choose.

The Package workflow builds them behind the full quality gate, runs the container smoke tests on both architectures (arm64 on GitHub's arm64 runner), and pushes them only for a release. To build them yourself from a clone, use the dev container (the host needs only Docker and git):

```bash
docker compose -f compose.dev.yaml run --rm dev ./deploy/container/build.sh
docker build -f deploy/container/Dockerfile -t adopulse:local artifacts/container/adopulse
docker build -f deploy/container/mock.Dockerfile -t adopulse-demo-mock:local artifacts/container/mock
```

Then set `ADOPULSE_IMAGE=adopulse:local` and `ADOPULSE_DEMO_MOCK_IMAGE=adopulse-demo-mock:local` in `.env`.

### Without internet

Each release also has `AdoPulse-<version>-docker-amd64.tar.gz` and `-arm64.tar.gz`, the AdoPulse image saved with `docker save`, each with a `.sha256`. Check the archive, then load it on the machine without internet:

```bash
sha256sum -c AdoPulse-0.5.0-docker-amd64.tar.gz.sha256
docker load -i AdoPulse-0.5.0-docker-amd64.tar.gz
```

It loads as `ghcr.io/jawedcia/adopulse:<version>`, so set `ADOPULSE_IMAGE` to that name and install as below. The demo's simulated server is not in the archive: the demo is for trying AdoPulse, not for a network without internet.

## Try the demo

From a clone of the repository, or a folder holding `compose.demo.yaml` (`curl -fsSLO https://raw.githubusercontent.com/JawedCIA/adopulse/main/compose.demo.yaml`):

```bash
docker compose -f compose.demo.yaml up -d
docker compose -f compose.demo.yaml logs demo-admin
```

The second command prints the demo Admin's password, once. Open **http://localhost:8080** on the same machine, sign in as `demo-admin` with that password, and choose a new one when asked. Every page says the data is simulated.

- What starts: `demo-init` makes a throwaway demo CA, the simulated server's HTTPS certificate, its access token, and a key-protection certificate, in the demo's own volume; the simulated server serves HTTPS with them; `migrate` prepares the database; `demo-admin` creates the Admin; AdoPulse starts with a connection named "Demo server" already set up. It trusts the demo CA for that connection only, so certificate checks stay on.
- The connection runs its capability check once by itself after the first start (as **Test connection** in Settings does), so every page fills in within a few minutes.
- Use `http://localhost:8080`, not `http://127.0.0.1:8080`: the sign-in cookie is sent only over HTTPS, and browsers make an exception for `localhost` only.
- If port 8080 is taken on your machine (the page then shows "Not Found" or another program), set another one: `ADOPULSE_HTTP_PORT=18080 docker compose -f compose.demo.yaml up -d`.
- Remove the demo and everything it made: `docker compose -f compose.demo.yaml down --volumes`.

## Install

### 1. Get the files

Put `compose.yaml`, `compose.https.yaml`, and `.env.example` from the repository in a folder of their own, for example `/opt/adopulse`, and copy `.env.example` to `.env`. Never put a secret in `.env`: secrets are files in `./secrets`, handed to the container as Docker secrets.

### 2. Make the key-protection certificate

AdoPulse encrypts saved tokens with keys that it keeps in `/data/keys`, and on Linux it encrypts those keys with a certificate. It does not start without one. Make it once, with OpenSSL, in the folder holding `compose.yaml`:

```bash
mkdir -p secrets
openssl rand -base64 32 | tr -d '\n' > secrets/key-protection-password.txt
openssl req -x509 -newkey rsa:3072 -nodes -days 3650 -subj "/CN=AdoPulse key protection" \
  -keyout secrets/key-protection.key -out secrets/key-protection.crt
openssl pkcs12 -export -inkey secrets/key-protection.key -in secrets/key-protection.crt \
  -out secrets/key-protection.pfx -passout file:secrets/key-protection-password.txt
rm secrets/key-protection.key secrets/key-protection.crt
```

On Linux, let the container's user (uid 1654) read the two files and nobody else: `sudo chown 1654 secrets/key-protection.pfx secrets/key-protection-password.txt && sudo chmod 400 secrets/key-protection.pfx secrets/key-protection-password.txt`. Docker Desktop on Windows and macOS needs no change.

**Back up the certificate and its password with the data.** Without them, saved tokens cannot be read and must be entered again.

### 3. Start AdoPulse and create the first Admin

```bash
docker compose up -d
docker compose run --rm adopulse create-admin --username <name>
```

`up` runs `migrate` first and starts AdoPulse only after it succeeds. `create-admin` asks for the password twice, hidden. Then open **http://localhost:8080** on that machine, sign in, and add your Azure DevOps connection in Settings.

Plain HTTP is published on `127.0.0.1` only, so only that machine can reach it. For other machines, add HTTPS.

### 4. Add HTTPS

Put the certificate for the name people use to reach AdoPulse in `./secrets/tls.pem` (the certificate, then any intermediate certificates) and its private key, unencrypted, in `./secrets/tls.key`. On Linux, give them to uid 1654 as above. Then:

```bash
docker compose -f compose.yaml -f compose.https.yaml up -d
```

AdoPulse serves HTTPS on port 443 of every address (`ADOPULSE_HTTPS_BIND` and `ADOPULSE_HTTPS_PORT` in `.env` change that), and plain HTTP stays on `127.0.0.1`. For a trial on your own network, a self-signed certificate works, though browsers warn about it:

```bash
openssl req -x509 -newkey rsa:3072 -nodes -days 365 -subj "/CN=adopulse.example.internal" \
  -addext "subjectAltName=DNS:adopulse.example.internal" -keyout secrets/tls.key -out secrets/tls.pem
```

### Connections to Azure DevOps

Connections use HTTPS, and certificates are always checked. A server whose certificate comes from an internal CA needs that CA as a PEM bundle the container can read: mount a folder for it with a `compose.override.yaml` beside `compose.yaml`, which Compose reads automatically,

```yaml
services:
  adopulse:
    volumes:
      - ./certs:/certs:ro
```

and set the connection's trusted CA bundle path to `/certs/<file>.pem` in Settings. Windows credentials (NTLM, Kerberos) are not available in the container; use a personal access token.

## Upgrade

1. Back up first: `docker compose stop adopulse`, then `docker compose cp adopulse:/data ./backup-<date>`, and keep `./secrets` with it.
2. Set the new version in `.env` (`ADOPULSE_IMAGE=...:<version>`), then `docker compose pull` and `docker compose up -d`. `migrate` brings the database up to date before AdoPulse starts; `docker compose logs migrate` shows its progress on a large database.

## Troubleshooting

| What you see | What to do |
|---|---|
| `DataProtection:CertificatePath points to a file that does not exist (/run/certs/key-protection.pfx)` | `./secrets/key-protection.pfx` is missing: make it (step 2) |
| `DataProtection:CertificatePassword is missing or wrong` | `./secrets/key-protection-password.txt` is missing or does not open the certificate |
| `Secrets:Directory names a folder that does not exist` | Remove `Secrets__Directory` from your overrides, or mount the folder it names |
| Sign-in seems to work but the page asks again | You reached AdoPulse over plain HTTP from another machine or through `127.0.0.1`: use `http://localhost` on the same machine, or HTTPS |
| The page shows "Not Found" or another program | Port 8080 is taken: set `ADOPULSE_HTTP_PORT` in `.env` |
| AdoPulse restarts again and again | `docker compose logs adopulse` names the setting that stops it |

`docker compose ps` shows whether AdoPulse is healthy: its health check asks the app's own readiness probe.
