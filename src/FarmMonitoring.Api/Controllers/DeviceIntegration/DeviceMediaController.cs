using System.Globalization;
using FarmMonitoring.Api.Authorization;
using FarmMonitoring.Api.Contracts;
using FarmMonitoring.Application.Features.DeviceMedia;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FarmMonitoring.Api.Controllers;

[ApiController]
[Route("api/device/missions/{missionId:int}/media")]
[Authorize(AuthenticationSchemes=DeviceAuthenticationHandler.SchemeName)]
public sealed class DeviceMediaController(DeviceMediaService service):ControllerBase
{
    private int Gateway=>int.Parse(User.FindFirst("gateway_id")!.Value,CultureInfo.InvariantCulture);
    [HttpGet("policy")]
    public async Task<IActionResult> Policy(int missionId,CancellationToken ct)=>Ok(ApiResponse<DeviceMediaPolicy>.Ok(await service.Policy(Gateway,missionId,ct)));
    [HttpPost]
    [RequestSizeLimit(16384)]
    public async Task<IActionResult> Create(int missionId,DeviceMediaManifest request,CancellationToken ct)=>Ok(ApiResponse<DeviceMediaView>.Ok(await service.Create(Gateway,missionId,request,ct)));
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int missionId,int id,CancellationToken ct)=>Ok(ApiResponse<DeviceMediaView>.Ok(await service.Get(Gateway,missionId,id,ct)));
    [HttpPatch("{id:int}/content")]
    [RequestSizeLimit(DeviceMediaService.ChunkBytes)]
    public async Task<IActionResult> Append(int missionId,int id,CancellationToken ct)
    {
        if(Request.ContentType!="application/octet-stream" || Request.Headers["Upload-Offset"].Count!=1 || Request.Headers["X-Chunk-SHA256"].Count!=1 ||
            !long.TryParse(Request.Headers["Upload-Offset"],NumberStyles.None,CultureInfo.InvariantCulture,out var offset))
            throw new ValidationException("Cần gửi nội dung nhị phân, vị trí bắt đầu và mã kiểm tra.");
        using var buffer=new MemoryStream(); var block=new byte[81920]; int read;
        while((read=await Request.Body.ReadAsync(block,ct))>0)
        { if(buffer.Length+read>DeviceMediaService.ChunkBytes) throw new ValidationException("Mỗi phần dữ liệu chỉ được tối đa 1 MiB."); await buffer.WriteAsync(block.AsMemory(0,read),ct); }
        return Ok(ApiResponse<DeviceMediaView>.Ok(await service.Append(Gateway,missionId,id,offset,Request.Headers["X-Chunk-SHA256"].ToString(),buffer.ToArray(),ct)));
    }
    [HttpPost("{id:int}/complete")]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> Complete(int missionId,int id,DeviceMediaCompletion request,CancellationToken ct)=>Ok(ApiResponse<DeviceMediaView>.Ok(await service.Complete(Gateway,missionId,id,request,ct)));
}
