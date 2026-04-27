namespace przychodnia.Services;

using System.Data;
using Microsoft.Data.SqlClient;
using przychodnia.DTOs;

public class AppointmentService
{
    private readonly string _connectionString;
 
    public AppointmentService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("not found");
    }
 

    public async Task<List<AppointmentListDto>> GetAppointmentsAsync(string? status, string? patientLastName)
    {
        var results = new List<AppointmentListDto>();
 
        const string sql = """
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;
            """;
 
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
 
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value =
            string.IsNullOrWhiteSpace(status) ? DBNull.Value : status;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 80).Value =
            string.IsNullOrWhiteSpace(patientLastName) ? DBNull.Value : patientLastName;
 
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new AppointmentListDto
            {
                IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status = reader.GetString(reader.GetOrdinal("Status")),
                Reason = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
            });
        }
 
        return results;
    }
    
    public async Task<AppointmentDetailsDto?> GetAppointmentByIdAsync(int idAppointment)
    {
        const string sql = """
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail,
                p.PhoneNumber AS PatientPhone,
                d.FirstName + N' ' + d.LastName AS DoctorFullName,
                d.LicenseNumber AS DoctorLicenseNumber,
                s.Name AS Specialization
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            JOIN dbo.Doctors  d ON d.IdDoctor  = a.IdDoctor
            JOIN dbo.Specializations s ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;
            """;
 
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
 
        await using var command = new SqlCommand(sql, connection);
        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
 
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;
 
        return new AppointmentDetailsDto
        {
            IdAppointment = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            Status = reader.GetString(reader.GetOrdinal("Status")),
            Reason = reader.GetString(reader.GetOrdinal("Reason")),
            InternalNotes = reader.IsDBNull(reader.GetOrdinal("InternalNotes"))
                ? null
                : reader.GetString(reader.GetOrdinal("InternalNotes")),
            CreatedAt = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
            PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
            PatientEmail = reader.GetString(reader.GetOrdinal("PatientEmail")),
            PatientPhone = reader.GetString(reader.GetOrdinal("PatientPhone")),
            DoctorFullName = reader.GetString(reader.GetOrdinal("DoctorFullName")),
            DoctorLicenseNumber = reader.GetString(reader.GetOrdinal("DoctorLicenseNumber")),
            Specialization = reader.GetString(reader.GetOrdinal("Specialization")),
        };
    }
    
    public async Task<(int? NewId, string? Error, bool IsConflict)> CreateAppointmentAsync(
        CreateAppointmentRequestDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return (null, "Reason cannot be empty.", false);
        if (dto.Reason.Length > 250)
            return (null, "Reason cannot exceed 250 characters.", false);
        if (dto.AppointmentDate <= DateTime.UtcNow)
            return (null, "Appointment date must be in the future.", false);
 
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
 
        if (!await EntityIsActiveAsync(connection, "dbo.Patients", "IdPatient", dto.IdPatient))
            return (null, $"Patient {dto.IdPatient} does not exist or is inactive.", false);
 
        if (!await EntityIsActiveAsync(connection, "dbo.Doctors", "IdDoctor", dto.IdDoctor))
            return (null, $"Doctor {dto.IdDoctor} does not exist or is inactive.", false);
 
        if (await DoctorHasConflictAsync(connection, dto.IdDoctor, dto.AppointmentDate, excludeId: null))
            return (null, $"Doctor {dto.IdDoctor} already has a scheduled appointment at that time.", true);
 
        const string insertSql = """
            INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason, InternalNotes)
            OUTPUT INSERTED.IdAppointment
            VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason, NULL);
            """;
 
        await using var cmd = new SqlCommand(insertSql, connection);
        cmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
        cmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
        cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
        cmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;
 
        var newId = (int)(await cmd.ExecuteScalarAsync())!;
        return (newId, null, false);
    }
    
    public async Task<(bool Found, string? Error, bool IsConflict)> UpdateAppointmentAsync(
        int idAppointment, UpdateAppointmentRequestDto dto)
    {
        var validStatuses = new[] { "Scheduled", "Completed", "Cancelled" };
        if (!validStatuses.Contains(dto.Status))
            return (true, $"Status must be one of: {string.Join(", ", validStatuses)}.", false);
 
        if (string.IsNullOrWhiteSpace(dto.Reason))
            return (true, "Reason cannot be empty.", false);
        if (dto.Reason.Length > 250)
            return (true, "Reason cannot exceed 250 characters.", false);
        if (dto.InternalNotes?.Length > 500)
            return (true, "InternalNotes cannot exceed 500 characters.", false);
 
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
 
        var current = await GetCurrentAppointmentStatusAsync(connection, idAppointment);
        if (current is null)
            return (false, null, false);
 
        var (currentStatus, currentDate) = current.Value;
 
        if (currentStatus == "Completed" && dto.AppointmentDate != currentDate)
            return (true, "Cannot reschedule a completed appointment.", false);
 
        if (!await EntityIsActiveAsync(connection, "dbo.Patients", "IdPatient", dto.IdPatient))
            return (true, $"Patient {dto.IdPatient} does not exist or is inactive.", false);
        if (!await EntityIsActiveAsync(connection, "dbo.Doctors", "IdDoctor", dto.IdDoctor))
            return (true, $"Doctor {dto.IdDoctor} does not exist or is inactive.", false);
 
        if (dto.AppointmentDate != currentDate &&
            await DoctorHasConflictAsync(connection, dto.IdDoctor, dto.AppointmentDate, excludeId: idAppointment))
            return (true, $"Doctor {dto.IdDoctor} already has a scheduled appointment at that time.", true);
 
        const string updateSql = """
            UPDATE dbo.Appointments
            SET IdPatient       = @IdPatient,
                IdDoctor        = @IdDoctor,
                AppointmentDate = @AppointmentDate,
                Status          = @Status,
                Reason          = @Reason,
                InternalNotes   = @InternalNotes
            WHERE IdAppointment = @IdAppointment;
            """;
 
        await using var cmd = new SqlCommand(updateSql, connection);
        cmd.Parameters.Add("@IdPatient", SqlDbType.Int).Value = dto.IdPatient;
        cmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = dto.IdDoctor;
        cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = dto.AppointmentDate;
        cmd.Parameters.Add("@Status", SqlDbType.NVarChar, 30).Value = dto.Status;
        cmd.Parameters.Add("@Reason", SqlDbType.NVarChar, 250).Value = dto.Reason;
        cmd.Parameters.Add("@InternalNotes", SqlDbType.NVarChar, 500).Value =
            (object?)dto.InternalNotes ?? DBNull.Value;
        cmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
 
        await cmd.ExecuteNonQueryAsync();
        return (true, null, false);
    }
    
    public async Task<(bool Found, string? Error, bool IsConflict)> DeleteAppointmentAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();
 
        var current = await GetCurrentAppointmentStatusAsync(connection, idAppointment);
        if (current is null)
            return (false, null, false);
 
        if (current.Value.Status == "Completed")
            return (true, "Cannot delete a completed appointment.", true);
 
        const string sql = "DELETE FROM dbo.Appointments WHERE IdAppointment = @IdAppointment;";
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
        await cmd.ExecuteNonQueryAsync();
 
        return (true, null, false);
    }
 
    private static async Task<bool> EntityIsActiveAsync(
        SqlConnection connection, string table, string idColumn, int id)
    {
        var sql = $"SELECT COUNT(1) FROM {table} WHERE {idColumn} = @Id AND IsActive = 1;";
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;
        var count = (int)(await cmd.ExecuteScalarAsync())!;
        return count > 0;
    }
 
    private static async Task<bool> DoctorHasConflictAsync(
        SqlConnection connection, int idDoctor, DateTime appointmentDate, int? excludeId)
    {
        var sql = """
            SELECT COUNT(1)
            FROM dbo.Appointments
            WHERE IdDoctor = @IdDoctor
              AND AppointmentDate = @AppointmentDate
              AND Status = N'Scheduled'
            """;
        if (excludeId.HasValue)
            sql += " AND IdAppointment <> @ExcludeId";
        sql += ";";
 
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add("@IdDoctor", SqlDbType.Int).Value = idDoctor;
        cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value = appointmentDate;
        if (excludeId.HasValue)
            cmd.Parameters.Add("@ExcludeId", SqlDbType.Int).Value = excludeId.Value;
 
        var count = (int)(await cmd.ExecuteScalarAsync())!;
        return count > 0;
    }
 
    private static async Task<(string Status, DateTime Date)?> GetCurrentAppointmentStatusAsync(
        SqlConnection connection, int idAppointment)
    {
        const string sql = """
            SELECT Status, AppointmentDate
            FROM dbo.Appointments
            WHERE IdAppointment = @IdAppointment;
            """;
        await using var cmd = new SqlCommand(sql, connection);
        cmd.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;
        await using var reader = await cmd.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;
 
        return (reader.GetString(0), reader.GetDateTime(1));
    }
}