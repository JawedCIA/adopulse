# Installing AdoPulse on IIS

This guide installs AdoPulse as an IIS website on Windows Server 2022 (2019 and 2016 work the same way), with users signing in with their Windows accounts over https. It assumes the server has **no internet access**: everything it needs is carried in.

The package is `AdoPulse-<version>-iis-win-x64.zip` (`AdoPulse-iis-win-x64.zip` when you build it yourself; the commands below use the short name, so rename it or adjust them). It is self-contained: the .NET runtime is inside, so the server needs no .NET install, only the IIS module that hosts it.

## 1. What to carry in

| Item | Where it comes from |
|---|---|
| `AdoPulse-<version>-iis-win-x64.zip` and its `.sha256` | Downloaded from GitHub (below), or built yourself with `deploy/iis/package.sh` (see the repository README) |
| ASP.NET Core 10.0 Windows Hosting Bundle | Microsoft's .NET download page, "ASP.NET Core Runtime 10.0", "Hosting Bundle" (an `.exe`) |
| A TLS certificate for the site's name | Your internal certificate authority, as a `.pfx` |

Check the hash of each file against its source before you carry it in.

### Downloading the package

The repository's **Package** workflow builds the package on GitHub (F-082). It runs only when started by hand, and only after the full quality gate passes in the dev container.

- **From a release:** on the repository's Releases page, download the zip and its `.sha256` file. Releases are published by the owner; a draft is not visible to others.
- **From a workflow run:** Actions > Package > a successful run > Artifacts, download `AdoPulse-<version>`. GitHub delivers it as a zip that holds the package zip and its `.sha256`; unpack that outer zip first. Run files are kept for 30 days.
- **To build one:** Actions > Package > Run workflow, pick the branch or tag in "Use workflow from", and tick "release" only for a tag to also attach the files to a draft release. A tag must be a version, `v1.2.3` or `v1.2.3-rc.1`; a branch build is versioned `0.0.0-<short commit>`.

Check the zip against its `.sha256` file before you carry it in. In PowerShell, in the folder holding both:

```powershell
$zip = Get-ChildItem .\AdoPulse-*-iis-win-x64.zip | Select-Object -First 1
$expected = (Get-Content "$($zip.FullName).sha256").Split(' ')[0]
$actual = (Get-FileHash $zip.FullName -Algorithm SHA256).Hash
if ($actual -eq $expected) { 'OK: the hash matches' } else { throw "Hash mismatch: $actual" }
```

`-eq` compares without regard to case, so the lowercase hash in the file matches the uppercase one from `Get-FileHash`.

## 2. Prepare the server

Run in an elevated PowerShell:

```powershell
# IIS with the features AdoPulse needs: WebSockets (live updates) and Windows Authentication (sign-in).
Install-WindowsFeature Web-Server, Web-WebSockets, Web-Windows-Auth, Web-Mgmt-Console

# The hosting module. AdoPulse brings its own runtime, so the shared runtime can be left out.
.\dotnet-hosting-10.0.x-win.exe /quiet OPT_NO_RUNTIME=1 OPT_NO_SHAREDFX=1
net stop was /y
net start w3svc
```

Install the Hosting Bundle **after** IIS. If IIS was added later, run the bundle again with `/repair`.

**WebDAV:** if the WebDAV Publishing feature is installed, AdoPulse's `web.config` removes it for this site; WebDAV answers PUT and DELETE itself and would break saving settings.

## 3. Unpack the site

```powershell
$site = 'C:\inetpub\AdoPulse'
Expand-Archive .\AdoPulse-iis-win-x64.zip -DestinationPath $site
```

The folder holds `AdoPulse.Api.exe`, `web.config`, `appsettings.json`, `appsettings.Production.json`, the web app in `wwwroot`, and two empty folders: `data` (the database and the encryption keys) and `logs`.

## 4. The app pool

```powershell
Import-Module WebAdministration
New-WebAppPool -Name 'AdoPulse'
$pool = 'IIS:\AppPools\AdoPulse'
Set-ItemProperty $pool -Name managedRuntimeVersion -Value ''            # No Managed Code
Set-ItemProperty $pool -Name startMode -Value 'AlwaysRunning'            # the collector runs in the site
Set-ItemProperty $pool -Name processModel.idleTimeout -Value '00:00:00'  # never stop when idle
Set-ItemProperty $pool -Name processModel.loadUserProfile -Value $true   # DPAPI needs the profile (section 7)
Set-ItemProperty $pool -Name recycling.periodicRestart.time -Value '00:00:00'
```

Why these settings: the collector runs inside the website, so an idle or stopped app pool would stop collection. **Load User Profile must be on**: the keys that encrypt saved tokens are protected with DPAPI under the app pool's identity, which needs its profile. If it is off, AdoPulse stops at startup with a message saying so.

