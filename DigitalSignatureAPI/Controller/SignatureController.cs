using DigitalSignatureAPI.Data;
using DigitalSignatureAPI.DTOs;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DigitalSignatureAPI.Controller
{
    [ApiController]
    [Route("api/[controller]")]
    public class SignatureController : ControllerBase
    {
        private readonly ApplicationDbContext _context;
        private readonly ILogger<SignatureController> _logger;

        public SignatureController(ApplicationDbContext context, ILogger<SignatureController> logger)
        {
            _context = context;
            _logger = logger;
        }

        [HttpPost("documents")]
        public async Task<IActionResult> GetSignatureStatus([FromBody] SignatureApiRequestDto request)
        {
            // Validamos que el request no sea nulo
            if (request == null || request.DocumentIds == null)
            {
                _logger.LogWarning("POST documents: solicitud con formato inválido.");
                return BadRequest("El formato del request es inválido.");
            }

            // Consultamos la base de datos trayendo la cabecera y sus documentos asociados
            var signatureRequest = await _context.SignatureRequests
            .Include(r => r.Documents)
            .FirstOrDefaultAsync(r => r.RequestId == request.RequestId);

            if (signatureRequest == null)
            {
                _logger.LogWarning("POST documents: no existe la solicitud {RequestId}.", request.RequestId);
                return NotFound($"No se encontró la solicitud con el RequestId: {request.RequestId}");
            }

            // Mapeamos el resultado al DTO de respuesta
            var response = new SignatureApiResponseDto
            {
                RequestId = signatureRequest.RequestId,
                DateCreated = signatureRequest.DateCreated,
                Status = signatureRequest.Status,
                // Filtramos los documentos para devolver solo los solicitados (según TocId)
                Documents = signatureRequest.Documents
                    .Where(doc => request.DocumentIds.Contains(doc.TocId))
                    .Select(doc => new DocumentResponseDto
                    {
                        TocId = doc.TocId,
                        Name = doc.Name ?? string.Empty,
                        FileName = doc.FileName ?? string.Empty,
                        Status = doc.Status,
                        FullPath = doc.FullPath ?? string.Empty,
                        SignedFullPath = doc.SignedFullPath ?? string.Empty
                    }).ToList()
            };

            _logger.LogInformation(
                "POST documents: solicitud {RequestId}, estado {Status}, documentos pedidos {Pedidos}, devueltos {Devueltos}.",
                signatureRequest.RequestId, signatureRequest.Status, request.DocumentIds.Count, response.Documents.Count);

            return Ok(response);
        }

        [HttpPut("document/{tocId}")]
        public async Task<IActionResult> UpdateSignatureDocument(int tocId, [FromBody] UpdateSignatureDocumentDto dto)
        {
            // Un mismo documento puede estar en varias solicitudes (RequestId + TocId es único).
            // Si el cliente envía el RequestId se actualiza la fila de esa solicitud; si no lo envía
            // (cliente anterior) se actualiza la fila más reciente de ese documento.
            var consulta = _context.SignatureRequestDocuments.Where(d => d.TocId == tocId);

            if (dto != null && dto.RequestId.HasValue && dto.RequestId.Value != Guid.Empty)
                consulta = consulta.Where(d => d.RequestId == dto.RequestId.Value);

            var document = await consulta.OrderByDescending(d => d.Id).FirstOrDefaultAsync();

            if (document == null)
            {
                _logger.LogWarning("PUT document/{TocId}: no se encontró la fila (RequestId recibido: {RequestId}).",
                    tocId, dto?.RequestId);
                return NotFound(new { message = "El documento con el ID especificado no existe." });
            }

            var estadoAnterior = document.Status;

            // Actualizar únicamente los campos requeridos
            //document.SignedFileName = dto.SignedFileName;
            document.SignedFullPath = dto.SignedFullPath;
            document.Status = dto.Status;
            document.ErrorCode = dto.ErrorCode;
            document.ErrorMessage = dto.ErrorMessage;
            document.SignatureResult = dto.SignatureResult;

            // Asignar la fecha y hora actual a DateUpdated
            document.DateUpdated = DateTime.Now;

            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(ex, "PUT document/{TocId}: error al guardar (solicitud {RequestId}, estado recibido {Status}).",
                    tocId, document.RequestId, dto.Status);
                return StatusCode(500, new { message = "Error al actualizar la base de datos.", error = ex.Message });
            }

            _logger.LogInformation(
                "PUT document/{TocId}: solicitud {RequestId}, fila {Id}, estado {EstadoAnterior} -> {Status}, código de error {ErrorCode}, RequestId enviado por el cliente: {ConRequestId}.",
                tocId, document.RequestId, document.Id, estadoAnterior, document.Status, document.ErrorCode ?? "ninguno",
                dto.RequestId.HasValue && dto.RequestId.Value != Guid.Empty ? "sí" : "no");

            return Ok(new { message = "Documento actualizado exitosamente.", data = document });
        }
    }
}
