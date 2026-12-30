using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using VitalQ.BusinessLogic.Common;
using VitalQ.BusinessLogic.Services;
using VitalQ.DataAccess;
using VitalQ.Entities.Models;

namespace VitalQ.Tests.Integration;

/// <summary>
/// Real SQL Server integration tests proving migrations, row-level locking, and ExecuteUpdateAsync
/// against an actual SQL Server engine (local SQL Express or Linux SQL Server 2022 in CI).
/// Automatically no-ops when VITALQ_TEST_SQL_CONNECTION is unset so standard unit tests stay fast everywhere.
/// </summary>
public class SqlServerRealDatabaseTests
{
    private const string EnvVarName = "VITALQ_TEST_SQL_CONNECTION";

    private static string? GetBaseConnectionString()
    {
        var value = Environment.GetEnvironmentVariable(EnvVarName);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string BuildDatabaseConnectionString(string baseConn, string dbName)
    {
        var builder = new SqlConnectionStringBuilder(baseConn)
        {
            InitialCatalog = dbName
        };
        return builder.ConnectionString;
    }

    private static VitalQDbContext CreateSqlContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<VitalQDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new VitalQDbContext(options);
    }

    private static async Task DropDatabaseSafeAsync(string connectionString)
    {
        try
        {
            await using var context = CreateSqlContext(connectionString);
            await context.Database.EnsureDeletedAsync();
        }
        catch
        {
            // Cleanup best effort for temporary CI/dev database
        }
    }

    [Fact]
    public async Task MigrationsAndSeed_ApplyCleanlyAndIdempotentlyOnRealSqlServer()
    {
        var baseConn = GetBaseConnectionString();
        if (baseConn == null) return;

        var dbName = $"VitalQ_Test_{Guid.NewGuid():N}";
        var connStr = BuildDatabaseConnectionString(baseConn, dbName);

        try
        {
            await using var context = CreateSqlContext(connStr);

            // First startup: applies every EF Core migration from scratch and seeds baseline data
            await DbInitializer.InitializeAsync(context);
            var deptCountAfterFirstRun = await context.Departments.AsNoTracking().CountAsync();
            var userCountAfterFirstRun = await context.Users.AsNoTracking().CountAsync();

            deptCountAfterFirstRun.Should().BeGreaterThan(0);
            userCountAfterFirstRun.Should().BeGreaterThan(0);

            // Second startup: must be completely idempotent (zero duplicates, zero data loss)
            await DbInitializer.InitializeAsync(context);
            (await context.Departments.AsNoTracking().CountAsync()).Should().Be(deptCountAfterFirstRun);
            (await context.Users.AsNoTracking().CountAsync()).Should().Be(userCountAfterFirstRun);
        }
        finally
        {
            await DropDatabaseSafeAsync(connStr);
        }
    }

    [Fact]
    public async Task TokenGenerator_ConcurrentCallsOnRealSqlServer_GuaranteesAtomicUniqueSequence()
    {
        var baseConn = GetBaseConnectionString();
        if (baseConn == null) return;

        var dbName = $"VitalQ_Test_{Guid.NewGuid():N}";
        var connStr = BuildDatabaseConnectionString(baseConn, dbName);
        const int concurrentRequests = 20;

        try
        {
            Guid deptId;
            string deptCode;
            await using (var setupContext = CreateSqlContext(connStr))
            {
                await DbInitializer.InitializeAsync(setupContext);
                var dept = await setupContext.Departments.AsNoTracking().FirstAsync();
                deptId = dept.Id;
                deptCode = dept.Code;
            }

            var generatedTokens = new ConcurrentBag<string>();
            var tasks = Enumerable.Range(0, concurrentRequests).Select(async _ =>
            {
                await using var workerContext = CreateSqlContext(connStr);
                var token = await TokenGenerator.GenerateAsync(workerContext, deptId, deptCode);
                generatedTokens.Add(token);
            });

            await Task.WhenAll(tasks);

            generatedTokens.Should().HaveCount(concurrentRequests);
            generatedTokens.Distinct().Should().HaveCount(concurrentRequests);

            var expectedSuffixes = Enumerable.Range(1, concurrentRequests).Select(n => $"-{n:D3}");
            var actualSuffixes = generatedTokens.Select(t => t.Substring(t.LastIndexOf('-')));
            actualSuffixes.Should().BeEquivalentTo(expectedSuffixes);
        }
        finally
        {
            await DropDatabaseSafeAsync(connStr);
        }
    }

