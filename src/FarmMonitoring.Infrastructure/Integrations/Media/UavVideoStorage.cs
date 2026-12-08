using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using FarmMonitoring.Application.Common;
using FarmMonitoring.Application.Features.UavServices;
using FarmMonitoring.Application.Interfaces;
using FluentValidation;

namespace FarmMonitoring.Infrastructure;

public sealed class UavVideoSettings
{
    public string Root { get; set; } = "App_Data/uav-videos";
    public string FfprobePath { get; set; } = "ffprobe";
    public long MaxBytes { get; set; } = 100 * 1024 * 1024;
    public int RetentionDays { get; set; } = 30;
    public int ProbeTimeoutSeconds { get; set; } = 120;
}

// Private storage: never mount this directory under static files. Back it up with the database.
public sealed class UavVideoStorage(UavVideoSettings settings) : IUavVideoStorage
{
    private static ValidationException Invalid(string message) => new([new FluentValidation.Results.ValidationFailure("file",message)]);
    public int RetentionDays => settings.RetentionDays;
    private string PathFor(string key)
    {
        if (key.Length != 36 || !key.EndsWith(".mp4",StringComparison.Ordinal) || key[..32].Any(c => !Uri.IsHexDigit(c))) throw new NotFoundException("Không tìm thấy video.");
        return Path.Combine(Path.GetFullPath(settings.Root),key);
    }
    public async Task<StoredUavVideo> SaveAsync(Stream input,long declaredBytes,CancellationToken ct)
    {
        if (declaredBytes <= 0 || declaredBytes > settings.MaxBytes) throw Invalid($"Tệp MP4 phải có dung lượng từ 1 đến {settings.MaxBytes} byte.");
        Directory.CreateDirectory(Path.GetFullPath(settings.Root));
        var key = Guid.NewGuid().ToString("N") + ".mp4"; var path = PathFor(key);
        try
        {
            await using (var output = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
            {
                var buffer = new byte[81920]; long total = 0; int count;
                while ((count = await input.ReadAsync(buffer,ct)) > 0)
                {
                    total += count;
                    if (total > declaredBytes || total > settings.MaxBytes) throw Invalid("Dữ liệu tải lên vượt quá kích thước đã khai báo.");
                    await output.WriteAsync(buffer.AsMemory(0,count),ct);
                }
                if (total != declaredBytes) throw Invalid("Dữ liệu tải lên chưa đầy đủ.");
            }
            await using (var file = File.OpenRead(path))
            {
                var header = new byte[12];
                if (await file.ReadAsync(header,ct) != 12 || !header.AsSpan(4,4).SequenceEqual("ftyp"u8)) throw Invalid("Tệp không có định dạng MP4.");
            }
            var duration = await Probe(path,ct);
            return new(key,declaredBytes,duration);
        }
        catch { File.Delete(path); throw; }
    }
    private async Task<double> Probe(string path,CancellationToken ct)
    {
        var start = new ProcessStartInfo(settings.FfprobePath) { UseShellExecute = false,CreateNoWindow = true,RedirectStandardOutput = true,RedirectStandardError = true };
        foreach (var arg in new[] { "-v","error","-protocol_whitelist","file","-enable_drefs","0","-threads","1","-count_frames","-show_entries","format=format_name,duration:stream=codec_type,codec_name,nb_read_frames","-of","json",path }) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (Win32Exception) { throw new BusinessRuleException("Chưa thể kiểm tra video. Vui lòng kiểm tra cấu hình công cụ đọc video và thử lại."); }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(settings.ProbeTimeoutSeconds));
        // Drain both pipes while probing; diagnostics are never returned to the client.
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token); var errors = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0 || !string.IsNullOrWhiteSpace(await errors)) throw Invalid("Tệp MP4 bị hỏng hoặc chưa đầy đủ.");
            using var json = JsonDocument.Parse(await output);
            var root = json.RootElement;
            if (!root.GetProperty("format").GetProperty("format_name").GetString()!.Split(',').Contains("mp4") ||
                !double.TryParse(root.GetProperty("format").GetProperty("duration").GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var seconds) || !double.IsFinite(seconds) || seconds <= 0 ||
                !root.GetProperty("streams").EnumerateArray().Any(x => x.GetProperty("codec_type").GetString() == "video" && x.GetProperty("codec_name").GetString() == "h264" && x.TryGetProperty("nb_read_frames",out var frames) && long.TryParse(frames.GetString(),out var count) && count > 0))
                throw Invalid("Vui lòng tải lên video MP4 H.264 hoàn chỉnh.");
            return seconds;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw Invalid("Kiểm tra video quá thời gian chờ. Vui lòng thử tệp MP4 nhỏ hơn."); }
        catch (JsonException) { throw Invalid("Thông tin mô tả MP4 không hợp lệ."); }
        catch (KeyNotFoundException) { throw Invalid("Tệp MP4 không có luồng video hợp lệ."); }
        finally { if (!process.HasExited) { process.Kill(true); await process.WaitForExitAsync(CancellationToken.None); } }
    }
    public Stream Open(string key)
    {
        var path = PathFor(key);
        if (!File.Exists(path)) throw new NotFoundException("Tệp video không khả dụng.");
        return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,81920,true);
    }
    public void Delete(string key) => File.Delete(PathFor(key));
}
