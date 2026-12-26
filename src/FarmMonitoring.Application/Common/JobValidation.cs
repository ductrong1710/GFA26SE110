using FluentValidation;

namespace FarmMonitoring.Application.Common;

internal static class JobValidation
{
    private static bool ValidRevision(int revision) => revision is > 0 and < int.MaxValue;

    public static void RequireRevision(int revision)
    {
        if (!ValidRevision(revision))
            throw new ValidationException("Số phiên bản dự kiến không hợp lệ.");
    }

    public static void RequireReportDecision(int revision, int reportId, string? note)
    {
        if (!ValidRevision(revision) || reportId <= 0 || string.IsNullOrWhiteSpace(note) || note.Length > 2000)
            throw new ValidationException("Cần phiên bản hợp lệ, mã báo cáo và ghi chú tối đa 2.000 ký tự.");
    }
}