The app pool runs as `IIS AppPool\AdoPulse` (a virtual account). To read Azure DevOps with the app's own Windows identity (`Integrated` connections), use a domain account or a gMSA instead and register its SPN; with a PAT or a Windows username and password, the virtual account is enough.

## 5. Folder permissions

The app pool identity reads the site and writes only `data` and `logs`:

```powershell
icacls $site /grant 'IIS AppPool\AdoPulse:(OI)(CI)RX'
icacls "$site\data" /grant 'IIS AppPool\AdoPulse:(OI)(CI)M'
icacls "$site\logs" /grant 'IIS AppPool\AdoPulse:(OI)(CI)M'
# The keys and the database are secrets at rest: keep everyone else out of data.
icacls "$site\data" /inheritance:r /grant:r 'IIS AppPool\AdoPulse:(OI)(CI)M' 'BUILTIN\Administrators:(OI)(CI)F' 'NT AUTHORITY\SYSTEM:(OI)(CI)F'
```

## 6. The website, https, and sign-in

```powershell
# The certificate for the site's name (for example adopulse.contoso.local).
$cert = Import-PfxCertificate -FilePath .\adopulse.pfx -CertStoreLocation Cert:\LocalMachine\My -Password (Read-Host -AsSecureString 'PFX password')

New-Website -Name 'AdoPulse' -PhysicalPath $site -ApplicationPool 'AdoPulse' -Port 443 -Ssl -HostHeader 'adopulse.contoso.local'
(Get-WebBinding -Name 'AdoPulse' -Protocol https).AddSslCertificate($cert.Thumbprint, 'My')
Set-ItemProperty 'IIS:\Sites\AdoPulse' -Name applicationDefaults.preloadEnabled -Value $true

# Windows sign-in on, anonymous off.
Set-WebConfigurationProperty -PSPath 'IIS:\' -Location 'AdoPulse' -Filter 'system.webServer/security/authentication/windowsAuthentication' -Name enabled -Value $true
Set-WebConfigurationProperty -PSPath 'IIS:\' -Location 'AdoPulse' -Filter 'system.webServer/security/authentication/anonymousAuthentication' -Name enabled -Value $false
```

Serve AdoPulse over https only: do not add an http binding. AdoPulse sends HSTS over https.

**Kerberos rather than NTLM:** browsers use Kerberos when the site's name has an SPN for the app pool's account (`setspn -S HTTP/adopulse.contoso.local <account>`) and the site is in the browser's Local intranet zone; otherwise they fall back to NTLM. Prefer Kerberos.

The health probes (`/health/live`, `/health/ready`) sit behind Windows sign-in too with this setup; a load balancer that cannot sign in can probe the server's IIS instead.

## 7. Settings

Edit `appsettings.Production.json` in the site folder:

```json
{
  "Auth": {
    "Mode": "Negotiate",
    "Roles": {
      "Viewer": [ "CONTOSO\\AdoPulse-Viewers" ],
      "Operator": [ "CONTOSO\\AdoPulse-Operators" ],
      "Admin": [ "CONTOSO\\AdoPulse-Admins" ]
    }
  },
  "ConnectionStrings": { "AdoPulse": "Data Source=data/adopulse.db" },
  "DataProtection": { "KeysPath": "data/keys" }
}
```

- **Roles** map Windows groups (as `DOMAIN\Group`, or SIDs) to AdoPulse's roles: Viewer sees the dashboards, Operator also acknowledges alerts, Admin also manages connections and settings. Someone in no mapped group gets no access. Escape the backslash in JSON (`\\`).
- **Never put a token or password in this file.** Azure DevOps tokens are entered in the app and saved encrypted.
- **Keys and DPAPI:** without `DataProtection:CertificatePath`, the encryption keys in `data\keys` are protected with DPAPI under the app pool's identity. Only that identity can read them. **If the identity changes** (a new app pool name, another account, a rebuilt server), the keys cannot be read: AdoPulse starts, but saved tokens cannot be decrypted, and each connection's token must be entered again. To move keys between identities or servers, protect them with a certificate instead (`DataProtection:CertificatePath` pointing to a `.pfx` readable only by the app pool, with its password in the `DataProtection__CertificatePassword` environment variable on the app pool, never in this file).

## 8. Create the database

Run from the site folder, so the database lands in `data`:

```powershell
cd $site
$env:ASPNETCORE_ENVIRONMENT = 'Production'
.\AdoPulse.Api.exe migrate
icacls "$site\data" /grant 'IIS AppPool\AdoPulse:(OI)(CI)M' /T   # the new file belongs to the app pool too
```

`migrate` lists the migrations it will apply, then each one as it runs and how long it took, and exits. A long one prints a line every 30 seconds ("Still applying …"); do not stop it. AdoPulse refuses to start while migrations are pending, saying so in the log.

## 9. Start and check

```powershell
Start-WebAppPool 'AdoPulse'
Start-Website 'AdoPulse'
```

Browse to `https://adopulse.contoso.local`. You sign in with your Windows account; the header shows your name.

