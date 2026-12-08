using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Domain.Constants;
using FarmMonitoring.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FarmMonitoring.Infrastructure.Persistence.Repositories;

// Called only inside the reviewing administrator's locked dossier transaction.
public sealed class DossierCustomerProvisioner(AppDbContext db, AccountProvisioning provisioning)
{
    public async Task EnsureAsync(Consultation consultation, DeviceProposal proposal, int administratorId,
        DateTimeOffset now, CancellationToken ct)
    {
        if (consultation.OwnerId is int owner && consultation.FarmId is int farm)
        {
            if (!await FarmAccessQuery.AssignedFarmIds(db, owner).ContainsAsync(farm, ct) ||
                !await db.Farms.AnyAsync(x => x.Id == farm && x.IsActive, ct))
                throw new BusinessRuleException("Khách hàng và nông trại liên kết phải đang hoạt động và còn quyền truy cập.");
            if (proposal.DossierCustomerEmail is not null && !await db.Users.AnyAsync(x => x.Id == owner && x.Email == proposal.DossierCustomerEmail, ct))
                throw new BusinessRuleException("Chủ nông trại liên kết không khớp với khách hàng trong hồ sơ. Vui lòng trả hồ sơ để chỉnh sửa.");
            return;
        }
        if (proposal.DossierCustomerEmail is not string email || proposal.DossierCustomerName is not string name)
            throw new BusinessRuleException("Liên kết khách hàng và nông trại hoặc trả hồ sơ để chỉnh sửa.");
        var user = await FindOrCreateOwnerAsync(email, name, now, ct);
        var survey = await db.FarmSurveys.SingleAsync(x => x.Id == proposal.SurveyId, ct);
        var newFarm = new Farm { Name = survey.FarmName, Description = survey.FarmLocation, CreatedAt = now };
        db.Farms.Add(newFarm);
        db.UserFarms.Add(new UserFarm { User = user, Farm = newFarm, CreatedAt = now });
        consultation.Owner = user; consultation.Farm = newFarm;
        consultation.CustomerName = name; consultation.Email = email;
        consultation.History.Add(new() { UserId = administratorId, Action = ConsultationAction.CUSTOMER_BOUND,
            Status = consultation.Status, CreatedAt = now, Notes = "Quản trị viên đã duyệt khách hàng và nông trại theo hồ sơ lắp đặt." });
        await db.SaveChangesAsync(ct);
    }

    internal static bool IsEligible(User user) => user.IsActive && user.UserRoles.Count == 1 &&
        user.UserRoles.Single().Role.Name == RoleNames.FarmOwner;

    internal Task<User?> FindOwnerAsync(int? ownerId, string? email, CancellationToken ct) =>
        db.Users.Include(x => x.UserRoles).ThenInclude(x => x.Role)
            .SingleOrDefaultAsync(x => ownerId.HasValue ? x.Id == ownerId : email != null && x.Email == email, ct);

    internal async Task<User> FindOrCreateOwnerAsync(string email, string name, DateTimeOffset now, CancellationToken ct)
    {
        // Serializes account creation for this normalized email, including concurrent dossiers.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({email}, 741))", ct);
        var user = await FindOwnerAsync(null, email, ct);
        if (user is not null && !IsEligible(user))
            throw new BusinessRuleException("Email này không thể dùng làm tài khoản chủ nông trại đang hoạt động.");
        if (user is null)
        {
            user = new User { Email = email, FullName = name, CreatedAt = now };
            provisioning.Prepare(user);
            user.UserRoles.Add(new UserRole { RoleId = await db.Roles.Where(x => x.Name == RoleNames.FarmOwner).Select(x => x.Id).SingleAsync(ct) });
            db.Users.Add(user);
        }
        return user;
    }
}
