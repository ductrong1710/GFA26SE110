using FarmMonitoring.Domain.Constants;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Users;

public sealed class UpdateUserValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserValidator()
    {
        RuleFor(x => x.Email).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(255)
            .Must(x => new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(x.Trim()))
            .WithMessage("Vui lòng nhập địa chỉ email hợp lệ.").OverridePropertyName("email");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150).OverridePropertyName("fullName");
        When(x => x.Roles is not null, () =>
        {
            RuleFor(x => new UserRolesRequest(x.Roles!)).SetValidator(new UserRolesValidator());
            RuleFor(x => x.Roles).Must(roles => roles is { Length: 1 })
                .WithMessage("Khi cập nhật tài khoản, chọn đúng một vai trò được phép gán.").OverridePropertyName("roles");
            RuleFor(x => x.Roles).Must(roles => roles is not null && !roles.Contains(RoleNames.FarmAdministrator))
                .WithMessage("Không thể gán quyền quản trị viên qua chức năng chỉnh sửa tài khoản.").OverridePropertyName("roles");
        });
    }
}

public sealed class UserRolesValidator : AbstractValidator<UserRolesRequest>
{
    public UserRolesValidator()
    {
        RuleFor(x => x.Roles).Cascade(CascadeMode.Stop).NotNull()
            .Must(x => x.Distinct(StringComparer.Ordinal).Count() == x.Length)
            .WithMessage("Các vai trò không được trùng nhau.").OverridePropertyName("roles");
        RuleFor(x => x.Roles).Must(roles => roles is { Length: 1 })
            .WithMessage("Chọn đúng một vai trò được phép gán.").OverridePropertyName("roles");
        RuleFor(x => x.Roles).Must(roles => roles is not null && !roles.Contains(RoleNames.FarmAdministrator))
            .WithMessage("Không thể gán quyền quản trị viên qua chức năng quản lý tài khoản.").OverridePropertyName("roles");
        RuleForEach(x => x.Roles).Must(RoleNames.IsSupported)
            .WithMessage("Vai trò không hợp lệ.").OverridePropertyName("roles");
    }
}

public sealed class CreateUserValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserValidator()
    {
        RuleFor(x => new UpdateUserRequest(x.Email, x.FullName)).SetValidator(new UpdateUserValidator());
        RuleFor(x => new UserRolesRequest(x.Roles)).SetValidator(new UserRolesValidator());
    }
}

public sealed class UserStatusValidator : AbstractValidator<UserStatusRequest>
{
    public UserStatusValidator() => RuleFor(x => x.IsActive).NotNull().OverridePropertyName("isActive");
}
