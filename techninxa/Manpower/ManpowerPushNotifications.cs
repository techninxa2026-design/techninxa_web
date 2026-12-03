using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;

namespace Techninxa.Manpower;

public static class ManpowerPushTokens {
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

/// <summary>Optional FCM transport. The MVC/API stays online if not configured.</summary>
public sealed class ManpowerPushSender {
    private const string ChannelId = "cytech_manpower_alerts";
    private readonly FirebaseMessaging? messaging;

    public ManpowerPushSender(IConfiguration configuration, ILogger<ManpowerPushSender> logger) {
        var path = configuration["ManpowerPush:ServiceAccountPath"];
        var configuredProjectId = configuration["ManpowerPush:ProjectId"];
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) {
            logger.LogWarning("Android push is disabled: no Firebase service-account file is configured.");
            return;
        }

        try {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var credentialProjectId = document.RootElement.TryGetProperty("project_id", out var project)
                ? project.GetString()
                : null;
            var projectId = string.IsNullOrWhiteSpace(configuredProjectId)
                ? credentialProjectId
                : configuredProjectId.Trim();
            if (string.IsNullOrWhiteSpace(projectId))
                throw new InvalidOperationException("Firebase project ID is missing.");
            if (!string.IsNullOrWhiteSpace(credentialProjectId) &&
                !string.Equals(projectId, credentialProjectId, StringComparison.Ordinal))
                throw new InvalidOperationException("Firebase project ID does not match the service account.");

            var app = FirebaseApp.Create(new AppOptions {
                Credential = GoogleCredential.FromFile(path),
                ProjectId = projectId
            }, "CytechManpowerPush");
            messaging = FirebaseMessaging.GetMessaging(app);
            logger.LogInformation("Android push delivery is enabled for Firebase project {ProjectId}.", projectId);
        } catch (Exception exception) {
            logger.LogError("Android push is disabled because Firebase credentials could not be initialized: {Reason}",
                exception.Message);
        }
    }

    public bool IsEnabled => messaging is not null;

    public Task<string> SendAsync(MmNotification notification, string registrationId,
        bool isFid, CancellationToken cancellationToken) {
        if (messaging is null) throw new InvalidOperationException("Firebase push is not configured.");
        var message = new Message {
            Notification = new FirebaseAdmin.Messaging.Notification {
                Title = notification.Title,
                Body = notification.Message
            },
            Data = new Dictionary<string, string> {
                ["notificationId"] = notification.Id.ToString("D"),
                ["category"] = notification.Category,
                ["priority"] = notification.Priority,
                ["audienceType"] = notification.AudienceType
            },
            Android = new AndroidConfig {
                Priority = FirebaseAdmin.Messaging.Priority.High,
                TimeToLive = TimeSpan.FromDays(7),
                Notification = new AndroidNotification {
                    ChannelId = ChannelId,
                    Icon = "ic_stat_cytech",
                    Color = "#F4511E"
                }
            }
        };
        if (isFid) {
            message.Fid = registrationId;
        } else {
#pragma warning disable CS0618
            message.Token = registrationId;
#pragma warning restore CS0618
        }
        return messaging.SendAsync(message, cancellationToken);
    }
}

