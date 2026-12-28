using AttendanceSystem.Api.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AttendanceSystem.Api.Controllers;

[Authorize(Roles = "Professor")]
[Route("api/sessions/{sessionId:guid}")]
public class ManualCheckInController(ManualCheckInService service) : ApiControllerBase
{
    [HttpGet("absent")]
    public async Task<IActionResult> Absent(Guid sessionId, CancellationToken ct) =>
        From(await service.ListAbsentAsync(CurrentUserId, sessionId, ct));

    [HttpPost("manual-checkin")]
    public async Task<IActionResult> CheckIn(Guid sessionId, ManualCheckInRequest req, [FromServices] IValidator<ManualCheckInRequest> v, CancellationToken ct) =>
        await ValidateAsync(v, req, ct) ?? From(await service.CheckInAsync(CurrentUserId, sessionId, req.StudentId, ct));
}
