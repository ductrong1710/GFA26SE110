using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal enum ServiceJobStaffRole { TechnicianOrAdministrator, AssignedTechnician, Administrator }

internal static class ServiceJobStaffAccess
{
    internal static async Task<ServiceJob> GetAsync(AppDbContext db, int actor, int jobId, bool forUpdate,
        CancellationToken ct, ServiceJobStaffRole required = ServiceJobStaffRole.TechnicianOrAdministrator)
    {
        var jobs = forUpdate
            ? db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id={jobId} FOR UPDATE")
            : db.ServiceJobs.AsNoTracking().Where(job => job.Id == jobId);
        var job = await jobs.SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        var roles = db.UserRoles.Where(role => role.UserId == actor && role.User.IsActive);
        if (!await roles.AnyAsync(role =>
            (required != ServiceJobStaffRole.Administrator && role.Role.Name == RoleNames.Technician && job.TechnicianId == actor) ||
            (required != ServiceJobStaffRole.AssignedTechnician && role.Role.Name == RoleNames.FarmAdministrator), ct))
            throw new AccessDeniedException(required switch
            {
                ServiceJobStaffRole.AssignedTechnician => "Chỉ kỹ thuật viên được phân công mới được gửi phiếu vật tư.",
                ServiceJobStaffRole.Administrator => "Chỉ quản trị viên được duyệt hoặc trả đề nghị vật tư.",
                _ => "Chỉ kỹ thuật viên được phân công hoặc quản trị viên mới được thực hiện."
            });
        return job;
    }
}
