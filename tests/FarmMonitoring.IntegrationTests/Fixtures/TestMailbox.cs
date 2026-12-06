using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.Alerts;

namespace FarmMonitoring.IntegrationTests;

internal sealed class TestMailbox(EmailDeliverySettings settings) : IEmailSender
{
    public bool IsConfigured => settings.Enabled;
    public ConcurrentQueue<EmailMessage> Messages { get; } = new();
    internal Action<EmailMessage>? OnSend { get; init; }

    public Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Messages.Enqueue(message);
        OnSend?.Invoke(message);
        return Task.CompletedTask;
    }
}

internal static class TestProcess
{
    [ModuleInitializer]
    internal static void MarkTestProcess() =>
        Environment.SetEnvironmentVariable("SMARTFARM_AUTOMATED_TEST", "1");
}
