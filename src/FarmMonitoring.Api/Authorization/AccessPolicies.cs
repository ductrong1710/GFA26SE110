using System.Globalization;
using FarmMonitoring.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;

namespace FarmMonitoring.Api.Authorization;

public static class AccessPolicies
{
    public const string ManageMaintenanceSchedules = nameof(ManageMaintenanceSchedules);
    public const string OperationalUser = nameof(OperationalUser);
    public const string ProcessConsultations = nameof(ProcessConsultations);
    public const string ReadConsultations = nameof(ReadConsultations);
    public const string ReviewInstallations = nameof(ReviewInstallations);
    public const string ManageUsers = nameof(ManageUsers);
    public const string ReadFarmData = nameof(ReadFarmData);
    public const string ManageFarms = nameof(ManageFarms);
    public const string CreateDevices = nameof(CreateDevices);
    public const string ManageDevices = nameof(ManageDevices);
    public const string ConfigureThresholds = nameof(ConfigureThresholds);
    public const string ManageMissions = nameof(ManageMissions);
    public const string SubmitDeviceIncidents = nameof(SubmitDeviceIncidents);
}

public sealed record CurrentRoleRequirement(params string[] Roles) : IAuthorizationRequirement;

public sealed class CurrentRoleHandler(IAuthRepository users) : AuthorizationHandler<CurrentRoleRequirement>
{
    // Only the JWT validation event populates this request-local snapshot.
    internal static readonly object ValidatedAccess = new();

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, CurrentRoleRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true || !int.TryParse(context.User.FindFirst("sub")?.Value,
                NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) return;
        var http = context.Resource as HttpContext;
        var user = http?.Items[ValidatedAccess] as AccountAccess;
        if (user?.UserId != id)
            user = await users.GetAccessAsync(id, http?.RequestAborted ?? CancellationToken.None);
        if (user is { IsActive: true } && user.Roles.Any(role => requirement.Roles.Contains(role, StringComparer.Ordinal)))
            context.Succeed(requirement);
    }
}