    [Fact]
    public async Task ExpireStaleTokensWithDoctorsAsync_RealSqlExecuteUpdate_SparesCalledAndReturnsDoctors()
    {
        var baseConn = GetBaseConnectionString();
        if (baseConn == null) return;

        var dbName = $"VitalQ_Test_{Guid.NewGuid():N}";
        var connStr = BuildDatabaseConnectionString(baseConn, dbName);

        try
        {
            Guid doctorId;
            Guid priorBookedId = Guid.NewGuid();
            Guid priorCalledId = Guid.NewGuid();
            Guid abandonedHoldId = Guid.NewGuid();

            await using (var context = CreateSqlContext(connStr))
            {
                await DbInitializer.InitializeAsync(context);
                var dept = await context.Departments.AsNoTracking().FirstAsync();

                var doctorUser = new User
                {
                    Id = Guid.NewGuid(),
                    Username = "sqltest.doc",
                    FullName = "Dr. SQL Test",
                    Role = "Doctor",
                    PhoneNumber = "5559990022",
                    Password = "TestOnlyPassword1!",
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var doctor = new VitalQ.Entities.Models.Doctor
                {
                    Id = Guid.NewGuid(),
                    UserId = doctorUser.Id,
                    DepartmentId = dept.Id,
                    Specialization = "Cardiology",
                    RoomNumber = "Room 101",
                    Status = "Available",
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Users.Add(doctorUser);
                context.Doctors.Add(doctor);
                doctorId = doctor.Id;

                var patient = new VitalQ.Entities.Models.Patient
                {
                    Id = Guid.NewGuid(),
                    MedicalRecordNumber = "MRN-999001",
                    FullName = "SQL Test Patient",
                    PhoneNumber = "5559990011",
                    DateOfBirth = new DateOnly(1990, 5, 10),
                    Gender = "Male",
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Patients.Add(patient);

                var (todayUtc, _) = ClinicTime.GetTodayUtcRange();
                var now = DateTime.UtcNow;

                context.QueueTokens.AddRange(
                    new QueueToken
                    {
                        Id = priorBookedId,
                        TokenNumber = "SQL-OLD-001",
                        PatientId = patient.Id,
                        DepartmentId = doctor.DepartmentId,
                        DoctorId = doctorId,
                        Status = "Booked",
                        PriorityScore = 0,
                        BaseWeight = 0,
                        BookedAtUtc = todayUtc.AddHours(-3)
                    },
                    new QueueToken
                    {
                        Id = priorCalledId,
                        TokenNumber = "SQL-CALL-001",
                        PatientId = patient.Id,
                        DepartmentId = doctor.DepartmentId,
                        DoctorId = doctorId,
                        Status = "Called",
                        PriorityScore = 1000,
                        BaseWeight = 1000,
                        BookedAtUtc = todayUtc.AddMinutes(-30),
                        CalledAtUtc = todayUtc.AddMinutes(-5)
                    },
                    new QueueToken
                    {
                        Id = abandonedHoldId,
                        TokenNumber = "SQL-HOLD-001",
                        PatientId = patient.Id,
                        DepartmentId = doctor.DepartmentId,
                        DoctorId = doctorId,
                        Status = "Skipped",
                        PriorityScore = 100,
                        BaseWeight = 100,
                        SkipCount = 1,
                        BookedAtUtc = todayUtc.AddMinutes(5),
                        CalledAtUtc = now.AddMinutes(-70),
                        SkippedAtUtc = now.AddMinutes(-65)
                    }
                );
                await context.SaveChangesAsync();

                var service = new DoctorService(context);
                var affectedDoctors = await service.ExpireStaleTokensWithDoctorsAsync();

                affectedDoctors.Should().Contain(doctorId);
            }

            await using (var verifyContext = CreateSqlContext(connStr))
            {
                var priorBooked = await verifyContext.QueueTokens.AsNoTracking().FirstAsync(t => t.Id == priorBookedId);
                var priorCalled = await verifyContext.QueueTokens.AsNoTracking().FirstAsync(t => t.Id == priorCalledId);
                var abandonedHold = await verifyContext.QueueTokens.AsNoTracking().FirstAsync(t => t.Id == abandonedHoldId);

                priorBooked.Status.Should().Be("Expired");
                abandonedHold.Status.Should().Be("Expired");
                priorCalled.Status.Should().Be("Called");
            }
        }
        finally
        {
            await DropDatabaseSafeAsync(connStr);
        }
    }
}
