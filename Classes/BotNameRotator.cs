using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Classes
{
    public static class BotNameRotator
    {
        public const string SettingEnabledKey = "BotAutoRotateEnabled";
        public const string SettingLastRotateKey = "BotLastAutoRotateUtc";
        private static readonly TimeSpan RotationInterval = TimeSpan.FromHours(24);
        private static readonly SemaphoreSlim RotateLock = new SemaphoreSlim(1, 1);

        // Pool amplio de nombres realistas venezolanos/casuales para que los bots no se repitan en semanas
        private static readonly string[] RealisticBotNames = new[]
        {
            "Carlos_M", "Jhonatan92", "Nairobi_V", "LuisFer", "Yoselin_R", "Andres_24",
            "Maikel_C", "Katiuska", "Daniela_G", "Rafaelito", "Kervin_07", "Gaby_L",
            "Wilmer_S", "Darwing_Z", "Yulexis", "Junior_M", "Edixon_V", "Oriana_P",
            "Keiber_X", "ValentinaR", "Jesus_A", "Fabian_95", "Dayana_K", "Hector_88",
            "Genesis_T", "Brayan_C", "Samuel_V", "Mireya_L", "Victor_J", "AlejandraM",
            "Enderson", "Leonel_P", "Yelitza", "Kleiver", "Paola_21", "CristianR",
            "Estefany", "Dany_Pro", "Deivis_89", "Norkis_M", "Alirio_J", "Yurimar",
            "Darwin_G", "Romer_04", "Grecia_C", "Armando_B", "Yenni_S", "Anyelo_K",
            "Nestor_90", "Marian_V", "Kleyber", "Roimer_77", "Lilibeth", "Johan_33",
            "Nairoby", "Franklin_D", "Zuleima", "Yender_M", "Dario_15", "Susej_R",
            "Yohana_C", "Ender_09", "Marisol_G", "ReinaldoT", "Keila_84", "Wiston_P",
            "Roxana_V", "Yoel_Llanero", "Barbara_M", "Cesar_19", "Karina_B", "Greivis_R",
            "Yorman_22", "Andreina_F", "Yeferson", "Veronica_S", "Argenis_D", "Yolibeth"
        };

        private static readonly HashSet<string> ReservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "guardian", "admin", "administrador", "sistema", "system", "bot", "soporte"
        };

        public class RotationStatusDto
        {
            public bool AutoRotateEnabled { get; set; } = true;
            public DateTime? LastRotateUtc { get; set; }
            public DateTime? NextRotateUtc { get; set; }
            public string LastRotateVzla { get; set; } = "Pendiente";
            public string NextRotateVzla { get; set; } = "En breve";
        }

        public class RotationResultDto
        {
            public bool Rotated { get; set; }
            public string Message { get; set; } = string.Empty;
            public List<(int BotId, string OldName, string NewName)> Changes { get; set; } = new();
            public RotationStatusDto Status { get; set; } = new();
        }

        private static DateTime? ParseUtc(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (DateTime.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            {
                return DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            }
            return null;
        }

        private static string FormatVzla(DateTime utc)
        {
            var vzla = utc.AddHours(-4);
            return vzla.ToString("dd/MM/yyyy hh:mm tt") + " (VET)";
        }

        public static async Task<RotationStatusDto> GetStatusAsync(AppDbContext db, CancellationToken ct = default)
        {
            var settings = await db.SystemSettings
                .Where(s => s.Key == SettingEnabledKey || s.Key == SettingLastRotateKey)
                .ToListAsync(ct);

            var enabledRaw = settings.FirstOrDefault(s => s.Key == SettingEnabledKey)?.Value;
            bool enabled = !string.Equals(enabledRaw, "false", StringComparison.OrdinalIgnoreCase);

            var lastUtc = ParseUtc(settings.FirstOrDefault(s => s.Key == SettingLastRotateKey)?.Value);
            DateTime? nextUtc = lastUtc.HasValue ? lastUtc.Value.Add(RotationInterval) : null;

            return new RotationStatusDto
            {
                AutoRotateEnabled = enabled,
                LastRotateUtc = lastUtc,
                NextRotateUtc = nextUtc,
                LastRotateVzla = lastUtc.HasValue ? FormatVzla(lastUtc.Value) : "Nunca",
                NextRotateVzla = !enabled
                    ? "Pausado"
                    : (nextUtc.HasValue ? FormatVzla(nextUtc.Value) : "Próxima verificación")
            };
        }

        public static async Task<RotationResultDto> EnsureDailyRotationAsync(AppDbContext db, bool force = false, CancellationToken ct = default)
        {
            await RotateLock.WaitAsync(ct);
            try
            {
                var settings = await db.SystemSettings
                    .Where(s => s.Key == SettingEnabledKey || s.Key == SettingLastRotateKey)
                    .ToListAsync(ct);

                var enabledSetting = settings.FirstOrDefault(s => s.Key == SettingEnabledKey);
                bool enabled = enabledSetting == null || !string.Equals(enabledSetting.Value, "false", StringComparison.OrdinalIgnoreCase);

                var lastSetting = settings.FirstOrDefault(s => s.Key == SettingLastRotateKey);
                var lastUtc = ParseUtc(lastSetting?.Value);
                var nowUtc = DateTime.UtcNow;

                if (!force)
                {
                    if (!enabled)
                    {
                        return new RotationResultDto
                        {
                            Rotated = false,
                            Message = "La rotación automática diaria está pausada.",
                            Status = await GetStatusAsync(db, ct)
                        };
                    }

                    if (lastUtc.HasValue && (nowUtc - lastUtc.Value) < RotationInterval)
                    {
                        return new RotationResultDto
                        {
                            Rotated = false,
                            Message = "Aún no han transcurrido 24 horas desde la última rotación.",
                            Status = await GetStatusAsync(db, ct)
                        };
                    }
                }

                var bots = await db.Users
                    .Where(u => u.IsVirtualBot)
                    .OrderBy(u => u.Id)
                    .ToListAsync(ct);

                if (bots.Count == 0)
                {
                    return new RotationResultDto
                    {
                        Rotated = false,
                        Message = "No hay bots virtuales registrados para rotar.",
                        Status = await GetStatusAsync(db, ct)
                    };
                }

                // Evitar colisiones con cualquier usuario humano existente, otros bots o los nombres que ya tienen hoy
                var existingTaken = await db.Users
                    .Select(u => u.Username)
                    .ToListAsync(ct);

                var blocked = new HashSet<string>(ReservedNames, StringComparer.OrdinalIgnoreCase);
                foreach (var name in existingTaken)
                {
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        blocked.Add(name.Trim());
                    }
                }

                // Mezclar el pool con Fisher-Yates para máxima naturalidad cada día
                var pool = RealisticBotNames.ToList();
                for (int i = pool.Count - 1; i > 0; i--)
                {
                    int j = Random.Shared.Next(i + 1);
                    (pool[i], pool[j]) = (pool[j], pool[i]);
                }

                var changes = new List<(int BotId, string OldName, string NewName)>();
                int poolIndex = 0;

                foreach (var bot in bots)
                {
                    string oldName = bot.Username ?? string.Empty;
                    string? chosen = null;

                    while (poolIndex < pool.Count)
                    {
                        var candidate = pool[poolIndex++];
                        if (!blocked.Contains(candidate))
                        {
                            chosen = candidate;
                            break;
                        }
                    }

                    // Fallback seguro si se agotara el pool
                    if (string.IsNullOrEmpty(chosen))
                    {
                        for (int attempt = 0; attempt < 50; attempt++)
                        {
                            var baseName = RealisticBotNames[Random.Shared.Next(RealisticBotNames.Length)];
                            var suffix = Random.Shared.Next(10, 99);
                            var candidate = baseName.Length > 20 ? $"{baseName[..20]}_{suffix}" : $"{baseName}_{suffix}";
                            if (!blocked.Contains(candidate))
                            {
                                chosen = candidate;
                                break;
                            }
                        }
                    }

                    if (!string.IsNullOrEmpty(chosen))
                    {
                        bot.Username = chosen;
                        blocked.Add(chosen);
                        changes.Add((bot.Id, oldName, chosen));
                    }
                }

                if (lastSetting == null)
                {
                    db.SystemSettings.Add(new SystemSetting
                    {
                        Key = SettingLastRotateKey,
                        Value = nowUtc.ToString("O"),
                        UpdatedAt = nowUtc
                    });
                }
                else
                {
                    lastSetting.Value = nowUtc.ToString("O");
                    lastSetting.UpdatedAt = nowUtc;
                }

                if (enabledSetting == null)
                {
                    db.SystemSettings.Add(new SystemSetting
                    {
                        Key = SettingEnabledKey,
                        Value = "true",
                        UpdatedAt = nowUtc
                    });
                }

                await db.SaveChangesAsync(ct);

                var summary = string.Join(", ", changes.Select(c => $"{c.OldName} -> {c.NewName}"));
                Console.WriteLine($"[BotNameRotator] Rotación diaria de bots completada ({changes.Count} bots): {summary}");

                return new RotationResultDto
                {
                    Rotated = changes.Count > 0,
                    Message = $"Se actualizaron {changes.Count} nombres de bots automáticamente.",
                    Changes = changes,
                    Status = new RotationStatusDto
                    {
                        AutoRotateEnabled = enabled,
                        LastRotateUtc = nowUtc,
                        NextRotateUtc = nowUtc.Add(RotationInterval),
                        LastRotateVzla = FormatVzla(nowUtc),
                        NextRotateVzla = enabled ? FormatVzla(nowUtc.Add(RotationInterval)) : "Pausado"
                    }
                };
            }
            finally
            {
                RotateLock.Release();
            }
        }
    }
}
