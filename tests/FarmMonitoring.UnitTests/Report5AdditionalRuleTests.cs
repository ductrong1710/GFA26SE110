using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.CropSupport;
using FarmMonitoring.Application.Features.TechnicalSupport;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class Report5AdditionalRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class Actor : ICurrentUser { public int? UserId => 7; }
    private static SurveyRequest Survey() => new(0, "Farm", "Location", null, "Monitoring", null,
        [new SurveyZoneRequest("North", null, null, null, "Canal edge")]);

    [Fact]
    public void TC_342_survey_accepts_one_hundred_distinct_zones()
        => Assert.True(new SurveyValidator().Validate(Survey() with {
            Zones = Enumerable.Range(1, 100).Select(i => new SurveyZoneRequest("Zone " + i, null)).ToArray()
        }).IsValid);

    [Fact]
    public void TC_343_handover_requires_signed_evidence()
        => Assert.Throws<ValidationException>(() => PaperEvidence.Required([], "agreement"));

    [Fact]
    public void TC_344_crop_case_accepts_fifty_distinct_sensor_references()
        => Assert.True(new CreateCropConditionValidator().Validate(new CreateCropConditionRequest(1, 2, "Tomato",
            "Leaves turning yellow", Enumerable.Range(1, 50).ToArray())).IsValid);

    [Fact]
    public void TC_345_advice_rejects_blank_content()
        => Assert.False(new CropConsultationValidator().Validate(new CropConsultationRequest(1, " ", true)).IsValid);

    private static UavServiceCreate ServiceRequest(int hours = 1) =>
        new(1, null, "VIDEO", Now.AddHours(1), Now.AddHours(1 + hours), "  Inspect farm  ");

    private static UavServiceService UavService(Action<UavServiceRequest> save)
    {
        var repository = SyncRetryTests.Proxy<IUavServiceRepository>((method, args) => method.Name switch
        {
            "CreateAsync" => Record(args),
            "GetAsync" => Task.FromResult(new UavServiceDetail(
                1, 1, null, 7, "VIDEO", 1, "SUBMITTED", Now.AddHours(1), Now.AddHours(2),
                "Inspect farm", null, null, null, null, null, null, null, null, null,
                "NOT_SCHEDULED", null, "PENDING", "PENDING", null, null, [], [], [], [])),
            _ => throw new InvalidOperationException("Unexpected repository call: " + method.Name)
        });
        return new UavServiceService(repository, null!, null!, null!, new Actor(), new FixedClock(), null!);
        Task<int> Record(object?[] args)
        {
            Assert.Equal(7, (int)args[0]!);
            save((UavServiceRequest)args[1]!);
            return Task.FromResult(1);
        }
    }

    [Fact]
    public async Task TC_346_uav_request_records_scope_and_initial_audit()
    {
        UavServiceRequest? saved = null;
        await UavService(row => saved = row).CreateAsync(ServiceRequest(), default);
        Assert.NotNull(saved);
        Assert.Equal("VIDEO", saved.Type);
        Assert.Equal("Inspect farm", saved.Notes);
        Assert.Equal("PENDING", saved.UploadStatus);
        Assert.Equal("SUBMITTED", Assert.Single(saved.History).Action);
        Assert.Equal(7, saved.History[0].ActorId);
    }

    [Fact]
    public async Task TC_347_uav_request_accepts_exact_twenty_four_hour_window()
    {
        UavServiceRequest? saved = null;
        await UavService(row => saved = row).CreateAsync(ServiceRequest(24), default);
        Assert.NotNull(saved);
        Assert.Equal(TimeSpan.FromHours(24), saved.DesiredEndAt - saved.DesiredStartAt);
    }

    [Fact]
    public async Task TC_348_uav_request_rejects_unsupported_type_before_persistence()
        => await Assert.ThrowsAsync<ValidationException>(() =>
            UavService(_ => throw new InvalidOperationException("Invalid request reached persistence"))
            .CreateAsync(ServiceRequest() with { Type = "OTHER" }, default));

    private static ServiceReportRequest Report() => new(2, "Loose connector", "Secured connector",
        "None", "Connection stable", "Retested on site", true, true);

    [Fact]
    public void TC_349_service_report_records_explicit_failed_check_without_guessing()
        => Assert.True(new ServiceReportValidator().Validate(Report() with { OperationPassed = false }).IsValid);

    [Fact]
    public void TC_350_service_report_accepts_exact_test_result_length_limit()
        => Assert.True(new ServiceReportValidator().Validate(Report() with { TestResults = new string('x', 2000) }).IsValid);

    [Fact]
    public void TC_351_service_report_rejects_missing_operation_result()
        => Assert.False(new ServiceReportValidator().Validate(Report() with { OperationPassed = null }).IsValid);

    private sealed class Mailbox(bool fail = false) : IEmailSender
    {
        public int Count { get; private set; }
        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            Count++;
            if (fail) throw new InvalidOperationException("Transport error");
            return Task.CompletedTask;
        }
    }

    private static Notification Notice(bool active = true, int attempts = 0) => new()
    {
        Id = 12, User = new User { Id = 1, Email = "owner@example.test", IsActive = active },
        Message = "Service decision", Subject = "Service", Status = NotificationStatus.PENDING,
        Channel = NotificationChannel.EMAIL, CreatedAt = Now, EmailAttempts = attempts
    };

    private static async Task Deliver(Notification notice, Mailbox sender)
    {
        var processed = false;
        var repository = SyncRetryTests.Proxy<IEmailDeliveryRepository>((method, args) =>
            method.Name == "ProcessNextAsync" ? Process((Func<Notification, Task>)args[0]!) :
            throw new InvalidOperationException("Unexpected repository call: " + method.Name));
        await new EmailDeliveryService(repository, sender, new EmailDeliverySettings
            { Enabled = true, BatchSize = 2 }, new FixedClock()).RunOnceAsync(default);
        async Task<bool> Process(Func<Notification, Task> send)
        {
            if (processed) return false;
            processed = true;
            await send(notice);
            return true;
        }
    }

    [Fact]
    public async Task TC_352_notification_success_records_sent_at()
    {
        var notice = Notice(); var sender = new Mailbox();
        await Deliver(notice, sender);
        Assert.Equal(1, sender.Count);
        Assert.Equal(NotificationStatus.SENT, notice.Status);
        Assert.Equal(Now, notice.SentAt);
        Assert.Null(notice.ErrorMessage);
    }

    [Fact]
    public async Task TC_353_notification_last_retry_failure_is_terminal()
    {
        var notice = Notice(attempts: 3); var sender = new Mailbox(true);
        await Deliver(notice, sender);
        Assert.Equal(1, sender.Count);
        Assert.Equal(4, notice.EmailAttempts);
        Assert.Equal(NotificationStatus.FAILED, notice.Status);
        Assert.Null(notice.NextEmailAttemptAt);
    }

    [Fact]
    public async Task TC_354_notification_inactive_recipient_is_not_sent()
    {
        var notice = Notice(active: false); var sender = new Mailbox();
        await Deliver(notice, sender);
        Assert.Equal(0, sender.Count);
        Assert.Equal(NotificationStatus.FAILED, notice.Status);
        Assert.NotNull(notice.ErrorMessage);
    }
}
