using AttendanceSystem.Api.Data;
using AttendanceSystem.Api.Domain;
using AttendanceSystem.Api.Infrastructure;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace AttendanceSystem.Api.Services;

public record AbsentStudentDto(Guid StudentId, string UniversityId, string FullName);
public record ManualCheckInRequest(Guid StudentId);

public class ManualCheckInRequestValidator : AbstractValidator<ManualCheckInRequest>
{
    public ManualCheckInRequestValidator() => RuleFor(x => x.StudentId).NotEmpty();
}

/// <summary>
/// Lets the professor record attendance by hand during a live session (for a student without a phone).
/// The entry uses the classroom position with distance 0, and goes through the same live feed as a phone check-in.
/// </summary>
public class ManualCheckInService(AppDbContext db, ILiveNotifier notifier, TimeProvider time)
{
    private async Task<(int Status, string? Error, ClassSession? Session)> LoadOwnedAsync(Guid professorId, Guid sessionId, CancellationToken ct)
    {
        var session = await db.Sessions.Include(s => s.Course).Include(s => s.Classroom).FirstOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null) return (404, "Session not found.", null);
        if (session.Course.ProfessorId != professorId) return (403, "This is not your session.", null);
        return (200, null, session);
    }

    /// <summary>Enrolled students who have not checked in to this session yet.</summary>
    public async Task<ServiceResult<List<AbsentStudentDto>>> ListAbsentAsync(Guid professorId, Guid sessionId, CancellationToken ct)
    {
        var owned = await LoadOwnedAsync(professorId, sessionId, ct);
        if (owned.Error != null) return Result.Fail<List<AbsentStudentDto>>(owned.Status, owned.Error);
        var session = owned.Session!;

        var checkedIn = db.AttendanceRecords.Where(r => r.SessionId == sessionId).Select(r => r.StudentId);
        var students = await db.Enrollments
            .Where(e => e.CourseId == session.CourseId && !checkedIn.Contains(e.StudentId))
            .Select(e => e.Student).OrderBy(s => s.FullName).ToListAsync(ct);
        return Result.Success(students.Select(s => new AbsentStudentDto(s.Id, s.UniversityId, s.FullName)).ToList());
    }

    public async Task<ServiceResult<LiveEntryDto>> CheckInAsync(Guid professorId, Guid sessionId, Guid studentId, CancellationToken ct)
    {
        var owned = await LoadOwnedAsync(professorId, sessionId, ct);
        if (owned.Error != null) return Result.Fail<LiveEntryDto>(owned.Status, owned.Error);
        var session = owned.Session!;

        if (session.Status != SessionStatus.Active)
            return Result.Fail<LiveEntryDto>(409, "This session has ended.");

        var student = await db.Users.FirstOrDefaultAsync(u => u.Id == studentId && u.Role == UserRole.Student, ct);
        var enrolled = student != null &&
                       await db.Enrollments.AnyAsync(e => e.CourseId == session.CourseId && e.StudentId == studentId, ct);
        if (student is null || !enrolled)
            return Result.Fail<LiveEntryDto>(404, "That student is not enrolled in this course.");

        if (await db.AttendanceRecords.AnyAsync(r => r.SessionId == sessionId && r.StudentId == studentId, ct))
            return Result.Fail<LiveEntryDto>(409, "This student has already checked in.");

        var now = time.GetUtcNow().UtcDateTime;
        var record = new AttendanceRecord
        {
            SessionId = sessionId, StudentId = studentId, CheckedInAt = now,
            Latitude = session.ProfessorLatitude ?? session.Classroom.Latitude,
            Longitude = session.ProfessorLongitude ?? session.Classroom.Longitude,
            DistanceMeters = 0,
            Status = AttendanceRules.DetermineStatus(now, session.StartedAt, session.Course.LateAfterMinutes)
        };
        db.AttendanceRecords.Add(record);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return Result.Fail<LiveEntryDto>(409, "This student has already checked in."); }

        var entry = new LiveEntryDto(student.Id, student.FullName, student.UniversityId, record.CheckedInAt, record.Status.ToString());
        var checkedInCount = await db.AttendanceRecords.CountAsync(r => r.SessionId == sessionId, ct);
        var enrolledCount = await db.Enrollments.CountAsync(e => e.CourseId == session.CourseId, ct);
        await notifier.AttendanceUpdatedAsync(sessionId, entry, checkedInCount, enrolledCount, ct);

        return Result.Success(entry, 201);
    }
}
