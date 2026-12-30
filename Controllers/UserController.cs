using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PericonAPI.Classes;
using PericonAPI.Data;
using PericonAPI.Models;

namespace PericonAPI.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class UserController : ControllerBase
    {
        private readonly AppDbContext _context;

        public UserController(AppDbContext context)
        {
            _context = context;
        }

        [HttpGet("active-match")]
        public IActionResult GetActiveMatchForReconnect([FromQuery] string? userId = null, [FromQuery] string? username = null)
        {
            var active = PericonAPI.Hubs.MessagingHub.GetActiveMatchForUser(userId, username);
            if (active == null)
            {
                return Ok(new { hasActiveMatch = false });
            }
            return Ok(active);
        }

        [HttpGet("{identifier}/profile")]
        public async Task<IActionResult> GetProfile(string identifier, [FromQuery] string? email = null, [FromQuery] string? username = null)
        {
            User? user = null;
            if (int.TryParse(identifier, out int id) && id > 0)
            {
                user = await _context.Users.FindAsync(id);
            }

            if (user == null && !string.IsNullOrWhiteSpace(identifier))
            {
                var clean = identifier.Trim().ToLowerInvariant();
                user = await _context.Users.FirstOrDefaultAsync(u =>
                    u.Email.ToLower() == clean ||
                    u.Username.ToLower() == clean);
            }

            if (user == null && !string.IsNullOrWhiteSpace(email))
            {
                var cleanEmail = email.Trim().ToLowerInvariant();
                user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail);
            }

            if (user == null && !string.IsNullOrWhiteSpace(username))
            {
                var cleanUsername = username.Trim().ToLowerInvariant();
                user = await _context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == cleanUsername);
            }

            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            var totalMatches = user.Wins + user.Losses;
            var winRate = totalMatches > 0 ? Math.Round((double)user.Wins / totalMatches * 100, 1) : 0;
            var calculatedLevel = user.GetCalculatedLevel();

            if (user.Level != calculatedLevel)
            {
                user.Level = calculatedLevel;
                await _context.SaveChangesAsync();
            }

            // Blindaje de Privacidad: Nunca exponer el email a terceros no autenticados
            bool isAdmin = PericonAPI.Classes.AdminSecurity.IsAuthorizedAdmin(Request);
            string safeEmail = isAdmin ? user.Email : "";
            if (!isAdmin && !string.IsNullOrEmpty(user.Email))
            {
                var parts = user.Email.Split('@');
                if (parts.Length == 2 && parts[0].Length > 2)
                {
                    safeEmail = $"{parts[0].Substring(0, 2)}***@{parts[1]}";
                }
                else
                {
                    safeEmail = "***";
                }
            }

            return Ok(new
            {
                id = user.Id,
                username = user.Username,
                email = safeEmail,
                coins = user.Coins,
                bonusCoins = user.BonusCoins,
                retirableCoins = user.GetRetirableCoins(),
                tournamentTickets = user.TournamentTickets,
                wins = user.Wins,
                losses = user.Losses,
                totalMatches,
                winRate,
                level = calculatedLevel,
                experience = user.Experience,
                avatarUrl = user.AvatarUrl,
                hasClaimedInstagramReward = user.HasClaimedInstagramReward,
                instagramHandle = user.InstagramHandle,
                createdAt = user.CreatedAt
            });
        }

        [HttpGet("profile")]
        public async Task<IActionResult> GetProfileByQuery([FromQuery] string? id = null, [FromQuery] string? email = null, [FromQuery] string? username = null)
        {
            string identifier = id ?? email ?? username ?? "";
            return await GetProfile(identifier, email, username);
        }

        [HttpPost("record-match")]
        public async Task<IActionResult> RecordMatch([FromBody] RecordMatchDto dto)
        {
            using var _lock = await PericonAPI.Classes.UserConcurrencyLock.AcquireAsync(dto?.UserId ?? 0);

            User? user = null;
            if (dto != null && dto.UserId > 0)
            {
                user = await _context.Users.FindAsync(dto.UserId);
            }

            if (user == null && !string.IsNullOrWhiteSpace(dto?.Email))
            {
                var cleanEmail = dto.Email.Trim().ToLowerInvariant();
                user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == cleanEmail);
            }

            if (user == null && !string.IsNullOrWhiteSpace(dto?.Username))
            {
                var cleanUsername = dto.Username.Trim().ToLowerInvariant();
                user = await _context.Users.FirstOrDefaultAsync(u => u.Username.ToLower() == cleanUsername);
            }

            if (user == null || dto == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            int bet = dto.BetAmount > 0 ? dto.BetAmount : Math.Abs(dto.CoinsChange);
            if (bet <= 0) bet = 100;
            bool wonVerified = dto.Won;

            // Blindaje contra fabricación de monedas: verificar que exista una partida real concluida en MessagingHub (Solitario o 2v2)
            bool authorizedByHub = PericonAPI.Hubs.MessagingHub.TryConsumeAuthorizedMatchRecord(
                user.Id,
                user.Username,
                ref wonVerified,
                ref bet,
                out bool is2v2Match);

            if (!authorizedByHub)
            {
                if (dto.Won || dto.CoinsChange > 0)
                {
                    Console.WriteLine($"[SECURITY] Bloqueado intento no autorizado de acreditar monedas en record-match para User {user.Id} ({user.Username}).");
                    return BadRequest(new { message = "No existe una partida activa verificada en el servidor para acreditar ganancias." });
                }
                // Si es solo descuento de tarifa de sala amistosa (<= 10 monedas)
                bet = Math.Min(bet, 10);
                wonVerified = false;
                is2v2Match = true;
            }

            int coinsBefore = user.Coins;
            int coinsWon = 0;
            int coinsLost = 0;
            int houseCommission = 0;
            int houseProfit = 0;

            if (wonVerified)
            {
                user.Wins += 1;
                if (!user.IsVirtualBot)
                {
                    var (vetStartUtc, vetEndUtc) = VenezuelaTime.GetTodayRangeUtc();
                    if (user.LastDailyWinDate == null || user.LastDailyWinDate.Value < vetStartUtc || user.LastDailyWinDate.Value >= vetEndUtc)
                    {
                        user.DailyWins = 1;
                        user.LastDailyWinDate = DateTime.UtcNow;
                    }
                    else
                    {
                        user.DailyWins += 1;
                    }
                }
                houseCommission = (int)Math.Round(bet * 0.10);
                int userPrize = bet - houseCommission;

                // Si el frontend ya calculó el cambio neto con comisión descontada:
                if (dto.CoinsChange > 0 && dto.CoinsChange <= bet)
                {
                    userPrize = dto.CoinsChange;
                    houseCommission = Math.Max(0, bet - userPrize);
                }

                user.Coins += userPrize;
                coinsWon = userPrize;
                coinsLost = 0;
                houseProfit = -userPrize; // Impacto neto para la casa tras retener el 10% de comisión
            }
            else
            {
                user.Losses += 1;
                int lossDeduction = Math.Min(user.Coins, bet);
                user.Coins -= lossDeduction;
                // Billetera Dual: consumir saldo de cortesía primero
                user.BonusCoins = Math.Max(0, user.BonusCoins - lossDeduction);
                coinsWon = 0;
                coinsLost = lossDeduction;
                houseCommission = 0;
                houseProfit = lossDeduction; // La casa retuvo la apuesta completa
            }

            user.Level = user.GetCalculatedLevel();

            if (!is2v2Match)
            {
                var botRecord = new BotMatchRecord
                {
                    UserId = user.Id,
                    Username = user.Username,
                    BotName = !string.IsNullOrWhiteSpace(dto.BotName) ? dto.BotName : "Pericón (Bot IA)",
                    BetAmount = bet,
                    UserWon = wonVerified,
                    CoinsWon = coinsWon,
                    CoinsLost = coinsLost,
                    HouseCommission = houseCommission,
                    HouseProfit = houseProfit,
                    UserCoinsBefore = coinsBefore,
                    UserCoinsAfter = user.Coins,
                    EndReason = !string.IsNullOrWhiteSpace(dto.EndReason) ? dto.EndReason : (wonVerified ? "Victoria del Jugador (Comisión 10%)" : "Victoria de la Máquina"),
                    CreatedAt = DateTime.UtcNow
                };

                _context.BotMatchRecords.Add(botRecord);
            }
            await _context.SaveChangesAsync();

            // La calibración del Bot ahora es controlada manualmente por el Administrador desde el Panel (Modo Fácil 50-50, Medio 60-40, Difícil 65-35)

            var totalMatches = user.Wins + user.Losses;
            var winRate = totalMatches > 0 ? Math.Round((double)user.Wins / totalMatches * 100, 1) : 0;

            return Ok(new
            {
                id = user.Id,
                username = user.Username,
                coins = user.Coins,
                bonusCoins = user.BonusCoins,
                retirableCoins = user.GetRetirableCoins(),
                tournamentTickets = user.TournamentTickets,
                wins = user.Wins,
                losses = user.Losses,
                totalMatches,
                winRate,
                level = user.Level,
                message = wonVerified ? "¡Victoria registrada con éxito!" : "Partida registrada."
            });
        }

        [HttpPost("claim-daily")]
        public async Task<IActionResult> ClaimDaily([FromBody] ClaimDailyDto dto)
        {
            using var _lock = await PericonAPI.Classes.UserConcurrencyLock.AcquireAsync(dto?.UserId ?? 0);

            var user = await _context.Users.FindAsync(dto?.UserId ?? 0);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (user.LastDailyClaim.HasValue && user.LastDailyClaim.Value.AddHours(20) > DateTime.UtcNow)
            {
                var nextClaimTime = user.LastDailyClaim.Value.AddHours(24);
                var diff = nextClaimTime - DateTime.UtcNow;
                var hoursLeft = Math.Max(1, (int)diff.TotalHours);
                return BadRequest(new { message = $"Ya reclamaste tu recompensa de hoy. Podrás reclamar nuevamente en {hoursLeft} horas." });
            }

            // Protección Anti-Abuso Multicuentas: Una cuenta recién creada no puede farmear monedas sin haber jugado
            if ((DateTime.UtcNow - user.CreatedAt).TotalHours < 24 && (user.Wins + user.Losses) == 0)
            {
                return BadRequest(new { message = "El bono diario de racha se activa tras disputar tu primera partida o después de tus primeras 24 horas de registro." });
            }

            // Protección Anti-Farmeo de Racha/Ruleta del Chivo:
            // Si el usuario ya tiene >= 200 monedas, debe haber disputado al menos 1 partida real por monedas (>= 100)
            // desde su último cobro diario (o últimas 24h) para poder reclamar la Racha Diaria o girar la Ruleta del Chivo.
            if (user.Coins >= 200)
            {
                var sinceUtc = user.LastDailyClaim ?? DateTime.UtcNow.AddHours(-24);
                var unameLower = (user.Username ?? "").Trim().ToLower();

                bool playedPaidBotMatch = await _context.BotMatchRecords.AnyAsync(m =>
                    m.UserId == user.Id &&
                    m.BetAmount >= 100 &&
                    m.CreatedAt >= sinceUtc &&
                    m.EndReason != "Rendicion");

                bool playedPaidPvpMatch = !playedPaidBotMatch && !string.IsNullOrEmpty(unameLower) &&
                    await _context.MatchBetRecords.AnyAsync(m =>
                        !m.IsBotMatch &&
                        m.BetPerPlayer >= 100 &&
                        m.CreatedAt >= sinceUtc &&
                        m.WinnerUsername != "REEMBOLSO" &&
                        (m.PlayerOneName.ToLower() == unameLower ||
                         m.PlayerTwoName.ToLower() == unameLower ||
                         m.WinnerUsername.ToLower() == unameLower ||
                         m.LoserUsername.ToLower() == unameLower));

                if (!playedPaidBotMatch && !playedPaidPvpMatch)
                {
                    return BadRequest(new
                    {
                        message = "Tienes saldo disponible. Juega al menos 1 partida por monedas (Solitario o Duelo 1v1) para desbloquear tu Racha Diaria y la Ruleta del Chivo."
                    });
                }
            }

            // Cálculo de racha: si pasaron más de 48 horas desde el último reclamo, la racha se reinicia a 1
            if (user.LastDailyClaim.HasValue && (DateTime.UtcNow - user.LastDailyClaim.Value).TotalHours > 48)
            {
                user.DailyStreak = 1;
            }
            else
            {
                user.DailyStreak = (user.DailyStreak % 7) + 1;
            }

            int streakBonus = user.DailyStreak switch
            {
                1 => 30,
                2 => 40,
                3 => 50,
                4 => 65,
                5 => 80,
                6 => 100,
                7 => 150, // Giro especial de Ruleta del Chivo
                _ => 30
            };

            user.Coins += streakBonus;
            user.BonusCoins += streakBonus;
            user.LastDailyClaim = DateTime.UtcNow;
            await _context.SaveChangesAsync();

            return Ok(new
            {
                id = user.Id,
                coins = user.Coins,
                bonus = streakBonus,
                streak = user.DailyStreak,
                isRoulette = user.DailyStreak == 7,
                message = user.DailyStreak == 7
                    ? "¡Racha de 7 días completada! 🐐🎰 ¡Has desbloqueado el Giro de la Ruleta del Chivo (+150 monedas)!"
                    : $"¡Día {user.DailyStreak} de Racha! Has recibido {streakBonus} monedas de cortesía. 🐐💰"
            });
        }

        [HttpPost("apply-referral")]
        public async Task<IActionResult> ApplyReferral([FromBody] ApplyReferralDto dto)
        {
            if (dto == null || dto.UserId <= 0 || string.IsNullOrWhiteSpace(dto.Code))
            {
                return BadRequest(new { message = "Código de referido inválido." });
            }

            using var _lock = await PericonAPI.Classes.UserConcurrencyLock.AcquireAsync(dto.UserId);

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (user.ReferredByUserId.HasValue)
            {
                return BadRequest(new { message = "Ya has canjeado un código de referido anteriormente." });
            }

            var cleanCode = dto.Code.Trim().ToUpperInvariant();
            var referrer = await _context.Users.FirstOrDefaultAsync(u => 
                (u.ReferralCode != null && u.ReferralCode.ToUpper() == cleanCode) ||
                u.Username.ToUpper() == cleanCode);

            if (referrer == null || referrer.Id == user.Id)
            {
                return BadRequest(new { message = "Código de referido no encontrado o no puedes auto-referirte." });
            }

            user.ReferredByUserId = referrer.Id;
            user.BonusCoins += 100; // 100 BonusCoins promocionales para apostar
            user.Coins += 100;

            var referralRec = new ReferralRecord
            {
                ReferrerUserId = referrer.Id,
                ReferredUserId = user.Id,
                ReferralCode = cleanCode,
                ReferredUsername = user.Username,
                CoinsAwardedReferred = 100,
                CoinsAwardedReferrer = 150,
                Status = "Pendiente",
                CreatedAt = DateTime.UtcNow
            };
            _context.ReferralRecords.Add(referralRec);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = $"¡Código de {referrer.Username} aplicado con éxito! Has recibido 100 monedas de bono para jugar.",
                coins = user.Coins,
                bonusCoins = user.BonusCoins
            });
        }

        [HttpGet("referral-info/{userId}")]
        public async Task<IActionResult> GetReferralInfo(int userId)
        {
            var user = await _context.Users.FindAsync(userId);
            if (user == null) return NotFound();

            if (string.IsNullOrEmpty(user.ReferralCode))
            {
                user.ReferralCode = user.Username.ToUpper();
                await _context.SaveChangesAsync();
            }

            var referrals = await _context.ReferralRecords
                .Where(r => r.ReferrerUserId == user.Id)
                .OrderByDescending(r => r.CreatedAt)
                .ToListAsync();

            int totalReferred = referrals.Count;
            int totalCoinsEarned = referrals.Where(r => r.Status == "Calificado").Sum(r => r.CoinsAwardedReferrer);

            return Ok(new
            {
                referralCode = user.ReferralCode,
                referralUrl = $"https://pericon.lat/r/{user.ReferralCode}",
                totalReferred,
                totalCoinsEarned,
                referrals = referrals.Select(r => new
                {
                    username = r.ReferredUsername,
                    status = r.Status,
                    reward = r.CoinsAwardedReferrer,
                    date = r.CreatedAt.ToString("yyyy-MM-dd")
                })
            });
        }

        [HttpPost("redeem-promo")]
        public async Task<IActionResult> RedeemPromo([FromBody] RedeemPromoDto dto)
        {
            if (dto == null || string.IsNullOrWhiteSpace(dto.Code) || dto.UserId <= 0)
            {
                return BadRequest(new { message = "Datos de cupón inválidos." });
            }

            using var _lock = await PericonAPI.Classes.UserConcurrencyLock.AcquireAsync(dto.UserId);
            using var _codeLock = await PericonAPI.Classes.UserConcurrencyLock.AcquireKeyAsync($"promo_{dto.Code}");

            var cleanCode = dto.Code.Trim().ToUpperInvariant();
            var promo = await _context.PromoCodes.FirstOrDefaultAsync(p => p.Code == cleanCode);

            if (promo == null)
            {
                return NotFound(new { message = "El código promocional no existe o es incorrecto." });
            }

            if (!promo.IsActive)
            {
                return BadRequest(new { message = "Este código promocional ha sido desactivado." });
            }

            if (promo.ExpiresAt.HasValue && promo.ExpiresAt.Value < DateTime.UtcNow)
            {
                return BadRequest(new { message = "Este código promocional ha expirado." });
            }

            if (promo.TimesUsed >= promo.MaxUses)
            {
                return BadRequest(new { message = "Este código promocional ha alcanzado el límite máximo de canjes." });
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }
            if (!user.IsActive)
            {
                return BadRequest(new { message = "Esta cuenta se encuentra suspendida." });
            }
            if (!string.IsNullOrWhiteSpace(user.DeviceFingerprint))
            {
                bool deviceAlreadyUsedByEarlierAccount = await _context.Users
                    .AnyAsync(u => u.Id < user.Id && u.DeviceFingerprint == user.DeviceFingerprint);
                if (deviceAlreadyUsedByEarlierAccount)
                {
                    return BadRequest(new { message = "Los códigos promocionales de bienvenida solo están disponibles para la cuenta principal de cada dispositivo." });
                }
            }

            // Verificar si el usuario ya canjeó este cupón
            var alreadyRedeemed = await _context.PromoCodeRedemptions
                .AnyAsync(r => r.PromoCodeId == promo.Id && r.UserId == user.Id);

            if (alreadyRedeemed)
            {
                return BadRequest(new { message = $"Ya has canjeado el código '{promo.Code}' anteriormente." });
            }

            // Otorgar monedas (cortesía para jugar)
            user.Coins += promo.CoinsReward;
            user.BonusCoins += promo.CoinsReward;
            promo.TimesUsed += 1;

            var redemption = new PromoCodeRedemption
            {
                PromoCodeId = promo.Id,
                UserId = user.Id,
                CoinsAwarded = promo.CoinsReward,
                RedeemedAt = DateTime.UtcNow
            };

            _context.PromoCodeRedemptions.Add(redemption);
            await _context.SaveChangesAsync();

            return Ok(new
            {
                success = true,
                newBalance = user.Coins,
                coinsAwarded = promo.CoinsReward,
                code = promo.Code,
                message = $"🎉 ¡Código canjeado con éxito! Has recibido +{promo.CoinsReward} monedas. Tu nuevo saldo es de {user.Coins.ToString("N0")} monedas."
            });
        }

        [HttpGet("leaderboard")]
        public async Task<IActionResult> GetLeaderboard()
        {
            var topPlayersList = await _context.Users
                .Where(u => u.IsActive && !u.IsVirtualBot && u.Username != "Guardian")
                .OrderByDescending(u => u.Wins)
                .ThenByDescending(u => u.Coins)
                .Take(10)
                .ToListAsync();

            var topPlayers = topPlayersList.Select(u =>
            {
                var total = u.Wins + u.Losses;
                var rate = total > 0 ? Math.Round((double)u.Wins / total * 100, 1) : 0;
                return new
                {
                    id = u.Id,
                    username = u.Username,
                    wins = u.Wins,
                    losses = u.Losses,
                    coins = u.Coins,
                    level = u.GetCalculatedLevel(),
                    avatarUrl = u.AvatarUrl,
                    winRate = rate
                };
            }).ToList();

            return Ok(topPlayers);
        }

        [HttpGet("daily-leaderboard")]
        public async Task<IActionResult> GetDailyLeaderboard()
        {
            var nowUtc = DateTime.UtcNow;
            var vetNow = nowUtc.AddHours(-4); // Hora de Venezuela (UTC-4)
            var (vetTodayStartUtc, vetTomorrowStartUtc) = VenezuelaTime.GetTodayRangeUtc();

            // Liquidación automática si el día de ayer no se liquidó
            await CheckAndSettleYesterdayLeaderboard(vetNow);

            // Consultar jugadores humanos activos con victorias hoy en horario de Venezuela (00:00-23:59 VET)
            var dailyPlayers = await _context.Users
                .Where(u => u.IsActive && !u.IsVirtualBot && u.Username != "Guardian" && u.DailyWins > 0 && u.LastDailyWinDate != null && u.LastDailyWinDate.Value >= vetTodayStartUtc && u.LastDailyWinDate.Value < vetTomorrowStartUtc)
                .OrderByDescending(u => u.DailyWins)
                .ThenByDescending(u => u.Coins)
                .Take(10)
                .ToListAsync();

            var list = dailyPlayers.Select((u, idx) => new
            {
                rank = idx + 1,
                id = u.Id,
                username = u.Username,
                dailyWins = u.DailyWins,
                totalWins = u.Wins,
                coins = u.Coins,
                avatarUrl = u.AvatarUrl,
                level = u.GetCalculatedLevel(),
                prizeCoins = idx == 0 ? 500 : (idx == 1 ? 300 : (idx == 2 ? 200 : 0))
            }).ToList();

            // Calcular segundos restantes para la medianoche en Venezuela (11:59:59 PM VET)
            var vetMidnight = vetNow.Date.AddDays(1);
            var secondsRemaining = Math.Max(0, (int)(vetMidnight - vetNow).TotalSeconds);

            // Obtener ganadores de ayer
            var yesterdayStr = vetNow.Date.AddDays(-1).ToString("yyyy-MM-dd");
            var yesterdayRewards = await _context.DailyLeaderboardRewards
                .Where(r => r.RewardDate == yesterdayStr)
                .OrderBy(r => r.Rank)
                .ToListAsync();

            return Ok(new
            {
                players = list,
                prizes = new[]
                {
                    new { rank = 1, prize = 500, label = "Campeón del Día (50%)" },
                    new { rank = 2, prize = 300, label = "Subcampeón (30%)" },
                    new { rank = 3, prize = 200, label = "Tercer Gallo (20%)" }
                },
                minWinsRequired = 2,
                secondsRemaining,
                yesterdayDate = yesterdayStr,
                yesterdayWinners = yesterdayRewards.Select(r => new
                {
                    rank = r.Rank,
                    username = r.Username,
                    prizeCoins = r.CoinsAwarded,
                    winsCount = r.WinsCount
                })
            });
        }

        private async Task CheckAndSettleYesterdayLeaderboard(DateTime vetNow)
        {
            try
            {
                var yesterdayDate = vetNow.Date.AddDays(-1);
                var yesterdayStr = yesterdayDate.ToString("yyyy-MM-dd");

                // Verificar si ya fue liquidado
                bool alreadySettled = await _context.DailyLeaderboardRewards.AnyAsync(r => r.RewardDate == yesterdayStr);
                if (alreadySettled) return;

                // Buscar el Top 3 de ayer (horario Venezuela) con mínimo 2 victorias
                var (vetYesterdayStartUtc, vetTodayStartUtc) = VenezuelaTime.GetYesterdayRangeUtc();
                var yesterdayWinners = await _context.Users
                    .Where(u => u.IsActive && !u.IsVirtualBot && u.Username != "Guardian" && u.DailyWins >= 2 && u.LastDailyWinDate != null && u.LastDailyWinDate.Value >= vetYesterdayStartUtc && u.LastDailyWinDate.Value < vetTodayStartUtc)
                    .OrderByDescending(u => u.DailyWins)
                    .ThenByDescending(u => u.Coins)
                    .Take(3)
                    .ToListAsync();

                if (yesterdayWinners.Any())
                {
                    int[] prizes = { 500, 300, 200 };
                    for (int i = 0; i < yesterdayWinners.Count; i++)
                    {
                        var winner = yesterdayWinners[i];
                        int prize = prizes[i];
                        winner.Coins += prize; // Acreditar monedas reales

                        // Premio especial: 2do lugar del ranking diario recibe 1 Ticket Gratis para el Torneo
                        if (i == 1)
                        {
                            winner.TournamentTickets += 1;
                        }

                        _context.DailyLeaderboardRewards.Add(new DailyLeaderboardReward
                        {
                            UserId = winner.Id,
                            Username = winner.Username,
                            Rank = i + 1,
                            CoinsAwarded = prize,
                            WinsCount = winner.DailyWins,
                            RewardDate = yesterdayStr,
                            CreatedAt = DateTime.UtcNow
                        });
                    }
                    await _context.SaveChangesAsync();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DailyLeaderboard Settlement Warn] {ex.Message}");
            }
        }

        [HttpPut("update-profile")]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileDto dto)
        {
            if (dto == null || dto.UserId <= 0)
            {
                return BadRequest(new { message = "ID de usuario inválido." });
            }

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            // 1. Validar y actualizar Nombre de Usuario
            if (!string.IsNullOrWhiteSpace(dto.NewUsername))
            {
                var cleanUsername = dto.NewUsername.Trim();
                if (cleanUsername.Length < 3 || cleanUsername.Length > 25)
                {
                    return BadRequest(new { message = "El nombre de usuario debe tener entre 3 y 25 caracteres." });
                }

                if (!string.Equals(user.Username, cleanUsername, StringComparison.OrdinalIgnoreCase))
                {
                    var exists = await _context.Users
                        .AnyAsync(u => u.Id != user.Id && u.Username.ToLower() == cleanUsername.ToLower());
                    if (exists)
                    {
                        return BadRequest(new { message = $"El nombre '{cleanUsername}' ya pertenece a otro jugador. Por favor elige otro." });
                    }
                    user.Username = cleanUsername;
                }
            }

            // 2. Validar y actualizar Logotipo / Avatar
            if (dto.NewAvatarUrl != null)
            {
                user.AvatarUrl = dto.NewAvatarUrl.Trim();
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                message = "¡Perfil actualizado con éxito!",
                user = new
                {
                    id = user.Id,
                    username = user.Username,
                    email = user.Email,
                    coins = user.Coins,
                    wins = user.Wins,
                    losses = user.Losses,
                    level = user.GetCalculatedLevel(),
                    avatarUrl = user.AvatarUrl
                }
            });
        }

        [HttpPost("claim-instagram-reward")]
        public async Task<IActionResult> ClaimInstagramReward([FromBody] ClaimInstagramRewardDto dto)
        {
            if (dto == null || dto.UserId <= 0)
            {
                return BadRequest(new { message = "Datos de usuario inválidos." });
            }

            using var _lock = await PericonAPI.Classes.UserConcurrencyLock.AcquireAsync(dto.UserId);

            var user = await _context.Users.FindAsync(dto.UserId);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            if (user.HasClaimedInstagramReward)
            {
                return BadRequest(new { message = "Ya has reclamado tu recompensa de 300 monedas de Instagram anteriormente." });
            }

            const int instagramReward = 300;
            user.Coins += instagramReward;
            user.BonusCoins += instagramReward;
            user.HasClaimedInstagramReward = true;
            if (!string.IsNullOrWhiteSpace(dto.InstagramHandle))
            {
                var cleanHandle = dto.InstagramHandle.Trim();
                if (!cleanHandle.StartsWith("@")) cleanHandle = "@" + cleanHandle;
                user.InstagramHandle = cleanHandle;
            }

            await _context.SaveChangesAsync();

            return Ok(new
            {
                id = user.Id,
                coins = user.Coins,
                bonus = instagramReward,
                instagramHandle = user.InstagramHandle,
                message = "¡Recompensa activada con éxito! Te hemos acreditado 300 monedas por apoyar a @pericon.lat en Instagram. 🐐📸🪙"
            });
        }

        [HttpGet("{id}/matches")]
        public async Task<IActionResult> GetUserMatchHistory(int id, [FromQuery] int limit = 40)
        {
            var user = await _context.Users.FindAsync(id);
            if (user == null)
            {
                return NotFound(new { message = "Usuario no encontrado." });
            }

            string uname = user.Username.ToLower();

            // 1. Partidas contra el Bot
            var botMatches = await _context.BotMatchRecords
                .Where(m => m.UserId == id || (m.Username != null && m.Username.ToLower() == uname))
                .OrderByDescending(m => m.CreatedAt)
                .Take(limit)
                .Select(m => new
                {
                    id = m.Id,
                    type = "BOT",
                    rival = m.BotName ?? "Pericón (Bot IA)",
                    betAmount = m.BetAmount,
                    won = m.UserWon,
                    coinsDelta = m.UserWon ? m.CoinsWon : -m.CoinsLost,
                    userCoinsBefore = m.UserCoinsBefore,
                    userCoinsAfter = m.UserCoinsAfter,
                    endReason = m.EndReason,
                    createdAt = m.CreatedAt
                })
                .ToListAsync();

            // 2. Partidas PvP (Multijugador entre humanos)
            var pvpMatches = await _context.MatchBetRecords
                .Where(m => !m.IsBotMatch && (
                    (m.WinnerUsername != null && m.WinnerUsername.ToLower() == uname) ||
                    (m.LoserUsername != null && m.LoserUsername.ToLower() == uname) ||
                    (m.PlayerOneName != null && m.PlayerOneName.ToLower() == uname) ||
                    (m.PlayerTwoName != null && m.PlayerTwoName.ToLower() == uname)))
                .OrderByDescending(m => m.CreatedAt)
                .Take(limit)
                .Select(m => new
                {
                    id = m.Id,
                    type = "PVP",
                    rival = ((m.PlayerOneName != null && m.PlayerOneName.ToLower() == uname) ? m.PlayerTwoName : m.PlayerOneName) ?? "Rival",
                    betAmount = m.BetPerPlayer,
                    won = (m.WinnerUsername != null && m.WinnerUsername.ToLower() == uname),
                    coinsDelta = (m.WinnerUsername != null && m.WinnerUsername.ToLower() == uname) ? (m.WinnerPrize - m.BetPerPlayer) : -m.BetPerPlayer,
                    userCoinsBefore = 0,
                    userCoinsAfter = 0,
                    endReason = m.EndReason,
                    createdAt = m.CreatedAt
                })
                .ToListAsync();

            // Combinar y ordenar por fecha descendente
            var combined = botMatches.Concat(pvpMatches)
                .OrderByDescending(m => m.createdAt)
                .Take(limit)
                .Select(m => new
                {
                    id = m.id,
                    type = m.type,
                    rival = m.rival ?? "Rival",
                    betAmount = m.betAmount,
                    won = m.won,
                    coinsDelta = m.coinsDelta,
                    userCoinsBefore = m.userCoinsBefore,
                    userCoinsAfter = m.userCoinsAfter,
                    endReason = m.endReason ?? "",
                    createdAt = m.createdAt.ToString("yyyy-MM-dd HH:mm:ss")
                })
                .ToList();

            int totalWins = combined.Count(m => m.won);
            int totalLosses = combined.Count(m => !m.won);
            int netCoinsGained = combined.Sum(m => m.coinsDelta);

            return Ok(new
            {
                userId = user.Id,
                username = user.Username,
                summary = new
                {
                    totalMatches = combined.Count,
                    totalWins,
                    totalLosses,
                    winRate = combined.Count > 0 ? Math.Round((double)totalWins / combined.Count * 100, 1) : 0,
                    netCoinsGained
                },
                matches = combined
            });
        }
    }

    public class ClaimInstagramRewardDto
    {
        public int UserId { get; set; }
        public string? InstagramHandle { get; set; }
    }

    public class UpdateProfileDto
    {
        public int UserId { get; set; }
        public string? NewUsername { get; set; }
        public string? NewAvatarUrl { get; set; }
    }

    public class RedeemPromoDto
    {
        public int UserId { get; set; }
        public string Code { get; set; } = string.Empty;
    }

    public class RecordMatchDto
    {
        public int UserId { get; set; }
        public string? Email { get; set; }
        public string? Username { get; set; }
        public bool Won { get; set; }
        public int CoinsChange { get; set; } = 0;
        public int BetAmount { get; set; } = 0;
        public string? EndReason { get; set; }
        public string? BotName { get; set; }
    }

    public class ClaimDailyDto
    {
        public int UserId { get; set; }
    }

    public class ApplyReferralDto
    {
        public int UserId { get; set; }
        public string Code { get; set; } = string.Empty;
    }
}
