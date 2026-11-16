using AdoPulse.Api.Audit;
using AdoPulse.Data;
using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Api.Connections;

/// <summary>Creates, updates, and deletes profiles with validation, secret protection, and auditing.</summary>
public sealed class ConnectionService(
    AdoPulseDbContext db, SecretProtector secrets, AuditWriter audit, TimeProvider time, IHostEnvironment environment)
{
    private const string Target = "connection";
    private const string VersionRequired = "Send the version you loaded, so concurrent edits are detected.";

    public async Task<ConnectionOutcome> CreateAsync(ConnectionRequest request, string actor, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = ConnectionValidator.Validate(request, environment.IsDevelopment(), hasStoredSecret: false);
        await AddDuplicateNameErrorAsync(errors, request.Name, excludeId: null, cancellationToken);
        if (errors.Count > 0)
        {
            return ConnectionOutcome.Invalid(errors);
        }

        var now = time.GetUtcNow();
        var profile = new ConnectionProfile
        {
            Id = Guid.NewGuid(),
            Name = request.Name!.Trim(),
            Kind = request.Kind!,
            BaseUrl = ConnectionValidator.NormalizeBaseUrl(request.BaseUrl!),
            Collections = [.. request.Collections!],
            ApiVersion = request.ApiVersion!,
            AuthMode = request.AuthMode!,
            Username = UsernameFor(request),
            TrustedCaBundlePath = EmptyToNull(request.TrustedCaBundlePath),
            Version = Guid.NewGuid(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.ConnectionProfiles.Add(profile);
        audit.Add(actor, clientIp, "connection.created", Target, profile.Id.ToString());
        if (!string.IsNullOrEmpty(request.Secret))
        {
            profile.ProtectedSecret = secrets.Protect(request.Secret);
            audit.Add(actor, clientIp, "connection.secret.set", Target, profile.Id.ToString());
        }
        await db.SaveChangesAsync(cancellationToken);
        return ConnectionOutcome.Saved(profile);
    }

    public async Task<ConnectionOutcome> UpdateAsync(
        Guid id, ConnectionRequest request, string actor, string? clientIp, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var profile = await db.ConnectionProfiles.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (profile is null)
        {
            return ConnectionOutcome.NotFound();
        }

        // A stored secret is kept only within the same auth mode: a PAT must never be reused as a
        // Windows password, or the other way round.
        var reusableSecret = profile.ProtectedSecret is not null && string.Equals(profile.AuthMode, request.AuthMode, StringComparison.Ordinal);
        var errors = ConnectionValidator.Validate(request, environment.IsDevelopment(), reusableSecret);
        if (request.Version is null)
        {
            errors["version"] = [VersionRequired];
        }
        await AddDuplicateNameErrorAsync(errors, request.Name, excludeId: id, cancellationToken);
        if (errors.Count > 0)
        {
            return ConnectionOutcome.Invalid(errors);
        }
        if (request.Version != profile.Version)
        {
            return ConnectionOutcome.Conflict();
        }

        var changed = ChangedFields(profile, request);
        profile.Name = request.Name!.Trim();
        profile.Kind = request.Kind!;
        profile.BaseUrl = ConnectionValidator.NormalizeBaseUrl(request.BaseUrl!);
        profile.Collections = [.. request.Collections!];
        profile.ApiVersion = request.ApiVersion!;
        profile.AuthMode = request.AuthMode!;
        profile.Username = UsernameFor(request);
        profile.TrustedCaBundlePath = EmptyToNull(request.TrustedCaBundlePath);
        profile.Version = Guid.NewGuid();
        profile.UpdatedAt = time.GetUtcNow();
        audit.Add(actor, clientIp, "connection.updated", Target, id.ToString(),
            changed.Count == 0 ? null : $"changed: {string.Join(", ", changed)}");

        if (!string.IsNullOrEmpty(request.Secret))
        {
            profile.ProtectedSecret = secrets.Protect(request.Secret);
            audit.Add(actor, clientIp, "connection.secret.set", Target, id.ToString());
        }
        else if (profile.ProtectedSecret is not null && (request.ClearSecret || profile.AuthMode == "Integrated"))
        {
            profile.ProtectedSecret = null;
            audit.Add(actor, clientIp, "connection.secret.removed", Target, id.ToString());
        }

        return await SaveAsync(profile, cancellationToken);
    }

    public async Task<ConnectionOutcome> DeleteAsync(Guid id, Guid version, string actor, string? clientIp, CancellationToken cancellationToken)
    {
        var profile = await db.ConnectionProfiles.SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken);
        if (profile is null)
        {
            return ConnectionOutcome.NotFound();
        }
        if (profile.Version != version)
        {
            return ConnectionOutcome.Conflict();
        }

        db.ConnectionProfiles.Remove(profile);
        audit.Add(actor, clientIp, "connection.deleted", Target, id.ToString(), $"name: {profile.Name}");
        return await SaveAsync(profile, cancellationToken);
    }

    private async Task<ConnectionOutcome> SaveAsync(ConnectionProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return ConnectionOutcome.Saved(profile);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ConnectionOutcome.Conflict();
        }
    }

    private async Task AddDuplicateNameErrorAsync(
        Dictionary<string, string[]> errors, string? name, Guid? excludeId, CancellationToken cancellationToken)
    {
        if (errors.ContainsKey("name") || string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        var names = await db.ConnectionProfiles
            .Where(profile => excludeId == null || profile.Id != excludeId)
            .Select(profile => profile.Name)
            .ToListAsync(cancellationToken);
        if (names.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase))
        {
            errors["name"] = ["Another connection already uses this name."];
        }
    }

    private static List<string> ChangedFields(ConnectionProfile profile, ConnectionRequest request)
    {
        var changed = new List<string>();
        void Compare(string field, string? before, string? after)
        {
            if (!string.Equals(before, after, StringComparison.Ordinal))
            {
                changed.Add(field);
            }
        }
        Compare("name", profile.Name, request.Name?.Trim());
        Compare("kind", profile.Kind, request.Kind);
        Compare("baseUrl", profile.BaseUrl, request.BaseUrl is null ? null : ConnectionValidator.NormalizeBaseUrl(request.BaseUrl));
        Compare("collections", string.Join('\n', profile.Collections), string.Join('\n', request.Collections ?? []));
        Compare("apiVersion", profile.ApiVersion, request.ApiVersion);
        Compare("authMode", profile.AuthMode, request.AuthMode);
        Compare("username", profile.Username, UsernameFor(request));
        Compare("trustedCaBundlePath", profile.TrustedCaBundlePath, EmptyToNull(request.TrustedCaBundlePath));
        return changed;
    }

    private static string? EmptyToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Only a WindowsCredentials profile keeps a username.</summary>
    private static string? UsernameFor(ConnectionRequest request) =>
        request.AuthMode == "WindowsCredentials" ? EmptyToNull(request.Username) : null;
}
