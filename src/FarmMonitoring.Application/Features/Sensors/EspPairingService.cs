using System.Security.Cryptography;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Installations;

namespace FarmMonitoring.Application.Features.Sensors;

public sealed record EspPairingCommand(string Action, string? SessionId = null, string? Chip = null,
    string[]? Candidates = null, string? Pattern = null, string? Error = null,
    string? LinkSalt = null, string? BoardProof = null)
{
    public override string ToString() => nameof(EspPairingCommand);
}
public sealed record EspPairingView(string Status, string? SessionId = null, DateTimeOffset? ExpiresAt = null,
    string[]? Candidates = null, string? Chip = null, string? Pattern = null,
    InstallationBootstrapTarget? Target = null, string? Error = null, string? TransferPermit = null)
{
    public override string ToString() => nameof(EspPairingView);
}

// One short-lived exchange per physical radio. No Wi-Fi password, key or bootstrap in this store.
// Sessions deliberately fail closed on process restart.
public sealed class EspPairingSessions
{
    internal sealed record Session(int Actor, InstallationBootstrapTarget Target, int Version, string Hash, EspPairingView View);
    private readonly Dictionary<int, Session> sessions = [];
    private readonly object gate = new();
    private readonly Dictionary<int, DateTimeOffset> workers = [];

    internal Session? Poll(int gateway, DateTimeOffset now)
    {
        lock (gate)
        {
            workers[gateway] = now.AddSeconds(45);
            return Current(gateway, now);
        }
    }

    internal Session? Current(int gateway, DateTimeOffset now)
    {
        lock (gate)
        {
            var session = sessions.GetValueOrDefault(gateway);
            return session?.View.ExpiresAt > now ? session : null;
        }
    }

    internal EspPairingView Start(int actor, InstallationBootstrapTarget target, FieldConfigurationVersion version, DateTimeOffset now)
    {
        lock (gate)
        {
            foreach (var key in sessions.Where(x => x.Value.View.ExpiresAt <= now).Select(x => x.Key).ToArray())
                sessions.Remove(key);
            if (sessions.TryGetValue(target.GatewayId, out var active) && active.View.Status is not ("FAILED" or "SAVED" or "CANCELLED"))
            {
                if (active.Actor == actor && active.Target == target && active.Hash == version.Hash && active.Version == version.Version)
                    return active.View;
                throw new ConflictException("Pi đang ghép một bộ thu khác. Chờ phiên kết thúc.");
            }
            foreach (var key in workers.Where(x => x.Value <= now).Select(x => x.Key).ToArray())
                workers.Remove(key);
            if (!workers.ContainsKey(target.GatewayId))
                throw new ConflictException("Pi chưa bật ghép nối không dây hoặc đang ngoại tuyến. Kiểm tra dịch vụ trên Pi hoặc dùng Quick Setup dự phòng.");
            var view = new EspPairingView("SCANNING", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), now.AddMinutes(4));
            sessions[target.GatewayId] = new(actor, target, version.Version, version.Hash, view);
            return view;
        }
    }

    internal EspPairingView Update(Session session, EspPairingView next, DateTimeOffset now)
    {
        lock (gate)
        {
            if (!ReferenceEquals(Current(session.Target.GatewayId, now), session))
                throw new ConflictException("Phiên đã thay đổi hoặc hết hạn. Vui lòng thử lại.");
            sessions[session.Target.GatewayId] = session with { View = next };
            return next;
        }
    }
}

public sealed class EspPairingService(EspPairingSessions sessions, IInstallationFieldRepository field, TimeProvider clock, IDeviceBootstrapStore store)
{
    private static ConflictException Invalid() => new("Phiên ghép nối không hợp lệ hoặc đã hết hạn. Hãy kiểm tra lại thiết bị.");
    private static bool Chip(string? value) => value is { Length: 6 } && value.All(char.IsAsciiHexDigitUpper);

    private async Task<FieldConfigurationVersion> ValidateAsync(InstallationBootstrapTarget target, int actor, CancellationToken ct)
    {
        var (view, current) = await field.DeviceSetupAsync(target.JobId, target.SerialId, actor, clock.GetUtcNow(), ct);
        if (!view.CanEdit || target != current || target.PreviousEnrollment is not null ||
            view.Configuration is not { } config || config.RequiresReview || config.JobId != target.JobId ||
            !config.Configuration.WiringValidated || config.Configuration.SetupSensors is not { Length: > 0 } ||
            config.Configuration.SensorGatewaySerialId != target.SerialId || config.Configuration.NodeCode != target.SensorNodeCode ||
            config.Configuration.FarmId != target.FarmId || config.Configuration.ZoneId != target.ZoneId ||
            config.SensorGatewayAcknowledgedAt is not null ||
            view.Checks.Any(c => c.Code is "redeployment" or "piCredential" ||
                c.Code == "capability" && c.UpdatedAt is not null || c.Code == "configuration" && c.Status == "SUCCESS"))
            throw new ConflictException("Chỉ ghép ESP8266 mới, đã lưu đấu nối và chưa đăng ký phần cứng. Kiểm tra Pi và phân công hiện tại.");
        return config;
    }

