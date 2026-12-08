using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.Consultations;
using FluentValidation;

namespace FarmMonitoring.Api.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected; do not attempt to write an error to the closed connection.
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            var (status, error) = exception switch
            {
                NotFoundException missing => (StatusCodes.Status404NotFound, ApiError.Create(context, missing.Message)),
                ConflictException conflict => (StatusCodes.Status409Conflict, ApiError.Create(context, conflict.Message)),
                CropFlexVersionConflict conflict => (StatusCodes.Status409Conflict,
                    ApiError.Create(context, conflict.Message, [new("cropFlexPolicyVersion", conflict.Message)])),
                BusinessRuleException rule => (StatusCodes.Status422UnprocessableEntity, ApiError.Create(context, rule.Message)),
                AccessDeniedException denied => (StatusCodes.Status403Forbidden, ApiError.Create(context, denied.Message)),
                AuthException auth => (StatusCodes.Status401Unauthorized, ApiError.Create(context, auth.Message)),
                SiteVisitMapLinkException map => (StatusCodes.Status400BadRequest, ApiError.Create(context, map.Message)),
                ValidationException validation => (StatusCodes.Status400BadRequest,
                    ApiError.Create(context, (context.Request.Path.Value?.Contains("/online-report/", StringComparison.OrdinalIgnoreCase) == true ||
                        context.Request.Path.Value?.Contains("/field-work/", StringComparison.OrdinalIgnoreCase) == true ||
                        context.Request.Path.StartsWithSegments("/api/admin/inventory/imports/excel"))
                        ? validation.Errors.FirstOrDefault()?.ErrorMessage ?? validation.Message
                        : validation.Errors.FirstOrDefault(error => error.PropertyName is "returnRoute" or "cropFlex" or "rentalTotal")?.ErrorMessage ?? "Dữ liệu chưa hợp lệ.", validation.Errors
                        .Select(x => ValidationField(context, x)).ToArray())),
                BadHttpRequestException request => (request.StatusCode, ApiError.Create(context, "Yêu cầu không hợp lệ.")),
                _ => (StatusCodes.Status500InternalServerError, ApiError.Create(context, "Hệ thống gặp lỗi ngoài dự kiến."))
            };
            if (status == StatusCodes.Status500InternalServerError)
                logger.LogError(exception, "Request failed. TraceId: {TraceId}", context.TraceIdentifier);
            context.Response.StatusCode = status;
            await context.Response.WriteAsJsonAsync(error, context.RequestAborted);
        }
    }

    private static ApiFieldError ValidationField(HttpContext context, FluentValidation.Results.ValidationFailure failure)
    {
        var error = new ApiFieldError(failure.PropertyName, failure.ErrorMessage);
        if (context.Request.Path.Value?.Contains("/online-report/", StringComparison.OrdinalIgnoreCase) != true) return error;
        var parts = failure.PropertyName.Split('.');
        return error with
        {
            Code = "survey_validation",
            Scope = parts[0] switch { "farm" => "Farm", "map" => "Map", "zones" => "Zone", _ => "Report" },
            ZoneKey = parts.Length == 3 && parts[0] == "zones" && Guid.TryParse(parts[1], out var key) ? key : null
        };
    }
}
