using FarmMonitoring.Domain.Constants;
using FluentValidation;

namespace FarmMonitoring.Application.Features.Auth;

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(255)
            .Must(email => new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email.Trim()))
            .WithMessage("Vui lòng nhập địa chỉ email hợp lệ.").OverridePropertyName("email");
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaximumLength).OverridePropertyName("password");
    }
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(512).OverridePropertyName("refreshToken");
    }
}
