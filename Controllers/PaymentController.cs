using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Hubs;
using PericonAPI.Classes;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PaymentController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly IWebHostEnvironment _env;
        private readonly INotificationService _notificationService;
        private readonly ITesoroPagosService _tesoroPagosService;
        private readonly IFcmPushService _fcmPush;
        private readonly IHubContext<MessagingHub> _hubContext;

        public PaymentController(AppDbContext context, IWebHostEnvironment env, INotificationService notificationService, ITesoroPagosService tesoroPagosService, IFcmPushService fcmPush, IHubContext<MessagingHub> hubContext)
        {
            _context = context;
            _env = env;
            _notificationService = notificationService;
            _tesoroPagosService = tesoroPagosService;
            _fcmPush = fcmPush;
            _hubContext = hubContext;
        }

        public const decimal MIN_RECHARGE_BS = 1m;

        [HttpPost("report")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> ReportPayment([FromForm] PaymentReportFormDto dto)
        {
            if (dto.AmountBs <= 0)
            {
                return BadRequest(new { message = "El monto de recarga debe ser un número positivo mayor a 0." });
            }

            if (dto.AmountBs < MIN_RECHARGE_BS)
            {
                return BadRequest(new { message = $"El monto mínimo de recarga es de {MIN_RECHARGE_BS:N0} Bs. ({MIN_RECHARGE_BS:N0} moneda)." });
            }

            var cleanRef = (dto.Reference ?? "").Trim();
            if (string.IsNullOrWhiteSpace(cleanRef) || cleanRef.Length < 4)
            {
                return BadRequest(new { message = "Debes ingresar el número de referencia del pago (al menos 4 dígitos)." });
            }

            using var _userLock = await UserConcurrencyLock.AcquireAsync(dto.UserId);
            using var _refLock = await UserConcurrencyLock.AcquireKeyAsync($"ref_{cleanRef}");

            var duplicateRef = await _context.PaymentRecharges
                .FirstOrDefaultAsync(r => r.Reference == cleanRef && r.Status != "RECHAZADO");

            if (duplicateRef != null)
            {
                if (duplicateRef.Status == "APROBADO")
                {
                    return BadRequest(new { message = "Esta referencia de pago móvil ya fue aprobada y acreditada anteriormente. No se puede reutilizar." });
                }
                else
                {
                    return BadRequest(new { message = "Ya tienes una solicitud de recarga pendiente con esta misma referencia. Por favor espera su revisión por el administrador." });
                }
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (!string.IsNullOrWhiteSpace(dto.Username) && 
                !string.Equals(user.Username, dto.Username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = $"Conflicto de sesión: Tu dispositivo intentó enviar el ID de '{user.Username}', pero tu usuario activo es '{dto.Username}'. Por favor refresca la página e inicia sesión nuevamente." });
            }

            if (!user.IsActive)
            {
                return BadRequest(new { message = "Esta cuenta de usuario se encuentra suspendida o inactiva." });
            }

            string receiptUrl = "";
            string? receiptBase64 = null;

            if (dto.ReceiptImage != null && dto.ReceiptImage.Length > 0)
            {
                try
                {
                    using (var ms = new MemoryStream())
                    {
                        await dto.ReceiptImage.CopyToAsync(ms);
                        var bytes = ms.ToArray();
                        var mime = dto.ReceiptImage.ContentType ?? "image/jpeg";
                        receiptBase64 = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                    }
                }
                catch { }

                try
                {
                    var uploadsFolder = Path.Combine(_env.ContentRootPath, "wwwroot", "uploads", "receipts");
                    if (!Directory.Exists(uploadsFolder))
                    {
                        Directory.CreateDirectory(uploadsFolder);
                    }

                    if (dto.ReceiptImage.Length > 10 * 1024 * 1024)
                    {
                        return BadRequest(new { message = "La imagen del comprobante no puede superar los 10 MB." });
                    }
                    var ext = Path.GetExtension(dto.ReceiptImage.FileName)?.ToLowerInvariant() ?? ".jpg";
                    var allowedExts = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif" };
                    if (!allowedExts.Contains(ext))
                    {
                        return BadRequest(new { message = "Formato de archivo no permitido. Sube únicamente una imagen (.jpg, .png o .webp)." });
                    }
                    var uniqueFileName = $"{Guid.NewGuid():N}{ext}";
                    var filePath = Path.Combine(uploadsFolder, uniqueFileName);

                    using (var stream = new FileStream(filePath, FileMode.Create))
                    {
                        await dto.ReceiptImage.CopyToAsync(stream);
                    }

                    receiptUrl = $"/uploads/receipts/{uniqueFileName}";
                }
                catch { }
            }

            var recharge = new PaymentRecharge
            {
                UserId = dto.UserId,
                AmountBs = dto.AmountBs,
                CoinsAmount = (int)Math.Floor(dto.AmountBs), // 1 Bs = 1 moneda
                Reference = dto.Reference.Trim(),
                ReceiptImageUrl = receiptUrl,
                ReceiptBase64 = receiptBase64,
                Status = "PENDIENTE",
                CreatedAt = VenezuelaTime.Now
            };

            _context.PaymentRecharges.Add(recharge);
            await _context.SaveChangesAsync();

            // Asignar ruta de visualización directa y garantizada por la API
            recharge.ReceiptImageUrl = $"/api/payment/receipt/{recharge.Id}";
            await _context.SaveChangesAsync();

            // Intentar validación automática inmediata con Banco del Tesoro (Caja 03)
            bool isAutoApproved = false;
            string? bankMsg = null;
            try
            {
                var valResult = await _tesoroPagosService.ValidatePaymentAsync(
                    recharge.AmountBs,
                    dto.OriginBank,
                    dto.OriginPhone,
                    recharge.Reference
                );
                bankMsg = valResult.Message;

                if (valResult.Approved)
                {
                    isAutoApproved = true;
                    recharge.Status = "APROBADO";
                    recharge.ProcessedAt = VenezuelaTime.Now;
                    recharge.AdminNotes = "Aprobado automáticamente por integración Tesoro Pagos (Caja 03)";
                    user.Coins += recharge.CoinsAmount;
                    await _context.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Tesoro Auto-Validation Error] {ex.Message}");
                bankMsg = ex.Message;
            }

            _ = _notificationService.SendRechargeNotificationAsync(
                user.Username,
                recharge.AmountBs,
                recharge.CoinsAmount,
                recharge.Reference,
                recharge.ReceiptImageUrl,
                isAutoApproved,
                bankMsg
            );

            _ = _fcmPush.SendToAdminsAsync(
                isAutoApproved
                    ? $"✅ Recarga auto-aprobada · Bs. {recharge.AmountBs:N2}"
                    : $"💰 Nueva recarga pendiente · Bs. {recharge.AmountBs:N2}",
                $"{user.Username} reportó Ref: {recharge.Reference} ({recharge.CoinsAmount:N0} monedas).",
                "RECHARGE",
                "/admin",
                recharge.Id
            );

            if (isAutoApproved)
            {
                _ = _fcmPush.SendToUserAsync(
                    user.Id,
                    "✅ ¡Recarga acreditada!",
                    $"Se acreditaron {recharge.CoinsAmount:N0} monedas a tu cuenta al instante.",
                    "RECHARGE_APPROVED",
                    "/desk",
                    recharge.Id
                );
            }

            var rechargeAlertTs = DateTime.UtcNow.ToString("o");
            _ = _hubContext.Clients.Group("Admins").SendAsync("ReceiveAdminAlert", new
            {
                id = recharge.Id,
                type = "RECHARGE",
                username = user.Username,
                amountBs = recharge.AmountBs,
                coins = recharge.CoinsAmount,
                reference = recharge.Reference,
                status = recharge.Status,
                isAutoApproved = isAutoApproved,
                timestamp = rechargeAlertTs
            });
            _ = _hubContext.Clients.All.SendAsync("AdminSentinelPing", new
            {
                id = recharge.Id,
                type = "RECHARGE",
                username = user.Username,
                amountBs = recharge.AmountBs,
                coins = recharge.CoinsAmount,
                status = recharge.Status,
                isAutoApproved = isAutoApproved,
                timestamp = rechargeAlertTs
            });

            if (isAutoApproved)
            {
                return Ok(new
                {
                    id = recharge.Id,
                    amountBs = recharge.AmountBs,
                    coinsAmount = recharge.CoinsAmount,
                    reference = recharge.Reference,
                    status = recharge.Status,
                    isAutoApproved = true,
                    receiptUrl = recharge.ReceiptImageUrl,
                    createdAt = recharge.CreatedAt,
                    userNewCoins = user.Coins,
                    message = $"¡Pago verificado automáticamente por Banco del Tesoro! Se te han acreditado {recharge.CoinsAmount} monedas al instante."
                });
            }

            return Ok(new
            {
                id = recharge.Id,
                amountBs = recharge.AmountBs,
                coinsAmount = recharge.CoinsAmount,
                reference = recharge.Reference,
                status = recharge.Status,
                isAutoApproved = false,
                receiptUrl = recharge.ReceiptImageUrl,
                createdAt = recharge.CreatedAt,
                message = $"¡Comprobante de {recharge.CoinsAmount} monedas recibido! Tu pago está pendiente de aprobación por el administrador."
            });
        }

        [HttpPost("report-json")]
        public async Task<IActionResult> ReportPaymentJson([FromBody] PaymentReportJsonDto dto)
        {
            if (dto.AmountBs <= 0)
            {
                return BadRequest(new { message = "El monto de recarga debe ser un número positivo mayor a 0." });
            }

            if (dto.AmountBs < MIN_RECHARGE_BS)
            {
                return BadRequest(new { message = $"El monto mínimo de recarga es de {MIN_RECHARGE_BS:N0} Bs. ({MIN_RECHARGE_BS:N0} moneda)." });
            }

            var cleanRef = (dto.Reference ?? "").Trim();
            if (string.IsNullOrWhiteSpace(cleanRef) || cleanRef.Length < 4)
            {
                return BadRequest(new { message = "Debes ingresar el número de referencia del pago (al menos 4 dígitos)." });
            }

            using var _userLock = await UserConcurrencyLock.AcquireAsync(dto.UserId);
            using var _refLock = await UserConcurrencyLock.AcquireKeyAsync($"ref_{cleanRef}");

            var duplicateRef = await _context.PaymentRecharges
                .FirstOrDefaultAsync(r => r.Reference == cleanRef && r.Status != "RECHAZADO");

            if (duplicateRef != null)
            {
                if (duplicateRef.Status == "APROBADO")
                {
                    return BadRequest(new { message = "Esta referencia de pago móvil ya fue aprobada y acreditada anteriormente. No se puede reutilizar." });
                }
                else
                {
                    return BadRequest(new { message = "Ya tienes una solicitud de recarga pendiente con esta misma referencia. Por favor espera su revisión por el administrador." });
                }
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (!string.IsNullOrWhiteSpace(dto.Username) && 
                !string.Equals(user.Username, dto.Username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = $"Conflicto de sesión: Tu dispositivo intentó enviar el ID de '{user.Username}', pero tu usuario activo es '{dto.Username}'. Por favor refresca la página e inicia sesión nuevamente." });
            }

            if (!user.IsActive)
            {
                return BadRequest(new { message = "Esta cuenta de usuario se encuentra suspendida o inactiva." });
            }

            string receiptUrl = "";
            string? receiptBase64 = null;

            if (!string.IsNullOrWhiteSpace(dto.Base64Image))
            {
                receiptBase64 = dto.Base64Image.Trim();
                try
                {
                    var uploadsFolder = Path.Combine(_env.ContentRootPath, "wwwroot", "uploads", "receipts");
                    if (!Directory.Exists(uploadsFolder))
                    {
                        Directory.CreateDirectory(uploadsFolder);
                    }

                    var rawBase64 = receiptBase64;
                    var ext = ".jpg";
                    if (rawBase64.Contains(";base64,"))
                    {
                        var parts = rawBase64.Split(";base64,");
                        if (parts[0].Contains("png")) ext = ".png";
                        else if (parts[0].Contains("webp")) ext = ".webp";
                        rawBase64 = parts[1];
                    }

                    var imageBytes = Convert.FromBase64String(rawBase64);
                    var uniqueFileName = $"{Guid.NewGuid():N}{ext}";
                    var filePath = Path.Combine(uploadsFolder, uniqueFileName);

                    await System.IO.File.WriteAllBytesAsync(filePath, imageBytes);
                    receiptUrl = $"/uploads/receipts/{uniqueFileName}";
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Error saving backup file to disk: " + ex.Message);
                }
            }

            var recharge = new PaymentRecharge
            {
                UserId = dto.UserId,
                AmountBs = dto.AmountBs,
                CoinsAmount = (int)Math.Floor(dto.AmountBs),
                Reference = dto.Reference.Trim(),
                ReceiptImageUrl = receiptUrl,
                ReceiptBase64 = receiptBase64,
                Status = "PENDIENTE",
                CreatedAt = VenezuelaTime.Now
            };

            _context.PaymentRecharges.Add(recharge);
            await _context.SaveChangesAsync();

            // Asignar ruta de visualización directa garantizada por la API
            recharge.ReceiptImageUrl = $"/api/payment/receipt/{recharge.Id}";
            await _context.SaveChangesAsync();

            // Intentar validación automática inmediata con Banco del Tesoro (Caja 03)
            bool isAutoApproved = false;
            string? bankMsg = null;
            try
            {
                var valResult = await _tesoroPagosService.ValidatePaymentAsync(
                    recharge.AmountBs,
                    dto.OriginBank,
                    dto.OriginPhone,
                    recharge.Reference
                );
                bankMsg = valResult.Message;

                if (valResult.Approved)
                {
                    isAutoApproved = true;
                    recharge.Status = "APROBADO";
                    recharge.ProcessedAt = VenezuelaTime.Now;
                    recharge.AdminNotes = "Aprobado automáticamente por integración Tesoro Pagos (Caja 03)";
                    user.Coins += recharge.CoinsAmount;
                    await _context.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Tesoro Auto-Validation Error JSON] {ex.Message}");
                bankMsg = ex.Message;
            }

            _ = _notificationService.SendRechargeNotificationAsync(
                user.Username,
                recharge.AmountBs,
                recharge.CoinsAmount,
                recharge.Reference,
                recharge.ReceiptImageUrl,
                isAutoApproved,
                bankMsg
            );

            _ = _fcmPush.SendToAdminsAsync(
                isAutoApproved
                    ? $"✅ Recarga auto-aprobada · Bs. {recharge.AmountBs:N2}"
                    : $"💰 Nueva recarga pendiente · Bs. {recharge.AmountBs:N2}",
                $"{user.Username} reportó Ref: {recharge.Reference} ({recharge.CoinsAmount:N0} monedas).",
                "RECHARGE",
                "/admin",
                recharge.Id
            );

            if (isAutoApproved)
            {
                _ = _fcmPush.SendToUserAsync(
                    user.Id,
                    "✅ ¡Recarga acreditada!",
                    $"Se acreditaron {recharge.CoinsAmount:N0} monedas a tu cuenta al instante.",
                    "RECHARGE_APPROVED",
                    "/desk",
                    recharge.Id
                );
            }

            var rechargeAlertTs = DateTime.UtcNow.ToString("o");
            _ = _hubContext.Clients.Group("Admins").SendAsync("ReceiveAdminAlert", new
            {
                id = recharge.Id,
                type = "RECHARGE",
                username = user.Username,
                amountBs = recharge.AmountBs,
                coins = recharge.CoinsAmount,
                reference = recharge.Reference,
                status = recharge.Status,
                isAutoApproved = isAutoApproved,
                timestamp = rechargeAlertTs
            });
            _ = _hubContext.Clients.All.SendAsync("AdminSentinelPing", new
            {
                id = recharge.Id,
                type = "RECHARGE",
                username = user.Username,
                amountBs = recharge.AmountBs,
                coins = recharge.CoinsAmount,
                status = recharge.Status,
                isAutoApproved = isAutoApproved,
                timestamp = rechargeAlertTs
            });

            if (isAutoApproved)
            {
                return Ok(new
                {
                    id = recharge.Id,
                    amountBs = recharge.AmountBs,
                    coinsAmount = recharge.CoinsAmount,
                    reference = recharge.Reference,
                    status = recharge.Status,
                    isAutoApproved = true,
                    receiptUrl = recharge.ReceiptImageUrl,
                    createdAt = recharge.CreatedAt,
                    userNewCoins = user.Coins,
                    message = $"¡Pago verificado automáticamente por Banco del Tesoro! Se te han acreditado {recharge.CoinsAmount} monedas al instante."
                });
            }

            return Ok(new
            {
                id = recharge.Id,
                amountBs = recharge.AmountBs,
                coinsAmount = recharge.CoinsAmount,
                reference = recharge.Reference,
                status = recharge.Status,
                isAutoApproved = false,
                receiptUrl = recharge.ReceiptImageUrl,
                createdAt = recharge.CreatedAt,
                message = $"¡Comprobante de {recharge.CoinsAmount} monedas recibido! Tu pago está pendiente de aprobación por el administrador."
            });
        }

        [HttpGet("receipt/{id}")]
        [ResponseCache(Duration = 3600, Location = ResponseCacheLocation.Any)]
        public async Task<IActionResult> GetReceiptImage(int id)
        {
            var recharge = await _context.PaymentRecharges.FindAsync(id);
            if (recharge == null)
            {
                return NotFound(new { message = "Comprobante no encontrado." });
            }

            // 1. Servir desde Base64 guardado en base de datos (100% persistente y a prueba de reinicios en Railway)
            if (!string.IsNullOrWhiteSpace(recharge.ReceiptBase64))
            {
                try
                {
                    var raw = recharge.ReceiptBase64.Trim();
                    var contentType = "image/jpeg";
                    if (raw.StartsWith("data:"))
                    {
                        var semi = raw.IndexOf(';');
                        if (semi > 5)
                        {
                            contentType = raw.Substring(5, semi - 5);
                        }
                        var comma = raw.IndexOf(',');
                        if (comma >= 0)
                        {
                            raw = raw.Substring(comma + 1);
                        }
                    }
                    var bytes = Convert.FromBase64String(raw);
                    return File(bytes, contentType);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Receipt Error] recharge #{id}: {ex.Message}");
                }
            }

            // 2. Si es URL externa completa
            if (!string.IsNullOrWhiteSpace(recharge.ReceiptImageUrl) &&
                (recharge.ReceiptImageUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 recharge.ReceiptImageUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
            {
                return Redirect(recharge.ReceiptImageUrl);
            }

            // 3. Si hay archivo en disco físico (respaldo local)
            if (!string.IsNullOrWhiteSpace(recharge.ReceiptImageUrl))
            {
                var clean = recharge.ReceiptImageUrl.TrimStart('/', '\\');
                var filePath = Path.Combine(_env.ContentRootPath, "wwwroot", clean);
                if (System.IO.File.Exists(filePath))
                {
                    var ext = Path.GetExtension(filePath).ToLowerInvariant();
                    var mime = ext == ".png" ? "image/png" : ext == ".webp" ? "image/webp" : "image/jpeg";
                    var bytes = await System.IO.File.ReadAllBytesAsync(filePath);
                    return File(bytes, mime);
                }
            }

            return NotFound(new { message = "La imagen del comprobante no está disponible." });
        }

        [HttpGet("user/{userId}")]
        public async Task<IActionResult> GetUserRecharges(int userId)
        {
            var list = await _context.PaymentRecharges
                .Where(r => r.UserId == userId)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new
                {
                    id = r.Id,
                    amountBs = r.AmountBs,
                    coinsAmount = r.CoinsAmount,
                    reference = r.Reference,
                    receiptImageUrl = r.ReceiptImageUrl,
                    status = r.Status,
                    adminNotes = r.AdminNotes,
                    createdAt = r.CreatedAt,
                    processedAt = r.ProcessedAt
                })
                .ToListAsync();

            return Ok(list);
        }

        public const int MIN_WITHDRAWAL_COINS = 1500;
        public const int MAX_DAILY_WITHDRAWAL_COINS = 10000;

        [HttpPost("withdraw")]
        public async Task<IActionResult> RequestWithdrawal([FromBody] PaymentWithdrawDto dto)
        {
            if (!VenezuelaTime.IsWithinOperatingHours())
            {
                return BadRequest(new
                {
                    message = VenezuelaTime.OperatingHoursMessage,
                    isOutsideHours = true,
                    currentTimeVenezuela = VenezuelaTime.Now.ToString("hh:mm tt"),
                    operatingHours = "6:00 AM a 9:30 PM (Hora de Venezuela)"
                });
            }

            if (dto.CoinsAmount < MIN_WITHDRAWAL_COINS)
            {
                return BadRequest(new { message = $"El monto mínimo de retiro es de {MIN_WITHDRAWAL_COINS:N0} monedas." });
            }

            using var _withdrawLock = await UserConcurrencyLock.AcquireAsync(dto.UserId);

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (!string.IsNullOrWhiteSpace(dto.Username) && 
                !string.Equals(user.Username, dto.Username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new { message = $"Conflicto de sesión: Tu dispositivo intentó enviar el ID de '{user.Username}', pero tu usuario activo es '{dto.Username}'. Por favor refresca la página e inicia sesión nuevamente." });
            }

            // REGLA FINANCIERA 0: Límite Máximo Absoluto Diario de Retiro (5.000 Bs por usuario al día)
            if (dto.CoinsAmount > MAX_DAILY_WITHDRAWAL_COINS && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new { message = $"El monto máximo permitido de retiro por día es de {MAX_DAILY_WITHDRAWAL_COINS:N0} Bs. ({MAX_DAILY_WITHDRAWAL_COINS:N0} monedas)." });
            }

            if (string.IsNullOrWhiteSpace(dto.BankName))
            {
                return BadRequest(new { message = "Debes seleccionar el banco receptor de tu Pago Móvil." });
            }

            if (string.IsNullOrWhiteSpace(dto.PhoneNumber))
            {
                return BadRequest(new { message = "Debes ingresar tu número de teléfono de Pago Móvil." });
            }

            if (string.IsNullOrWhiteSpace(dto.IdCard))
            {
                return BadRequest(new { message = "Debes ingresar tu número de cédula de identidad." });
            }

            if (user.Coins < dto.CoinsAmount)
            {
                return BadRequest(new { message = $"Saldo insuficiente. Tienes {user.Coins} monedas y deseas retirar {dto.CoinsAmount}." });
            }

            // REGLA FINANCIERA 1: Diferenciación de Monedas de Cortesía vs Reales
            int retirableCoins = user.GetRetirableCoins();
            if (dto.CoinsAmount > retirableCoins && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new
                {
                    message = $"Saldo retirable insuficiente. De tus {user.Coins:N0} monedas totales, {user.BonusCoins:N0} son de cortesía exclusivas para jugar. Tu saldo retirable disponible actualmente es de {retirableCoins:N0} monedas."
                });
            }

            // REGLA FINANCIERA 2: Cero retiros de moneda regalada.
            // Para poder solicitar un retiro, el usuario debe haber realizado al menos una recarga real de saldo que haya sido APROBADA.
            bool hasApprovedDeposit = await _context.PaymentRecharges
                .AnyAsync(r => r.UserId == dto.UserId && r.Status == "APROBADO");

            if (!hasApprovedDeposit && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new
                {
                    message = "Por política de seguridad y protección financiera, para solicitar un retiro debes haber realizado al menos una recarga de saldo aprobada en la plataforma. Las monedas de bienvenida, bonos o cupones son exclusivas para jugar y no son retirables directamente sin un depósito previo."
                });
            }

            // REGLA FINANCIERA 3: Prevención de fraude multicuenta (Unicidad de Pago Móvil y Cédula)
            bool phoneUsedByOther = await _context.PaymentWithdrawals
                .AnyAsync(w => w.UserId != dto.UserId && w.PhoneNumber == dto.PhoneNumber && w.Status != "RECHAZADO");
            bool idUsedByOther = await _context.PaymentWithdrawals
                .AnyAsync(w => w.UserId != dto.UserId && w.IdCard == dto.IdCard && w.Status != "RECHAZADO");

            if ((phoneUsedByOther || idUsedByOther) && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new
                {
                    message = "Por políticas de seguridad financiera y prevención de fraude multicuenta, este número de teléfono de Pago Móvil o cédula de identidad ya está registrado en otra cuenta para retiros. Cada cuenta debe corresponder a un titular bancario único."
                });
            }

            // REGLA FINANCIERA 3.5: INMUTABILIDAD ABSOLUTA DE PAGO MÓVIL (Candado de Retiro Único Permanente)
            // Si el usuario ya tiene un Pago Móvil registrado en su perfil o en su primer retiro histórico legítimo, NUNCA se permite modificarlo.
            string? registeredBank = !string.IsNullOrWhiteSpace(user.BankName) ? user.BankName.Trim() : null;
            string? registeredPhone = !string.IsNullOrWhiteSpace(user.PhoneNumber) ? user.PhoneNumber.Trim() : null;
            string? registeredId = !string.IsNullOrWhiteSpace(user.Cedula) ? user.Cedula.Trim() : null;

            // Si faltaba algún dato en User, recuperarlo del primer retiro histórico legítimo
            if (string.IsNullOrWhiteSpace(registeredBank) || string.IsNullOrWhiteSpace(registeredPhone) || string.IsNullOrWhiteSpace(registeredId))
            {
                var firstLegitWithdrawal = await _context.PaymentWithdrawals
                    .Where(w => w.UserId == user.Id && w.Status != "RECHAZADO")
                    .OrderBy(w => w.CreatedAt)
                    .FirstOrDefaultAsync();

                if (firstLegitWithdrawal != null)
                {
                    registeredBank ??= firstLegitWithdrawal.BankName.Trim();
                    registeredPhone ??= firstLegitWithdrawal.PhoneNumber.Trim();
                    registeredId ??= firstLegitWithdrawal.IdCard.Trim();

                    user.BankName = registeredBank;
                    user.PhoneNumber = registeredPhone;
                    user.Cedula = registeredId;
                    await _context.SaveChangesAsync();
                }
            }

            bool hasSavedPagoMovil = !string.IsNullOrWhiteSpace(registeredBank) && 
                                     !string.IsNullOrWhiteSpace(registeredPhone) && 
                                     !string.IsNullOrWhiteSpace(registeredId);

            if (hasSavedPagoMovil && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                var cleanDbPhone = System.Text.RegularExpressions.Regex.Replace(registeredPhone ?? "", @"[^\d]", "");
                var cleanDtoPhone = System.Text.RegularExpressions.Regex.Replace(dto.PhoneNumber ?? "", @"[^\d]", "");
                var cleanDbId = System.Text.RegularExpressions.Regex.Replace(registeredId ?? "", @"[^\d]", "");
                var cleanDtoId = System.Text.RegularExpressions.Regex.Replace(dto.IdCard ?? "", @"[^\d]", "");

                bool phoneMatches = cleanDbPhone == cleanDtoPhone || 
                    (cleanDbPhone.Length >= 10 && cleanDtoPhone.Length >= 10 && cleanDbPhone.EndsWith(cleanDtoPhone.Substring(cleanDtoPhone.Length - 10)));
                bool idMatches = cleanDbId == cleanDtoId;
                bool bankMatches = string.Equals(registeredBank?.Trim(), dto.BankName?.Trim(), StringComparison.OrdinalIgnoreCase);

                if (!phoneMatches || !idMatches || !bankMatches)
                {
                    return BadRequest(new
                    {
                        message = $"🔒 SEGURIDAD FINANCIERA: Tu cuenta tiene vinculado de forma PERMANENTE e INMUTABLE el Pago Móvil ({registeredBank}, Teléfono: {registeredPhone}, Cédula: {registeredId}). Por políticas antifraude de El Pericón, no se permite cambiar la cuenta bancaria de retiros bajo ninguna circunstancia."
                    });
                }
            }
            else
            {
                // Si es su primer retiro histórico, vincular de forma permanente e irreversible
                user.BankName = dto.BankName.Trim();
                user.PhoneNumber = dto.PhoneNumber.Trim();
                user.Cedula = dto.IdCard.Trim();
                await _context.SaveChangesAsync();
            }

            // REGLA FINANCIERA 4: Límite estricto de un (1) retiro diario por usuario
            // Solo se permite realizar una (1) solicitud de retiro por día calendario (hora de Venezuela).
            var todayVzlaStart = VenezuelaTime.Now.Date;
            var todayVzlaEnd = todayVzlaStart.AddDays(1);

            bool alreadyWithdrewToday = await _context.PaymentWithdrawals
                .AnyAsync(w => w.UserId == dto.UserId
                            && w.CreatedAt >= todayVzlaStart
                            && w.CreatedAt < todayVzlaEnd
                            && w.Status != "RECHAZADO");

            if (alreadyWithdrewToday && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new
                {
                    message = "Por política de control y seguridad financiera, solo se permite realizar un (1) retiro diario por usuario. Ya registraste una solicitud de retiro el día de hoy. Podrás realizar una nueva solicitud a partir de mañana dentro del horario operativo (6:00 AM a 9:30 PM)."
                });
            }

            // REGLA FINANCIERA 5: Control de retiros pendientes concurrentes
            bool hasPendingWithdrawal = await _context.PaymentWithdrawals
                .AnyAsync(w => w.UserId == dto.UserId && w.Status == "PENDIENTE");

            if (hasPendingWithdrawal && !user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                return BadRequest(new
                {
                    message = "Ya tienes una solicitud de retiro previa en estado PENDIENTE de revisión por el administrador. Por seguridad operativa, debes esperar a que sea procesada antes de solicitar un nuevo retiro."
                });
            }

            // REGLA FINANCIERA 6: Candado de Coherencia Deportiva y Auditoría Matemática
            // (Complementa la Regla 1 GetRetirableCoins(): suma depósitos aprobados + ganancias verificadas
            //  en PvP real, Solitario vs Bot y Torneos finalizados, excluyendo salas privadas [SALA 100%]
            //  y reembolsos, y sin permitir que pérdidas históricas anteriores a una nueva recarga borren
            //  ganancias reales posteriores.)
            if (!user.IsAdmin && user.Username.ToLower() != "guardian")
            {
                var totalApprovedDeposits = await _context.PaymentRecharges
                    .Where(r => r.UserId == dto.UserId && r.Status == "APROBADO")
                    .SumAsync(r => (int?)r.CoinsAmount) ?? 0;

                var totalPaidWithdrawals = await _context.PaymentWithdrawals
                    .Where(w => w.UserId == dto.UserId && w.Status == "PAGADO")
                    .SumAsync(w => (int?)w.CoinsAmount) ?? 0;

                var cleanUsernameLower = (user.Username ?? "").Trim().ToLowerInvariant();

                // Ganancias netas en partidas PvP reales ganadas (excluye bots, reembolsos y salas privadas 100% casa)
                var pvpGrossWon = await _context.MatchBetRecords
                    .Where(m => !m.IsBotMatch
                        && m.WinnerUsername != "REEMBOLSO"
                        && m.WinnerUsername.ToLower() == cleanUsernameLower
                        && m.WinnerPrize > m.BetPerPlayer
                        && (m.EndReason == null || !m.EndReason.Contains("[SALA 100%]")))
                    .SumAsync(m => (int?)(m.WinnerPrize - m.BetPerPlayer)) ?? 0;

                // Ganancias verificadas en Solitario vs Bot
                var botGrossWon = await _context.BotMatchRecords
                    .Where(b => b.UserId == dto.UserId && b.UserWon && b.CoinsWon > 0)
                    .SumAsync(b => (int?)b.CoinsWon) ?? 0;

                // Premios de Torneos oficiales ganados (Status == Finalizado; prioriza WinnerUserId contra suplantación)
                var tournamentGrossWon = await _context.Tournaments
                    .Where(t => t.Status == "Finalizado"
                        && t.TotalPot > t.HouseCommission
                        && ((t.WinnerUserId.HasValue && t.WinnerUserId.Value == dto.UserId)
                            || (!t.WinnerUserId.HasValue && t.WinnerUsername != null && t.WinnerUsername.ToLower() == cleanUsernameLower)))
                    .SumAsync(t => (int?)(t.TotalPot - t.HouseCommission)) ?? 0;

                int totalVerifiedWinnings = Math.Max(0, pvpGrossWon) + Math.Max(0, botGrossWon) + Math.Max(0, tournamentGrossWon);
                int maxAuditedRetirable = totalApprovedDeposits + totalVerifiedWinnings - totalPaidWithdrawals;

                if (dto.CoinsAmount > maxAuditedRetirable)
                {
                    return BadRequest(new
                    {
                        message = $"⚠️ ALERTA DE COHERENCIA DEPORTIVA: El monto solicitado ({dto.CoinsAmount:N0} Bs.) supera tus fondos justificados por depósitos y victorias verificadas ({Math.Max(0, maxAuditedRetirable):N0} Bs.). No se permite retirar saldo que no provenga de victorias verificadas o depósitos aprobados."
                    });
                }
            }

            // Descontar monedas de inmediato para evitar doble gasto
            user.Coins -= dto.CoinsAmount;

            // Si el usuario no tenía cédula, banco o teléfono guardados en su perfil de User, guardarlos ahora
            if (string.IsNullOrWhiteSpace(user.Cedula))
            {
                user.Cedula = dto.IdCard.Trim();
            }
            if (string.IsNullOrWhiteSpace(user.BankName))
            {
                user.BankName = dto.BankName.Trim();
            }
            if (string.IsNullOrWhiteSpace(user.PhoneNumber))
            {
                user.PhoneNumber = dto.PhoneNumber.Trim();
            }

            var withdrawal = new PaymentWithdrawal
            {
                UserId = dto.UserId,
                CoinsAmount = dto.CoinsAmount,
                AmountBs = (decimal)dto.CoinsAmount, // 1 Moneda = 1 Bs
                BankName = user.BankName?.Trim() ?? dto.BankName.Trim(),
                PhoneNumber = user.PhoneNumber?.Trim() ?? dto.PhoneNumber.Trim(),
                IdCard = user.Cedula?.Trim() ?? dto.IdCard.Trim(),
                Status = "PENDIENTE",
                CreatedAt = VenezuelaTime.Now
            };

            _context.PaymentWithdrawals.Add(withdrawal);
            await _context.SaveChangesAsync();

            _ = _notificationService.SendWithdrawalNotificationAsync(
                user.Username,
                withdrawal.AmountBs,
                withdrawal.CoinsAmount,
                withdrawal.BankName,
                withdrawal.PhoneNumber,
                withdrawal.IdCard
            );

            _ = _fcmPush.SendToAdminsAsync(
                $"💸 Nuevo retiro solicitado · Bs. {withdrawal.AmountBs:N2}",
                $"{user.Username} solicitó {withdrawal.CoinsAmount:N0} monedas a {withdrawal.BankName}.",
                "WITHDRAWAL",
                "/admin",
                withdrawal.Id
            );

            var withdrawalAlertTs = DateTime.UtcNow.ToString("o");
            _ = _hubContext.Clients.Group("Admins").SendAsync("ReceiveAdminAlert", new
            {
                id = withdrawal.Id,
                type = "WITHDRAWAL",
                username = user.Username,
                amountBs = withdrawal.AmountBs,
                coins = withdrawal.CoinsAmount,
                bankName = withdrawal.BankName,
                phoneNumber = withdrawal.PhoneNumber,
                timestamp = withdrawalAlertTs
            });
            _ = _hubContext.Clients.All.SendAsync("AdminSentinelPing", new
            {
                id = withdrawal.Id,
                type = "WITHDRAWAL",
                username = user.Username,
                amountBs = withdrawal.AmountBs,
                coins = withdrawal.CoinsAmount,
                timestamp = withdrawalAlertTs
            });

            return Ok(new
            {
                id = withdrawal.Id,
                coinsAmount = withdrawal.CoinsAmount,
                amountBs = withdrawal.AmountBs,
                bankName = withdrawal.BankName,
                phoneNumber = withdrawal.PhoneNumber,
                idCard = withdrawal.IdCard,
                status = withdrawal.Status,
                userNewCoins = user.Coins,
                createdAt = withdrawal.CreatedAt,
                message = $"¡Solicitud de retiro de {withdrawal.AmountBs} Bs. registrada con éxito! Tu saldo actual es de {user.Coins} monedas. El administrador realizará la transferencia a tu Pago Móvil."
            });
        }

        [HttpGet("user/{userId}/withdrawals")]
        public async Task<IActionResult> GetUserWithdrawals(int userId)
        {
            var list = await _context.PaymentWithdrawals
                .Where(w => w.UserId == userId)
                .OrderByDescending(w => w.CreatedAt)
                .Select(w => new
                {
                    id = w.Id,
                    coinsAmount = w.CoinsAmount,
                    amountBs = w.AmountBs,
                    bankName = w.BankName,
                    phoneNumber = w.PhoneNumber,
                    idCard = w.IdCard,
                    status = w.Status,
                    adminReference = w.AdminReference,
                    adminNotes = w.AdminNotes,
                    createdAt = w.CreatedAt,
                    processedAt = w.ProcessedAt
                })
                .ToListAsync();

            return Ok(list);
        }

        [HttpGet("user/{userId}/bound-pago-movil")]
        public async Task<IActionResult> GetBoundPagoMovil(int userId)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            string? registeredBank = !string.IsNullOrWhiteSpace(user.BankName) ? user.BankName.Trim() : null;
            string? registeredPhone = !string.IsNullOrWhiteSpace(user.PhoneNumber) ? user.PhoneNumber.Trim() : null;
            string? registeredId = !string.IsNullOrWhiteSpace(user.Cedula) ? user.Cedula.Trim() : null;

            if (string.IsNullOrWhiteSpace(registeredBank) || string.IsNullOrWhiteSpace(registeredPhone) || string.IsNullOrWhiteSpace(registeredId))
            {
                var firstLegitWithdrawal = await _context.PaymentWithdrawals
                    .Where(w => w.UserId == user.Id && w.Status != "RECHAZADO")
                    .OrderBy(w => w.CreatedAt)
                    .FirstOrDefaultAsync();

                if (firstLegitWithdrawal != null)
                {
                    registeredBank ??= firstLegitWithdrawal.BankName.Trim();
                    registeredPhone ??= firstLegitWithdrawal.PhoneNumber.Trim();
                    registeredId ??= firstLegitWithdrawal.IdCard.Trim();

                    user.BankName = registeredBank;
                    user.PhoneNumber = registeredPhone;
                    user.Cedula = registeredId;
                    await _context.SaveChangesAsync();
                }
            }

            bool hasBoundPagoMovil = !string.IsNullOrWhiteSpace(registeredBank) && 
                                     !string.IsNullOrWhiteSpace(registeredPhone) && 
                                     !string.IsNullOrWhiteSpace(registeredId);

            return Ok(new
            {
                hasBoundPagoMovil,
                bankName = registeredBank ?? "",
                phoneNumber = registeredPhone ?? "",
                cedula = registeredId ?? ""
            });
        }

        [HttpGet("withdrawal-eligibility/{userId}")]
        public async Task<IActionResult> GetWithdrawalEligibility(int userId)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            var todayVzlaStart = VenezuelaTime.Now.Date;
            var todayVzlaEnd = todayVzlaStart.AddDays(1);

            var todayWithdrawal = await _context.PaymentWithdrawals
                .Where(w => w.UserId == userId && w.CreatedAt >= todayVzlaStart && w.CreatedAt < todayVzlaEnd && w.Status != "RECHAZADO")
                .OrderByDescending(w => w.CreatedAt)
                .FirstOrDefaultAsync();

            var pendingWithdrawal = await _context.PaymentWithdrawals
                .Where(w => w.UserId == userId && w.Status == "PENDIENTE")
                .OrderByDescending(w => w.CreatedAt)
                .FirstOrDefaultAsync();

            bool hasApprovedDeposit = await _context.PaymentRecharges
                .AnyAsync(r => r.UserId == userId && r.Status == "APROBADO");

            bool isExempt = user.IsAdmin || user.Username.ToLower() == "guardian";

            var totalApprovedDeposits = await _context.PaymentRecharges
                .Where(r => r.UserId == userId && r.Status == "APROBADO")
                .SumAsync(r => (int?)r.CoinsAmount) ?? 0;

            var totalPaidWithdrawals = await _context.PaymentWithdrawals
                .Where(w => w.UserId == userId && w.Status == "PAGADO")
                .SumAsync(w => (int?)w.CoinsAmount) ?? 0;

            var cleanUsernameLower = user.Username.ToLowerInvariant();
            var pvpWon = await _context.MatchBetRecords
                .Where(m => !m.IsBotMatch && m.WinnerUsername.ToLower() == cleanUsernameLower)
                .SumAsync(m => (int?)(m.WinnerPrize - m.BetPerPlayer)) ?? 0;

            var pvpLost = await _context.MatchBetRecords
                .Where(m => !m.IsBotMatch && m.LoserUsername.ToLower() == cleanUsernameLower)
                .SumAsync(m => (int?)m.BetPerPlayer) ?? 0;

            var botNet = await _context.BotMatchRecords
                .Where(b => b.UserId == userId)
                .SumAsync(b => (int?)(b.CoinsWon - b.CoinsLost)) ?? 0;

            int netGameWinnings = (pvpWon - pvpLost) + botNet;
            int maxAuditedRetirable = totalApprovedDeposits + Math.Max(0, netGameWinnings) - totalPaidWithdrawals;
            int effectiveRetirable = isExempt ? user.GetRetirableCoins() : Math.Min(user.GetRetirableCoins(), Math.Max(0, maxAuditedRetirable));

            bool canWithdraw = isExempt || (todayWithdrawal == null && pendingWithdrawal == null && hasApprovedDeposit && effectiveRetirable >= MIN_WITHDRAWAL_COINS);

            return Ok(new
            {
                canWithdraw,
                alreadyWithdrewToday = todayWithdrawal != null,
                hasPendingWithdrawal = pendingWithdrawal != null,
                hasApprovedDeposit,
                minWithdrawalCoins = MIN_WITHDRAWAL_COINS,
                maxDailyWithdrawalCoins = MAX_DAILY_WITHDRAWAL_COINS,
                todayWithdrawal = todayWithdrawal == null ? null : new
                {
                    todayWithdrawal.Id,
                    todayWithdrawal.AmountBs,
                    todayWithdrawal.CoinsAmount,
                    todayWithdrawal.Status,
                    todayWithdrawal.CreatedAt
                },
                pendingWithdrawal = pendingWithdrawal == null ? null : new
                {
                    pendingWithdrawal.Id,
                    pendingWithdrawal.AmountBs,
                    pendingWithdrawal.CoinsAmount,
                    pendingWithdrawal.Status,
                    pendingWithdrawal.CreatedAt
                },
                operatingHoursOpen = VenezuelaTime.IsWithinOperatingHours(),
                retirableCoins = effectiveRetirable,
                maxAuditedRetirable = isExempt ? user.GetRetirableCoins() : Math.Max(0, maxAuditedRetirable),
                coins = user.Coins,
                bonusCoins = user.BonusCoins
            });
        }

        [HttpGet("operating-hours")]
        public IActionResult GetOperatingHours()
        {
            var now = VenezuelaTime.Now;
            bool isOpen = VenezuelaTime.IsWithinOperatingHours();

            return Ok(new
            {
                isOpen,
                currentTimeVenezuela = now.ToString("yyyy-MM-dd HH:mm:ss"),
                currentTimeFormatted = now.ToString("hh:mm tt"),
                openTime = "06:00 AM",
                closeTime = "09:30 PM",
                operatingHours = "6:00 AM a 9:30 PM (Hora de Venezuela)",
                message = isOpen
                    ? "Servicio de recargas y retiros disponible (6:00 AM a 9:30 PM)."
                    : VenezuelaTime.OperatingHoursMessage
            });
        }

        [HttpGet("sentinel-counts")]
        public async Task<IActionResult> GetSentinelCounts()
        {
            var pendingRecharges = await _context.PaymentRecharges.CountAsync(r => r.Status == "PENDIENTE");
            var pendingWithdrawals = await _context.PaymentWithdrawals.CountAsync(w => w.Status == "PENDIENTE");

            // Traer la última recarga registrada en el sistema (CUALQUIERA: sea aprobada automáticamente o pendiente)
            var latestRecharge = await _context.PaymentRecharges
                .Include(r => r.User)
                .OrderByDescending(r => r.Id)
                .Select(r => new
                {
                    r.Id,
                    r.AmountBs,
                    r.CoinsAmount,
                    r.Status,
                    r.Reference,
                    r.AdminNotes,
                    Username = r.User != null ? r.User.Username : "Usuario"
                })
                .FirstOrDefaultAsync();

            // Traer la última solicitud de retiro registrada en el sistema
            var latestWithdrawal = await _context.PaymentWithdrawals
                .Include(w => w.User)
                .OrderByDescending(w => w.Id)
                .Select(w => new
                {
                    w.Id,
                    w.AmountBs,
                    w.CoinsAmount,
                    w.Status,
                    w.BankName,
                    w.PhoneNumber,
                    Username = w.User != null ? w.User.Username : "Usuario"
                })
                .FirstOrDefaultAsync();

            var totalFeedbacks = await _context.PlayerFeedbacks.CountAsync();
            var latestFeedback = await _context.PlayerFeedbacks
                .OrderByDescending(f => f.Id)
                .Select(f => new { f.Id, f.Username, f.Rating, f.Category, f.Message })
                .FirstOrDefaultAsync();

            bool isAutoApproved = latestRecharge != null && (
                latestRecharge.Status == "APROBADO" ||
                (!string.IsNullOrEmpty(latestRecharge.AdminNotes) && latestRecharge.AdminNotes.Contains("Tesoro Pagos"))
            );

            return Ok(new
            {
                pendingRecharges,
                pendingWithdrawals,
                totalFeedbacks,

                // Datos de la última recarga general (sea aprobada automáticamente o pendiente)
                latestRechargeId = latestRecharge != null ? latestRecharge.Id : 0,
                latestRechargeAmountBs = latestRecharge != null ? latestRecharge.AmountBs : 0m,
                latestRechargeCoins = latestRecharge != null ? latestRecharge.CoinsAmount : 0,
                latestRechargeUser = latestRecharge != null ? latestRecharge.Username : "",
                latestRechargeStatus = latestRecharge != null ? latestRecharge.Status : "",
                latestRechargeReference = latestRecharge != null ? latestRecharge.Reference : "",
                latestRechargeIsAutoApproved = isAutoApproved,
                latestRechargeNotes = latestRecharge != null ? (latestRecharge.AdminNotes ?? "") : "",

                // Datos del último retiro general
                latestWithdrawalId = latestWithdrawal != null ? latestWithdrawal.Id : 0,
                latestWithdrawalAmountBs = latestWithdrawal != null ? latestWithdrawal.AmountBs : 0m,
                latestWithdrawalCoins = latestWithdrawal != null ? latestWithdrawal.CoinsAmount : 0,
                latestWithdrawalUser = latestWithdrawal != null ? latestWithdrawal.Username : "",
                latestWithdrawalStatus = latestWithdrawal != null ? latestWithdrawal.Status : "",
                latestWithdrawalBank = latestWithdrawal != null ? latestWithdrawal.BankName : "",
                latestWithdrawalPhone = latestWithdrawal != null ? latestWithdrawal.PhoneNumber : "",

                latestFeedbackId = latestFeedback != null ? latestFeedback.Id : 0,
                latestFeedbackUser = latestFeedback != null ? latestFeedback.Username : "",
                latestFeedbackRating = latestFeedback != null ? latestFeedback.Rating : 0,
                latestFeedbackCategory = latestFeedback != null ? (latestFeedback.Category ?? "General") : "",
                latestFeedbackMessage = latestFeedback != null
                    ? (latestFeedback.Message.Length > 100 ? latestFeedback.Message.Substring(0, 100) + "..." : latestFeedback.Message)
                    : "",

                timestamp = DateTime.UtcNow
            });
        }
    }

    public class PaymentReportFormDto
    {
        public int UserId { get; set; }
        public string? Username { get; set; }
        public decimal AmountBs { get; set; }
        public string Reference { get; set; } = string.Empty;
        public IFormFile? ReceiptImage { get; set; }
        public string? OriginBank { get; set; }
        public string? OriginPhone { get; set; }
    }

    public class PaymentReportJsonDto
    {
        public int UserId { get; set; }
        public string? Username { get; set; }
        public decimal AmountBs { get; set; }
        public string Reference { get; set; } = string.Empty;
        public string? Base64Image { get; set; }
        public string? OriginBank { get; set; }
        public string? OriginPhone { get; set; }
    }

    public class PaymentWithdrawDto
    {
        public int UserId { get; set; }
        public string? Username { get; set; }
        public int CoinsAmount { get; set; }
        public string BankName { get; set; } = string.Empty;
        public string PhoneNumber { get; set; } = string.Empty;
        public string IdCard { get; set; } = string.Empty;
    }
}