    public async Task<EspPairingView> TechnicianAsync(int job, int serial, int actor, EspPairingCommand input, CancellationToken ct)
    {
        var target = await field.InstallationBootstrapTargetAsync(job, serial, actor, clock.GetUtcNow(), ct);
        if (target.JobId != job || target.SerialId != serial) throw AccessDeniedException.OutsideScope();
        if (input.Action == "start")
        {
            var version = await ValidateAsync(target, actor, ct);
            if (target.RequiresWirelessTransfer)
                await EspTransfer.LoadAsync(store, target, clock.GetUtcNow(), ct);
            return sessions.Start(actor, target, version, clock.GetUtcNow());
        }

        var session = sessions.Current(target.GatewayId, clock.GetUtcNow()) ?? throw Invalid();
        var view = session.View;
        if (actor != session.Actor || session.Target != target || input.SessionId != view.SessionId)
            throw AccessDeniedException.OutsideScope();
        if (input.Action == "status") return view;
        var next = input.Action switch
        {
            "select" when view.Status == "FOUND" && Chip(input.Chip) && view.Candidates!.Contains(input.Chip)
                => view with { Status = "CONNECTING", Chip = input.Chip, Candidates = null },
            "confirm" when view.Status == "COMPARE" && input.Chip == view.Chip && input.Pattern == view.Pattern
                => view with { Status = "BUTTON", Pattern = null },
            "cancel" when view.Status is not ("DELIVER" or "SAVED") => view with { Status = "CANCELLED", Pattern = null },
            _ => throw Invalid()
        };
        return sessions.Update(session, next, clock.GetUtcNow());
    }

    public async Task<EspPairingView> PiAsync(int gateway, EspPairingCommand input, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var session = input.Action == "poll" ? sessions.Poll(gateway, now) : sessions.Current(gateway, now);
        if (input.Action == "poll")
        {
            if (session is null || session.View.Status is "SAVED" or "FAILED" or "CANCELLED" or "DELIVER")
                return new("IDLE");
            return session.View with { Target = session.Target };
        }
        if (session is null || input.SessionId != session.View.SessionId) throw Invalid();
        var view = session.View;
        if (view.Chip != null && input.Chip != view.Chip) throw Invalid();
        if (input.Action == "authorize" && view.Status == "BUTTON")
        {
            var target = session.Target;
            if (await field.InstallationBootstrapTargetAsync(target.JobId, target.SerialId, session.Actor, clock.GetUtcNow(), ct) != target ||
                !(await field.ManagedSetupTargetsAsync(gateway, clock.GetUtcNow(), ct)).Contains(target))
                throw AccessDeniedException.OutsideScope();
            var config = await ValidateAsync(target, session.Actor, ct);
            if (config.Version != session.Version || config.Hash != session.Hash) throw Invalid();
            string? permit = null;
            if (target.RequiresWirelessTransfer)
            {
                var transfer = await EspTransfer.LoadAsync(store, target, clock.GetUtcNow(), ct);
                permit = transfer.Authorize(view.SessionId!, view.Chip!, input.LinkSalt, input.BoardProof);
            }
            else if (input.BoardProof is not null || input.LinkSalt is not null) throw Invalid();
            // Only the authenticated Pi gets this response. Never persist the permit in the shared view.
            return sessions.Update(session, view with { Status = "DELIVER", Pattern = null }, clock.GetUtcNow())
                with { Target = target, TransferPermit = permit };
        }
        var next = input.Action switch
        {
            "found" when view.Status == "SCANNING" && input.Candidates is { Length: > 0 and <= 16 } boards &&
                boards.All(Chip) && boards.Distinct().Count() == boards.Length
                => view with { Status = "FOUND", Candidates = boards },
            "compare" when view.Status == "CONNECTING" && input.Pattern is { Length: 7 } digits && digits.All(c => c is >= '1' and <= '5')
                => view with { Status = "COMPARE", Pattern = digits },
            "saved" when view.Status == "DELIVER" => view with { Status = "SAVED" },
            "fail" when view.Status is not ("SAVED" or "CANCELLED" or "FAILED") => view with
            {
                Status = "FAILED", Pattern = null,
                Error = input.Error is "NO_BOARD" or "RADIO" or "REGISTERED" or "EXPIRED" or "UNKNOWN_SAVE" or "TRANSFER" or "SCOPE" or "BUSY"
                    ? input.Error : "PAIRING"
            },
            _ => throw Invalid()
        };
        return sessions.Update(session, next, clock.GetUtcNow());
    }
}
