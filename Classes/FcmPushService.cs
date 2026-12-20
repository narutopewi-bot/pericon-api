using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PericonAPI.Data;

namespace PericonAPI.Classes
{
    public interface IFcmPushService
    {
        bool IsConfigured();
        Task<int> SendToAdminsAsync(string title, string body, string type, string deepLink = "/admin", int? entityId = null);
        Task<int> SendToUserAsync(int userId, string title, string body, string type, string deepLink = "/desk", int? entityId = null);
        Task<int> SendToAllAsync(string title, string body, string type, string deepLink = "/desk");
    }

    public class FcmPushService : IFcmPushService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _config;
        private readonly ILogger<FcmPushService> _logger;
        private readonly object _initLock = new();
        private bool _initialized = false;
        private bool _warnedMissingCredentials = false;

        public const string ALERTS_CHANNEL_ID = "pericon_vip_alerts_v7";

        public FcmPushService(
            IServiceScopeFactory scopeFactory,
            IConfiguration config,
            ILogger<FcmPushService> logger)
        {
            _scopeFactory = scopeFactory;
            _config = config;
            _logger = logger;
        }

        private bool EnsureInitialized()
        {
            if (_initialized) return true;
            lock (_initLock)
            {
                if (_initialized) return true;
                if (FirebaseApp.DefaultInstance != null)
                {
                    _initialized = true;
                    return true;
                }

                // 1. Variable de entorno FIREBASE_SERVICE_ACCOUNT_JSON (Railway PROD)
                var rawEnv = _config["FIREBASE_SERVICE_ACCOUNT_JSON"]
                             ?? Environment.GetEnvironmentVariable("FIREBASE_SERVICE_ACCOUNT_JSON");

                if (!string.IsNullOrWhiteSpace(rawEnv))
                {
                    try
                    {
                        var credential = GoogleCredential.FromJson(rawEnv.Trim());
                        FirebaseApp.Create(new AppOptions { Credential = credential });
                        _initialized = true;
                        _logger.LogInformation("[FCM] Inicializado correctamente desde FIREBASE_SERVICE_ACCOUNT_JSON.");
                        return true;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "[FCM] Error parseando FIREBASE_SERVICE_ACCOUNT_JSON.");
                    }
                }

                // 2. Archivo local firebase-service-account.json
                var candidatePaths = new[]
                {
                    Path.Combine(Directory.GetCurrentDirectory(), "firebase-service-account.json"),
                    Path.Combine(AppContext.BaseDirectory, "firebase-service-account.json")
                };

                foreach (var path in candidatePaths)
                {
                    if (File.Exists(path))
                    {
                        try
                        {
                            var credential = GoogleCredential.FromFile(path);
                            FirebaseApp.Create(new AppOptions { Credential = credential });
                            _initialized = true;
                            _logger.LogInformation("[FCM] Inicializado correctamente desde {Path}.", path);
                            return true;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "[FCM] Error leyendo archivo {Path}.", path);
                        }
                    }
                }

                if (!_warnedMissingCredentials)
                {
                    _warnedMissingCredentials = true;
                    _logger.LogWarning("[FCM] No se encontró FIREBASE_SERVICE_ACCOUNT_JSON ni firebase-service-account.json. Push en pantalla bloqueada en espera de credenciales.");
                }
                return false;
            }
        }

        public bool IsConfigured() => EnsureInitialized();

        public async Task<int> SendToAdminsAsync(string title, string body, string type, string deepLink = "/admin", int? entityId = null)
        {
            if (!EnsureInitialized()) return 0;

            List<string> tokens;
            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                tokens = await db.DevicePushTokens
                    .Where(t => t.IsAdmin && t.FcmToken != "")
                    .Select(t => t.FcmToken)
                    .Distinct()
                    .ToListAsync();
            }

            return await SendToTokensAsync(tokens, title, body, type, deepLink, entityId);
        }

        public async Task<int> SendToUserAsync(int userId, string title, string body, string type, string deepLink = "/desk", int? entityId = null)
        {
            if (userId <= 0 || !EnsureInitialized()) return 0;

            List<string> tokens;
            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                tokens = await db.DevicePushTokens
                    .Where(t => t.UserId == userId && t.FcmToken != "")
                    .Select(t => t.FcmToken)
                    .Distinct()
                    .ToListAsync();
            }

            return await SendToTokensAsync(tokens, title, body, type, deepLink, entityId);
        }

        public async Task<int> SendToAllAsync(string title, string body, string type, string deepLink = "/desk")
        {
            if (!EnsureInitialized()) return 0;

            List<string> tokens;
            using (var scope = _scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                tokens = await db.DevicePushTokens
                    .Where(t => t.FcmToken != "")
                    .Select(t => t.FcmToken)
                    .Distinct()
                    .ToListAsync();
            }

            return await SendToTokensAsync(tokens, title, body, type, deepLink, null);
        }

        private async Task<int> SendToTokensAsync(List<string> tokens, string title, string body, string type, string deepLink, int? entityId)
        {
            if (tokens.Count == 0) return 0;

            int sent = 0;
            var invalidTokens = new List<string>();

            // Firebase SendEachForMulticastAsync acepta hasta 500 tokens por lote
            for (int i = 0; i < tokens.Count; i += 500)
            {
                var batch = tokens.Skip(i).Take(500).ToList();
                var data = new Dictionary<string, string>
                {
                    { "type", type },
                    { "deepLink", deepLink },
                    { "title", title },
                    { "body", body }
                };
                if (entityId.HasValue)
                {
                    data["entityId"] = entityId.Value.ToString();
                }

                var message = new MulticastMessage
                {
                    Tokens = batch,
                    Notification = new Notification
                    {
                        Title = title,
                        Body = body
                    },
                    Data = data,
                    Android = new AndroidConfig
                    {
                        Priority = Priority.High,
                        TimeToLive = TimeSpan.FromHours(1),
                        Notification = new AndroidNotification
                        {
                            ChannelId = ALERTS_CHANNEL_ID,
                            Sound = "default",
                            Priority = NotificationPriority.MAX,
                            Visibility = NotificationVisibility.PUBLIC,
                            DefaultVibrateTimings = true
                        }
                    }
                };

                try
                {
                    var response = await FirebaseMessaging.DefaultInstance.SendEachForMulticastAsync(message);
                    sent += response.SuccessCount;

                    for (int idx = 0; idx < response.Responses.Count; idx++)
                    {
                        var r = response.Responses[idx];
                        if (!r.IsSuccess && r.Exception is FirebaseMessagingException fme)
                        {
                            if (fme.MessagingErrorCode == MessagingErrorCode.Unregistered ||
                                fme.MessagingErrorCode == MessagingErrorCode.InvalidArgument)
                            {
                                invalidTokens.Add(batch[idx]);
                            }
                            else
                            {
                                _logger.LogWarning("[FCM] Error enviando a token: {Code} - {Msg}", fme.MessagingErrorCode, fme.Message);
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "[FCM] Excepción en SendEachForMulticastAsync");
                }
            }

            if (invalidTokens.Count > 0)
            {
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var toDelete = await db.DevicePushTokens
                        .Where(t => invalidTokens.Contains(t.FcmToken))
                        .ToListAsync();
                    if (toDelete.Count > 0)
                    {
                        db.DevicePushTokens.RemoveRange(toDelete);
                        await db.SaveChangesAsync();
                        _logger.LogInformation("[FCM] Eliminados {Count} tokens inválidos/desregistrados.", toDelete.Count);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[FCM] No se pudieron limpiar tokens inválidos.");
                }
            }

            return sent;
        }
    }
}
