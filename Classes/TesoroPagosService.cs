using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace PericonAPI.Classes
{
    public interface ITesoroPagosService
    {
        Task<(bool Success, bool Approved, string Message)> ValidatePaymentAsync(decimal amountBs, string? originBank, string? originPhone, string reference);
    }

    public class TesoroPagosService : ITesoroPagosService
    {
        private readonly ILogger<TesoroPagosService> _logger;
        private readonly IConfiguration _config;
        private readonly SemaphoreSlim _lock = new(1, 1);

        private const string BASE_URL = "https://tesoropagos.bt.com.ve";
        private const string SUCURSAL_DEFAULT = "01597001";
        private const string CAJA_DEFAULT = "03";
        private const string PASSWORD_DEFAULT = "0000";

        public TesoroPagosService(ILogger<TesoroPagosService> logger, IConfiguration config)
        {
            _logger = logger;
            _config = config;
        }

        private HttpClient CreateFreshHttpClient()
        {
            var handler = new HttpClientHandler
            {
                CookieContainer = new CookieContainer(),
                UseCookies = true,
                AllowAutoRedirect = true,
                ServerCertificateCustomValidationCallback = (sender, cert, chain, sslPolicyErrors) => true
            };

            var client = new HttpClient(handler)
            {
                BaseAddress = new Uri(BASE_URL),
                Timeout = TimeSpan.FromSeconds(25)
            };

            client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.Add("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            client.DefaultRequestHeaders.Add("Accept-Language", "es-ES,es;q=0.9");

            return client;
        }

        private string ExtractBankCode(string? bank)
        {
            if (string.IsNullOrWhiteSpace(bank)) return "0102"; // Default Venezuela
            var match = Regex.Match(bank, @"\b(\d{4})\b");
            if (match.Success) return match.Groups[1].Value;
            return "0102";
        }

        private string CleanPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return "04120000000";
            var clean = Regex.Replace(phone, @"[^\d]", "");
            if (clean.Length == 10 && clean.StartsWith("4")) clean = "0" + clean;
            if (clean.Length > 11) clean = clean.Substring(clean.Length - 11);
            if (clean.Length < 11) clean = clean.PadLeft(11, '0');
            return clean;
        }

        private string CleanReference(string? reference)
        {
            if (string.IsNullOrWhiteSpace(reference)) return "000000";
            var digits = Regex.Replace(reference, @"[^\d]", "");
            if (digits.Length >= 6) return digits.Substring(digits.Length - 6);
            return digits.PadLeft(6, '0');
        }

        private string FormatAmount(decimal amount)
        {
            // Tesoro Pagos formatCurrency: Ej. "800,00" o "1.500,00"
            return amount.ToString("N2", new CultureInfo("es-VE"));
        }

        private static string? ExtractAlertText(string html)
        {
            var match = Regex.Match(html, @"role=""alert""[^>]*>([\s\S]*?)</div>", RegexOptions.IgnoreCase);
            if (!match.Success) return null;
            var text = Regex.Replace(match.Groups[1].Value, @"<[^>]+>", " ");
            text = Regex.Replace(text, @"\s+", " ").Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }

        private static string? ExtractLogoutToken(string html)
        {
            var logoutMatch = Regex.Match(html, @"id=""logout-form""[^>]*>[\s\S]*?name=""_token""\s+value=""([^""]+)""", RegexOptions.IgnoreCase);
            if (logoutMatch.Success) return logoutMatch.Groups[1].Value;
            var anyToken = Regex.Match(html, @"name=""_token""\s+value=""([^""]+)""");
            return anyToken.Success ? anyToken.Groups[1].Value : null;
        }

        private async Task<(bool Ok, string? ErrorAlert, string? LogoutToken)> LoginSessionAsync(HttpClient client, string sucursal, string caja, string password)
        {
            _logger.LogInformation("[TesoroPagos] Iniciando sesión en Banco del Tesoro (Sucursal {Sucursal}, Caja {Caja})...", sucursal, caja);

            var loginGetResp = await client.GetAsync("/login");
            var loginHtml = await loginGetResp.Content.ReadAsStringAsync();

            var tokenMatch = Regex.Match(loginHtml, @"name=""_token""\s+value=""([^""]+)""");
            if (!tokenMatch.Success)
            {
                _logger.LogWarning("[TesoroPagos] No se encontró token CSRF en /login");
                return (false, null, null);
            }

            using var postContent = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "_token", tokenMatch.Groups[1].Value },
                { "security_code", sucursal },
                { "box_number", caja },
                { "password", password }
            });
            using var postReq = new HttpRequestMessage(HttpMethod.Post, "/login") { Content = postContent };
            postReq.Headers.Referrer = new Uri($"{BASE_URL}/login");
            postReq.Headers.TryAddWithoutValidation("Origin", BASE_URL);

            var loginPostResp = await client.SendAsync(postReq);
            var postHtml = await loginPostResp.Content.ReadAsStringAsync();
            var finalUri = loginPostResp.RequestMessage?.RequestUri?.ToString() ?? "";

            if (finalUri.Contains("dashboard", StringComparison.OrdinalIgnoreCase) ||
                finalUri.Contains("pago-movil", StringComparison.OrdinalIgnoreCase) ||
                postHtml.Contains("form-confirmacion-pago", StringComparison.OrdinalIgnoreCase) ||
                postHtml.Contains("btn-validar-pago", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("[TesoroPagos] ¡Sesión iniciada con éxito en Caja {Caja}!", caja);
                return (true, null, ExtractLogoutToken(postHtml));
            }

            var alertText = ExtractAlertText(postHtml);
            _logger.LogWarning("[TesoroPagos] Caja {Caja} rechazó login (URL: {Url}, Alerta: {Alerta})",
                caja, finalUri, alertText ?? "sin detalle");
            return (false, alertText, null);
        }

        private async Task LogoutSessionAsync(HttpClient client, string caja, string? knownToken)
        {
            try
            {
                var token = knownToken;
                if (string.IsNullOrWhiteSpace(token))
                {
                    var pmCheck = await client.GetAsync("/pago-movil");
                    var pmBody = await pmCheck.Content.ReadAsStringAsync();
                    token = ExtractLogoutToken(pmBody);
                }

                if (string.IsNullOrWhiteSpace(token))
                {
                    _logger.LogWarning("[TesoroPagos] No se encontró CSRF token para cerrar sesión en Caja {Caja}", caja);
                    return;
                }

                using var logoutContent = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "_token", token }
                });
                using var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/logout") { Content = logoutContent };
                logoutReq.Headers.Referrer = new Uri($"{BASE_URL}/pago-movil");
                logoutReq.Headers.TryAddWithoutValidation("Origin", BASE_URL);

                var logoutRes = await client.SendAsync(logoutReq);
                _logger.LogInformation("[TesoroPagos] Sesión cerrada automáticamente en Caja {Caja} (HTTP {Status}).", caja, (int)logoutRes.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TesoroPagos] Error cerrando sesión en Caja {Caja}", caja);
            }
        }

        public async Task<(bool Success, bool Approved, string Message)> ValidatePaymentAsync(decimal amountBs, string? originBank, string? originPhone, string reference)
        {
            await _lock.WaitAsync();
            var sucursal = (_config["TesoroPagos:Sucursal"] ?? SUCURSAL_DEFAULT).Trim();
            var caja = (_config["TesoroPagos:Caja"] ?? CAJA_DEFAULT).Trim();
            var password = (_config["TesoroPagos:Password"] ?? PASSWORD_DEFAULT).Trim();

            using var client = CreateFreshHttpClient();
            bool loggedIn = false;
            string? logoutToken = null;

            try
            {
                var auth = await LoginSessionAsync(client, sucursal, caja, password);
                logoutToken = auth.LogoutToken;

                if (!auth.Ok)
                {
                    var alertUpper = (auth.ErrorAlert ?? "").ToUpperInvariant();
                    if (alertUpper.Contains("SESION ABIERTA") || alertUpper.Contains("SESIÓN ACTIVA") || alertUpper.Contains("SESION ACTIVA"))
                    {
                        return (false, false, $"La Caja {caja} de Banco del Tesoro reporta una sesión abierta ({auth.ErrorAlert}). Cierra la sesión activa o registra el comprobante para revisión.");
                    }

                    return (false, false, !string.IsNullOrWhiteSpace(auth.ErrorAlert)
                        ? $"Banco del Tesoro respondió: {auth.ErrorAlert}"
                        : "No se pudo establecer conexión segura con el Banco del Tesoro");
                }

                loggedIn = true;

                var cleanBank = ExtractBankCode(originBank);
                var cleanPhone = CleanPhone(originPhone);
                var cleanRef = CleanReference(reference);
                var cleanAmount = FormatAmount(amountBs);

                _logger.LogInformation("[TesoroPagos] Validando pago (Caja {Caja}): Monto={Monto}, Banco={Banco}, Teléfono={Telefono}, Ref={Ref}",
                    caja, cleanAmount, cleanBank, cleanPhone, cleanRef);

                // 1. Obtener CSRF token fresco de /pago-movil
                var pmResp = await client.GetAsync("/pago-movil");
                var pmHtml = await pmResp.Content.ReadAsStringAsync();
                logoutToken = ExtractLogoutToken(pmHtml) ?? logoutToken;

                var formTokenMatch = Regex.Match(pmHtml, @"id=""form-confirmacion-pago""[^>]*>.*?name=""_token""\s+value=""([^""]+)""", RegexOptions.Singleline);
                string formToken = formTokenMatch.Success
                    ? formTokenMatch.Groups[1].Value
                    : Regex.Match(pmHtml, @"<meta\s+name=""csrf-token""\s+content=""([^""]+)""", RegexOptions.IgnoreCase).Groups[1].Value;

                if (string.IsNullOrWhiteSpace(formToken) || pmResp.RequestMessage?.RequestUri?.ToString().Contains("login", StringComparison.OrdinalIgnoreCase) == true)
                {
                    _logger.LogWarning("[TesoroPagos] No se pudo obtener el token de formulario en /pago-movil");
                    return (false, false, "Error obteniendo token de validación bancario");
                }

                // 2. Enviar validación a /pago-movil
                using var valContent = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    { "_token", formToken },
                    { "monto", cleanAmount },
                    { "banco", cleanBank },
                    { "telefono", cleanPhone },
                    { "referencia", cleanRef }
                });
                using var valReq = new HttpRequestMessage(HttpMethod.Post, "/pago-movil") { Content = valContent };
                valReq.Headers.Referrer = new Uri($"{BASE_URL}/pago-movil");
                valReq.Headers.TryAddWithoutValidation("Origin", BASE_URL);

                var valResp = await client.SendAsync(valReq);
                var valHtml = await valResp.Content.ReadAsStringAsync();
                logoutToken = ExtractLogoutToken(valHtml) ?? logoutToken;

                _logger.LogInformation("[TesoroPagos] Respuesta HTTP de validación: {Status}, longitud {Length}", valResp.StatusCode, valHtml.Length);

                // 3. Analizar respuesta del banco
                if (valHtml.Contains("Pago Movil No encontrado", StringComparison.OrdinalIgnoreCase) ||
                    valHtml.Contains("no encontrado", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogInformation("[TesoroPagos] Resultado: Pago NO encontrado en el banco");
                    return (true, false, "Pago no encontrado en Banco del Tesoro. Verifica el monto, banco emisor y referencia.");
                }

                if (valHtml.Contains("Confirmado", StringComparison.OrdinalIgnoreCase) ||
                    valHtml.Contains("Aprobado", StringComparison.OrdinalIgnoreCase) ||
                    valHtml.Contains("Exitoso", StringComparison.OrdinalIgnoreCase) ||
                    valHtml.Contains("Pago Movil Confirmado", StringComparison.OrdinalIgnoreCase) ||
                    (valHtml.Contains("border-green") && !valHtml.Contains("border-red")))
                {
                    _logger.LogInformation("[TesoroPagos] Resultado: ¡PAGO CONFIRMADO EXITOSAMENTE PARA REF {Ref}!", cleanRef);
                    return (true, true, "Pago móvil confirmado y verificado con éxito en Banco del Tesoro");
                }

                if (valHtml.Contains("Sesión Expirada", StringComparison.OrdinalIgnoreCase) ||
                    valHtml.Contains("sesion expirada", StringComparison.OrdinalIgnoreCase) ||
                    valResp.RequestMessage?.RequestUri?.ToString().Contains("login", StringComparison.OrdinalIgnoreCase) == true)
                {
                    _logger.LogWarning("[TesoroPagos] Sesión expiró durante la consulta.");
                    return (false, false, "La sesión bancaria se renovó. Por favor intenta de nuevo en unos segundos.");
                }

                _logger.LogWarning("[TesoroPagos] Respuesta indeterminada de Tesoro Pagos para Ref {Ref}. Guardado para revisión", cleanRef);
                return (false, false, "El banco no devolvió un estado concluyente inmediato.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[TesoroPagos] Excepción en ValidatePaymentAsync");
                return (false, false, $"Error técnico al consultar el banco: {ex.Message}");
            }
            finally
            {
                if (loggedIn)
                {
                    await LogoutSessionAsync(client, caja, logoutToken);
                }
                _lock.Release();
            }
        }
    }
}
