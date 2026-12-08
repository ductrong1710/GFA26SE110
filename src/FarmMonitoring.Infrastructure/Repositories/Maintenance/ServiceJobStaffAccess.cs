using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

internal static class ServiceJobStaffAccess
{
    internal static async Task<ServiceJob> GetAsync(AppDbContext db, int actor, int jobId, bool forUpdate,
        CancellationToken ct, bool technicianOnly = false)
    {
        var jobs = forUpdate
            ? db.ServiceJobs.FromSqlInterpolated($"SELECT * FROM service_jobs WHERE id={jobId} FOR UPDATE")
            : db.ServiceJobs.AsNoTracking().Where(job => job.Id == jobId);
        var job = await jobs.SingleOrDefaultAsync(ct) ?? throw new NotFoundException("Không tìm thấy công việc dịch vụ.");
        var roles = db.UserRoles.Where(role => role.UserId == actor && role.User.IsActive);
        if (!await roles.AnyAsync(role => (role.Role.Name == RoleNames.Technician && job.TechnicianId == actor) ||
            (!technicianOnly && role.Role.Name == RoleNames.FarmAdministrator), ct))
            throw new AccessDeniedException(technicianOnly ? "Chỉ kỹ thuật viên được phân công mới được gửi phiếu vật tư."
                : "Chỉ kỹ thuật viên được phân công hoặc quản trị viên mới được thực hiện.");
        return job;
    }
}