/// <summary>
/// Sends every committed notification receipt to its registered Android
/// devices. Delivery rows make retries idempotent per notification and device.
/// </summary>
public sealed class ManpowerPushOutboxWorker(
    IServiceScopeFactory scopeFactory,
    ManpowerPushSender sender,
    IConfiguration configuration,
    ILogger<ManpowerPushOutboxWorker> logger) : BackgroundService {
    private const int BatchSize = 25;
    private const int MaxAttempts = 8;
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    private readonly TimeSpan pollInterval = TimeSpan.FromSeconds(
        Math.Clamp(configuration.GetValue("ManpowerPush:PollSeconds", 15), 5, 120));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken) {
        while (!stoppingToken.IsCancellationRequested) {
            try {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<ManpowerDbContext>();
                await ExpireOldJobsAsync(db, stoppingToken);
                if (sender.IsEnabled) {
                    var now = DateTime.UtcNow;
                    var jobs = await db.PushOutbox.AsNoTracking()
                        .Where(job => (job.Status == "pending" || job.Status == "processing") &&
                            job.NextAttemptAtUtc <= now)
                        .OrderBy(job => job.CreatedAtUtc)
                        .Take(BatchSize)
                        .Select(job => new { job.Id, job.CreatedAtUtc })
                        .ToListAsync(stoppingToken);
                    foreach (var job in jobs)
                        await ProcessJobAsync(db, job.Id, job.CreatedAtUtc, stoppingToken);
                    if (jobs.Count == 0) await Task.Delay(pollInterval, stoppingToken);
                } else {
                    await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
                }
            } catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) {
                break;
            } catch (Exception exception) {
                logger.LogError(exception, "Android push outbox processing failed; it will retry.");
                try { await Task.Delay(pollInterval, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private static async Task ExpireOldJobsAsync(ManpowerDbContext db, CancellationToken ct) {
        var now = DateTime.UtcNow;
        var expiredBefore = now.Subtract(MaxAge);
        await db.PushOutbox
            .Where(job => (job.Status == "pending" || job.Status == "processing") &&
                job.CreatedAtUtc < expiredBefore)
            .ExecuteUpdateAsync(update => update
                .SetProperty(job => job.Status, "expired")
                .SetProperty(job => job.CompletedAtUtc, now)
                .SetProperty(job => job.LastError, "Notification delivery expired after seven days."), ct);
        await db.PushOutbox
            .Where(job => job.CompletedAtUtc != null && job.CompletedAtUtc < now.AddDays(-90))
            .ExecuteDeleteAsync(ct);
    }

    private async Task ProcessJobAsync(ManpowerDbContext db, Guid jobId,
        DateTime createdAtUtc, CancellationToken ct) {
        var now = DateTime.UtcNow;
        if (createdAtUtc < now.Subtract(MaxAge)) return;

        // A short lease prevents duplicate sends if the app runs more than one
        // worker instance. Expired leases are automatically picked up again.
        var claimed = await db.PushOutbox
            .Where(job => job.Id == jobId &&
                (job.Status == "pending" || job.Status == "processing") &&
                job.NextAttemptAtUtc <= now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(job => job.Status, "processing")
                .SetProperty(job => job.NextAttemptAtUtc, now.AddMinutes(2))
                .SetProperty(job => job.Attempts, job => job.Attempts + 1), ct);
        if (claimed == 0) return;

        var jobRow = await db.PushOutbox.SingleOrDefaultAsync(job => job.Id == jobId, ct);
        if (jobRow is null) return;
        var notification = await db.Notifications.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == jobRow.NotificationId, ct);
        var personIsActive = await db.People.AsNoTracking().AnyAsync(person =>
            person.Id == jobRow.PersonId && person.IsActive && person.DeletedAtUtc == null, ct);
        if (notification is null || !personIsActive) {
            Complete(jobRow, "no-device", "Recipient or notification is no longer active.");
            await db.SaveChangesAsync(ct);
            return;
        }

        var devices = await db.PushDevices.AsNoTracking()
            .Where(device => device.PersonId == jobRow.PersonId)
            .Select(device => new { device.TokenHash, device.Token, device.Fid })
            .ToListAsync(ct);
        if (devices.Count == 0) {
            Complete(jobRow, "no-device", null);
            await db.SaveChangesAsync(ct);
            return;
        }

        var knownHashes = await db.PushDeliveries.AsNoTracking()
            .Where(delivery => delivery.OutboxId == jobId)
            .Select(delivery => delivery.TokenHash)
            .ToListAsync(ct);
        var known = knownHashes.ToHashSet(StringComparer.Ordinal);
        var newDeliveries = devices.Where(device => !known.Contains(device.TokenHash))
            .Select(device => new MmPushDelivery {
                OutboxId = jobId,
                TokenHash = device.TokenHash,
                NextAttemptAtUtc = now
            }).ToArray();
        if (newDeliveries.Length > 0) {
            db.PushDeliveries.AddRange(newDeliveries);
            await db.SaveChangesAsync(ct);
        }

        var dueDeliveries = await db.PushDeliveries
            .Where(delivery => delivery.OutboxId == jobId && delivery.Status == "pending" &&
                delivery.NextAttemptAtUtc <= DateTime.UtcNow)
            .ToListAsync(ct);
        var deviceByHash = devices.ToDictionary(device => device.TokenHash, device => {
            var isFid = !string.IsNullOrWhiteSpace(device.Fid);
            return new PushTarget(isFid ? device.Fid! : device.Token, isFid);
        }, StringComparer.Ordinal);
        foreach (var delivery in dueDeliveries) {
            if (!deviceByHash.TryGetValue(delivery.TokenHash, out var target) ||
                string.IsNullOrWhiteSpace(target.RegistrationId) ||
                !await db.PushDevices.AnyAsync(device => device.PersonId == jobRow.PersonId &&
                    device.TokenHash == delivery.TokenHash, ct)) {
                delivery.Status = "invalid";
                delivery.LastError = "Device registration is no longer active.";
                await db.SaveChangesAsync(ct);
                continue;
            }

            try {
                await sender.SendAsync(notification, target.RegistrationId, target.IsFid, ct);
                delivery.Status = "sent";
                delivery.SentAtUtc = DateTime.UtcNow;
                delivery.LastError = null;
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                throw;
            } catch (FirebaseMessagingException exception) when
                (exception.MessagingErrorCode == MessagingErrorCode.Unregistered) {
                delivery.Status = "invalid";
                delivery.LastError = "Firebase reports that this device registration has expired.";
                var expiredDevice = await db.PushDevices.SingleOrDefaultAsync(device =>
                    device.PersonId == jobRow.PersonId && device.TokenHash == delivery.TokenHash, ct);
                if (expiredDevice is not null) db.PushDevices.Remove(expiredDevice);
            } catch (Exception exception) {
                delivery.Attempts++;
                delivery.LastError = exception is FirebaseMessagingException firebaseException
                    ? $"Firebase {firebaseException.MessagingErrorCode?.ToString() ?? "send error"}."
                    : "Temporary push transport error.";
                if (delivery.Attempts >= MaxAttempts) {
                    delivery.Status = "failed";
                } else {
                    delivery.NextAttemptAtUtc = DateTime.UtcNow.Add(RetryDelay(delivery.Attempts));
                }
                logger.LogWarning("Push delivery {DeliveryId} will retry or finish as failed ({ErrorCode}).",
                    delivery.Id,
                    exception is FirebaseMessagingException error ? error.MessagingErrorCode : null);
            }
            await db.SaveChangesAsync(ct);
        }

        var pending = await db.PushDeliveries.AsNoTracking()
            .Where(delivery => delivery.OutboxId == jobId && delivery.Status == "pending")
            .Select(delivery => new { delivery.NextAttemptAtUtc, delivery.LastError })
            .ToListAsync(ct);
        if (pending.Count > 0) {
            jobRow.Status = "pending";
            jobRow.NextAttemptAtUtc = pending.Min(delivery => delivery.NextAttemptAtUtc);
            jobRow.LastError = pending.Select(delivery => delivery.LastError)
                .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error));
        } else {
            var anyFailed = await db.PushDeliveries.AsNoTracking()
                .AnyAsync(delivery => delivery.OutboxId == jobId && delivery.Status == "failed", ct);
            var anySent = await db.PushDeliveries.AsNoTracking()
                .AnyAsync(delivery => delivery.OutboxId == jobId && delivery.Status == "sent", ct);
            var failed = anyFailed || !anySent;
            var error = anyFailed
                ? "One or more device deliveries exhausted retries."
                : !anySent ? "All stored device tokens were invalid." : null;
            Complete(jobRow, failed ? "failed" : "sent", error);
        }
        await db.SaveChangesAsync(ct);
    }

    private static TimeSpan RetryDelay(int attempts) => TimeSpan.FromSeconds(
        Math.Min(3600, 15 * Math.Pow(2, Math.Clamp(attempts - 1, 0, 8))));

    private sealed record PushTarget(string RegistrationId,bool IsFid);

    private static void Complete(MmPushOutbox job, string status, string? error) {
        job.Status = status;
        job.CompletedAtUtc = DateTime.UtcNow;
        job.LastError = error;
    }
}
