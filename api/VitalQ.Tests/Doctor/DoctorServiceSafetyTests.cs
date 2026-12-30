using Microsoft.EntityFrameworkCore;
using VitalQ.BusinessLogic.Services;
using VitalQ.Entities.DTOs;
using VitalQ.Entities.Models;
using VitalQ.Tests.Helpers;
using DoctorEntity = VitalQ.Entities.Models.Doctor;

namespace VitalQ.Tests.Doctor;

public class DoctorServiceSafetyTests
{
    [Fact]
    public async Task CompleteConsultationAsync_NotesUnder5Characters_ThrowsArgumentException()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var request = new CompleteConsultationRequest { ConsultationNotes = "Ok" }; // Only 2 chars

        // Act
        var act = async () => await service.CompleteConsultationAsync(token.Id, doctorUser.Id, request);

        // Assert
        await act.Should().ThrowAsync<ArgumentException>()
            .WithMessage("*minimum 5 characters*");
    }

    [Fact]
    public async Task CompleteConsultationAsync_DifferentDoctorCaller_ThrowsUnauthorizedAccessException()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        // Another doctor
        var otherUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "dr.other",
            FullName = "Dr. Other",
            Role = "Doctor",
            PhoneNumber = "4445556666",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var otherDoctor = new VitalQ.Entities.Models.Doctor
        {
            Id = Guid.NewGuid(),
            UserId = otherUser.Id,
            DepartmentId = dept.Id,
            Specialization = "Cardiologist",
            RoomNumber = "202",
            Status = "Available",
            CreatedAtUtc = DateTime.UtcNow
        };
        await context.Users.AddAsync(otherUser);
        await context.Doctors.AddAsync(otherDoctor);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id, // Assigned to Doctor Smith, NOT Other
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var request = new CompleteConsultationRequest { ConsultationNotes = "Patient diagnosed with mild tachycardia. Prescribed rest." };

        // Act: Other doctor tries to complete Smith's token
        var act = async () => await service.CompleteConsultationAsync(token.Id, otherUser.Id, request);

        // Assert
        await act.Should().ThrowAsync<UnauthorizedAccessException>()
            .WithMessage("*only authorized to conclude consultations for your own assigned patients*");
    }

    [Fact]
    public async Task CompleteConsultationAsync_ValidNotesAndAuthorized_CompletesToken()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var request = new CompleteConsultationRequest { ConsultationNotes = "Patient recovered well. Follow up in 2 weeks." };

        // Act
        var result = await service.CompleteConsultationAsync(token.Id, doctorUser.Id, request);

        // Assert
        result.Status.Should().Be("Completed");
        result.ConsultationNotes.Should().Be("Patient recovered well. Follow up in 2 weeks.");
        result.CompletedAtUtc.Should().NotBeNull();

        var updated = await context.QueueTokens.FindAsync(token.Id);
        updated!.Status.Should().Be("Completed");
        updated.CompletedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task CallNextPatientAsync_DoctorHasActivePatientInRoomWithoutNotes_ThrowsInvalidOperationException()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        // Patient 1 already Called and inside room
        var activeToken = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow,
            ConsultationNotes = null // Notes NOT finalized
        };

        // Patient 2 waiting
        var waitingToken = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-002",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 500,
            BaseWeight = 500,
            BookedAtUtc = DateTime.UtcNow
        };

        await context.QueueTokens.AddRangeAsync(activeToken, waitingToken);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act: Doctor attempts to call next while activeToken is still in room
        var act = async () => await service.CallNextPatientAsync(doctor.Id);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*while Token #CARD-001 is currently in Room*");
    }

    [Fact]
    public async Task CallNextPatientAsync_PicksHighestPriorityScoreFirst()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var routineGreenToken = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 150,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-30)
        };

        var urgentYellowToken = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-002",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 520, // Higher priority score
            BaseWeight = 500,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };

        await context.QueueTokens.AddRangeAsync(routineGreenToken, urgentYellowToken);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var called = await service.CallNextPatientAsync(doctor.Id);

        // Assert: Higher priority score (CARD-002) is called first!
        called.Should().NotBeNull();
        called!.TokenNumber.Should().Be("CARD-002");
        called.Status.Should().Be("Called");
    }

    [Fact]
    public async Task SkipPatientAsync_ThreeStrikesProgression_TransitionsToPermanentNoShow()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act & Assert 1: Strike 1
        var strike1 = await service.SkipPatientAsync(token.Id, doctorUser.Id);
        strike1.Status.Should().Be("Skipped");
        strike1.ConsultationNotes.Should().Contain("Call 1 of 3");
        strike1.SkipCount.Should().Be(1);

        // Resummon for call 2
        token.Status = "Called";
        await context.SaveChangesAsync();

        // Act & Assert 2: Strike 2
        var strike2 = await service.SkipPatientAsync(token.Id, doctorUser.Id);
        strike2.Status.Should().Be("Skipped");
        strike2.ConsultationNotes.Should().Contain("Call 2 of 3");
        strike2.SkipCount.Should().Be(2);

        // Resummon for call 3
        token.Status = "Called";
        await context.SaveChangesAsync();

        // Act & Assert 3: Strike 3 -> Permanent No-Show / Expired!
        var strike3 = await service.SkipPatientAsync(token.Id, doctorUser.Id);
        strike3.Status.Should().Be("Expired");
        strike3.ConsultationNotes.Should().Contain("Absent after 3 calls");
        strike3.SkipCount.Should().Be(3);
        strike3.CompletedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task ResummonPatientAsync_CalledPatient_ReturnsToCalledStatus()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow.AddMinutes(-2)
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var resummoned = await service.ResummonPatientAsync(token.Id, doctor.Id);

        // Assert
        resummoned.Should().NotBeNull();
        resummoned!.Status.Should().Be("Called");
        resummoned.TokenNumber.Should().Be("CARD-001");
    }

    [Fact]
    public async Task HasDoctorSeenPatientAsync_ReturnsTrueOnlyForAssignedPatient()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var otherDoctorId = Guid.NewGuid();

        await context.QueueTokens.AddAsync(new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-777",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Completed",
            BookedAtUtc = DateTime.UtcNow
        });
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        (await service.HasDoctorSeenPatientAsync(doctor.Id, patient.Id)).Should().BeTrue();
        (await service.HasDoctorSeenPatientAsync(otherDoctorId, patient.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task RequeuePatientAsync_RedBehindOlderRed_PlacesAtPosition1AndPreservesTriagedAtUtc()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var originalTriaged = DateTime.UtcNow.AddMinutes(-20);

        var olderRed = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-R1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            BaseWeight = 1000,
            PriorityScore = 1020,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-25),
            TriagedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        };
        var skippedRed = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-R2",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Skipped",
            SkipCount = 1,
            BaseWeight = 1000,
            PriorityScore = 1000,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-22),
            TriagedAtUtc = originalTriaged,
            SkippedAtUtc = DateTime.UtcNow.AddMinutes(-2),
            TriageAssessment = new TriageAssessment
            {
                Id = Guid.NewGuid(),
                NurseUserId = doctorUser.Id,
                TriageLevel = "Red",
                SpO2 = 85,
                AssessedAtUtc = originalTriaged
            }
        };
        await context.QueueTokens.AddRangeAsync(olderRed, skippedRed);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var requeued = await service.RequeuePatientAsync(skippedRed.Id, doctorUser.Id);

        requeued.Status.Should().Be("Waiting");
        requeued.PriorityScore.Should().BeGreaterThan(olderRed.PriorityScore);
        requeued.TriagedAtUtc.Should().Be(originalTriaged);
        skippedRed.SkippedAtUtc.Should().BeNull();
        skippedRed.AgingAnchorUtc.Should().NotBeNull();
    }

    [Fact]
    public async Task CompleteConsultationAsync_PreservesAuditTagsAndBlocksWaitingToken()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var waitingToken = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-W1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            BookedAtUtc = DateTime.UtcNow
        };
        await context.QueueTokens.AddAsync(waitingToken);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var waitingAct = () => service.CompleteConsultationAsync(waitingToken.Id, doctorUser.Id, new CompleteConsultationRequest { ConsultationNotes = "Attempting premature completion." });
        await waitingAct.Should().ThrowAsync<InvalidOperationException>();

        waitingToken.Status = "Called";
        waitingToken.SkipCount = 1;
        waitingToken.ConsultationNotes = "[Skipped: Call 1 of 3] [60m+ Wait: Auto-Escalated to Urgent]";
        await context.SaveChangesAsync();

        var completed = await service.CompleteConsultationAsync(waitingToken.Id, doctorUser.Id, new CompleteConsultationRequest { ConsultationNotes = "Prescribed rest and fluids." });
        completed.Status.Should().Be("Completed");
        completed.SkipCount.Should().Be(1);
        completed.ConsultationNotes.Should().Contain("Prescribed rest and fluids.");
        completed.ConsultationNotes.Should().Contain("[Skipped: Call 1 of 3]");
        completed.ConsultationNotes.Should().Contain("[60m+ Wait: Auto-Escalated to Urgent]");
    }

    [Fact]
    public async Task RecalculateQueueScoresWithDoctorsAsync_ReturnsOnlyAffectedDoctors()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var idleDoctorId = Guid.NewGuid();

        await context.QueueTokens.AddAsync(new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-AG1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            BaseWeight = 100,
            PriorityScore = 100,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-15),
            TriagedAtUtc = DateTime.UtcNow.AddMinutes(-10)
        });
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        var affected = await service.RecalculateQueueScoresWithDoctorsAsync();

        affected.Should().ContainSingle().Which.Should().Be(doctor.Id);
        affected.Should().NotContain(idleDoctorId);
    }

    [Fact]
    public async Task RequeuePatientAsync_SkippedPatient_RequeuesBackToWaitingWithStrikePreserved()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Skipped",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow.AddMinutes(-5),
            ConsultationNotes = "[Skipped: Call 1 of 3]"
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var requeued = await service.RequeuePatientAsync(token.Id, doctorUser.Id);

        // Assert
        requeued.Should().NotBeNull();
        requeued.Status.Should().Be("Waiting");
        requeued.SkipCount.Should().Be(1);
    }

    [Fact]
    public async Task RecalculateQueueScoresAsync_WaitingTokens_UpdatesDynamicAgingScores()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            RowVersion = new byte[] { 1, 0, 0, 0 },
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-001",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 100, // Initial base
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-20),
            TriagedAtUtc = DateTime.UtcNow.AddMinutes(-20) // 20 mins wait = 100 + 40 = 140
        };
        await context.QueueTokens.AddAsync(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var hasChanges = await service.RecalculateQueueScoresAsync();

        // Assert
        hasChanges.Should().BeTrue();
        var updated = await context.QueueTokens.FindAsync(token.Id);
        updated!.PriorityScore.Should().Be(140);
    }

    [Fact]
    public async Task GetDashboardStatsAsync_IncludesBookedExpiredAndCancelledCounts()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var now = DateTime.UtcNow;

        context.QueueTokens.AddRange(
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-001", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Booked", BookedAtUtc = now, RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-002", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Waiting", PriorityScore = 500, BaseWeight = 500, BookedAtUtc = now, RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-003", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Expired", BookedAtUtc = now, RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-004", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Cancelled", BookedAtUtc = now, RowVersion = new byte[] { 1 } }
        );
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var stats = await service.GetDashboardStatsAsync(doctor.Id);

        // Assert
        stats.TotalAssignedToday.Should().Be(4);
        stats.BookedCount.Should().Be(1);
        stats.WaitingCount.Should().Be(1);
        stats.ExpiredCount.Should().Be(1);
        stats.CancelledCount.Should().Be(1);
    }

    [Fact]
    public async Task GetMyQueueAsync_IncludesBookedExpiredAndCancelledWithWaitingPositionIntact()
    {
        // Arrange
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var now = DateTime.UtcNow;

        context.QueueTokens.AddRange(
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-001", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Booked", BookedAtUtc = now, RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-002", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Waiting", PriorityScore = 500, BaseWeight = 500, BookedAtUtc = now, RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-003", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Expired", BookedAtUtc = now, ConsultationNotes = "[No-Show: Absent after 3 calls]", RowVersion = new byte[] { 1 } },
            new QueueToken { Id = Guid.NewGuid(), TokenNumber = "CARD-004", PatientId = patient.Id, DepartmentId = dept.Id, DoctorId = doctor.Id, Status = "Completed", BookedAtUtc = now, RowVersion = new byte[] { 1 } }
        );
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        // Act
        var queue = (await service.GetMyQueueAsync(doctor.Id)).ToList();

        // Assert
        queue.Select(q => q.TokenNumber).Should().ContainInOrder("CARD-002", "CARD-001", "CARD-003");
        queue.Should().NotContain(q => q.TokenNumber == "CARD-004");
        queue.First(q => q.TokenNumber == "CARD-002").PatientsAhead.Should().Be(0);
    }

    [Fact]
    public async Task RequeuePatientAsync_DifferentDoctorCaller_ThrowsUnauthorizedAccessException()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var otherUser = new User
        {
            Id = Guid.NewGuid(),
            Username = "dr.other2",
            FullName = "Dr. Other Two",
            Role = "Doctor",
            PhoneNumber = "5556667777",
            Password = "hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        var otherDoctor = new DoctorEntity
        {
            Id = Guid.NewGuid(),
            UserId = otherUser.Id,
            DepartmentId = dept.Id,
            Specialization = "Cardiology",
            RoomNumber = "Room 209",
            Status = "Available",
            CreatedAtUtc = DateTime.UtcNow
        };
        var token = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-SKIP-1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Skipped",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            RowVersion = new byte[] { 1 }
        };
        context.Users.Add(otherUser);
        context.Doctors.Add(otherDoctor);
        context.QueueTokens.Add(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        var act = async () => await service.RequeuePatientAsync(token.Id, otherUser.Id);
        await act.Should().ThrowAsync<UnauthorizedAccessException>();
    }

    [Fact]
    public async Task ResummonPatientAsync_AdminCaller_ReturnsCalledToken()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        doctor.RoomNumber = "Room 201";
        doctorUser.FullName = "Dr. Allen";

        var token = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-ADMIN-1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Called",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow,
            CalledAtUtc = DateTime.UtcNow,
            RowVersion = new byte[] { 1 }
        };
        context.QueueTokens.Add(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);

        var result = await service.ResummonPatientAsync(token.Id, Guid.Empty, isAdmin: true);

        result.Should().NotBeNull();
        result!.NextStepInstruction.Should().Contain("Room 201").And.NotContain("Room Room");
        result.NextStepInstruction.Should().Contain("Dr. Allen").And.NotContain("Dr. Dr.");
    }

    [Fact]
    public async Task RecalculateQueueScoresAsync_EscalatedGreen_UsesMatchingGuardAndDoesNotDuplicateNote()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, _, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);

        var token = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-SLA-1",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 100,
            BaseWeight = 100,
            BookedAtUtc = DateTime.UtcNow.AddMinutes(-90),
            TriagedAtUtc = DateTime.UtcNow.AddMinutes(-70),
            ConsultationNotes = "[60m+ Wait: Auto-Escalated to Urgent]",
            RowVersion = new byte[] { 1 }
        };
        context.QueueTokens.Add(token);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        await service.RecalculateQueueScoresAsync();

        var updated = await context.QueueTokens.FirstAsync(t => t.Id == token.Id);
        updated.BaseWeight.Should().Be(500);
        updated.ConsultationNotes!.Split("Auto-Escalated to Urgent").Length.Should().Be(2);
    }

    [Fact]
    public async Task RequeuePatientAsync_RedWithExistingOlderRed_KeepsPositionOneAfterAgingTick()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var now = DateTime.UtcNow;

        var otherPatient = new VitalQ.Entities.Models.Patient
        {
            Id = Guid.NewGuid(),
            MedicalRecordNumber = "MRN-000099",
            FullName = "Older Red Patient",
            PhoneNumber = "5559990001",
            DateOfBirth = new DateOnly(1980, 1, 1),
            Gender = "Male",
            CreatedAtUtc = now
        };
        var olderRed = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-RED-OLD",
            PatientId = otherPatient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 1020,
            BaseWeight = 1000,
            BookedAtUtc = now.AddMinutes(-15),
            TriagedAtUtc = now.AddMinutes(-10),
            AgingAnchorUtc = now.AddMinutes(-10),
            RowVersion = new byte[] { 1 }
        };
        var skippedRed = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-RED-SKIP",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Skipped",
            PriorityScore = 1000,
            BaseWeight = 1000,
            SkipCount = 1,
            BookedAtUtc = now.AddMinutes(-5),
            TriagedAtUtc = now.AddMinutes(-4),
            SkippedAtUtc = now.AddMinutes(-1),
            TriageAssessment = new TriageAssessment
            {
                Id = Guid.NewGuid(),
                TriageLevel = "Red",
                AssessedAtUtc = now.AddMinutes(-4)
            },
            RowVersion = new byte[] { 1 }
        };
        context.Patients.Add(otherPatient);
        context.QueueTokens.AddRange(olderRed, skippedRed);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        await service.RequeuePatientAsync(skippedRed.Id, doctorUser.Id);
        await service.RecalculateQueueScoresWithDoctorsAsync();

        var refreshedOlder = await context.QueueTokens.FirstAsync(t => t.Id == olderRed.Id);
        var refreshedRequeued = await context.QueueTokens.FirstAsync(t => t.Id == skippedRed.Id);

        refreshedRequeued.PriorityScore.Should().BeGreaterThan(refreshedOlder.PriorityScore);
        refreshedRequeued.AgingAnchorUtc.Should().BeBefore(now.AddMinutes(-10));
    }

    [Fact]
    public async Task RequeuePatientAsync_GreenWithOnlyRedAndYellowWaiting_DoesNotEscalateToYellow()
    {
        using var context = TestDbContextFactory.Create();
        var (dept, doctor, doctorUser, patient) = await TestDbContextFactory.SeedTestClinicAsync(context);
        var now = DateTime.UtcNow;

        var redPatient = new VitalQ.Entities.Models.Patient
        {
            Id = Guid.NewGuid(),
            MedicalRecordNumber = "MRN-000101",
            FullName = "Red Waiting",
            PhoneNumber = "5559990002",
            DateOfBirth = new DateOnly(1975, 5, 5),
            Gender = "Female",
            CreatedAtUtc = now
        };
        var redToken = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-RED-1",
            PatientId = redPatient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Waiting",
            PriorityScore = 1004,
            BaseWeight = 1000,
            BookedAtUtc = now.AddMinutes(-5),
            TriagedAtUtc = now.AddMinutes(-2),
            RowVersion = new byte[] { 1 }
        };
        var skippedGreen = new QueueToken
        {
            Id = Guid.NewGuid(),
            TokenNumber = "CARD-GRN-SKIP",
            PatientId = patient.Id,
            DepartmentId = dept.Id,
            DoctorId = doctor.Id,
            Status = "Skipped",
            PriorityScore = 100,
            BaseWeight = 100,
            SkipCount = 1,
            BookedAtUtc = now.AddMinutes(-6),
            TriagedAtUtc = now.AddMinutes(-5),
            SkippedAtUtc = now.AddMinutes(-1),
            TriageAssessment = new TriageAssessment
            {
                Id = Guid.NewGuid(),
                TriageLevel = "Green",
                AssessedAtUtc = now.AddMinutes(-5)
            },
            RowVersion = new byte[] { 1 }
        };
        context.Patients.Add(redPatient);
        context.QueueTokens.AddRange(redToken, skippedGreen);
        await context.SaveChangesAsync();

        var service = new DoctorService(context);
        await service.RequeuePatientAsync(skippedGreen.Id, doctorUser.Id);
        await service.RecalculateQueueScoresWithDoctorsAsync();

        var refreshedGreen = await context.QueueTokens.FirstAsync(t => t.Id == skippedGreen.Id);
        refreshedGreen.BaseWeight.Should().Be(100);
        refreshedGreen.PriorityScore.Should().Be(100);
        (refreshedGreen.ConsultationNotes ?? string.Empty).Should().NotContain("Auto-Escalated to Urgent");
    }
}
