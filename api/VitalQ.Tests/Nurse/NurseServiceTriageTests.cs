using VitalQ.BusinessLogic.Services;
using VitalQ.Entities.DTOs;
using VitalQ.Entities.Models;
using VitalQ.Tests.Helpers;

namespace VitalQ.Tests.Nurse;

public class NurseServiceTriageTests
{
    [Fact]
    public async Task RecordVitalsAndTriageAsync_SevereHypoxia_AssignsRedAndBaseWeight1000()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var request = new TriageRequest
        {
            SpO2 = 88, // Severe hypoxia (< 90%) -> Red!
            SystolicBp = 120,
            DiastolicBp = 80,
            HeartRate = 80,
            Temperature = 37.0m,
            PainScale = 3,
            IsManualOverride = false
        };

        // Act
        var result = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, request);

        // Assert
        result.Status.Should().Be("Waiting");
        result.TriageLevel.Should().Be("Red");
        result.BaseWeight.Should().Be(1000);
        result.PriorityScore.Should().Be(1000);
        result.TriagedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_ModerateHypoxia_AssignsYellowAndBaseWeight500()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var request = new TriageRequest
        {
            SpO2 = 92, // Borderline (90 - 94%) -> Yellow!
            SystolicBp = 125,
            DiastolicBp = 82,
            HeartRate = 85,
            Temperature = 37.2m,
            PainScale = 4,
            IsManualOverride = false
        };

        // Act
        var result = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, request);

        // Assert
        result.TriageLevel.Should().Be("Yellow");
        result.BaseWeight.Should().Be(500);
        result.PriorityScore.Should().Be(500);
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_StableVitals_AssignsGreenAndBaseWeight100()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var request = new TriageRequest
        {
            SpO2 = 99,
            SystolicBp = 118,
            DiastolicBp = 76,
            HeartRate = 72,
            Temperature = 36.8m,
            PainScale = 2,
            IsManualOverride = false
        };

        // Act
        var result = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, request);

        // Assert
        result.TriageLevel.Should().Be("Green");
        result.BaseWeight.Should().Be(100);
        result.PriorityScore.Should().Be(100);
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_ManualOverrideWithoutReason_ThrowsArgumentException()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var request = new TriageRequest
        {
            SpO2 = 98,
            SystolicBp = 120,
            DiastolicBp = 80,
            HeartRate = 75,
            Temperature = 37.0m,
            PainScale = 1,
            IsManualOverride = true,
            OverrideTriageLevel = "Red",
            OverrideReason = "" // Missing required reason!
        };

        // Act
        var act = async () => await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, request);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*override reason is mandatory*");
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_ValidManualOverride_AppliesOverrideAcuity()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var request = new TriageRequest
        {
            SpO2 = 98,
            SystolicBp = 120,
            DiastolicBp = 80,
            HeartRate = 75,
            Temperature = 37.0m,
            PainScale = 2,
            IsManualOverride = true,
            OverrideTriageLevel = "Red",
            OverrideReason = "Patient presenting with acute diaphoresis and radiating retrosternal chest pain."
        };

        // Act
        var result = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, request);

        // Assert
        result.TriageLevel.Should().Be("Red");
        result.BaseWeight.Should().Be(1000);
        result.PriorityScore.Should().Be(1000);
    }

    [Fact]
    public async Task CancelTokenAsync_BookedStatus_CancelsToken()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);

        // Act
        var cancelled = await service.CancelTokenAsync(token.Id, nurseUser.Id);

        // Assert
        cancelled.Status.Should().Be("Cancelled");
        cancelled.ConsultationNotes.Should().Be("Cancelled at Nursing Desk");
    }

    [Fact]
    public async Task ResolveStationScopeAsync_ActiveGeneralAndDepartmentStations_EnforcesScopeAndFailsClosed()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, _, _, _) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var deptStation = new NursingStation
        {
            Id = Guid.NewGuid(),
            StationName = "Cardiology Desk",
            DepartmentId = dept.Id,
            LocationFloor = "Floor 2",
            IsActive = true
        };
        var floatStation = new NursingStation
        {
            Id = Guid.NewGuid(),
            StationName = "General Reception",
            DepartmentId = null,
            LocationFloor = "Ground",
            IsActive = true
        };
        var inactiveStation = new NursingStation
        {
            Id = Guid.NewGuid(),
            StationName = "Closed Desk",
            DepartmentId = dept.Id,
            LocationFloor = "Floor 3",
            IsActive = false
        };
        await context.NursingStations.AddRangeAsync(deptStation, floatStation, inactiveStation);
        await context.SaveChangesAsync();

        var service = new NurseService(context);

        var (deptAllowed, deptId) = await service.ResolveStationScopeAsync(deptStation.Id);
        deptAllowed.Should().BeTrue();
        deptId.Should().Be(dept.Id);

        var (floatAllowed, floatDeptId) = await service.ResolveStationScopeAsync(floatStation.Id);
        floatAllowed.Should().BeTrue();
        floatDeptId.Should().BeNull();

        var (inactiveAllowed, _) = await service.ResolveStationScopeAsync(inactiveStation.Id);
        inactiveAllowed.Should().BeFalse();

        var (missingAllowed, _) = await service.ResolveStationScopeAsync(Guid.NewGuid());
        missingAllowed.Should().BeFalse();
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_SpO2Decimal94Point5_AssignsYellowAndEnforcesGuards()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.ctas",
            FullName = "Nurse CTAS",
            Role = "Nurse",
            PhoneNumber = "5553334444",
            Password = "pass",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-945",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Booked",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);

        // All-empty vitals rejected
        var emptyAct = () => service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest());
        await emptyAct.Should().ThrowAsync<ArgumentException>();

        // Impossible BP rejected
        var badBpAct = () => service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest { SystolicBp = 80, DiastolicBp = 90 });
        await badBpAct.Should().ThrowAsync<ArgumentException>();

        // Override enabled without level rejected
        var badOverrideAct = () => service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest { IsManualOverride = true, OverrideReason = "Reason" });
        await badOverrideAct.Should().ThrowAsync<ArgumentException>();

        // SpO2 = 94.5 must be Yellow (not Green)
        var res = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest { SpO2 = 94.5m });
        res.TriageLevel.Should().Be("Yellow");
        res.SystolicBp.Should().BeNull();
        res.HeartRate.Should().BeNull();

        // Cannot cancel or triage a Called token
        token.Status = "Called";
        await context.SaveChangesAsync();
        var cancelCalled = () => service.CancelTokenAsync(token.Id, nurseUser.Id, "test");
        await cancelCalled.Should().ThrowAsync<InvalidOperationException>();
        var triageCalled = () => service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest { SpO2 = 98m });
        await triageCalled.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task SearchPatientsAsync_MrnPrefixOnly_ReturnsEmpty()
    {
        using var context = TestDbContextFactory.Create();
        await TestDbContextFactory.SeedTestClinicAsync(context);
        var service = new NurseService(context);

        (await service.SearchPatientsAsync("MRN")).Should().BeEmpty();
        (await service.SearchPatientsAsync("MRN-")).Should().BeEmpty();
    }

    [Fact]
    public async Task CancelTokenAsync_WaitingStatus_TransfersToCasualtyWithCustomReason()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-002",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            BaseWeight = 500,
            PriorityScore = 510,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-5),
            TriagedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);

        // Act
        var cancelled = await service.CancelTokenAsync(token.Id, nurseUser.Id, "Transferred to Casualty / Emergency Ward");

        // Assert
        cancelled.Status.Should().Be("Cancelled");
        cancelled.ConsultationNotes.Should().Be("Cancelled at Nursing Desk: Transferred to Casualty / Emergency Ward");
    }

    [Fact]
    public async Task CancelTokenAsync_CompletedToken_ThrowsInvalidOperationException()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.test",
            FullName = "Nurse Sarah",
            Role = "Nurse",
            PhoneNumber = "5551112222",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(nurseUser);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-003",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Completed",
            BookedAtUtc = DateTime.UtcNow.AddHours(-1),
            CompletedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);

        // Act
        var act = async () => await service.CancelTokenAsync(token.Id, nurseUser.Id);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Cannot cancel a consultation that has already been completed*");
    }

    [Fact]
    public async Task RecordVitalsAndTriageAsync_CodeRedFollowUpWithOverride_PreservesOverrideAndWaitAnchor()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var nurseUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "nurse.red",
            FullName = "Nurse Clara",
            Role = "Nurse",
            PhoneNumber = "5553334444",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var originalTriagedAt = DateTime.UtcNow.AddMinutes(-8);
        var token = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-RED-FU",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            BaseWeight = 1000,
            PriorityScore = 1016,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-10),
            TriagedAtUtc = originalTriagedAt,
            AgingAnchorUtc = originalTriagedAt,
            SkippedAtUtc = DateTime.UtcNow.AddMinutes(-2),
            RowVersion = new byte[] { 1 }
        };
        await context.Users.AddAsync(nurseUser);
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new NurseService(context);
        var result = await service.RecordVitalsAndTriageAsync(token.Id, nurseUser.Id, new TriageRequest
        {
            SpO2 = 98,
            SystolicBp = 120,
            DiastolicBp = 80,
            HeartRate = 75,
            Temperature = 36.8m,
            PainScale = 1,
            IsManualOverride = true,
            OverrideTriageLevel = "Red",
            OverrideReason = "Witnessed chest collapse in lounge"
        });

        result.TriageLevel.Should().Be("Red");
        result.BaseWeight.Should().Be(1000);
        result.PriorityScore.Should().BeGreaterThanOrEqualTo(1016);
        result.TriagedAtUtc.Should().Be(originalTriagedAt);
        result.IsManualOverride.Should().BeTrue();
        result.OverrideTriageLevel.Should().Be("Red");
        result.OverrideReason.Should().Be("Witnessed chest collapse in lounge");
        result.SkippedAtUtc.Should().Be(token.SkippedAtUtc);
    }
}
