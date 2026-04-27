using przychodnia.Services;
using przychodnia.DTOs;

namespace przychodnia.Controllers;

using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/appointments")]
public class AppointmentsController : ControllerBase
{
    private readonly AppointmentService _service;
 
    public AppointmentsController(AppointmentService service)
    {
        _service = service;
    }
 
    [HttpGet]
    public async Task<IActionResult> GetAppointments(
        [FromQuery] string? status,
        [FromQuery] string? patientLastName)
    {
        var appointments = await _service.GetAppointmentsAsync(status, patientLastName);
        return Ok(appointments);
    }
 
    [HttpGet("{idAppointment:int}")]
    public async Task<IActionResult> GetAppointment(int idAppointment)
    {
        var appointment = await _service.GetAppointmentByIdAsync(idAppointment);
        if (appointment is null)
            return NotFound(new ErrorResponseDto { ErrorMessage = $"appointment {idAppointment} not found" });
 
        return Ok(appointment);
    }
 
    [HttpPost]
    public async Task<IActionResult> CreateAppointment([FromBody] CreateAppointmentRequestDto dto)
    {
        var (newId, error, isConflict) = await _service.CreateAppointmentAsync(dto);
 
        if (error is not null)
            return isConflict
                ? Conflict(new ErrorResponseDto { ErrorMessage = error })
                : BadRequest(new ErrorResponseDto { ErrorMessage = error });
 
        return CreatedAtAction(
            nameof(GetAppointment),
            new { idAppointment = newId },
            new { idAppointment = newId });
    }
 
    [HttpPut("{idAppointment:int}")]
    public async Task<IActionResult> UpdateAppointment(
        int idAppointment,
        [FromBody] UpdateAppointmentRequestDto dto)
    {
        var (found, error, isConflict) = await _service.UpdateAppointmentAsync(idAppointment, dto);
 
        if (!found)
            return NotFound(new ErrorResponseDto { ErrorMessage = $"appointment {idAppointment} not found" });
 
        if (error is not null)
            return isConflict
                ? Conflict(new ErrorResponseDto { ErrorMessage = error })
                : BadRequest(new ErrorResponseDto { ErrorMessage = error });
 
        return Ok();
    }
 
    [HttpDelete("{idAppointment:int}")]
    public async Task<IActionResult> DeleteAppointment(int idAppointment)
    {
        var (found, error, isConflict) = await _service.DeleteAppointmentAsync(idAppointment);
 
        if (!found)
            return NotFound(new ErrorResponseDto { ErrorMessage = $"appointment {idAppointment} not found" });
 
        if (error is not null)
            return isConflict
                ? Conflict(new ErrorResponseDto { ErrorMessage = error })
                : BadRequest(new ErrorResponseDto { ErrorMessage = error });
 
        return NoContent();
    }
}