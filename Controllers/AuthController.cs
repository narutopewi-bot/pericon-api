using Google.Apis.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Classes;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly AppDbContext _context;
        private readonly INotificationService _notificationService;

        public AuthController(AppDbContext context, INotificationService notificationService)
        {
            _context = context;
            _notificationService = notificationService;
        }

        [HttpPost("send-verification-code")]
        public async Task<IActionResult> SendVerificationCode([FromBody] SendEmailVerificationCodeDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var cleanEmail = dto.Email.Trim().ToLowerInvariant();

            // 1. Bloqueo de dominios de correos temporales / desechables
            var disposableDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "tempmail.com", "temp-mail.org", "guerrillamail.com", "yopmail.com", "10minutemail.com",
                "mailinator.com", "throwawaymail.com", "trashmail.com", "getairmail.com", "dispostable.com",
                "sharklasers.com", "fakeinbox.com", "mohmal.com", "burnermail.io", "mytemp.email", "tempmail.net",
                "crazymailing.com", "armyspy.com", "cuvox.de", "dayrep.com", "fleckens.hu", "gustr.com"
            };
            var emailParts = cleanEmail.Split('@');
            if (emailParts.Length == 2 && disposableDomains.Contains(emailParts[1]))
            {
                return BadRequest(new { message = "No se permiten correos electrónicos temporales o desechables. Por favor usa un correo personal válido (Gmail, Outlook, Yahoo, etc.)." });
            }

            // 2. Verificar si el correo ya pertenece a una cuenta registrada
            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == cleanEmail))
            {
                return BadRequest(new { message = "Este correo electrónico ya se encuentra registrado con una cuenta existente. Inicia sesión en su lugar." });
            }

            // 3. Rate limit: evitar spam de envíos al mismo correo en menos de 45 segundos
            var recentCode = await _context.EmailVerificationCodes
                .Where(c => c.Email.ToLower() == cleanEmail && c.CreatedAt > DateTime.UtcNow.AddSeconds(-45))
                .FirstOrDefaultAsync();

            if (recentCode != null)
            {
                var remaining = 45 - (int)(DateTime.UtcNow - recentCode.CreatedAt).TotalSeconds;
                return BadRequest(new { message = $"Por favor espera {Math.Max(1, remaining)} segundos antes de solicitar otro código de verificación." });
            }

            // 4. Invalidar códigos previos no usados para este correo
            var oldCodes = await _context.EmailVerificationCodes
                .Where(c => c.Email.ToLower() == cleanEmail && !c.IsUsed)
                .ToListAsync();
            foreach (var oc in oldCodes)
            {
                oc.IsUsed = true;
            }

            // 5. Generar código de 6 dígitos numéricos
            var otpCode = Random.Shared.Next(100000, 999999).ToString();

            var newOtp = new EmailVerificationCode
            {
                Email = cleanEmail,
                Code = otpCode,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddMinutes(15),
                IsUsed = false
            };

            _context.EmailVerificationCodes.Add(newOtp);
            await _context.SaveChangesAsync();

            // 6. Enviar correo vía NotificationService (Resend / Brevo / GoogleScript / SMTP rápido)
            bool sent = await _notificationService.SendVerificationCodeEmailAsync(cleanEmail, otpCode, dto.Username);
            if (!sent)
            {
                // Notificar al admin por WhatsApp vía CallMeBot (HTTPS 443 siempre funciona en Railway)
                try
                {
                    await _notificationService.SendAdminWhatsAppAsync($"[El Pericón] Nuevo código OTP para {cleanEmail}: {otpCode}");
                }
                catch
                {
                }

                return Ok(new
                {
                    success = true,
                    fallback = false,
                    message = "Solicitud de verificación procesada. Si tu correo es válido, recibirás el código en breve."
                });
            }

            return Ok(new
            {
                success = true,
                message = "Código de verificación de 6 dígitos enviado exitosamente a tu correo electrónico."
            });
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var cleanEmail = dto.Email.Trim().ToLowerInvariant();
            var cleanUsername = dto.Username.Trim();

            // 0. Validación de Código OTP (Opcional - Verificación por correo deshabilitada)
            var cleanOtp = dto.VerificationCode?.Trim();
            if (!string.IsNullOrWhiteSpace(cleanOtp))
            {
                var validOtp = await _context.EmailVerificationCodes
                    .Where(c => c.Email.ToLower() == cleanEmail && !c.IsUsed && c.ExpiresAt > DateTime.UtcNow)
                    .OrderByDescending(c => c.CreatedAt)
                    .FirstOrDefaultAsync();

                if (validOtp != null && validOtp.Code == cleanOtp)
                {
                    validOtp.IsUsed = true;
                }
            }

            // 1. Bloqueo de correos temporales / desechables
            var disposableDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "tempmail.com", "temp-mail.org", "guerrillamail.com", "yopmail.com", "10minutemail.com",
                "mailinator.com", "throwawaymail.com", "trashmail.com", "getairmail.com", "dispostable.com",
                "sharklasers.com", "fakeinbox.com", "mohmal.com", "burnermail.io", "mytemp.email", "tempmail.net",
                "crazymailing.com", "armyspy.com", "cuvox.de", "dayrep.com", "fleckens.hu", "gustr.com"
            };
            var emailParts = cleanEmail.Split('@');
            if (emailParts.Length == 2 && disposableDomains.Contains(emailParts[1]))
            {
                return BadRequest(new { message = "No se permiten correos electrónicos temporales o desechables. Por favor usa un correo personal válido (Gmail, Outlook, Yahoo, etc.)." });
            }

            if (await _context.Users.AnyAsync(u => u.Email.ToLower() == cleanEmail))
            {
                return BadRequest(new { message = "El correo ya se encuentra registrado." });
            }

            if (await _context.Users.AnyAsync(u => u.Username.ToLower() == cleanUsername.ToLower()))
            {
                return BadRequest(new { message = "El nombre de usuario ya está en uso." });
            }

            // 2. Validación de Fecha de Nacimiento (Opcional en registro, se valida en retiros)
            DateTime? parsedBirthDate = null;
            if (!string.IsNullOrWhiteSpace(dto.BirthDate))
            {
                if (DateTime.TryParse(dto.BirthDate, out var bDate))
                {
                    parsedBirthDate = DateTime.SpecifyKind(bDate, DateTimeKind.Utc);
                    var today = DateTime.UtcNow;
                    var age = today.Year - bDate.Year;
                    if (bDate.Date > today.AddYears(-age)) age--;
                    if (age < 18)
                    {
                        return BadRequest(new { message = "Debes tener al menos 18 años cumplidos para registrarte y jugar en El Pericón." });
                    }
                }
            }

            // 3. Validación de Cédula de Identidad (Opcional en registro, obligatoria al retirar)
            string? cleanCedula = null;
            if (!string.IsNullOrWhiteSpace(dto.Cedula))
            {
                cleanCedula = dto.Cedula.Trim().ToUpperInvariant();
                cleanCedula = System.Text.RegularExpressions.Regex.Replace(cleanCedula, @"\s+", "");
                if (!cleanCedula.StartsWith("V-") && !cleanCedula.StartsWith("E-"))
                {
                    if (cleanCedula.StartsWith("V") || cleanCedula.StartsWith("E"))
                    {
                        cleanCedula = cleanCedula.Substring(0, 1) + "-" + cleanCedula.Substring(1);
                    }
                    else
                    {
                        cleanCedula = "V-" + cleanCedula;
                    }
                }
                if (await _context.Users.AnyAsync(u => u.Cedula != null && u.Cedula.ToLower() == cleanCedula.ToLower()))
                {
                    return BadRequest(new { message = "Esta cédula de identidad ya se encuentra registrada con otra cuenta en El Pericón." });
                }
            }

            // 4. Banco (Opcional en registro, obligatorio al retirar)
            string? cleanBank = !string.IsNullOrWhiteSpace(dto.BankName) ? dto.BankName.Trim() : null;

            // 5. Validación de Teléfono / WhatsApp (OBLIGATORIO Y ÚNICO)
            string? rawPhone = !string.IsNullOrWhiteSpace(dto.PhoneNumber) ? dto.PhoneNumber.Trim() : (!string.IsNullOrWhiteSpace(dto.Phone) ? dto.Phone.Trim() : null);
            if (string.IsNullOrWhiteSpace(rawPhone))
            {
                return BadRequest(new { message = "El número de WhatsApp es requerido para el registro." });
            }
            var digitsOnly = System.Text.RegularExpressions.Regex.Replace(rawPhone, @"\D", "");
            if (digitsOnly.Length < 10 || digitsOnly.Length > 12)
            {
                return BadRequest(new { message = "Ingresa un número de WhatsApp venezolano válido (ej: 04121234567)." });
            }
            if (await _context.Users.AnyAsync(u => u.PhoneNumber != null && (u.PhoneNumber == rawPhone || u.PhoneNumber == digitsOnly)))
            {
                return BadRequest(new { message = "Este número de WhatsApp ya se encuentra registrado con otra cuenta." });
            }

            // 6. BLOQUEO TOTAL DE MULTICUENTAS POR DISPOSITIVO, HARDWARE (ANTI-INCÓGNITO) E IP:
            // Regla estricta: Cada jugador tiene derecho a UNA SOLA cuenta con bono en El Pericón.
            var clientIp = HttpContext.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
                ?? HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
                ?? HttpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown_ip";
            var userAgent = Request.Headers["User-Agent"].ToString();
            var serverIpUaFp = "fp_srv_" + Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"{clientIp}|{userAgent}")
                )
            ).Substring(0, 24);

            var rawClientFp = dto.DeviceFingerprint?.Trim();
            string hwSuffix = (!string.IsNullOrWhiteSpace(rawClientFp) && rawClientFp.StartsWith("fp_") && rawClientFp.Length >= 16)
                ? rawClientFp.Substring(rawClientFp.Length - 8)
                : "";

            var cleanFingerprint = string.IsNullOrWhiteSpace(rawClientFp)
                ? serverIpUaFp
                : $"{rawClientFp}|{serverIpUaFp}";

            var cutoffRecent = DateTime.UtcNow.AddDays(-7);
            var existingAccountOnDevice = await _context.Users
                .FirstOrDefaultAsync(u => u.DeviceFingerprint != null && (
                    u.DeviceFingerprint == rawClientFp ||
                    u.DeviceFingerprint == cleanFingerprint ||
                    u.DeviceFingerprint.Contains(serverIpUaFp) ||
                    (!string.IsNullOrEmpty(hwSuffix) && u.DeviceFingerprint.Contains(hwSuffix) && u.CreatedAt > cutoffRecent)
                ));

            // Si el dispositivo o red/hardware ya fue utilizado por otra cuenta, nace con 0 monedas (anti-farming / anti-incógnito)
            bool isDeviceAlreadyUsed = existingAccountOnDevice != null;

            var passwordHash = BCrypt.Net.BCrypt.HashPassword(dto.Password);

            // Solo la primera cuenta del dispositivo recibe las 300 monedas de bienvenida
            int welcomeCoins = isDeviceAlreadyUsed ? 0 : 300;
            int welcomeBonus = isDeviceAlreadyUsed ? 0 : 300;
            var codeResolution = await ResolveRegistrationCodeAsync(dto.PromoCode, isDeviceAlreadyUsed);
            welcomeCoins += codeResolution.RewardCoins;
            welcomeBonus += codeResolution.RewardCoins;

            var user = new User
            {
                Username = cleanUsername,
                Email = cleanEmail,
                PhoneNumber = rawPhone,
                Cedula = cleanCedula,
                BankName = cleanBank,
                DeviceFingerprint = cleanFingerprint,
                BirthDate = parsedBirthDate,
                PasswordHash = passwordHash,
                Coins = welcomeCoins,
                BonusCoins = welcomeBonus,
                ReferredByUserId = codeResolution.ReferrerUser?.Id,
                AffiliatePartnerId = codeResolution.Partner?.Id,
                RegisteredAffiliateCode = codeResolution.Partner?.Code,
                Level = "Peón de Casona",
                Experience = 0,
                CreatedAt = DateTime.UtcNow,
                IsActive = true
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            await RecordRegistrationRedemptionAsync(user, codeResolution);

            return Ok(new AuthResponseDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Cedula = user.Cedula,
                BankName = user.BankName,
                Coins = user.Coins,
                BonusCoins = user.BonusCoins,
                RetirableCoins = user.GetRetirableCoins(),
                Wins = 0,
                Losses = 0,
                WinRate = 0,
                Level = user.GetCalculatedLevel(),
                Experience = user.Experience,
                AvatarUrl = user.AvatarUrl,
                IsDeviceAlreadyUsed = isDeviceAlreadyUsed,
                Message = isDeviceAlreadyUsed
                    ? $"¡Cuenta creada con éxito! Al registrarte desde un dispositivo previamente utilizado ({existingAccountOnDevice!.Username}), tu saldo inicial es de 0 monedas. Recarga en el cajero oficial o reclama recompensas diarias para jugar en las mesas."
                    : (codeResolution.RewardCoins > 0
                        ? $"¡Bienvenido a El Pericón! Se te han acreditado 300 monedas iniciales + {codeResolution.RewardCoins} monedas de regalo del código '{codeResolution.Partner?.Code ?? codeResolution.Promo?.Code ?? codeResolution.ReferrerUser?.ReferralCode ?? dto.PromoCode?.Trim().ToUpperInvariant()}'."
                        : "Usuario registrado exitosamente.")
            });
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var identifier = dto.Email.Trim().ToLowerInvariant();

            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email.ToLower() == identifier || u.Username.ToLower() == identifier);

            if (user == null)
            {
                return Unauthorized(new { message = "Correo/usuario o contraseña incorrectos." });
            }

            if (!string.IsNullOrEmpty(user.PasswordHash) && user.PasswordHash.StartsWith("GOOGLE_OAUTH_"))
            {
                return Unauthorized(new { message = "Esta cuenta fue registrada con Google. Por favor, inicia sesión con el botón 'Continuar con Google'." });
            }

            bool isPasswordValid = false;
            try
            {
                isPasswordValid = BCrypt.Net.BCrypt.Verify(dto.Password, user.PasswordHash);
            }
            catch
            {
                isPasswordValid = false;
            }

            if (!isPasswordValid)
            {
                return Unauthorized(new { message = "Correo/usuario o contraseña incorrectos." });
            }

            if (!user.IsActive)
            {
                return BadRequest(new { message = "🚫 Tu cuenta ha sido suspendida por la administración de El Pericón." });
            }

            var totalMatches = user.Wins + user.Losses;
            var winRate = totalMatches > 0 ? Math.Round((double)user.Wins / totalMatches * 100, 1) : 0;
            var calculatedLevel = user.GetCalculatedLevel();

            if (user.Level != calculatedLevel)
            {
                user.Level = calculatedLevel;
                await _context.SaveChangesAsync();
            }

            // Si el usuario no tenía huella digital registrada (cuentas creadas anteriormente), vinculamos su dispositivo actual
            if (string.IsNullOrWhiteSpace(user.DeviceFingerprint) && !string.IsNullOrWhiteSpace(dto.DeviceFingerprint))
            {
                user.DeviceFingerprint = dto.DeviceFingerprint.Trim();
                await _context.SaveChangesAsync();
            }

            return Ok(new AuthResponseDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Cedula = user.Cedula,
                BankName = user.BankName,
                Coins = user.Coins,
                BonusCoins = user.BonusCoins,
                RetirableCoins = user.GetRetirableCoins(),
                Wins = user.Wins,
                Losses = user.Losses,
                WinRate = winRate,
                Level = calculatedLevel,
                Experience = user.Experience,
                AvatarUrl = user.AvatarUrl,
                Message = "Inicio de sesión exitoso."
            });
        }

        [HttpGet("google-config")]
        public IActionResult GetGoogleConfig()
        {
            var clientId = Environment.GetEnvironmentVariable("GOOGLE_CLIENT_ID")
                        ?? Environment.GetEnvironmentVariable("NEXT_PUBLIC_GOOGLE_CLIENT_ID")
                        ?? "";
            return Ok(new { clientId = clientId.Trim() });
        }

        [HttpPost("google")]
        public async Task<IActionResult> GoogleLogin([FromBody] GoogleAuthDto dto)
        {
            string email = string.Empty;
            string name = string.Empty;
            string? picture = dto.Picture;
            string? googleId = null;
            bool isVerifiedByGoogle = false;

            if (!string.IsNullOrWhiteSpace(dto.Credential))
            {
                try
                {
                    var payload = await GoogleJsonWebSignature.ValidateAsync(dto.Credential);
                    email = payload.Email;
                    name = payload.Name ?? payload.GivenName ?? payload.Email.Split('@')[0];
                    picture = payload.Picture ?? picture;
                    googleId = payload.Subject;
                    isVerifiedByGoogle = true;
                }
                catch (Exception ex)
                {
                    return BadRequest(new { message = "Token de Google no válido: " + ex.Message });
                }
            }
            else if (!string.IsNullOrWhiteSpace(dto.AccessToken))
            {
                try
                {
                    using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                    http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", dto.AccessToken.Trim());
                    var gRes = await http.GetAsync("https://www.googleapis.com/oauth2/v3/userinfo");
                    if (!gRes.IsSuccessStatusCode)
                    {
                        return BadRequest(new { message = "El token OAuth de Google no pudo ser verificado." });
                    }
                    var gJson = await gRes.Content.ReadAsStringAsync();
                    using var doc = System.Text.Json.JsonDocument.Parse(gJson);
                    var root = doc.RootElement;
                    email = root.TryGetProperty("email", out var emProp) ? (emProp.GetString() ?? "") : "";
                    name = root.TryGetProperty("name", out var nmProp) ? (nmProp.GetString() ?? "") : "";
                    if (string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(email))
                        name = email.Split('@')[0];
                    if (root.TryGetProperty("picture", out var picProp))
                        picture = picProp.GetString() ?? picture;
                    if (root.TryGetProperty("sub", out var subProp))
                        googleId = subProp.GetString();

                    if (string.IsNullOrWhiteSpace(email))
                    {
                        return BadRequest(new { message = "Google no devolvió una dirección de correo válida." });
                    }
                    isVerifiedByGoogle = true;
                }
                catch (Exception ex)
                {
                    return BadRequest(new { message = "Error verificando sesión con Google: " + ex.Message });
                }
            }
            else if (!string.IsNullOrWhiteSpace(dto.Email))
            {
                email = dto.Email;
                name = !string.IsNullOrWhiteSpace(dto.Name) ? dto.Name : dto.Email.Split('@')[0];
                isVerifiedByGoogle = false;
            }
            else
            {
                return BadRequest(new { message = "No se proporcionaron credenciales de Google." });
            }

            var cleanEmail = email.Trim().ToLowerInvariant();
            var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail);

            // BLINDAJE CRÍTICO: Si la petición NO trae firma criptográfica de Google y el correo ya existe,
            // prohibir terminantemente abrir sesión en una cuenta existente sin contraseña.
            if (!isVerifiedByGoogle && user != null)
            {
                return BadRequest(new
                {
                    message = "Este correo electrónico ya está registrado en El Pericón. Por seguridad, ingresa con tu usuario y contraseña en la pantalla de Inicio de Sesión."
                });
            }

            if (!isVerifiedByGoogle)
            {
                return BadRequest(new
                {
                    message = "Debes seleccionar y autenticar una cuenta oficial en la ventana emergente de Google."
                });
            }

            if (user == null)
            {
                var clientIp = HttpContext.Request.Headers["CF-Connecting-IP"].FirstOrDefault()
                    ?? HttpContext.Request.Headers["X-Forwarded-For"].FirstOrDefault()?.Split(',')[0].Trim()
                    ?? HttpContext.Connection.RemoteIpAddress?.ToString()
                    ?? "unknown_ip";
                var userAgent = Request.Headers["User-Agent"].ToString();
                var serverIpUaFp = "fp_srv_" + Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes($"{clientIp}|{userAgent}")
                    )
                ).Substring(0, 24);

                var rawClientFp = dto.DeviceFingerprint?.Trim();
                string hwSuffix = (!string.IsNullOrWhiteSpace(rawClientFp) && rawClientFp.StartsWith("fp_") && rawClientFp.Length >= 16)
                    ? rawClientFp.Substring(rawClientFp.Length - 8)
                    : "";

                var cleanFingerprint = string.IsNullOrWhiteSpace(rawClientFp)
                    ? serverIpUaFp
                    : $"{rawClientFp}|{serverIpUaFp}";

                var cutoffRecent = DateTime.UtcNow.AddDays(-7);
                var existingAccountOnDevice = await _context.Users
                    .FirstOrDefaultAsync(u => u.DeviceFingerprint != null && (
                        u.DeviceFingerprint == rawClientFp ||
                        u.DeviceFingerprint == cleanFingerprint ||
                        u.DeviceFingerprint.Contains(serverIpUaFp) ||
                        (!string.IsNullOrEmpty(hwSuffix) && u.DeviceFingerprint.Contains(hwSuffix) && u.CreatedAt > cutoffRecent)
                    ));

                bool isDeviceAlreadyUsed = existingAccountOnDevice != null;

                int welcomeCoins = isDeviceAlreadyUsed ? 0 : 300;
                int welcomeBonus = isDeviceAlreadyUsed ? 0 : 300;
                var codeResolution = await ResolveRegistrationCodeAsync(dto.PromoCode, isDeviceAlreadyUsed);
                welcomeCoins += codeResolution.RewardCoins;
                welcomeBonus += codeResolution.RewardCoins;

                // Generar un username único
                var baseUsername = string.IsNullOrWhiteSpace(name) ? cleanEmail.Split('@')[0] : name.Trim();
                baseUsername = System.Text.RegularExpressions.Regex.Replace(baseUsername, @"[^a-zA-Z0-9_]", "");
                if (baseUsername.Length < 3) baseUsername = "GooglePlayer";
                if (baseUsername.Length > 30) baseUsername = baseUsername.Substring(0, 30);

                var finalUsername = baseUsername;
                int suffix = 1;
                while (await _context.Users.AnyAsync(u => u.Username.ToLower() == finalUsername.ToLower()))
                {
                    finalUsername = $"{baseUsername}{suffix}";
                    suffix++;
                }

                user = new User
                {
                    Username = finalUsername,
                    Email = cleanEmail,
                    PasswordHash = "GOOGLE_OAUTH_" + Guid.NewGuid().ToString(),
                    DeviceFingerprint = cleanFingerprint,
                    Coins = welcomeCoins,
                    BonusCoins = welcomeBonus,
                    ReferredByUserId = codeResolution.ReferrerUser?.Id,
                    AffiliatePartnerId = codeResolution.Partner?.Id,
                    RegisteredAffiliateCode = codeResolution.Partner?.Code,
                    Level = "Peón de Casona",
                    Experience = 0,
                    CreatedAt = DateTime.UtcNow,
                    GoogleId = googleId,
                    AvatarUrl = picture,
                    IsActive = true
                };

                _context.Users.Add(user);
                await _context.SaveChangesAsync();

                await RecordRegistrationRedemptionAsync(user, codeResolution);
            }
            else
            {
                if (!user.IsActive)
                {
                    return BadRequest(new { message = "La cuenta se encuentra inactiva." });
                }
                if (string.IsNullOrWhiteSpace(user.DeviceFingerprint) && !string.IsNullOrWhiteSpace(dto.DeviceFingerprint))
                {
                    user.DeviceFingerprint = dto.DeviceFingerprint.Trim();
                    await _context.SaveChangesAsync();
                }
                if (!string.IsNullOrEmpty(picture) && string.IsNullOrEmpty(user.AvatarUrl))
                {
                    user.AvatarUrl = picture;
                    await _context.SaveChangesAsync();
                }
                if (!string.IsNullOrEmpty(googleId) && string.IsNullOrEmpty(user.GoogleId))
                {
                    user.GoogleId = googleId;
                    await _context.SaveChangesAsync();
                }
            }

            var totalMatches = user.Wins + user.Losses;
            var winRate = totalMatches > 0 ? Math.Round((double)user.Wins / totalMatches * 100, 1) : 0;
            var calculatedLevel = user.GetCalculatedLevel();

            if (user.Level != calculatedLevel)
            {
                user.Level = calculatedLevel;
                await _context.SaveChangesAsync();
            }

            return Ok(new AuthResponseDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                Coins = user.Coins,
                BonusCoins = user.BonusCoins,
                RetirableCoins = user.GetRetirableCoins(),
                Wins = user.Wins,
                Losses = user.Losses,
                WinRate = winRate,
                Level = calculatedLevel,
                Experience = user.Experience,
                AvatarUrl = user.AvatarUrl,
                IsDeviceAlreadyUsed = user.Coins == 0,
                Message = user.Coins == 0
                    ? "Autenticación con Google exitosa. Saldo inicial de 0 monedas por registrarse en un dispositivo previamente utilizado."
                    : "Autenticación con Google exitosa."
            });
        }

        [HttpGet("profile/{id}")]
        public async Task<IActionResult> GetProfile(int id)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            bool isAdminCaller = PericonAPI.Classes.AdminSecurity.IsAuthorizedAdmin(Request);

            var totalMatches = user.Wins + user.Losses;
            var winRate = totalMatches > 0 ? Math.Round((double)user.Wins / totalMatches * 100, 1) : 0;
            var calculatedLevel = user.GetCalculatedLevel();

            if (user.Level != calculatedLevel)
            {
                user.Level = calculatedLevel;
                await _context.SaveChangesAsync();
            }

            return Ok(new AuthResponseDto
            {
                Id = user.Id,
                Username = user.Username,
                Email = isAdminCaller ? user.Email : string.Empty,
                PhoneNumber = isAdminCaller ? user.PhoneNumber : null,
                Coins = user.Coins,
                BonusCoins = user.BonusCoins,
                RetirableCoins = user.GetRetirableCoins(),
                Wins = user.Wins,
                Losses = user.Losses,
                WinRate = winRate,
                Level = calculatedLevel,
                Experience = user.Experience,
                AvatarUrl = user.AvatarUrl,
                Message = "Perfil obtenido."
            });
        }

        [HttpPost("reset-password")]
        public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto dto)
        {
            if (!ModelState.IsValid)
            {
                return BadRequest(ModelState);
            }

            var clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            var identifier = dto.Identifier.Trim().ToLowerInvariant();

            if (!PericonAPI.Classes.UserConcurrencyLock.CheckRateLimit($"reset_ip_{clientIp}", 5, TimeSpan.FromMinutes(15)) ||
                !PericonAPI.Classes.UserConcurrencyLock.CheckRateLimit($"reset_id_{identifier}", 4, TimeSpan.FromMinutes(15)))
            {
                return BadRequest(new { message = "Has excedido el número máximo de intentos de recuperación. Por seguridad, espera 15 minutos." });
            }

            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email.ToLower() == identifier || u.Username.ToLower() == identifier);

            if (user == null)
            {
                return NotFound(new { message = "No se encontró ningún usuario con ese correo o nombre de usuario." });
            }

            if (user.IsAdmin || user.Username.ToLowerInvariant() == "guardian")
            {
                return BadRequest(new { message = "Por políticas de seguridad, las cuentas administrativas no pueden restablecer contraseña desde este formulario." });
            }

            if (!string.IsNullOrEmpty(user.PasswordHash) && user.PasswordHash.StartsWith("GOOGLE_OAUTH_"))
            {
                return BadRequest(new { message = "Esta cuenta utiliza inicio de sesión con Google. Inicia sesión con el botón 'Continuar con Google'." });
            }

            static string CleanDigits(string? phone)
            {
                if (string.IsNullOrWhiteSpace(phone)) return string.Empty;
                var digits = new string(phone.Where(char.IsDigit).ToArray());
                if (digits.StartsWith("58") && digits.Length > 10) digits = digits.Substring(2);
                if (digits.StartsWith("0") && digits.Length > 10) digits = digits.Substring(1);
                return digits;
            }

            var userPhoneClean = CleanDigits(user.PhoneNumber);
            var inputPhoneClean = CleanDigits(dto.PhoneNumber);

            if (string.IsNullOrEmpty(userPhoneClean) || string.IsNullOrEmpty(inputPhoneClean) || userPhoneClean != inputPhoneClean)
            {
                return BadRequest(new { message = "El número de WhatsApp no coincide con el registrado en esta cuenta." });
            }

            if (string.IsNullOrWhiteSpace(dto.NewPassword) || dto.NewPassword.Length < 6)
            {
                return BadRequest(new { message = "La nueva contraseña debe tener al menos 6 caracteres." });
            }

            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(dto.NewPassword);
            await _context.SaveChangesAsync();

            return Ok(new { message = "¡Contraseña restablecida exitosamente! Ya puedes iniciar sesión con tu nueva clave." });
        }

        private sealed class RegistrationCodeResolution
        {
            public AffiliatePartner? Partner { get; set; }
            public PromoCode? Promo { get; set; }
            public User? ReferrerUser { get; set; }
            public int RewardCoins { get; set; }
        }

        private async Task<RegistrationCodeResolution> ResolveRegistrationCodeAsync(string? rawCode, bool isDeviceAlreadyUsed)
        {
            var res = new RegistrationCodeResolution();
            if (string.IsNullOrWhiteSpace(rawCode)) return res;

            var cleanCode = rawCode.Trim().ToUpperInvariant();

            // 1. Prioridad: Restaurante / Aliado QR activo (vincula al jugador incluso si el dispositivo ya fue usado;
            //    el bono de monedas gratis solo se acredita si es dispositivo nuevo para prevenir multi-cuentas)
            var partner = await _context.AffiliatePartners.FirstOrDefaultAsync(p => p.Code == cleanCode && p.IsActive);
            if (partner != null)
            {
                res.Partner = partner;
                res.RewardCoins = isDeviceAlreadyUsed ? 0 : Math.Max(0, partner.BonusCoinsReward);
                return res;
            }

            if (isDeviceAlreadyUsed) return res;

            // 2. Cupón promocional
            var promo = await _context.PromoCodes.FirstOrDefaultAsync(p => p.Code == cleanCode);
            if (promo != null && promo.IsActive && (!promo.ExpiresAt.HasValue || promo.ExpiresAt.Value > DateTime.UtcNow) && promo.TimesUsed < promo.MaxUses)
            {
                res.Promo = promo;
                res.RewardCoins = promo.CoinsReward;
                return res;
            }

            // 3. Referido jugador-a-jugador
            var referrer = await _context.Users.FirstOrDefaultAsync(u =>
                (u.ReferralCode != null && u.ReferralCode.ToUpper() == cleanCode) ||
                u.Username.ToUpper() == cleanCode);
            if (referrer != null)
            {
                res.ReferrerUser = referrer;
                res.RewardCoins = 100;
            }

            return res;
        }

        private async Task RecordRegistrationRedemptionAsync(User user, RegistrationCodeResolution res)
        {
            if (res.Promo != null && res.RewardCoins > 0)
            {
                res.Promo.TimesUsed += 1;
                _context.PromoCodeRedemptions.Add(new PromoCodeRedemption
                {
                    PromoCodeId = res.Promo.Id,
                    UserId = user.Id,
                    CoinsAwarded = res.RewardCoins,
                    RedeemedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();
            }
            else if (res.ReferrerUser != null)
            {
                _context.ReferralRecords.Add(new ReferralRecord
                {
                    ReferrerUserId = res.ReferrerUser.Id,
                    ReferredUserId = user.Id,
                    ReferralCode = res.ReferrerUser.ReferralCode ?? res.ReferrerUser.Username.ToUpper(),
                    ReferredUsername = user.Username,
                    CoinsAwardedReferred = res.RewardCoins,
                    CoinsAwardedReferrer = 150,
                    Status = "Pendiente",
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();
            }
        }
    }
}
