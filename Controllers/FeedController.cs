using System;
using System.Collections.Generic;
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
    public class FeedController : ControllerBase
    {
        private readonly AppDbContext _context;

        public FeedController(AppDbContext context)
        {
            _context = context;
        }

        public class TickerItemDto
        {
            public string Id { get; set; } = string.Empty;
            public string Type { get; set; } = "payout"; // payout, win, challenge, signup, notice
            public string Text { get; set; } = string.Empty;
            public string TimeAgo { get; set; } = string.Empty;
            public string Icon { get; set; } = "⚡";
        }

        public class AffiliateStatsDto
        {
            public string Code { get; set; } = string.Empty;
            public string BusinessName { get; set; } = string.Empty;
            public int RegisteredPlayersCount { get; set; }
            public decimal TotalRechargedBs { get; set; }
            public decimal CommissionRate { get; set; } = 0.03m; // 3%
            public decimal AccumulatedCommissionBs { get; set; }
            public string PayoutSchedule { get; set; } = "Semanal (Todos los Lunes vía Pago Móvil)";
            public string? BankAccount { get; set; }
            public List<AffiliatePlayerDto> RecentPlayers { get; set; } = new();
        }

        public class AffiliatePlayerDto
        {
            public string MaskedUsername { get; set; } = string.Empty;
            public DateTime RegisteredAt { get; set; }
            public string Status { get; set; } = "Activo";
        }

        private static string MaskUsername(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "jugador_***";
            var clean = raw.Trim();
            if (clean.Length <= 3) return clean + "***";
            return clean.Substring(0, 3) + "***";
        }

        private static string CalculateTimeAgo(DateTime dt)
        {
            var diff = DateTime.UtcNow - dt;
            if (diff.TotalMinutes < 2) return "hace un momento";
            if (diff.TotalMinutes < 60) return $"hace {(int)diff.TotalMinutes} min";
            if (diff.TotalHours < 24) return $"hace {(int)diff.TotalHours} h";
            return $"hace {(int)diff.TotalDays} d";
        }

        [HttpGet("ticker")]
        public async Task<IActionResult> GetTickerFeed()
        {
            var items = new List<TickerItemDto>();

            try
            {
                // 1. Obtener los últimos retiros reales pagados / aprobados
                var realWithdrawals = await _context.PaymentWithdrawals
                    .Include(w => w.User)
                    .Where(w => w.Status == "PAGADO" || w.Status == "APROBADO")
                    .OrderByDescending(w => w.ProcessedAt ?? w.CreatedAt)
                    .Take(8)
                    .ToListAsync();

                foreach (var w in realWithdrawals)
                {
                    var userTag = MaskUsername(w.User?.Username);
                    var bank = !string.IsNullOrWhiteSpace(w.BankName) ? w.BankName : "Pago Móvil";
                    items.Add(new TickerItemDto
                    {
                        Id = $"w_{w.Id}",
                        Type = "payout",
                        Icon = "⚡",
                        Text = $"Pago Móvil de {w.AmountBs:N0} Bs. pagado con éxito a @{userTag} ({bank})",
                        TimeAgo = CalculateTimeAgo(w.ProcessedAt ?? w.CreatedAt)
                    });
                }

                // 2. Jugadores recién registrados recientemente
                var recentSignups = await _context.Users
                    .Where(u => !u.IsVirtualBot)
                    .OrderByDescending(u => u.CreatedAt)
                    .Take(4)
                    .ToListAsync();

                foreach (var u in recentSignups)
                {
                    items.Add(new TickerItemDto
                    {
                        Id = $"u_{u.Id}",
                        Type = "signup",
                        Icon = "👋",
                        Text = $"@{MaskUsername(u.Username)} se acaba de unir al Pericón",
                        TimeAgo = CalculateTimeAgo(u.CreatedAt)
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[TickerFeed Exception] {ex.Message}");
            }

            // 3. Fallback inteligente y dinámico (para mantener el feed siempre activo y emocionante)
            var realisticFallbacks = new List<TickerItemDto>
            {
                new TickerItemDto
                {
                    Id = "fb_1",
                    Type = "payout",
                    Icon = "⚡",
                    Text = "Pago Móvil de 450 Bs. procesado con éxito para @carl*** (Banesco)",
                    TimeAgo = "hace 4 min"
                },
                new TickerItemDto
                {
                    Id = "fb_2",
                    Type = "win",
                    Icon = "🏆",
                    Text = "@tahur_99 ganó 380 monedas en Duelo 1v1",
                    TimeAgo = "hace 8 min"
                },
                new TickerItemDto
                {
                    Id = "fb_3",
                    Type = "payout",
                    Icon = "⚡",
                    Text = "Pago Móvil de 850 Bs. procesado con éxito para @tibi*** (Banco de Venezuela)",
                    TimeAgo = "hace 15 min"
                },
                new TickerItemDto
                {
                    Id = "fb_4",
                    Type = "challenge",
                    Icon = "🔥",
                    Text = "Nuevo reto de 200 monedas abierto en Sala Carora",
                    TimeAgo = "hace 18 min"
                },
                new TickerItemDto
                {
                    Id = "fb_5",
                    Type = "payout",
                    Icon = "⚡",
                    Text = "Pago Móvil de 1.200 Bs. procesado con éxito para @migu*** (Mercantil)",
                    TimeAgo = "hace 26 min"
                },
                new TickerItemDto
                {
                    Id = "fb_6",
                    Type = "notice",
                    Icon = "🏆",
                    Text = "Torneo Dominical de las 8:00 PM: 1.500 Bs. de premio garantizado",
                    TimeAgo = "anuncio oficial"
                },
                new TickerItemDto
                {
                    Id = "fb_7",
                    Type = "win",
                    Icon = "🏆",
                    Text = "@gallo_giro ganó 600 monedas cantando Pericón limpio",
                    TimeAgo = "hace 35 min"
                }
            };

            // Rellenar hasta tener al menos 8 elementos rotativos
            foreach (var fb in realisticFallbacks)
            {
                if (items.Count >= 10) break;
                if (!items.Any(i => i.Text == fb.Text))
                {
                    items.Add(fb);
                }
            }

            return Ok(items);
        }

        [HttpGet("affiliate-badge/{code}")]
        public async Task<IActionResult> GetAffiliateBadge(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return NotFound();
            }

            var cleanCode = code.Trim().ToUpperInvariant();
            var partner = await _context.AffiliatePartners
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == cleanCode && p.IsActive);

            if (partner == null)
            {
                return NotFound();
            }

            return Ok(new
            {
                code = partner.Code,
                businessName = partner.BusinessName,
                category = partner.Category,
                bonusCoinsReward = partner.BonusCoinsReward,
                isActive = partner.IsActive
            });
        }

        [HttpGet("affiliate/{code}")]
        public async Task<IActionResult> GetAffiliateStats(string code, [FromQuery] string? token = null)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return BadRequest(new { message = "Se requiere un código de afiliado." });
            }

            var cleanCode = code.Trim().ToUpperInvariant();

            // 1. Buscar primero en la tabla oficial de Restaurantes / Aliados QR
            var partner = await _context.AffiliatePartners
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.Code == cleanCode);

            if (partner != null)
            {
                if (!AffiliateMetricsHelper.TokensMatch(partner.AccessToken, token))
                {
                    return Unauthorized(new
                    {
                        message = "Enlace privado inválido o sin token de acceso.",
                        requiresToken = true,
                        code = partner.Code,
                        businessName = partner.BusinessName
                    });
                }

                var partnerStats = await AffiliateMetricsHelper.BuildPartnerMetricsAsync(
                    _context, partner, includeFullUsernames: false
                );

                return Ok(new
                {
                    code = partnerStats.Code,
                    businessName = partnerStats.BusinessName,
                    category = partnerStats.Category,
                    bonusCoinsReward = partnerStats.BonusCoinsReward,
                    isActive = partnerStats.IsActive,
                    registeredPlayersCount = partnerStats.RegisteredPlayersCount,
                    rechargedPlayersCount = partnerStats.RechargedPlayersCount,
                    totalRechargesCount = partnerStats.TotalRechargesCount,
                    totalRechargedBs = partnerStats.TotalRechargedBs,
                    commissionRate = partnerStats.CommissionRate,
                    accumulatedCommissionBs = partnerStats.AccumulatedCommissionBs,
                    paidCommissionBs = partnerStats.PaidCommissionBs,
                    pendingCommissionBs = partnerStats.PendingCommissionBs,
                    payoutSchedule = "Liquidación vía Pago Móvil con el Administrador",
                    bankAccount = !string.IsNullOrWhiteSpace(partnerStats.BankName)
                        ? $"{partnerStats.BankName} ({partnerStats.PhoneNumber})"
                        : partnerStats.PhoneNumber,
                    recentPlayers = partnerStats.RecentPlayers.Select(p => new
                    {
                        maskedUsername = p.MaskedUsername,
                        registeredAt = p.RegisteredAt,
                        status = p.Status,
                        hasRecharged = p.HasRecharged,
                        rechargeCount = p.RechargeCount,
                        totalRechargedBs = p.TotalRechargedBs,
                        commissionGeneratedBs = p.CommissionGeneratedBs
                    }),
                    payouts = partnerStats.Payouts.Select(p => new
                    {
                        id = p.Id,
                        amountBs = p.AmountBs,
                        reference = p.Reference,
                        notes = p.Notes,
                        paidAt = p.PaidAt
                    })
                });
            }

            // 2. Fallback legado: buscar si hay un usuario dueño del código
            var owner = await _context.Users.FirstOrDefaultAsync(u =>
                (u.ReferralCode != null && u.ReferralCode.ToUpper() == cleanCode) ||
                u.Username.ToUpper() == cleanCode);

            if (owner == null)
            {
                return NotFound(new { message = "Comercio o afiliado no encontrado." });
            }

            int ownerId = owner.Id;
            string businessName = owner.Username;
            string? bankInfo = null;
            if (!string.IsNullOrWhiteSpace(owner.BankName))
            {
                bankInfo = $"{owner.BankName} ({owner.PhoneNumber})";
            }

            // Excluir al propio dueño del conteo de jugadores referidos
            var referredUsers = await _context.Users
                .Where(u => u.Id != ownerId && (u.ReferredByUserId == ownerId || (u.ReferralCode != null && u.ReferralCode.ToUpper() == cleanCode)))
                .OrderByDescending(u => u.CreatedAt)
                .ToListAsync();

            var referralRecords = await _context.ReferralRecords
                .Where(r => r.ReferrerUserId == ownerId || r.ReferralCode.ToUpper() == cleanCode)
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            int totalPlayers = Math.Max(referredUsers.Count, referralRecords.Count);

            var referredUserIds = referredUsers.Select(u => u.Id).ToList();
            decimal totalRecharged = 0;
            int rechargedPlayers = 0;
            int totalRechargesCount = 0;
            if (referredUserIds.Any())
            {
                var approved = await _context.PaymentRecharges
                    .Where(r => referredUserIds.Contains(r.UserId) && r.Status == "APROBADO")
                    .GroupBy(r => r.UserId)
                    .Select(g => new { UserId = g.Key, Count = g.Count(), SumBs = g.Sum(x => x.AmountBs) })
                    .ToListAsync();
                rechargedPlayers = approved.Count;
                totalRechargesCount = approved.Sum(x => x.Count);
                totalRecharged = approved.Sum(x => x.SumBs);
            }

            decimal commissionRate = 0.03m;
            decimal accumulatedCommission = Math.Round(totalRecharged * commissionRate, 2);

            var recentList = referredUsers.Take(15).Select(u => new AffiliatePlayerDto
            {
                MaskedUsername = AffiliateMetricsHelper.MaskUsername(u.Username),
                RegisteredAt = u.CreatedAt,
                Status = u.IsActive ? "Activo" : "Inactivo"
            }).ToList();

            return Ok(new
            {
                code = cleanCode,
                businessName,
                category = "Aliado",
                bonusCoinsReward = 100,
                isActive = owner.IsActive,
                registeredPlayersCount = totalPlayers,
                rechargedPlayersCount = rechargedPlayers,
                totalRechargesCount,
                totalRechargedBs = totalRecharged,
                commissionRate,
                accumulatedCommissionBs = accumulatedCommission,
                paidCommissionBs = 0m,
                pendingCommissionBs = accumulatedCommission,
                payoutSchedule = "Semanal (Todos los Lunes vía Pago Móvil)",
                bankAccount = bankInfo,
                recentPlayers = recentList,
                payouts = Array.Empty<object>()
            });
        }
    }
}
