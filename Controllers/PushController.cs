using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Classes;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PushController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IFcmPushService _fcmPush;

        public PushController(AppDbContext context, IFcmPushService fcmPush)
        {
            _context = context;
            _fcmPush = fcmPush;
        }

        public class RegisterTokenDto
        {
            public string FcmToken { get; set; } = string.Empty;
            public int? UserId { get; set; }
            public string? Username { get; set; }
            public bool IsAdmin { get; set; } = false;
            public string? DeviceId { get; set; }
            public string? Platform { get; set; } = "android";
        }

        public class UnregisterTokenDto
        {
            public string FcmToken { get; set; } = string.Empty;
        }

        public class TestPushDto
        {
            public string? Title { get; set; }
            public string? Body { get; set; }
            public int? UserId { get; set; }
        }

        [HttpPost("register")]
        public async Task<IActionResult> RegisterToken([FromBody] RegisterTokenDto dto)
        {
            var token = (dto.FcmToken ?? string.Empty).Trim();
            if (token.Length < 10 || token.Length > 512)
            {
                return BadRequest(new { success = false, message = "Token FCM inválido." });
            }

            int? resolvedUserId = dto.UserId > 0 ? dto.UserId : null;
            string resolvedUsername = (dto.Username ?? string.Empty).Trim();
            bool resolvedIsAdmin = false;

            if (resolvedUserId.HasValue)
            {
                var user = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == resolvedUserId.Value);
                if (user != null)
                {
                    resolvedUsername = user.Username;
                    if (user.IsAdmin || string.Equals(user.Username, "Admin", StringComparison.OrdinalIgnoreCase))
                    {
                        resolvedIsAdmin = true;
                    }
                }
            }

            // Permitir que el panel admin también registre explícitamente su dispositivo admin
            if (dto.IsAdmin && (resolvedIsAdmin || string.Equals(resolvedUsername, "Admin", StringComparison.OrdinalIgnoreCase)))
            {
                resolvedIsAdmin = true;
            }

            var existing = await _context.DevicePushTokens.FirstOrDefaultAsync(t => t.FcmToken == token);
            if (existing != null)
            {
                existing.UserId = resolvedUserId ?? existing.UserId;
                if (!string.IsNullOrWhiteSpace(resolvedUsername)) existing.Username = resolvedUsername;
                existing.IsAdmin = resolvedIsAdmin || existing.IsAdmin;
                if (!string.IsNullOrWhiteSpace(dto.DeviceId)) existing.DeviceId = dto.DeviceId.Trim();
                existing.Platform = string.IsNullOrWhiteSpace(dto.Platform) ? "android" : dto.Platform.Trim().ToLowerInvariant();
                existing.UpdatedAt = DateTime.UtcNow;
            }
            else
            {
                _context.DevicePushTokens.Add(new DevicePushToken
                {
                    FcmToken = token,
                    UserId = resolvedUserId,
                    Username = resolvedUsername,
                    IsAdmin = resolvedIsAdmin,
                    DeviceId = dto.DeviceId?.Trim(),
                    Platform = string.IsNullOrWhiteSpace(dto.Platform) ? "android" : dto.Platform.Trim().ToLowerInvariant(),
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                });
            }

            await _context.SaveChangesAsync();
            return Ok(new { success = true, isAdmin = resolvedIsAdmin, fcmConfigured = _fcmPush.IsConfigured() });
        }

        [HttpPost("unregister")]
        public async Task<IActionResult> UnregisterToken([FromBody] UnregisterTokenDto dto)
        {
            var token = (dto.FcmToken ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(token)) return Ok(new { success = true });

            var existing = await _context.DevicePushTokens.Where(t => t.FcmToken == token).ToListAsync();
            if (existing.Count > 0)
            {
                _context.DevicePushTokens.RemoveRange(existing);
                await _context.SaveChangesAsync();
            }

            return Ok(new { success = true, removed = existing.Count });
        }

        [HttpGet("status")]
        public async Task<IActionResult> GetStatus()
        {
            var total = await _context.DevicePushTokens.CountAsync();
            var admins = await _context.DevicePushTokens.CountAsync(t => t.IsAdmin);
            return Ok(new
            {
                fcmConfigured = _fcmPush.IsConfigured(),
                totalDevices = total,
                adminDevices = admins,
                channelId = FcmPushService.ALERTS_CHANNEL_ID
            });
        }

        [HttpPost("test")]
        public async Task<IActionResult> TestPush([FromBody] TestPushDto? dto)
        {
            if (!AdminSecurity.IsAuthorizedAdmin(Request))
            {
                return StatusCode(403, new
                {
                    success = false,
                    message = "Acceso denegado. Solo el administrador autorizado puede enviar notificaciones de prueba."
                });
            }

            var title = string.IsNullOrWhiteSpace(dto?.Title) ? "🔔 Prueba El Pericón" : dto!.Title!.Trim();
            var body = string.IsNullOrWhiteSpace(dto?.Body)
                ? "¡Tus notificaciones en pantalla bloqueada están funcionando al 100%!"
                : dto!.Body!.Trim();

            int sent;
            if (dto?.UserId is > 0)
            {
                sent = await _fcmPush.SendToUserAsync(dto.UserId.Value, title, body, "TEST", "/desk");
            }
            else
            {
                sent = await _fcmPush.SendToAdminsAsync(title, body, "TEST", "/admin");
            }

            return Ok(new
            {
                success = _fcmPush.IsConfigured(),
                fcmConfigured = _fcmPush.IsConfigured(),
                sent
            });
        }
    }
}