1. **Settings → Add connection** (Admins): the Azure DevOps Server URL without a collection (for example `https://tfs.contoso.local` or `https://tfs.contoso.local/tfs`), the collections separated by commas (`DefaultCollection, Projects2019, Archive`), API version 7.0, and a PAT or a Windows account. The PAT needs read access to the areas AdoPulse shows: Agent Pools, Analytics, Build, Code, Environment, Project and Team, Release, Test Management, and Work Items. The exact minimum set is still to be confirmed on a real server; a page whose data is not permitted says so, and adding that area's read scope fixes it.
2. If the server's certificate comes from an internal CA, give the connection that CA's bundle; TLS validation is never turned off.
3. **Test connection**, then save. Collection starts within a minute; the header's status turns to Live when every job is on time, and the Overview fills within a few minutes (its charts fill over the first hour).

## 10. Upgrade and roll back

**Copy the new version over the site; never empty the site folder first.** The package's `data` and `logs` folders are empty and its `appsettings.Production.json` is a template: replacing yours loses the database, the encryption keys (saved tokens can no longer be read), and your settings. The `robocopy` line below skips all three.

```powershell
# 1. Take the site offline: IIS serves this page and releases the files.
Set-Content "$site\app_offline.htm" '<p>AdoPulse is being upgraded.</p>'
# 2. Back up (section 11).
# 3. Copy the new version over the site, keeping data, logs, and your settings.
Expand-Archive .\AdoPulse-iis-win-x64-new.zip -DestinationPath C:\Temp\adopulse-new
robocopy C:\Temp\adopulse-new $site /E /XD data logs /XF appsettings.Production.json
# 4. Apply new migrations.
cd $site; $env:ASPNETCORE_ENVIRONMENT = 'Production'; .\AdoPulse.Api.exe migrate
# 5. Back online.
Remove-Item "$site\app_offline.htm"
```

**Roll back** by restoring the backup of the whole site folder, `data` included: a newer database may not work with an older version.

**Large databases take a while.** An upgrade whose migrations rebuild collected history (for example AgentHours in v0.2.0) can run for many minutes on a database of a gigabyte or more. `migrate` prints a line every 30 seconds while it works; leave it running. Stopping it part-way leaves a lock in the database (see below).

**If `migrate` stops with exit code 2** ("A previous migrate was stopped part-way and left its lock in the database"), an earlier run was interrupted (Ctrl+C, a closed window, a reboot) and left EF Core's migration lock behind. Without this check, every later run would wait for it forever with no output. Make sure no other `migrate` is running and the site is offline, then:

```powershell
cd $site; $env:ASPNETCORE_ENVIRONMENT = 'Production'
.\AdoPulse.Api.exe migrate --release-lock   # removes only the lock, and says when it was taken
.\AdoPulse.Api.exe migrate
```

If the message says the lock is less than a minute old, another `migrate` may still be running: wait for it instead.

**Other failures** name their likely cause: the database in use by another process (stop the app pool or take the site offline), a read-only or unreachable `data` folder (give the app pool or your account modify rights), or a full disk (free at least the database's size).

## 11. Back up

Back up the `data` folder **as a whole** (for an upgrade, the whole site folder), with the app pool stopped or the site offline. `adopulse.db` and the `keys` folder belong together, and so do any `adopulse.db-wal` and `adopulse.db-shm` files beside it: they can hold the latest writes, so copy and restore them with the database. Saved tokens in the database can only be read with those keys, under the same app pool identity (or the same certificate). Also keep `appsettings.Production.json`.

## 12. Troubleshooting

| What you see | What to check |
|---|---|
| **HTTP Error 500.30**, the app failed to start | The log (below). Common causes: pending migrations (run section 8); "Data Protection cannot encrypt" (Load User Profile off, or no Modify right on `data\keys`); an invalid setting, named in the message. |
| **HTTP Error 502.5** or **500.0 ANCM** | The Hosting Bundle is missing or was installed before IIS: run it again with `/repair`, then `iisreset`. |
| **HTTP Error 500.19** | A locked section in `web.config`: use the package's file unchanged; authentication is set on the site (section 6), not in `web.config`. |
| **401** for everyone | Windows Authentication is off on the site, or the browser is not sending credentials (add the site to the Local intranet zone). |
| **403** after sign-in | The user is in none of the groups in `Auth:Roles`. |
| Saving a setting fails with 405 | WebDAV is answering PUT and DELETE: check that `web.config` is the package's. |
| Live status never says Live | The WebSocket Protocol feature is missing (section 2); pages still refresh on their timers. |

**Where the log is:** AdoPulse writes to the Windows Application event log (source `IIS AspNetCore Module V2` and the app's own entries). For a start failure, set `stdoutLogEnabled="true"` in `web.config`, recycle the app pool, read `logs\stdout_*.log`, then set it back to `false`: that log is not rotated.
