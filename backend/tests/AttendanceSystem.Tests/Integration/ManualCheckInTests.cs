using System.Net;
using System.Net.Http.Json;
using AttendanceSystem.Api.Services;
using FluentAssertions;

namespace AttendanceSystem.Tests.Integration;

/// <summary>Professor marks a student present by hand during a live session.</summary>
public class ManualCheckInTests : IAsyncLifetime
{
    private readonly Scenario _s = new();
    private HttpClient _prof = null!;
    private SessionDto _session = null!;
    private List<AbsentStudentDto> _absent = null!;

    public async Task InitializeAsync()
    {
        await _s.InitAsync();
        _prof = await _s.LoginAsync("prof@test.dev");
        _session = await _s.StartSessionAsync(_prof);
        _absent = (await _prof.GetFromJsonAsync<List<AbsentStudentDto>>($"/api/sessions/{_session.Id}/absent"))!;
    }

    public Task DisposeAsync() { _s.Dispose(); return Task.CompletedTask; }

    private string Absent => $"/api/sessions/{_session.Id}/absent";
    private string Manual => $"/api/sessions/{_session.Id}/manual-checkin";
    private Guid IdOf(string universityId) => _absent.Single(a => a.UniversityId == universityId).StudentId;

    [Fact]
    public async Task AbsentList_ShowsEnrolledStudents_WhoHaveNotCheckedIn()
    {
        _absent.Select(a => a.UniversityId).Should().BeEquivalentTo(new[] { "S1", "S2" });   // S3 is not enrolled
    }

    [Fact]
    public async Task ManualCheckIn_RecordsStudent_ShowsInLiveView_AndLeavesAbsentList()
    {
        var res = await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        (await res.Content.ReadFromJsonAsync<LiveEntryDto>())!.Status.Should().Be("Present");

        var live = (await _prof.GetFromJsonAsync<LiveSessionDto>($"/api/sessions/{_session.Id}/live"))!;
        live.CheckedIn.Should().Be(1);
        live.Entries.Single().UniversityId.Should().Be("S1");

        (await _prof.GetFromJsonAsync<List<AbsentStudentDto>>(Absent))!.Should().ContainSingle().Which.UniversityId.Should().Be("S2");
    }

    [Fact]
    public async Task ManualCheckIn_AfterTenMinutes_IsMarkedLate()
    {
        _s.Factory.Clock.Advance(TimeSpan.FromMinutes(11));
        var res = await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S2") });
        res.StatusCode.Should().Be(HttpStatusCode.Created);
        (await res.Content.ReadFromJsonAsync<LiveEntryDto>())!.Status.Should().Be("Late");
    }

    [Fact]
    public async Task ManualCheckIn_Twice_Returns409()
    {
        (await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ManualCheckIn_AfterPhoneCheckIn_Returns409()
    {
        var student = await _s.LoginAsync("s1@test.dev");
        var token = await _s.CurrentTokenAsync(_prof, _session.Id);
        (await _s.CheckInAsync(student, _session.Id, token, Scenario.RoomLat, Scenario.RoomLon)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ManualCheckIn_ForUnknownOrNotEnrolledStudent_Returns404()
    {
        (await _prof.PostAsJsonAsync(Manual, new { studentId = Guid.NewGuid() })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ManualCheckIn_OnEndedSession_Returns409()
    {
        (await _prof.PostAsync($"/api/sessions/{_session.Id}/end", null)).EnsureSuccessStatusCode();
        (await _prof.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") })).StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Student_CannotUseManualCheckIn()
    {
        var student = await _s.LoginAsync("s1@test.dev");
        (await student.GetAsync(Absent)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await student.PostAsJsonAsync(Manual, new { studentId = IdOf("S1") })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
