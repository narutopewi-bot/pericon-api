using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Classes
{
    public class AffiliatePlayerMetricDto
    {
        public string MaskedUsername { get; set; } = string.Empty;
        public string? FullUsername { get; set; }
        public DateTime RegisteredAt { get; set; }
        public string Status { get; set; } = "Activo";
        public bool HasRecharged { get; set; }
        public int RechargeCount { get; set; }
        public decimal TotalRechargedBs { get; set; }
        public decimal CommissionGeneratedBs { get; set; }
    }

    public class AffiliatePayoutItemDto
    {
        public int Id { get; set; }
        public decimal AmountBs { get; set; }
        public string? Reference { get; set; }
        public string? Notes { get; set; }
        public DateTime PaidAt { get; set; }
        public string? CreatedBy { get; set; }
    }

    public class AffiliatePartnerMetricsDto
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public string BusinessName { get; set; } = string.Empty;
        public string Category { get; set; } = "Restaurante";
        public string? OwnerName { get; set; }
        public string? PhoneNumber { get; set; }
        public string? BankName { get; set; }
        public string? Cedula { get; set; }
        public int BonusCoinsReward { get; set; }
        public decimal CommissionRate { get; set; }
        public string AccessToken { get; set; } = string.Empty;
        public string? Notes { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }

        public int RegisteredPlayersCount { get; set; }
        public int RechargedPlayersCount { get; set; }
        public int TotalRechargesCount { get; set; }
        public decimal TotalRechargedBs { get; set; }
        public decimal TotalWithdrawnBs { get; set; }
        public decimal AccumulatedCommissionBs { get; set; }
        public decimal PaidCommissionBs { get; set; }
        public decimal PendingCommissionBs { get; set; }

        public List<AffiliatePlayerMetricDto> RecentPlayers { get; set; } = new();
        public List<AffiliatePayoutItemDto> Payouts { get; set; } = new();
    }

    public static class AffiliateMetricsHelper
    {
        public static string MaskUsername(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "jugador_***";
            var clean = raw.Trim();
            if (clean.Length <= 3) return clean + "***";
            return clean.Substring(0, 3) + "***";
        }

        public static string GenerateAccessToken()
        {
            return Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        }

        public static bool TokensMatch(string? expected, string? provided)
        {
            if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(provided))
                return false;

            var expectedBytes = System.Text.Encoding.UTF8.GetBytes(expected.Trim());
            var providedBytes = System.Text.Encoding.UTF8.GetBytes(provided.Trim());
            return expectedBytes.Length == providedBytes.Length &&
                   CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
        }

        public static async Task<AffiliatePartnerMetricsDto> BuildPartnerMetricsAsync(
            AppDbContext context,
            AffiliatePartner partner,
            bool includeFullUsernames = false)
        {
            var users = await context.Users
                .AsNoTracking()
                .Where(u => u.AffiliatePartnerId == partner.Id)
                .OrderByDescending(u => u.CreatedAt)
                .ToListAsync();

            var userIds = users.Select(u => u.Id).ToList();

            var rechargesByUser = new Dictionary<int, (int Count, decimal SumBs)>();
            decimal totalRechargedBs = 0;
            int totalRechargesCount = 0;
            int rechargedPlayersCount = 0;
            decimal totalWithdrawnBs = 0;

            if (userIds.Any())
            {
                var approvedRechargeRows = await context.PaymentRecharges
                    .AsNoTracking()
                    .Where(r => userIds.Contains(r.UserId) && r.Status == "APROBADO")
                    .Select(r => new { r.UserId, r.AmountBs })
                    .ToListAsync();

                var groupedRecharges = approvedRechargeRows
                    .GroupBy(r => r.UserId)
                    .Select(g => new
                    {
                        UserId = g.Key,
                        Count = g.Count(),
                        SumBs = g.Sum(x => x.AmountBs)
                    })
                    .ToList();

                foreach (var item in groupedRecharges)
                {
                    rechargesByUser[item.UserId] = (item.Count, item.SumBs);
                    totalRechargedBs += item.SumBs;
                    totalRechargesCount += item.Count;
                }
                rechargedPlayersCount = groupedRecharges.Count;

                var paidWithdrawalAmounts = await context.PaymentWithdrawals
                    .AsNoTracking()
                    .Where(w => userIds.Contains(w.UserId) && w.Status == "PAGADO")
                    .Select(w => w.AmountBs)
                    .ToListAsync();
                totalWithdrawnBs = paidWithdrawalAmounts.Sum();
            }

            var payouts = await context.AffiliatePayouts
                .AsNoTracking()
                .Where(p => p.AffiliatePartnerId == partner.Id)
                .OrderByDescending(p => p.PaidAt)
                .Select(p => new AffiliatePayoutItemDto
                {
                    Id = p.Id,
                    AmountBs = p.AmountBs,
                    Reference = p.Reference,
                    Notes = p.Notes,
                    PaidAt = p.PaidAt,
                    CreatedBy = p.CreatedBy
                })
                .ToListAsync();

            decimal accumulatedCommission = Math.Round(totalRechargedBs * partner.CommissionRate, 2);
            decimal paidCommission = payouts.Sum(p => p.AmountBs);
            decimal pendingCommission = Math.Max(0m, Math.Round(accumulatedCommission - paidCommission, 2));

            var playerRows = users.Take(30).Select(u =>
            {
                rechargesByUser.TryGetValue(u.Id, out var rInfo);
                return new AffiliatePlayerMetricDto
                {
                    MaskedUsername = MaskUsername(u.Username),
                    FullUsername = includeFullUsernames ? u.Username : null,
                    RegisteredAt = u.CreatedAt,
                    Status = u.IsActive ? "Activo" : "Inactivo",
                    HasRecharged = rInfo.Count > 0,
                    RechargeCount = rInfo.Count,
                    TotalRechargedBs = rInfo.SumBs,
                    CommissionGeneratedBs = Math.Round(rInfo.SumBs * partner.CommissionRate, 2)
                };
            }).ToList();

            return new AffiliatePartnerMetricsDto
            {
                Id = partner.Id,
                Code = partner.Code,
                BusinessName = partner.BusinessName,
                Category = partner.Category,
                OwnerName = partner.OwnerName,
                PhoneNumber = partner.PhoneNumber,
                BankName = partner.BankName,
                Cedula = partner.Cedula,
                BonusCoinsReward = partner.BonusCoinsReward,
                CommissionRate = partner.CommissionRate,
                AccessToken = includeFullUsernames ? partner.AccessToken : string.Empty,
                Notes = includeFullUsernames ? partner.Notes : null,
                IsActive = partner.IsActive,
                CreatedAt = partner.CreatedAt,
                RegisteredPlayersCount = users.Count,
                RechargedPlayersCount = rechargedPlayersCount,
                TotalRechargesCount = totalRechargesCount,
                TotalRechargedBs = totalRechargedBs,
                TotalWithdrawnBs = totalWithdrawnBs,
                AccumulatedCommissionBs = accumulatedCommission,
                PaidCommissionBs = paidCommission,
                PendingCommissionBs = pendingCommission,
                RecentPlayers = playerRows,
                Payouts = payouts
            };
        }
    }
}
