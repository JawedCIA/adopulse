using Microsoft.EntityFrameworkCore;

namespace AdoPulse.Data;

/// <summary>
/// The app's database. Each provider has a subclass with its own migration set (today only
/// Migrations/Sqlite; SQL Server is deferred, ADR 0005); consumers depend on this base type.
/// </summary>
public abstract class AdoPulseDbContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<AgentSnapshot> AgentSnapshots => Set<AgentSnapshot>();

    public DbSet<AgentHour> AgentHours => Set<AgentHour>();

    public DbSet<TaskUsage> TaskUsages => Set<TaskUsage>();

    public DbSet<TaskUsageRead> TaskUsageReads => Set<TaskUsageRead>();

    public DbSet<ActiveDeployment> ActiveDeployments => Set<ActiveDeployment>();

    public DbSet<ActiveDeploymentScan> ActiveDeploymentScans => Set<ActiveDeploymentScan>();

    public DbSet<CollectorRun> CollectorRuns => Set<CollectorRun>();

    public DbSet<ConnectionProfile> ConnectionProfiles => Set<ConnectionProfile>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<AppUser> Users => Set<AppUser>();

    public DbSet<QueueSnapshot> QueueSnapshots => Set<QueueSnapshot>();

    public DbSet<JobWait> JobWaits => Set<JobWait>();

    public DbSet<CompletedBuild> CompletedBuilds => Set<CompletedBuild>();

    public DbSet<RunningBuild> RunningBuilds => Set<RunningBuild>();

    public DbSet<BuildsCapture> BuildsCaptures => Set<BuildsCapture>();

    public DbSet<WorkItemRecord> WorkItemRecords => Set<WorkItemRecord>();

    public DbSet<WorkItemStateCategory> WorkItemStateCategories => Set<WorkItemStateCategory>();

    public DbSet<WorkItemScan> WorkItemScans => Set<WorkItemScan>();

    public DbSet<WorkItemCount> WorkItemCounts => Set<WorkItemCount>();

    public DbSet<TestRunRecord> TestRunRecords => Set<TestRunRecord>();

    public DbSet<FlakyTest> FlakyTests => Set<FlakyTest>();

    public DbSet<TestsScan> TestsScans => Set<TestsScan>();

    public DbSet<PullRequestRecord> PullRequestRecords => Set<PullRequestRecord>();

    public DbSet<PullRequestScan> PullRequestScans => Set<PullRequestScan>();

    public DbSet<EnvironmentDeployment> EnvironmentDeployments => Set<EnvironmentDeployment>();

    public DbSet<EnvironmentScan> EnvironmentScans => Set<EnvironmentScan>();

    public DbSet<ReleaseScan> ReleaseScans => Set<ReleaseScan>();

    public DbSet<AttachmentRecord> AttachmentRecords => Set<AttachmentRecord>();

    public DbSet<AttachmentScan> AttachmentScans => Set<AttachmentScan>();

    public DbSet<PlatformMinute> PlatformMinutes => Set<PlatformMinute>();

    public DbSet<InventoryProject> InventoryProjects => Set<InventoryProject>();

    public DbSet<InventoryScan> InventoryScans => Set<InventoryScan>();

    public DbSet<InventorySetting> InventorySettings => Set<InventorySetting>();

    public DbSet<PlatformCheck> PlatformChecks => Set<PlatformCheck>();

    public DbSet<PendingProject> PendingProjects => Set<PendingProject>();

    public DbSet<UserActivity> UserActivities => Set<UserActivity>();

    public DbSet<UsageScan> UsageScans => Set<UsageScan>();

    public DbSet<DeploymentPipeline> DeploymentPipelines => Set<DeploymentPipeline>();

    public DbSet<DeploymentPipelineSet> DeploymentPipelineSets => Set<DeploymentPipelineSet>();

    public DbSet<EnvironmentTierOverride> EnvironmentTierOverrides => Set<EnvironmentTierOverride>();

    public DbSet<EnvironmentTierSet> EnvironmentTierSets => Set<EnvironmentTierSet>();

    public DbSet<AlertRule> AlertRules => Set<AlertRule>();

    public DbSet<AlertRuleSet> AlertRuleSets => Set<AlertRuleSet>();

    public DbSet<AlertSettings> AlertSettings => Set<AlertSettings>();

    public DbSet<Alert> Alerts => Set<Alert>();

    public DbSet<AlertNotification> AlertNotifications => Set<AlertNotification>();

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RefuseAuditChanges();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        RefuseAuditChanges();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // The audit log is append-only through the app.
    private void RefuseAuditChanges()
    {
        if (ChangeTracker.Entries<AuditEntry>().Any(entry => entry.State is EntityState.Modified or EntityState.Deleted))
        {
            throw new InvalidOperationException("Audit entries are append-only: they cannot be changed or deleted.");
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.Entity<AgentSnapshot>(snapshot =>
        {
            snapshot.Property(s => s.PoolName).HasMaxLength(256);
            snapshot.Property(s => s.AgentName).HasMaxLength(256);
            snapshot.Property(s => s.Status).HasMaxLength(16);
            snapshot.Property(s => s.Version).HasMaxLength(64);
            snapshot.Property(s => s.CurrentJobName).HasMaxLength(256);
            snapshot.Property(s => s.CurrentRunName).HasMaxLength(256);
            snapshot.Property(s => s.LastJobResult).HasMaxLength(32);
            snapshot.Property(s => s.OsDescription).HasMaxLength(256);
            snapshot.Property(s => s.AgentOs).HasMaxLength(256);
            snapshot.HasIndex(s => s.CapturedAt);
            snapshot.HasIndex(s => new { s.ProfileId, s.CapturedAt });
            snapshot.HasIndex(s => new { s.ProfileId, s.PoolId, s.CapturedAt });
        });

        modelBuilder.Entity<TaskUsage>(usage =>
        {
            usage.Property(u => u.Collection).HasMaxLength(256);
            usage.Property(u => u.Project).HasMaxLength(256);
            usage.Property(u => u.DefinitionName).HasMaxLength(256);
            usage.Property(u => u.TaskName).HasMaxLength(256);
            usage.Property(u => u.TaskVersion).HasMaxLength(64);
            usage.Property(u => u.BuildNumber).HasMaxLength(256);
            usage.HasIndex(u => new { u.ProfileId, u.Collection, u.Project, u.DefinitionId, u.TaskId, u.TaskVersion }).IsUnique();
            usage.HasIndex(u => new { u.ProfileId, u.TaskId });
            usage.HasIndex(u => u.FinishTime);
        });

        modelBuilder.Entity<TaskUsageRead>(read =>
        {
            read.Property(r => r.Collection).HasMaxLength(256);
            read.Property(r => r.Project).HasMaxLength(256);
            read.HasIndex(r => new { r.ProfileId, r.Collection, r.Project, r.DefinitionId }).IsUnique();
            read.HasIndex(r => r.FinishTime);
        });

        modelBuilder.Entity<ActiveDeployment>(deployment =>
        {
            deployment.Property(d => d.Collection).HasMaxLength(256);
            deployment.Property(d => d.Project).HasMaxLength(256);
            deployment.Property(d => d.Kind).HasMaxLength(16);
            deployment.Property(d => d.Environment).HasMaxLength(256);
            deployment.Property(d => d.Pipeline).HasMaxLength(256);
            deployment.Property(d => d.ReleaseName).HasMaxLength(256);
            deployment.Property(d => d.State).HasMaxLength(16);
            deployment.Property(d => d.OperationStatus).HasMaxLength(64);
            deployment.HasIndex(d => new { d.ProfileId, d.Collection, d.Project });
            deployment.HasIndex(d => d.CapturedAt);
        });

        modelBuilder.Entity<ActiveDeploymentScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
            scan.HasIndex(s => s.TriedAt);
        });

        modelBuilder.Entity<AgentHour>(hour =>
        {
            hour.Property(h => h.PoolName).HasMaxLength(256);
            hour.Property(h => h.AgentName).HasMaxLength(256);
            hour.HasIndex(h => new { h.ProfileId, h.PoolId, h.AgentId, h.Hour }).IsUnique();
            hour.HasIndex(h => new { h.ProfileId, h.Hour });
            hour.HasIndex(h => h.Hour);
        });

        modelBuilder.Entity<ConnectionProfile>(profile =>
        {
            profile.Property(p => p.Name).HasMaxLength(100);
            profile.Property(p => p.Kind).HasMaxLength(16);
            profile.Property(p => p.BaseUrl).HasMaxLength(2048);
            profile.Property(p => p.ApiVersion).HasMaxLength(16);
            profile.Property(p => p.AuthMode).HasMaxLength(32);
            profile.Property(p => p.ProtectedSecret).HasMaxLength(8192);
            profile.Property(p => p.TrustedCaBundlePath).HasMaxLength(1024);
            profile.Property(p => p.Username).HasMaxLength(256);
            profile.Property(p => p.ProbeSummary).HasMaxLength(500);
            profile.OwnsMany(p => p.ProbeAreas, area => area.ToJson());
            profile.Property(p => p.Version).IsConcurrencyToken();
            profile.HasIndex(p => p.Name).IsUnique();
        });

        modelBuilder.Entity<AppUser>(user =>
        {
            user.ToTable("Users");
            user.Property(u => u.Username).HasMaxLength(64);
            user.Property(u => u.PasswordHash).HasMaxLength(1024);
            user.Property(u => u.Role).HasMaxLength(16);
            user.Property(u => u.Version).IsConcurrencyToken();
            user.HasIndex(u => u.Username).IsUnique();
        });

        modelBuilder.Entity<AuditEntry>(entry =>
        {
            entry.Property(e => e.Actor).HasMaxLength(256);
            entry.Property(e => e.Action).HasMaxLength(64);
            entry.Property(e => e.TargetType).HasMaxLength(64);
            entry.Property(e => e.TargetId).HasMaxLength(64);
            entry.Property(e => e.ClientIp).HasMaxLength(64);
            entry.Property(e => e.Details).HasMaxLength(2000);
            entry.HasIndex(e => e.At);
        });

        modelBuilder.Entity<QueueSnapshot>(queue =>
        {
            queue.Property(q => q.PoolName).HasMaxLength(256);
            queue.HasIndex(q => q.CapturedAt);
            queue.HasIndex(q => new { q.ProfileId, q.CapturedAt });
        });

        modelBuilder.Entity<JobWait>(wait =>
        {
            wait.HasIndex(w => new { w.ProfileId, w.PoolId, w.RequestId }).IsUnique();
            wait.HasIndex(w => new { w.ProfileId, w.AssignedAt });
            wait.HasIndex(w => new { w.ProfileId, w.PoolId, w.AssignedAt });
            wait.Property(w => w.AgentName).HasMaxLength(256);
            wait.HasIndex(w => w.AssignedAt);
        });

        modelBuilder.Entity<CompletedBuild>(build =>
        {
            build.Property(b => b.Collection).HasMaxLength(256);
            build.Property(b => b.ProjectName).HasMaxLength(256);
            build.Property(b => b.DefinitionName).HasMaxLength(256);
            build.Property(b => b.BuildNumber).HasMaxLength(256);
            build.Property(b => b.Result).HasMaxLength(32);
            build.Property(b => b.FailureDetails).HasMaxLength(16);
            build.Property(b => b.FailedStage).HasMaxLength(256);
            build.Property(b => b.FailedJob).HasMaxLength(256);
            build.Property(b => b.FailedTask).HasMaxLength(256);
            build.Property(b => b.FailureMessage).HasMaxLength(500);
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.Result, b.FinishTime });
            // F-033: the failed runs window is grouped by pipeline from this index alone (covering), with no table reads.
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.FinishTime, b.ProjectName, b.DefinitionId, b.Result, b.DefinitionName });
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.BuildId }).IsUnique();
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.DefinitionId, b.FinishTime });
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.ProjectName, b.FinishTime });
            build.HasIndex(b => b.FinishTime);
        });

        modelBuilder.Entity<RunningBuild>(build =>
        {
            build.Property(b => b.Collection).HasMaxLength(256);
            build.Property(b => b.ProjectName).HasMaxLength(256);
            build.Property(b => b.DefinitionName).HasMaxLength(256);
            build.Property(b => b.BuildNumber).HasMaxLength(256);
            build.OwnsMany(b => b.Stages, stage => stage.ToJson());
            build.HasIndex(b => new { b.ProfileId, b.Collection, b.CapturedAt });
            build.HasIndex(b => b.CapturedAt);
        });

        modelBuilder.Entity<BuildsCapture>(capture =>
        {
            capture.Property(c => c.Collection).HasMaxLength(256);
            capture.HasIndex(c => new { c.ProfileId, c.Collection, c.CapturedAt });
            capture.HasIndex(c => c.CapturedAt);
        });

        modelBuilder.Entity<WorkItemRecord>(item =>
        {
            item.Property(i => i.Collection).HasMaxLength(256);
            item.Property(i => i.Project).HasMaxLength(256);
            item.Property(i => i.Type).HasMaxLength(256);
            item.Property(i => i.State).HasMaxLength(256);
            item.HasIndex(i => new { i.ProfileId, i.Collection, i.ItemId }).IsUnique();
            item.HasIndex(i => new { i.ProfileId, i.Collection, i.Project, i.SeenInPass });
        });

        modelBuilder.Entity<WorkItemStateCategory>(category =>
        {
            category.Property(c => c.Collection).HasMaxLength(256);
            category.Property(c => c.Project).HasMaxLength(256);
            category.Property(c => c.Type).HasMaxLength(256);
            category.Property(c => c.State).HasMaxLength(256);
            category.Property(c => c.Category).HasMaxLength(64);
            category.HasIndex(c => new { c.ProfileId, c.Collection, c.Project, c.Type, c.State }).IsUnique();
        });

        modelBuilder.Entity<WorkItemScan>(scan =>
        {
            scan.Property(s => s.Source).HasMaxLength(16).HasDefaultValue("wiql");
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
        });

        modelBuilder.Entity<WorkItemCount>(count =>
        {
            count.Property(c => c.Collection).HasMaxLength(256);
            count.Property(c => c.Project).HasMaxLength(256);
            count.Property(c => c.Type).HasMaxLength(256);
            count.Property(c => c.State).HasMaxLength(256);
            count.HasIndex(c => new { c.ProfileId, c.Collection, c.Project });
        });

        modelBuilder.Entity<TestRunRecord>(run =>
        {
            run.Property(r => r.Collection).HasMaxLength(256);
            run.Property(r => r.Project).HasMaxLength(256);
            run.Property(r => r.PipelineName).HasMaxLength(256);
            run.Property(r => r.State).HasMaxLength(32);
            run.HasIndex(r => new { r.ProfileId, r.Collection, r.RunId }).IsUnique();
            run.HasIndex(r => new { r.ProfileId, r.Collection, r.CompletedDate });
            run.HasIndex(r => r.CompletedDate);
        });

        modelBuilder.Entity<FlakyTest>(flaky =>
        {
            flaky.Property(f => f.Collection).HasMaxLength(256);
            flaky.Property(f => f.Project).HasMaxLength(256);
            flaky.Property(f => f.PipelineName).HasMaxLength(256);
            flaky.Property(f => f.TestName).HasMaxLength(512);
            flaky.Property(f => f.ContainerName).HasMaxLength(512);
            flaky.HasIndex(f => new { f.ProfileId, f.Collection, f.Project, f.WindowDays });
        });

        modelBuilder.Entity<TestsScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
        });

        modelBuilder.Entity<PullRequestRecord>(pr =>
        {
            pr.Property(p => p.Collection).HasMaxLength(256);
            pr.Property(p => p.Project).HasMaxLength(256);
            pr.Property(p => p.Repository).HasMaxLength(256);
            pr.Property(p => p.TargetBranch).HasMaxLength(256);
            pr.Property(p => p.Status).HasMaxLength(16);
            pr.Property(p => p.Title).HasMaxLength(200);
            pr.Property(p => p.MergeStatus).HasMaxLength(32);
            pr.HasIndex(p => new { p.ProfileId, p.Collection, p.PullRequestId }).IsUnique();
            pr.HasIndex(p => new { p.ProfileId, p.Collection, p.Status });
            pr.HasIndex(p => p.ClosedDate);
        });

        modelBuilder.Entity<PullRequestScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
        });

        modelBuilder.Entity<EnvironmentDeployment>(deployment =>
        {
            deployment.Property(d => d.Collection).HasMaxLength(256);
            deployment.Property(d => d.Project).HasMaxLength(256);
            deployment.Property(d => d.Environment).HasMaxLength(256);
            deployment.Property(d => d.Pipeline).HasMaxLength(256);
            deployment.Property(d => d.StageName).HasMaxLength(256);
            deployment.Property(d => d.Result).HasMaxLength(32);
            deployment.Property(d => d.Kind).HasMaxLength(16);
            deployment.HasIndex(d => new { d.ProfileId, d.Collection, d.Kind, d.EnvironmentId, d.RecordId }).IsUnique();
            deployment.HasIndex(d => new { d.ProfileId, d.FinishTime });
            deployment.HasIndex(d => d.FinishTime);
        });

        modelBuilder.Entity<InventoryProject>(project =>
        {
            project.Property(p => p.Collection).HasMaxLength(256);
            project.Property(p => p.ProjectId).HasMaxLength(64);
            project.Property(p => p.Name).HasMaxLength(256);
            project.Property(p => p.TestCaseType).HasMaxLength(256);
            project.HasIndex(p => new { p.ProfileId, p.Collection, p.ProjectId }).IsUnique();
        });

        modelBuilder.Entity<InventoryScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.LastProject).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection }).IsUnique();
        });

        modelBuilder.Entity<InventorySetting>(setting => setting.Property(s => s.Id).ValueGeneratedNever());

        modelBuilder.Entity<EnvironmentScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.Property(s => s.Environment).HasMaxLength(256);
            scan.Property(s => s.Kind).HasMaxLength(16);
            scan.Property(s => s.ReleasePipeline).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Kind, s.EnvironmentId }).IsUnique();
        });

        modelBuilder.Entity<ReleaseScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
        });

        modelBuilder.Entity<AttachmentRecord>(attachment =>
        {
            attachment.Property(a => a.Collection).HasMaxLength(256);
            attachment.Property(a => a.AttachmentKey).HasMaxLength(64);
            attachment.Property(a => a.Project).HasMaxLength(256);
            attachment.Property(a => a.Type).HasMaxLength(256);
            attachment.Property(a => a.Title).HasMaxLength(200);
            attachment.Property(a => a.FileName).HasMaxLength(200);
            attachment.Property(a => a.RealType).HasMaxLength(32);
            attachment.HasIndex(a => new { a.ProfileId, a.Collection, a.AttachmentKey }).IsUnique();
            attachment.HasIndex(a => new { a.ProfileId, a.Collection, a.AttachedDate });
            attachment.HasIndex(a => a.AttachedDate);
        });

        modelBuilder.Entity<PlatformMinute>(minute =>
        {
            minute.Property(m => m.Area).HasMaxLength(32);
            // The latency buckets as a short comma-separated list of counts.
            minute.Property(m => m.Latency).HasMaxLength(128).HasConversion(
                buckets => string.Join(',', buckets),
                text => text.Split(',', StringSplitOptions.None).Select(int.Parse).ToArray(),
                new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<int[]>(
                    (left, right) => left!.SequenceEqual(right!),
                    buckets => buckets.Aggregate(0, (hash, count) => HashCode.Combine(hash, count)),
                    buckets => buckets.ToArray()));
            minute.Ignore(m => m.Sent);
            minute.HasIndex(m => new { m.ProfileId, m.Minute, m.Area }).IsUnique();
            minute.HasIndex(m => m.Minute);
        });

        modelBuilder.Entity<PlatformCheck>(check =>
        {
            check.Property(c => c.Collection).HasMaxLength(256);
            check.Property(c => c.Outcome).HasMaxLength(32);
            check.Ignore(c => c.Succeeded);
            check.HasIndex(c => new { c.ProfileId, c.CheckedAt });
            check.HasIndex(c => c.CheckedAt);
        });

        modelBuilder.Entity<PendingProject>(project =>
        {
            project.Property(p => p.Collection).HasMaxLength(256);
            project.Property(p => p.ProjectId).HasMaxLength(64);
            project.Property(p => p.Name).HasMaxLength(256);
            project.Property(p => p.State).HasMaxLength(32);
            project.HasIndex(p => new { p.ProfileId, p.Collection, p.ProjectId }).IsUnique();
        });

        modelBuilder.Entity<UserActivity>(activity =>
        {
            activity.Property(a => a.Collection).HasMaxLength(256);
            activity.Property(a => a.Project).HasMaxLength(256);
            activity.Property(a => a.Kind).HasMaxLength(32);
            activity.Property(a => a.PersonId).HasMaxLength(64);
            activity.Property(a => a.DisplayName).HasMaxLength(256);
            activity.Property(a => a.Account).HasMaxLength(256);
            activity.HasIndex(a => new { a.ProfileId, a.Collection, a.Project, a.Hour, a.Kind, a.PersonId }).IsUnique();
            activity.HasIndex(a => new { a.ProfileId, a.Hour });
            activity.HasIndex(a => a.Hour);
        });

        modelBuilder.Entity<DeploymentPipeline>(pipeline =>
        {
            pipeline.Property(p => p.Collection).HasMaxLength(256);
            pipeline.Property(p => p.Project).HasMaxLength(256);
            pipeline.Property(p => p.DefinitionName).HasMaxLength(256);
            pipeline.HasIndex(p => new { p.ProfileId, p.Collection, p.Project, p.DefinitionId }).IsUnique();
        });

        modelBuilder.Entity<DeploymentPipelineSet>(set =>
        {
            set.HasKey(s => s.ProfileId);
            set.Property(s => s.UpdatedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<EnvironmentTierOverride>(change =>
        {
            change.Property(c => c.NameKey).HasMaxLength(256);
            change.Property(c => c.Name).HasMaxLength(256);
            change.Property(c => c.Tier).HasMaxLength(16);
            change.HasIndex(c => new { c.ProfileId, c.NameKey }).IsUnique();
        });

        modelBuilder.Entity<EnvironmentTierSet>(set =>
        {
            set.HasKey(s => s.ProfileId);
            set.Property(s => s.UpdatedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<AlertRule>(rule =>
        {
            rule.Property(r => r.Condition).HasMaxLength(64);
            rule.Property(r => r.Recipients).HasMaxLength(2000);
            rule.HasIndex(r => new { r.ProfileId, r.Condition }).IsUnique();
        });

        modelBuilder.Entity<AlertRuleSet>(set =>
        {
            set.HasKey(s => s.ProfileId);
            set.Property(s => s.UpdatedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<AlertSettings>(settings =>
        {
            settings.Property(s => s.Id).ValueGeneratedNever();
            settings.Property(s => s.SmtpHost).HasMaxLength(256);
            settings.Property(s => s.SmtpTls).HasMaxLength(16);
            settings.Property(s => s.SmtpFrom).HasMaxLength(256);
            settings.Property(s => s.SmtpUsername).HasMaxLength(256);
            settings.Property(s => s.SmtpProtectedPassword).HasMaxLength(8192);
            settings.Property(s => s.WebhookUrl).HasMaxLength(2048);
            settings.Property(s => s.WebhookProtectedSecret).HasMaxLength(8192);
            settings.Property(s => s.TrustedCaBundlePath).HasMaxLength(1024);
            settings.Property(s => s.UpdatedBy).HasMaxLength(256);
        });

        modelBuilder.Entity<Alert>(alert =>
        {
            alert.Property(a => a.Condition).HasMaxLength(64);
            alert.Property(a => a.SubjectKey).HasMaxLength(512);
            alert.Property(a => a.Subject).HasMaxLength(256);
            alert.Property(a => a.Summary).HasMaxLength(500);
            alert.Property(a => a.AcknowledgedBy).HasMaxLength(256);
            alert.Property(a => a.Note).HasMaxLength(500);
            // One open alert per connection, rule, and subject.
            alert.HasIndex(a => new { a.ProfileId, a.Condition, a.SubjectKey }).IsUnique().HasFilter("\"ResolvedAt\" IS NULL");
            alert.HasIndex(a => new { a.ProfileId, a.OpenedAt });
            alert.HasIndex(a => a.ResolvedAt);
        });

        modelBuilder.Entity<AlertNotification>(notification =>
        {
            notification.Property(n => n.Channel).HasMaxLength(16);
            notification.Property(n => n.Event).HasMaxLength(16);
            notification.Property(n => n.Outcome).HasMaxLength(16);
            notification.Property(n => n.Error).HasMaxLength(500);
            notification.HasOne<Alert>().WithMany().HasForeignKey(n => n.AlertId).OnDelete(DeleteBehavior.Cascade);
            notification.HasIndex(n => new { n.Channel, n.At });
        });

        modelBuilder.Entity<UsageScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.Property(s => s.Kind).HasMaxLength(32);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project, s.Kind }).IsUnique();
        });

        modelBuilder.Entity<AttachmentScan>(scan =>
        {
            scan.Property(s => s.Collection).HasMaxLength(256);
            scan.Property(s => s.Project).HasMaxLength(256);
            scan.HasIndex(s => new { s.ProfileId, s.Collection, s.Project }).IsUnique();
        });

        modelBuilder.Entity<CollectorRun>(run =>
        {
            run.Property(r => r.Collection).HasMaxLength(256);
            run.Property(r => r.Job).HasMaxLength(64);
            run.Property(r => r.Error).HasMaxLength(2000);
            run.Property(r => r.Outcome).HasMaxLength(16);
            run.HasIndex(r => r.StartedAt);
            run.HasIndex(r => new { r.ProfileId, r.Job, r.StartedAt });
        });
    }
}
