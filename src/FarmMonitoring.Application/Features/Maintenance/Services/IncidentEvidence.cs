using System.Buffers.Binary;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Domain.Entities;
using FluentValidation;

namespace FarmMonitoring.Application.Features.TechnicalSupport;

public static class IncidentEvidence
{
    private const int MaxVideoBytes = 10 * 1024 * 1024;
    public static List<EvidenceImage> Decode(EvidenceImageData[]? files)
    {
        if (files is null || !files.Any(f => f?.ContentType == "video/mp4"))
            return EvidenceImages.Decode(files);
        if (files.Length != 1)
            throw new ValidationException("Chọn tối đa 5 ảnh hoặc một video MP4.");
        var data = files[0].DataBase64;
        if (string.IsNullOrEmpty(data) || data.Length > 4 * ((MaxVideoBytes + 2) / 3))
            throw new ValidationException("Video không được vượt quá 10 MiB.");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(data); }
        catch (FormatException) { throw new ValidationException("Dữ liệu video không hợp lệ."); }
        if (bytes.Length > MaxVideoBytes || !IsMp4(bytes))
            throw new ValidationException("Video MP4 không hợp lệ hoặc vượt quá 10 MiB.");
        return [new() { ContentType = "video/mp4", Content = bytes }];
    }

    private static bool IsMp4(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16 || !bytes.Slice(4, 4).SequenceEqual("ftyp"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(bytes) < 16) return false;
        bool metadata = false, media = false;
        while (bytes.Length >= 8)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(bytes);
            if (size < 8 || size > bytes.Length) return false;
            var type = bytes.Slice(4, 4);
            metadata |= size > 8 && type.SequenceEqual("moov"u8);
            media |= size > 8 && type.SequenceEqual("mdat"u8);
            bytes = bytes[(int)size..];
        }
        return bytes.IsEmpty && metadata && media;
    }
}
