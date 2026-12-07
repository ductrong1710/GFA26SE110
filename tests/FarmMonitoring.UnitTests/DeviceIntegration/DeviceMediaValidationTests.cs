using FarmMonitoring.Application.Features.DeviceMedia;
using FluentValidation;

namespace FarmMonitoring.UnitTests;

public sealed class DeviceMediaValidationTests
{
    private static DeviceMediaManifest Valid() => new("clip-1",1,2,"video/mp4",DateTimeOffset.UtcNow.AddSeconds(-5),DateTimeOffset.UtcNow,5,1280,720,"h264",100,new string('a',64));
    [Fact]
    public void Manifest_bounds_and_identity_are_validated_before_storage()
    {
        DeviceMediaService.Validate(Valid());
        foreach (var bad in new[] { Valid() with { TotalBytes=0 },Valid() with { Sha256="bad" },Valid() with { ClientMediaId="../file" },
            Valid() with { ServiceId=0 },Valid() with { DurationSeconds=double.NaN },Valid() with { Width=0 },Valid() with { Codec="h265" },
            Valid() with { EndedAt=DateTimeOffset.UtcNow.AddHours(-1) } })
            Assert.Throws<ValidationException>(()=>DeviceMediaService.Validate(bad));
    }
}
